// 1.3: timers, focus sessions and alarms. The rules live here (no Windows APIs, all testable): what's running, what
// rings when, what you can type ("10 min tea", "7:30 pm call home"), what the Timers view says, and the chime's sound.
// Running timers are kept in timers.json, so an update, a restart or a crash never loses one. Repeating alarms are
// settings (Settings > Timers & alarms).
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Glance;

sealed class AlarmSetting
{
    public string Name { get; set; } = "";
    public string Time { get; set; } = "07:00";          // HH:mm
    public List<string> Days { get; set; } = new();      // mon, tue...; none: once, on Date
    public string Date { get; set; } = "";               // yyyy-MM-dd, for a one-time alarm
    public bool On { get; set; } = true;
}

sealed class TimersSetting
{
    public bool Enabled { get; set; } = true;
    public int FocusMinutes { get; set; } = 25;
    public int BreakMinutes { get; set; } = 5;
    public int LongFocusMinutes { get; set; } = 50;
    public int LongBreakMinutes { get; set; } = 10;
    public int SnoozeMinutes { get; set; } = 10;
    public string Sound { get; set; } = "bell";          // bell, chime, beeps, off
    public int Volume { get; set; } = 60;                // percent, on top of Windows' own volume
    public int RingSeconds { get; set; } = 60;           // how long it repeats; 0 = once
    public bool RingInGames { get; set; } = true;        // you set it, so it comes through a full-screen game or video
    public bool Notify { get; set; } = true;             // a notification too, following Settings > Reminders
    public List<AlarmSetting> Alarms { get; set; } = new();

    public static readonly string[] Sounds = { "bell", "chime", "beeps", "off" };

    public void Clean()
    {
        FocusMinutes = Math.Clamp(FocusMinutes, 1, 180);
        BreakMinutes = Math.Clamp(BreakMinutes, 1, 60);
        LongFocusMinutes = Math.Clamp(LongFocusMinutes, 1, 180);
        LongBreakMinutes = Math.Clamp(LongBreakMinutes, 1, 60);
        SnoozeMinutes = Math.Clamp(SnoozeMinutes, 1, 60);
        Volume = Math.Clamp(Volume, 5, 100);
        RingSeconds = Math.Clamp(RingSeconds, 0, 600);
        if (Array.IndexOf(Sounds, Sound) < 0) Sound = "bell";
        Alarms = (Alarms ?? new List<AlarmSetting>()).Where(a => a != null).ToList();
        foreach (AlarmSetting a in Alarms)
        {
            a.Name ??= "";
            a.Time ??= "";
            a.Date ??= "";
            a.Days = (a.Days ?? new List<string>()).Where(d => Array.IndexOf(AlarmClock.DayIds, d) >= 0).Distinct().ToList();
        }
    }
}

// When an alarm from Settings rings next, in this PC's local time.
static class AlarmClock
{
    static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");
    public static readonly string[] DayIds = { "sun", "mon", "tue", "wed", "thu", "fri", "sat" }; // index = DayOfWeek
    public static readonly TimeSpan Late = TimeSpan.FromMinutes(10); // the PC was off or asleep: later than this it's skipped

