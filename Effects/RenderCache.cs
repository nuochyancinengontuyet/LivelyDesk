using System.Windows;
using System.Windows.Media;

namespace LivelyDesk.Effects;

/// <summary>
/// Thread-safe (UI-thread) cache of frozen WPF Brushes and Pens to eliminate per-frame GC allocations.
/// </summary>
public static class RenderCache
{
    private static readonly Dictionary<uint, SolidColorBrush> SolidBrushes = new(512);
    private static readonly Dictionary<ulong, Pen> SolidPens = new(512);

    public static SolidColorBrush Brush(Color c)
    {
        // Quantize alpha slightly (step 4) and RGB (step 2) so cache stays compact & bounded
        byte a = (byte)(c.A & 0xFC);
        byte r = (byte)(c.R & 0xFE);
        byte g = (byte)(c.G & 0xFE);
        byte b = (byte)(c.B & 0xFE);
        uint key = ((uint)a << 24) | ((uint)r << 16) | ((uint)g << 8) | b;

        if (SolidBrushes.TryGetValue(key, out var cached))
            return cached;

        if (SolidBrushes.Count > 2048)
            SolidBrushes.Clear();

        var br = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        br.Freeze();
        SolidBrushes[key] = br;
        return br;
    }

    public static SolidColorBrush Brush(Color c, double alpha01)
    {
        byte a = (byte)Math.Clamp((int)(alpha01 * 255), 0, 255);
        return Brush(Color.FromArgb(a, c.R, c.G, c.B));
    }

    public static Pen Pen(Color c, double alpha01, double thickness, bool roundCaps = false)
    {
        byte a = (byte)(Math.Clamp((int)(alpha01 * 255), 0, 255) & 0xFC);
        byte r = (byte)(c.R & 0xFE);
        byte g = (byte)(c.G & 0xFE);
        byte b = (byte)(c.B & 0xFE);
        uint colorKey = ((uint)a << 24) | ((uint)r << 16) | ((uint)g << 8) | b;
        uint thickKey = (uint)Math.Clamp((int)Math.Round(thickness * 4.0), 1, 255);
        ulong key = ((ulong)colorKey << 16) | (thickKey << 1) | (roundCaps ? 1UL : 0UL);

        if (SolidPens.TryGetValue(key, out var cached))
            return cached;

        if (SolidPens.Count > 2048)
            SolidPens.Clear();

        var br = Brush(Color.FromArgb(a, r, g, b));
        var pen = new Pen(br, thickKey / 4.0);
        if (roundCaps)
        {
            pen.StartLineCap = PenLineCap.Round;
            pen.EndLineCap = PenLineCap.Round;
        }
        pen.Freeze();
        SolidPens[key] = pen;
        return pen;
    }

    public static LinearGradientBrush VerticalGradient(Color top, Color bottom)
    {
        var g = new LinearGradientBrush(top, bottom, new Point(0.5, 0), new Point(0.5, 1));
        g.Freeze();
        return g;
    }

    public static LinearGradientBrush HorizontalGradient(Color left, Color right)
    {
        var g = new LinearGradientBrush(left, right, new Point(0, 0.5), new Point(1, 0.5));
        g.Freeze();
        return g;
    }
}
