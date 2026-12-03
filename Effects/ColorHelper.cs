using System.Windows.Media;

namespace LivelyDesk.Effects;

public static class ColorHelper
{
    public static Color ParseHex(string hex, Color fallback)
    {
        try
        {
            if (ColorConverter.ConvertFromString(hex) is Color c)
                return c;
        }
        catch { }
        return fallback;
    }

    public static Color WithAlpha(Color c, double alpha01)
    {
        byte a = (byte)Math.Clamp((int)(alpha01 * 255), 0, 255);
        return Color.FromArgb(a, c.R, c.G, c.B);
    }

    public static Color Lerp(Color a, Color b, double t)
    {
        t = Math.Clamp(t, 0.0, 1.0);
        return Color.FromArgb(
            (byte)(a.A + (b.A - a.A) * t),
            (byte)(a.R + (b.R - a.R) * t),
            (byte)(a.G + (b.G - a.G) * t),
            (byte)(a.B + (b.B - a.B) * t));
    }

    public static Color FromHsv(double hueDeg, double sat, double val, double alpha01 = 1.0)
    {
        hueDeg = ((hueDeg % 360.0) + 360.0) % 360.0;
        double c = val * sat;
        double x = c * (1.0 - Math.Abs((hueDeg / 60.0) % 2.0 - 1.0));
        double m = val - c;

        double r, g, b;
        if (hueDeg < 60) { r = c; g = x; b = 0; }
        else if (hueDeg < 120) { r = x; g = c; b = 0; }
        else if (hueDeg < 180) { r = 0; g = c; b = x; }
        else if (hueDeg < 240) { r = 0; g = x; b = c; }
        else if (hueDeg < 300) { r = x; g = 0; b = c; }
        else { r = c; g = 0; b = x; }

        return Color.FromArgb(
            (byte)Math.Clamp((int)(alpha01 * 255), 0, 255),
            (byte)Math.Clamp((int)((r + m) * 255), 0, 255),
            (byte)Math.Clamp((int)((g + m) * 255), 0, 255),
            (byte)Math.Clamp((int)((b + m) * 255), 0, 255));
    }
}
