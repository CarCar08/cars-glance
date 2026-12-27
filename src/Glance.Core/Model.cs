// Settings, views and the rules that pick which view is on screen.
using System.Drawing;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Glance;

// Where Glance keeps its own files: %LOCALAPPDATA%\CARS Glance (settings, caches, logs, downloaded updates).
// Never the install folder, which an update replaces whole. GLANCE_DATA_DIR overrides it (tests, dev runs).
static class Paths
{
    public const string FolderName = "CARS Glance";
    static string dataDir;

    public static string DataDir
    {
        get
        {
            if (dataDir != null) return dataDir;
            string dir = Environment.GetEnvironmentVariable("GLANCE_DATA_DIR");
            if (string.IsNullOrWhiteSpace(dir))
                dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), FolderName);
            try { Directory.CreateDirectory(dir); } catch { }
            return dataDir = dir;
        }
        set => dataDir = value;
    }

    public static string AppDir => AppContext.BaseDirectory.TrimEnd('\\', '/');
    public static string SettingsFile => Path.Combine(DataDir, "settings.json");
    public static string DefaultSettingsFile => Path.Combine(AppDir, "settings.default.json");
    public static string LogsDir => Path.Combine(DataDir, "logs");
    public static string QuitFlag => Path.Combine(DataDir, "quit.flag");
    public static string HintFlag => Path.Combine(DataDir, "hint-seen.flag"); // the first-run "how to use it" pill was seen
}

// A small rotating log: logs\glance.log, moved to glance.1.log at 512 KB (two files at most).
static class Log
{
    static readonly object Gate = new();

    public static string File => Path.Combine(Paths.LogsDir, "glance.log");

    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Paths.LogsDir);
                var info = new FileInfo(File);
                if (info.Exists && info.Length > 512 * 1024)
                {
                    string old = Path.Combine(Paths.LogsDir, "glance.1.log");
                    System.IO.File.Copy(File, old, true);
                    System.IO.File.WriteAllText(File, "");
                }
                System.IO.File.AppendAllText(File, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + message + Environment.NewLine);
            }
        }
        catch { }
    }
}

// ------------------------------------------------------------------ settings

sealed class WeatherSetting
{
    public bool Enabled { get; set; } = true;
    public string Place { get; set; } = "";
    public double? Latitude { get; set; }   // city level is plenty: Glance never needs a street address
    public double? Longitude { get; set; }
    public bool Fahrenheit { get; set; } = true;
    public bool ForecastView { get; set; } = true;   // 1.2: the Forecast view (the next 12 hours and 5 days)
    public bool RainSoon { get; set; } = true;       // "Rain in about 20 min" on Home and the Forecast
    public bool AirQuality { get; set; } = true;     // the US air quality index (Open-Meteo's air quality service)
    public bool Alerts { get; set; } = true;         // US National Weather Service watches and warnings
    public bool AlertNotify { get; set; } = true;    // a notification when a warning is issued
    [JsonIgnore] public bool HasLocation => Latitude is double la && Longitude is double lo && Math.Abs(la) <= 90 && Math.Abs(lo) <= 180;
}

sealed class CountdownSetting
{
    public string Name { get; set; } = "";
    public string At { get; set; } = "";
    public bool Pinned { get; set; }
    public string DoneText { get; set; } = "IT'S TIME";
    public double ShowDoneHours { get; set; } = 24;
    [JsonIgnore] public DateTime AtLocal;
    [JsonIgnore] public bool Valid;
}

sealed class NowPlayingSetting
{
    public bool Enabled { get; set; } = true;
    public List<string> Apps { get; set; } = new();   // matched against the app's Windows media ID; empty = any player
    public double KeepAfterPauseMinutes { get; set; } = 5;
}

// How the panel looks and where it sits (1.0).
sealed class AppearanceSetting
{
    public string Accent { get; set; } = "#3D8BFF";     // titles, the Now and overdue marks, pills
    public int Glass { get; set; } = 40;                 // how dark the glass is, 0 (clear) to 100
    public int Size { get; set; } = 100;                 // percent of the normal size, 70 to 160 (text grows with it)
    public string Position { get; set; } = "center";     // center, top, bottom, top-left, top-right, bottom-left, bottom-right
    public List<string> HiddenDisplays { get; set; } = new(); // Windows display names that don't get a panel

    public static readonly string[] Positions = { "center", "top", "bottom", "top-left", "top-right", "bottom-left", "bottom-right" };

    [JsonIgnore]
    public Color AccentColor
    {
        get
        {
            string h = (Accent ?? "").Trim().TrimStart('#');
            return h.Length == 6 && int.TryParse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int v)
                ? Color.FromArgb(255, (v >> 16) & 255, (v >> 8) & 255, v & 255)
                : Color.FromArgb(255, 61, 139, 255);
        }
    }
}

sealed class AccessibilitySetting
{
    public string ReduceMotion { get; set; } = "system"; // system (follows Windows' animation effects), on, off
    public bool HighContrast { get; set; }               // solid dark glass and full-strength text
}

sealed class Settings
{
    public bool Use24HourClock { get; set; }
    public int ManualViewMinutes { get; set; } = 5;
    public string FirstView { get; set; } = "home";      // the view shown when nothing else claims the screen: home or clock
    public bool ShowClockView { get; set; }              // with Home first: also keep the big clock as its own view
    public List<string> ViewOrder { get; set; } = new() { "nextup", "agenda", "forecast", "nowplaying", "countdowns", "timers", "markets", "portfolio", "clock" };
    public bool QuietOnBattery { get; set; } = true;     // on battery saver: no animations
    public bool CheckForUpdates { get; set; } = true;
    public AppearanceSetting Appearance { get; set; } = new();
    public AccessibilitySetting Accessibility { get; set; } = new();
    public WeatherSetting Weather { get; set; } = new();
    public NowPlayingSetting NowPlaying { get; set; } = new();
    public AgendaSetting Agenda { get; set; } = new();
    public NotificationSetting Notifications { get; set; } = new();
    public BriefingSetting Briefing { get; set; } = new();
    public TimersSetting Timers { get; set; } = new();   // 1.3: timers, focus sessions, alarms
    public MarketsSetting Markets { get; set; } = new(); // 1.4: watchlist, price lines, the Coinbase view
    public bool PrivacyBlur { get; set; }                // names and amounts stay off the panel
    public List<CountdownSetting> Countdowns { get; set; } = new();