    static bool TryTime(AlarmSetting a, out TimeSpan tod)
    {
        bool ok = DateTime.TryParseExact(a.Time, new[] { "HH:mm", "H:mm" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime t);
        tod = t.TimeOfDay;
        return ok;
    }

    // The alarm's moment on that date, or null. A time the clocks skip in spring rings an hour later.
    static DateTime? On(AlarmSetting a, DateTime date)
    {
        if (!a.On || !TryTime(a, out TimeSpan tod)) return null;
        bool that = a.Days.Count > 0 ? a.Days.Contains(DayIds[(int)date.DayOfWeek]) : a.Date == date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (!that) return null;
        DateTime t = DateTime.SpecifyKind(date.Date + tod, DateTimeKind.Local);
        return TimeZoneInfo.Local.IsInvalidTime(t) ? t.AddHours(1) : t;
    }

    public static DateTime? Next(AlarmSetting a, DateTime now)
    {
        for (int k = 0; k <= 8; k++)
            if (On(a, now.Date.AddDays(k)) is DateTime t && t > now) return t;
        return null;
    }

    // A one-time alarm rings the next time the clock shows its time: today, or tomorrow when that has passed.
    public static void Arm(AlarmSetting a, DateTime now)
    {
        if (a.Days.Count > 0) { a.Date = ""; return; }
        if (!TryTime(a, out TimeSpan tod)) return;
        a.Date = (now.Date + tod > now ? now.Date : now.Date.AddDays(1)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    // The alarms whose moment came between the two times (never more than ten minutes ago).
    public static List<(AlarmSetting Alarm, DateTime At)> Due(IEnumerable<AlarmSetting> alarms, DateTime fromUtc, DateTime nowUtc)
    {
        var due = new List<(AlarmSetting, DateTime)>();
        if (nowUtc - fromUtc > Late) fromUtc = nowUtc - Late;
        DateTime now = nowUtc.ToLocalTime(), from = fromUtc.ToLocalTime();
        foreach (AlarmSetting a in alarms)
            foreach (DateTime day in from.Date == now.Date ? new[] { now.Date } : new[] { from.Date, now.Date })
                if (On(a, day) is DateTime at && at.ToUniversalTime() is DateTime u && u > fromUtc && u <= nowUtc) due.Add((a, at));
        return due;
    }

    // "Weekdays", "Every day", "Mon, Wed", "Once"
    public static string DaysText(AlarmSetting a)
    {
        if (a.Days.Count == 0) return "Once";
        if (a.Days.Count == 7) return "Every day";
        bool Has(params string[] d) => a.Days.Count == d.Length && d.All(a.Days.Contains);
        if (Has("mon", "tue", "wed", "thu", "fri")) return "Weekdays";
        if (Has("sat", "sun")) return "Weekends";
        return string.Join(", ", new[] { "mon", "tue", "wed", "thu", "fri", "sat", "sun" }.Where(a.Days.Contains).Select(d => char.ToUpperInvariant(d[0]) + d[1..]));
    }

    // "7 AM", "tomorrow 7 AM", "Mon 7 AM"
    public static string When(DateTime at, DateTime now) =>
        (at.Date == now.Date ? "" : at.Date == now.Date.AddDays(1) ? "tomorrow " : at.ToString("ddd ", En)) + Agenda.Time(at);
}

// ------------------------------------------------------------------ what's running

enum TimerKind { Timer, Focus, Break, Alarm }

sealed class TimerItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public TimerKind Kind { get; set; }
    public string Name { get; set; } = "";
    public DateTime EndUtc { get; set; }
    public double Seconds { get; set; }                  // its whole length (for the bar)
    public double PausedLeft { get; set; } = -1;         // seconds left while paused, otherwise -1
    public int NextMinutes { get; set; }                 // a focus session's break, or a break's next session
    public DateTime? RangUtc { get; set; }               // when Glance noticed it had ended: it rings until Done
    public bool Chimed { get; set; }                     // the chime has played, or it ended while the PC slept
    public bool Told { get; set; }                       // the notification went out (or wasn't needed)
    public bool Quiet { get; set; }                      // switched away from while ringing: silent, no longer takes over

    [JsonIgnore] public bool Paused => PausedLeft >= 0;
    [JsonIgnore] public bool Ringing => RangUtc != null;
    public double Left(DateTime utc) => Ringing ? 0 : Paused ? PausedLeft : Math.Max(0, (EndUtc - utc).TotalSeconds);
}

sealed class TimerBook
{
    public const double MaxSeconds = 24 * 3600;
    public const int MaxItems = 12;
    public static readonly TimeSpan Forget = TimeSpan.FromHours(12); // one that rang and was never answered

    public List<TimerItem> Items { get; set; } = new();
    public double SetSeconds { get; set; } = 600;        // the time on the Timers view's digits
    public string FocusDay { get; set; } = "";
    public int FocusCount { get; set; }                  // focus sessions finished that day
    public Dictionary<string, DateTime> Fired { get; set; } = new(); // alarms from Settings that rang lately (no repeat after a restart)
    [JsonIgnore] public string Selected { get; set; }    // the timer the view shows when several run

    static string FilePath => Path.Combine(Paths.DataDir, "timers.json");
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNameCaseInsensitive = true, Converters = { new JsonStringEnumConverter() } };

    public static TimerBook Load()
    {
        try { if (File.Exists(FilePath)) return Parse(File.ReadAllText(FilePath)); }
        catch (Exception ex) { Log.Write("timers: " + ex.Message); }
        return new TimerBook();
    }

    public static TimerBook Parse(string json)
    {
        TimerBook b = JsonSerializer.Deserialize<TimerBook>(json, Json) ?? new TimerBook();
        b.Items = (b.Items ?? new List<TimerItem>()).Where(i => i != null && !string.IsNullOrEmpty(i.Id)).Take(MaxItems).ToList();
        foreach (TimerItem i in b.Items) i.Name ??= "";
        b.Fired ??= new();
        b.FocusDay ??= "";
        b.SetSeconds = double.IsFinite(b.SetSeconds) ? Math.Clamp(b.SetSeconds, 0, MaxSeconds - 1) : 600;
        return b;
    }

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public void Save()
    {
        try
        {
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, ToJson());
            File.Move(tmp, FilePath, true);
        }
        catch (Exception ex) { Log.Write("timers save: " + ex.Message); }
    }

