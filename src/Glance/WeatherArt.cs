// Weather+ (1.2) on the panel: the weather icons (plain vector shapes, no glow), the Forecast view and the
// weather-alert view, with their click areas.
using System.Drawing;
using System.Drawing.Drawing2D;

namespace Glance;

static class WeatherIcon
{
    static readonly Color Sun = Color.FromArgb(255, 255, 200, 80);
    static readonly Color Moon = Color.FromArgb(255, 222, 228, 242);
    static readonly Color Cloud = Color.FromArgb(255, 240, 244, 250);
    static readonly Color Grey = Color.FromArgb(255, 196, 204, 216);
    static readonly Color Storm = Color.FromArgb(255, 160, 168, 184);
    public static readonly Color Rain = Color.FromArgb(255, 120, 180, 255);
    static readonly Color Bolt = Color.FromArgb(255, 255, 205, 80);

    // Draws the icon for a weather code in a size x size box centred on (cx, cy). Designed on a 24-unit grid.
    public static void Draw(Graphics g, int code, bool day, float cx, float cy, float size)
    {
        float u = size / 24f, x0 = cx - size / 2, y0 = cy - size / 2;
        PointF P(float x, float y) => new(x0 + x * u, y0 + y * u);

        switch (code)
        {
            case 0:
                SunOrMoon(g, day, P(12, 12), 5f * u, u, true);
                break;
            case 1:
                SunOrMoon(g, day, P(10.5f, 10), 4.2f * u, u, true);
                CloudShape(g, P(11, 14), 11 * u, Cloud);
                break;
            case 2:
                SunOrMoon(g, day, P(9, 9), 3.6f * u, u, true);
                CloudShape(g, P(6.5f, 10), 15.5f * u, Cloud);
                break;
            case 3:
                CloudShape(g, P(1.5f, 5), 13 * u, Grey);
                CloudShape(g, P(5, 8.5f), 17 * u, Cloud);
                break;
            case 45 or 48:
                using (var pen = new Pen(Color.FromArgb(220, Cloud), 2f * u) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    g.DrawLine(pen, P(4, 8), P(20, 8));
                    g.DrawLine(pen, P(2.5f, 12.5f), P(18, 12.5f));
                    g.DrawLine(pen, P(6, 17), P(21.5f, 17));
                }
                break;
            case >= 51 and <= 57:
                CloudShape(g, P(3, 2.5f), 18 * u, Cloud);
                using (var drop = new SolidBrush(Rain))
                    foreach (PointF d in new[] { P(8, 18.5f), P(12.5f, 20.5f), P(17, 18.5f) }) g.FillEllipse(drop, d.X - 1.2f * u, d.Y - 1.2f * u, 2.4f * u, 2.4f * u);
                break;
            case 66 or 67:
                CloudShape(g, P(3, 2.5f), 18 * u, Cloud);
                Streaks(g, P, u, new[] { 8f, 16f });
                Flakes(g, P, u, new[] { 12f });
                break;
            case >= 61 and <= 65 or >= 80 and <= 82:
                CloudShape(g, P(3, 2.5f), 18 * u, code is 65 or 82 ? Grey : Cloud);
                Streaks(g, P, u, new[] { 8f, 12.5f, 17f });
                break;
            case >= 71 and <= 77 or 85 or 86:
                CloudShape(g, P(3, 2.5f), 18 * u, Cloud);
                Flakes(g, P, u, new[] { 8f, 12.5f, 17f });
                break;
            case >= 95:
                CloudShape(g, P(3, 2.5f), 18 * u, Storm);
                using (var bolt = new SolidBrush(Bolt))
                    g.FillPolygon(bolt, new[] { P(13, 13), P(9, 19), P(12, 19), P(10.5f, 23), P(16, 16.5f), P(13, 16.5f), P(14.5f, 13) });
                break;
            default:
                CloudShape(g, P(3, 6), 18 * u, Grey);
                break;
        }
    }

    static void SunOrMoon(Graphics g, bool day, PointF c, float r, float u, bool rays)
    {
        if (!day)
        {
            using GraphicsPath m = Crescent(c, r * 1.25f);
            using var mb = new SolidBrush(Moon);
            g.FillPath(mb, m);
            return;
        }
        using (var b = new SolidBrush(Sun)) g.FillEllipse(b, c.X - r, c.Y - r, 2 * r, 2 * r);
        if (!rays) return;
        using var pen = new Pen(Sun, 1.7f * u) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        for (int i = 0; i < 8; i++)
        {
            double a = i * Math.PI / 4;
            float c1 = (float)Math.Cos(a), s1 = (float)Math.Sin(a);
            g.DrawLine(pen, c.X + c1 * (r + 2.2f * u), c.Y + s1 * (r + 2.2f * u), c.X + c1 * (r + 4.4f * u), c.Y + s1 * (r + 4.4f * u));
        }
    }