    public static string FilePath => Paths.SettingsFile;
    public static readonly string[] DefaultOrder = { "nextup", "agenda", "forecast", "nowplaying", "countdowns", "timers", "markets", "portfolio", "clock" };

    static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static Settings Parse(string json)
    {
        Settings s = JsonSerializer.Deserialize<Settings>(json, Json) ?? new Settings();
        s.Weather ??= new WeatherSetting();
        s.NowPlaying ??= new NowPlayingSetting();
        s.NowPlaying.Apps ??= new List<string>();
        s.Agenda ??= new AgendaSetting();
        s.Agenda.NextUpMinutes = Math.Clamp(s.Agenda.NextUpMinutes, 1, 120);
        s.Agenda.NextUpHoldMinutes = Math.Clamp(s.Agenda.NextUpHoldMinutes, 0, 60);
        s.Agenda.HiddenCalendars ??= new List<string>();
        s.Agenda.Feeds = (s.Agenda.Feeds ?? new List<CalendarFeed>()).Where(f => f != null && Ics.NormalizeUrl(f.Url) != null).ToList();
        foreach (CalendarFeed f in s.Agenda.Feeds) { f.Name ??= ""; f.Color ??= ""; }
        s.Agenda.TomorrowFromHour = Math.Clamp(s.Agenda.TomorrowFromHour, 0, 23);
        s.Notifications ??= new NotificationSetting();
        if (s.Notifications.When is not ("always" or "off")) s.Notifications.When = "covered";
        s.Notifications.EventMinutes = Math.Clamp(s.Notifications.EventMinutes, 0, 120);
        s.Briefing ??= new BriefingSetting();
        s.Briefing.Minutes = Math.Clamp(s.Briefing.Minutes, 1, 60);
        s.Timers ??= new TimersSetting();
        s.Timers.Clean();
        s.Markets ??= new MarketsSetting();
        s.Markets.Clean();
        s.Countdowns ??= new List<CountdownSetting>();
        foreach (CountdownSetting c in s.Countdowns)
        {
            c.Valid = !string.IsNullOrWhiteSpace(c.Name) &&
                      DateTime.TryParseExact(c.At, new[] { "yyyy-MM-ddTHH:mm", "yyyy-MM-dd HH:mm", "yyyy-MM-dd" },
                          CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out c.AtLocal);
            if (c.Valid) c.AtLocal = DateTime.SpecifyKind(c.AtLocal, DateTimeKind.Local);
            if (string.IsNullOrWhiteSpace(c.DoneText)) c.DoneText = "IT'S TIME";
        }
        s.ManualViewMinutes = Math.Clamp(s.ManualViewMinutes, 1, 240);
        s.FirstView = s.FirstView == "clock" ? "clock" : "home";
        s.Appearance ??= new AppearanceSetting();
        s.Appearance.Glass = Math.Clamp(s.Appearance.Glass, 0, 100);
        s.Appearance.Size = Math.Clamp(s.Appearance.Size, 70, 160);
        if (Array.IndexOf(AppearanceSetting.Positions, s.Appearance.Position) < 0) s.Appearance.Position = "center";
        s.Appearance.HiddenDisplays ??= new List<string>();
        s.Accessibility ??= new AccessibilitySetting();
        if (s.Accessibility.ReduceMotion is not ("on" or "off")) s.Accessibility.ReduceMotion = "system";
        var order = new List<string>();
        foreach (string v in s.ViewOrder ?? new List<string>())
            if (Array.IndexOf(DefaultOrder, v) >= 0 && !order.Contains(v)) order.Add(v);
        foreach (string v in DefaultOrder)
        {
            if (order.Contains(v)) continue;
            // a view added in an update joins its neighbour (1.2's forecast after the agenda, 1.3's timers after the
            // countdowns, 1.4's markets after the timers); anything else missing goes last
            int after = order.IndexOf(v switch { "forecast" => "agenda", "timers" => "countdowns", "markets" => "timers", "portfolio" => "markets", _ => "" });
            if (after >= 0) order.Insert(after + 1, v);
            else order.Add(v);
        }
        s.ViewOrder = order;
        return s;
    }

    static readonly JsonSerializerOptions WriteJson = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public string ToJson() => JsonSerializer.Serialize(this, WriteJson);

    // Writes settings.json atomically (a temporary file, then a replace), so the widget never reads half a file.
    public static bool Save(Settings s)
    {
        try
        {
            string file = FilePath, tmp = file + ".tmp";
            File.WriteAllText(tmp, s.ToJson());
            if (File.Exists(file)) File.Replace(tmp, file, null);
            else File.Move(tmp, file);
            return true;
        }
        catch (Exception ex) { Log.Write("settings save: " + ex.Message); return false; }
    }

    // settings.json in the data folder; created from the install folder's settings.default.json the first time.
    public static Settings Load()
    {
        try
        {
            string file = FilePath;
            if (!File.Exists(file))
            {
                string def = Paths.DefaultSettingsFile;
                if (File.Exists(def)) File.Copy(def, file);
            }
            if (File.Exists(file)) return Parse(File.ReadAllText(file));
        }
        catch (Exception ex) { Log.Write("settings: " + ex.Message); }
        return null;
    }
}

// ------------------------------------------------------------------ time left

struct Remaining
{
    public bool Done;
    public long Days;
    public int Hours, Minutes, Seconds;
    public double TotalHours;

    public string[] Values() => new[] { Days.ToString(CultureInfo.InvariantCulture), Hours.ToString("00"), Minutes.ToString("00"), Seconds.ToString("00") };

