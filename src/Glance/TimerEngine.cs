// Timers (1.3) in the running widget: noticing what ended, the chime and the notification, what the pills and the
// right-click menu do, and the box you type a timer into.
using System.Drawing;

namespace Glance;

sealed partial class WidgetContext
{
    readonly TimerBook timers = TimerBook.Load();
    readonly ChimePlayer chime = new();
    DateTime alarmsSeenUtc = DateTime.UtcNow - AlarmClock.Late; // an alarm that passed while Glance restarted still rings
    QuickAddForm timerBox;

    void CheckTimers()
    {
        foreach (var (act, id) in TimerCommands.Take())
            if (timers.Find(id) is TimerItem hit) DoTimer(act, hit);

        TimersSetting s = settings.Timers;
        if (!s.Enabled) { chime.Stop(); return; }
        DateTime utc = DateTime.UtcNow;
        List<TimerItem> rang = timers.Update(s, alarmsSeenUtc, utc);
        alarmsSeenUtc = utc;
        if (rang.Count > 0)
        {
            manualId = null; // it takes the screen at once, even over a view you chose a minute ago
            held = false;
            bool loud = rang.Any(t => !t.Chimed);
            foreach (TimerItem t in rang) t.Chimed = true;
            if (loud && (!inGame || s.RingInGames)) chime.Start(s);
            timers.Save();
        }
        if (!timers.Items.Any(t => t.Ringing && !t.Quiet)) chime.Stop();
        chime.Tick();

        foreach (TimerItem t in timers.Items.Where(i => i.Ringing && !i.Told).ToList())
        {
            if (Reminders.HeldByGame(settings.Notifications, inGame, s.RingInGames)) continue; // it goes out after the game
            t.Told = true;
            timers.Save();
            if (!s.Notify || !Reminders.Allowed(settings.Notifications, panelVisible, inGame, s.RingInGames)) continue;
            var (title, body, buttons) = TimerViews.Toast(t, s);
            Notify.Timer(t.Id, title, body, buttons.Select(b => (b.Label, TimerCommands.Link(b.Act, t.Id))).ToArray());
        }
    }

    // A pill on the Timers view, or a button on its notification.
    void DoTimer(TimerAct act, TimerItem t)
    {
        DateTime utc = DateTime.UtcNow;
        TimersSetting s = settings.Timers;
        bool was = t?.Ringing == true;
        switch (act)
        {
            case TimerAct.Start:
                if (timers.SetSeconds < 1) Toast("SCROLL OVER THE NUMBERS TO SET A TIME", 4);
                else if (timers.Start(TimerKind.Timer, "", timers.SetSeconds, utc) == null) Toast("THAT'S ENOUGH TIMERS AT ONCE");
                break;
            case TimerAct.Focus: timers.StartFocus(s, false, utc); break;
            case TimerAct.LongFocus: timers.StartFocus(s, true, utc); break;
            case TimerAct.Pause: timers.Pause(t, utc); break;
            case TimerAct.Resume: timers.Resume(t, utc); break;
            case TimerAct.AddFive: timers.Add(t, 300, utc); break;
            case TimerAct.Snooze: timers.Add(t, s.SnoozeMinutes * 60, utc); break;
            case TimerAct.Cancel:
            case TimerAct.Done: timers.Remove(t); break;
            case TimerAct.Next: timers.StartNext(t, utc); break;
        }
        if (was && t != null) Notify.Remove(t.Id); // answered: its notification goes too
        timers.Save();
        if (!timers.Items.Any(i => i.Ringing && !i.Quiet)) chime.Stop();
    }

    void TimerButton(ViewModel vm, int index)
    {
        if (vm.Buttons == null || index < 0 || index >= vm.Buttons.Count) return;
        TimerAct act = vm.Buttons[index].Act;
        DoTimer(act, timers.Find(vm.TimerId));
        // nothing left to watch: back to whatever would be on screen
        if (act is TimerAct.Done or TimerAct.Cancel && timers.Shown(DateTime.UtcNow) == null) { manualId = null; held = false; }
        else Hold();
    }

    // Switching away from a ringing timer means you've seen it: the sound stops and it stops taking the screen.
    void QuietTimers()
    {
        foreach (TimerItem t in timers.Items.Where(i => i.Ringing))
        {
            t.Quiet = t.Told = true;
            Notify.Remove(t.Id);
        }
        chime.Stop();
        timers.Save();
    }

    void AdjustTimer(int column, int notches)
    {
        timers.Adjust(column, notches);
        timers.Save();
        Hold();
    }

