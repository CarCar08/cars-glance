// C.A.R.S. Glance: a frosted-glass panel centred on every display, on the desktop layer: the time and weather,
// Now Playing, the agenda and Next up, and countdowns.
//
//   CarsGlance.exe                          run (single instance); clears "I quit it" so the keep-running task works again
//   CarsGlance.exe --autostart              the same, from sign-in (HKCU Run)
//   CarsGlance.exe --ensure-running         the keep-running task: start Glance if it isn't running and you didn't quit it
//   CarsGlance.exe --quit [--for-update]    stop the running copy (without --for-update it stays stopped until you start it)
//   CarsGlance.exe --settings [page]        open the Settings window (CarsGlance.Settings.exe), optionally at a page
//   CarsGlance.exe --disconnect-todoist     forget the Todoist token (Settings > Calendar & tasks)
//   CarsGlance.exe --connect-todoist        the window where you paste your own Todoist API token
//   CarsGlance.exe --connect-icloud         the window for your Apple ID and an app-specific password (iCloud calendars)
//   CarsGlance.exe --disconnect-icloud      forget the iCloud sign-in (Settings > Calendar & tasks)
//   CarsGlance.exe --connect-coinbase       the window for a view-only Coinbase key (--disconnect-coinbase forgets it)
//   CarsGlance.exe --connect-finnhub        the window for your Finnhub key, for stock prices (--disconnect-finnhub)
//   CarsGlance.exe --test-notification      show a sample Windows notification (Settings > Notifications)
//   CarsGlance.exe --migrate-legacy <dir>   one-time: bring settings, calendar cache and the Todoist sign-in over from Desktop Widget
//   CarsGlance.exe --selftest <file>        check the time, view, settings and layout logic
//   CarsGlance.exe --agenda-probe <file>    read-only live check of Todoist and the calendar (never writes the token)
//   CarsGlance.exe --preview <png> --view clock|countdown|done|nowplaying|agenda|nextup [--bg image] [--at yyyy-MM-ddTHH:mm:ss] [--height px] [--weather]
//                     nowplaying: [--live] (the real song, details in <png>.txt) [--art image] [--title text] [--paused] [--hover 0|1|2]
//                     motion: [--transition clock|countdown|nowplaying] (a strip of frames switching to that view) [--buttons] (morph, ring, click)
//                     agenda|nextup: --sample [--empty] [--started] (a made-up day around --at) [--overdue] [--show-overdue]
//                     tomorrow (evening, with --sample), briefing (the morning briefing, with --sample --weather)
//                     forecast (with --weather) [--rain-soon] [--snow] [--alert warning|watch|advisory] [--seen]; alert (with --alert)
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Text;

namespace Glance;

static class Program
{
    // A test copy (GLANCE_DEV_INSTANCE=1, with its own GLANCE_DATA_DIR) runs beside the installed one.
    static readonly string Dev = Environment.GetEnvironmentVariable("GLANCE_DEV_INSTANCE") == "1" ? ".Dev" : "";
    internal static readonly string MutexName = "Local\\CarsGlance.Instance" + Dev;
    internal static readonly string QuitEventName = "Local\\CarsGlance.Quit" + Dev;
    internal static readonly string RefreshEventName = "Local\\CarsGlance.Refresh" + Dev;
    internal static readonly string ShowEventName = "Local\\CarsGlance.Show" + Dev;
    internal static string AppDir => Paths.AppDir;

    [STAThread]
    static int Main(string[] args)
    {
        try { Native.SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch { } // the manifest already asks for PerMonitorV2
        string mode = args.Length > 0 ? args[0].ToLowerInvariant() : "";
        switch (mode)
        {
            case "--quit":
                if (Array.IndexOf(args, "--for-update") < 0) SetQuitFlag(true); // you quit it: the keep-running task leaves it alone
                SignalQuit();
                return 0;
            case "--ensure-running": return EnsureRunning();
            case "--settings": return OpenSettings(args.Length > 1 ? args[1] : null);
            case "--disconnect-todoist":
                Credentials.Delete();
                Log.Write("Todoist disconnected (from Settings)");
                ConnectTodoistForm.SignalWidget();
                return 0;
            case "--selftest": return SelfTest.Run(args.Length > 1 ? args[1] : Path.Combine(Path.GetTempPath(), "CarsGlance-selftest.txt"));
            case "--preview": return Preview.Run(args);
            case "--connect-todoist": return ConnectTodoistForm.Run();
            case "--connect-icloud": return ConnectICloudForm.Run();
            case "--connect-coinbase": return ConnectMarketsForm.Run(stocks: false);
            case "--connect-finnhub": return ConnectMarketsForm.Run(stocks: true);
            case "--disconnect-coinbase":
            case "--disconnect-finnhub":
                Credentials.Delete(mode == "--disconnect-coinbase" ? Credentials.CoinbaseTarget : Credentials.StocksTarget);
                Log.Write(mode[2..] + " (from Settings)");
                ConnectTodoistForm.SignalWidget();
                return 0;
            case "--disconnect-icloud":
                Credentials.Delete(ICloud.Target);
                try { File.Delete(FeedService.ICloudListFile); } catch { }
                Log.Write("iCloud disconnected (from Settings)");
                ConnectTodoistForm.SignalWidget();
                return 0;
            case "--test-notification": return Notify.Test();
            case "--uri": return TimerCommands.Send(args.Length > 1 ? args[1] : "") ? 0 : 1; // a notification's button
            case "--agenda-probe": return AgendaProbe.Run(args.Length > 1 ? args[1] : Path.Combine(Path.GetTempPath(), "CarsGlance-agenda-probe.txt"));
            case "--migrate-legacy": return Legacy.Migrate(args.Length > 1 ? args[1] : null);
        }

        using var mutex = new Mutex(true, MutexName, out bool createdNew);
        if (!createdNew)
        {
            // Started again while running (Start menu, sign-in): show it if it was hidden for an hour.
            if (mode != "--autostart" && EventWaitHandle.TryOpenExisting(ShowEventName, out EventWaitHandle sh)) { sh.Set(); sh.Dispose(); }
            return 0;
        }
        SetQuitFlag(false);
        using var quit = new EventWaitHandle(false, EventResetMode.AutoReset, QuitEventName);
        using var refresh = new EventWaitHandle(false, EventResetMode.AutoReset, RefreshEventName);
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.Run(new WidgetContext(quit, refresh, show));
        return 0;
    }

    internal static void SignalQuit()
    {
        if (EventWaitHandle.TryOpenExisting(QuitEventName, out EventWaitHandle ev))
        {
            ev.Set();
            ev.Dispose();
        }
    }

    internal static void SetQuitFlag(bool on)
    {
        try
        {
            if (on) File.WriteAllText(Paths.QuitFlag, DateTime.Now.ToString("s", CultureInfo.InvariantCulture));
            else if (File.Exists(Paths.QuitFlag)) File.Delete(Paths.QuitFlag);
        }
        catch { }
    }

    // The keep-running task (every 5 minutes): only starts Glance when it isn't running and you didn't quit it.
    // It starts it through Explorer so the widget isn't the task's child (the task ends after a minute).
    static int EnsureRunning()
    {
        if (File.Exists(Paths.QuitFlag)) return 0;
        if (Mutex.TryOpenExisting(MutexName, out Mutex existing)) { existing.Dispose(); return 0; }
        string exe = Environment.ProcessPath;
        Log.Write("keep-running task: Glance wasn't running; starting it");
        Process.Start(new ProcessStartInfo("explorer.exe", "\"" + exe + "\"") { UseShellExecute = false })?.Dispose();
        return 0;
    }

    // The Settings window (CarsGlance.Settings.exe next to this one); page: general, views, weather, agenda, music,
    // countdowns, timers, appearance, accessibility, updates, about or welcome.
    internal static int OpenSettings(string page = null)
    {
        Settings.Load(); // creates settings.json from the defaults the first time
        string exe = Path.Combine(AppDir, "CarsGlance.Settings.exe");
        try
        {
            if (File.Exists(exe))
                Process.Start(new ProcessStartInfo(exe, page ?? "") { UseShellExecute = false })?.Dispose();
            else // a development build without the Settings app: the file itself
                Process.Start(new ProcessStartInfo("notepad.exe", "\"" + Paths.SettingsFile + "\"") { UseShellExecute = false })?.Dispose();
        }
        catch (Exception ex) { Log.Write("settings: " + ex.Message); }
        return 0;
    }
}

// ------------------------------------------------------------------ one-time move from the old "Desktop Widget"

static class Legacy
{
    // Copies settings.json and calendar-cache.json from the old install folder (unless Glance already has its own,
    // changed settings) and moves the Todoist sign-in to Glance's name in Credential Manager. Changes nothing else.
    public static int Migrate(string oldDir)
    {
        var done = new List<string>();
        try
        {
            if (oldDir != null && Directory.Exists(oldDir))
            {
                string oldSettings = Path.Combine(oldDir, "settings.json");
                string defaults = File.Exists(Paths.DefaultSettingsFile) ? File.ReadAllText(Paths.DefaultSettingsFile) : null;
                bool glanceUntouched = !File.Exists(Paths.SettingsFile) || File.ReadAllText(Paths.SettingsFile) == defaults;
                if (File.Exists(oldSettings) && glanceUntouched)
                {
                    File.Copy(oldSettings, Paths.SettingsFile, true);
                    done.Add("settings");
                }
                string oldCache = Path.Combine(oldDir, "calendar-cache.json");
                string newCache = Path.Combine(Paths.DataDir, "calendar-cache.json");
                if (File.Exists(oldCache) && !File.Exists(newCache))
                {
                    File.Copy(oldCache, newCache);
                    done.Add("calendar cache");
                }
            }
            string token = Credentials.Read(Credentials.LegacyTarget);
            if (token != null)
            {
                if (Credentials.Read() == null && Credentials.Write(token)) done.Add("Todoist sign-in");
                if (Credentials.Read() != null) Credentials.Delete(Credentials.LegacyTarget);
            }
            Log.Write("migrated from Desktop Widget: " + (done.Count == 0 ? "nothing needed" : string.Join(", ", done)));
            ConnectTodoistForm.SignalWidget();
            return 0;
        }
        catch (Exception ex)
        {
            Log.Write("migration from Desktop Widget failed: " + ex.Message);
            return 1;
        }
    }
}

// ------------------------------------------------------------------ logic checks (no windows)

static partial class SelfTest
{
    // --selftest: the same checks the xUnit project runs (tests\Glance.Tests), written to a file.
    public static int Run(string output)
    {
        List<(string Name, bool Ok)> checks = Checks();
        int failed = checks.Count(c => !c.Ok);
        var lines = checks.Select(c => (c.Ok ? "PASS  " : "FAIL  ") + c.Name).ToList();
        lines.Add(failed == 0 ? "ALL PASSED" : failed + " FAILED");
        File.WriteAllLines(output, lines);
        return failed == 0 ? 0 : 1;
    }