    public string[] Labels() => new[] { Days == 1 ? "DAY" : "DAYS", Hours == 1 ? "HOUR" : "HOURS", Minutes == 1 ? "MINUTE" : "MINUTES", Seconds == 1 ? "SECOND" : "SECONDS" };

    public static Remaining Compute(DateTime targetUtc, DateTime nowUtc)
    {
        Remaining r = new Remaining();
        double secondsLeft = (targetUtc - nowUtc).TotalSeconds;
        r.TotalHours = secondsLeft / 3600.0;
        if (secondsLeft <= 0) { r.Done = true; return r; }
        long total = (long)Math.Ceiling(secondsLeft); // never shows 0:00:00:00 before the moment
        r.Days = total / 86400;
        r.Hours = (int)(total % 86400 / 3600);
        r.Minutes = (int)(total % 3600 / 60);
        r.Seconds = (int)(total % 60);
        return r;
    }
}

// ------------------------------------------------------------------ views

enum ViewKind { Clock, Countdown, NowPlaying, Agenda, NextUp, Home, Forecast, Alert, Timers, Markets, Portfolio }

// Forecast (1.2): one column of the hourly strip or the 5-day row. Low and RainPct are for days only.
sealed record ForecastCell(string Label, int Code, bool Day, string Temp, string Low = null, int RainPct = 0)
{
    public string Key => string.Join("\u0002", Label, Code, Day, Temp, Low, RainPct);
}

enum FactTone { Muted, Accent, Faint }

// Everything the Forecast view draws, worked out ahead (so drawing is plain and the checks can read it).
sealed class ForecastData
{
    public string Temp, Desc;                          // "45°", "Partly cloudy"
    public int Code;
    public bool Day = true;
    public List<(string Text, FactTone Tone)> Facts = new(); // feels like, rain soon, air, UV, sunset (four at most)
    public List<ForecastCell> Hours = new(), Days = new();
    public string Status;                              // the title row's right side: an alert, or the city
    public AlertLevel? StatusLevel;                    // set when Status is an alert

    public string Key => string.Join("\u0003", Temp, Desc, Code, Day, string.Join("\u0002", Facts.Select(f => f.Text + f.Tone)),
        string.Join("\u0002", Hours.Select(h => h.Key)), string.Join("\u0002", Days.Select(d => d.Key)), Status, StatusLevel);
}

// Home: one line of the right-hand list. Target says where a click goes (weather, agenda, nowplaying,
// or countdown:<name>). Alert draws the label in the accent colour (an event on now, overdue tasks).
sealed record HomeLine(string Label, string Text, string Target, bool Alert = false)
{
    public string Key => string.Join("\u0002", Label, Text, Target, Alert);
}

enum RowMarker { None, Bar, Ring }

// One line of the agenda: time on the left, a marker (bar = event, ring = task), the title, a faint note.
// ItemId/Source say which event or task it is (for clicks); Completing = ticked, waiting 5 s for Undo.
// Fold = the "N overdue tasks" line: a click shows or hides the overdue tasks.
sealed record AgendaRow(string Time, bool Alert, RowMarker Marker, Color MarkerColor, string Title, string Right, bool More = false,
                        string ItemId = null, AgendaSource Source = AgendaSource.Calendar, bool Completing = false, bool Fold = false)
{
    public string Key => string.Join("\u0002", Time, Alert, Marker, MarkerColor.ToArgb(), Title, Right, More, ItemId, Completing, Fold);
}

sealed class ViewModel
{
    public string Id = "";
    public ViewKind Kind;
    public string Title = "";
    public string[] Values;   // rolling digit columns, or null
    public string[] Labels;   // under the columns, or null
    public string Suffix;     // AM / PM
    public string Big;        // replaces the digits, e.g. OUT NOW
    public string Footer;     // date line or weather line
    public bool Pinned;
    public double HoursLeft = double.MaxValue;
    public NowPlayingInfo Media; // Now Playing only
    public bool Claim;           // Now Playing: playing, or paused only a few minutes ago
    public List<AgendaRow> Rows; // Agenda: up to four lines
    public string Detail;        // Next up: the event's name. Agenda: the empty-day line
    public string Note;          // Agenda: the right-hand summary ("2 EVENTS · 3 TASKS" or a status)
    public AgendaCard Card;      // Agenda: the event whose detail card is open
    public bool CanAdd;          // Agenda: Todoist is connected, so "+" adds a task
    public string JoinUrl, MapsUrl; // Next up: the meeting link / directions for the event
    public List<HomeLine> Lines;    // Home: weather, next event, tasks, music, the nearest countdown
    public ForecastData Forecast;   // Forecast (1.2)
    public AlertLevel Level;        // Alert (1.2): warning or watch (Detail = the event, Footer = when, Note = what's happening)

    // Timers (1.3); built by TimerViews in Timers.cs. CanSet = the time on the digits can be set; Progress = the
    // share of the running timer still left (drawn live, so not part of StaticKey).
    public List<TimerButton> Buttons;
    public bool TimerLink;           // Home and the clock: clicking the time opens the Timers view
    public string TimerId, Fade;
    public bool Ringing, CanSet, Paused, Running, LastMinute;
    public int Others;
    public float Progress;

    // Markets and Coinbase (1.4); built by MarketViews in Markets.cs. Trend: the total's change (-1, 0, 1).
    public List<MarketRow> Market;
    public List<HoldingRow> Holdings;
    public int Trend;
    public string LinkUrl;

    // Everything except the digits and the song's progress: when this changes the static layer is redrawn.
    public string StaticKey => string.Join("|", Kind, Title, Labels == null ? "" : string.Join(",", Labels), Suffix, Big, Footer, Values?.Length ?? 0, Media?.StaticKey,
        Rows == null ? "" : string.Join("\u0003", Rows.Select(r => r.Key)), Detail, Note, Card, CanAdd, JoinUrl, MapsUrl,
        Lines == null ? "" : string.Join("\u0003", Lines.Select(l => l.Key)), Forecast?.Key, Level,
        Buttons == null ? "" : string.Join("\u0003", Buttons.Select(b => b.Key)), CanSet, Paused,
        Market == null ? "" : string.Join("\u0003", Market.Select(m => m.Key)), Holdings == null ? "" : string.Join("\u0003", Holdings.Select(h => h.Key)), Trend);