    // ---- what you can do. Each returns false (or null) when there's nothing to do.

    public TimerItem Start(TimerKind kind, string name, double seconds, DateTime utc, int nextMinutes = 0)
    {
        if (seconds < 1 || Items.Count >= MaxItems) return null;
        seconds = Math.Min(seconds, MaxSeconds);
        var t = new TimerItem { Kind = kind, Name = (name ?? "").Trim(), Seconds = seconds, EndUtc = utc.AddSeconds(seconds), NextMinutes = nextMinutes };
        Items.Add(t);
        if (kind != TimerKind.Alarm) Selected = t.Id;
        return t;
    }

    public TimerItem StartFocus(TimersSetting s, bool longer, DateTime utc) =>
        Start(TimerKind.Focus, "", (longer ? s.LongFocusMinutes : s.FocusMinutes) * 60, utc, longer ? s.LongBreakMinutes : s.BreakMinutes);

    // A focus session's break, or the next session after a break; the one that ended goes away.
    public TimerItem StartNext(TimerItem t, DateTime utc)
    {
        if (t == null || t.Kind is not (TimerKind.Focus or TimerKind.Break) || t.NextMinutes < 1) return null;
        Items.Remove(t);
        return Start(t.Kind == TimerKind.Focus ? TimerKind.Break : TimerKind.Focus, "", t.NextMinutes * 60, utc, (int)Math.Max(1, Math.Round(t.Seconds / 60)));
    }

    public TimerItem Find(string id) => id == null ? null : Items.FirstOrDefault(i => i.Id == id);

    public bool Pause(TimerItem t, DateTime utc)
    {
        if (t == null || t.Paused || t.Ringing || t.Kind == TimerKind.Alarm) return false;
        t.PausedLeft = t.Left(utc);
        return true;
    }

    public bool Resume(TimerItem t, DateTime utc)
    {
        if (t == null || !t.Paused) return false;
        t.EndUtc = utc.AddSeconds(t.PausedLeft);
        t.PausedLeft = -1;
        return true;
    }

    // More time: on top of what's left, or from now for one that has ended (a snooze).
    public bool Add(TimerItem t, double seconds, DateTime utc)
    {
        if (t == null) return false;
        if (t.Ringing)
        {
            t.RangUtc = null;
            t.Chimed = t.Told = t.Quiet = false;
            t.Seconds = seconds;
            t.EndUtc = utc.AddSeconds(seconds);
            return true;
        }
        double more = Math.Min(seconds, MaxSeconds - t.Left(utc));
        if (more <= 0) return false;
        if (t.Paused) t.PausedLeft += more; else t.EndUtc = t.EndUtc.AddSeconds(more);
        t.Seconds = Math.Max(t.Seconds + more, t.Left(utc));
        return true;
    }

    public bool Remove(TimerItem t) => t != null && Items.Remove(t);

    // One notch over the hours, minutes or seconds of the time to set (seconds move in fives).
    public void Adjust(int column, int notches)
    {
        double step = column == 0 ? 3600 : column == 1 ? 60 : 5;
        SetSeconds = Math.Clamp(SetSeconds + step * notches, 0, MaxSeconds - 1);
    }

    // Ends what's due and adds the alarms from Settings whose moment came since the last look. Returns the ones that
    // just began ringing. One that ended long ago (the PC slept through it) shows, but makes no sound.
    public List<TimerItem> Update(TimersSetting s, DateTime fromUtc, DateTime utc)
    {
        var rang = new List<TimerItem>();
        foreach (TimerItem t in Items.Where(i => !i.Ringing && !i.Paused && i.EndUtc <= utc).OrderBy(i => i.EndUtc).ToList())
        {
            t.RangUtc = utc;
            t.Chimed = t.Told = utc - t.EndUtc > AlarmClock.Late;
            rang.Add(t);
            if (t.Kind != TimerKind.Focus) continue;
            string day = t.EndUtc.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            FocusCount = FocusDay == day ? FocusCount + 1 : 1;
            FocusDay = day;
        }
        foreach (var (a, at) in AlarmClock.Due(s.Alarms, fromUtc, utc))
        {
            string key = a.Name + "@" + at.ToString("yyyyMMddTHHmm", CultureInfo.InvariantCulture);
            if (Fired.ContainsKey(key)) continue;
            Fired[key] = utc;
            var t = new TimerItem { Kind = TimerKind.Alarm, Name = a.Name.Trim(), EndUtc = at.ToUniversalTime(), RangUtc = utc };
            Items.Add(t);
            rang.Add(t);
        }
        foreach (string k in Fired.Where(kv => (utc - kv.Value).TotalDays > 2).Select(kv => kv.Key).ToList()) Fired.Remove(k);
        Items.RemoveAll(i => i.Ringing && utc - i.RangUtc.Value > Forget);
        return rang;
    }