    public static List<(string Name, bool Ok)> Checks()
    {
        var results = new List<(string Name, bool Ok)>();
        void Check(string name, bool ok) => results.Add((name, ok));

        DateTime t0 = new(2026, 11, 18, 12, 0, 0, DateTimeKind.Utc);
        Remaining r = Remaining.Compute(t0.AddDays(1), t0);
        Check("exactly one day left shows 1 / 00 / 00 / 00", r.Days == 1 && r.Hours == 0 && r.Minutes == 0 && r.Seconds == 0 && r.Labels()[0] == "DAY");
        r = Remaining.Compute(t0.AddMilliseconds(500), t0);
        Check("half a second left shows 1 second, not zero", !r.Done && r.Seconds == 1);
        Check("past the moment is done", Remaining.Compute(t0, t0.AddSeconds(1)).Done);

        // The shipped defaults hold nobody's personal data: no city, no countdowns, any player, Spark off.
        Settings defaults = Settings.Parse(File.ReadAllText(Paths.DefaultSettingsFile));
        Check("public defaults: no city, no countdowns, any player, Spark calendar off, Todoist offered",
            defaults.Weather.Enabled && !defaults.Weather.HasLocation && defaults.Countdowns.Count == 0 && defaults.NowPlaying.Apps.Count == 0 &&
            !defaults.Agenda.Calendar && defaults.Agenda.Todoist);
        Check("public defaults: next up 15 min before, held 5 min after", defaults.Agenda.NextUpMinutes == 15 && defaults.Agenda.NextUpHoldMinutes == 5);

        // The behaviour checks use a typical set-up: a city, Cider as the player, Spark on, one pinned midnight launch.
        Settings s = Settings.Parse("{ \"weather\": { \"place\": \"Kansas City\", \"latitude\": 39.10, \"longitude\": -94.58 }, " +
            "\"nowPlaying\": { \"apps\": [ \"Cider\" ] }, \"agenda\": { \"calendar\": true }, " +
            "\"countdowns\": [ { \"name\": \"Grand Theft Auto VI\", \"at\": \"2026-11-19T00:00\", \"pinned\": true, \"doneText\": \"OUT NOW\", \"showDoneHours\": 24 } ] }");
        CountdownSetting gta = s.Countdowns[0];
        Check("a countdown reads as local midnight", gta.Valid && gta.Pinned && gta.AtLocal == new DateTime(2026, 11, 19, 0, 0, 0));
        Check("weather needs a valid city-level location", s.Weather.HasLocation && !Settings.Parse("{ \"weather\": { \"latitude\": 120, \"longitude\": 5 } }").Weather.HasLocation);

        var en = CultureInfo.GetCultureInfo("en-US");
        DateTime pm = new(2026, 11, 16, 14, 5, 9);
        ViewModel clock = Views.Clock(s, pm, null);
        Check("12-hour clock: 2 / 05 / 09 PM", clock.Values.SequenceEqual(new[] { "2", "05", "09" }) && clock.Suffix == "PM" && clock.Footer == null);
        s.Use24HourClock = true;
        clock = Views.Clock(s, pm, null);
        Check("24-hour clock: 14 / 05 / 09, no suffix", clock.Values.SequenceEqual(new[] { "14", "05", "09" }) && clock.Suffix == null);
        s.Use24HourClock = false;
        Check("clock title is the date", clock.Title == "MONDAY, NOVEMBER 16");

        // smart rules
        List<ViewModel> v = Views.Build(s, new DateTime(2026, 11, 16, 2, 0, 0), null, null);
        Check("pinned GTA VI countdown is picked days ahead", v.Count == 2 && Smart.Pick(v) == 1);
        gta.Pinned = false;
        v = Views.Build(s, new DateTime(2026, 11, 16, 2, 0, 0), null, null);
        Check("unpinned countdown 3 days out: clock is picked", Smart.Pick(v) == 0);
        v = Views.Build(s, new DateTime(2026, 11, 18, 1, 0, 0), null, null);
        Check("unpinned countdown in its last 24 h is picked", Smart.Pick(v) == 1);
        v = Views.Build(s, new DateTime(2026, 11, 19, 10, 0, 0), null, null);
        Check("10 h after launch: shows OUT NOW and is picked", v.Count == 2 && v[1].Big == "OUT NOW" && Smart.Pick(v) == 1);
        v = Views.Build(s, new DateTime(2026, 11, 20, 0, 0, 1), null, null);
        Check("24 h after launch: countdown gone, clock only", v.Count == 1 && Smart.Pick(v) == 0);
        gta.Pinned = true;

        ViewModel cd = Views.Countdown(gta, new DateTime(2026, 11, 16, 2, 0, 0));
        Check("countdown footer: date and time", cd.Footer == "THURSDAY, NOVEMBER 19  ·  12:00 AM");

        Check("weather code 2 = partly cloudy", WeatherService.Describe(2) == "PARTLY CLOUDY");
        Check("weather code 95 = thunderstorms", WeatherService.Describe(95) == "THUNDERSTORMS");
        string line = WeatherService.Line(new WeatherNow { Temp = 41.4, Code = 3, High = 52.6, Low = 33.2, RainPct = 20 });
        Check("weather line", line == "41°  CLOUDY   ·   H 53°  L 33°   ·   20% RAIN");

        // Now Playing
        Check("Cider's media ID matches, other players (Zen) don't",
            MediaService.Matches("CiderCollective.Cider_a6qxe093bx5xj!App", s.NowPlaying.Apps) && !MediaService.Matches("F0DC299D809B9700", s.NowPlaying.Apps));
        Check("no apps listed: any player counts", MediaService.Matches("Spotify.exe", new List<string>()) && !MediaService.Matches("", new List<string>()));
        DateTime n0 = new(2026, 11, 16, 2, 0, 0);
        DateTime n0u = n0.ToUniversalTime();
        var song = new NowPlayingInfo
        {
            AppId = "CiderCollective.Cider_a6qxe093bx5xj!App", Title = "Not Wrong Now", Artist = "YoungBoy Never Broke Again",
            Playing = true, CanPlayPause = true, Duration = TimeSpan.FromSeconds(226), Position = TimeSpan.FromSeconds(34), PositionUtc = n0u,
        };
        v = Views.Build(s, n0, null, song);
        Check("a playing song comes before the pinned countdown", v.Count == 3 && v[Smart.Pick(v)].Kind == ViewKind.NowPlaying && v[Smart.Pick(v)].Title == "NOW PLAYING");
        v = Views.Build(s, new DateTime(2026, 11, 18, 23, 30, 0), null, song);
        Check("final hour: the countdown beats a playing song", v[Smart.Pick(v)].Kind == ViewKind.Countdown);
        gta.Pinned = false;
        v = Views.Build(s, new DateTime(2026, 11, 18, 23, 30, 0), null, song);
        Check("final hour: an unpinned countdown beats it too", v[Smart.Pick(v)].Kind == ViewKind.Countdown);
        gta.Pinned = true;
        v = Views.Build(s, new DateTime(2026, 11, 18, 22, 30, 0), null, song);
        Check("90 minutes out: the song still wins", v[Smart.Pick(v)].Kind == ViewKind.NowPlaying);
        v = Views.Build(s, new DateTime(2026, 11, 19, 0, 9, 50), null, song);
        Check("OUT NOW holds over the song for 10 minutes", v[Smart.Pick(v)].Kind == ViewKind.Countdown && v[Smart.Pick(v)].Big == "OUT NOW");
        v = Views.Build(s, new DateTime(2026, 11, 19, 0, 10, 10), null, song);
        Check("after 10 minutes the song wins again", v[Smart.Pick(v)].Kind == ViewKind.NowPlaying);
        NowPlayingInfo paused = song.Clone();
        paused.Playing = false;
        paused.PausedSinceUtc = n0u.AddMinutes(-2);
        v = Views.Build(s, n0, null, paused);
        Check("paused 2 minutes ago: stays on Now Playing, titled PAUSED", v[Smart.Pick(v)].Kind == ViewKind.NowPlaying && v[Smart.Pick(v)].Title == "PAUSED");
        paused.PausedSinceUtc = n0u.AddMinutes(-10);
        v = Views.Build(s, n0, null, paused);
        Check("paused 10 minutes ago: back to the countdown, song still a click away", v.Count == 3 && v[Smart.Pick(v)].Kind == ViewKind.Countdown);
        paused.PausedSinceUtc = DateTime.MinValue;
        v = Views.Build(s, n0, null, paused);
        Check("already paused when the widget started: doesn't take over", v[Smart.Pick(v)].Kind == ViewKind.Countdown);
        NowPlayingInfo blank = song.Clone();
        blank.Title = "";
        Check("no song title: no Now Playing view", Views.Build(s, n0, null, blank).Count == 2);
        s.NowPlaying.Enabled = false;
        Check("Now Playing turned off in settings: no view", Views.Build(s, n0, null, song).Count == 2);
        s.NowPlaying.Enabled = true;
        float prog = Views.MediaTimes(song, n0u.AddSeconds(10.6), out string el, out string lf);
        Check("position runs on while playing: 0:44 and -3:02", el == "0:44" && lf == "-3:02" && Math.Abs(prog - 44.6 / 226) < 0.001);
        Views.MediaTimes(song, n0u.AddMinutes(10), out el, out lf);
        Check("position stops at the end of the song", el == "3:46" && lf == "-0:00");
        paused.Playing = false;
        Views.MediaTimes(paused, n0u.AddMinutes(1), out el, out _);
        Check("paused position stays put", el == "0:34");
        Check("hour-long times read 1:02:03", NowPlayingInfo.Format(3723) == "1:02:03");
        Check("grey cover leaves the glass untinted", AlbumArt.MainColour(Enumerable.Repeat(unchecked((int)0xFF808080), 64 * 64).ToArray(), 64) == null);
        Color? red = AlbumArt.MainColour(Enumerable.Repeat(unchecked((int)0xFFC01010), 64 * 64).ToArray(), 64);
        Check("red cover tints red", red is Color rc && rc.R > rc.G * 2 && rc.R > rc.B * 2);
        NowPlayingInfo later = song.Clone();
        later.Position = TimeSpan.FromSeconds(90);
        NowPlayingInfo next = song.Clone();
        next.Title = "Poison";
        ViewModel a0 = Views.NowPlaying(s, song, n0u), a1 = Views.NowPlaying(s, later, n0u), a2 = Views.NowPlaying(s, next, n0u);
        Check("progress alone redraws only the bar; a new song crossfades", a0.FadeKey == a1.FadeKey && a0.StaticKey == a1.StaticKey && a0.FadeKey != a2.FadeKey);

        foreach (float scale in new[] { 0.6f, 1f, 1.5f, 2f }) // 864p laptop to 4K TV and up
        {
            using var pa = new PanelArt(scale, (int)Math.Round(8 * scale));
            List<string> problems = pa.LayoutProblems();
            Check($"Now Playing layout at scale {scale}: everything inside its redraw area" + (problems.Count > 0 ? " (" + string.Join("; ", problems) + ")" : ""), problems.Count == 0);
        }

        // agenda + next up
        DateTime d17 = new(2026, 11, 17, 10, 0, 0, DateTimeKind.Local);
        string spark = "{\"events\":[" +
            "{\"id\":\"a\",\"title\":\"Dentist\",\"start\":\"2026-11-17T14:30:00-06:00\",\"end\":\"2026-11-17T15:30:00-06:00\",\"all_day\":false,\"location\":\"Main St Dental\",\"calendar\":\"Home\"}," +
            "{\"id\":\"b\",\"title\":\"Mom's birthday\",\"start\":\"2026-11-17\",\"end\":\"2026-11-18\",\"all_day\":true}," +
            "{\"id\":\"c\",\"title\":\"Haircut\",\"start\":\"2026-11-18T09:00:00-06:00\",\"end\":\"2026-11-18T09:45:00-06:00\",\"all_day\":false}]}";
        List<AgendaItem> evs = Agenda.ParseSpark(spark);
        DateTime dentistAt = DateTimeOffset.Parse("2026-11-17T14:30:00-06:00", CultureInfo.InvariantCulture).LocalDateTime;
        Check("calendar: Spark events read (timed with its offset, all-day as all-day)",
            evs.Count == 3 && evs[0].HasTime && evs[0].Start == dentistAt && evs[0].Where == "Main St Dental" && evs[1].AllDay && !evs[1].HasTime);
        bool threw = false;
        try { Agenda.ParseSpark("{\"error\":{\"message\":\"Spark CLI can't access your Spark Desktop application.\"}}"); } catch (InvalidOperationException) { threw = true; }
        Check("calendar: Spark closed is reported, not read as an empty day", threw);
        string todo = "{\"results\":[" +
            "{\"id\":\"1\",\"content\":\"Pay **phone** bill\",\"priority\":4,\"project_id\":\"p\",\"checked\":false,\"due\":{\"date\":\"2026-11-16\",\"is_recurring\":false,\"string\":\"yesterday\"}}," +
            "{\"id\":\"2\",\"content\":\"Dentist\",\"priority\":4,\"project_id\":\"i\",\"due\":{\"date\":\"2026-11-17T14:30:00\",\"string\":\"today 2:30pm\"}}," +
            "{\"id\":\"3\",\"content\":\"[Call the bank](https://example.com)\",\"priority\":2,\"project_id\":\"p\",\"due\":{\"date\":\"2026-11-17\"}}," +
            "{\"id\":\"4\",\"content\":\"Already done\",\"checked\":true,\"due\":{\"date\":\"2026-11-17\"}}],\"next_cursor\":null}";
        var projects = new Dictionary<string, string> { ["p"] = "Errands", ["i"] = "Inbox" };
        List<AgendaItem> tks = Agenda.ParseTodoist(todo, projects, out string cursor);
        Check("todoist: tasks read (markdown removed, done ones skipped, times kept)",
            tks.Count == 3 && tks[0].Title == "Pay phone bill" && tks[0].Priority == 4 && !tks[0].HasTime && tks[0].Group == "Errands" &&
            tks[1].HasTime && tks[1].Start == new DateTime(2026, 11, 17, 14, 30, 0) && tks[2].Title == "Call the bank" && cursor == null);
        List<AgendaItem> merged = Agenda.Merge(evs, tks);
        Check("an appointment in both Apple Calendar and Todoist shows once", merged.Count(i => i.Title == "Dentist") == 1 && merged.Count == 5 && evs[0].AlsoInTodoist);
        List<AgendaItem> todayList = Agenda.Today(merged, d17);
        Check("agenda order: coming up by time, then overdue, then all-day, then today's tasks",
            todayList.Select(i => i.Title).SequenceEqual(new[] { "Dentist", "Pay phone bill", "Mom's birthday", "Call the bank" }));
        List<AgendaRow> rows = todayList.Select(i => Views.Row(i, d17)).ToList();
        Check("agenda rows: time, overdue date in red, all day, untimed task",
            rows[0].Time == Agenda.Time(dentistAt) && rows[0].Marker == RowMarker.Bar && rows[1].Time == "NOV 16" && rows[1].Alert &&
            rows[2].Time == "ALL DAY" && rows[3].Time == "" && rows[3].Marker == RowMarker.Ring && rows[3].Right == "Errands");
        DateTime before = dentistAt.AddMinutes(-10);
        AgendaItem nu = Agenda.NextUp(merged, before, 15);
        ViewModel nuv = nu == null ? null : Views.NextUp(nu, before);
        Check("next up: 10 minutes before the dentist, counting 10:00", nuv != null && nuv.Detail == "Dentist" && nuv.Values.SequenceEqual(new[] { "10", "00" }));
        Check("next up: nothing 30 minutes out, nothing once it starts",
            Agenda.NextUp(merged, dentistAt.AddMinutes(-30), 15) == null && Agenda.NextUp(merged, dentistAt.AddSeconds(1), 15) == null);
        AgendaItem started = Agenda.NextUp(merged, dentistAt.AddMinutes(2), 15, 5);
        ViewModel sv = started == null ? null : Views.NextUp(started, dentistAt.AddMinutes(2));
        Check("next up holds 5 minutes after the start as NOW · STARTED", sv != null && sv.Title == "NOW" && sv.Big == "STARTED" && sv.Values == null);
        Check("…and is gone after those 5 minutes", Agenda.NextUp(merged, dentistAt.AddMinutes(5).AddSeconds(1), 15, 5) == null);
        Check("reaching the start rises into place (new fade key)", nuv != null && sv != null && nuv.FadeKey != sv.FadeKey && nuv.Id == sv.Id);
        Check("default settings: next up 15 min before, held 5 min after", s.Agenda.NextUpMinutes == 15 && s.Agenda.NextUpHoldMinutes == 5);
        var agendaData = new AgendaData { Events = evs, Tasks = tks, CalendarUtc = DateTime.UtcNow, TodoistConnected = true };
        v = Views.Build(s, before, null, song, agendaData);
        Check("next up beats a playing song and the pinned countdown", v[Smart.Pick(v)].Kind == ViewKind.NextUp);
        v = Views.Build(s, new DateTime(2026, 11, 18, 23, 50, 0), null, song, new AgendaData
        {
            Events = new List<AgendaItem> { new() { Source = AgendaSource.Calendar, Title = "Late call", Start = new DateTime(2026, 11, 18, 23, 59, 0), End = new DateTime(2026, 11, 19, 0, 30, 0), HasTime = true } },
        });
        Check("GTA's final hour still beats next up", v[Smart.Pick(v)].Kind == ViewKind.Countdown);
        var many = Enumerable.Range(0, 6).Select(n => new AgendaItem { Source = AgendaSource.Todoist, Title = "Task " + n, Start = d17.Date }).ToList();
        ViewModel big = Views.AgendaView(s, new AgendaData { Tasks = many, TodoistConnected = true }, many, d17);
        Check("a long day shows three lines and \"+ 3 more · 1 of 2\"", big.Rows.Count == 4 && big.Rows[3].More && big.Rows[3].Title.StartsWith("+ 3 more") && big.Rows[3].Title.EndsWith("1 of 2"));
        var aui = new AgendaUi { Page = 1 };
        ViewModel page2 = Views.AgendaView(s, new AgendaData { Tasks = many, TodoistConnected = true }, many, d17, aui);
        Check("…\"+ N more\" pages on, then back to the top", page2.Rows.Count == 4 && page2.Rows[0].Title == "Task 3" && page2.Rows[3].Title.StartsWith("Back to the top"));
        aui = new AgendaUi();
        aui.Completing["Task 0"] = DateTime.UtcNow.AddSeconds(5);
        many.ForEach(t => t.Id = t.Title);
        ViewModel ticking = Views.AgendaView(s, new AgendaData { Tasks = many, TodoistConnected = true }, many, d17, aui);
        Check("a ticked task stays in place, struck through, while Undo is offered", ticking.Rows[0].Completing && ticking.Rows[0].Title == "Task 0" && !ticking.Rows[1].Completing);
        aui.Completing.Clear();
        aui.Done.Add("Task 0");
        ViewModel afterDone = Views.AgendaView(s, new AgendaData { Tasks = many, TodoistConnected = true }, many, d17, aui);
        Check("once sent to Todoist it's hidden right away", afterDone.Rows[0].Title == "Task 1" && afterDone.Rows.Count(r => !r.More) == 3);
        Check("quick add shows only with Todoist connected", afterDone.CanAdd && !Views.AgendaView(s, new AgendaData { Tasks = many }, many, d17).CanAdd);
        var dismiss = new AgendaUi();
        dismiss.Dismissed.Add(nuv?.Id ?? "");
        Check("dismissing Next up hides it", Views.Build(s, before, null, null, agendaData, dismiss).All(x => x.Kind != ViewKind.NextUp));
        Check("meeting links: Zoom in the notes wins over another link",
            Agenda.MeetingLink("https://example.com/menu", "Join: https://us02web.zoom.us/j/123?pwd=x.") == "https://us02web.zoom.us/j/123?pwd=x");
        Check("directions only for a real place, never for a link", Agenda.Directions(Agenda.Place(evs[0])).Contains("Main%20St%20Dental") &&
            Agenda.Place(new AgendaItem { Where = "https://meet.google.com/abc" }) == null);
        AgendaItem card = evs[0];
        var cardUi = new AgendaUi { CardId = card.Id };
        ViewModel withCard = Views.AgendaView(s, new AgendaData { Events = evs, CalendarUtc = DateTime.UtcNow }, evs, d17, cardUi);
        Check("clicking an event opens its card with directions", withCard.Card != null && withCard.Card.Title == "Dentist" && withCard.Card.MapsUrl != null && withCard.Card.JoinUrl == null);
        Check("per-app volume finds the player by its media ID", AppVolume.Key("CiderCollective.Cider_a6qxe093bx5xj!App") == "CiderCollective.Cider" && AppVolume.Key("Spotify.exe") == "Spotify");
        // Home and the view order (1.0)
        ViewModel home = Views.Build(s, before, new WeatherNow { Temp = 41, Code = 2, High = 52, Low = 33 }, song, agendaData)[0];
        Check("Home leads, with weather, next event, tasks, music and the countdown",
            home.Kind == ViewKind.Home && home.Values.Length == 2 && home.Lines.Select(l => l.Label).SequenceEqual(new[] { "WEATHER", "NEXT", "TASKS", "PLAYING", "COUNTDOWN" }) &&
            home.Lines[0].Text == "41°  Partly cloudy  ·  52° / 33°" && home.Lines[1].Text.EndsWith("Dentist") && home.Lines[2].Alert && home.Lines[4].Target == "countdown:" + gta.Name);
        s.FirstView = "clock";
        Check("first view can be the big clock instead", Views.Build(s, before, null, null)[0].Kind == ViewKind.Clock);
        s.FirstView = "home";
        s.ViewOrder = new List<string> { "nowplaying", "agenda", "nextup", "countdowns", "clock" };
        s.Agenda.TomorrowFromHour = 0; // "before" is 2:20 PM Central, which is evening in UTC (CI): no Tomorrow list in this check
        List<ViewKind> kinds = Views.Build(s, before, null, song, agendaData).Select(x => x.Kind).ToList();
        Check("views follow the order chosen in Settings", kinds.SequenceEqual(new[] { ViewKind.Home, ViewKind.NowPlaying, ViewKind.Agenda, ViewKind.NextUp, ViewKind.Countdown }));
        s.Agenda.TomorrowFromHour = 18;
        s.ViewOrder = new List<string>(Settings.DefaultOrder);
        s.ShowClockView = true;
        Check("with Home first, the big clock can stay as its own view", Views.Build(s, before, null, null).Any(x => x.Kind == ViewKind.Clock));
        s.ShowClockView = false;
        Settings odd = Settings.Parse("{ \"appearance\": { \"size\": 500, \"glass\": -3, \"position\": \"middle\", \"accent\": \"nope\" }, \"viewOrder\": [ \"agenda\", \"bogus\" ], \"firstView\": \"x\" }");
        Check("odd settings are made safe (size, glass, position, accent, order, first view)",
            odd.Appearance.Size == 160 && odd.Appearance.Glass == 0 && odd.Appearance.Position == "center" && odd.Appearance.AccentColor.R == 61 && odd.Appearance.AccentColor.B == 255 &&
            odd.ViewOrder.SequenceEqual(new[] { "agenda", "forecast", "nextup", "nowplaying", "countdowns", "timers", "markets", "portfolio", "clock" }) && odd.FirstView == "home");
        Check("countdown distance reads simply", Views.Until(new DateTime(2026, 11, 20, 12, 0, 0), new DateTime(2026, 11, 18, 12, 0, 0)) == "2 days" &&
            Views.Until(new DateTime(2026, 11, 18, 17, 20, 0), new DateTime(2026, 11, 18, 12, 0, 0)) == "5 h 20 min");
        Settings round = Settings.Parse(s.ToJson());
        Check("settings save and read back the same", round.Weather.Place == "Kansas City" && round.Countdowns.Count == 1 && round.Countdowns[0].Pinned == gta.Pinned &&
            round.Agenda.Calendar && round.NowPlaying.Apps.SequenceEqual(new[] { "Cider" }) && round.Countdowns[0].Valid);
        using (var hp = new PanelArt(1, 8))
        {
            var hf = new FrameState { View = ticking, DotCount = 3, DotIndex = 1 };
            List<Hit> hits = hp.Hits(hf);
            Check("agenda: a task's ring completes it, its title opens it, a ticked one offers Undo",
                hits.Any(h => h.Kind == HitKind.Undo && h.Index == 0) && hits.Any(h => h.Kind == HitKind.TaskDone && h.Index == 1) &&
                hits.Any(h => h.Kind == HitKind.TaskOpen && h.Index == 1) && hits.Any(h => h.Kind == HitKind.More) && hits.Any(h => h.Kind == HitKind.AddTask));
            Check("dots and both edges switch views", hits.Count(h => h.Kind == HitKind.Dot) == 3 && hits.Any(h => h.Kind == HitKind.EdgePrev) && hits.Any(h => h.Kind == HitKind.EdgeNext));
            hf.View = withCard;
            hits = hp.Hits(hf);
            Check("with a card open only its buttons act", hits.Any(h => h.Kind == HitKind.CardClose) && hits.Any(h => h.Kind == HitKind.CardDirections) &&
                !hits.Any(h => h.Kind is HitKind.EventOpen or HitKind.TaskDone));
            hf.View = Views.Clock(s, pm, new WeatherNow { Temp = 41, Code = 2, High = 52, Low = 33 });
            Check("clock: the date and the weather act, the digits between them don't",
                hp.Hits(hf).Any(h => h.Kind == HitKind.Date) && hp.Hits(hf).Any(h => h.Kind == HitKind.Weather) && !hp.HitTest(hf, hp.W / 2, hp.H / 2).Any);
        }
        List<AgendaItem> timedOnly = evs.Where(i => !i.AllDay).ToList(); // an all-day event rightly stays "today" until midnight
        ViewModel empty = Views.AgendaView(s, new AgendaData { Events = timedOnly, CalendarUtc = DateTime.UtcNow, TodoistConnected = true }, timedOnly, new DateTime(2026, 11, 17, 23, 0, 0));
        Check("an empty evening says so and previews tomorrow", empty.Rows.Count == 0 && empty.Detail == "Nothing else today" && empty.Footer != null && empty.Footer.Contains("Haircut"));
        bool credOk = Credentials.Write("selftest-value", "CarsGlance:SelfTest") && Credentials.Read("CarsGlance:SelfTest") == "selftest-value";
        credOk &= Credentials.Delete("CarsGlance:SelfTest") && Credentials.Read("CarsGlance:SelfTest") == null;
        Check("Credential Manager: save, read back, delete (test entry)", credOk);

        // covers: invisible overlays don't count (NVIDIA's full-screen overlay stopped the main monitor's animations)
        Check("NVIDIA's invisible overlay (layered, click-through, alpha 0) isn't a cover", Native.IsSeeThrough(0x080800A0, 0));
        Check("a click-through layered overlay isn't a cover", Native.IsSeeThrough(0x00080020, null));
        Check("an ordinary app window is a cover", !Native.IsSeeThrough(0x00000100, null) && !Native.IsSeeThrough(0x00080000, 255));

        // motion
        var mf = new FrameState();
        Motion.Transition(mf, 0, 1, false, 1);
        Check("switch starts with the new view off to the right and invisible", Math.Abs(mf.NewOffset.X - 64) < 0.01 && mf.NewAlpha == 0 && mf.OldAlpha == 1);
        Motion.Transition(mf, 0.3f, 1, false, 1);
        Check("mid-switch the two views barely overlap (no double exposure)", Math.Min(mf.OldAlpha, mf.NewAlpha) < 0.2f);
        Motion.Transition(mf, 0, -1, false, 1);
        Check("going back, it comes from the left", mf.NewOffset.X < 0 && mf.OldOffset.X >= 0);
        Motion.Transition(mf, 1, 1, false, 1);
        Check("switch ends exactly in place", mf.NewOffset == PointF.Empty && mf.NewAlpha == 1 && mf.OldAlpha == 0);
        Motion.Transition(mf, 0, 1, true, 1);
        Check("a new song rises from below", mf.NewOffset.X == 0 && mf.NewOffset.Y > 0);
        (float wl, float wr) = Motion.Worm(0, 2, 0, 0.4f);
        (float ml, float mr) = Motion.Worm(0, 2, 0.4f, 0.4f);
        (float el2, float er2) = Motion.Worm(0, 2, 1, 0.4f);
        Check("page pill starts on the old dot, stretches while moving, lands on the new one",
            Math.Abs(wl + 0.4f) < 0.001 && Math.Abs(wr - 0.4f) < 0.001 && mr - ml > 0.8f + 0.3f && Math.Abs(el2 - 1.6f) < 0.001 && Math.Abs(er2 - 2.4f) < 0.001);
        using (GraphicsPath play = Motion.PlayPause(PointF.Empty, 1, 0), pause = Motion.PlayPause(PointF.Empty, 1, 1))
        {
            RectangleF pb0 = play.GetBounds(), pb1 = pause.GetBounds();
            Check("play/pause morph: a triangle at 0, two bars at 1", Math.Abs(pb0.Left + 10) < 0.01 && Math.Abs(pb0.Right - 16) < 0.01 && Math.Abs(pb1.Left + 13.5f) < 0.01 && Math.Abs(pb1.Right - 13.5f) < 0.01);
        }
        using (var ba = new Bitmap(2, 1, System.Drawing.Imaging.PixelFormat.Format32bppPArgb))
        using (var bb = new Bitmap(2, 1, System.Drawing.Imaging.PixelFormat.Format32bppPArgb))
        using (var bd = new Bitmap(2, 1, System.Drawing.Imaging.PixelFormat.Format32bppPArgb))
        {
            ba.SetPixel(0, 0, Color.White); bb.SetPixel(0, 0, Color.White);       // same in both
            ba.SetPixel(1, 0, Color.Black); bb.SetPixel(1, 0, Color.FromArgb(255, 200, 200, 200));
            Motion.Blend(ba, bb, 0.5f, bd);
            Color same = bd.GetPixel(0, 0), mid = bd.GetPixel(1, 0);
            Check("crossfade keeps unchanged text fully solid, blends what changed", same.A == 255 && same.R == 255 && Math.Abs(mid.R - 100) <= 1);
        }
        Check("hover easing moves by time, not frames", Math.Abs(Motion.Toward(0, 1, 85, 170) - 0.5f) < 0.001 && Motion.Toward(0.9f, 1, 85, 170) == 1);

        CalendarChecks(Check);
        WeatherChecks(Check);
        TimerChecks(Check);
        MarketsChecks(Check);
        return results;
    }