    // A crescent moon: the disc minus an equal disc shifted up and to the right, as one outline (anti-aliased).
    static GraphicsPath Crescent(PointF c, float r)
    {
        float dx = 0.62f * r, dy = -0.42f * r;
        double d = Math.Sqrt(dx * dx + dy * dy), toCut = Math.Atan2(dy, dx);
        double phi = Math.Acos(d / (2 * r));               // equal radii: the meeting points sit ±phi either side
        var pts = new List<PointF>();
        // the outer edge: the long way round, away from the cut
        for (int i = 0; i <= 48; i++)
        {
            double a = toCut + phi + (2 * Math.PI - 2 * phi) * i / 48;
            pts.Add(new PointF(c.X + r * (float)Math.Cos(a), c.Y + r * (float)Math.Sin(a)));
        }
        // the inner edge: the cutting disc's arc inside the moon, back to the start
        double back = toCut + Math.PI;
        for (int i = 0; i <= 32; i++)
        {
            double a = back - phi + 2 * phi * i / 32;
            pts.Add(new PointF(c.X + dx + r * (float)Math.Cos(a), c.Y + dy + r * (float)Math.Sin(a)));
        }
        var p = new GraphicsPath();
        p.AddPolygon(pts.ToArray());
        return p;
    }

    // A cloud whose bounding box starts at topLeft and is w wide (two bumps on a flat, rounded base).
    static void CloudShape(Graphics g, PointF topLeft, float w, Color color)
    {
        float k = w / 18f, l = topLeft.X, t = topLeft.Y;
        using var path = new GraphicsPath(FillMode.Winding);
        path.AddEllipse(l + 1.5f * k, t + 3.5f * k, 9 * k, 9 * k);     // small bump
        path.AddEllipse(l + 5 * k, t, 12 * k, 12 * k);                  // big bump
        using (GraphicsPath b = Art.Rounded(new RectangleF(l, t + 6 * k, 18 * k, 6.5f * k), 3.25f * k)) path.AddPath(b, false);
        using var brush = new SolidBrush(color);
        g.FillPath(brush, path);
    }

    static void Streaks(Graphics g, Func<float, float, PointF> P, float u, float[] xs)
    {
        using var pen = new Pen(Rain, 1.8f * u) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        foreach (float x in xs) g.DrawLine(pen, P(x + 1, 16.5f), P(x - 1, 21.5f));
    }

    static void Flakes(Graphics g, Func<float, float, PointF> P, float u, float[] xs)
    {
        using var b = new SolidBrush(Cloud);
        int i = 0;
        foreach (float x in xs)
        {
            PointF c = P(x, i++ % 2 == 0 ? 18 : 21);
            g.FillEllipse(b, c.X - 1.5f * u, c.Y - 1.5f * u, 3 * u, 3 * u);
        }
    }
}

sealed partial class PanelArt
{
    public static readonly Color WarningColor = Color.FromArgb(255, 255, 120, 110); // the soft red Glance uses for errors
    public static readonly Color WatchColor = Color.FromArgb(255, 255, 190, 90);

    static Color LevelColor(AlertLevel? level) => level switch
    {
        AlertLevel.Warning => WarningColor,
        AlertLevel.Watch => WatchColor,
        AlertLevel.Advisory => Style.Muted,
        _ => Style.Faint,
    };

    // ---- Forecast: the left column is now; the right shows the next 12 hours above five days.
    const float FcLeft = 72, FcDivider = 376, FcRight0 = 404, FcHourLabel = 88, FcHourIcon = 126, FcHourTemp = 152, FcLine = 190,
                FcDayLabel = 206, FcDayIcon = 244, FcDayTemp = 274;

    float FcRight => W - 72 * S;

    Rectangle StatusRect(Graphics g, ForecastData f)
    {
        float w = Art.Measure(g, f.Status ?? "", Style.Text, 17 * S, 3 * S, fmt);
        float top = 44 * S + (Cap(Style.Bold, 24 * S) - Cap(Style.Text, 17 * S)) / 2;
        return Rectangle.FromLTRB((int)(FcRight - Math.Min(w, 560 * S) - 12 * S), (int)(top - 10 * S), (int)Math.Ceiling(FcRight + 12 * S), (int)Math.Ceiling(top + Cap(Style.Text, 17 * S) + 10 * S));
    }

