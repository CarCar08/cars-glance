// 1.1: notifications when the desktop is covered and the morning briefing. The rules live here (testable);
// showing a Windows notification and watching for the morning are in Glance\Notify.cs and the engine.
using System.Globalization;
using System.Text.Json;

namespace Glance;

sealed class NotificationSetting
{
    public string When { get; set; } = "covered"; // covered: only while windows cover Glance; always; off
    public int EventMinutes { get; set; } = 10;    // remind this long before an event
    public bool Tasks { get; set; } = true;        // Todoist tasks with a time, when they're due
    public bool QuietInGames { get; set; } = true; // none while a full-screen game or video is in front
}

sealed class BriefingSetting
{
    public bool Enabled { get; set; } = true;
    public int Minutes { get; set; } = 10;         // how long it stays up (a click or a scroll ends it sooner)
    public bool Notify { get; set; } = true;       // also as a notification when Glance is covered
}

// What Glance remembers between runs that isn't a setting: the day of the last briefing and which reminders
// went out (so a restart doesn't repeat them). %LOCALAPPDATA%\CARS Glance\state.json
sealed class GlanceState
{
    public string LastBriefing { get; set; } = "";
    public Dictionary<string, DateTime> Notified { get; set; } = new();
    // 1.2: weather alerts by WeatherAlert.Keys ("event|id"), with when each ends (UTC): the ones seen ("Got it", or a
    // switch away: they no longer take over the screen) and the warnings a notification went out for.
    public Dictionary<string, DateTime> AlertsSeen { get; set; } = new();
    public Dictionary<string, DateTime> AlertsNotified { get; set; } = new();
    public List<string> PriceLines { get; set; } = new(); // 1.4: price lines already told (PriceAlerts)

    public static bool Has(Dictionary<string, DateTime> book, WeatherAlert a) => a.Keys.Any(book.ContainsKey);

    // Records the alert under all its keys; true when that added something (worth saving).
    public static bool Mark(Dictionary<string, DateTime> book, WeatherAlert a)
    {
        bool added = false;
        DateTime until = a.Until.ToUniversalTime();
        foreach (string k in a.Keys)
            if (!book.TryGetValue(k, out DateTime old) || old < until) { book[k] = until; added = true; }
        return added;
    }

    static string FilePath => Path.Combine(Paths.DataDir, "state.json");
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    public static GlanceState Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                GlanceState s = JsonSerializer.Deserialize<GlanceState>(File.ReadAllText(FilePath), Json);
                if (s != null) { s.Notified ??= new(); s.AlertsSeen ??= new(); s.AlertsNotified ??= new(); s.PriceLines ??= new(); s.LastBriefing ??= ""; return s; }
            }
        }
        catch { }
        return new GlanceState();
    }

    public void Save()
    {
        try
        {
            Prune(DateTime.UtcNow);
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
            File.Move(tmp, FilePath, true);
        }
        catch { }
    }

    public void Prune(DateTime utcNow)
    {
        foreach (string k in Notified.Where(kv => (utcNow - kv.Value).TotalDays > 2).Select(kv => kv.Key).ToList()) Notified.Remove(k);
        foreach (Dictionary<string, DateTime> book in new[] { AlertsSeen, AlertsNotified })
            foreach (string k in book.Where(kv => (utcNow - kv.Value).TotalDays > 1).Select(kv => kv.Key).ToList()) book.Remove(k);
    }
}

static class Reminders
{
    static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");

    public static string Key(AgendaItem i) =>
        (i.Source == AgendaSource.Calendar ? "e:" : "t:") + i.Id + "@" + i.Start.ToString("yyyyMMddTHHmm", CultureInfo.InvariantCulture);

    // The timed events and tasks whose reminder is due now and hasn't gone out: an event from EventMinutes before
    // its start until 2 minutes after, a task from its time until 2 minutes after. All-day items never remind.
    public static List<AgendaItem> Due(NotificationSetting n, List<AgendaItem> merged, DateTime now, IReadOnlyDictionary<string, DateTime> sent)
    {
        var due = new List<AgendaItem>();
        if (n == null || n.When == "off" || merged == null) return due;
        foreach (AgendaItem i in merged)
        {
            if (!i.HasTime || i.AllDay) continue;
            if (i.Source == AgendaSource.Todoist && !n.Tasks) continue;
            int lead = i.Source == AgendaSource.Calendar ? n.EventMinutes : 0;
            if (now < i.Start.AddMinutes(-lead) || now > i.Start.AddMinutes(2)) continue;
            if (sent != null && sent.ContainsKey(Key(i))) continue;
            due.Add(i);
        }
        return due.OrderBy(i => i.Start).ToList();
    }

    // Whether a notification may show: "covered" needs Glance out of sight; games and videos can keep it quiet.
    // urgent (an extreme weather warning, like a tornado warning) comes through even during games.
    public static bool Allowed(NotificationSetting n, bool panelVisible, bool fullScreenInFront, bool urgent = false) =>
        n != null && n.When != "off" && !(n.QuietInGames && fullScreenInFront && !urgent) && (n.When == "always" || !panelVisible);

    // Held back only because a game or video is in front (a weather warning waits for it to end).
    public static bool HeldByGame(NotificationSetting n, bool fullScreenInFront, bool urgent) =>
        n != null && n.When != "off" && n.QuietInGames && fullScreenInFront && !urgent;

    // A weather warning as a notification: "Tornado Warning" / "Until 4:45 PM · Tornado. Take cover now…"
    public static (string Title, string Body) AlertText(WeatherAlert a, DateTime now) =>
        (a.Event, Alerts.When(a, now) + "\n" + Alerts.Summary(a));

    // The notification's two lines for an event or a task.
    public static (string Title, string Body) Text(AgendaItem i, DateTime now)
    {
        if (i.Source == AgendaSource.Todoist)
        {
            string group = string.IsNullOrWhiteSpace(i.Group) || i.Group.Equals("Inbox", StringComparison.OrdinalIgnoreCase) ? "" : "  ·  " + i.Group;
            return (i.Title, "Due " + Agenda.Time(i.Start) + group);
        }
        int mins = (int)Math.Ceiling((i.Start - now).TotalMinutes);
        string when = mins <= 0 ? "Now" : mins == 1 ? "In 1 minute" : "In " + mins + " minutes";
        string place = string.IsNullOrWhiteSpace(i.Where) ? "" : "  ·  " + i.Where;
        return (i.Title, when + "  ·  " + Agenda.Range(i) + place);
    }

    // The morning briefing as a notification: "41° Partly cloudy · 3 events, first at 9 AM · 4 tasks due".
    public static string BriefingText(ViewModel briefing) =>
        briefing?.Lines == null || briefing.Lines.Count == 0 ? "All quiet today."
            : string.Join("\n", briefing.Lines.Select(l => char.ToUpperInvariant(l.Label[0]) + l.Label[1..].ToLowerInvariant() + ":  " + l.Text));

    public static string Today(DateTime now) => now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
