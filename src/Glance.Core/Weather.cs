// Weather from Open-Meteo (no account) and, since 1.2 (Weather+), the next hours and days, air quality, UV, sunrise
// and sunset, a "rain in about 20 min" line, and severe-weather alerts from the US National Weather Service.
// Only the city's position from Settings, rounded to two decimals (about a kilometre), is ever sent.
using System.Globalization;
using System.Net.Http;
using System.Text.Json;

namespace Glance;

// One hour of the forecast (this PC's local time) and one day (the city's own date).
sealed record HourForecast(DateTime Time, double Temp, int Code, bool Day, int RainPct, double Uv);
sealed record DayForecast(DateTime Date, int Code, double High, double Low, int RainPct, DateTime Sunrise, DateTime Sunset);
// Precipitation in the 15 minutes that end at EndUtc (mm), and how much of it falls as snow (cm).
sealed record PrecipSlot(DateTime EndUtc, double Precip, double Snow);

sealed class WeatherNow
{
    public double Temp, High, Low, Feels;
    public int Code, RainPct;
    public bool IsDay = true;
    public double PrecipNow;                 // mm in the current 15 minutes
    public int Aqi = -1;                     // US air quality index now; -1 = unknown or turned off
    public DateTime FetchedUtc;
    public List<HourForecast> Hours = new();
    public List<DayForecast> Days = new();
    public List<PrecipSlot> Soon = new();    // the next two hours or so, in 15-minute steps
}

static class Weather
{
    static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");

    // Open-Meteo's forecast (timeformat=unixtime). Hours and sun times are in this PC's local time; days keep the
    // city's own dates (utc_offset_seconds), so a city in another time zone still gets the right weekdays.
    public static WeatherNow Parse(string json, DateTime fetchedUtc)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;
        int offset = (int)Num(root, "utc_offset_seconds");
        JsonElement cur = root.GetProperty("current");
        double temp = Num(cur, "temperature_2m", double.NaN);
        if (double.IsNaN(temp)) throw new FormatException("no temperature");
        var w = new WeatherNow
        {
            Temp = temp,
            Feels = Num(cur, "apparent_temperature", temp),
            Code = (int)Num(cur, "weather_code"),
            IsDay = Num(cur, "is_day", 1) == 1,
            PrecipNow = Num(cur, "precipitation"),
            FetchedUtc = fetchedUtc,
        };

        if (root.TryGetProperty("hourly", out JsonElement h) && Arr(h, "time") is JsonElement ht)
            for (int i = 0; i < ht.GetArrayLength(); i++)
            {
                double t = At(h, "temperature_2m", i);
                if (double.IsNaN(t) || ht[i].ValueKind != JsonValueKind.Number) continue;
                w.Hours.Add(new HourForecast(Local(ht[i].GetInt64()), t, (int)At(h, "weather_code", i, 0), At(h, "is_day", i, 1) == 1,
                                             (int)Math.Round(At(h, "precipitation_probability", i, 0)), At(h, "uv_index", i, -1)));
            }

        if (root.TryGetProperty("daily", out JsonElement d) && Arr(d, "time") is JsonElement dt)
            for (int i = 0; i < dt.GetArrayLength(); i++)
            {
                double hi = At(d, "temperature_2m_max", i), lo = At(d, "temperature_2m_min", i);
                if (double.IsNaN(hi) || double.IsNaN(lo) || dt[i].ValueKind != JsonValueKind.Number) continue;
                double rise = At(d, "sunrise", i), set = At(d, "sunset", i);
                w.Days.Add(new DayForecast(DateTimeOffset.FromUnixTimeSeconds(dt[i].GetInt64() + offset).UtcDateTime.Date,
                                           (int)At(d, "weather_code", i, 0), hi, lo, (int)Math.Round(At(d, "precipitation_probability_max", i, 0)),
                                           double.IsNaN(rise) ? default : Local((long)rise), double.IsNaN(set) ? default : Local((long)set)));
            }
        if (w.Days.Count > 0)
        {
            w.High = w.Days[0].High;
            w.Low = w.Days[0].Low;
            w.RainPct = w.Days[0].RainPct;
        }

