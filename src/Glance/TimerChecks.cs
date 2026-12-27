// The checks for timers, focus sessions and alarms (1.3), run with the rest of --selftest.
using System.Globalization;

namespace Glance;

static partial class SelfTest
{
    static void TimerChecks(Action<string, bool> Check)
    {
        var ts = new TimersSetting();
        DateTime now = new(2026, 11, 18, 14, 0, 0, DateTimeKind.Local), utc = now.ToUniversalTime(); // a Wednesday

        TimerRequest P(string text) => TimerText.Parse(text, ts, now, out _);
        bool Timer(string text, double seconds, string name = "") => P(text) is { Kind: TimerKind.Timer } r && r.Seconds == seconds && r.Name == name;
        bool Alarm(string text, int day, int hour, int minute, string name = "") =>
            P(text) is { Kind: TimerKind.Alarm, At: DateTime at } r && at == now.Date.AddDays(day).AddHours(hour).AddMinutes(minute) && r.Name == name;
        Check("typed timers: minutes, units, clock style and a name before or after",
            Timer("10 min tea", 600, "Tea") && Timer("10", 600) && Timer("tea 10 min", 600, "Tea") && Timer("1h 30m laundry", 5400, "Laundry") &&
            Timer("1h30", 5400) && Timer("5:00", 300) && Timer("1:30:00", 5400) && Timer("90s", 90) && Timer("set a timer for 25 minutes", 1500) &&
            Timer("2 hours and 5 minutes", 7500) && Timer("10 min for the pasta", 600, "Pasta"));
        Check("typed alarms: am/pm, 24-hour, the next 7, noon and a name",
            Alarm("7:30 pm call home", 0, 19, 30, "Call home") && Alarm("7am", 1, 7, 0) && Alarm("at 19:30", 0, 19, 30) && Alarm("at 3", 0, 15, 0) &&
            Alarm("at 7", 0, 19, 0) && Alarm("noon lunch", 1, 12, 0, "Lunch") && Alarm("wake up 7am", 1, 7, 0, "Wake up"));
        Check("typed focus sessions", P("focus") is { Kind: TimerKind.Focus, Seconds: 1500 } && P("focus 45") is { Kind: TimerKind.Focus, Seconds: 2700 });
        Check("what isn't a time says why", TimerText.Parse("call mom", ts, now, out string why) == null && why != null &&
            TimerText.Parse("30 hours", ts, now, out string tooLong) == null && tooLong.Contains("24") && P("") == null && P("0") == null && P("25:99") == null);

        var b = new TimerBook();
        TimerItem t = b.Start(TimerKind.Timer, "Tea", 600, utc);
        b.Pause(t, utc.AddMinutes(4));
        Check("pausing keeps what's left", t.Paused && t.Left(utc.AddHours(1)) == 360);
        b.Resume(t, utc.AddMinutes(10));
        b.Add(t, 300, utc.AddMinutes(10));
        Check("resuming and +5 move the end", !t.Paused && t.EndUtc == utc.AddMinutes(21) && t.Left(utc.AddMinutes(10)) == 660);
        Check("nothing rings early", b.Update(ts, utc.AddMinutes(20), utc.AddMinutes(20)).Count == 0 && !t.Ringing);
        List<TimerItem> rang = b.Update(ts, utc.AddMinutes(20), utc.AddMinutes(21));
        Check("a timer rings when it ends, once", rang.Count == 1 && t.Ringing && !t.Chimed && b.Update(ts, utc.AddMinutes(21), utc.AddMinutes(22)).Count == 0);
        TimerBook back = TimerBook.Parse(b.ToJson());
        Check("timers survive a restart", back.Items.Count == 1 && back.Items[0].Ringing && back.Items[0].Name == "Tea" && back.Items[0].Kind == TimerKind.Timer);
        b.Add(t, 600, utc.AddMinutes(22));
        Check("snoozing starts it again from now", !t.Ringing && !t.Told && t.EndUtc == utc.AddMinutes(32));
        TimerItem late = new TimerBook().Start(TimerKind.Timer, "", 60, utc);
        var slept = new TimerBook { Items = { late } };
        slept.Update(ts, utc, utc.AddHours(2));
        Check("one the PC slept through shows, silently", late.Ringing && late.Chimed && late.Told);
        slept.Update(ts, utc.AddHours(2), utc.AddHours(15));
        Check("an unanswered one is dropped after half a day", slept.Items.Count == 0);

        var f = new TimerBook();
        TimerItem focus = f.StartFocus(ts, false, utc);
        f.Update(ts, utc, focus.EndUtc);
        TimerItem rest = f.StartNext(focus, focus.RangUtc.Value);
        Check("a focus session counts and offers its break, then the next one",
            f.FocusToday(now) == 1 && rest is { Kind: TimerKind.Break, Seconds: 300, NextMinutes: 25 } && f.Items.Count == 1);

        var wake = new AlarmSetting { Name = "Wake", Time = "07:00", Days = { "thu", "fri" } };
        DateTime thu = now.Date.AddDays(1).AddHours(7);
        Check("a repeating alarm knows its next day", AlarmClock.Next(wake, now) == thu && AlarmClock.DaysText(wake) == "Thu, Fri" &&
            AlarmClock.DaysText(new AlarmSetting { Days = { "mon", "tue", "wed", "thu", "fri" } }) == "Weekdays" && AlarmClock.When(thu, now) == "tomorrow 7 AM");
        var once = new AlarmSetting { Time = "13:00" };
        AlarmClock.Arm(once, now);
        Check("a one-time alarm whose time has passed rings tomorrow", AlarmClock.Next(once, now) == now.Date.AddDays(1).AddHours(13));
        ts.Alarms.Add(wake);
        var a = new TimerBook();
        DateTime thuUtc = thu.ToUniversalTime();
        Check("an alarm from Settings rings at its time, once",
            a.Update(ts, thuUtc.AddSeconds(-1), thuUtc.AddSeconds(-0.5)).Count == 0 && a.Update(ts, thuUtc.AddSeconds(-0.5), thuUtc.AddSeconds(1)) is [{ Kind: TimerKind.Alarm, Name: "Wake" }] &&
            a.Update(ts, thuUtc.AddSeconds(-30), thuUtc.AddSeconds(30)).Count == 0);
        Check("an alarm missed by more than 10 minutes is skipped", new TimerBook().Update(ts, thuUtc.AddHours(-1), thuUtc.AddMinutes(30)).Count == 0);
        ts.Alarms.Clear();

        Settings s = Settings.Parse("{}");
        var v = new TimerBook { SetSeconds = 600 };
        ViewModel idle = TimerViews.View(s, v, now);
        Check("the Timers view with nothing running: a time to set, Start and two focus lengths",
            idle.CanSet && idle.Values.SequenceEqual(new[] { "00", "10", "00" }) && idle.Buttons.Select(x => x.Label).SequenceEqual(new[] { "START", "FOCUS 25", "FOCUS 50" }));
        v.Adjust(0, 1); v.Adjust(1, -11); v.Adjust(2, 3);
        Check("scrolling the numbers sets hours, minutes and seconds", v.SetSeconds == 3555); // 10:00 + 1 h - 11 min + 15 s = 59:15
        TimerItem run = v.Start(TimerKind.Timer, "", 600, utc);
        ViewModel running = TimerViews.View(s, v, now.AddSeconds(545));
        Check("running: minutes and seconds, the bar, and it takes over in the last minute",
            running.Values.SequenceEqual(new[] { "00", "55" }) && running.LastMinute && running.Running && running.Progress < 0.1f && running.Footer.StartsWith("ENDS 2:10 PM"));
        v.Update(ts, utc, utc.AddSeconds(600));
        ViewModel done = TimerViews.View(s, v, now.AddSeconds(601));
        Check("ended: what happened, and it takes the screen", done.Claim && done.Ringing && done.Big == "TIME'S UP" && done.Buttons[0].Act == TimerAct.Done && done.Values == null);
        Check("after ten minutes it stops taking the screen", !TimerViews.View(s, v, now.AddMinutes(25)).Claim);
        List<ViewModel> views = Views.Build(s, now.AddSeconds(601), null, null, timers: v);
        Check("a ringing timer is picked, is a line on Home and the time links to it",
            views[Smart.Pick(views)].Kind == ViewKind.Timers && views[0].TimerLink && views[0].Lines.Any(l => l.Label == "TIMER" && l.Alert && l.Target == "timers"));
        v.Remove(run);
        Check("without timers there is no Home line", Views.Build(s, now, null, null, timers: v)[0].Lines.All(l => l.Target != "timers"));
        s.Timers.Enabled = false;
        Check("Timers turned off: no view and no link", Views.Build(s, now, null, null, timers: v) is var off && off.All(x => x.Kind != ViewKind.Timers) && !off[0].TimerLink);

        Settings odd = Settings.Parse("{ \"timers\": { \"focusMinutes\": 0, \"volume\": 900, \"sound\": \"siren\", \"ringSeconds\": -1, \"alarms\": [ null, { \"days\": [ \"mon\", \"xyz\" ] } ] } }");
        Check("odd timer settings are made safe", odd.Timers.FocusMinutes == 1 && odd.Timers.Volume == 100 && odd.Timers.Sound == "bell" && odd.Timers.RingSeconds == 0 &&
            odd.Timers.Alarms.Count == 1 && odd.Timers.Alarms[0].Days.SequenceEqual(new[] { "mon" }));

        string id = new TimerItem().Id;
        Check("notification buttons carry only answers, and only for a real timer id",
            TimerCommands.TryParse(TimerCommands.Link(TimerAct.Snooze, id), out TimerAct act, out string got) && act == TimerAct.Snooze && got == id &&
            !TimerCommands.TryParse("cars-glance:timer/start/" + id, out _, out _) && !TimerCommands.TryParse("cars-glance:timer/done/../x", out _, out _) &&
            !TimerCommands.TryParse("https://example.com/timer/done/" + id, out _, out _));

        byte[] wav = Chime.Wav("bell", 60);
        int Peak(byte[] w) => Enumerable.Range(0, (w.Length - 44) / 2).Max(i => Math.Abs((int)BitConverter.ToInt16(w, 44 + 2 * i)));
        Check("the chime is a well-formed WAV that follows the volume and ends in silence",
            System.Text.Encoding.ASCII.GetString(wav, 0, 4) == "RIFF" && BitConverter.ToInt32(wav, 40) == wav.Length - 44 && Peak(wav) is > 8000 and < 20000 &&
            Peak(Chime.Wav("bell", 100)) > Peak(wav) && BitConverter.ToInt16(wav, wav.Length - 2) == 0);
    }
}