    void DrawForecast(Graphics g, ViewModel vm)
    {
        float s = S;
        ForecastData f = vm.Forecast;
        Art.TextLeft(g, vm.Title, Style.Bold, 24 * s, 7 * s, Style.Accent, FcLeft * s, 44 * s, fmt, true);
        if (!string.IsNullOrEmpty(f.Status))
        {
            FontFamily sf = Style.For(f.Status, false);
            string status = Art.Fit(g, f.Status, sf, 17 * s, 3 * s, 560 * s, fmt);
            Art.TextRight(g, status, sf, 17 * s, 3 * s, LevelColor(f.StatusLevel), FcRight, 44 * s + (Cap(Style.Bold, 24 * s) - Cap(Style.Text, 17 * s)) / 2, fmt);
        }

        // now: icon and temperature, what it's like, then up to four short lines
        WeatherIcon.Draw(g, f.Code, f.Day, (FcLeft + 30) * s, 118 * s, 62 * s);
        float tempCap = Cap(Style.Bold, 78 * s);
        Art.TextLeft(g, f.Temp, Style.Bold, 78 * s, 0, Style.Ink, (FcLeft + 76) * s, 118 * s - tempCap / 2, fmt, true);
        float colW = (FcDivider - 24 - FcLeft) * s;
        Art.TextLeft(g, Art.Fit(g, f.Desc, Style.Text, 25 * s, 0.4f * s, colW, fmt), Style.Text, 25 * s, 0.4f * s, Style.Ink, FcLeft * s, 172 * s, fmt);
        float y = 208 * s;
        foreach (var (text, tone) in f.Facts)
        {
            bool small = tone == FactTone.Faint;
            float px = (small ? 17 : 19.5f) * s, track = (small ? 2 : 0.4f) * s;
            Color c = tone == FactTone.Accent ? Style.Accent : small ? Style.Faint : Style.Muted;
            Art.TextLeft(g, Art.Fit(g, text, Style.Text, px, track, colW, fmt), Style.Text, px, track, c, FcLeft * s, y, fmt);
            y += 27 * s;
        }

        using (var div = new Pen(Color.FromArgb(26, 255, 255, 255), Math.Max(1f, s)))
            g.DrawLine(div, FcDivider * s, 82 * s, FcDivider * s, 296 * s);

        float x0 = FcRight0 * s, width = FcRight - x0;
        // the next 12 hours
        if (f.Hours.Count > 0)
        {
            float cw = width / 12;
            for (int i = 0; i < f.Hours.Count; i++)
            {
                ForecastCell h = f.Hours[i];
                float cx = x0 + cw * (i + 0.5f);
                Art.Text(g, h.Label, Style.Text, 17 * s, 0.6f * s, Style.Faint, cx, FcHourLabel * s, fmt, false);
                WeatherIcon.Draw(g, h.Code, h.Day, cx, FcHourIcon * s, 32 * s);
                Art.Text(g, h.Temp, Style.Text, 21 * s, 0.3f * s, Style.Ink, cx, FcHourTemp * s, fmt, false);
            }
            using var line = new Pen(Color.FromArgb(18, 255, 255, 255), Math.Max(1f, s));
            g.DrawLine(line, x0, FcLine * s, FcRight, FcLine * s);
        }
        // five days: the day, its icon (and the chance of rain when it's likely), high and low
        if (f.Days.Count > 0)
        {
            float cw = width / 5;
            for (int i = 0; i < f.Days.Count; i++)
            {
                ForecastCell d = f.Days[i];
                float cx = x0 + cw * (i + 0.5f);
                Art.Text(g, d.Label, Style.Bold, 17 * s, 2.5f * s, i == 0 ? Style.Muted : Style.Faint, cx, FcDayLabel * s, fmt, false);
                if (d.RainPct >= 30)
                {
                    string pct = d.RainPct + "%";
                    float pw = Art.Measure(g, pct, Style.Text, 17 * s, 0.5f * s, fmt), iw = 34 * s, gap = 6 * s;
                    float left = cx - (iw + gap + pw) / 2;
                    WeatherIcon.Draw(g, d.Code, true, left + iw / 2, FcDayIcon * s, iw);
                    Art.TextLeft(g, pct, Style.Text, 17 * s, 0.5f * s, WeatherIcon.Rain, left + iw + gap, FcDayIcon * s - Cap(Style.Text, 17 * s) / 2, fmt);
                }
                else WeatherIcon.Draw(g, d.Code, true, cx, FcDayIcon * s, 34 * s);
                string hi = d.Temp, lo = "  " + d.Low;
                float hw = Art.Measure(g, hi, Style.Text, 21 * s, 0.3f * s, fmt), lw = Art.Measure(g, lo, Style.Text, 21 * s, 0.3f * s, fmt);
                float tl = cx - (hw + lw) / 2;
                Art.TextLeft(g, hi, Style.Text, 21 * s, 0.3f * s, Style.Ink, tl, FcDayTemp * s, fmt);
                Art.TextLeft(g, lo, Style.Text, 21 * s, 0.3f * s, Style.Faint, tl + hw, FcDayTemp * s, fmt);
            }
        }
    }