        if (root.TryGetProperty("minutely_15", out JsonElement m) && Arr(m, "time") is JsonElement mt)
            for (int i = 0; i < mt.GetArrayLength(); i++)
            {
                double p = At(m, "precipitation", i);
                if (double.IsNaN(p) || mt[i].ValueKind != JsonValueKind.Number) continue;
                w.Soon.Add(new PrecipSlot(DateTimeOffset.FromUnixTimeSeconds(mt[i].GetInt64()).UtcDateTime, p, At(m, "snowfall", i, 0)));
            }
        return w;
    }

    // Open-Meteo's air quality answer: the US AQI now, or -1.
    public static int ParseAqi(string json)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        return doc.RootElement.TryGetProperty("current", out JsonElement cur) && Num(cur, "us_aqi", -1) is double v && v >= 0 ? (int)Math.Round(v) : -1;
    }

    static DateTime Local(long unix) => DateTimeOffset.FromUnixTimeSeconds(unix).LocalDateTime;

    static double Num(JsonElement e, string name, double def = 0) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : def;

    static JsonElement? Arr(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Array ? v : null;

    static double At(JsonElement e, string name, int i, double def = double.NaN) =>
        e.TryGetProperty(name, out JsonElement a) && a.ValueKind == JsonValueKind.Array && i < a.GetArrayLength() && a[i].ValueKind == JsonValueKind.Number ? a[i].GetDouble() : def;

    // Rain, drizzle, snow, showers or a storm right now.
    public static bool IsWet(int code) => code is >= 51 and <= 67 or >= 71 and <= 77 or >= 80 and <= 86 or >= 95;

    // "Rain in about 20 min" / "Snow in a few minutes", while it's dry now and the next two hours bring some.
    public static string RainSoon(WeatherNow w, DateTime nowUtc, int withinMinutes = 120)
    {
        if (w == null || w.Soon.Count == 0 || IsWet(w.Code) || w.PrecipNow >= 0.1) return null;
        foreach (PrecipSlot slot in w.Soon.OrderBy(x => x.EndUtc))
        {
            if (slot.EndUtc <= nowUtc) continue;
            DateTime start = slot.EndUtc.AddMinutes(-15);
            double minutes = (start - nowUtc).TotalMinutes;
            if (minutes > withinMinutes) break;
            if (slot.Precip < 0.1) continue;
            string what = slot.Snow > 0 ? "Snow" : "Rain";
            if (minutes < 7.5) return what + " in a few minutes";
            return what + " in about " + (int)(Math.Round(minutes / 5) * 5) + " min";
        }
        return null;
    }

    // This hour's UV index, or -1.
    public static double UvNow(WeatherNow w, DateTime now)
    {
        HourForecast h = w?.Hours.FirstOrDefault(x => x.Time <= now && now < x.Time.AddHours(1));
        return h == null ? -1 : h.Uv;
    }

    public static string AqiText(int aqi) => aqi switch
    {
        <= 50 => "GOOD",
        <= 100 => "MODERATE",
        <= 150 => "UNHEALTHY FOR SOME",
        <= 200 => "UNHEALTHY",
        <= 300 => "VERY UNHEALTHY",
        _ => "HAZARDOUS",
    };

    public static string UvText(double uv) => Math.Round(uv) switch
    {
        < 3 => "LOW",
        < 6 => "MODERATE",
        < 8 => "HIGH",
        < 11 => "VERY HIGH",
        _ => "EXTREME",
    };

    // The next sunrise or sunset: "SUNSET 4:58 PM".
    public static string SunLine(WeatherNow w, DateTime now)
    {
        DayForecast today = w?.Days.FirstOrDefault(d => d.Date == now.Date), tomorrow = w?.Days.FirstOrDefault(d => d.Date == now.Date.AddDays(1));
        if (today != null && today.Sunrise != default && now < today.Sunrise) return "SUNRISE " + Agenda.Time(today.Sunrise).ToUpperInvariant();
        if (today != null && today.Sunset != default && now < today.Sunset) return "SUNSET " + Agenda.Time(today.Sunset).ToUpperInvariant();
        if (tomorrow != null && tomorrow.Sunrise != default) return "SUNRISE " + Agenda.Time(tomorrow.Sunrise).ToUpperInvariant();
        return null;
    }

    // "Partly cloudy"
    public static string Nice(int code)
    {
        string d = WeatherService.Describe(code).ToLowerInvariant();
        return d.Length > 0 ? char.ToUpperInvariant(d[0]) + d[1..] : d;
    }

    public static string Deg(double v) => Math.Round(v).ToString(CultureInfo.InvariantCulture) + "°";

    // The hourly strip's labels: "3PM", "12AM" (or "15" with the 24-hour clock).
    public static string HourLabel(DateTime t, bool h24) => h24 ? t.ToString("HH", En) : t.ToString("%h", En) + t.ToString("tt", En);
}