    // A change here crossfades, like switching views: a new song or its cover arriving.
    // A countdown reaching zero ("OUT NOW") also transitions, rising into place.
    public string FadeKey => Fade != null ? Id + "|" + Fade : Media == null ? Id + (Big != null ? "|done" : "") : Id + "|" + Media.TrackKey + "|" + (Media.Art?.Version ?? 0);
}

static class Views
{
    static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");

    // The first view (Home or the clock) always leads; the rest follow the order chosen in Settings.
    // briefing: the morning briefing is up (it takes the first view's place until it ends).
    // alerts: the weather watches and warnings in effect (1.2); a watch or warning gets its own view, second.
    public static List<ViewModel> Build(Settings s, DateTime nowLocal, WeatherNow weather, NowPlayingInfo media, AgendaData agenda = null, AgendaUi ui = null,
                                        bool briefing = false, List<WeatherAlert> alerts = null, TimerBook timers = null, MarketsNow markets = null)
    {
        bool home = s.FirstView == "home";
        List<AgendaItem> merged = Merged(s, agenda);
        if (s.PrivacyBlur) merged = Privacy.Items(merged);
        alerts = s.Weather.Enabled && s.Weather.Alerts ? alerts : null;
        var list = new List<ViewModel>
        {
            briefing ? Briefing(s, nowLocal, weather, agenda, merged, ui, alerts)
            : home ? Home(s, nowLocal, weather, media, agenda, merged, ui, alerts, timers, markets?.Recent) : Clock(s, nowLocal, weather),
        };
        ViewModel alert = Alert(alerts, nowLocal);
        if (alert != null) list.Add(alert);
        foreach (string part in s.ViewOrder)
        {
            switch (part)
            {
                case "clock" when home && s.ShowClockView:
                    list.Add(Clock(s, nowLocal, weather));
                    break;
                case "forecast" when s.Weather.Enabled && s.Weather.ForecastView && weather != null && weather.Days.Count > 0:
                    list.Add(Forecast(s, nowLocal, weather, alerts));
                    break;
                case "nextup" when merged != null && s.Agenda.NextUp:
                    AgendaItem next = Agenda.NextUp(merged, nowLocal, s.Agenda.NextUpMinutes, s.Agenda.NextUpHoldMinutes);
                    if (next == null) break;
                    ViewModel nu = NextUp(next, nowLocal);
                    if (ui == null || !ui.Dismissed.Contains(nu.Id)) list.Add(nu);
                    break;
                case "agenda" when merged != null:
                    list.Add(AgendaView(s, agenda, merged, nowLocal, ui));
                    // in the evening, tomorrow's list follows today's (only when tomorrow has something)
                    if (s.Agenda.TomorrowFromHour > 0 && nowLocal.Hour >= s.Agenda.TomorrowFromHour && Agenda.Tomorrow(merged, nowLocal).Count > 0)
                        list.Add(AgendaView(s, agenda, merged, nowLocal, ui, tomorrow: true));
                    break;
                case "nowplaying":
                    ViewModel np = NowPlaying(s, media, nowLocal.ToUniversalTime());
                    if (np != null) list.Add(np);
                    break;
                case "countdowns":
                    foreach (CountdownSetting c in s.Countdowns.Where(c => c.Valid).OrderBy(c => c.AtLocal))
                    {
                        ViewModel vm = Countdown(c, nowLocal);
                        if (vm != null) list.Add(vm);
                    }
                    break;
                case "timers" when s.Timers.Enabled && timers != null:
                    list.Add(TimerViews.View(s, timers, nowLocal));
                    break;
                case "markets" when s.Markets.Enabled && markets != null:
                    list.Add(MarketViews.Markets(s.Markets, markets, nowLocal));
                    break;
                case "portfolio" when s.Markets.Portfolio && markets is { Connected: true }:
                    list.Add(MarketViews.Portfolio(s.Markets, markets, nowLocal, s.PrivacyBlur));
                    break;
            }
        }
        if (list.Any(v => v.Kind == ViewKind.Timers))
            foreach (ViewModel v in list.Where(v => v.Kind is ViewKind.Home or ViewKind.Clock)) v.TimerLink = true;
        if (s.PrivacyBlur) Privacy.Blur(list);
        return list;
    }

