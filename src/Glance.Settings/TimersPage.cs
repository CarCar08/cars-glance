// Settings > Timers & alarms (1.3): focus lengths, what happens when one ends, and the repeating alarms.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Wpf.Ui.Controls;
using TextBlock = System.Windows.Controls.TextBlock;
using Button = Wpf.Ui.Controls.Button;
using TextBox = Wpf.Ui.Controls.TextBox;

namespace Glance.SettingsApp;

sealed partial class Pages
{
    static System.Media.SoundPlayer sample; // kept while it plays

    UIElement Timers()
    {
        TimersSetting ts = s.Timers;
        StackPanel p = Page("Timers & alarms", "Timers, focus sessions and alarms, on their own view. On the widget, click the big time (or right-click for “New timer or alarm”), " +
            "then scroll over the numbers, or press + and type: 10 min tea, 1h 30m, 7:30 pm call home.");
        p.Children.Add(Card(SymbolRegular.Timer24, "Timers view", "A running timer stays on screen when nothing else needs it, and takes over in its last minute and when it ends.",
            Toggle(ts.Enabled, v => ts.Enabled = v)));

        p.Children.Add(Section("Focus sessions"));
        static IEnumerable<(string, int)> Mins(params int[] v) => v.Select(m => (m + " minutes", m));
        p.Children.Add(Card(SymbolRegular.Target24, "Focus", "The first Focus button.", Choice(Mins(15, 20, 25, 30, 40, 45), ts.FocusMinutes, v => ts.FocusMinutes = v, 160)));
        p.Children.Add(Card(SymbolRegular.DrinkCoffee24, "Break after it", null, Choice(Mins(3, 5, 10, 15), ts.BreakMinutes, v => ts.BreakMinutes = v, 160)));
        p.Children.Add(Card(SymbolRegular.Target24, "Long focus", "The second Focus button.", Choice(Mins(45, 50, 60, 75, 90), ts.LongFocusMinutes, v => ts.LongFocusMinutes = v, 160)));
        p.Children.Add(Card(SymbolRegular.DrinkCoffee24, "Break after it", null, Choice(Mins(5, 10, 15, 20, 30), ts.LongBreakMinutes, v => ts.LongBreakMinutes = v, 160)));

        p.Children.Add(Section("When one ends"));
        var play = ActionButton("Play", SymbolRegular.Play24, () =>
        {
            if (ts.Sound == "off") return;
            sample?.Stop();
            sample = new System.Media.SoundPlayer(new MemoryStream(Chime.Wav(ts.Sound, ts.Volume)));
            sample.Play();
        });
        play.Margin = new Thickness(10, 0, 0, 0);
        p.Children.Add(Card(SymbolRegular.Speaker224, "Sound", "Made by Glance, on top of Windows' own volume.",
            Row(Choice(new[] { ("Soft bell", "bell"), ("Chime", "chime"), ("Beeps", "beeps"), ("No sound", "off") }, ts.Sound, v => ts.Sound = v, 160), play)));
        p.Children.Add(Card(SymbolRegular.Speaker224, "Volume", null,
            Choice(new[] { ("Quiet", 25), ("Low", 40), ("Medium", 60), ("Loud", 80), ("Full", 100) }, ts.Volume, v => ts.Volume = v, 160)));
        p.Children.Add(Card(SymbolRegular.History24, "Keep ringing for", "It stops as soon as you answer it or switch views.",
            Choice(new[] { ("Once", 0), ("30 seconds", 30), ("1 minute", 60), ("2 minutes", 120), ("5 minutes", 300) }, ts.RingSeconds, v => ts.RingSeconds = v, 160)));
        p.Children.Add(Card(SymbolRegular.Games24, "Ring during games and videos", "You set it, so it comes through a full-screen game or video.",
            Toggle(ts.RingInGames, v => ts.RingInGames = v)));
        p.Children.Add(Card(SymbolRegular.Alert24, "Also send a notification", "With Stop and Snooze buttons, following Settings › Reminders.", Toggle(ts.Notify, v => ts.Notify = v)));
        p.Children.Add(Card(SymbolRegular.Clock24, "Snooze for", null, Choice(Mins(5, 9, 10, 15, 30), ts.SnoozeMinutes, v => ts.SnoozeMinutes = v, 160)));

        p.Children.Add(Section("Alarms"));
        p.Children.Add(Note("Alarms ring while your PC is on and awake. One that was missed by more than 10 minutes is skipped.", 13, new Thickness(2, 0, 0, 8)));
        var list = new StackPanel();
        void Fill()
        {
            list.Children.Clear();
            if (ts.Alarms.Count == 0) list.Children.Add(Note("No alarms yet.", 14, new Thickness(2, 0, 0, 10)));
            foreach (AlarmSetting a in ts.Alarms.ToList()) list.Children.Add(AlarmEditor(a, Fill));
        }
        Fill();
        p.Children.Add(list);
        var add = ActionButton("Add an alarm", SymbolRegular.Add24, () =>
        {
            var a = new AlarmSetting { Time = "07:00", Days = new List<string> { "mon", "tue", "wed", "thu", "fri" } };
            ts.Alarms.Add(a);
            changed();
            Fill();
        }, primary: true);
        add.Margin = new Thickness(0, 6, 0, 0);
        p.Children.Add(add);
        return p;
    }

