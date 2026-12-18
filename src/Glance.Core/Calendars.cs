// Calendars without Spark (1.1): iCloud over CalDAV and calendar links (ICS / webcal). This is the
// platform-neutral half: iCalendar text into agenda items (repeating events expanded, cancelled ones dropped)
// and reading CalDAV's XML replies. The Windows half (HTTP, Credential Manager, the cache) is in Glance\Calendars.cs.
using System.Drawing;
using System.Globalization;
using System.Xml.Linq;
using Ical.Net.CalendarComponents;
using Ical.Net.DataTypes;
using IcsCalendar = Ical.Net.Calendar;

namespace Glance;

// A calendar link: Google's "secret address in iCal format", an Outlook published calendar, a team schedule…
sealed class CalendarFeed
{
    public string Name { get; set; } = "";
    public string Url { get; set; } = "";
    public string Color { get; set; } = "";   // "#RRGGBB"; blank: the calendar's own colour, otherwise blue
    public bool Enabled { get; set; } = true;
}

// One calendar of the iCloud account (listed in icloud-calendars.json so Settings can show them).
sealed class CalendarInfo
{
    public string Id { get; set; } = "";      // its address on the server
    public string Name { get; set; } = "";
    public string Color { get; set; } = "";   // "#RRGGBB"
    public string Tag { get; set; } = "";     // changes whenever anything in the calendar does (ctag)
}

static class Ics
{
    static readonly Color Blue = Color.FromArgb(255, 61, 139, 255);