    // Home: the time and date on the left; on the right, one line each for the weather, what's next, the
    // tasks due, the music and the nearest countdown (only the ones that have something to say).
    public static ViewModel Home(Settings s, DateTime now, WeatherNow weather, NowPlayingInfo media, AgendaData agenda, List<AgendaItem> merged, AgendaUi ui = null,
                                 List<WeatherAlert> alerts = null, TimerBook timers = null, IReadOnlyList<PriceHit> prices = null)
    {
        var vm = new ViewModel
        {
            Id = "home",
            Kind = ViewKind.Home,
            Title = now.ToString("dddd, MMMM d", En).ToUpperInvariant(),
            Values = new[] { s.Use24HourClock ? now.ToString("HH", En) : now.ToString("%h", En), now.ToString("mm", En) },
            Suffix = s.Use24HourClock ? null : now.ToString("tt", En),
            Lines = new List<HomeLine>(),
        };
        if (s.Weather.Enabled && weather != null)
        {
            // shorter than the clock's line: "41°  Partly cloudy  ·  52° / 33°", or with rain on the way
            // "41°  ·  Rain in about 20 min" (the label turns to the accent colour)
            string desc = Weather.Nice(weather.Code);
            string rain = s.Weather.RainSoon ? Weather.RainSoon(weather, now.ToUniversalTime()) : null;
            vm.Lines.Add(rain != null
                ? new HomeLine("WEATHER", Weather.Deg(weather.Temp) + "  ·  " + rain, "weather", true)
                : new HomeLine("WEATHER", Weather.Deg(weather.Temp) + "  " + desc + "  ·  " + Weather.Deg(weather.High) + " / " + Weather.Deg(weather.Low), "weather"));
        }
        // a watch or warning: "Winter Storm Watch  ·  until Sun 11 AM"
        WeatherAlert top = alerts?.FirstOrDefault(a => a.Level >= AlertLevel.Watch);
        if (top != null) vm.Lines.Add(new HomeLine("ALERT", top.Event + "  ·  " + Alerts.Until(top, now), "alert", true));
        // a price that just passed one of your lines, for half an hour
        PriceHit hit = prices?.LastOrDefault(p => now.ToUniversalTime() - p.AtUtc < TimeSpan.FromMinutes(30));
        if (hit != null) vm.Lines.Add(new HomeLine("PRICE", hit.Title, "markets", true));
        HomeLine timer = TimerViews.Line(s, timers, now); // what's running, or an alarm coming up
        if (timer != null) vm.Lines.Add(timer);

        if (merged != null)
        {
            AgendaItem next = merged.Where(i => i.Source == AgendaSource.Calendar || i.HasTime)
                                    .Where(i => i.HasTime && !i.AllDay && i.End > now && i.Start.Date <= now.Date.AddDays(1))
                                    .OrderBy(i => i.Start).FirstOrDefault();
            if (next != null)
            {
                bool on = next.Start <= now;
                string when = on ? "NOW" : next.Start.Date > now.Date ? "TOMORROW " + Agenda.Time(next.Start).ToUpperInvariant() : Agenda.Time(next.Start).ToUpperInvariant();
                vm.Lines.Add(new HomeLine("NEXT", when + "  ·  " + next.Title, "agenda", on));
            }
            else if (agenda != null && agenda.CalendarOn && (agenda.Events.Count > 0 || agenda.CalendarUtc != default)) vm.Lines.Add(new HomeLine("NEXT", "Nothing else today", "agenda"));

            if (s.Agenda.Todoist && agenda?.TodoistConnected == true)
            {
                List<AgendaItem> tasks = merged.Where(i => i.Source == AgendaSource.Todoist && i.Start.Date <= now.Date && !(ui != null && ui.Done.Contains(i.Id))).ToList();
                int overdue = tasks.Count(t => t.Start.Date < now.Date), due = tasks.Count - overdue;
                var parts = new List<string>();
                if (due > 0) parts.Add(due + " due today");
                if (overdue > 0) parts.Add(overdue + " overdue");
                vm.Lines.Add(new HomeLine("TASKS", parts.Count == 0 ? "All done for today" : string.Join("  ·  ", parts), "agenda", overdue > 0));
            }
        }

        if (s.NowPlaying.Enabled && media != null && !string.IsNullOrWhiteSpace(media.Title))
            vm.Lines.Add(new HomeLine(media.Playing ? "PLAYING" : "PAUSED", string.IsNullOrWhiteSpace(media.Artist) ? media.Title : media.Title + "  —  " + media.Artist, "nowplaying"));

        CountdownSetting soon = s.Countdowns.Where(c => c.Valid && c.AtLocal > now).OrderBy(c => c.AtLocal).FirstOrDefault();
        if (soon != null) vm.Lines.Add(new HomeLine("COUNTDOWN", (s.PrivacyBlur ? "Countdown" : soon.Name) + "  ·  " + Until(soon.AtLocal, now), "countdown:" + soon.Name));
        if (vm.Lines.Count > 5) vm.Lines.RemoveRange(5, vm.Lines.Count - 5);
        return vm;
    }

    // Every event (all calendars, duplicates shown once) with Todoist's tasks; null when the agenda is off.
    public static List<AgendaItem> Merged(Settings s, AgendaData agenda) =>
        s.Agenda.Enabled && agenda != null ? Agenda.Merge(agenda.Events, agenda.Tasks) : null;

    // The morning briefing: Home's layout (the time on the left) with the whole day on the right: the weather
    // with today's high and low, how many events and the first one, the tasks due, the nearest countdown.
    public static ViewModel Briefing(Settings s, DateTime now, WeatherNow weather, AgendaData agenda, List<AgendaItem> merged, AgendaUi ui = null,
                                     List<WeatherAlert> alerts = null)
    {
        ViewModel vm = Home(s, now, weather, null, agenda, merged, ui, alerts);
        vm.Id = "briefing";
        vm.Title = "GOOD MORNING";
        vm.Claim = true;
        var lines = new List<HomeLine>();
        HomeLine w = vm.Lines.FirstOrDefault(l => l.Target == "weather");
        if (w != null)
            lines.Add(weather != null && weather.RainPct >= 30 && !w.Alert ? w with { Text = w.Text + "  ·  rain " + weather.RainPct + "%" } : w);
        HomeLine alert = vm.Lines.FirstOrDefault(l => l.Target == "alert");
        if (alert != null) lines.Add(alert);
        if (merged != null && agenda != null && agenda.CalendarOn)
        {
            DateTime today = now.Date, tomorrow = today.AddDays(1);
            List<AgendaItem> events = merged.Where(i => i.Source == AgendaSource.Calendar && i.Start < tomorrow && i.End > today).ToList();
            AgendaItem first = events.Where(i => i.HasTime && i.Start >= today).OrderBy(i => i.Start).FirstOrDefault();
            string text = events.Count == 0 ? "No events"
                : (events.Count == 1 ? "1 event" : events.Count + " events") +
                  (first != null ? "  ·  first " + Agenda.Time(first.Start) + "  " + first.Title : "");
            lines.Add(new HomeLine("TODAY", text, "agenda"));
        }
        HomeLine tasks = vm.Lines.FirstOrDefault(l => l.Label == "TASKS");
        if (tasks != null) lines.Add(tasks);
        HomeLine count = vm.Lines.FirstOrDefault(l => l.Label == "COUNTDOWN");
        if (count != null) lines.Add(count);
        vm.Lines = lines;
        return vm;
    }