sealed class WeatherService
{
    static readonly HttpClient Http = CreateClient();
    volatile WeatherNow latest;
    DateTime nextFetchUtc = DateTime.MinValue;
    volatile bool fetching;
    int lastAqi = -1;
    DateTime lastAqiUtc;

    static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        return c;
    }

    // Generic on purpose: no name, no e-mail, nothing that identifies whoever runs it.
    public const string UserAgent = "CarsGlance/1.0 (+https://github.com/CarCar08/cars-glance)";

    volatile string lastPlace;

    // After sleep, a time-zone change or a new city: fetch on the next tick instead of waiting.
    public void Force() => nextFetchUtc = DateTime.MinValue;

    // Shown only while reasonably fresh.
    public WeatherNow Latest
    {
        get
        {
            WeatherNow w = latest;
            return w != null && (DateTime.UtcNow - w.FetchedUtc).TotalHours < 2 ? w : null;
        }
    }

    public void Tick(WeatherSetting ws)
    {
        if (!ws.Enabled || !ws.HasLocation) { latest = null; return; }
        string place = ws.Latitude + "," + ws.Longitude + "," + ws.Fahrenheit + "," + ws.AirQuality;
        if (place != lastPlace) { lastPlace = place; latest = null; lastAqi = -1; nextFetchUtc = DateTime.MinValue; }
        if (fetching || DateTime.UtcNow < nextFetchUtc) return;
        fetching = true;
        nextFetchUtc = DateTime.UtcNow.AddMinutes(15);
        Task.Run(async () =>
        {
            try
            {
                WeatherNow w = await Fetch(ws);
                if (place == lastPlace) latest = w; // the city changed meanwhile: the next tick asks for the new one
            }
            catch (Exception ex)
            {
                Log.Write("weather: " + ex.Message);
                nextFetchUtc = DateTime.UtcNow.AddMinutes(2);
            }
            finally { fetching = false; }
        });
    }

    // Everything the views need in one call: now, the next 16 hours, six days and the next 2.5 hours in 15-minute steps.
    public static string ForecastUrl(WeatherSetting ws) => string.Format(CultureInfo.InvariantCulture,
        "https://api.open-meteo.com/v1/forecast?latitude={0:F2}&longitude={1:F2}" +
        "&current=temperature_2m,apparent_temperature,weather_code,is_day,precipitation" +
        "&hourly=temperature_2m,weather_code,precipitation_probability,is_day,uv_index" +
        "&daily=weather_code,temperature_2m_max,temperature_2m_min,precipitation_probability_max,sunrise,sunset" +
        "&minutely_15=precipitation,snowfall" +
        "&temperature_unit={2}&timezone=auto&timeformat=unixtime&forecast_days=6&forecast_hours=16&forecast_minutely_15=10",
        ws.Latitude.Value, ws.Longitude.Value, ws.Fahrenheit ? "fahrenheit" : "celsius");

    public static string AirUrl(WeatherSetting ws) => string.Format(CultureInfo.InvariantCulture,
        "https://air-quality-api.open-meteo.com/v1/air-quality?latitude={0:F2}&longitude={1:F2}&current=us_aqi&timezone=auto",
        ws.Latitude.Value, ws.Longitude.Value);

    async Task<WeatherNow> Fetch(WeatherSetting ws)
    {
        Task<string> air = ws.AirQuality ? Http.GetStringAsync(AirUrl(ws)) : null;
        WeatherNow w = Weather.Parse(await Http.GetStringAsync(ForecastUrl(ws)), DateTime.UtcNow);
        if (air != null)
        {
            try
            {
                int aqi = Weather.ParseAqi(await air);
                if (aqi >= 0) { lastAqi = aqi; lastAqiUtc = DateTime.UtcNow; }
            }
            catch (Exception ex) { Log.Write("air quality: " + ex.Message); }
        }
        w.Aqi = ws.AirQuality && lastAqi >= 0 && (DateTime.UtcNow - lastAqiUtc).TotalHours < 3 ? lastAqi : -1;
        return w;
    }

    public static string Describe(int code) => code switch
    {
        0 => "CLEAR",
        1 => "MOSTLY CLEAR",
        2 => "PARTLY CLOUDY",
        3 => "CLOUDY",
        45 or 48 => "FOG",
        >= 51 and <= 57 => "DRIZZLE",
        61 => "LIGHT RAIN",
        63 => "RAIN",
        65 => "HEAVY RAIN",
        66 or 67 => "FREEZING RAIN",
        >= 71 and <= 77 => "SNOW",
        >= 80 and <= 82 => "SHOWERS",
        85 or 86 => "SNOW SHOWERS",
        >= 95 => "THUNDERSTORMS",
        _ => "",
    };

    public static string Line(WeatherNow w)
    {
        string desc = Describe(w.Code);
        string temp = Math.Round(w.Temp).ToString(CultureInfo.InvariantCulture) + "°";
        string now = desc.Length > 0 ? temp + "  " + desc : temp;
        return now + "   ·   H " + Math.Round(w.High).ToString(CultureInfo.InvariantCulture) + "°  L " +
               Math.Round(w.Low).ToString(CultureInfo.InvariantCulture) + "°   ·   " +
               w.RainPct.ToString(CultureInfo.InvariantCulture) + "% RAIN";
    }
}