    // 1.2 Weather+: the forecast, rain soon, air, UV, sun times, the Forecast view and the NWS alerts.
    static void WeatherChecks(Action<string, bool> Check)
    {
        var now = new DateTime(2026, 12, 18, 14, 20, 0, DateTimeKind.Local); // a Friday afternoon
        Settings s = Settings.Parse("{ \"weather\": { \"place\": \"Kansas City\", \"latitude\": 39.10, \"longitude\": -94.58 } }");
        WeatherNow w = Weather.Parse(Samples.ForecastJson(now, wetFrom: 4), DateTime.UtcNow);
        w.Aqi = 56;
        Check("forecast: now, 16 hours, 6 days, today's high and low", w.Temp == 41 && w.Feels == 35 && w.Hours.Count == 16 && w.Days.Count == 6 &&
            w.High == 52 && w.Low == 33 && w.RainPct == 20 && w.IsDay && w.Hours[0].Time == now.Date.AddHours(14));
        Check("forecast: days keep the city's own dates, sun times are local", w.Days[0].Date == now.Date && w.Days[1].Date == now.Date.AddDays(1) &&
            w.Days[0].Sunset == now.Date.AddHours(16).AddMinutes(58));
        Check("rain soon: the first wet 15 minutes, rounded to 5", Weather.RainSoon(w, now.ToUniversalTime()) == "Rain in about 40 min");
        Check("rain soon: a few minutes when it's about to start", Weather.RainSoon(w, now.Date.AddHours(14).AddMinutes(58).ToUniversalTime()) == "Rain in a few minutes");
        WeatherNow wet = Weather.Parse(Samples.ForecastJson(now, wetFrom: 4, code: 61), DateTime.UtcNow);
        Check("rain soon: nothing while it's already raining", Weather.RainSoon(wet, now.ToUniversalTime()) == null);
        Check("rain soon: snow says snow", Weather.RainSoon(Weather.Parse(Samples.ForecastJson(now, wetFrom: 3, snow: true), DateTime.UtcNow), now.ToUniversalTime()) == "Snow in about 25 min");
        Check("rain soon: nothing when the next two hours are dry", Weather.RainSoon(Weather.Parse(Samples.ForecastJson(now, wetFrom: -1), DateTime.UtcNow), now.ToUniversalTime()) == null);
        Check("air quality and UV read in words", Weather.AqiText(42) == "GOOD" && Weather.AqiText(56) == "MODERATE" && Weather.AqiText(151) == "UNHEALTHY" &&
            Weather.UvText(2.2) == "LOW" && Weather.UvText(6) == "HIGH" && Weather.UvText(7.6) == "VERY HIGH" && Weather.ParseAqi("{ \"current\": { \"us_aqi\": 56 } }") == 56 &&
            Weather.ParseAqi("{ \"current\": { } }") == -1);
        Check("sun: the next sunrise or sunset", Weather.SunLine(w, now) == "SUNSET 4:58 PM" && Weather.SunLine(w, now.Date.AddHours(6)) == "SUNRISE 7:31 AM" &&
            Weather.SunLine(w, now.Date.AddHours(18)) == "SUNRISE 7:32 AM");
        Check("only city-level positions are sent", WeatherService.ForecastUrl(s.Weather).Contains("latitude=39.10&longitude=-94.58") &&
            WeatherService.AirUrl(s.Weather).Contains("latitude=39.10&longitude=-94.58") && AlertService.Url(s.Weather) == "https://api.weather.gov/alerts/active?point=39.1,-94.58");

        List<ViewModel> vs = Views.Build(s, now, w, null);
        ViewModel fc = vs.FirstOrDefault(v => v.Kind == ViewKind.Forecast);
        ForecastData f = fc?.Forecast;
        Check("Forecast view: the next 12 hours from the next full hour, 5 days from today",
            f != null && f.Hours.Count == 12 && f.Hours[0].Label == "3PM" && f.Hours[9].Label == "12AM" && f.Days.Select(d => d.Label).SequenceEqual(new[] { "TODAY", "SAT", "SUN", "MON", "TUE" }) &&
            f.Days[1].RainPct == 80 && f.Days[1].Low == "38°" && f.Temp == "41°" && f.Desc == "Partly cloudy" && f.Status == "KANSAS CITY");
        Check("Forecast view: feels like, rain soon, air and the sunset (four lines at most, UV gives way)",
            f != null && f.Facts.Select(x => x.Text).SequenceEqual(new[] { "Feels like 35°", "Rain in about 40 min", "AIR 56  ·  MODERATE", "SUNSET 4:58 PM" }) && f.Facts[1].Tone == FactTone.Accent);
        w.Aqi = -1;
        f = Views.Forecast(s, now, w).Forecast;
        Check("Forecast view: UV in the daytime when there's room", f.Facts.Any(x => x.Text == "UV 2  ·  LOW"));
        s.Use24HourClock = true;
        Check("Forecast view: 24-hour labels", Views.Forecast(s, now, w).Forecast.Hours[0].Label == "15");
        s.Use24HourClock = false;
        s.Weather.ForecastView = false;
        Check("Forecast view: off in Settings, or no weather, means no view",
            Views.Build(s, now, w, null).All(v => v.Kind != ViewKind.Forecast) && Views.Build(Settings.Parse("{}"), now, null, null).All(v => v.Kind != ViewKind.Forecast));
        s.Weather.ForecastView = true;
        HomeLine wl = Views.Build(s, now, w, null)[0].Lines[0];
        Check("Home: rain on the way replaces the rest of the line, in the accent colour", wl.Text == "41°  ·  Rain in about 40 min" && wl.Alert);
        Settings old = Settings.Parse("{ \"viewOrder\": [ \"nextup\", \"agenda\", \"nowplaying\", \"countdowns\", \"clock\" ] }");
        Check("an order saved before 1.2 gets the forecast right after the agenda",
            old.ViewOrder.SequenceEqual(new[] { "nextup", "agenda", "forecast", "nowplaying", "countdowns", "timers", "markets", "portfolio", "clock" }));
        Settings defaults = Settings.Parse(File.ReadAllText(Paths.DefaultSettingsFile));
        Check("public defaults for 1.2: forecast, rain soon, air quality and alerts on",
            defaults.Weather.ForecastView && defaults.Weather.RainSoon && defaults.Weather.AirQuality && defaults.Weather.Alerts && defaults.Weather.AlertNotify);

        // alerts
        List<WeatherAlert> all = Alerts.Parse(Samples.AlertsJson(now, "tornado", "watch", "watch-update", "advisory", "cancel", "test", "amber"), now.ToUniversalTime());
        Check("alerts: real weather only (no tests, cancels or AMBER alerts), warnings first, a repeated event once",
            all.Select(a => a.Event).SequenceEqual(new[] { "Tornado Warning", "Winter Storm Watch", "Wind Advisory" }) &&
            all[0].Level == AlertLevel.Warning && all[0].Extreme && all[1].Level == AlertLevel.Watch && all[2].Level == AlertLevel.Advisory);
        Check("alerts: the repeated watch carries both ids and lasts the longest",
            all[1].Keys.Count() == 2 && all[1].Until == now.Date.AddDays(2).AddHours(11) && all[1].Onset == now.Date.AddDays(1).AddHours(5));
        const string tornado = "Tornado. TAKE COVER NOW! Move to a basement or an interior room on the lowest floor of a sturdy building. Avoid windows.";
        Check("alerts: what's happening in a sentence (a storm warning says what to do)", Alerts.Summary(all[0]) == tornado && Alerts.Summary(all[1]).StartsWith("Heavy snow possible. Total snow") &&
            Alerts.Summary(all[2]) == "Gusty winds this afternoon.");
        Check("alerts: when, in plain words", Alerts.When(all[0], now) == "Until 3:20 PM" && Alerts.When(all[1], now) == "Tomorrow 5 AM to Sun 11 AM" &&
            Alerts.Until(all[1], now) == "until Sun 11 AM");
        Check("alerts: a refused position isn't asked about again right away",
            Alerts.OutOfArea(System.Net.HttpStatusCode.BadRequest) && Alerts.OutOfArea(System.Net.HttpStatusCode.NotFound) &&
            !Alerts.OutOfArea(System.Net.HttpStatusCode.ServiceUnavailable) && !Alerts.OutOfArea(null));
        Check("alerts: only for US positions", Alerts.Covers(39.1, -94.58) && Alerts.Covers(21.3, -157.8) && !Alerts.Covers(51.5, -0.1) && !Alerts.Covers(-33.9, 151.2));

        var song = new NowPlayingInfo { Title = "Song", Artist = "Band", Playing = true };
        List<ViewModel> av = Views.Build(s, now, w, song, alerts: all);
        ViewModel alert = av[1];
        Check("a new warning gets its own view, second, and takes the screen over music",
            alert.Kind == ViewKind.Alert && alert.Claim && av[Smart.Pick(av)] == alert && alert.Title == "WEATHER WARNING" && alert.Detail == "Tornado Warning" &&
            alert.Footer == "Until 3:20 PM  ·  +1 more alert" && alert.Note == tornado && alert.Level == AlertLevel.Warning);
        Check("Home: the alert line follows the weather", av[0].Lines.Select(l => l.Label).Take(2).SequenceEqual(new[] { "WEATHER", "ALERT" }) &&
            av[0].Lines[1].Text == "Tornado Warning  ·  until 3:20 PM" && av[0].Lines[1].Target == "alert" && av[0].Lines[1].Alert);
        Check("Forecast: the alert names itself in the title row", av.First(v => v.Kind == ViewKind.Forecast).Forecast.Status == "TORNADO WARNING");
        all[0].Acknowledged = true;
        av = Views.Build(s, now, w, song, alerts: all);
        Check("once seen, a warning stays a view but no longer takes over", av.Any(v => v.Kind == ViewKind.Alert && !v.Claim) && av[Smart.Pick(av)].Kind == ViewKind.NowPlaying);
        List<WeatherAlert> watchOnly = all.Where(a => a.Level != AlertLevel.Warning).ToList();
        ViewModel wv = Views.Build(s, now, w, null, alerts: watchOnly).FirstOrDefault(v => v.Kind == ViewKind.Alert);
        Check("a watch is a view that waits its turn", wv != null && wv.Title == "WEATHER WATCH" && !wv.Claim && wv.Footer == "Tomorrow 5 AM to Sun 11 AM");
        List<WeatherAlert> advisory = all.Where(a => a.Level == AlertLevel.Advisory).ToList();
        List<ViewModel> adv = Views.Build(s, now, w, null, alerts: advisory);
        Check("an advisory only shows in the Forecast's title row", adv.All(v => v.Kind != ViewKind.Alert) && adv[0].Lines.All(l => l.Label != "ALERT") &&
            adv.First(v => v.Kind == ViewKind.Forecast).Forecast.Status == "WIND ADVISORY");
        s.Weather.Alerts = false;
        Check("alerts off in Settings: no alert view, no Home line", Views.Build(s, now, w, null, alerts: all).All(v => v.Kind != ViewKind.Alert && (v.Lines == null || v.Lines.All(l => l.Label != "ALERT"))));
        s.Weather.Alerts = true;

        var state = new GlanceState();
        GlanceState.Mark(state.AlertsSeen, all[1]);
        List<WeatherAlert> later = Alerts.Parse(Samples.AlertsJson(now, "watch-update2", "warning-upgrade"), now.ToUniversalTime());
        Check("an update of a seen alert stays seen; an upgrade to a warning is new",
            GlanceState.Has(state.AlertsSeen, later.First(a => a.Event == "Winter Storm Watch")) && !GlanceState.Has(state.AlertsSeen, later.First(a => a.Event == "Winter Storm Warning")));
        state.Prune(now.AddDays(5).ToUniversalTime());
        Check("seen alerts are forgotten a day after they end", state.AlertsSeen.Count == 0);
        var n = new NotificationSetting();
        Check("an extreme warning gets through during a game; others wait",
            !Reminders.Allowed(n, false, true) && Reminders.Allowed(n, false, true, urgent: true) && !Reminders.Allowed(new NotificationSetting { When = "off" }, false, true, urgent: true));
        Check("a warning that comes during a game waits for it to end, an extreme one doesn't",
            Reminders.HeldByGame(n, true, false) && !Reminders.HeldByGame(n, true, true) && !Reminders.HeldByGame(n, false, false) &&
            !Reminders.HeldByGame(new NotificationSetting { QuietInGames = false }, true, false) && !Reminders.HeldByGame(new NotificationSetting { When = "off" }, true, false));
        Check("a warning as a notification", Reminders.AlertText(all[0], now) == ("Tornado Warning", "Until 3:20 PM\n" + tornado));

        // drawing: both views draw, and click where they should
        using var art = new PanelArt(1, 8);
        all[0].Acknowledged = false;
        av = Views.Build(s, now, w, song, alerts: all);
        bool drew = true;
        foreach (ViewModel v in av.Where(v => v.Kind is ViewKind.Forecast or ViewKind.Alert))
            try { art.EnsureContent(v); } catch { drew = false; }
        Check("the Forecast and Alert views draw", drew);
        var hf = new FrameState { View = av[1], DotCount = av.Count, DotIndex = 1 };
        List<Hit> hits = art.Hits(hf);
        Check("alert: Got it and Details", hits.Any(h => h.Kind == HitKind.AlertGotIt) && hits.Any(h => h.Kind == HitKind.AlertDetails));
        all[0].Acknowledged = true;
        hf.View = Views.Build(s, now, w, song, alerts: all)[1];
        Check("alert: once seen, only Details", !art.Hits(hf).Any(h => h.Kind == HitKind.AlertGotIt) && art.Hits(hf).Any(h => h.Kind == HitKind.AlertDetails));
        hf.View = av.First(v => v.Kind == ViewKind.Forecast);
        hits = art.Hits(hf);
        Check("forecast: a click opens the full forecast; the alert in the title row opens the alert",
            hits.Any(h => h.Kind == HitKind.Forecast) && hits.Any(h => h.Kind == HitKind.AlertOpen && h.Plate) && !new Hit(HitKind.Forecast, Rectangle.Empty).Plate);
    }