    UIElement AlarmEditor(AlarmSetting a, Action refill)
    {
        var box = new StackPanel();
        DateTime.TryParse(a.Time, System.Globalization.CultureInfo.InvariantCulture, out DateTime shown);
        var time = new TextBox { Text = shown.ToString("h:mm tt", System.Globalization.CultureInfo.GetCultureInfo("en-US")), MinWidth = 120, Margin = new Thickness(0, 0, 10, 0) };
        var name = new TextBox { Text = a.Name, PlaceholderText = "Name (optional)", MinWidth = 220, Margin = new Thickness(0, 0, 14, 0) };
        var on = Toggle(a.On && (a.Days.Count > 0 || AlarmClock.Next(a, DateTime.Now) != null), v => { a.On = v; if (v) AlarmClock.Arm(a, DateTime.Now); });
        box.Children.Add(Row(time, name, on));

        var problem = Note("", 12);
        problem.Foreground = new SolidColorBrush(Color.FromRgb(255, 120, 110));
        var days = new WrapPanel { Margin = new Thickness(0, 10, 0, 6) };
        var when = Note("", 12, new Thickness(0, 0, 0, 8));
        void Describe() => when.Text = a.Days.Count == 0 ? "No days picked: rings once, the next time the clock shows this time." : AlarmClock.DaysText(a) + ".";
        foreach (string id in new[] { "mon", "tue", "wed", "thu", "fri", "sat", "sun" })
        {
            var c = new System.Windows.Controls.CheckBox { Content = char.ToUpperInvariant(id[0]) + id[1..], IsChecked = a.Days.Contains(id), MinWidth = 62, Margin = new Thickness(0, 0, 8, 0) };
            c.Click += (o, e) =>
            {
                if (c.IsChecked == true) { if (!a.Days.Contains(id)) a.Days.Add(id); }
                else a.Days.Remove(id);
                AlarmClock.Arm(a, DateTime.Now);
                Describe();
                changed();
            };
            days.Children.Add(c);
        }
        box.Children.Add(days);
        Describe();
        box.Children.Add(when);

        void Commit()
        {
            a.Name = name.Text.Trim();
            if (time.Text.Trim().Length == 0 || !TryTime(time.Text, out TimeSpan t)) { problem.Text = "Write the time like 7:00 AM or 19:30."; return; }
            problem.Text = "";
            string hhmm = DateTime.Today.Add(t).ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
            if (hhmm != a.Time) { a.Time = hhmm; AlarmClock.Arm(a, DateTime.Now); }
            changed();
        }
        time.LostFocus += (o, e) => Commit();
        name.LostFocus += (o, e) => Commit();

        box.Children.Add(problem);
        box.Children.Add(Row(ActionButton("Remove", SymbolRegular.Delete24, () =>
        {
            s.Timers.Alarms.Remove(a);
            changed();
            refill();
        })));
        return Panel(box);
    }
}