    void ShowTimerBox()
    {
        if (timerBox != null && !timerBox.IsDisposed) { timerBox.Activate(); return; }
        timerBox = new QuickAddForm(text =>
        {
            TimerRequest r = TimerText.Parse(text, settings.Timers, DateTime.Now, out string error);
            if (r == null) return Task.FromResult(error);
            onUi.Enqueue(() => StartTyped(r));
            return Task.FromResult<string>(null);
        }, "New timer or alarm", "10 min tea", TimerText.Help);
        timerBox.FormClosed += (o, e) => timerBox = null;
        timerBox.Show();
    }

    void StartTyped(TimerRequest r)
    {
        DateTime now = DateTime.Now, utc = DateTime.UtcNow;
        TimersSetting s = settings.Timers;
        TimerItem t;
        if (r.Kind == TimerKind.Alarm)
        {
            t = timers.Start(TimerKind.Alarm, r.Name, (r.At.Value - now).TotalSeconds, utc);
            if (t != null) t.EndUtc = r.At.Value.ToUniversalTime();
        }
        else if (r.Kind == TimerKind.Focus)
            t = timers.Start(TimerKind.Focus, "", r.Seconds, utc, r.Seconds >= s.LongFocusMinutes * 60 ? s.LongBreakMinutes : s.BreakMinutes);
        else t = timers.Start(TimerKind.Timer, r.Name, r.Seconds, utc);

        if (t == null) { Toast("THAT'S ENOUGH TIMERS AT ONCE"); return; }
        timers.Save();
        if (r.Kind == TimerKind.Alarm) Toast("ALARM SET  ·  " + AlarmClock.When(r.At.Value, now).ToUpperInvariant(), 4);
        manualId = "timers";
        manualUntilUtc = utc.AddMinutes(settings.ManualViewMinutes);
        held = false;
    }

    // The Timers view's own entries in the right-click menu.
    void TimerMenu(Action<string, Action> item, ViewModel vm)
    {
        item("New timer or alarm…", ShowTimerBox);
        if (vm.Kind != ViewKind.Timers) return;
        TimersSetting s = settings.Timers;
        item("Focus " + s.FocusMinutes + " minutes", () => { DoTimer(TimerAct.Focus, null); Hold(); });
        if (s.LongFocusMinutes != s.FocusMinutes) item("Focus " + s.LongFocusMinutes + " minutes", () => { DoTimer(TimerAct.LongFocus, null); Hold(); });
        foreach (TimerItem a in timers.Items.Where(i => i.Kind == TimerKind.Alarm && !i.Ringing).OrderBy(i => i.EndUtc).Take(5).ToList())
            item("Cancel the " + Agenda.Time(a.EndUtc.ToLocalTime()) + " alarm" + (a.Name.Length > 0 ? " (" + a.Name + ")" : ""), () => { timers.Remove(a); timers.Save(); });
        if (timers.Going(DateTime.UtcNow).Count > 1)
            item("End all timers", () => { timers.Items.RemoveAll(i => i.Kind != TimerKind.Alarm && !i.Ringing); timers.Save(); });
        item("Timers & alarms settings…", () => OpenSettings("timers"));
    }
}

// The sound of a timer or alarm (made in Chime.Wav), repeated until you answer or the time set in Settings is up.
sealed class ChimePlayer
{
    System.Media.SoundPlayer player; // kept while it may still be playing: it plays straight from its own buffer
    DateTime untilUtc, nextUtc = DateTime.MaxValue;
    double gap;

    public void Start(TimersSetting s)
    {
        Stop();
        if (s.Sound == "off") return;
        try
        {
            player = new System.Media.SoundPlayer(new MemoryStream(Chime.Wav(s.Sound, s.Volume)));
            player.Load();
            gap = Chime.Length(s.Sound) + (s.Sound == "beeps" ? 0.8 : 1.4);
            nextUtc = DateTime.UtcNow;
            untilUtc = nextUtc.AddSeconds(s.RingSeconds);
            Tick();
        }
        catch (Exception ex) { Log.Write("chime: " + ex.Message); nextUtc = DateTime.MaxValue; }
    }

    public void Tick()
    {
        DateTime utc = DateTime.UtcNow;
        if (player == null || utc < nextUtc) return;
        try { player.Play(); }
        catch (Exception ex) { Log.Write("chime: " + ex.Message); nextUtc = DateTime.MaxValue; return; }
        nextUtc = utc.AddSeconds(gap) <= untilUtc ? utc.AddSeconds(gap) : DateTime.MaxValue;
    }

    public void Stop()
    {
        nextUtc = DateTime.MaxValue;
        if (player == null) return;
        try { player.Stop(); player.Dispose(); } catch (Exception ex) { Log.Write("chime: " + ex.Message); }
        player = null;
    }
}
