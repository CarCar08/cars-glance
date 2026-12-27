# Changelog

Each section becomes the release notes on GitHub. Newest first.

## 1.4.0 — Markets & Coinbase (2026-12-26)

**A Markets view**
- Up to 8 coins and stocks you pick: the price, today's change and a line of the last 24 hours. Click one to open its page.
- Coin prices come from Coinbase with no account. Stocks need your own free [Finnhub](https://finnhub.io) key and show where the price sits in the day's range.
- **Price lines:** set "above" or "below" for any of them and Glance tells you when it gets there, with a notification when windows cover it.

**Your Coinbase portfolio, view only**
- The total, the last 24 hours and your biggest holdings.
- Connect it with an API key that can **only view**. Glance checks the key and refuses one that can trade or move money. It never buys, sells or sends anything.
- **Amounts stay hidden until you point at the panel.**

**Privacy blur**
- Right-click › **Privacy blur**: names of events, tasks, countdowns and timers, your city and money amounts stay off the panel. For when someone else can see your screen.

**Settings › Markets & Coinbase**
- The Markets view is off until you turn it on there. Keys are kept in Windows Credential Manager.

## 1.3.0 — Timers & focus (2026-12-26)

**A Timers view**
- Click the big time on Home or the clock (or right-click › **New timer or alarm**).
- **Set it by scrolling** over the hours, minutes or seconds, then **Start**. Or press **+** and type: `10 min tea`, `1h 30m laundry`, `7:30 pm call home`, `focus 45`.
- A running timer shows the time left and a bar, with Pause, +5 min and Cancel. Several can run at once.

**Focus sessions**
- **Focus 25** and **Focus 50**, each followed by the break it earns, with a count of today's sessions.

**Alarms**
- One-off alarms you type on the widget, and repeating ones (any days of the week) in Settings › Timers & alarms.

**When one ends**
- It **takes over the panel** with **Done**, +5 min, **Stop** or **Snooze**, and plays a soft chime that stops as soon as you answer.
- A **notification with the same buttons** when windows cover Glance.
- Because you set it, it also rings during a full-screen game or video. Turn that off in Settings if you'd rather it waited.

**Good to know**
- Timers and alarms stay on your PC and survive restarts and updates. Alarms ring while the PC is on and awake; one missed by more than 10 minutes is skipped.
- Setup adds a `cars-glance:` link for your user account, so the notification's buttons can reach Glance. Uninstalling removes it.

## 1.2.0 — Weather+ (2026-12-26)

**A Forecast view**
- The next 12 hours and 5 days, with clean weather icons, beside what it's like right now: temperature, feels like, **air quality**, **UV** and the next **sunrise or sunset**.
- Click the weather on Home or under the big clock to open it. Click inside it for the full forecast in your browser.

**Rain on the way**
- "Rain in about 20 min" (or snow) on Home and in the Forecast, while it's dry and the next two hours bring some.

**Severe-weather alerts (United States)**
- Watches and warnings from the National Weather Service for your city, checked every 5 minutes.
- A new **warning takes over the panel**: what it is, until when, and what to do. **Got it** (or switching views) sends it back; **Details** opens the National Weather Service page. An update of a warning you've seen stays quiet; a watch that becomes a warning speaks up again.
- **Watches** show as a line on Home, in the Forecast's corner and as their own view, without taking over.
- A **Windows notification** for each new warning, following your choice in Settings › Reminders. During a full-screen game it waits until you're done, except for extreme warnings (like a tornado warning), which come straight through.
- Glance checks every few minutes and needs your PC on and online. Keep a phone or weather radio as your main source of warnings.

**Settings › Weather**
- Switches for the Forecast view, rain on the way, air quality, watches and warnings, and warning notifications. Move or hide the Forecast in Settings › Views.

**Privacy**
- Two more services get your city's position (rounded to two decimals, nothing else): Open-Meteo's air quality service, and the National Weather Service if your city is in the US. Turn off either in Settings › Weather. Details in docs/privacy.md.

## 1.1.0 — Calendar, tasks and reminders (2026-12-18)

**Your calendars, without Spark**
- **iCloud Calendar**: Settings › Calendar & tasks › iCloud › Connect. Type your Apple ID and paste an app-specific password you make at account.apple.com (Glance never sees your real Apple password). Your calendars appear with their own colours, each with an on/off switch.
- **Any calendar link**: paste an iCal (ICS) address from Google Calendar, Outlook, a school or a team. Glance checks it, names it after the calendar, and refreshes it every 15 minutes. Pick a colour or keep the calendar's own; turn it off or remove it any time. `webcal://` links work too.
- Repeating events, moved or cancelled occurrences, all-day and multi-day events, and time zones all come out right.
- The same event in two places (say Spark and iCloud) shows once.
- Each event's colour marks it on the Agenda.

**Tasks**
- **Overdue tasks fold** into one line, "3 overdue tasks". Click it to see them, click again to fold them away. (Settings › Calendar & tasks to turn it off.)
- **Move to tomorrow**: right-click a task for Move to tomorrow, or Move to today for a late one. Keeps its time. Repeating tasks aren't offered it, so their repeat stays intact.
- **Tomorrow in the evening**: from 6 PM (you choose the hour, or never) a Tomorrow list follows Today's when tomorrow has anything on it.

**Reminders**
- **Windows notifications** for events (10 minutes before by default) and for Todoist tasks with a time, with **Join** and **Directions** buttons when the event has them.
- They're sent **while windows cover Glance**. When you can see the panel it already tells you. Choose Always or Never in the new **Reminders** page.
- **Quiet during games and videos**: nothing pops up while something full-screen is in front.
- Settings › Reminders › Send a test notification.

**Morning briefing**
- The first time you sit down after 4 AM, following a few hours away, Glance greets you with your day for 10 minutes: the weather (and the chance of rain), how many events and the first one, the tasks due, and your nearest countdown. Late-night sessions don't count.
- If windows cover Glance at that moment, it comes as a notification too.
- A click or scroll ends it. Right-click Home › Show the morning briefing brings it back. Turn it off or change how long it stays in Settings › Reminders.

**Also**
- Copy diagnostics now says which calendars and reminders are on. It never shows links, names or your Apple ID.

## 1.0.2 — Glance goes blue (2026-11-26)

**New look**
- Blue is Glance's colour now: the panel's titles, marks and page dot, the right-click menu, Quick add, Connect Todoist, the Settings window, Setup and the app icon. The glass has a faint cool tint instead of a warm one.
- If you've saved anything in the Settings window, your accent (red, back then) is kept: pick Blue in Settings › Appearance to switch. Otherwise Glance turns blue by itself. Red is still one click away there too.
- Error messages stay a soft red, and Todoist's own priority colours (red for p1) are unchanged.

## 1.0.1 — Quieter hover (2026-11-19)

**Fixes**
- Hovering over a countdown no longer puts a big grey box behind the digits. Large areas (a countdown, the album cover) now only change the pointer to a hand.
- The soft highlight behind clickable lines (Home's lines, agenda rows, the weather) is much fainter, and stays faint on dark wallpapers: it came out several times brighter than intended over black.

## 1.0.0 — Interactive (2026-11-18)

Glance is no longer just something to look at: click things on the panel to use them, and change everything in a proper Settings window.

**Use the views**
- **Agenda**: tick a task's ring to complete it in Todoist (it's struck through with **Undo** for 5 seconds first), click a task to open it in Todoist, click an event for a card with **Directions** and **Join** (meeting links are found in the location or notes), **+** adds a task in plain words ("Call the dentist tomorrow 3pm #Errands p1"), and "+ N more" pages through a long day.
- **Now Playing**: click along the bar to jump, scroll over the cover to change that player's own volume, click the cover to bring the player up. Right-click for shuffle and repeat when the player allows them.
- **Next up**: **Join meeting** and **Directions** when the event has them; right-click › Dismiss.
- **Clock**: click the date for the agenda, the weather for the forecast.
- **Countdowns**: right-click › Pin / Unpin.
- Switching views: scroll anywhere, click a dot, or use the ‹ › arrows that appear at the edges. A click inside a view only ever does what's under the pointer; the hand cursor shows what's clickable.
- **Right-click menu** (dark, in Glance's colours): what the view can do, then Stay on this view for an hour, Hide for an hour, Refresh, Settings, Check for updates and Quit.

**Home**
- A new first view: the time and date on the left, and beside it your weather, what's next, tasks due, the song playing and your nearest countdown. Click a line to go there. (Prefer the big clock? Settings › Views › First view.)

**Settings window**
- Start menu › **C.A.R.S. Glance Settings** (or right-click › Settings): General, Views (first view and order), Weather (search for your city), Calendar & tasks (connect Todoist, Spark, Next up timing), Music, Countdowns (an editor), Appearance, Accessibility, Updates and About. Every change applies within a second.
- A **Welcome** page opens the first time Glance runs after a new install.
- About › **Copy diagnostics** makes a short report for bug reports: versions, displays, which features are on and the recent log, with no tokens, places, names, titles or links.

**Appearance and comfort**
- Accent colour (red stays the default), glass darkness, size (70–160%, text grows with it), position (centre, top, bottom or a corner, clear of the taskbar) and which displays get a panel.
- **Reduce motion** follows Windows' "Animation effects" (or always / never), **High contrast** gives solid glass and full-strength text, and on **battery saver** changes happen at once instead of animating.

**Also**
- Starting Glance again while it's hidden shows it at once.
- The separate "Connect Todoist" Start menu entry is gone: it's in Settings now.


## 0.9.1 — Smoother digits (2026-11-18)

**Fixes**
- The seconds no longer roll both digits every second. Like an odometer, only the digit that changed rolls (14 → 15 moves the 4, never the 1), on the clock, countdowns and Next up.
- The roll is calmer: about half a second with a soft start and stop; the old digit drifts up and fades before the new one rises in, so they never smear together.
- When a change makes a number narrower or wider (10 → 11), the digits that stay glide to their new places instead of jumping.

**Under the hood**
- The release build moved to the current GitHub Actions versions.

## 0.9.0 — Glance goes public (2026-11-18)

The desktop widget that started as a GTA VI countdown is now **C.A.R.S. Glance**: its own app, installer and updates.

**What it is**
- A frosted-glass panel in the middle of every display, on the desktop layer: under your windows, over your wallpaper, never taking focus. Windows blurs the live wallpaper behind it.
- **Clock** with the date and weather (Open-Meteo, no account).
- **Now Playing** for any player that reports to Windows (Spotify, Apple Music, Cider, browsers…): cover, title, progress and previous / play-pause / next.
- **Agenda**: today's events (Apple Calendar through Spark Desktop) and your Todoist tasks due today or overdue; an appointment kept in both shows once.
- **Next up**: 15 minutes before a timed event the panel counts down to it, then shows "NOW · STARTED" for 5 minutes.
- **Countdowns** you define, with a final-hour takeover and a "done" message.
- Smooth motion: views slide, songs rise into place, the page dot glides, the play button morphs. Nothing animates while a game or video is full screen.

**Installer and updates**
- `CarsGlance-Setup-0.9.0.exe` installs for you only: no administrator approval, no .NET to install. Uninstall from Windows Settings › Apps.
- Glance checks GitHub Releases once a day. When an update is ready (its checksum verified), a small **Update ready** pill appears on the panel; click it to update. Your settings are kept.
- If Glance ever stops unexpectedly, a small scheduled task starts it again (unless you quit it yourself).
- After sleep or a time-zone change everything refreshes at once.

**Good to know**
- Settings live in `%LOCALAPPDATA%\CARS Glance\settings.json` (Start menu › "C.A.R.S. Glance Settings" opens it). A proper Settings window arrives in 1.0.
- Todoist: Start menu › "C.A.R.S. Glance - Connect Todoist". Your token is kept in Windows Credential Manager.
- Setup isn't code-signed yet, so Windows SmartScreen may say "Windows protected your PC": choose **More info › Run anyway**. Check the file against `SHA256SUMS.txt` first if you like (see docs/install.md).
