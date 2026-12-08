using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace KumaStatusWidget;

enum ConnectionMode { StatusPage, ApiKey }

// Saved in the package's own local app data, shared by the widget and the settings window.
// The API key is encrypted with Windows DPAPI, so only your Windows account can read it.
class Settings
{
    public ConnectionMode Mode { get; set; } = ConnectionMode.StatusPage;
    public string StatusPageUrl { get; set; } = "";
    public string ServerUrl { get; set; } = "";
    public string ProtectedApiKey { get; set; } = "";

    [JsonIgnore]
    public bool IsConfigured => Mode == ConnectionMode.StatusPage
        ? StatusPageUrl.Trim().Length > 0
        : ServerUrl.Trim().Length > 0 && ProtectedApiKey.Length > 0;

    [JsonIgnore] // only ProtectedApiKey (encrypted) is ever written to disk
    public string ApiKey
    {
        get
        {
            if (ProtectedApiKey.Length == 0) return "";
            try
            {
                var bytes = ProtectedData.Unprotect(Convert.FromBase64String(ProtectedApiKey), Entropy, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(bytes);
            }
            catch { return ""; }
        }
        set => ProtectedApiKey = value.Length == 0 ? "" : Convert.ToBase64String(
            ProtectedData.Protect(Encoding.UTF8.GetBytes(value), Entropy, DataProtectionScope.CurrentUser));
    }

    static readonly byte[] Entropy = Encoding.UTF8.GetBytes("KumaStatusWidget.ApiKey");

    static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "KumaStatusWidget", "settings.json");

    public static Settings Load()
    {
        try
        {
            var raw = File.ReadAllText(FilePath);
            var s = JsonSerializer.Deserialize<Settings>(raw) ?? new Settings();
            // Older versions also wrote the API key in clear text: rewrite the file without it.
            if (raw.Contains("\"ApiKey\"") || raw.Contains("\"IsConfigured\""))
                try { s.Save(); } catch { }
            return s;
        }
        catch { return new Settings(); }
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}

static class Log
{
    static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "KumaStatusWidget", "widget.log");

    public static void Write(string line)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.AppendAllText(FilePath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + line + Environment.NewLine);
        }
        catch { }
    }
}
