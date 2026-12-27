// Markets and Coinbase (1.4) on the panel: price rows with a 24-hour line (a day-range bar for stocks), and the
// portfolio's total beside its biggest holdings.
using System.Drawing;
using System.Drawing.Drawing2D;

namespace Glance;

sealed partial class PanelArt
{
    static readonly Color Up = Color.FromArgb(255, 84, 212, 144), Down = Color.FromArgb(255, 255, 118, 118);
    const float MkTop = 80, MkBottom = 296, MkPitch = 54;
    const float PfLeft = 266, PfDivider = 504, PfRowX = 540, PfValueRight = 922, PfShareRight = 1040;

    static Color TrendColor(int trend) => trend > 0 ? Up : trend < 0 ? Down : Style.Muted;

    // Where each price row sits: one wide column up to four, two columns after (the same for drawing and clicking).
    List<RectangleF> MarketRects(int count)
    {
        var list = new List<RectangleF>();
        float s = S;
        bool two = count > 4;
        int per = two ? (count + 1) / 2 : count;
        float pitch = two ? MkPitch : Math.Min(66, (MkBottom - MkTop) / Math.Max(1, per)); // fewer prices, more room
        float top = (MkTop + MkBottom) / 2 - per * pitch / 2;
        for (int i = 0; i < count; i++)
        {
            float x = !two ? 110 : i < per ? 68 : 582, width = !two ? 900 : 470;
            list.Add(new RectangleF(x * s, (top + (two ? i % per : i) * pitch) * s, width * s, pitch * s));
        }
        return list;
    }

    void DrawMarkets(Graphics g, ViewModel vm)
    {
        float s = S, cx = W / 2f;
        Art.Text(g, vm.Title, Style.Bold, 26 * s, 8.5f * s, Style.Accent, cx, 40 * s, fmt, true);
        if (vm.Market.Any(m => m.Spark != null)) Art.TextRight(g, "24 H", Style.Text, 18 * s, 3.5f * s, Style.Muted, W - 74 * s, 45 * s, fmt);
        if (vm.Detail != null) Art.Text(g, vm.Detail, Style.Text, 24 * s, 0.5f * s, Style.Muted, cx, 170 * s, fmt, false);

        List<RectangleF> rects = MarketRects(vm.Market.Count);
        bool two = vm.Market.Count > 4;
        for (int i = 0; i < rects.Count; i++)
        {
            MarketRow m = vm.Market[i];
            RectangleF r = rects[i];
            float cy = r.Y + r.Height / 2;
            void Left(string t, FontFamily f, float px, Color c, float x) => Art.TextLeft(g, t, f, px * s, 0.8f * s, c, x, cy - Cap(f, px * s) / 2, fmt);
            void Right(string t, FontFamily f, float px, Color c, float x) => Art.TextRight(g, t, f, px * s, 0.8f * s, c, x, cy - Cap(f, px * s) / 2, fmt);

            float size = two ? 28 : 30, room = (two ? 106 : 240) * s, wide = Art.Measure(g, m.Symbol, Style.Bold, size * s, 0.8f * s, fmt);
            if (wide > room) { size *= room / wide; wide = room; } // a long symbol gets smaller, not wider
            Left(m.Symbol, Style.Bold, size, Style.Ink, r.X + 8 * s);
            float nameAt = Math.Max(r.X + 158 * s, r.X + 8 * s + wide + 18 * s);
            var graph = two ? new RectangleF(r.X + 122 * s, cy - 14 * s, 108 * s, 28 * s) : new RectangleF(r.X + 392 * s, cy - 15 * s, 210 * s, 30 * s);
            if (!two && m.Name.Length > 0)
                Left(Art.Fit(g, m.Name, Style.Text, 21 * s, 0.8f * s, graph.X - nameAt - 16 * s, fmt), Style.Text, 21, Style.Muted, nameAt);
            else if (two && m.Price == "—" && m.Name.Length > 0) Left(m.Name, Style.Text, 17, Style.Faint, graph.X);

            if (m.Spark != null) DrawSpark(g, graph, m.Spark, TrendColor(m.Trend));
            else if (m.Range >= 0) DrawRange(g, graph, m.Range);
            Right(m.Price, Style.Bold, two ? 25 : 30, Style.Ink, two ? r.X + 362 * s : r.X + 776 * s);
            Right(m.Change, Style.Bold, two ? 20 : 23, TrendColor(m.Trend), r.Right - 4 * s);
        }
        if (!string.IsNullOrEmpty(vm.Footer))
            Art.Text(g, Art.Fit(g, vm.Footer, Style.Text, 16 * s, 2 * s, W - 160 * s, fmt), Style.Text, 16 * s, 2 * s, Style.Faint, cx, 303 * s, fmt, false);
    }

