// Timers (1.3) on the panel: the time to set or the time left in rolling digits, the buttons under them, what ended,
// and the "+" that types one in, with their click areas.
using System.Drawing;
using System.Drawing.Drawing2D;

namespace Glance;

sealed partial class PanelArt
{
    DigitRow timerRow;
    int timerColumns;
    const float TimerDigitPx = 132, TimerDigitTop = 72;

    // hours, minutes and seconds (setting a time, or an hour or more left), or minutes and seconds
    DigitRow TimerRow(int columns)
    {
        if (timerRow != null && timerColumns == columns) return timerRow;
        timerRow?.Dispose();
        timerColumns = columns;
        return timerRow = new DigitRow(S, W, columns, Art.Advance("00", Style.Bold, TimerDigitPx * S, fmt) + 8 * S, 62 * S, TimerDigitPx * S, TimerDigitTop * S, 0, false, fmt);
    }

    public Rectangle TimerBarRect => Rectangle.FromLTRB((int)(W / 2f - 280 * S), (int)(193 * S), (int)Math.Ceiling(W / 2f + 280 * S), (int)Math.Ceiling(201 * S));
    public int TimerBarWidth(float progress) => (int)Math.Round(TimerBarRect.Width * Motion.Clamp01(progress)); // redrawn when this changes

    void DrawTimers(Graphics g, ViewModel vm)
    {
        float s = S, cx = W / 2f;
        Art.Text(g, Art.Fit(g, vm.Title, Style.Bold, 26 * s, 8.5f * s, W - 220 * s, fmt), Style.Bold, 26 * s, 8.5f * s, Style.Accent, cx, 40 * s, fmt, true);
        if (vm.CanAdd) DrawPlus(g, AddButtonRect);

        if (vm.Values == null) // ended: what, its name and when
        {
            Art.Text(g, vm.Big, Style.Bold, 92 * s, 4 * s, Style.Ink, cx, (string.IsNullOrEmpty(vm.Detail) ? 108 : 80) * s, fmt, true);
            if (!string.IsNullOrEmpty(vm.Detail))
            {
                FontFamily nf = Style.For(vm.Detail, false);
                Art.Text(g, Art.Fit(g, vm.Detail, nf, 34 * s, 0.5f * s, W - 220 * s, fmt), nf, 34 * s, 0.5f * s, Style.Ink, cx, 180 * s, fmt, false);
            }
        }
        else
        {
            DigitRow row = RowFor(vm);
            row.DrawColons(g);
            for (int i = 0; vm.Labels != null && i < vm.Labels.Length; i++)
            {
                Rectangle c = row.ColRects[i];
                Art.Text(g, vm.Labels[i], Style.Text, 18 * s, 4.5f * s, Style.Muted, c.X + c.Width / 2f, 180 * s, fmt, false);
            }
            if (!vm.CanSet) // the track of the bar; what's left of it is drawn live
            {
                RectangleF bar = TimerBarRect;
                using GraphicsPath track = Art.Rounded(bar, bar.Height / 2);
                using var tb = new SolidBrush(Color.FromArgb(46, 255, 255, 255));
                g.FillPath(tb, track);
            }
        }
        if (!string.IsNullOrEmpty(vm.Footer))
        {
            float top = (vm.Values == null ? 228 : vm.CanSet ? 217 : 214) * s;
            Art.Text(g, Art.Fit(g, vm.Footer, Style.Text, 19 * s, 4 * s, W - 160 * s, fmt), Style.Text, 19 * s, 4 * s,
                vm.Values == null || vm.CanSet ? Style.Faint : Style.Muted, cx, top, fmt, false);
        }
        var buttons = TimerButtons(g, vm);
        for (int i = 0; i < buttons.Count; i++) DrawPill(g, buttons[i], vm.Buttons[i].Label, vm.Buttons[i].Primary);
    }

