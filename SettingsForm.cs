using System.Drawing;
using System.Windows.Forms;

namespace KumaStatusWidget;

// The window where you enter your Uptime Kuma status page address.
sealed class SettingsForm : Form
{
    readonly TextBox urlBox = new();
    readonly Label result = new();
    readonly Button testButton = new() { Text = "Test" };
    readonly Button saveButton = new() { Text = "Save" };

    public SettingsForm()
    {
        Text = "Kuma Status – Settings";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Segoe UI", 10f);
        ClientSize = new Size(560, 230);
        Padding = new Padding(16);
        AutoScaleMode = AutoScaleMode.Dpi;

        var intro = new Label
        {
            Text = "Status page address (open your status page in a browser and copy its address):",
            Location = new Point(16, 16), Size = new Size(528, 22),
        };
        urlBox.Location = new Point(16, 44);
        urlBox.Size = new Size(528, 28);
        urlBox.PlaceholderText = "https://kuma.example.com/status/home";
        urlBox.Text = Settings.Load().StatusPageUrl;

        var hint = new Label
        {
            Text = "Only public status pages are read, so no login is needed. Monitors that are down are listed first.",
            Location = new Point(16, 78), Size = new Size(528, 40), ForeColor = SystemColors.GrayText,
        };

        result.Location = new Point(16, 122);
        result.Size = new Size(528, 44);

        testButton.Location = new Point(352, 180);
        testButton.Size = new Size(90, 32);
        saveButton.Location = new Point(454, 180);
        saveButton.Size = new Size(90, 32);
        AcceptButton = saveButton;

        testButton.Click += async (s, e) => await Test();
        saveButton.Click += async (s, e) => await Save();

        Controls.AddRange(new Control[] { intro, urlBox, hint, result, testButton, saveButton });
    }

    async Task<bool> Test()
    {
        if (!KumaClient.TryParseStatusPageUrl(urlBox.Text, out _, out _, out var error))
        {
            Show(error, false);
            return false;
        }
        Show("Checking…", null);
        testButton.Enabled = saveButton.Enabled = false;
        try
        {
            var snap = await KumaClient.FetchAsync(urlBox.Text);
            int down = snap.Monitors.Count(m => m.Status == MonitorStatus.Down);
            Show($"✔ \"{snap.Title}\": {snap.Monitors.Count} monitors, {down} down.", true);
            return true;
        }
        catch (Exception ex)
        {
            Show("✖ " + ex.Message, false);
            return false;
        }
        finally { testButton.Enabled = saveButton.Enabled = true; }
    }

    async Task Save()
    {
        if (!await Test()) return;
        new Settings { StatusPageUrl = urlBox.Text.Trim() }.Save();
        Log.Write("settings saved");
        await WidgetProvider.RefreshAllAsync(); // update any pinned widget right away
        Close();
    }

    void Show(string text, bool? ok)
    {
        result.Text = text;
        result.ForeColor = ok == null ? SystemColors.ControlText : ok.Value ? Color.SeaGreen : Color.Firebrick;
    }
}