    void DrawSpark(Graphics g, RectangleF r, float[] values, Color color)
    {
        var points = new PointF[values.Length];
        for (int i = 0; i < values.Length; i++)
            points[i] = new PointF(r.X + r.Width * i / (values.Length - 1), r.Bottom - r.Height * values[i]);
        using var pen = new Pen(color, 2.4f * S) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLines(pen, points);
    }

    // A stock's day: low on the left, high on the right, the dot is now.
    void DrawRange(Graphics g, RectangleF r, float at)
    {
        float s = S, cy = r.Y + r.Height / 2;
        var track = new RectangleF(r.X, cy - 3 * s, r.Width, 6 * s);
        using (GraphicsPath p = Art.Rounded(track, 3 * s))
        using (var b = new SolidBrush(Color.FromArgb(52, 255, 255, 255))) g.FillPath(b, p);
        using var dot = new SolidBrush(Style.Ink);
        g.FillEllipse(dot, track.X + (track.Width - 12 * s) * at, cy - 6 * s, 12 * s, 12 * s);
    }

    Rectangle PortfolioLinkRect => Rectangle.FromLTRB((int)(60 * S), (int)(80 * S), (int)((PfDivider - 16) * S), (int)(290 * S));

    void DrawPortfolio(Graphics g, ViewModel vm)
    {
        float s = S, cx = W / 2f;
        if (vm.Holdings == null) // still fetching, or why it can't
        {
            Art.Text(g, vm.Title, Style.Bold, 26 * s, 8.5f * s, Style.Accent, cx, 40 * s, fmt, true);
            Art.Text(g, Art.Fit(g, vm.Detail, Style.Text, 24 * s, 0.5f * s, W - 120 * s, fmt), Style.Text, 24 * s, 0.5f * s, Style.Muted, cx, 170 * s, fmt, false);
            return;
        }
        float left = PfLeft * s;
        Art.Text(g, vm.Title, Style.Bold, 26 * s, 8.5f * s, Style.Accent, left, 100 * s, fmt, true);
        float px = 76 * s, wide = Art.Measure(g, vm.Big, Style.Bold, px, 1.5f * s, fmt), room = 420 * s;
        if (wide > room) px *= room / wide;
        Art.Text(g, vm.Big, Style.Bold, px, 1.5f * s, Style.Ink, left, 148 * s + (Cap(Style.Bold, 76 * s) - Cap(Style.Bold, px)) / 2, fmt, false);
        if (!string.IsNullOrEmpty(vm.Footer))
            Art.Text(g, Art.Fit(g, vm.Footer, Style.Bold, 22 * s, 1.5f * s, 440 * s, fmt), Style.Bold, 22 * s, 1.5f * s, TrendColor(vm.Trend), left, 230 * s, fmt, false);
        if (!string.IsNullOrEmpty(vm.Note))
            Art.Text(g, vm.Note, Style.Text, 15 * s, 2.5f * s, Style.Faint, left, 276 * s, fmt, false);

        using (var line = new Pen(Color.FromArgb(46, 255, 255, 255), Math.Max(1f, s))) g.DrawLine(line, PfDivider * s, 84 * s, PfDivider * s, 290 * s);

        float top = 187 - vm.Holdings.Count * MkPitch / 2;
        for (int i = 0; i < vm.Holdings.Count; i++)
        {
            HoldingRow h = vm.Holdings[i];
            float y = (top + i * MkPitch) * s;
            Art.TextLeft(g, h.Asset, Style.Bold, 26 * s, 1 * s, Style.Ink, PfRowX * s, y + 11 * s, fmt);
            Art.TextRight(g, h.Value, Style.Bold, 26 * s, 0.8f * s, Style.Ink, PfValueRight * s, y + 11 * s, fmt);
            Art.TextRight(g, h.Share, Style.Text, 20 * s, 0.8f * s, Style.Muted, PfShareRight * s, y + 13 * s, fmt);
            var bar = new RectangleF(PfRowX * s, y + 40 * s, (PfShareRight - PfRowX) * s, 4 * s);
            using (var track = new SolidBrush(Color.FromArgb(38, 255, 255, 255))) g.FillRectangle(track, bar);
            using var fill = new SolidBrush(Color.FromArgb(225, Style.Accent));
            g.FillRectangle(fill, bar.X, bar.Y, bar.Width * Motion.Clamp01(h.Weight), bar.Height);
        }
    }

    void MarketHits(ViewModel vm, List<Hit> list)
    {
        if (vm.Kind == ViewKind.Portfolio)
        {
            if (vm.Holdings != null) list.Add(new Hit(HitKind.PortfolioOpen, PortfolioLinkRect));
            return;
        }
        List<RectangleF> rects = MarketRects(vm.Market.Count);
        for (int i = 0; i < rects.Count; i++)
            if (vm.Market[i].Url != null) list.Add(new Hit(HitKind.MarketRow, Rectangle.Round(rects[i]), i));
    }
}