// ------------------------------------------------------------------ severe-weather alerts (US National Weather Service)

enum AlertLevel { Advisory, Watch, Warning }

sealed class WeatherAlert
{
    public string Id = "", Event = "", Category = "", Severity = "", Headline = "", Description = "", Instruction = "";
    public List<string> Refs = new();   // the earlier alerts this one updates (and, merged, its duplicates' ids)
    public DateTime Onset, Until;       // this PC's local time
    public AlertLevel Level;
    public bool Acknowledged;           // set by the engine: "Got it", or switched away from it

    // The names it goes by: its id and the ones it updates, each with the event, so an update of something already
    // seen stays seen while an upgrade (a watch becoming a warning) is new and takes over again.
    public IEnumerable<string> Keys => new[] { Id }.Concat(Refs).Where(k => !string.IsNullOrEmpty(k)).Distinct().Select(k => Event + "|" + k);
    public bool Extreme => Severity.Equals("Extreme", StringComparison.OrdinalIgnoreCase);
}

static class Alerts
{
    static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");
    // Weather, fire, earth (tsunami) and safety messages. Not AMBER alerts or police notices: Glance is a weather panel.
    static readonly string[] Categories = { "Met", "Fire", "Geo", "Safety" };

    // Roughly where the NWS issues alerts: the states, Puerto Rico and the Virgin Islands. Elsewhere Glance never asks.
    public static bool Covers(double lat, double lon) => lat is > 17 and < 72 && lon is > -180 and < -64;

    // The NWS answers 400 "out of bounds" (or 404) for a position it doesn't cover.
    public static bool OutOfArea(System.Net.HttpStatusCode? status) =>
        status is System.Net.HttpStatusCode.BadRequest or System.Net.HttpStatusCode.NotFound;

    public static AlertLevel LevelOf(string ev, string severity)
    {
        ev = (ev ?? "").Trim();
        if (ev.EndsWith("Warning", StringComparison.OrdinalIgnoreCase) || ev.EndsWith("Emergency", StringComparison.OrdinalIgnoreCase) ||
            "Extreme".Equals(severity, StringComparison.OrdinalIgnoreCase)) return AlertLevel.Warning;
        if (ev.EndsWith("Watch", StringComparison.OrdinalIgnoreCase)) return AlertLevel.Watch;
        return AlertLevel.Advisory;
    }