    // Forecast (1.2): on the left, now (icon, temperature, what it's like, feels like, rain soon, air, UV, the next
    // sunrise or sunset); on the right, the next 12 hours and five days. The title row names the city, or an alert.
    public static ViewModel Forecast(Settings s, DateTime now, WeatherNow w, List<WeatherAlert> alerts = null)
    {
        var f = new ForecastData { Temp = Weather.Deg(w.Temp), Desc = Weather.Nice(w.Code), Code = w.Code, Day = w.IsDay };
        f.Facts.Add(("Feels like " + Weather.Deg(w.Feels), FactTone.Muted));
        string soon = s.Weather.RainSoon ? Weather.RainSoon(w, now.ToUniversalTime()) : null;
        if (soon != null) f.Facts.Add((soon, FactTone.Accent));
        if (w.Aqi >= 0) f.Facts.Add(("AIR " + w.Aqi + "  ·  " + Weather.AqiText(w.Aqi), FactTone.Faint));
        double uv = Weather.UvNow(w, now);
        bool showUv = w.IsDay && uv >= 0.5;
        string sun = Weather.SunLine(w, now);
        if (showUv && f.Facts.Count + (sun != null ? 2 : 1) <= 4) f.Facts.Add(("UV " + Math.Round(uv).ToString(CultureInfo.InvariantCulture) + "  ·  " + Weather.UvText(uv), FactTone.Faint));
        if (sun != null) f.Facts.Add((sun, FactTone.Faint));

        foreach (HourForecast h in w.Hours.Where(h => h.Time > now).OrderBy(h => h.Time).Take(12))
            f.Hours.Add(new ForecastCell(Weather.HourLabel(h.Time, s.Use24HourClock), h.Code, h.Day, Weather.Deg(h.Temp)));
        foreach (DayForecast d in w.Days.Where(d => d.Date >= now.Date).OrderBy(d => d.Date).Take(5))
            f.Days.Add(new ForecastCell(d.Date == now.Date ? "TODAY" : d.Date.ToString("ddd", En).ToUpperInvariant(), d.Code, true,
                                        Weather.Deg(d.High), Weather.Deg(d.Low), d.RainPct));

        WeatherAlert top = alerts?.FirstOrDefault();
        if (top != null) { f.Status = top.Event.ToUpperInvariant(); f.StatusLevel = top.Level; }
        else f.Status = (s.Weather.Place ?? "").ToUpperInvariant();
        return new ViewModel { Id = "forecast", Kind = ViewKind.Forecast, Title = "FORECAST", Forecast = f };
    }

    // A weather watch or warning (1.2), as its own view: what, until when, what's happening. A warning nobody has
    // seen yet claims the screen (Claim) until "Got it" or a switch away; watches just sit in the rotation.
    public static ViewModel Alert(List<WeatherAlert> alerts, DateTime now)
    {
        List<WeatherAlert> shown = alerts?.Where(a => a.Level >= AlertLevel.Watch).ToList();
        if (shown == null || shown.Count == 0) return null;
        WeatherAlert top = shown[0];
        int more = shown.Count - 1;
        return new ViewModel
        {
            Id = "alert",
            Kind = ViewKind.Alert,
            Level = top.Level,
            Title = top.Level == AlertLevel.Warning ? (top.Category.Equals("Met", StringComparison.OrdinalIgnoreCase) ? "WEATHER WARNING" : "WARNING") : "WEATHER WATCH",
            Detail = top.Event,
            Footer = Alerts.When(top, now) + (more > 0 ? "  ·  +" + more + (more == 1 ? " more alert" : " more alerts") : ""),
            Note = Alerts.Summary(top),
            Claim = shown.Any(a => a.Level == AlertLevel.Warning && !a.Acknowledged),
        };
    }

    // "3 days", "5 h 20 min", "12 min"
    public static string Until(DateTime at, DateTime now)
    {
        Remaining r = Remaining.Compute(at.ToUniversalTime(), now.ToUniversalTime());
        if (r.Done) return "now";
        if (r.Days > 0) return r.Days + (r.Days == 1 ? " day" : " days");
        if (r.Hours > 0) return r.Hours + " h " + r.Minutes + " min";
        return Math.Max(1, r.Minutes + (r.Seconds > 0 ? 1 : 0)) + " min";
    }

    public static ViewModel Clock(Settings s, DateTime now, WeatherNow weather)
    {
        return new ViewModel
        {
            Id = "clock",
            Kind = ViewKind.Clock,
            Title = now.ToString("dddd, MMMM d", En).ToUpperInvariant(),
            Values = new[] { s.Use24HourClock ? now.ToString("HH", En) : now.ToString("%h", En), now.ToString("mm", En), now.ToString("ss", En) },
            Suffix = s.Use24HourClock ? null : now.ToString("tt", En),
            Footer = s.Weather.Enabled && weather != null ? WeatherService.Line(weather) : null,
        };
    }

    public static ViewModel Countdown(CountdownSetting c, DateTime now)
    {
        Remaining rem = Remaining.Compute(c.AtLocal.ToUniversalTime(), now.ToUniversalTime());
        if (rem.Done && (now - c.AtLocal).TotalHours >= c.ShowDoneHours) return null; // finished and shown long enough
        var vm = new ViewModel
        {
            Id = "countdown:" + c.Name,
            Kind = ViewKind.Countdown,
            Title = c.Name.ToUpperInvariant(),
            Pinned = c.Pinned,
            HoursLeft = rem.TotalHours,
        };
        string date = c.AtLocal.ToString("dddd, MMMM d", En).ToUpperInvariant();
        if (rem.Done)
        {
            vm.Big = c.DoneText.ToUpperInvariant();
            vm.Footer = date;
        }
        else
        {
            vm.Values = rem.Values();
            vm.Labels = rem.Labels();
            vm.Footer = c.AtLocal.TimeOfDay == TimeSpan.Zero && c.At.Length <= 10
                ? date
                : date + "  ·  " + c.AtLocal.ToString("h:mm tt", En);
        }
        return vm;
    }

