using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Windows.Widgets;
using Microsoft.Windows.Widgets.Providers;
using Timer = System.Threading.Timer;

namespace KumaStatusWidget;

[ComVisible(true)]
[ComDefaultInterface(typeof(IWidgetProvider))]
[Guid("3C9E5B27-8F41-4A6D-B2E0-71D4C8A9F613")] // must match the CLSID in Package\AppxManifest.xml
public sealed class WidgetProvider : IWidgetProvider
{
    static Timer? refreshTimer;
    static KumaSnapshot? last;
    static string? lastError;
    static int refreshing;
    static readonly object Gate = new();

    public WidgetProvider()
    {
        lock (Gate)
            refreshTimer ??= new Timer(_ => _ = RefreshAllAsync(), null, TimeSpan.Zero, TimeSpan.FromSeconds(60));
    }

    public void CreateWidget(WidgetContext ctx)
    {
        Log.Write("CreateWidget " + ctx.Size);
        Push(ctx.Id, ctx.Size);
        _ = RefreshAllAsync();
    }

    public void DeleteWidget(string widgetId, string customState)
    {
        Log.Write("DeleteWidget");
        if (!WidgetManager.GetDefault().GetWidgetInfos().Any(w => w.WidgetContext.Id != widgetId))
            Program.Exit.Set();
    }

    public void OnActionInvoked(WidgetActionInvokedArgs args)
    {
        if (args.Verb == "refresh") _ = RefreshAllAsync();
        else if (args.Verb == "settings")
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--settings") { UseShellExecute = false });
    }

    public void OnWidgetContextChanged(WidgetContextChangedArgs args) =>
        Push(args.WidgetContext.Id, args.WidgetContext.Size);

    public void Activate(WidgetContext ctx) => _ = RefreshAllAsync(); // board opened
    public void Deactivate(string widgetId) { }

    // Fetches the status page and updates every pinned widget of this app.
    // Also called by the settings window after you save a new address.
    public static async Task RefreshAllAsync()
    {
        if (Interlocked.Exchange(ref refreshing, 1) == 1) return;
        try
        {
            var settings = Settings.Load();
            if (!settings.IsConfigured) { last = null; lastError = null; }
            else
            {
                last = await KumaClient.FetchAsync(settings);
                lastError = null;
                Downtime.Record(last);
            }
        }
        catch (Exception ex)
        {
            lastError = ex.Message;
            Log.Write("fetch ERROR " + ex.Message);
        }
        finally { Interlocked.Exchange(ref refreshing, 0); }

        try
        {
            foreach (var w in WidgetManager.GetDefault().GetWidgetInfos())
                Push(w.WidgetContext.Id, w.WidgetContext.Size);
        }
        catch (Exception ex) { Log.Write("GetWidgetInfos failed: " + ex.Message); }
    }

    static void Push(string id, WidgetSize size)
    {
        try
        {
            WidgetManager.GetDefault().UpdateWidget(new WidgetUpdateRequestOptions(id)
            {
                Template = Settings.Load().IsConfigured ? Templates.Status : Templates.SetUp,
                Data = BuildData(size),
            });
        }
        catch (Exception ex) { Log.Write("UpdateWidget failed: " + ex.Message); }
    }

    static string BuildData(WidgetSize size)
    {
        var s = last;
        int max = size switch { WidgetSize.Small => 3, WidgetSize.Medium => 5, _ => 12 };
        var monitors = s?.Monitors ?? new List<MonitorInfo>();

        int down = monitors.Count(m => m.Status == MonitorStatus.Down);
        int pending = monitors.Count(m => m.Status == MonitorStatus.Pending);
        string summary, summaryColor;
        if (s == null) { summary = lastError == null ? "Loading…" : "No data"; summaryColor = "Default"; }
        else if (down > 0) { summary = $"{down} down · {monitors.Count - down} up"; summaryColor = "Attention"; }
        else if (pending > 0) { summary = $"{pending} pending · {monitors.Count - pending} up"; summaryColor = "Warning"; }
        else { summary = $"All {monitors.Count} up"; summaryColor = "Good"; }

        var rows = monitors.Take(max).Select(m => new
        {
            name = m.Name,
            color = m.Status switch
            {
                MonitorStatus.Down => "Attention", MonitorStatus.Up => "Good",
                MonitorStatus.Pending => "Warning", MonitorStatus.Maintenance => "Accent", _ => "Default",
            },
            state = m.Status switch
            {
                MonitorStatus.Down => "DOWN", MonitorStatus.Pending => "pending",
                MonitorStatus.Maintenance => "maint.", MonitorStatus.Unknown => "–",
                _ => m.PingMs is { } p ? p + " ms" : "up",
            },
            uptime = m.Uptime24h is { } u ? (u * 100).ToString(u >= 0.9995 ? "0" : "0.0") + "%" : "",
        }).ToList();

        // Last 2 down events (not on the small size: no room).
        var events = size == WidgetSize.Small ? new List<DownEvent>() : Downtime.Latest(2);
        var now = DateTimeOffset.Now;
        var downRows = events.Select(e => new
        {
            name = e.Name,
            ongoing = e.End == null,
            length = e.End == null
                ? "down for " + (e.Approximate ? "at least " : "") + Span(now - e.Start)
                : "down " + (e.Approximate ? "about " : "") + Span(e.End.Value - e.Start),
            ago = e.End == null ? "now" : Ago(e.Start, now),
        }).ToList();
        string noEvents = size == WidgetSize.Small || events.Count > 0 || s == null ? ""
            : Downtime.WatchingSince() is { } since ? "No down events since " + since.ToLocalTime().ToString("d MMM HH:mm") : "";

        return JsonSerializer.Serialize(new
        {
            downs = downRows,
            showDowns = downRows.Count > 0 || noEvents != "",
            noEvents,
            title = s?.Title ?? "Kuma Status",
            summary,
            summaryColor,
            monitors = rows,
            more = monitors.Count > max ? $"+{monitors.Count - max} more" : "",
            footer = s == null ? "" : "Updated " + s.UpdatedAt.ToLocalTime().ToString("HH:mm"),
            error = lastError ?? "",
        });
    }