    // The NWS answer (GeoJSON) → the alerts in effect, warnings first. The same event listed twice (overlapping
    // updates) becomes one, the one lasting longest, carrying every id.
    public static List<WeatherAlert> Parse(string json, DateTime nowUtc)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        var list = new List<WeatherAlert>();
        if (!doc.RootElement.TryGetProperty("features", out JsonElement features) || features.ValueKind != JsonValueKind.Array) return list;
        DateTime now = nowUtc.ToLocalTime();
        foreach (JsonElement f in features.EnumerateArray())
        {
            if (!f.TryGetProperty("properties", out JsonElement p) || p.ValueKind != JsonValueKind.Object) continue;
            if (!"Actual".Equals(Str(p, "status"), StringComparison.OrdinalIgnoreCase)) continue;
            if ("Cancel".Equals(Str(p, "messageType"), StringComparison.OrdinalIgnoreCase)) continue;
            string category = Str(p, "category");
            if (!Categories.Contains(category, StringComparer.OrdinalIgnoreCase)) continue;
            DateTime? until = Time(p, "ends") ?? Time(p, "expires");
            string ev = Str(p, "event");
            if (until == null || until <= now || ev.Length == 0) continue;
            var a = new WeatherAlert
            {
                Id = Str(p, "id"),
                Event = ev,
                Category = category,
                Severity = Str(p, "severity"),
                Headline = Str(p, "headline"),
                Description = Str(p, "description"),
                Instruction = Str(p, "instruction"),
                Onset = Time(p, "onset") ?? Time(p, "effective") ?? now,
                Until = until.Value,
            };
            a.Level = LevelOf(a.Event, a.Severity);
            if (p.TryGetProperty("references", out JsonElement refs) && refs.ValueKind == JsonValueKind.Array)
                foreach (JsonElement r in refs.EnumerateArray())
                    if (Str(r, "identifier") is string rid && rid.Length > 0) a.Refs.Add(rid);
            list.Add(a);
        }
        var merged = new List<WeatherAlert>();
        foreach (IGrouping<string, WeatherAlert> g in list.GroupBy(a => a.Event, StringComparer.OrdinalIgnoreCase))
        {
            WeatherAlert keep = g.OrderByDescending(a => a.Until).First();
            foreach (WeatherAlert other in g.Where(a => a != keep))
            {
                keep.Refs.Add(other.Id);
                keep.Refs.AddRange(other.Refs);
                if (other.Onset < keep.Onset) keep.Onset = other.Onset;
            }
            merged.Add(keep);
        }
        return merged.OrderByDescending(a => a.Level).ThenByDescending(a => a.Extreme).ThenBy(a => a.Onset).ToList();
    }

    static string Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    static DateTime? Time(JsonElement e, string name) =>
        DateTimeOffset.TryParse(Str(e, name), CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTimeOffset t) ? t.LocalDateTime : null;

    static string At(DateTime t, DateTime now) =>
        (t.Date == now.Date ? "" : t.Date == now.Date.AddDays(1) ? "tomorrow " : t.ToString("ddd ", En)) + Agenda.Time(t);

    // "until 11 PM", "until tomorrow 6 AM", "until Sun 11 AM"
    public static string Until(WeatherAlert a, DateTime now) => "until " + At(a.Until, now);

    // "Until 11 PM", or for one still to come: "Tomorrow 5 AM to Sun 11 AM"
    public static string When(WeatherAlert a, DateTime now)
    {
        if (a.Onset <= now.AddMinutes(5)) return "Until " + At(a.Until, now);
        string from = At(a.Onset, now);
        return char.ToUpperInvariant(from[0]) + from[1..] + " to " + At(a.Until, now);
    }

    // What's happening, in a sentence or two: the "WHAT..." of winter and wind alerts, the "HAZARD..." of storm
    // warnings with what to do ("Tornado. TAKE COVER NOW! ..."), otherwise the description's first sentence (or the headline).
    public static string Summary(WeatherAlert a)
    {
        string d = (a.Description ?? "").Replace("\r", "");
        string Pick(string marker)
        {
            int i = d.IndexOf(marker, StringComparison.Ordinal);
            if (i < 0) return null;
            int start = i + marker.Length, end = d.IndexOf("\n\n", start, StringComparison.Ordinal);
            string t = Flat(end < 0 ? d[start..] : d[start..end]);
            return t.Length > 0 ? t : null;
        }
        string hazard = Pick("HAZARD..."), todo = Flat(a.Instruction);
        if (hazard != null && todo.Length > 0) hazard += " " + todo;
        string text = Pick("* WHAT...") ?? hazard ?? FirstSentence(Flat(d)) ?? Flat(a.Headline);
        return text.Length > 0 ? char.ToUpperInvariant(text[0]) + text[1..] : text;
    }

    static string Flat(string s) => string.Join(" ", (s ?? "").Split((char[])null, StringSplitOptions.RemoveEmptyEntries));

    static string FirstSentence(string s)
    {
        if (string.IsNullOrEmpty(s)) return null;
        int i = s.IndexOf(". ", StringComparison.Ordinal);
        return i > 0 && i < 240 ? s[..(i + 1)] : s.Length <= 240 ? s : s[..237].TrimEnd() + "…";
    }

    // The NWS page for the city (forecast with the hazards on top), in the browser.
    public static string DetailsUrl(WeatherSetting ws) => !ws.HasLocation ? null : string.Format(CultureInfo.InvariantCulture,
        "https://forecast.weather.gov/MapClick.php?lat={0:F2}&lon={1:F2}", ws.Latitude.Value, ws.Longitude.Value);
}