    // 1.1: calendars without Spark, folding, Tomorrow, reminders and the morning briefing.
    static void CalendarChecks(Action<string, bool> Check)
    {
        const string ics = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Glance selftest//EN\r\nX-WR-CALNAME:Team\r\nX-APPLE-CALENDAR-COLOR:#FF9500FF\r\n" +
            "BEGIN:VEVENT\r\nUID:weekly-1\r\nDTSTART:20261201T150000Z\r\nDTEND:20261201T160000Z\r\nRRULE:FREQ=WEEKLY;BYDAY=TU\r\nEXDATE:20261208T150000Z\r\n" +
            "SUMMARY:Standup\r\nLOCATION:https://meet.google.com/abc-defg-hij\r\nEND:VEVENT\r\n" +
            "BEGIN:VEVENT\r\nUID:weekly-1\r\nRECURRENCE-ID:20261215T150000Z\r\nDTSTART:20261215T170000Z\r\nDTEND:20261215T180000Z\r\nSUMMARY:Standup (moved)\r\nEND:VEVENT\r\n" +
            "BEGIN:VEVENT\r\nUID:allday-1\r\nDTSTART;VALUE=DATE:20261215\r\nDTEND;VALUE=DATE:20261216\r\nSUMMARY:Holiday party\r\nEND:VEVENT\r\n" +
            "BEGIN:VEVENT\r\nUID:cancel-1\r\nDTSTART:20261215T200000Z\r\nDTEND:20261215T210000Z\r\nSTATUS:CANCELLED\r\nSUMMARY:Cancelled thing\r\nEND:VEVENT\r\n" +
            "END:VCALENDAR\r\n";
        DateTime d15 = new(2026, 12, 15, 0, 0, 0, DateTimeKind.Local);
        Ical.Net.Calendar cal = Ics.Load(ics);
        List<AgendaItem> dec15 = Ics.Events(cal, d15, d15.AddDays(1), "Team", null, "t:");
        DateTime moved = new DateTime(2026, 12, 15, 17, 0, 0, DateTimeKind.Utc).ToLocalTime();
        Check("ICS: a calendar's own name and colour (Apple's #RRGGBBAA)", Ics.Name(cal) == "Team" && Ics.CalendarColor(cal) is Color oc && oc.R == 255 && oc.G == 0x95 && oc.B == 0);
        Check("ICS: a moved occurrence replaces the original (and keeps its new time)",
            dec15.Count(i => i.Title.StartsWith("Standup")) == 1 && dec15.Any(i => i.Title == "Standup (moved)" && i.Start == moved && i.HasTime));
        Check("ICS: all-day events are all-day, cancelled ones are left out",
            dec15.Any(i => i.Title == "Holiday party" && i.AllDay && !i.HasTime && i.Start == d15.Date) && !dec15.Any(i => i.Title.StartsWith("Cancelled")));
        DateTime d8 = new(2026, 12, 8, 0, 0, 0, DateTimeKind.Local), d22 = new(2026, 12, 22, 0, 0, 0, DateTimeKind.Local);
        List<AgendaItem> dec22 = Ics.Events(cal, d22, d22.AddDays(1), "Team", null, "t:");
        Check("ICS: a weekly event repeats, minus its excluded date",
            !Ics.Events(cal, d8, d8.AddDays(1), "Team", null, "t:").Any(i => i.Title == "Standup") &&
            dec22.Any(i => i.Title == "Standup" && i.Start == new DateTime(2026, 12, 22, 15, 0, 0, DateTimeKind.Utc).ToLocalTime() && i.Group == "Team" && i.Color?.G == 0x95));
        Check("ICS: each occurrence has its own id; the meeting link is found", dec22.Count(i => i.Title == "Standup") == 1 &&
            dec22.First(i => i.Title == "Standup").Id != dec15.First(i => i.Title == "Standup (moved)").Id && Agenda.MeetingLink(dec22[0].Where, dec22[0].Notes)?.Contains("meet.google.com") == true);
        Check("calendar links: webcal becomes https, junk is refused",
            Ics.NormalizeUrl(" webcal://example.com/cal.ics ") == "https://example.com/cal.ics" && Ics.NormalizeUrl("not a link") == null && Ics.NormalizeUrl("ftp://x/y") == null);

        const string principal = "<d:multistatus xmlns:d=\"DAV:\"><d:response><d:href>/</d:href><d:propstat><d:prop><d:current-user-principal><d:href>/1234/principal/</d:href>" +
            "</d:current-user-principal></d:prop><d:status>HTTP/1.1 200 OK</d:status></d:propstat></d:response></d:multistatus>";
        const string list = "<d:multistatus xmlns:d=\"DAV:\" xmlns:c=\"urn:ietf:params:xml:ns:caldav\" xmlns:a=\"http://apple.com/ns/ical/\" xmlns:cs=\"http://calendarserver.org/ns/\">" +
            "<d:response><d:href>/1234/calendars/</d:href><d:propstat><d:prop><d:resourcetype><d:collection/></d:resourcetype></d:prop><d:status>HTTP/1.1 200 OK</d:status></d:propstat></d:response>" +
            "<d:response><d:href>/1234/calendars/home/</d:href><d:propstat><d:prop><d:displayname>Home</d:displayname><d:resourcetype><d:collection/><c:calendar/></d:resourcetype>" +
            "<c:supported-calendar-component-set><c:comp name=\"VEVENT\"/></c:supported-calendar-component-set><a:calendar-color>#1D9BF6FF</a:calendar-color><cs:getctag>tag-7</cs:getctag></d:prop>" +
            "<d:status>HTTP/1.1 200 OK</d:status></d:propstat><d:propstat><d:prop><d:getetag/></d:prop><d:status>HTTP/1.1 404 Not Found</d:status></d:propstat></d:response>" +
            "<d:response><d:href>/1234/calendars/tasks/</d:href><d:propstat><d:prop><d:displayname>Reminders</d:displayname><d:resourcetype><d:collection/><c:calendar/></d:resourcetype>" +
            "<c:supported-calendar-component-set><c:comp name=\"VTODO\"/></c:supported-calendar-component-set></d:prop><d:status>HTTP/1.1 200 OK</d:status></d:propstat></d:response>" +
            "<d:response><d:href>/1234/calendars/inbox/</d:href><d:propstat><d:prop><d:resourcetype><d:collection/><c:schedule-inbox/></d:resourcetype></d:prop><d:status>HTTP/1.1 200 OK</d:status></d:propstat></d:response>" +
            "</d:multistatus>";
        List<CalendarInfo> found = CalDav.Calendars(list);
        Check("CalDAV: who you are, from the principal reply", CalDav.Href(principal, CalDav.D + "current-user-principal") == "/1234/principal/");
        Check("CalDAV: only event calendars are listed, with their colour and change tag",
            found.Count == 1 && found[0].Name == "Home" && found[0].Id == "/1234/calendars/home/" && found[0].Color == "#1D9BF6" && found[0].Tag == "tag-7");
        string report = "<d:multistatus xmlns:d=\"DAV:\" xmlns:c=\"urn:ietf:params:xml:ns:caldav\"><d:response><d:href>/1234/calendars/home/a.ics</d:href><d:propstat><d:prop><c:calendar-data>" +
            System.Security.SecurityElement.Escape(ics) + "</c:calendar-data></d:prop><d:status>HTTP/1.1 200 OK</d:status></d:propstat></d:response></d:multistatus>";
        List<string> data = CalDav.CalendarData(report);
        Check("CalDAV: the events' iCalendar text comes out whole", data.Count == 1 && Ics.Events(data[0], d15, d15.AddDays(1), "Home", null, "i:").Count == 2);
        Check("CalDAV: the date range asked for is in UTC", CalDav.EventsQuery(new DateTime(2026, 12, 15, 6, 0, 0, DateTimeKind.Utc), new DateTime(2026, 12, 18, 6, 0, 0, DateTimeKind.Utc))
            .Contains("start=\"20261215T060000Z\" end=\"20261218T060000Z\""));

        // the same event from Spark and iCloud shows once
        var at10 = new DateTime(2026, 12, 15, 10, 0, 0, DateTimeKind.Local);
        var spark = new AgendaItem { Source = AgendaSource.Calendar, Id = "s1", Title = "Dentist", Start = at10, End = at10.AddHours(1), HasTime = true };
        var icloud = new AgendaItem { Source = AgendaSource.Calendar, Id = "i1", Title = "Dentist ", Start = at10, End = at10.AddHours(1), HasTime = true };
        Check("an event in two calendars shows once", Agenda.Merge(new[] { spark, icloud }, Array.Empty<AgendaItem>()).Count == 1);

        // folding overdue tasks, Tomorrow
        Settings s = Settings.Parse("{}");
        var now = new DateTime(2026, 12, 15, 19, 30, 0, DateTimeKind.Local);
        AgendaItem Task(string id, DateTime day, bool time = false) => new() { Source = AgendaSource.Todoist, Id = id, Title = "Task " + id, Start = day, End = day, HasTime = time };
        var tasks = new List<AgendaItem> { Task("a", now.Date.AddDays(-3)), Task("b", now.Date.AddDays(-2)), Task("c", now.Date.AddDays(-1)), Task("d", now.Date), Task("e", now.Date.AddDays(1)) };
        var tomorrowEvent = new AgendaItem { Source = AgendaSource.Calendar, Id = "t1", Title = "Flight", Start = now.Date.AddDays(1).AddHours(9), End = now.Date.AddDays(1).AddHours(11), HasTime = true };
        var data15 = new AgendaData { Events = new() { tomorrowEvent }, Tasks = tasks, TodoistConnected = true, CalendarOn = true };
        var ui = new AgendaUi();
        ViewModel folded = Views.AgendaView(s, data15, Agenda.Merge(data15.Events, tasks), now, ui);
        Check("two or more overdue tasks fold into one line", folded.Rows.Count == 2 && folded.Rows[0].Fold && folded.Rows[0].Title == "3 overdue tasks" && folded.Rows[1].ItemId == "d");
        ui.ShowOverdue = true;
        ViewModel opened = Views.AgendaView(s, data15, Agenda.Merge(data15.Events, tasks), now, ui);
        Check("opening the fold shows them (and the line stays to fold them again)",
            opened.Rows[0].Fold && opened.Rows[0].Right == "Hide" && opened.Rows[1].ItemId == "a" && opened.Rows[2].ItemId == "b" && opened.Rows[^1].More);
        Check("today's list leaves tomorrow's task for tomorrow", !folded.Rows.Any(r => r.ItemId == "e") && !opened.Rows.Any(r => r.ItemId == "e"));
        List<ViewModel> evening = Views.Build(s, now, null, null, data15, new AgendaUi());
        int ai = evening.FindIndex(v => v.Id == "agenda"), ti = evening.FindIndex(v => v.Id == "tomorrow");
        Check("in the evening a Tomorrow list follows Today's", ti == ai + 1 && evening[ti].Title == "TOMORROW" && evening[ti].Rows.Select(r => r.ItemId).SequenceEqual(new[] { "t1", "e" }));
        Check("in the morning there's no Tomorrow list", !Views.Build(s, now.Date.AddHours(9), null, null, data15, new AgendaUi()).Any(v => v.Id == "tomorrow"));

        // reminders
        var n = new NotificationSetting();
        var soon = new AgendaItem { Source = AgendaSource.Calendar, Id = "m", Title = "Meeting", Start = now.AddMinutes(8), End = now.AddMinutes(38), HasTime = true, Where = "Room 4" };
        var later = new AgendaItem { Source = AgendaSource.Calendar, Id = "l", Title = "Later", Start = now.AddMinutes(30), End = now.AddMinutes(60), HasTime = true };
        var allDay = new AgendaItem { Source = AgendaSource.Calendar, Id = "ad", Title = "Holiday", Start = now.Date, End = now.Date.AddDays(1), AllDay = true };
        AgendaItem dueTask = Task("x", now.AddMinutes(-1), true);
        var sent = new Dictionary<string, DateTime>();
        List<AgendaItem> due = Reminders.Due(n, new List<AgendaItem> { soon, later, allDay, dueTask }, now, sent);
        Check("reminders: an event 10 minutes ahead and a task at its time, not later ones or all-day", due.Select(i => i.Id).SequenceEqual(new[] { "x", "m" }));
        sent[Reminders.Key(soon)] = DateTime.UtcNow;
        Check("reminders: each goes out once", !Reminders.Due(n, new List<AgendaItem> { soon }, now, sent).Any());
        Check("reminders: an event's text says when and where", Reminders.Text(soon, now).Body.StartsWith("In 8 minutes") && Reminders.Text(soon, now).Body.Contains("Room 4"));
        Check("notifications: only while covered, never over a game (by default)",
            !Reminders.Allowed(n, true, false) && Reminders.Allowed(n, false, false) && !Reminders.Allowed(n, false, true) &&
            Reminders.Allowed(new NotificationSetting { When = "always" }, true, false) && !Reminders.Allowed(new NotificationSetting { When = "off" }, false, false));

        // the morning briefing
        var morning = new DateTime(2026, 12, 16, 7, 45, 0, DateTimeKind.Local);
        var day16 = new AgendaData
        {
            Events = new() { tomorrowEvent, new AgendaItem { Source = AgendaSource.Calendar, Id = "y", Title = "Gym", Start = morning.Date.AddHours(18), End = morning.Date.AddHours(19), HasTime = true } },
            Tasks = tasks, TodoistConnected = true, CalendarOn = true,
        };
        var playing = new NowPlayingInfo { Title = "Song", Artist = "Band", Playing = true };
        List<ViewModel> mv = Views.Build(s, morning, new WeatherNow { Temp = 30, Code = 61, High = 41, Low = 28, RainPct = 70 }, playing, day16, new AgendaUi(), briefing: true);
        ViewModel b = mv[0];
        Check("briefing: takes the first view's place, with the whole day",
            b.Id == "briefing" && b.Title == "GOOD MORNING" && b.Lines.Any(l => l.Label == "TODAY" && l.Text.StartsWith("2 events") && l.Text.Contains("9 AM") && l.Text.Contains("Flight")) &&
            b.Lines.Any(l => l.Label == "WEATHER" && l.Text.Contains("rain 70%")) && b.Lines.Any(l => l.Label == "TASKS"));
        Check("briefing: wins over music, not over Next up", Smart.Pick(mv) == 0);
        Check("briefing: as a notification, one line each", Reminders.BriefingText(b).Contains("Today:  2 events"));

        Settings odd = Settings.Parse("{ \"notifications\": { \"when\": \"sometimes\", \"eventMinutes\": 999 }, \"briefing\": { \"minutes\": 0 }, " +
                                      "\"agenda\": { \"tomorrowFromHour\": 40, \"feeds\": [ { \"url\": \"nonsense\" }, { \"url\": \"webcal://example.com/a.ics\", \"name\": \"A\" } ] } }");
        Check("odd 1.1 settings are made safe", odd.Notifications.When == "covered" && odd.Notifications.EventMinutes == 120 && odd.Briefing.Minutes == 1 &&
            odd.Agenda.TomorrowFromHour == 23 && odd.Agenda.Feeds.Count == 1 && odd.Agenda.Feeds[0].Name == "A");
        Check("public defaults for 1.1: no links, iCloud waits for you, reminders only when covered, briefing on",
            s.Agenda.Feeds.Count == 0 && s.Agenda.HiddenCalendars.Count == 0 && s.Notifications.When == "covered" && s.Notifications.QuietInGames && s.Briefing.Enabled);
        Check("Todoist: a repeating task is marked (it isn't moved to tomorrow)",
            Agenda.ParseTodoist("{\"results\":[{\"id\":\"r\",\"content\":\"Water plants\",\"due\":{\"date\":\"2026-12-15\",\"is_recurring\":true}}]}", null, out _).Single().Recurring);
    }
}

// ------------------------------------------------------------------ live data check (read-only, no windows)

// Fetches Todoist (with the saved token) and the Spark calendar once and writes what the widget would
// see: the response shape, then the parsed lines. The token is never written.
static class AgendaProbe
{
    public static int Run(string output)
    {
        var o = new List<string>();
        string token = Credentials.Read();
        o.Add("todoist token saved: " + (token != null));
        if (token != null)
        {
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
                using var req = new HttpRequestMessage(HttpMethod.Get, "https://api.todoist.com/api/v1/tasks/filter?query=" + Uri.EscapeDataString("today | overdue") + "&limit=200");
                req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
                using HttpResponseMessage res = http.Send(req);
                string body = res.Content.ReadAsStringAsync().Result;
                o.Add("filter endpoint: HTTP " + (int)res.StatusCode);
                using (var doc = System.Text.Json.JsonDocument.Parse(body))
                {
                    var root = doc.RootElement;
                    if (root.ValueKind == System.Text.Json.JsonValueKind.Object)
                    {
                        o.Add("top-level keys: " + string.Join(", ", root.EnumerateObject().Select(p => p.Name + ":" + p.Value.ValueKind)));
                        if (root.TryGetProperty("results", out var results) && results.ValueKind == System.Text.Json.JsonValueKind.Array)
                        {
                            o.Add("raw tasks: " + results.GetArrayLength());
                            var first = results.EnumerateArray().FirstOrDefault();
                            if (first.ValueKind == System.Text.Json.JsonValueKind.Object)
                                o.Add("task keys: " + string.Join(", ", first.EnumerateObject().Select(p => p.Name)));
                            foreach (var t in results.EnumerateArray())
                            {
                                string due = t.TryGetProperty("due", out var d) ? d.GetRawText() : "(none)";
                                string pri = t.TryGetProperty("priority", out var p) ? p.GetRawText() : "?";
                                string dur = t.TryGetProperty("duration", out var du) ? du.GetRawText() : "(none)";
                                o.Add("  due " + due + "  priority " + pri + "  duration " + dur);
                            }
                        }
                    }
                    else o.Add("root is " + root.ValueKind);
                }
                List<AgendaItem> parsed = new TodoistService().FetchTasks(token, null).Result;
                o.Add("parsed tasks: " + parsed.Count);
                foreach (AgendaItem i in parsed)
                    o.Add($"  [{i.Start:ddd MM/dd HH:mm}] hasTime={i.HasTime} p{5 - i.Priority} :: {i.Title}");
            }
            catch (Exception ex) { o.Add("todoist error: " + ex.GetBaseException().Message); }
        }
        string cache = Path.Combine(Paths.DataDir, "calendar-cache.json");
        foreach (string c in new[] { cache })
        {
            if (!File.Exists(c)) continue;
            string raw = File.ReadAllText(c);
            o.Add("cache " + c + ": " + (raw.Length > 900 ? raw[..900] + "…" : raw).Replace("\n", " "));
            try
            {
                List<AgendaItem> evs = Agenda.ParseSpark(raw);
                o.Add("cache parsed events: " + evs.Count);
                foreach (AgendaItem e in evs) o.Add($"  [{e.Start:ddd MM/dd HH:mm} -> {e.End:HH:mm}] allDay={e.AllDay} hasTime={e.HasTime} :: {e.Title}");
                List<AgendaItem> tks = token != null ? new TodoistService().FetchTasks(token, null).Result : new List<AgendaItem>();
                List<AgendaItem> merged = Agenda.Merge(evs, tks);
                o.Add("today list at " + DateTime.Now.ToString("HH:mm") + ":");
                foreach (AgendaItem i in Agenda.Today(merged, DateTime.Now)) o.Add("  " + i.Source + " " + i.Start.ToString("MM/dd HH:mm") + " " + i.Title);
            }
            catch (Exception ex) { o.Add("cache parse error: " + ex.Message); }
            break;
        }
        try
        {
            string exe = CalendarService.FindSpark("");
            o.Add("spark.exe: " + (exe ?? "(not found)"));
            if (exe != null)
            {
                var psi = new ProcessStartInfo(exe, "events --json --week") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8 };
                using Process p = Process.Start(psi);
                string json = p.StandardOutput.ReadToEnd();
                p.WaitForExit(15000);
                o.Add("spark raw: " + (json.Length > 600 ? json[..600] + "…" : json).Replace("\n", " "));
                try { o.Add("spark parsed events: " + Agenda.ParseSpark(json).Count); }
                catch (Exception ex) { o.Add("spark: " + ex.Message); }
            }
        }
        catch (Exception ex) { o.Add("spark error: " + ex.Message); }
        File.WriteAllLines(output, o);
        return 0;
    }
}

