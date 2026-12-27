<p align="center"><img src="src/Glance/Assets/glance.png" width="96" alt="C.A.R.S. Glance icon"></p>

<h1 align="center">C.A.R.S. Glance</h1>

<p align="center"><b>Your day at a glance, right on the desktop.</b><br>
A frosted-glass panel in the middle of every display: the time and weather, what's playing, your calendar and tasks, and the countdowns you care about.</p>

<p align="center"><a href="https://github.com/CarCar08/cars-glance/releases/latest"><b>Download for Windows</b></a> · <a href="docs/install.md">Install guide</a> · <a href="CHANGELOG.md">What's new</a> · <a href="docs/privacy.md">Privacy</a></p>

![The clock with today's weather](docs/images/clock.png)

## What it does

Glance lives **on the desktop layer**: above your wallpaper, under every window, and it never takes focus. Windows blurs your live wallpaper behind the glass. Show the desktop (<kbd>Win</kbd>+<kbd>D</kbd>) and it's there.

| | |
|---|---|
| ![Now Playing](docs/images/now-playing.png) | **Now Playing.** Cover, title, artist and progress for any player that reports to Windows (Spotify, Apple Music, Cider, your browser…), with previous / play-pause / next. It takes the screen while music plays. |
| ![Agenda](docs/images/agenda.png) | **Agenda.** Today's events (iCloud, Google, Outlook or any calendar link) and your [Todoist](https://todoist.com) tasks due today or overdue, in the order that matters at a glance. Late tasks fold into one line; in the evening a Tomorrow list follows. An appointment kept in two places shows once. |
| ![Forecast](docs/images/forecast.png) | **Forecast.** The next 12 hours and 5 days, with air quality, UV and the next sunrise or sunset. It says when rain is about 20 minutes away, and in the US a severe-weather warning takes over the panel and sends a notification. |
| ![Next up](docs/images/next-up.png) | **Next up.** 15 minutes before a timed event the panel counts down to it, then shows "NOW · STARTED" for a few minutes. |
| ![Countdown](docs/images/countdown.png) | **Countdowns.** Pin the launch, trip or deadline you're waiting for. In its final hour it takes over, whatever else is on. |
| ![Markets](docs/images/markets.png) | **Markets & Coinbase.** Coins and stocks you pick, with the last 24 hours drawn beside each and a notification when a price reaches your line. Your Coinbase portfolio with a view-only key; amounts stay hidden until you point at it. |
| ![Timers](docs/images/timers.png) | **Timers & focus.** Scroll to set a timer or type one ("10 min tea", "7:30 pm call home"), run 25 or 50 minute focus sessions with their breaks, and set repeating alarms. When one ends it takes over, chimes and sends a notification with Stop and Snooze. |

**Use it, don't just look at it.** Tick off tasks (with Undo), open an event for directions or its meeting link, add a task in plain words, jump around a song, scroll over the cover for the player's volume. Right-click for everything else.

**Smart, but yours.** Glance picks the view for you (a severe-weather warning, a ringing timer, a countdown's final hour, a timer's last minute, then Next up, then music, then a running timer or pinned countdown, otherwise Home: the time with your weather, what's next, tasks, music and countdown beside it). Scroll over it, click the dots or use the ‹ › arrows to switch; your choice holds for a few minutes.

**Made to stay out of the way.** It pauses every animation while a game or video is full screen, uses about a fifth of a percent of one CPU core, refreshes itself after sleep, and restarts itself if it ever stops unexpectedly.

**Motion that feels finished.** Views slide in from the side you scroll toward, songs rise into place, the page dot glides, the play button morphs. Clean movement only: no glows, no sheen.

## Install

1. Download **`CarsGlance-Setup-<version>.exe`** from [Releases](https://github.com/CarCar08/cars-glance/releases/latest).
2. Run it. It installs **just for you** (no administrator approval, nothing else to download) into `%LOCALAPPDATA%\Programs\CARS Glance`.
3. The setup isn't code-signed yet, so Windows may say *"Windows protected your PC"*: choose **More info › Run anyway**. [How to check the file first](docs/install.md#check-the-download).

Glance updates itself: when a new version is ready (and its checksum checks out) a small **Update ready** pill appears on the panel. Click it.

Uninstall any time from **Settings › Apps › Installed apps › C.A.R.S. Glance**.

## Set it up

Everything is in the Settings window: Start menu › **C.A.R.S. Glance Settings**, or right-click the panel › Settings. It opens on a short Welcome page the first time. Changes apply within a second.

- **Weather**: search for your city (only its rounded position is ever sent). Forecast, rain on the way, air quality and alerts each have a switch.
- **Todoist**: Calendar & tasks › Connect, then paste your API token (Todoist › Settings › Integrations › Developer).
- **Calendar**: Calendar & tasks › iCloud › Connect (your Apple ID and an [app-specific password](https://support.apple.com/102654)), or paste any calendar's iCal link (Google, Outlook, a school or team schedule). [Spark](https://sparkmailapp.com) users can read Apple Calendar through Spark instead.
- **Reminders**: Windows notifications before events and for timed tasks, sent while windows cover Glance, never over a full-screen game. A short morning briefing shows your day the first time you sit down.
- **Music**: any player, or only the ones you list.
- **Countdowns**: add, edit, pin and remove them.
- **Markets & Coinbase**: turn the Markets view on, choose symbols and price lines, and connect a view-only Coinbase key (a key that can trade or move money is refused) or your Finnhub key for stocks.
- **Timers & alarms**: focus and break lengths, the chime and its volume, ringing during games, and repeating alarms.
- **Appearance & accessibility**: accent colour, glass, size, position, displays, reduce motion, high contrast.

## Roadmap

| Version | What's coming |
|---|---|
| 1.5 | A peek hotkey and settings that follow you between PCs |
| 1.6 | Code signing, winget, and Glance in the Windows Widgets board |

## Privacy

Glance has no account, no telemetry and no ads. It talks only to the services you turn on: Open-Meteo and, in the US, the National Weather Service (your city's coordinates), Todoist and iCloud (with your own token or app password, stored in Windows Credential Manager), Coinbase and Finnhub (only if you use Markets; view-only), the calendar links you add, and GitHub (to check for updates). Details: [docs/privacy.md](docs/privacy.md).

## Building it yourself

You need the .NET 10 SDK on Windows 10 or 11. `dotnet test` runs the checks; `scripts\build-release.ps1` builds the installer. See [docs/building.md](docs/building.md).

## Credits

Weather data by [Open-Meteo.com](https://open-meteo.com) (CC BY 4.0); watches and warnings from the US [National Weather Service](https://www.weather.gov). The installer uses [WPF-UI](https://github.com/lepoco/wpfui). See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

Glance is part of the C.A.R.S. family with [C.A.R.S. Control](https://github.com/CarCar08/cars-control). MIT licensed.
