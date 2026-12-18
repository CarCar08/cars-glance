// 1.1 calendars without Spark, the Windows half: iCloud over CalDAV (Apple ID + an app-specific password kept
// in Credential Manager) and calendar links (ICS / webcal), fetched in the background with a saved copy on disk.
using System.Drawing;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace Glance;

sealed class FeedService
{
    static string CacheFile => Path.Combine(Paths.DataDir, "calendars-cache.json");
    public static string ICloudListFile => Path.Combine(Paths.DataDir, "icloud-calendars.json");
    static readonly HttpClient Web = CreateClient(true);

    volatile List<AgendaItem> items = new();
    volatile string status;
    volatile bool busy, on, icloudConnected;
    DateTime nextUtc, lastDay;
    readonly Dictionary<string, (DateTime Utc, DateTime Day, List<AgendaItem> Items)> feeds = new(); // link -> last good copy
    readonly ICloud icloud = new();
    readonly HashSet<string> logged = new();

    public List<AgendaItem> Items => items;
    public string Status => status;
    public bool On => on;                        // iCloud is connected or a link is on
    public bool ICloudConnected => icloudConnected;

    public FeedService()
    {
        icloudConnected = Credentials.Read(ICloud.Target) != null;
        LoadCache();
    }

    public static HttpClient CreateClient(bool follow)
    {
        var c = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = follow, AutomaticDecompression = DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(20) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd(WeatherService.UserAgent);
        return c;
    }

    /// <summary>Fetch on the next tick (after Connect, or a change in Settings).</summary>
    public void Soon() => nextUtc = DateTime.MinValue;

    // Every 5 minutes (iCloud only downloads calendars that changed), links every 15, everything at midnight.
    public void Tick(AgendaSetting s, bool force)
    {
        bool anyLink = s.Feeds.Any(f => f.Enabled);
        on = s.Enabled && (anyLink || (s.ICloud && icloudConnected));
        if (!s.Enabled || (!anyLink && !s.ICloud)) { items = new List<AgendaItem>(); status = null; return; }
        DateTime now = DateTime.UtcNow;
        bool newDay = DateTime.Now.Date != lastDay;
        if (busy || (!force && !newDay && now < nextUtc)) return;
        busy = true;
        lastDay = DateTime.Now.Date;
        nextUtc = now.AddMinutes(5);
        bool useICloud = s.ICloud;
        var hidden = new HashSet<string>(s.HiddenCalendars, StringComparer.Ordinal);
        List<CalendarFeed> links = s.Feeds.Where(f => f.Enabled).Select(f => new CalendarFeed { Name = f.Name, Url = f.Url, Color = f.Color }).ToList();
        Task.Run(async () =>
        {
            try { await Fetch(useICloud, hidden, links, force || newDay); }
            catch (Exception ex) { Once("calendars", ex.Message); }
            finally { busy = false; }
        });
    }

    async Task Fetch(bool useICloud, HashSet<string> hidden, List<CalendarFeed> links, bool all)
    {
        DateTime today = DateTime.Now.Date, from = today.AddDays(-1), to = today.AddDays(2);
        var result = new List<AgendaItem>();
        var problems = new List<string>();

        if (useICloud)
        {
            var (user, pass) = Credentials.ReadWithUser(ICloud.Target);
            icloudConnected = pass != null;
            if (pass != null)
            {
                try { result.AddRange(await icloud.Fetch(user, pass, from, to, hidden, all)); }
                catch (UnauthorizedAccessException)
                {
                    problems.Add("iCloud refused the password: reconnect it");
                    result.AddRange(icloud.Last(hidden));
                    nextUtc = DateTime.UtcNow.AddMinutes(30);
                }
                catch (Exception ex)
                {
                    problems.Add("iCloud unavailable");
                    result.AddRange(icloud.Last(hidden));
                    Once("icloud", ex.Message);
                    nextUtc = DateTime.UtcNow.AddMinutes(2);
                }
            }
        }

        foreach (CalendarFeed f in links)
        {
            string url = Ics.NormalizeUrl(f.Url);
            if (url == null) continue;
            feeds.TryGetValue(url, out var known);
            bool due = all || known.Items == null || known.Day != today || (DateTime.UtcNow - known.Utc).TotalMinutes >= 15;
            if (due)
            {
                try
                {
                    string ics = await Download(url);
                    known = (DateTime.UtcNow, today, Ics.Events(ics, from, to, f.Name, Ics.ParseColor(f.Color), "ics:" + Short(url) + ":"));
                    feeds[url] = known;
                }
                catch (Exception ex)
                {
                    problems.Add((string.IsNullOrWhiteSpace(f.Name) ? "A calendar link" : f.Name) + " unavailable");
                    Once("link " + Short(url), ex.Message);
                }
            }
            if (known.Items != null) result.AddRange(known.Items);
        }
        foreach (string gone in feeds.Keys.Where(k => !links.Any(l => Ics.NormalizeUrl(l.Url) == k)).ToList()) feeds.Remove(gone);

        items = result;
        status = problems.Count == 0 ? null : problems.Count == 1 ? problems[0] : "Some calendars unavailable";
        SaveCache(result);
    }