    public int FocusToday(DateTime now) => FocusDay == now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ? FocusCount : 0;

    // Timers and sessions (not alarms) that haven't ended: running ones by when they end, then paused ones.
    public List<TimerItem> Going(DateTime utc) =>
        Items.Where(i => !i.Ringing && i.Kind != TimerKind.Alarm).OrderBy(i => i.Paused).ThenBy(i => i.Left(utc)).ToList();

    // The one the Timers view is about: whatever rang last, then the one you picked, then the next to end.
    public TimerItem Shown(DateTime utc)
    {
        TimerItem ringing = Items.Where(i => i.Ringing).OrderByDescending(i => i.RangUtc).ThenByDescending(i => i.EndUtc).FirstOrDefault();
        if (ringing != null) return ringing;
        List<TimerItem> going = Going(utc);
        return going.FirstOrDefault(i => i.Id == Selected) ?? going.FirstOrDefault();
    }

    public void SelectNext(DateTime utc)
    {
        List<TimerItem> going = Going(utc);
        if (going.Count < 2) return;
        int at = going.FindIndex(i => i.Id == Shown(utc)?.Id);
        Selected = going[(at + 1) % going.Count].Id;
    }

    // The next alarm: typed on the widget, or from Settings.
    public (DateTime At, string Name)? NextAlarm(TimersSetting s, DateTime now)
    {
        var all = Items.Where(i => i.Kind == TimerKind.Alarm && !i.Ringing).Select(i => (At: i.EndUtc.ToLocalTime(), i.Name)).ToList();
        foreach (AlarmSetting a in s.Alarms)
            if (AlarmClock.Next(a, now) is DateTime at) all.Add((at, a.Name.Trim()));
        return all.Count == 0 ? null : all.OrderBy(x => x.At).First();
    }
}

// ------------------------------------------------------------------ what you can type

sealed record TimerRequest(TimerKind Kind, string Name, double Seconds, DateTime? At = null);

static class TimerText
{
    public const string Help = "10 min tea  ·  1h 30m laundry  ·  5:00  ·  focus 45  ·  7:30 pm call home (an alarm). Enter starts it, Esc closes.";
    const RegexOptions Rx = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    static readonly Regex Clock12 = new(@"^(?:at\s+)?(\d{1,2})(?::(\d{2}))?\s*(a|p)\.?m\b\.?", Rx);
    static readonly Regex ClockAt = new(@"^at\s+(\d{1,2})(?::(\d{2}))?(?![\d:a-z])", Rx);
    static readonly Regex Word = new(@"^(?:at\s+)?(noon|midnight)\b", Rx);
    static readonly Regex Colon = new(@"^(\d{1,3}):([0-5]\d)(?::([0-5]\d))?(?![\d:])", Rx);
    static readonly Regex Unit = new(@"^\s*(?:and\s+)?(\d+(?:\.\d+)?)\s*(hours?|hrs?|h|minutes?|mins?|m|seconds?|secs?|s)(?![a-z])", Rx);
    static readonly Regex TrailingMinutes = new(@"^\s*(\d{1,2})(?![\d:a-z.])", Rx);
    static readonly Regex Bare = new(@"^(\d+(?:\.\d+)?)(?=\s|$)", Rx);
    static readonly HashSet<string> Filler = new(StringComparer.OrdinalIgnoreCase)
        { "set", "a", "an", "the", "start", "timer", "alarm", "for", "at", "of", "in", "me", "to", "please", "remind", "wake", "-", "–", "·" };

    // Reads what was typed. Null with a short reason when it isn't a time.
    public static TimerRequest Parse(string text, TimersSetting s, DateTime now, out string error)
    {
        error = null;
        text = Regex.Replace((text ?? "").Trim(), @"\s+", " ");
        if (text.Length == 0) { error = "Type a time, like 10 min or 7:30 pm."; return null; }

        Match f = Regex.Match(text, @"^(?:start\s+)?focus\b\s*(?:for\s+)?", Rx);
        if (f.Success)
        {
            string left = text[f.Length..];
            if (left.Length == 0) return new TimerRequest(TimerKind.Focus, "", s.FocusMinutes * 60);
            if (Duration(left, out double secs, out string after) && after.Length == 0) return Checked(new TimerRequest(TimerKind.Focus, "", secs), out error);
        }
        // the time first, then its name; or the name first ("tea 10 min", "wake up 7am")
        int at = 0;
        while (at >= 0 && at < text.Length)
        {
            string head = text[..at], tail = text[at..];
            if (Moment(tail, now, out DateTime when, out string rest) && (at == 0 || rest.Length == 0))
                return new TimerRequest(TimerKind.Alarm, Name(at == 0 ? rest : head), 0, when);
            if (Duration(tail, out double seconds, out rest) && (at == 0 || rest.Length == 0))
                return Checked(new TimerRequest(TimerKind.Timer, Name(at == 0 ? rest : head), seconds), out error);
            int space = text.IndexOf(' ', at);
            at = space < 0 ? -1 : space + 1;
        }
        error = "That doesn't look like a time. Try 10 min, 1h 30m, 5:00 or 7:30 pm.";
        return null;
    }