    // https for webcal:// links, trimmed; null when it isn't a web address at all.
    public static string NormalizeUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        url = url.Trim();
        if (url.StartsWith("webcals://", StringComparison.OrdinalIgnoreCase)) url = "https://" + url[10..];
        else if (url.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase)) url = "https://" + url[9..];
        return Uri.TryCreate(url, UriKind.Absolute, out Uri u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp) ? u.AbsoluteUri : null;
    }

    public static IcsCalendar Load(string ics) => string.IsNullOrWhiteSpace(ics) ? null : IcsCalendar.Load(ics);

    // The name a calendar gives itself (X-WR-CALNAME), or null.
    public static string Name(IcsCalendar cal) => Prop(cal, "X-WR-CALNAME", "NAME");

    // The colour a calendar gives itself: Apple's X-APPLE-CALENDAR-COLOR (#RRGGBBAA) or RFC 7986 COLOR (a CSS name).
    public static Color? CalendarColor(IcsCalendar cal) => ParseColor(Prop(cal, "X-APPLE-CALENDAR-COLOR", "COLOR"));

    public static Color? ParseColor(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim();
        if (s.StartsWith('#') || (s.Length >= 6 && s.All(Uri.IsHexDigit)))
        {
            string hex = s.TrimStart('#');
            if (hex.Length >= 6 && int.TryParse(hex[..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int rgb))
                return Color.FromArgb(255, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255);
            return null;
        }
        Color named = Color.FromName(s);
        return named.IsKnownColor ? Color.FromArgb(255, named.R, named.G, named.B) : null;
    }

    public static string Hex(Color c) => "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");

    static string Prop(IcsCalendar cal, params string[] names)
    {
        if (cal == null) return null;
        foreach (string n in names)
        {
            var p = cal.Properties.FirstOrDefault(x => string.Equals(x.Name, n, StringComparison.OrdinalIgnoreCase));
            if (p?.Value is string v && !string.IsNullOrWhiteSpace(v)) return v.Trim();
        }
        return null;
    }

    // Every event overlapping [from, to) (local times), repeating ones expanded.
    // color: the colour to draw (null: the calendar's own, else blue). idPrefix keeps ids apart across calendars.
    public static List<AgendaItem> Events(string ics, DateTime from, DateTime to, string group, Color? color, string idPrefix) =>
        Events(Load(ics), from, to, group, color, idPrefix);

    public static List<AgendaItem> Events(IcsCalendar cal, DateTime from, DateTime to, string group, Color? color, string idPrefix)
    {
        var list = new List<AgendaItem>();
        if (cal == null) return list;
        Color draw = color ?? CalendarColor(cal) ?? Blue;
        DateTime fromUtc = from.ToUniversalTime(), toUtc = to.ToUniversalTime();
        // start well before the window: an event that began earlier (a trip, a multi-day one) can still run into it
        var start = new CalDateTime(DateTime.SpecifyKind(fromUtc.AddDays(-40), DateTimeKind.Utc), "UTC", true);
        int guard = 0;
        foreach (Occurrence o in cal.GetOccurrences(start, null))
        {
            if (++guard > 20000) break; // a broken repeat rule can't spin forever
            CalDateTime s = o.Period?.StartTime;
            if (s == null) continue;
            if (s.HasTime ? Utc(s) >= toUtc.AddDays(1) : s.Date.ToDateTime(TimeOnly.MinValue) >= to.Date.AddDays(1)) break; // occurrences come in order
            if (o.Source is not CalendarEvent ev) continue;
            if (string.Equals(ev.Status, "CANCELLED", StringComparison.OrdinalIgnoreCase)) continue;

            bool allDay = !s.HasTime;
            DateTime startL = allDay ? DateTime.SpecifyKind(s.Date.ToDateTime(TimeOnly.MinValue), DateTimeKind.Local) : Local(s);
            CalDateTime e = o.Period.EffectiveEndTime;
            DateTime endL = e == null ? startL : !e.HasTime ? DateTime.SpecifyKind(e.Date.ToDateTime(TimeOnly.MinValue), DateTimeKind.Local) : Local(e);
            if (endL <= startL) endL = allDay ? startL.Date.AddDays(1) : startL;
            bool overlaps = endL > startL ? endL > from && startL < to : startL >= from && startL < to;
            if (!overlaps) continue;
            list.Add(new AgendaItem
            {
                Source = AgendaSource.Calendar,
                Id = idPrefix + (ev.Uid ?? "") + "@" + startL.ToString("yyyyMMddTHHmm", CultureInfo.InvariantCulture),
                Title = Agenda.Clean(string.IsNullOrWhiteSpace(ev.Summary) ? "(no title)" : ev.Summary),
                Where = Agenda.Clean(ev.Location ?? ""),
                Notes = (ev.Description ?? "").Trim(),
                Group = group ?? "",
                Start = startL,
                End = endL,
                AllDay = allDay,
                HasTime = !allDay,
                Color = draw,
            });
        }
        return list;
    }

    static DateTime Utc(CalDateTime c) => c.IsFloating ? DateTime.SpecifyKind(c.Value, DateTimeKind.Local).ToUniversalTime() : DateTime.SpecifyKind(c.AsUtc, DateTimeKind.Utc);
    static DateTime Local(CalDateTime c) => c.IsFloating ? DateTime.SpecifyKind(c.Value, DateTimeKind.Local) : DateTime.SpecifyKind(c.AsUtc, DateTimeKind.Utc).ToLocalTime();
}

// CalDAV (RFC 4791) as iCloud speaks it: the requests' bodies and reading the multistatus replies.
static class CalDav
{
    public static readonly XNamespace D = "DAV:", C = "urn:ietf:params:xml:ns:caldav", A = "http://apple.com/ns/ical/", CS = "http://calendarserver.org/ns/";

    public const string PrincipalQuery = "<?xml version=\"1.0\" encoding=\"utf-8\"?><d:propfind xmlns:d=\"DAV:\"><d:prop><d:current-user-principal/></d:prop></d:propfind>";
    public const string HomeQuery = "<?xml version=\"1.0\" encoding=\"utf-8\"?><d:propfind xmlns:d=\"DAV:\" xmlns:c=\"urn:ietf:params:xml:ns:caldav\"><d:prop><c:calendar-home-set/></d:prop></d:propfind>";
    public const string ListQuery = "<?xml version=\"1.0\" encoding=\"utf-8\"?><d:propfind xmlns:d=\"DAV:\" xmlns:c=\"urn:ietf:params:xml:ns:caldav\" xmlns:a=\"http://apple.com/ns/ical/\" xmlns:cs=\"http://calendarserver.org/ns/\">" +
        "<d:prop><d:displayname/><d:resourcetype/><c:supported-calendar-component-set/><a:calendar-color/><cs:getctag/></d:prop></d:propfind>";

