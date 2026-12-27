# Privacy

C.A.R.S. Glance has **no account, no telemetry, no analytics and no ads**. It runs on your PC and talks only to the services below, and only when you use the feature.

| Service | When | What is sent | Stored where |
|---|---|---|---|
| [Open-Meteo](https://open-meteo.com) | Every 15 minutes, if weather is on and a location is set | The latitude and longitude in your settings (rounded to two decimals, about a kilometre). Never an address. | Nothing stored; the latest forecast is kept in memory. |
| [Open-Meteo air quality](https://open-meteo.com/en/docs/air-quality-api) | Every 15 minutes, if weather and Air quality are on and a location is set | The same rounded latitude and longitude | Nothing stored. |
| [US National Weather Service](https://www.weather.gov/documentation/services-web-api) (`api.weather.gov`) | Every 5 minutes, if weather and Watches and warnings are on and your city is in the US | The same rounded latitude and longitude | Which alerts you've seen or been notified about (the alert's name, its public id and when it ends, kept a day after that) in `state.json`. |
| [Todoist](https://todoist.com) | Every 5 minutes, if you connected Todoist | Your API token (to Todoist only, over HTTPS) and a request for tasks due today, overdue or tomorrow | The token is in **Windows Credential Manager** under `CarsGlance:Todoist`, never in a file or log. |
| [Todoist](https://todoist.com), when you act | When you tick a task, add one, or right-click › Move to today / tomorrow | The task's id (to complete or move it) or the words you typed (to add it) | Nothing stored by Glance. |
| [iCloud Calendar](https://www.icloud.com/calendar) (`caldav.icloud.com`) | Every 5 minutes, if you connected iCloud | Your Apple ID and the **app-specific password** you made for Glance (to Apple only, over HTTPS), and a request for events from yesterday to two days ahead. Calendars that haven't changed aren't downloaded again. | The password is in **Windows Credential Manager** under `CarsGlance:iCloud` (with your Apple ID as its user name), never in a file or log. The list of your calendars (names and colours) is in `icloud-calendars.json`; the events in `calendars-cache.json`. |
| The calendar links you add | Every 15 minutes, for each link that's on | A plain download of that link (Google, Outlook or whoever made it sees the request, as with any calendar app) | The link is in `settings.json` (a private link is a password: don't share that file). Logs and diagnostics never show it. Events are cached in `calendars-cache.json`. |
| [Open-Meteo geocoding](https://open-meteo.com/en/docs/geocoding-api) | Only when you search for a city in Settings › Weather | The city name you typed | Glance keeps the chosen city's name and its position rounded to two decimals. |
| [Coinbase market data](https://docs.cdp.coinbase.com/api-reference/advanced-trade-api/rest-api/introduction) (`api.coinbase.com`) | Every minute (every 5 during games or on battery saver), if the Markets view or a price line is on | The symbols on your watchlist, with no account or key | Nothing stored; which price lines already spoke is kept in `state.json`. |
| [Finnhub](https://finnhub.io) | On the same schedule, if your list has stocks and you connected a key | The stock symbols and your Finnhub key (to Finnhub only, over HTTPS) | The key is in **Windows Credential Manager** under `CarsGlance:Finnhub`. |
| [Coinbase, your account](https://www.coinbase.com) (`api.coinbase.com`) | Every 5 minutes, if you connected a **view-only** key and the Coinbase view is on | A two-minute pass signed with your key, asking what the key may do and for your portfolio; then the public prices of the coins you hold (their symbols) | The key is in **Windows Credential Manager** under `CarsGlance:Coinbase`. Amounts stay in memory. |
| Spark Desktop (local) | Every 5 minutes, if Apple Calendar through Spark is on | Nothing leaves your PC: Glance asks the Spark app on your computer for today's events | The last list is cached in `%LOCALAPPDATA%\CARS Glance\calendar-cache.json` so the agenda works while Spark is closed. |
| Windows media controls (local) | While a player is open | Nothing leaves your PC | Nothing stored. |
| Windows notifications (local) | Reminders, weather warnings and the morning briefing, if on | Nothing leaves your PC: Windows shows them | Which reminders were already sent (an id and a time, kept 2 days) in `state.json`. |
| [GitHub Releases](https://github.com/CarCar08/cars-glance/releases) | About a minute after start, then daily | A normal request for the list of releases (no identifiers) | Downloaded updates in `%LOCALAPPDATA%\CARS Glance\updates`. |

Every request identifies itself only as `CarsGlance/1.0 (+https://github.com/CarCar08/cars-glance)`: no name, no e-mail, no machine ID.

## Your files

- Settings: `%LOCALAPPDATA%\CARS Glance\settings.json` (including repeating alarms, your watchlist and price lines)
- Markets keys: your Coinbase view-only key and Finnhub key are in Windows Credential Manager, never in a file or a log. Your portfolio's amounts are kept in memory only and are never written to disk. Glance only ever asks Coinbase to read; a key that can trade or move money is refused.
- Timers and focus sessions: `timers.json` in the same folder. They never leave your PC. The chime is made by Glance itself.
- Setup registers a `cars-glance:` link under `HKCU\Software\Classes` so a timer's notification buttons reach Glance. It only accepts Done, Snooze, +5 min and "next session" for a timer that exists, and uninstalling removes it.
- Logs: `%LOCALAPPDATA%\CARS Glance\logs\` (two files at most, 512 KB each). Logs contain errors and events like "update ready", never tokens.
- Links you click on the panel (directions, meeting links, a task in Todoist, the forecast) open in your own browser; Glance itself sends nothing to those sites.
- Settings › About › Copy diagnostics puts a short report on your clipboard (nothing is sent anywhere): versions, displays, which features are on and the recent log with links removed.

Uninstalling with **Also delete my settings and saved sign-ins** removes that folder and Glance's entries in Credential Manager.