    void DrawTimerBar(Graphics g, ViewModel vm, float alpha)
    {
        RectangleF bar = TimerBarRect;
        float w = bar.Width * Motion.Clamp01(vm.Progress);
        if (w <= 0) return;
        using GraphicsPath p = Art.Rounded(new RectangleF(bar.X, bar.Y, Math.Max(bar.Height, w), bar.Height), bar.Height / 2);
        using var fill = new SolidBrush(Color.FromArgb((int)((vm.Paused ? 120 : 255) * alpha), Style.Accent));
        g.FillPath(fill, p);
    }

    // The pills in a centred row (the same rects for drawing and clicking).
    List<Rectangle> TimerButtons(Graphics g, ViewModel vm)
    {
        var list = new List<Rectangle>();
        if (vm.Buttons == null || vm.Buttons.Count == 0) return list;
        float h = 42 * S, gap = 14 * S, y = (vm.Values == null ? 258 : 248) * S;
        var widths = vm.Buttons.Select(b => Math.Max(132 * S, Art.Measure(g, b.Label, Style.Bold, 17 * S, 2.5f * S, fmt) + 48 * S)).ToList();
        float x = W / 2f - (widths.Sum() + gap * (widths.Count - 1)) / 2;
        foreach (float w in widths)
        {
            list.Add(Rectangle.FromLTRB((int)x, (int)y, (int)Math.Ceiling(x + w), (int)Math.Ceiling(y + h)));
            x += w + gap;
        }
        return list;
    }

    void TimerHits(Graphics g, ViewModel vm, List<Hit> list)
    {
        float s = S;
        if (vm.CanAdd) list.Add(new Hit(HitKind.TimerAdd, AddButtonRect));
        var buttons = TimerButtons(g, vm);
        for (int i = 0; i < buttons.Count; i++) list.Add(new Hit(HitKind.TimerButton, buttons[i], i));
        if (vm.CanSet && RowFor(vm) is DigitRow row)
            for (int i = 0; i < row.ColRects.Length; i++)
                list.Add(new Hit(HitKind.TimerDigits, Rectangle.FromLTRB(row.ColRects[i].X, (int)(58 * s), row.ColRects[i].Right, (int)(208 * s)), i));
        if (vm.Others > 0) list.Add(new Hit(HitKind.TimerNext, TextBounds(g, vm.Footer, Style.Text, 19 * s, 4 * s, W / 2f, 214 * s, W - 160 * s)));
    }

    // Under the pointer over a number that can be set: small arrows above and below (the wheel turns it).
    void DrawDigitArrows(Graphics g, Rectangle column, float alpha)
    {
        float s = S, cx = column.X + column.Width / 2f, half = 13 * s, depth = 7 * s;
        using var pen = new Pen(Color.FromArgb((int)(200 * alpha), 255, 255, 255), 3.2f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        float up = 64 * s, down = 174 * s;
        g.DrawLines(pen, new[] { new PointF(cx - half, up + depth / 2), new PointF(cx, up - depth / 2), new PointF(cx + half, up + depth / 2) });
        g.DrawLines(pen, new[] { new PointF(cx - half, down - depth / 2), new PointF(cx, down + depth / 2), new PointF(cx + half, down - depth / 2) });
    }

    // The round "+" in the top-right corner (add a task, type a timer).
    void DrawPlus(Graphics g, Rectangle a)
    {
        float s = S, r = a.Height / 2f, acx = a.X + a.Width / 2f, acy = a.Y + a.Height / 2f;
        using (var ring = new Pen(Color.FromArgb(150, 255, 255, 255), Math.Max(1.4f, 1.8f * s))) g.DrawEllipse(ring, acx - r + s, acy - r + s, 2 * r - 2 * s, 2 * r - 2 * s);
        using var plus = new Pen(Style.Ink, 2.4f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLine(plus, acx - 7 * s, acy, acx + 7 * s, acy);
        g.DrawLine(plus, acx, acy - 7 * s, acx, acy + 7 * s);
    }
}
