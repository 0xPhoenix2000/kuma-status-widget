using System.Text.Json;

namespace KumaStatusWidget;

enum MonitorStatus { Down = 0, Up = 1, Pending = 2, Maintenance = 3, Unknown = -1 }

record MonitorInfo(string Name, MonitorStatus Status, int? PingMs, double? Uptime24h, string Message);
record KumaSnapshot(string Title, List<MonitorInfo> Monitors, DateTimeOffset UpdatedAt);

// Reads an Uptime Kuma *public status page* through its JSON endpoints, which need no login:
//   GET {base}/api/status-page/{slug}            -> title and monitor names
//   GET {base}/api/status-page/heartbeat/{slug}  -> latest heartbeats and 24 h uptime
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

    public static async Task<KumaSnapshot> FetchAsync(string statusPageUrl)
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

        // Red (down) first, then pending, maintenance, unknown, and up last; by name within each.
        int Rank(MonitorStatus s) => s switch
        {
            MonitorStatus.Down => 0, MonitorStatus.Pending => 1, MonitorStatus.Maintenance => 2,
            MonitorStatus.Unknown => 3, _ => 4,
        };
        monitors = monitors.OrderBy(m => Rank(m.Status)).ThenBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

        return new KumaSnapshot(title, monitors, DateTimeOffset.Now);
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