sealed class AlertService
{
    static readonly HttpClient Http = CreateClient();
    volatile List<WeatherAlert> active = new();
    DateTime nextFetchUtc = DateTime.MinValue;
    volatile bool fetching;
    volatile string lastPlace;

    static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd(WeatherService.UserAgent); // the NWS asks every app to name itself
        c.DefaultRequestHeaders.Accept.ParseAdd("application/geo+json");
        return c;
    }

    public void Force() => nextFetchUtc = DateTime.MinValue;

    // The alerts in effect now: one that runs out drops off even while the service can't be reached.
    public List<WeatherAlert> Active
    {
        get
        {
            DateTime now = DateTime.Now;
            return active.Where(a => a.Until > now).ToList();
        }
    }

    public static string Url(WeatherSetting ws) => "https://api.weather.gov/alerts/active?point=" +
        ws.Latitude.Value.ToString("0.##", CultureInfo.InvariantCulture) + "," + ws.Longitude.Value.ToString("0.##", CultureInfo.InvariantCulture);

    // Every 5 minutes while alerts are on and the city is in the US.
    public void Tick(WeatherSetting ws)
    {
        if (!ws.Enabled || !ws.Alerts || !ws.HasLocation || !Alerts.Covers(ws.Latitude.Value, ws.Longitude.Value))
        {
            if (active.Count > 0) active = new();
            lastPlace = null;
            return;
        }
        string place = ws.Latitude + "," + ws.Longitude;
        if (place != lastPlace) { lastPlace = place; active = new(); nextFetchUtc = DateTime.MinValue; }
        if (fetching || DateTime.UtcNow < nextFetchUtc) return;
        fetching = true;
        nextFetchUtc = DateTime.UtcNow.AddMinutes(5);
        string url = Url(ws);
        Task.Run(async () =>
        {
            try
            {
                List<WeatherAlert> list = Alerts.Parse(await Http.GetStringAsync(url), DateTime.UtcNow);
                if (place == lastPlace) active = list; // not the old city's, if it changed meanwhile
            }
            catch (HttpRequestException ex) when (Alerts.OutOfArea(ex.StatusCode))
            {
                // "out of bounds": a city near the US but not in it (Toronto, Vancouver...). Don't keep asking.
                if (place == lastPlace)
                {
                    Log.Write("weather alerts: this city is outside the National Weather Service's area");
                    nextFetchUtc = DateTime.UtcNow.AddHours(24);
                }
            }
            catch (Exception ex)
            {
                Log.Write("weather alerts: " + ex.Message);
                nextFetchUtc = DateTime.UtcNow.AddMinutes(2);
            }
            finally { fetching = false; }
        });
    }
}