    // From a few minutes before a timed event (or Todoist task with a time) until a few minutes after
    // it starts: a rolling mm:ss, then "NOW · STARTED" (it rises into place, like OUT NOW).
    public static ViewModel NextUp(AgendaItem item, DateTime now)
    {
        Remaining r = Remaining.Compute(item.Start.ToUniversalTime(), now.ToUniversalTime());
        long minutes = r.Days * 1440 + r.Hours * 60 + r.Minutes;
        string footer = Agenda.Range(item);
        if (!string.IsNullOrWhiteSpace(item.Where)) footer += "  ·  " + item.Where;
        var vm = new ViewModel
        {
            Id = "nextup:" + item.Source + ":" + item.Id + ":" + item.Start.ToString("o", CultureInfo.InvariantCulture),
            Kind = ViewKind.NextUp,
            Title = "NEXT UP",
            Detail = item.Title,
            Footer = footer.ToUpperInvariant(),
            JoinUrl = Agenda.MeetingLink(item.Where, item.Notes),
            MapsUrl = Agenda.Directions(Agenda.Place(item)),
        };
        if (r.Done)
        {
            vm.Title = "NOW";
            vm.Big = "STARTED";
        }
        else
        {
            vm.Values = new[] { minutes.ToString("00", CultureInfo.InvariantCulture), r.Seconds.ToString("00", CultureInfo.InvariantCulture) };
            vm.Labels = new[] { minutes == 1 ? "MINUTE" : "MINUTES", r.Seconds == 1 ? "SECOND" : "SECONDS" };
        }
        return vm;
    }

    static readonly Color[] TodoistPriority =
    {
        Color.FromArgb(150, 255, 255, 255), // p4
        Color.FromArgb(255, 70, 140, 235),  // p3 blue
        Color.FromArgb(255, 240, 150, 30),  // p2 orange
        Color.FromArgb(255, 255, 40, 28),   // p1 red
    };

    public static AgendaRow Row(AgendaItem i, DateTime now, bool completing = false)
    {
        DateTime today = now.Date;
        if (i.Source == AgendaSource.Calendar)
        {
            bool on = i.HasTime && i.Start <= now && i.End > now;
            string time = i.AllDay ? "ALL DAY" : on ? "NOW" : Agenda.Time(i.Start);
            return new AgendaRow(time, on, RowMarker.Bar, i.Color ?? Color.FromArgb(255, 61, 139, 255), i.Title, i.Where, ItemId: i.Id, Source: i.Source);
        }
        bool overdue = i.Start.Date < today, late = overdue || (i.HasTime && i.Start < now);
        string when = overdue ? i.Start.ToString("MMM d", En).ToUpperInvariant() : i.HasTime ? Agenda.Time(i.Start) : "";
        string group = i.Group.Equals("Inbox", StringComparison.OrdinalIgnoreCase) ? "" : i.Group;
        return new AgendaRow(when, late && !completing, RowMarker.Ring, TodoistPriority[Math.Clamp(i.Priority, 1, 4) - 1], i.Title, completing ? "" : group,
                             ItemId: i.Id, Source: i.Source, Completing: completing);
    }

    public const int AgendaRowsPerPage = 4;

    // tomorrow: the evening preview of tomorrow's list (same look, its own pages).
    public static ViewModel AgendaView(Settings s, AgendaData d, List<AgendaItem> merged, DateTime now, AgendaUi ui = null, bool tomorrow = false)
    {
        ui ??= new AgendaUi();
        List<AgendaItem> today = (tomorrow ? Agenda.Tomorrow(merged, now) : Agenda.Today(merged, now))
                                 .Where(i => !(i.Source == AgendaSource.Todoist && ui.Done.Contains(i.Id))).ToList();
        // Two or more overdue tasks fold into one line where the first of them was ("3 overdue tasks · SHOW").
        var entries = today.Select(i => (Item: i, Fold: false)).ToList();
        List<AgendaItem> overdue = today.Where(i => i.Source == AgendaSource.Todoist && i.Start.Date < now.Date).ToList();
        if (!tomorrow && s.Agenda.FoldOverdue && overdue.Count >= 2)
        {
            int at = entries.FindIndex(e => e.Item == overdue[0]);
            if (!ui.ShowOverdue) entries.RemoveAll(e => overdue.Contains(e.Item));
            entries.Insert(at, (null, true));
        }
        // One page fits four lines; a longer day shows three per page and a "+ N more" line that pages through.
        int per = entries.Count > AgendaRowsPerPage ? AgendaRowsPerPage - 1 : AgendaRowsPerPage;
        int pages = Math.Max(1, (entries.Count + per - 1) / per);
        int wanted = tomorrow ? ui.TomorrowPage : ui.Page;
        int page = ((wanted % pages) + pages) % pages;
        var rows = entries.Skip(page * per).Take(per)
                          .Select(e => e.Fold
                              ? new AgendaRow("LATE", true, RowMarker.None, Color.Empty, overdue.Count + " overdue tasks", ui.ShowOverdue ? "Hide" : "Show", Source: AgendaSource.Todoist, Fold: true)
                              : Row(e.Item, now, e.Item.Source == AgendaSource.Todoist && ui.Completing.ContainsKey(e.Item.Id))).ToList();
        if (pages > 1)
        {
            int after = entries.Count - (page + 1) * per;
            string more = after > 0 ? "+ " + after + " more" : "Back to the top";
            rows.Add(new AgendaRow("", false, RowMarker.None, Color.Empty, more + "   ·   " + (page + 1) + " of " + pages, "", true));
        }

        var vm = new ViewModel
        {
            Id = tomorrow ? "tomorrow" : "agenda",
            Kind = ViewKind.Agenda,
            Title = tomorrow ? "TOMORROW" : "TODAY",
            Rows = rows,
            CanAdd = s.Agenda.Todoist && d.TodoistConnected,
        };
        // the card opens in the list that holds the event
        AgendaItem open = ui.CardId == null ? null : today.FirstOrDefault(i => i.Source == AgendaSource.Calendar && i.Id == ui.CardId);
        if (open != null)
        {
            string when = open.AllDay ? "All day" : Agenda.Range(open);
            string place = Agenda.Place(open);
            vm.Card = new AgendaCard(open.Id, open.Title, when, open.Where, FirstLines(open.Notes, 2), Agenda.Directions(place), Agenda.MeetingLink(open.Where, open.Notes));
        }
        int events = today.Count(i => i.Source == AgendaSource.Calendar), tasks = today.Count - events;
        var parts = new List<string>();
        if (events > 0) parts.Add(events + (events == 1 ? " EVENT" : " EVENTS"));
        if (tasks > 0) parts.Add(tasks + (tasks == 1 ? " TASK" : " TASKS"));
        // a quiet note when the calendar is from the saved copy (Spark closed) or a source has a problem
        if (s.Agenda.Calendar && d.CalendarStatus != null && d.CalendarUtc != default && (DateTime.UtcNow - d.CalendarUtc).TotalMinutes > 10)
            parts.Add("CALENDAR AS OF " + Agenda.Time(d.CalendarUtc.ToLocalTime()).ToUpperInvariant());
        if (d.FeedsStatus != null) parts.Add(d.FeedsStatus.ToUpperInvariant());
        if (s.Agenda.Todoist && d.TasksStatus != null) parts.Add(d.TasksStatus.ToUpperInvariant());
        vm.Note = string.Join("  ·  ", parts);

        if (today.Count == 0 && !tomorrow)
        {
            vm.Detail = "Nothing else today";
            AgendaItem first = merged.Where(i => i.Source == AgendaSource.Calendar && i.Start.Date == now.Date.AddDays(1))
                                     .OrderBy(i => i.AllDay).ThenBy(i => i.Start).FirstOrDefault();
            if (first != null) vm.Footer = "TOMORROW  ·  " + (first.AllDay ? "ALL DAY" : Agenda.Time(first.Start).ToUpperInvariant()) + "  ·  " + first.Title;
            var hints = new List<string>();
            if (s.Agenda.Calendar && d.CalendarUtc == default) hints.Add("Open Spark to show your calendar");
            if (s.Agenda.Todoist && !d.TodoistConnected) hints.Add("Connect Todoist in Settings (right-click)");
            if (hints.Count > 0) vm.Suffix = string.Join("   ·   ", hints);
        }
        return vm;
    }