    static TimerRequest Checked(TimerRequest r, out string error)
    {
        error = r.Seconds < 1 ? "That's no time at all." : r.Seconds > TimerBook.MaxSeconds ? "24 hours is the longest a timer can be." : null;
        return error == null ? r : null;
    }

    // A time of day: "7:30 pm", "at 19:30", "at 7" (whichever 7 comes next), "noon".
    static bool Moment(string t, DateTime now, out DateTime when, out string rest)
    {
        when = default;
        rest = "";
        int hour, minute = 0;
        bool either = false;
        Match m = Word.Match(t);
        if (m.Success) hour = m.Groups[1].Value.Equals("noon", StringComparison.OrdinalIgnoreCase) ? 12 : 0;
        else if ((m = Clock12.Match(t)).Success)
        {
            hour = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            if (hour is < 1 or > 12) return false;
            hour = hour % 12 + (m.Groups[3].Value.Equals("p", StringComparison.OrdinalIgnoreCase) ? 12 : 0);
        }
        else if ((m = ClockAt.Match(t)).Success)
        {
            hour = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            if (hour > 23) return false;
            either = hour is >= 1 and <= 12;
        }
        else return false;
        if (m.Groups.Count > 2 && m.Groups[2].Success && !int.TryParse(m.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out minute)) return false;
        if (minute > 59) return false;
        DateTime Next(int h)
        {
            DateTime x = now.Date.AddHours(h).AddMinutes(minute);
            return x > now ? x : x.AddDays(1);
        }
        when = Next(hour);
        if (either && Next((hour + 12) % 24) is DateTime other && other < when) when = other;
        when = DateTime.SpecifyKind(when, DateTimeKind.Local);
        rest = t[m.Length..].Trim();
        return true;
    }

    // A length: "5:00", "1:30:00", "1h 30m", "1h30", "90s", or a plain number of minutes.
    static bool Duration(string t, out double seconds, out string rest)
    {
        seconds = 0;
        rest = "";
        double N(Group g) => double.Parse(g.Value, CultureInfo.InvariantCulture);
        Match m = Colon.Match(t);
        if (m.Success)
        {
            seconds = m.Groups[3].Success ? N(m.Groups[1]) * 3600 + N(m.Groups[2]) * 60 + N(m.Groups[3]) : N(m.Groups[1]) * 60 + N(m.Groups[2]);
            rest = t[m.Length..].Trim();
            return true;
        }
        string left = t;
        bool any = false, hours = false;
        while ((m = Unit.Match(left)).Success)
        {
            char u = char.ToLowerInvariant(m.Groups[2].Value[0]);
            seconds += N(m.Groups[1]) * (u == 'h' ? 3600 : u == 'm' ? 60 : 1);
            hours = u == 'h';
            any = true;
            left = left[m.Length..];
        }
        if (any)
        {
            if (hours && (m = TrailingMinutes.Match(left)).Success) { seconds += N(m.Groups[1]) * 60; left = left[m.Length..]; }
            rest = left.Trim();
            return true;
        }
        if (!(m = Bare.Match(t)).Success) return false;
        seconds = N(m.Groups[1]) * 60;
        rest = t[m.Length..].Trim();
        return true;
    }

    // What's left of the text as a name: "for the pasta" → "pasta", "set a timer for" → nothing.
    static string Name(string t)
    {
        var words = t.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (words.All(Filler.Contains)) return "";
        while (words.Count > 0 && words[0].ToLowerInvariant() is "for" or "to" or "the" or "timer" or "alarm" or "-" or "–" or "·" or ",") words.RemoveAt(0);
        while (words.Count > 0 && words[^1].ToLowerInvariant() is "for" or "in" or "at" or "timer" or "alarm" or "-" or "–" or "·") words.RemoveAt(words.Count - 1);
        string name = string.Join(" ", words).Trim(' ', ',', ':', ';', '-');
        if (name.Length > 40) name = name[..40].TrimEnd();
        return name.Length == 0 ? "" : char.ToUpperInvariant(name[0]) + name[1..];
    }

    // "10 min", "1 h 30 min", "45 s", "5 min 30 s"
    public static string Span(double seconds)
    {
        long t = (long)Math.Round(seconds), h = t / 3600, m = t % 3600 / 60, s = t % 60;
        var parts = new List<string>();
        if (h > 0) parts.Add(h + " h");
        if (m > 0) parts.Add(m + " min");
        if (s > 0 || parts.Count == 0) parts.Add(s + " s");
        return string.Join(" ", parts);
    }
}