// ------------------------------------------------------------------ offline preview (no windows)

static class Preview
{
    static MarketsNow DemoMarkets(DateTime utc, bool reveal)
    {
        static double[] Walk(int seed, double end, double pct)
        {
            var r = new Random(seed);
            var v = new double[97];
            double start = end / (1 + pct / 100), wobble = 0;
            for (int i = 0; i < v.Length; i++)
            {
                wobble = wobble * 0.86 + (r.NextDouble() - 0.5) * end * 0.006;
                v[i] = start + (end - start) * i / (v.Length - 1) + (i == v.Length - 1 ? 0 : wobble);
            }
            return v;
        }
        Quote Coin(string symbol, string name, double price, double pct, int seed) =>
            new(symbol, false, name, price, pct) { Spark = Walk(seed, price, pct), AtUtc = utc };
        Quote Stock(string symbol, double price, double pct, double low, double high) =>
            new(symbol, true, null, price, pct) { Low = low, High = high, AtUtc = utc };
        var quotes = new Dictionary<string, Quote>
        {
            ["crypto:BTC"] = Coin("BTC", "Bitcoin", 49330.12, 1.10, 3), ["crypto:ETH"] = Coin("ETH", "Ethereum", 1579.48, 1.44, 8),
            ["crypto:SOL"] = Coin("SOL", "Solana", 98.12, -0.82, 5), ["crypto:DOGE"] = Coin("DOGE", "Dogecoin", 0.0871, -2.35, 11),
            ["stock:AAPL"] = Stock("AAPL", 231.40, 0.35, 229.10, 232.80), ["stock:NVDA"] = Stock("NVDA", 142.66, -1.20, 141.90, 146.30),
            ["stock:MSFT"] = Stock("MSFT", 438.05, 0.62, 433.20, 439.00), ["stock:VOO"] = Stock("VOO", 561.77, 0.04, 558.00, 563.40),
        };
        var portfolio = new PortfolioData
        {
            Total = 12480.55, AtUtc = utc,
            Holdings = new() { new("BTC", 7120.40, false), new("ETH", 3050.10, false), new("USD", 1500, true), new("SOL", 620.05, false), new("DOGE", 190, false) },
        };
        CoinbaseKey.ApplyChanges(portfolio, quotes.Values.Where(q => !q.Stock));
        return new MarketsNow(quotes, portfolio, true, Reveal: reveal);
    }

