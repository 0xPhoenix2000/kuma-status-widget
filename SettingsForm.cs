using System.Drawing;
using System.Windows.Forms;

namespace KumaStatusWidget;

// The window where you connect the widget to Uptime Kuma. Everything is laid out in a
// self-sizing column, so text wraps and nothing is cut off at any display scaling.
sealed class SettingsForm : Form
{
    readonly int W; // content width in device pixels
    readonly Settings saved = Settings.Load();

    readonly RadioButton statusPageMode = new() { Text = "Public status page (no login needed)", AutoSize = true };
    readonly RadioButton apiKeyMode = new() { Text = "All monitors, with an API key (recommended)", AutoSize = true };
    readonly FlowLayoutPanel statusPagePanel = Column();
    readonly FlowLayoutPanel apiKeyPanel = Column();
    readonly TextBox statusPageUrl = new();
    readonly TextBox serverUrl = new();
    readonly TextBox apiKey = new() { UseSystemPasswordChar = true };
    readonly TextBox result = new()
    {
        Multiline = true, ReadOnly = true, WordWrap = true, ScrollBars = ScrollBars.Vertical,
        BorderStyle = BorderStyle.None, TabStop = false,
    };
    readonly Button testButton = new() { Text = "Test", AutoSize = true };
    readonly Button saveButton = new() { Text = "Save", AutoSize = true };
    readonly Button cancelButton = new() { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };

    public SettingsForm()
    {
        Text = "Kuma Status – Settings";
        Font = new Font("Segoe UI", 10f);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.None; // sizes below are scaled by hand from the monitor's DPI
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        W = LogicalToDeviceUnits(520);

        var root = Column();
        root.Padding = new Padding(LogicalToDeviceUnits(20));

        root.Controls.Add(Wrapped(new Label { Text = "Connect to Uptime Kuma", Font = new Font(Font.FontFamily, 13f, FontStyle.Bold) }));
        root.Controls.Add(Gap(4));
        root.Controls.Add(apiKeyMode);
        root.Controls.Add(statusPageMode);
        root.Controls.Add(Gap(8));

        // --- API key -----------------------------------------------------------------
        apiKeyPanel.Controls.Add(Wrapped(new Label { Text = "Uptime Kuma address" }));
        apiKeyPanel.Controls.Add(Sized(serverUrl));
        serverUrl.PlaceholderText = "https://kuma.example.com";
        apiKeyPanel.Controls.Add(Gap(6));
        apiKeyPanel.Controls.Add(Wrapped(new Label { Text = "API key" }));
        apiKeyPanel.Controls.Add(Sized(apiKey));
        apiKey.PlaceholderText = saved.ProtectedApiKey.Length > 0 ? "Saved – leave empty to keep it" : "uk1_…";
        apiKeyPanel.Controls.Add(Wrapped(Hint(
            "Create one in Uptime Kuma: Settings → API Keys → Add API Key. It is stored encrypted, " +
            "readable only by your Windows account. Shows every monitor, without publishing a status page.")));

        // --- Status page -------------------------------------------------------------
        statusPagePanel.Controls.Add(Wrapped(new Label { Text = "Status page address" }));
        statusPagePanel.Controls.Add(Sized(statusPageUrl));
        statusPageUrl.PlaceholderText = "https://kuma.example.com/status/home";
        statusPagePanel.Controls.Add(Wrapped(Hint(
            "Open your status page in a browser and copy its address. Status pages are public by design, " +
            "so anyone who knows the address can see the same information.")));

        root.Controls.Add(apiKeyPanel);
        root.Controls.Add(statusPagePanel);
        root.Controls.Add(Gap(8));

        // --- Result and buttons ------------------------------------------------------
        result.Width = W;
        result.Height = (int)(Font.GetHeight() * 4) + LogicalToDeviceUnits(6);
        result.BackColor = BackColor;
        root.Controls.Add(result);

        var buttons = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Width = W, Margin = Padding.Empty,
            WrapContents = false,
        };
        foreach (var b in new[] { saveButton, testButton, cancelButton })
        {
            b.MinimumSize = new Size(LogicalToDeviceUnits(96), LogicalToDeviceUnits(32));
            b.Padding = new Padding(LogicalToDeviceUnits(8), 0, LogicalToDeviceUnits(8), 0);
            buttons.Controls.Add(b);
        }
        buttons.MinimumSize = new Size(W, 0);
        root.Controls.Add(buttons);