    // 45 s -> "under 1 min", 7 min, 2 h 5 min, 3 d 4 h
    static string Span(TimeSpan d)
    {
        if (d.TotalMinutes < 1) return "under 1 min";
        if (d.TotalHours < 1) return $"{(int)d.TotalMinutes} min";
        if (d.TotalDays < 1) return d.Minutes == 0 ? $"{(int)d.TotalHours} h" : $"{(int)d.TotalHours} h {d.Minutes} min";
        return d.Hours == 0 ? $"{(int)d.TotalDays} d" : $"{(int)d.TotalDays} d {d.Hours} h";
    }

    static string Ago(DateTimeOffset t, DateTimeOffset now)
    {
        var d = now - t;
        if (d.TotalMinutes < 1) return "just now";
        if (d.TotalDays < 7) return Span(d) + " ago";
        return t.ToLocalTime().ToString("d MMM");
    }
}

// Adaptive Card templates the Widgets board fills with the data above.
static class Templates
{
    public const string SetUp = """
    {
      "type": "AdaptiveCard",
      "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
      "version": "1.5",
      "body": [
        { "type": "TextBlock", "text": "Kuma Status", "weight": "Bolder", "size": "Medium" },
        { "type": "TextBlock", "text": "Not set up yet. Open Settings to connect to your Uptime Kuma.", "wrap": true }
      ],
      "actions": [ { "type": "Action.Execute", "title": "Settings", "verb": "settings" } ]
    }
    """;

    public const string Status = """
    {
      "type": "AdaptiveCard",
      "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
      "version": "1.5",
      "body": [
        {
          "type": "ColumnSet",
          "columns": [
            { "type": "Column", "width": "stretch", "items": [ { "type": "TextBlock", "text": "${title}", "weight": "Bolder", "wrap": false } ] },
            { "type": "Column", "width": "auto", "items": [ { "type": "TextBlock", "text": "${summary}", "weight": "Bolder", "color": "${summaryColor}" } ] }
          ]
        },
        {
          "type": "ColumnSet",
          "$data": "${monitors}",
          "spacing": "Small",
          "columns": [
            { "type": "Column", "width": "auto", "items": [ { "type": "TextBlock", "text": "●", "color": "${color}" } ] },
            { "type": "Column", "width": "stretch", "items": [ { "type": "TextBlock", "text": "${name}", "wrap": false } ] },
            { "type": "Column", "width": "auto", "items": [ { "type": "TextBlock", "text": "${state}", "color": "${color}", "weight": "Bolder" } ] },
            { "type": "Column", "width": "auto", "items": [ { "type": "TextBlock", "text": "${uptime}", "isSubtle": true } ] }
          ]
        },
        { "type": "TextBlock", "text": "${more}", "isSubtle": true, "size": "Small", "$when": "${more != ''}" },
        { "type": "TextBlock", "text": "Last down events", "weight": "Bolder", "size": "Small", "isSubtle": true, "separator": true, "spacing": "Medium", "$when": "${showDowns}" },
        {
          "type": "ColumnSet",
          "$data": "${downs}",
          "spacing": "None",
          "columns": [
            { "type": "Column", "width": "stretch", "items": [
              { "type": "TextBlock", "text": "${name}", "size": "Small", "wrap": false, "color": "${if(ongoing, 'Attention', 'Default')}" },
              { "type": "TextBlock", "text": "${length}", "size": "Small", "isSubtle": true, "spacing": "None", "wrap": false }
            ] },
            { "type": "Column", "width": "auto", "verticalContentAlignment": "Top", "items": [
              { "type": "TextBlock", "text": "${ago}", "size": "Small", "isSubtle": true, "horizontalAlignment": "Right" }
            ] }
          ]
        },
        { "type": "TextBlock", "text": "${noEvents}", "size": "Small", "isSubtle": true, "spacing": "None", "$when": "${noEvents != ''}" },
        { "type": "TextBlock", "text": "${error}", "color": "Attention", "size": "Small", "wrap": true, "$when": "${error != ''}" },
        { "type": "TextBlock", "text": "${footer}", "isSubtle": true, "size": "Small" }
      ],
      "actions": [
        { "type": "Action.Execute", "title": "Refresh", "verb": "refresh" },
        { "type": "Action.Execute", "title": "Settings", "verb": "settings" }
      ]
    }
    """;
}