    // Previews and README screenshots: a generic city and a made-up countdown, nothing personal.
    const string SampleSettings = "{ \"weather\": { \"place\": \"Kansas City\", \"latitude\": 39.10, \"longitude\": -94.58 }, " +
        "\"countdowns\": [ { \"name\": \"Summer trip\", \"at\": \"2027-06-01T08:00\", \"pinned\": true, \"doneText\": \"BON VOYAGE\" } ] }";

    public static int Run(string[] args)
    {
        string Arg(string name, string def) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : def; }
        string output = args.Length > 1 ? args[1] : Path.Combine(Path.GetTempPath(), "CarsGlance-preview.png");
        string view = Arg("--view", "clock");
        DateTime at = DateTime.ParseExact(Arg("--at", DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss")), "yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
        int height = int.Parse(Arg("--height", "1440"), CultureInfo.InvariantCulture);
        string bgFile = Arg("--bg", null);
        Settings settings = Settings.Parse(SampleSettings);
        // --weather: 41° and partly cloudy with the whole forecast (1.2); --rain-soon / --snow: some on the way
        WeatherNow weather = null;
        if (Array.IndexOf(args, "--weather") >= 0)
        {
            bool snow = Array.IndexOf(args, "--snow") >= 0;
            weather = Weather.Parse(Samples.ForecastJson(at, Array.IndexOf(args, "--rain-soon") >= 0 || snow ? 2 : -1, snow), DateTime.UtcNow);
            weather.Aqi = 42;
        }
        // --alert warning|watch|advisory: a made-up NWS alert; --seen: already acknowledged (no Got it)
        List<WeatherAlert> alerts = null;
        string alertKind = Arg("--alert", null);
        if (alertKind != null)
        {
            alerts = Alerts.Parse(Samples.AlertsJson(at, alertKind switch { "watch" => "watch", "advisory" => "advisory", _ => "tornado" }), at.ToUniversalTime());
            if (Array.IndexOf(args, "--seen") >= 0) foreach (WeatherAlert a in alerts) a.Acknowledged = true;
        }

        // --sample: a made-up day (relative to --at) for the agenda and next up views
        AgendaData agenda = null;
        if (Array.IndexOf(args, "--sample") >= 0)
        {
            DateTime d = at.Date;
            AgendaItem Ev(string title, int h, int m, int mins, string where) => new()
                { Source = AgendaSource.Calendar, Id = title, Title = title, Start = d.AddHours(h).AddMinutes(m), End = d.AddHours(h).AddMinutes(m + mins), HasTime = true, Where = where };
            AgendaItem Tk(string title, int priority, int daysAgo, string group) => new()
                { Source = AgendaSource.Todoist, Id = title, Title = title, Start = d.AddDays(-daysAgo), End = d.AddDays(-daysAgo), Priority = priority, Group = group };
            agenda = new AgendaData
            {
                Events = new List<AgendaItem>
                {
                    Ev("Dentist appointment", at.Hour, at.Minute + (Array.IndexOf(args, "--started") >= 0 ? -2 : 12), 60, "Main Street Dental"),
                    Ev("Team call about the spring launch", 18, 30, 30, ""),
                    new() { Source = AgendaSource.Calendar, Id = "bday", Title = "Mom's birthday", Start = d, End = d.AddDays(1), AllDay = true },
                },
                Tasks = new List<AgendaItem> { Tk("Pay phone bill", 4, 1, "Bills"), Tk("Pick up prescription", 3, 0, "Errands"), Tk("Pack for the trip", 3, -1, "Trip") },
                CalendarUtc = DateTime.UtcNow,
                TodoistConnected = true,
                CalendarOn = true,
            };
            agenda.Events.Add(Ev("Flight to Denver", 24 + 9, 10, 150, "Airport, Terminal B"));
            // --overdue: enough late tasks to fold into one line
            if (Array.IndexOf(args, "--overdue") >= 0) agenda.Tasks.AddRange(new[] { Tk("Renew passport", 2, 3, "Admin"), Tk("Return library books", 1, 2, "") });
            if (Array.IndexOf(args, "--empty") >= 0)
                agenda = new AgendaData { Events = new List<AgendaItem> { Ev("Haircut", 33, 0, 45, "") }, CalendarUtc = DateTime.UtcNow };
        }

        // --view timers with --timer idle (default), running, long, paused, focus, done, focus-done or alarm
        TimerBook book = null;
        string timerState = Arg("--timer", view == "timers" ? "idle" : null);
        if (timerState != null)
        {
            book = new TimerBook { SetSeconds = 600 };
            DateTime utc = at.ToUniversalTime();
            var ts = settings.Timers;
            switch (timerState)
            {
                case "running": book.Start(TimerKind.Timer, "Tea", 600, utc.AddSeconds(-372)); break;
                case "long":
                    TimerItem roast = book.Start(TimerKind.Timer, "Roast", 5400, utc.AddSeconds(-600));
                    book.Start(TimerKind.Timer, "Eggs", 6000, utc);
                    book.Selected = roast.Id;
                    break;
                case "paused": book.Pause(book.Start(TimerKind.Timer, "", 900, utc.AddSeconds(-200)), utc); break;
                case "focus": book.StartFocus(ts, false, utc.AddSeconds(-605)); break;
                case "done": book.Start(TimerKind.Timer, "Tea", 600, utc.AddSeconds(-601)); book.Update(ts, utc, utc); break;
                case "focus-done": book.StartFocus(ts, false, utc.AddSeconds(-1501)); book.Update(ts, utc, utc); break;
                case "alarm":
                    TimerItem wake = book.Start(TimerKind.Alarm, "Wake up", 1, utc.AddSeconds(-1));
                    wake.EndUtc = utc;
                    book.Update(ts, utc, utc);
                    break;
            }
        }

        // --view markets (--many: eight symbols) or portfolio (--reveal shows the made-up amounts); --blur
        MarketsNow markets = null;
        if (view is "markets" or "portfolio" || Array.IndexOf(args, "--markets") >= 0)
        {
            settings.Markets.Enabled = true;
            if (Array.IndexOf(args, "--many") >= 0)
                settings.Markets.Watch = new() { new() { Symbol = "BTC" }, new() { Symbol = "ETH" }, new() { Symbol = "SOL" }, new() { Symbol = "DOGE" },
                                                 new() { Symbol = "AAPL", Kind = "stock" }, new() { Symbol = "NVDA", Kind = "stock" }, new() { Symbol = "MSFT", Kind = "stock" }, new() { Symbol = "VOO", Kind = "stock" } };
            markets = DemoMarkets(at.ToUniversalTime(), Array.IndexOf(args, "--reveal") >= 0);
        }
        if (Array.IndexOf(args, "--blur") >= 0) settings.PrivacyBlur = true;

        if (view == "clock") settings.FirstView = "clock";
        NowPlayingInfo media = null;
        if (view == "nowplaying" || Array.IndexOf(args, "--music") >= 0)
        {
            if (Array.IndexOf(args, "--live") >= 0)
            {
                media = new MediaService().WaitForSong(settings.NowPlaying, 6000);
                File.WriteAllText(output + ".txt", media == null ? "no song from: " + string.Join(", ", settings.NowPlaying.Apps) :
                    $"app {media.AppId}\ntitle {media.Title}\nartist {media.Artist}\nalbum {media.Album}\nplaying {media.Playing}\n" +
                    $"position {media.Position} at {media.PositionUtc:HH:mm:ss.fff}Z (now {DateTime.UtcNow:HH:mm:ss.fff}Z)\nduration {media.Duration}\n" +
                    $"controls prev {media.CanPrevious} playpause {media.CanPlayPause} next {media.CanNext}\n" +
                    $"art {(media.Art == null ? "none" : media.Art.Size + " px, tint " + (media.Art.Tint?.ToString() ?? "none"))}\n");
            }
            media ??= new NowPlayingInfo
            {
                AppId = "Music", Title = "Midnight Drive", Artist = "The Example Band", Album = "Night Lines",
                Playing = true, CanPrevious = true, CanPlayPause = true, CanNext = true,
                Duration = TimeSpan.FromSeconds(226), Position = TimeSpan.FromSeconds(83), PositionUtc = DateTime.UtcNow,
            };
            string artFile = Arg("--art", null);
            if (artFile != null) media.Art = ArtFromFile(artFile);
            string title = Arg("--title", null);
            if (title != null) media.Title = title;
            if (Array.IndexOf(args, "--paused") >= 0) { media.Playing = false; media.PausedSinceUtc = at.ToUniversalTime(); }
        }

        // --ticked: the first task is ticked (Undo showing); --card: the first event's card is open; --hint: the first-run pill
        var ui = new AgendaUi();
        if (agenda != null && Array.IndexOf(args, "--ticked") >= 0 && agenda.Tasks?.Count > 0) ui.Completing[agenda.Tasks[0].Id] = DateTime.UtcNow.AddSeconds(5);
        if (agenda != null && Array.IndexOf(args, "--card") >= 0 && agenda.Events?.Count > 0) ui.CardId = agenda.Events[0].Id;
        if (Array.IndexOf(args, "--show-overdue") >= 0) ui.ShowOverdue = true;
        List<ViewModel> views = Views.Build(settings, at, weather, media, agenda, ui, briefing: view == "briefing", alerts: alerts, timers: book, markets: markets);
        int IndexOf(string name)
        {
            if (name == "tomorrow") return Math.Max(0, views.FindIndex(v => v.Id == "tomorrow"));
            ViewKind k = name switch
            {
                "nowplaying" => ViewKind.NowPlaying, "countdown" or "done" => ViewKind.Countdown,
                "agenda" => ViewKind.Agenda, "nextup" => ViewKind.NextUp, "home" or "briefing" => ViewKind.Home,
                "forecast" => ViewKind.Forecast, "alert" => ViewKind.Alert, "timers" => ViewKind.Timers,
                "markets" => ViewKind.Markets, "portfolio" => ViewKind.Portfolio, _ => ViewKind.Clock,
            };
            return Math.Max(0, views.FindIndex(v => v.Kind == k));
        }
        int index = IndexOf(view);
        ViewModel vm = views[index];
        float s = height / 1440f;

        using var art = new PanelArt(s, (int)Math.Round(8 * s));
        art.EnsureContent(vm);
        FrameState f = NewFrame(vm, views.Count, index);
        if (Array.IndexOf(args, "--hint") >= 0) f.HintText = "SCROLL OR USE  ‹ ›  TO SWITCH   ·   RIGHT-CLICK FOR MORE";
        string hoverKind = Arg("--hover-hit", null); // e.g. TaskDone:1, Weather, EdgeNext: the pointer over that spot
        if (hoverKind != null)
        {
            string[] hk = hoverKind.Split(':');
            int hi = hk.Length > 1 ? int.Parse(hk[1], CultureInfo.InvariantCulture) : -1;
            f.HoverHit = art.Hits(f).FirstOrDefault(h => h.Kind.ToString() == hk[0] && (hi < 0 || h.Index == hi));
            f.HoverT = 1;
        }
        int hoverButton = vm.Kind == ViewKind.NowPlaying ? int.Parse(Arg("--hover", "-1"), CultureInfo.InvariantCulture) : -1;

        // --transition <view>: a strip of frames switching to that view (what the live widget animates)
        // --buttons: a strip of the play/pause morph, hover ring growing in, and a click dip
        string to = Arg("--transition", null);
        bool buttons = Array.IndexOf(args, "--buttons") >= 0;
        var frames = new List<Bitmap>();
        try
        {
            if (to != null)
            {
                int toIndex = IndexOf(to);
                foreach (float t in new[] { 0f, 0.12f, 0.25f, 0.4f, 0.6f, 1f })
                {
                    FrameState old = NewFrame(vm, views.Count, index);
                    art.EnsureContent(vm);
                    using Bitmap snap = art.Snapshot(old);
                    FrameState nf = NewFrame(views[toIndex], views.Count, toIndex);
                    art.EnsureContent(views[toIndex]);
                    nf.FadeFrom = snap;
                    Motion.Transition(nf, t, toIndex >= index ? 1 : -1, false, s);
                    nf.DotFrom = index; nf.DotTo = toIndex; nf.DotT = t;
                    frames.Add(Framed(art, nf, bgFile, s));
                    nf.FadeFrom = null;
                }
            }
            else if (Array.IndexOf(args, "--roll") >= 0 && vm.Values != null)
            {
                // the digits ticking over from one second before --at to --at
                List<ViewModel> before = Views.Build(settings, at.AddSeconds(-1), weather, media, agenda, timers: book);
                ViewModel pv = before.FirstOrDefault(v => v.Kind == vm.Kind) ?? vm;
                foreach (float t in new[] { 0f, 0.15f, 0.3f, 0.45f, 0.6f, 0.8f, 1f })
                {
                    FrameState rf = NewFrame(vm, views.Count, index);
                    for (int i = 0; i < vm.Values.Length; i++)
                    {
                        rf.Prev[i] = pv.Values != null && i < pv.Values.Length ? pv.Values[i] : null;
                        rf.ColT[i] = rf.Prev[i] == rf.Cur[i] ? 1 : t;
                    }
                    frames.Add(Framed(art, rf, bgFile, s));
                }
            }
            else if (buttons && vm.Kind == ViewKind.NowPlaying)
            {
                foreach (float t in new[] { 0f, 0.25f, 0.5f, 0.75f, 1f })
                {
                    f.PlayMorph = t;                 // play -> pause
                    f.Ring[1] = t;                   // ring growing in on hover
                    f.Press[2] = Motion.Bump(t);     // next: click dip
                    frames.Add(Framed(art, f, bgFile, s));
                }
            }
            else
            {
                if (hoverButton >= 0) f.Ring[hoverButton] = 1;
                frames.Add(Framed(art, f, bgFile, s, hoverButton >= 0));
            }
            using var sheet = new Bitmap(frames[0].Width, frames.Sum(b => b.Height));
            using (Graphics sg = Graphics.FromImage(sheet))
            {
                int y = 0;
                foreach (Bitmap b in frames) { sg.DrawImageUnscaled(b, 0, y); y += b.Height; }
            }
            sheet.Save(output, ImageFormat.Png);
        }
        finally { foreach (Bitmap b in frames) b.Dispose(); }
        return 0;
    }

    static FrameState NewFrame(ViewModel vm, int count, int index)
    {
        var f = new FrameState { View = vm, DotCount = count, DotIndex = index, DotFrom = index, DotTo = index };
        for (int i = 0; i < 4; i++) f.Cur[i] = vm.Values != null && i < vm.Values.Length ? vm.Values[i] : null;
        if (vm.Kind == ViewKind.NowPlaying)
        {
            f.Progress = Views.MediaTimes(vm.Media, DateTime.UtcNow, out f.Elapsed, out f.Left);
            f.PlayMorph = vm.Media.Playing ? 1 : 0;
        }
        return f;
    }

    // One panel over a stand-in for the blurred wallpaper. hoverLater: draw the buttons again on their
    // own afterwards, the way the live widget redraws only that row when the pointer arrives.
    static Bitmap Framed(PanelArt art, FrameState f, string bgFile, float s, bool hoverLater = false)
    {
        int pad = (int)Math.Round(140 * s);
        using var panel = new Bitmap(art.W, art.H, PixelFormat.Format32bppPArgb);
        var canvas = new Bitmap(art.W + 2 * pad, art.H + 2 * pad);
        using Graphics g = Graphics.FromImage(canvas);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        var all = new Rectangle(0, 0, canvas.Width, canvas.Height);
        if (bgFile != null) using (Image bg = Image.FromFile(bgFile)) g.DrawImage(bg, all);
        else using (var bgb = new LinearGradientBrush(all, Color.FromArgb(12, 67, 150), Color.FromArgb(2, 9, 20), 35f)) g.FillRectangle(bgb, all);

        var pr = new Rectangle(pad, pad, art.W, art.H);
        using (Bitmap under = canvas.Clone(pr, canvas.PixelFormat))
        using (var tiny = new Bitmap(under, Math.Max(1, art.W / 18), Math.Max(1, art.H / 18)))
        using (GraphicsPath clip = Art.Rounded(pr, art.Radius))
        {
            g.SetClip(clip);
            g.DrawImage(tiny, new Rectangle(pad - 12, pad - 12, art.W + 24, art.H + 24)); // stands in for Windows' blur
            using (Graphics pg = Art.Canvas(panel))
            {
                if (hoverLater)
                {
                    float[] rings = (float[])f.Ring.Clone();
                    Array.Clear(f.Ring);
                    art.Render(pg, art.Full, f);
                    Array.Copy(rings, f.Ring, 3);
                    art.Render(pg, art.ControlsRect, f);
                }
                else art.Render(pg, art.Full, f);
            }
            g.DrawImage(panel, pad, pad);
            g.ResetClip();
        }
        return canvas;
    }

    static AlbumArt ArtFromFile(string file)
    {
        using var src = new Bitmap(file);
        int side = Math.Min(src.Width, src.Height), size = Math.Min(512, side);
        using var sq = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(sq))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(src, new Rectangle(0, 0, size, size), new Rectangle((src.Width - side) / 2, (src.Height - side) / 2, side, side), GraphicsUnit.Pixel);
        }
        var d = sq.LockBits(new Rectangle(0, 0, size, size), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var px = new int[size * size];
        System.Runtime.InteropServices.Marshal.Copy(d.Scan0, px, 0, px.Length);
        sq.UnlockBits(d);
        return new AlbumArt(size, px, 1, "file");
    }
}