        Controls.Add(root);
        AcceptButton = saveButton;
        CancelButton = cancelButton;

        // Fill in what was saved.
        statusPageUrl.Text = saved.StatusPageUrl;
        serverUrl.Text = saved.ServerUrl;
        bool useApiKey = saved.Mode == ConnectionMode.ApiKey || !saved.IsConfigured;
        apiKeyMode.Checked = useApiKey;
        statusPageMode.Checked = !useApiKey;
        UpdateMode();
        apiKeyMode.CheckedChanged += (s, e) => UpdateMode();

        testButton.Click += async (s, e) => await Test();
        saveButton.Click += async (s, e) => await Save();
    }

    void UpdateMode()
    {
        apiKeyPanel.Visible = apiKeyMode.Checked;
        statusPagePanel.Visible = statusPageMode.Checked;
        SetResult("", null);
    }

    // The settings as currently entered (an empty API key box keeps the saved key).
    Settings Entered()
    {
        var s = new Settings
        {
            Mode = apiKeyMode.Checked ? ConnectionMode.ApiKey : ConnectionMode.StatusPage,
            StatusPageUrl = statusPageUrl.Text.Trim(),
            ServerUrl = serverUrl.Text.Trim(),
            ProtectedApiKey = saved.ProtectedApiKey,
        };
        if (apiKey.Text.Trim().Length > 0) s.ApiKey = apiKey.Text.Trim();
        return s;
    }

    async Task<bool> Test()
    {
        var s = Entered();
        SetResult("Checking…", null);
        testButton.Enabled = saveButton.Enabled = false;
        try
        {
            var snap = await KumaClient.FetchAsync(s);
            int down = snap.Monitors.Count(m => m.Status == MonitorStatus.Down);
            SetResult($"✔ Connected to \"{snap.Title}\": {snap.Monitors.Count} monitors, {down} down.", true);
            return true;
        }
        catch (Exception ex)
        {
            SetResult("✖ " + ex.Message, false);
            return false;
        }
        finally { testButton.Enabled = saveButton.Enabled = true; }
    }

    async Task Save()
    {
        if (!await Test()) return;
        Entered().Save();
        Log.Write("settings saved");
        await WidgetProvider.RefreshAllAsync(); // update any pinned widget right away
        Close();
    }

    public void SetResult(string text, bool? ok)
    {
        result.Text = text;
        result.ForeColor = ok == null ? SystemColors.ControlText : ok.Value ? Color.SeaGreen : Color.Firebrick;
    }

    public void ShowApiKeyMode(bool on) { apiKeyMode.Checked = on; statusPageMode.Checked = !on; UpdateMode(); }

    // --- layout helpers ------------------------------------------------------------------
    static FlowLayoutPanel Column() => new()
    {
        FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty,
    };

    Label Wrapped(Label l)
    {
        l.AutoSize = true;
        l.MaximumSize = new Size(W, 0); // wrap at the content width
        l.Margin = new Padding(0, LogicalToDeviceUnits(2), 0, LogicalToDeviceUnits(2));
        return l;
    }

    static Label Hint(string text) => new() { Text = text, ForeColor = SystemColors.GrayText };

    TextBox Sized(TextBox t)
    {
        t.Width = W;
        t.Margin = new Padding(0, LogicalToDeviceUnits(2), 0, LogicalToDeviceUnits(4));
        return t;
    }

    Control Gap(int logical) => new Panel { Height = LogicalToDeviceUnits(logical), Width = 1, Margin = Padding.Empty };
}