    static string FirstLines(string text, int lines)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var parts = text.Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Take(lines);
        return string.Join("  ·  ", parts);
    }

    // Shown while the player has a song; it claims the screen while playing and for a few minutes after a pause.
    public static ViewModel NowPlaying(Settings s, NowPlayingInfo m, DateTime nowUtc)
    {
        if (!s.NowPlaying.Enabled || m == null || string.IsNullOrWhiteSpace(m.Title)) return null;
        return new ViewModel
        {
            Id = "nowplaying",
            Kind = ViewKind.NowPlaying,
            Title = m.Playing ? "NOW PLAYING" : "PAUSED",
            Media = m,
            Claim = m.Playing || (nowUtc - m.PausedSinceUtc).TotalMinutes < s.NowPlaying.KeepAfterPauseMinutes,
        };
    }

    // The progress bar (0..1, or -1 when the player gives no length) and the times either side of it.
    public static float MediaTimes(NowPlayingInfo m, DateTime utc, out string elapsed, out string left)
    {
        elapsed = left = null;
        if (m == null || !m.HasTimeline) return -1;
        TimeSpan p = m.PositionAt(utc);
        long e = (long)Math.Floor(p.TotalSeconds), d = (long)Math.Round(m.Duration.TotalSeconds);
        elapsed = NowPlayingInfo.Format(e);
        left = "-" + NowPlayingInfo.Format(Math.Max(0, d - e));
        return (float)Math.Clamp(p.TotalSeconds / m.Duration.TotalSeconds, 0, 1);
    }
}

// The smart rules: a weather warning nobody has seen yet first (1.2), then any countdown from its final hour until 10 minutes after zero (so a launch is never
// missed behind music), then Next up (an event starting within 15 minutes), then the morning briefing, then Now
// Playing while music plays (and a few minutes after a pause), then a pinned countdown, then any countdown
// in its final 24 hours (or showing its "done" text), otherwise the clock. The agenda is a click away.
static class Smart
{
    public const double FinalHours = 1, HoldDoneHours = 10 / 60.0;

    public static int Pick(List<ViewModel> views)
    {
        for (int i = 0; i < views.Count; i++)
            if (views[i].Kind == ViewKind.Alert && views[i].Claim) return i; // a new weather warning comes before anything else
        for (int i = 0; i < views.Count; i++)
            if (views[i].Kind == ViewKind.Timers && views[i].Claim) return i; // a timer or alarm that's ringing
        for (int i = 0; i < views.Count; i++)
            if (views[i].Kind == ViewKind.Countdown && views[i].HoursLeft > -HoldDoneHours && views[i].HoursLeft <= FinalHours) return i;
        for (int i = 0; i < views.Count; i++)
            if (views[i].Kind == ViewKind.Timers && views[i].LastMinute) return i;
        for (int i = 0; i < views.Count; i++)
            if (views[i].Kind == ViewKind.NextUp) return i;
        for (int i = 0; i < views.Count; i++)
            if (views[i].Id == "briefing") return i; // the morning briefing, for its few minutes
        for (int i = 0; i < views.Count; i++)
            if (views[i].Kind == ViewKind.NowPlaying && views[i].Claim) return i;
        for (int i = 0; i < views.Count; i++)
            if (views[i].Kind == ViewKind.Timers && views[i].Running) return i; // a running timer, when nothing else wants the screen
        for (int i = 0; i < views.Count; i++)
            if (views[i].Kind == ViewKind.Countdown && views[i].Pinned) return i;
        for (int i = 0; i < views.Count; i++)
            if (views[i].Kind == ViewKind.Countdown && views[i].HoursLeft <= 24) return i;
        return 0;
    }
}