// ------------------------------------------------------------------ made-up weather for the checks and previews (1.2)

static class Samples
{
    static long U(DateTime local) => new DateTimeOffset(DateTime.SpecifyKind(local, DateTimeKind.Local)).ToUnixTimeSeconds();
    static string Iso(DateTime local) => new DateTimeOffset(DateTime.SpecifyKind(local, DateTimeKind.Local)).ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture);

    // Open-Meteo's answer around `now`: 41° and partly cloudy, rain tomorrow, snow on Tuesday. wetFrom: the first
    // wet 15-minute step (0 = the one ending at the current quarter hour), or -1 for two dry hours.
    public static string ForecastJson(DateTime now, int wetFrom = -1, bool snow = false, int code = 2)
    {
        DateTime hour = now.Date.AddHours(now.Hour), quarter = hour.AddMinutes(now.Minute / 15 * 15);
        bool Day(DateTime t) => t.Hour >= 7 && t.Hour < 17;
        var hours = Enumerable.Range(0, 16).Select(k => hour.AddHours(k)).ToArray();
        int[] hourCodes = { code, 2, 3, 3, 3, 61, 61, 3, 2, 1, 0, 0, 0, 0, 1, 2 };
        var days = Enumerable.Range(0, 6).Select(k => now.Date.AddDays(k)).ToArray();
        var quarters = Enumerable.Range(0, 10).Select(k => quarter.AddMinutes(15 * k)).ToArray();
        var json = new
        {
            utc_offset_seconds = (int)TimeZoneInfo.Local.GetUtcOffset(now).TotalSeconds,
            current = new { time = U(quarter), temperature_2m = 41.0, apparent_temperature = 35.0, weather_code = code, is_day = Day(now) ? 1 : 0, precipitation = 0.0 },
            hourly = new
            {
                time = hours.Select(U).ToArray(),
                temperature_2m = hours.Select((t, k) => 41.0 - 0.8 * k).ToArray(),
                weather_code = hourCodes,
                precipitation_probability = new[] { 5, 10, 20, 30, 40, 70, 60, 30, 10, 5, 0, 0, 0, 0, 5, 10 },
                is_day = hours.Select(t => Day(t) ? 1 : 0).ToArray(),
                uv_index = hours.Select((t, k) => Day(t) ? Math.Max(0, 2.2 - 0.9 * k) : 0).ToArray(),
            },
            daily = new
            {
                time = days.Select(U).ToArray(),
                weather_code = new[] { code, 61, 3, 0, 71, 2 },
                temperature_2m_max = new[] { 52.0, 48, 44, 39, 33, 40 },
                temperature_2m_min = new[] { 33.0, 38, 31, 24, 21, 27 },
                precipitation_probability_max = new[] { 20, 80, 30, 0, 60, 10 },
                sunrise = days.Select((d, k) => U(d.AddHours(7).AddMinutes(31 + k))).ToArray(),
                sunset = days.Select((d, k) => U(d.AddHours(16).AddMinutes(58 + k))).ToArray(),
            },
            minutely_15 = new
            {
                time = quarters.Select(U).ToArray(),
                precipitation = quarters.Select((q, k) => wetFrom >= 0 && k >= wetFrom ? 0.4 : 0.0).ToArray(),
                snowfall = quarters.Select((q, k) => snow && wetFrom >= 0 && k >= wetFrom ? 0.3 : 0.0).ToArray(),
            },
        };
        return System.Text.Json.JsonSerializer.Serialize(json);
    }

    // The NWS's answer around `now` with the alerts named: tornado (an extreme warning now), watch and
    // watch-update (a winter storm watch from tomorrow, issued twice), advisory, cancel, test, amber (not weather),
    // and for the "stays seen" check watch-update2 and warning-upgrade.
    public static string AlertsJson(DateTime now, params string[] kinds)
    {
        DateTime d = now.Date;
        const string takeCover = "TAKE COVER NOW! Move to a basement or an interior room on the lowest floor of a sturdy\nbuilding. Avoid windows.";
        object F(string id, string ev, string category, string severity, DateTime onset, DateTime ends, string description,
                 string status = "Actual", string type = "Alert", params string[] refs) => new
        {
            type = "Feature",
            properties = new
            {
                id, @event = ev, category, severity, status, messageType = type, onset = Iso(onset), effective = Iso(onset), expires = Iso(ends), ends = Iso(ends),
                headline = ev + " issued by NWS Example", description, instruction = ev == "Tornado Warning" ? takeCover : "",
                references = refs.Select(r => new { identifier = r }).ToArray(),
            },
        };
        var features = new List<object>();
        foreach (string k in kinds)
            features.Add(k switch
            {
                "tornado" => F("t1", "Tornado Warning", "Met", "Extreme", now.AddMinutes(-5), now.AddHours(1),
                               "At 2:15 PM, a severe thunderstorm capable of producing a tornado was located near Example.\n\nHAZARD...Tornado.\n\nSOURCE...Radar indicated rotation."),
                "watch" => F("w1", "Winter Storm Watch", "Met", "Severe", d.AddDays(1).AddHours(5), d.AddDays(2).AddHours(9),
                             "* WHAT...Heavy snow possible. Total snow accumulations of 6 to 10\ninches possible.\n\n* WHERE...Example County."),
                "watch-update" => F("w2", "Winter Storm Watch", "Met", "Severe", d.AddDays(1).AddHours(7), d.AddDays(2).AddHours(11),
                             "* WHAT...Heavy snow possible. Total snow accumulations of 6 to 10\ninches possible.\n\n* WHERE...Example County.", type: "Update", refs: "w1"),
                "watch-update2" => F("w3", "Winter Storm Watch", "Met", "Severe", d.AddDays(1).AddHours(7), d.AddDays(2).AddHours(12),
                             "* WHAT...Heavy snow possible.", type: "Update", refs: "w2"),
                "warning-upgrade" => F("x1", "Winter Storm Warning", "Met", "Severe", d.AddDays(1).AddHours(7), d.AddDays(2).AddHours(12),
                             "* WHAT...Heavy snow expected.", refs: "w2"),
                "advisory" => F("a1", "Wind Advisory", "Met", "Moderate", now.AddHours(-1), now.AddHours(4), "Gusty winds this afternoon. Secure loose objects."),
                "cancel" => F("c1", "Flood Warning", "Met", "Severe", now.AddHours(-2), now.AddHours(3), "Cancelled.", type: "Cancel"),
                "test" => F("x9", "Tornado Warning", "Met", "Extreme", now, now.AddHours(1), "This is a test.", status: "Test"),
                "amber" => F("m1", "Child Abduction Emergency", "Rescue", "Severe", now, now.AddHours(5), "Not weather."),
                _ => throw new ArgumentException(k),
            });
        return System.Text.Json.JsonSerializer.Serialize(new { type = "FeatureCollection", features });
    }
}