// ------------------------------------------------------------------ the Timers view

enum TimerAct { Start, Focus, LongFocus, Pause, Resume, AddFive, Cancel, Done, Snooze, Next }

sealed record TimerButton(TimerAct Act, string Label, bool Primary = false)
{
    public string Key => Act + Label + Primary;
}

static class TimerViews
{
    static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");
    public static readonly TimeSpan HoldEnded = TimeSpan.FromMinutes(10); // how long one that ended keeps the screen

    static string Kind(TimerItem t) => t.Kind switch { TimerKind.Focus => "FOCUS", TimerKind.Break => "BREAK", TimerKind.Alarm => "ALARM", _ => "TIMER" };
    static string EndTime(TimerItem t) => Agenda.Time(t.EndUtc.ToLocalTime());

    // Three faces: a time to set (nothing running), one running (digits, a bar, what else runs), or one that ended.
    public static ViewModel View(Settings s, TimerBook b, DateTime now)
    {
        TimersSetting ts = s.Timers;
        DateTime utc = now.ToUniversalTime();
        var vm = new ViewModel { Id = "timers", Kind = ViewKind.Timers, CanAdd = true, Buttons = new List<TimerButton>() };
        TimerItem t = b.Shown(utc);
        if (t == null) return Idle(vm, ts, b, now, s.PrivacyBlur);
        vm.TimerId = t.Id;

        if (t.Ringing)
        {
            vm.Ringing = true;
            vm.Claim = !t.Quiet && utc - t.RangUtc.Value < HoldEnded;
            vm.Fade = t.Id + "|done";
            vm.Title = Kind(t);
            vm.Big = t.Kind switch { TimerKind.Alarm => EndTime(t).ToUpperInvariant(), TimerKind.Focus => "FOCUS DONE", TimerKind.Break => "BREAK OVER", _ => "TIME'S UP" };
            vm.Detail = s.PrivacyBlur ? "" : t.Name;
            string foot = t.Kind == TimerKind.Alarm ? t.EndUtc.ToLocalTime().ToString("dddd, MMMM d", En).ToUpperInvariant() : "ENDED " + EndTime(t).ToUpperInvariant();
            int focus = b.FocusToday(now), more = b.Items.Count(i => i.Ringing) - 1;
            if (t.Kind == TimerKind.Focus && focus > 0) foot += "  ·  " + focus + (focus == 1 ? " SESSION TODAY" : " SESSIONS TODAY");
            if (more > 0) foot += "  ·  +" + more + " MORE";
            vm.Footer = foot;
            switch (t.Kind)
            {
                case TimerKind.Alarm:
                    vm.Buttons.Add(new(TimerAct.Done, "STOP", true));
                    vm.Buttons.Add(new(TimerAct.Snooze, "SNOOZE " + ts.SnoozeMinutes + " MIN"));
                    break;
                case TimerKind.Focus when t.NextMinutes > 0:
                    vm.Buttons.Add(new(TimerAct.Next, t.NextMinutes + " MIN BREAK", true));
                    vm.Buttons.Add(new(TimerAct.Done, "DONE"));
                    break;
                case TimerKind.Break when t.NextMinutes > 0:
                    vm.Buttons.Add(new(TimerAct.Next, "FOCUS " + t.NextMinutes, true));
                    vm.Buttons.Add(new(TimerAct.Done, "DONE"));
                    break;
                default:
                    vm.Buttons.Add(new(TimerAct.Done, "DONE", true));
                    vm.Buttons.Add(new(TimerAct.AddFive, "+5 MIN"));
                    break;
            }
            return vm;
        }

        double left = t.Left(utc);
        long total = (long)Math.Ceiling(left); // never 0:00 before it ends
        vm.Title = t.Name.Length > 0 && !s.PrivacyBlur ? t.Name.ToUpperInvariant() : Kind(t);
        vm.Values = total >= 3600
            ? new[] { (total / 3600).ToString("00"), (total % 3600 / 60).ToString("00"), (total % 60).ToString("00") }
            : new[] { (total / 60).ToString("00"), (total % 60).ToString("00") };
        vm.Fade = t.Id + "|" + vm.Values.Length;
        vm.Progress = t.Seconds > 0 ? (float)Math.Clamp(left / t.Seconds, 0, 1) : 0;
        vm.Paused = t.Paused;
        vm.Running = !t.Paused;
        vm.LastMinute = !t.Paused && left <= 60 && t.Seconds > 60;
        vm.Buttons.Add(t.Paused ? new(TimerAct.Resume, "RESUME", true) : new(TimerAct.Pause, "PAUSE", true));
        vm.Buttons.Add(new(TimerAct.AddFive, "+5 MIN"));
        vm.Buttons.Add(new(TimerAct.Cancel, t.Kind == TimerKind.Timer ? "CANCEL" : "END"));
        vm.Footer = t.Paused ? "PAUSED" : "ENDS " + EndTime(t).ToUpperInvariant();
        List<TimerItem> others = b.Going(utc).Where(i => i != t).ToList();
        vm.Others = others.Count;
        if (others.Count > 0)
        {
            TimerItem o = others[0];
            vm.Footer += "  ·  ALSO " + (o.Name.Length > 0 && !s.PrivacyBlur ? o.Name.ToUpperInvariant() : Kind(o)) + (o.Paused ? ", PAUSED" : ", " + EndTime(o).ToUpperInvariant()) +
                         (others.Count > 1 ? "  ·  +" + (others.Count - 1) : "");
        }
        return vm;
    }