    public static string EventsQuery(DateTime fromUtc, DateTime toUtc) =>
        "<?xml version=\"1.0\" encoding=\"utf-8\"?><c:calendar-query xmlns:d=\"DAV:\" xmlns:c=\"urn:ietf:params:xml:ns:caldav\">" +
        "<d:prop><c:calendar-data/></d:prop><c:filter><c:comp-filter name=\"VCALENDAR\"><c:comp-filter name=\"VEVENT\">" +
        "<c:time-range start=\"" + Stamp(fromUtc) + "\" end=\"" + Stamp(toUtc) + "\"/></c:comp-filter></c:comp-filter></c:filter></c:calendar-query>";

    static string Stamp(DateTime utc) => utc.ToUniversalTime().ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);

    // The first href inside the named property (current-user-principal, calendar-home-set), or null.
    public static string Href(string xml, XName property)
    {
        XDocument doc = XDocument.Parse(xml);
        XElement prop = Ok(doc).SelectMany(p => p.Descendants(property)).FirstOrDefault();
        return prop?.Descendants(D + "href").FirstOrDefault()?.Value.Trim();
    }

    // The event calendars in the calendar home (not the inbox, outbox, tasks-only lists or subscriptions' notifications).
    public static List<CalendarInfo> Calendars(string xml)
    {
        var list = new List<CalendarInfo>();
        XDocument doc = XDocument.Parse(xml);
        foreach (XElement response in doc.Descendants(D + "response"))
        {
            string href = response.Element(D + "href")?.Value.Trim();
            XElement[] props = response.Elements(D + "propstat").Where(IsOk).Select(p => p.Element(D + "prop")).Where(p => p != null).ToArray();
            if (href == null || props.Length == 0) continue;
            XElement type = props.Select(p => p.Element(D + "resourcetype")).FirstOrDefault(t => t != null);
            if (type?.Element(C + "calendar") == null) continue;
            XElement comps = props.Select(p => p.Element(C + "supported-calendar-component-set")).FirstOrDefault(t => t != null);
            if (comps != null && comps.Elements(C + "comp").Any() &&
                !comps.Elements(C + "comp").Any(c => string.Equals((string)c.Attribute("name"), "VEVENT", StringComparison.OrdinalIgnoreCase))) continue;
            string name = props.Select(p => p.Element(D + "displayname")?.Value).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? "Calendar";
            string color = props.Select(p => p.Element(A + "calendar-color")?.Value).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
            Color? c = Ics.ParseColor(color);
            list.Add(new CalendarInfo
            {
                Id = href,
                Name = name.Trim(),
                Color = c is Color cc ? Ics.Hex(cc) : "",
                Tag = props.Select(p => p.Element(CS + "getctag")?.Value).FirstOrDefault(v => v != null)?.Trim() ?? "",
            });
        }
        return list;
    }

    // The iCalendar text of every event in a calendar-query reply.
    public static List<string> CalendarData(string xml)
    {
        XDocument doc = XDocument.Parse(xml);
        return Ok(doc).SelectMany(p => p.Descendants(C + "calendar-data")).Select(e => e.Value).Where(v => !string.IsNullOrWhiteSpace(v)).ToList();
    }

    static IEnumerable<XElement> Ok(XDocument doc) => doc.Descendants(D + "propstat").Where(IsOk);

    static bool IsOk(XElement propstat)
    {
        string status = propstat.Element(D + "status")?.Value;
        return status == null || status.Contains(" 200", StringComparison.Ordinal);
    }
}
