using System.Text.Json;

namespace KumaStatusWidget;

// One stretch of time a monitor was down. End is null while it is still down.
// Approximate is true when the widget wasn't checking for a while around the start or the end
// (PC off or asleep), so the real time lies somewhere in that gap.
record DownEvent(string Name, DateTimeOffset Start, DateTimeOffset? End, bool Approximate);

// Uptime Kuma's API key access (/metrics) only gives the current status, with no history, so the
// widget keeps its own: after each check it compares every monitor with the previous check and
// records when one goes down and when it comes back. Saved next to the settings.
static class Downtime
{
    const int Keep = 50;                                   // events kept on disk
    static readonly TimeSpan Gap = TimeSpan.FromMinutes(5); // longer without a check = not watched

    class State
    {
        public DateTimeOffset FirstCheck { get; set; }
        public DateTimeOffset LastCheck { get; set; }
        public Dictionary<string, bool> Down { get; set; } = new();
        public List<DownEvent> Events { get; set; } = new();
    }

    static readonly object Gate = new();
    static State? cache;

    static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "KumaStatusWidget", "downtime.json");

    static State Load()
    {
        if (cache != null) return cache;
        try { cache = JsonSerializer.Deserialize<State>(File.ReadAllText(FilePath)); } catch { }
        return cache ??= new State();
    }

    static void Save(State s)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(s));
            File.Move(tmp, FilePath, true);
        }
        catch (Exception ex) { Log.Write("downtime save failed: " + ex.Message); }
    }

    // Called after every successful check.
    public static void Record(KumaSnapshot snap)
    {
        lock (Gate)
        {
            var s = Load();
            var now = snap.UpdatedAt;
            bool unwatched = s.LastCheck != default && now - s.LastCheck > Gap;
            var seen = new HashSet<string>();

            foreach (var m in snap.Monitors)
            {
                seen.Add(m.Name);
                // Pending (Kuma retrying) and maintenance don't open or close an event.
                if (m.Status is MonitorStatus.Pending or MonitorStatus.Maintenance or MonitorStatus.Unknown) continue;
                bool down = m.Status == MonitorStatus.Down;
                int open = s.Events.FindLastIndex(e => e.Name == m.Name && e.End == null);
                if (down && open < 0)
                {
                    // Down now. If it was seen up at a recent check, it went down in the last minute;
                    // otherwise (first check, or the PC was off) it may have started earlier.
                    bool knownUp = s.Down.TryGetValue(m.Name, out var d) && !d;
                    s.Events.Add(new DownEvent(m.Name, now, null, unwatched || !knownUp));
                }
                else if (!down && open >= 0)
                {
                    s.Events[open] = s.Events[open] with { End = now, Approximate = s.Events[open].Approximate || unwatched };
                }
                s.Down[m.Name] = down;
            }

            // Monitors deleted or renamed in Kuma: close what they left open.
            for (int i = 0; i < s.Events.Count; i++)
                if (s.Events[i].End == null && !seen.Contains(s.Events[i].Name))
                    s.Events[i] = s.Events[i] with { End = now, Approximate = true };
            foreach (var gone in s.Down.Keys.Where(k => !seen.Contains(k)).ToList()) s.Down.Remove(gone);

            if (s.Events.Count > Keep) s.Events.RemoveRange(0, s.Events.Count - Keep);
            if (s.FirstCheck == default) s.FirstCheck = now;
            s.LastCheck = now;
            Save(s);
        }
    }

    public static List<DownEvent> Latest(int n)
    {
        lock (Gate)
            return Load().Events.OrderByDescending(e => e.Start).Take(n).ToList();
    }

    // When the widget started keeping this history (null before the first check).
    public static DateTimeOffset? WatchingSince()
    {
        lock (Gate)
            return Load().FirstCheck == default ? null : Load().FirstCheck;
    }
}