    static ViewModel Idle(ViewModel vm, TimersSetting ts, TimerBook b, DateTime now, bool blur)
    {
        long set = (long)Math.Round(b.SetSeconds);
        vm.Fade = "idle";
        vm.Title = "TIMER";
        vm.CanSet = true;
        vm.Values = new[] { (set / 3600).ToString("00"), (set % 3600 / 60).ToString("00"), (set % 60).ToString("00") };
        vm.Labels = new[] { "HOURS", "MINUTES", "SECONDS" };
        vm.Buttons.Add(new(TimerAct.Start, "START", true));
        vm.Buttons.Add(new(TimerAct.Focus, "FOCUS " + ts.FocusMinutes));
        if (ts.LongFocusMinutes != ts.FocusMinutes) vm.Buttons.Add(new(TimerAct.LongFocus, "FOCUS " + ts.LongFocusMinutes));
        int focus = b.FocusToday(now);
        if (b.NextAlarm(ts, now) is { } next && next.At - now < TimeSpan.FromDays(7))
            vm.Footer = "ALARM " + AlarmClock.When(next.At, now).ToUpperInvariant() + (next.Name.Length > 0 && !blur ? "  ·  " + next.Name.ToUpperInvariant() : "");
        else if (focus > 0) vm.Footer = focus + (focus == 1 ? " FOCUS SESSION TODAY" : " FOCUS SESSIONS TODAY");
        else vm.Footer = "SCROLL OVER THE NUMBERS TO SET THEM";
        return vm;
    }

    // Home's line: what's running ("Tea  ·  ends 3:45 PM"; the end, so it changes once and not every second), what
    // ended and wasn't answered, or an alarm within two hours. Null when there's nothing to say.
    public static HomeLine Line(Settings s, TimerBook b, DateTime now)
    {
        if (b == null || !s.Timers.Enabled) return null;
        TimerItem t = b.Shown(now.ToUniversalTime());
        if (t != null)
        {
            string name = t.Name.Length > 0 && !s.PrivacyBlur ? t.Name + "  ·  " : "";
            string text = t.Ringing ? name + (t.Kind == TimerKind.Alarm ? EndTime(t) : "Ended " + EndTime(t)) : t.Paused ? name + "Paused, " + TimerText.Span(t.Left(now.ToUniversalTime())) + " left" : name + (name.Length > 0 ? "ends " : "Ends ") + EndTime(t);
            return new HomeLine(Kind(t), text, "timers", t.Ringing);
        }
        if (b.NextAlarm(s.Timers, now) is { } next && next.At - now <= TimeSpan.FromHours(2))
            return new HomeLine("ALARM", AlarmClock.When(next.At, now) + (next.Name.Length > 0 && !s.PrivacyBlur ? "  ·  " + next.Name : ""), "timers");
        return null;
    }

    // The notification when one ends: its two lines and its buttons (what a click sends back).
    public static (string Title, string Body, (string Label, TimerAct Act)[] Buttons) Toast(TimerItem t, TimersSetting s)
    {
        string named = t.Name.Length > 0 ? t.Name : null;
        return t.Kind switch
        {
            TimerKind.Alarm => (named ?? "Alarm", EndTime(t), new[] { ("Stop", TimerAct.Done), ("Snooze " + s.SnoozeMinutes + " min", TimerAct.Snooze) }),
            TimerKind.Focus => ("Focus done", "Time for a break.", new[] { (t.NextMinutes + " min break", TimerAct.Next), ("Done", TimerAct.Done) }),
            TimerKind.Break => ("Break over", "Ready for the next session?", new[] { ("Focus " + t.NextMinutes, TimerAct.Next), ("Done", TimerAct.Done) }),
            _ => (named ?? "Time's up", (named != null ? "Time's up  ·  " : "") + TimerText.Span(t.Seconds) + " timer", new[] { ("Done", TimerAct.Done), ("+5 min", TimerAct.AddFive) }),
        };
    }
}

