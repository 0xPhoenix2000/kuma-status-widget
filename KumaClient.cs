using System.Text.Json;

namespace KumaStatusWidget;

enum MonitorStatus { Down = 0, Up = 1, Pending = 2, Maintenance = 3, Unknown = -1 }

record MonitorInfo(string Name, MonitorStatus Status, int? PingMs, double? Uptime24h, string Message);
record KumaSnapshot(string Title, List<MonitorInfo> Monitors, DateTimeOffset UpdatedAt);

// Two ways to read Uptime Kuma:
//  * a public status page, through its JSON endpoints, which need no login:
//      GET {base}/api/status-page/{slug}            -> title and monitor names
//      GET {base}/api/status-page/heartbeat/{slug}  -> latest heartbeats and 24 h uptime
//  * every monitor with an API key, through the Prometheus endpoint GET {base}/metrics
static class KumaClient
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    // Accepts the status page address as shown in the browser, e.g.
    // https://kuma.example.com/status/home  ->  ("https://kuma.example.com", "home")
    public static bool TryParseStatusPageUrl(string input, out string baseUrl, out string slug, out string error)
    {
        baseUrl = slug = error = "";
        input = input.Trim();
        if (!input.Contains("://")) input = "https://" + input;
        if (!Uri.TryCreate(input, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https"))
        {
            error = "That isn't a valid web address.";
            return false;
        }
        var parts = uri.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        int i = Array.FindLastIndex(parts, p => p.Equals("status", StringComparison.OrdinalIgnoreCase));
        if (i < 0 || i + 1 >= parts.Length)
        {
            error = "Use the address of a status page, like https://kuma.example.com/status/home";
            return false;
        }
        slug = parts[i + 1];
        var prefix = string.Join('/', parts.Take(i)); // Kuma hosted under a sub-path
        baseUrl = uri.GetLeftPart(UriPartial.Authority) + (prefix.Length > 0 ? "/" + prefix : "");
        return true;
    }

    public static Task<KumaSnapshot> FetchAsync(Settings s) => s.Mode == ConnectionMode.ApiKey
        ? FetchWithApiKeyAsync(s.ServerUrl, s.ApiKey)
        : FetchStatusPageAsync(s.StatusPageUrl);

    // "kuma.example.com" or "https://kuma.example.com/dashboard" -> "https://kuma.example.com"
    public static bool TryParseServerUrl(string input, out string baseUrl, out string error)
    {
        baseUrl = error = "";
        input = input.Trim();
        if (!input.Contains("://")) input = "https://" + input;
        if (!Uri.TryCreate(input, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https"))
        {
            error = "That isn't a valid web address.";
            return false;
        }
        var path = uri.AbsolutePath.TrimEnd('/');
        foreach (var page in new[] { "/dashboard", "/manage-status-page", "/settings", "/metrics" })
        {
            int i = path.IndexOf(page, StringComparison.OrdinalIgnoreCase);
            if (i >= 0) { path = path[..i]; break; }
        }
        baseUrl = uri.GetLeftPart(UriPartial.Authority) + path;
        return true;
    }

    // Every monitor, through Kuma's Prometheus endpoint: GET {base}/metrics with HTTP Basic
    // authentication, an empty user name and the API key as the password.
    // Lines look like: monitor_status{monitor_name="Website",...} 1
    public static async Task<KumaSnapshot> FetchWithApiKeyAsync(string serverUrl, string apiKey)
    {
        if (!TryParseServerUrl(serverUrl, out var baseUrl, out var error)) throw new Exception(error);
        if (string.IsNullOrWhiteSpace(apiKey)) throw new Exception("Enter an API key.");

        using var req = new HttpRequestMessage(HttpMethod.Get, baseUrl + "/metrics");
        req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(
            "Basic", Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(":" + apiKey.Trim())));
        using var resp = await Http.SendAsync(req);
        if (resp.StatusCode == System.Net.HttpStatusCode.Unauthorized)
            throw new Exception("Uptime Kuma refused the API key. Check that it is active and copied in full.");
        if (resp.StatusCode == System.Net.HttpStatusCode.NotFound)
            throw new Exception("No /metrics page at this address. Check the Uptime Kuma address (version 1.21 or later is needed for API keys).");
        if (!resp.IsSuccessStatusCode)
            throw new Exception("Uptime Kuma answered HTTP " + (int)resp.StatusCode);
        var text = await resp.Content.ReadAsStringAsync();
        if (!text.Contains("monitor_status"))
            throw new Exception("The address answered, but not with Uptime Kuma metrics. Check the address.");

        var status = new Dictionary<string, MonitorStatus>();
        var ping = new Dictionary<string, int>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith('#')) continue;
            bool isStatus = line.StartsWith("monitor_status{");
            bool isPing = line.StartsWith("monitor_response_time{");
            if (!isStatus && !isPing) continue;
            int close = line.LastIndexOf('}');
            if (close < 0) continue;
            var labels = ParseLabels(line[(line.IndexOf('{') + 1)..close]);
            if (!labels.TryGetValue("monitor_name", out var name)) continue;
            if (!double.TryParse(line[(close + 1)..].Trim(), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var value)) continue;
            if (isStatus) status[name] = (MonitorStatus)(int)value;
            else if (value >= 0) ping[name] = (int)Math.Round(value);
        }

        var monitors = status.Select(kv => new MonitorInfo(kv.Key, kv.Value,
            ping.TryGetValue(kv.Key, out var p) ? p : null, null, "")).ToList();
        return new KumaSnapshot(new Uri(baseUrl).Host, Sort(monitors), DateTimeOffset.Now);
    }

    // Parses: a="x",b="y \"quoted\""
    static Dictionary<string, string> ParseLabels(string s)
    {
        var result = new Dictionary<string, string>();
        int i = 0;
        while (i < s.Length)
        {
            int eq = s.IndexOf('=', i);
            if (eq < 0 || eq + 1 >= s.Length || s[eq + 1] != '"') break;
            var key = s[i..eq].Trim().TrimStart(',').Trim();
            var sb = new System.Text.StringBuilder();
            int j = eq + 2;
            for (; j < s.Length && s[j] != '"'; j++)
            {
                if (s[j] == '\\' && j + 1 < s.Length)
                {
                    j++;
                    sb.Append(s[j] == 'n' ? '\n' : s[j]);
                }
                else sb.Append(s[j]);
            }
            result[key] = sb.ToString();
            i = j + 1;
        }
        return result;
    }

    // Red (down) first, then pending, maintenance, unknown, and up last; by name within each.
    static List<MonitorInfo> Sort(List<MonitorInfo> monitors)
    {
        static int Rank(MonitorStatus s) => s switch
        {
            MonitorStatus.Down => 0, MonitorStatus.Pending => 1, MonitorStatus.Maintenance => 2,
            MonitorStatus.Up => 4, _ => 3,
        };
        return monitors.OrderBy(m => Rank(m.Status)).ThenBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public static async Task<KumaSnapshot> FetchStatusPageAsync(string statusPageUrl)
    {
        if (!TryParseStatusPageUrl(statusPageUrl, out var baseUrl, out var slug, out var error))
            throw new Exception(error);

        using var page = JsonDocument.Parse(await Get($"{baseUrl}/api/status-page/{Uri.EscapeDataString(slug)}"));
        using var beats = JsonDocument.Parse(await Get($"{baseUrl}/api/status-page/heartbeat/{Uri.EscapeDataString(slug)}"));

        string title = page.RootElement.TryGetProperty("config", out var cfg) && cfg.TryGetProperty("title", out var t)
            ? t.GetString() ?? slug : slug;

        var heartbeatList = beats.RootElement.TryGetProperty("heartbeatList", out var hl) ? hl : default;
        var uptimeList = beats.RootElement.TryGetProperty("uptimeList", out var ul) ? ul : default;

        var monitors = new List<MonitorInfo>();
        if (page.RootElement.TryGetProperty("publicGroupList", out var groups))
            foreach (var g in groups.EnumerateArray())
                if (g.TryGetProperty("monitorList", out var list))
                    foreach (var m in list.EnumerateArray())
                    {
                        var id = m.GetProperty("id").ToString();
                        var name = m.TryGetProperty("name", out var n) ? n.GetString() ?? id : id;
                        var status = MonitorStatus.Unknown;
                        int? ping = null;
                        string msg = "";
                        if (heartbeatList.ValueKind == JsonValueKind.Object &&
                            heartbeatList.TryGetProperty(id, out var hb) && hb.ValueKind == JsonValueKind.Array && hb.GetArrayLength() > 0)
                        {
                            var latest = hb[hb.GetArrayLength() - 1]; // list is oldest -> newest
                            if (latest.TryGetProperty("status", out var s) && s.ValueKind == JsonValueKind.Number)
                                status = (MonitorStatus)s.GetInt32();
                            if (latest.TryGetProperty("ping", out var p) && p.ValueKind == JsonValueKind.Number)
                                ping = (int)Math.Round(p.GetDouble());
                            if (latest.TryGetProperty("msg", out var mm) && mm.ValueKind == JsonValueKind.String)
                                msg = mm.GetString() ?? "";
                        }
                        double? uptime = null;
                        if (uptimeList.ValueKind == JsonValueKind.Object &&
                            uptimeList.TryGetProperty(id + "_24", out var u) && u.ValueKind == JsonValueKind.Number)
                            uptime = u.GetDouble();
                        monitors.Add(new MonitorInfo(name, status, ping, uptime, msg));
                    }

        return new KumaSnapshot(title, Sort(monitors), DateTimeOffset.Now);
    }

    static async Task<string> Get(string url)
    {
        using var resp = await Http.GetAsync(url);
        if (resp.StatusCode == System.Net.HttpStatusCode.NotFound)
            throw new Exception("Status page not found. Check the address and that the page is published.");
        if (!resp.IsSuccessStatusCode)
            throw new Exception("Uptime Kuma answered HTTP " + (int)resp.StatusCode);
        return await resp.Content.ReadAsStringAsync();
    }
}