    public static async Task<string> Download(string url)
    {
        using HttpResponseMessage res = await Web.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
        res.EnsureSuccessStatusCode();
        if (res.Content.Headers.ContentLength > 30_000_000) throw new InvalidDataException("calendar too large");
        string text = await res.Content.ReadAsStringAsync();
        if (!text.Contains("BEGIN:VCALENDAR", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("not a calendar (no BEGIN:VCALENDAR)");
        return text;
    }

    // A short, stable tag for a link (its ids and log lines never carry the address, which can be secret).
    static string Short(string url)
    {
        uint h = 2166136261;
        foreach (char ch in url) h = (h ^ ch) * 16777619;
        return h.ToString("x8", CultureInfo.InvariantCulture);
    }

    void Once(string key, string message)
    {
        lock (logged) { if (!logged.Add(key)) return; }
        Log.Write(key + ": " + message);
    }

    // ---- the saved copy (so the agenda, Next up and reminders work right after a restart, offline too)

    sealed record Cached(string Id, string Title, string Where, string Notes, string Group, DateTime Start, DateTime End, bool AllDay, string Color);

    void SaveCache(List<AgendaItem> list)
    {
        try
        {
            var rows = list.Select(i => new Cached(i.Id, i.Title, i.Where, i.Notes, i.Group, i.Start, i.End, i.AllDay, i.Color is Color c ? Ics.Hex(c) : "")).ToList();
            File.WriteAllText(CacheFile, JsonSerializer.Serialize(rows));
        }
        catch { }
    }

    void LoadCache()
    {
        try
        {
            if (!File.Exists(CacheFile)) return;
            DateTime from = DateTime.Now.Date.AddDays(-1);
            var rows = JsonSerializer.Deserialize<List<Cached>>(File.ReadAllText(CacheFile)) ?? new();
            items = rows.Where(r => r.End > from).Select(r => new AgendaItem
            {
                Source = AgendaSource.Calendar, Id = r.Id ?? "", Title = r.Title ?? "", Where = r.Where ?? "", Notes = r.Notes ?? "", Group = r.Group ?? "",
                Start = DateTime.SpecifyKind(r.Start, DateTimeKind.Local), End = DateTime.SpecifyKind(r.End, DateTimeKind.Local),
                AllDay = r.AllDay, HasTime = !r.AllDay, Color = Ics.ParseColor(r.Color),
            }).ToList();
        }
        catch { }
    }
}

// ------------------------------------------------------------------ iCloud (CalDAV)

sealed class ICloud
{
    public const string Target = "CarsGlance:iCloud";
    const string Root = "https://caldav.icloud.com/";
    static readonly HttpClient Http = FeedService.CreateClient(false); // redirects by hand: .NET drops the sign-in on a redirect

    Uri home;
    string homeUser;
    DateTime homeUtc;
    readonly Dictionary<string, (string Tag, DateTime Day, List<AgendaItem> Items)> calendars = new();

    public List<AgendaItem> Last(ICollection<string> hidden) =>
        calendars.Where(kv => !hidden.Contains(kv.Key)).SelectMany(kv => kv.Value.Items).ToList();

    public async Task<List<AgendaItem>> Fetch(string user, string pass, DateTime from, DateTime to, ICollection<string> hidden, bool all)
    {
        if (home == null || homeUser != user || (DateTime.UtcNow - homeUtc).TotalHours >= 24)
        {
            home = await Discover(user, pass);
            homeUser = user;
            homeUtc = DateTime.UtcNow;
            calendars.Clear();
        }
        var (listXml, at) = await Send("PROPFIND", home, user, pass, CalDav.ListQuery, "1");
        List<CalendarInfo> found = CalDav.Calendars(listXml);
        foreach (CalendarInfo c in found) c.Id = new Uri(at, c.Id).AbsoluteUri;
        SaveList(found);

        DateTime today = DateTime.Now.Date;
        var result = new List<AgendaItem>();
        foreach (CalendarInfo c in found)
        {
            if (hidden.Contains(c.Id)) continue;
            if (!all && c.Tag.Length > 0 && calendars.TryGetValue(c.Id, out var known) && known.Tag == c.Tag && known.Day == today)
            {
                result.AddRange(known.Items);
                continue;
            }
            var (xml, _) = await Send("REPORT", new Uri(c.Id), user, pass, CalDav.EventsQuery(from.ToUniversalTime(), to.ToUniversalTime()), "1");
            var events = new List<AgendaItem>();
            foreach (string ics in CalDav.CalendarData(xml))
            {
                try { events.AddRange(Ics.Events(ics, from, to, c.Name, Ics.ParseColor(c.Color), "icloud:")); }
                catch { } // one unreadable event doesn't hide the rest
            }
            calendars[c.Id] = (c.Tag, today, events);
            result.AddRange(events);
        }
        foreach (string gone in calendars.Keys.Where(k => !found.Any(c => c.Id == k)).ToList()) calendars.Remove(gone);
        return result;
    }

    // Who you are (the principal), then where your calendars live (the calendar home).
    public static async Task<Uri> Discover(string user, string pass)
    {
        var (xml, at) = await Send("PROPFIND", new Uri(Root), user, pass, CalDav.PrincipalQuery, "0");
        string principal = CalDav.Href(xml, CalDav.D + "current-user-principal") ?? throw new InvalidDataException("iCloud didn't say who you are");
        var (homeXml, at2) = await Send("PROPFIND", new Uri(at, principal), user, pass, CalDav.HomeQuery, "0");
        string home = CalDav.Href(homeXml, CalDav.C + "calendar-home-set") ?? throw new InvalidDataException("iCloud didn't say where your calendars are");
        return new Uri(at2, home);
    }

    // Connect (from the Connect iCloud window): checks the password and lists the calendars.
    public static async Task<List<CalendarInfo>> Check(string user, string pass)
    {
        Uri home = await Discover(user, pass);
        var (xml, at) = await Send("PROPFIND", home, user, pass, CalDav.ListQuery, "1");
        List<CalendarInfo> found = CalDav.Calendars(xml);
        foreach (CalendarInfo c in found) c.Id = new Uri(at, c.Id).AbsoluteUri;
        SaveList(found);
        return found;
    }

    static async Task<(string Body, Uri At)> Send(string method, Uri url, string user, string pass, string body, string depth)
    {
        string auth = Convert.ToBase64String(Encoding.UTF8.GetBytes(user + ":" + pass));
        for (int hop = 0; hop < 5; hop++)
        {
            using var req = new HttpRequestMessage(new HttpMethod(method), url)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/xml"),
            };
            req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Basic", auth);
            req.Headers.Add("Depth", depth);
            using HttpResponseMessage res = await Http.SendAsync(req);
            int code = (int)res.StatusCode;
            if (code is 301 or 302 or 307 or 308 && res.Headers.Location != null)
            {
                url = res.Headers.Location.IsAbsoluteUri ? res.Headers.Location : new Uri(url, res.Headers.Location);
                continue;
            }
            if (res.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) throw new UnauthorizedAccessException("iCloud refused the sign-in");
            if (code != 207 && !res.IsSuccessStatusCode) throw new HttpRequestException("iCloud answered " + code, null, res.StatusCode);
            return (await res.Content.ReadAsStringAsync(), url);
        }
        throw new HttpRequestException("iCloud redirected too many times");
    }

    // Settings lists these (names and colours only) so you can turn calendars off.
    static void SaveList(List<CalendarInfo> list)
    {
        try
        {
            string json = JsonSerializer.Serialize(list.Select(c => new CalendarInfo { Id = c.Id, Name = c.Name, Color = c.Color }).ToList(), new JsonSerializerOptions { WriteIndented = true });
            if (File.Exists(FeedService.ICloudListFile) && File.ReadAllText(FeedService.ICloudListFile) == json) return;
            File.WriteAllText(FeedService.ICloudListFile, json);
        }
        catch { }
    }
}