// ------------------------------------------------------------------ the chime

// Short, soft sounds made here (no sound files): a few notes that fade out, as a 16-bit mono WAV.
static class Chime
{
    const int Rate = 44100;

    public static double Length(string sound) => sound == "beeps" ? 1.0 : 2.2;

    public static byte[] Wav(string sound, int volume)
    {
        // frequency, start and fade time (seconds) of each note
        (double Hz, double At, double Fade)[] notes = sound switch
        {
            "chime" => new[] { (523.25, 0.0, 0.55), (659.25, 0.17, 0.55), (783.99, 0.34, 0.7) },
            "beeps" => new[] { (987.77, 0.0, 0.0), (987.77, 0.16, 0.0), (987.77, 0.32, 0.0), (987.77, 0.48, 0.0) },
            _ => new[] { (783.99, 0.0, 0.6), (1046.5, 0.3, 0.75) },
        };
        int n = (int)(Rate * Length(sound));
        var mix = new double[n];
        foreach (var (hz, at, fade) in notes)
        {
            int from = (int)(at * Rate), len = fade == 0 ? (int)(0.09 * Rate) : n - from;
            for (int i = 0; i < len && from + i < n; i++)
            {
                double t = i / (double)Rate, attack = Math.Min(1, t / 0.006);
                double env = fade == 0 ? attack * Math.Min(1, (len - i) / (0.012 * Rate)) : attack * Math.Exp(-t / fade * 2.2);
                double w = 2 * Math.PI * hz * t;
                mix[from + i] += env * (Math.Sin(w) + (fade == 0 ? 0.12 : 0.3) * Math.Sin(2 * w) + (fade == 0 ? 0 : 0.1 * Math.Exp(-t * 6) * Math.Sin(3.01 * w)));
            }
        }
        // ends in silence, and the loudest moment sits at the chosen volume
        int tail = (int)(0.05 * Rate);
        for (int i = 0; i < tail; i++) mix[n - 1 - i] *= i / (double)tail;
        double peak = Math.Max(1e-9, mix.Max(v => Math.Abs(v))), gain = 0.85 * Math.Pow(Math.Clamp(volume, 0, 100) / 100.0, 1.6) / peak;

        using var ms = new MemoryStream(44 + n * 2);
        using var w2 = new BinaryWriter(ms);
        w2.Write("RIFF"u8); w2.Write(36 + n * 2); w2.Write("WAVEfmt "u8); w2.Write(16);
        w2.Write((short)1); w2.Write((short)1); w2.Write(Rate); w2.Write(Rate * 2); w2.Write((short)2); w2.Write((short)16);
        w2.Write("data"u8); w2.Write(n * 2);
        foreach (double v in mix) w2.Write((short)Math.Round(v * gain * short.MaxValue));
        w2.Flush();
        return ms.ToArray();
    }
}

// ------------------------------------------------------------------ buttons on a notification

// A notification button opens cars-glance:timer/<what>/<id>; that starts CarsGlance.exe, which leaves the command in
// a file for the running widget. Only these four things, and only for a timer whose id you already have.
static class TimerCommands
{
    public const string Scheme = "cars-glance";
    static readonly TimerAct[] Allowed = { TimerAct.Done, TimerAct.Snooze, TimerAct.Next, TimerAct.AddFive };
    static string FilePath => Path.Combine(Paths.DataDir, "timer-commands.txt");

    public static string Link(TimerAct act, string id) => Scheme + ":timer/" + act.ToString().ToLowerInvariant() + "/" + id;

    public static bool TryParse(string link, out TimerAct act, out string id)
    {
        act = default;
        id = null;
        Match m = Regex.Match(link ?? "", "^" + Scheme + ":/{0,2}timer/([a-z]+)/([0-9a-f]{32})/?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!m.Success || !Enum.TryParse(m.Groups[1].Value, true, out act) || Array.IndexOf(Allowed, act) < 0) return false;
        id = m.Groups[2].Value.ToLowerInvariant();
        return true;
    }

    public static bool Send(string link)
    {
        if (!TryParse(link, out TimerAct act, out string id)) return false;
        try { File.AppendAllText(FilePath, Link(act, id) + "\n"); return true; }
        catch (Exception ex) { Log.Write("timer command: " + ex.Message); return false; }
    }

    // What's waiting, and empties it.
    public static List<(TimerAct Act, string Id)> Take()
    {
        var list = new List<(TimerAct, string)>();
        try
        {
            if (!File.Exists(FilePath)) return list;
            foreach (string line in File.ReadAllLines(FilePath))
                if (TryParse(line.Trim(), out TimerAct act, out string id)) list.Add((act, id));
            File.Delete(FilePath);
        }
        catch (Exception ex) { Log.Write("timer command: " + ex.Message); }
        return list;
    }
}