    // ---- Alert: the level, the event, when, what's happening (two lines), then GOT IT (while it takes over) and DETAILS.
    List<(HitKind Kind, Rectangle Rect, string Label)> AlertButtons(Graphics g, ViewModel vm)
    {
        var parts = new List<(HitKind, string)>();
        if (vm.Claim) parts.Add((HitKind.AlertGotIt, "GOT IT"));
        parts.Add((HitKind.AlertDetails, "DETAILS"));
        float h = 38 * S, gap = 14 * S, y = 254 * S;
        var widths = parts.Select(p => Art.Measure(g, p.Item2, Style.Bold, 17 * S, 2.5f * S, fmt) + 44 * S).ToList();
        float x = W / 2f - (widths.Sum() + gap * (parts.Count - 1)) / 2;
        var list = new List<(HitKind, Rectangle, string)>();
        for (int i = 0; i < parts.Count; i++)
        {
            list.Add((parts[i].Item1, Rectangle.FromLTRB((int)x, (int)y, (int)Math.Ceiling(x + widths[i]), (int)Math.Ceiling(y + h)), parts[i].Item2));
            x += widths[i] + gap;
        }
        return list;
    }

    void DrawAlert(Graphics g, ViewModel vm)
    {
        float s = S, cx = W / 2f;
        Art.Text(g, vm.Title, Style.Bold, 26 * s, 8.5f * s, LevelColor(vm.Level), cx, 40 * s, fmt, true);
        FontFamily ef = Style.For(vm.Detail, true);
        Art.Text(g, Art.Fit(g, vm.Detail, ef, 50 * s, 0.5f * s, W - 180 * s, fmt), ef, 50 * s, 0.5f * s, Style.Ink, cx, 82 * s, fmt, true);
        FontFamily wf = Style.For(vm.Footer, false);
        Art.Text(g, Art.Fit(g, vm.Footer, wf, 22 * s, 0.5f * s, W - 200 * s, fmt), wf, 22 * s, 0.5f * s, Style.Muted, cx, 148 * s, fmt, false);
        FontFamily nf = Style.For(vm.Note ?? "", false);
        List<string> lines = Wrap(g, vm.Note, nf, 20.5f * s, 0.3f * s, W - 240 * s, 2);
        for (int i = 0; i < lines.Count; i++)
            Art.Text(g, lines[i], nf, 20.5f * s, 0.3f * s, Style.Muted, cx, (190 + 29 * i) * s, fmt, false);
        foreach (var (kind, rect, label) in AlertButtons(g, vm)) DrawPill(g, rect, label, kind == HitKind.AlertGotIt);
    }

    // Splits text into at most maxLines lines that fit; the last one ends in "…" when there's more.
    List<string> Wrap(Graphics g, string text, FontFamily family, float px, float tracking, float maxWidth, int maxLines)
    {
        var lines = new List<string>();
        if (string.IsNullOrWhiteSpace(text)) return lines;
        string[] words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        int i = 0;
        while (i < words.Length && lines.Count < maxLines)
        {
            if (lines.Count == maxLines - 1)
            {
                lines.Add(Art.Fit(g, string.Join(" ", words.Skip(i)), family, px, tracking, maxWidth, fmt));
                break;
            }
            string line = words[i++];
            while (i < words.Length && Art.Measure(g, line + " " + words[i], family, px, tracking, fmt) <= maxWidth) line += " " + words[i++];
            lines.Add(Art.Fit(g, line, family, px, tracking, maxWidth, fmt));
        }
        return lines;
    }

    void WeatherHits(Graphics g, ViewModel vm, List<Hit> list)
    {
        float s = S;
        if (vm.Kind == ViewKind.Forecast && vm.Forecast != null)
        {
            if (vm.Forecast.StatusLevel != null) list.Add(new Hit(HitKind.AlertOpen, StatusRect(g, vm.Forecast)));
            list.Add(new Hit(HitKind.Forecast, Rectangle.FromLTRB((int)((FcLeft - 10) * s), (int)(78 * s), (int)Math.Ceiling(FcRight + 10 * s), (int)Math.Ceiling(300 * s))));
        }
        else if (vm.Kind == ViewKind.Alert)
        {
            foreach (var (kind, rect, _) in AlertButtons(g, vm)) list.Add(new Hit(kind, rect));
            list.Add(new Hit(HitKind.AlertDetails, TextBounds(g, vm.Detail ?? "", Style.Bold, 50 * s, 0.5f * s, W / 2f, 82 * s, W - 180 * s)));
        }
    }
}
