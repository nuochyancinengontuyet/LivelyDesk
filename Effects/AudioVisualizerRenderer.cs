using System.Windows;
using System.Windows.Media;
using LivelyDesk.Audio;
using LivelyDesk.Models;

namespace LivelyDesk.Effects;

public sealed class AudioVisualizerRenderer
{
    private readonly float[] _rawBands = new float[WasapiAudioVisualizer.BandCount];
    private readonly double[] _smoothBands = new double[WasapiAudioVisualizer.BandCount];
    private readonly double[] _peaks = new double[WasapiAudioVisualizer.BandCount];
    private double _time;

    public void Update(double dt, WasapiAudioVisualizer audio)
    {
        _time += dt;
        audio.CopyBands(_rawBands);

        // Liquid-smooth frame-rate-independent interpolation (60Hz / 120Hz / 144Hz / 240Hz)
        double attack = 1.0 - Math.Exp(-dt * 28.0);
        double release = 1.0 - Math.Exp(-dt * 12.0);

        for (int i = 0; i < _rawBands.Length; i++)
        {
            double target = _rawBands[i];
            double cur = _smoothBands[i];
            _smoothBands[i] = target > cur
                ? cur + (target - cur) * attack
                : cur + (target - cur) * release;

            if (_smoothBands[i] > _peaks[i])
                _peaks[i] = _smoothBands[i];
            else
                _peaks[i] = Math.Max(0, _peaks[i] - dt * 0.58);
        }
    }

    public void Render(DrawingContext dc, double width, double baselineY, AppSettings settings, bool isAudioActive, double mediaCardRightEdge = 0)
    {
        if (!settings.VisualizerEnabled) return;

        Color accent = ColorHelper.ParseHex(settings.AccentColorHex, Colors.HotPink);
        Color secondary = ColorHelper.ParseHex(settings.SecondaryColorHex, Colors.Cyan);

        double maxH = settings.VisualizerHeight;
        double sens = settings.VisualizerSensitivity;
        double opacity = settings.VisualizerOpacity;

        double startX;
        double totalWidth;
        int displayCount;

        switch (settings.DockRegion)
        {
            case DockRegion.BottomLeft:
            {
                double zoneRight = Math.Max(220.0, width * Math.Clamp(settings.LeftZoneWidthPercent, 0.12, 0.48));
                if (mediaCardRightEdge > 20 && zoneRight - (mediaCardRightEdge + 8) >= 95)
                {
                    // Place visualizer neatly right beside the Now-Playing Media Card!
                    startX = mediaCardRightEdge + 8.0;
                    totalWidth = zoneRight - startX;
                    displayCount = Math.Clamp((int)(totalWidth / 9.5), 14, 28);
                }
                else
                {
                    startX = 14.0;
                    totalWidth = Math.Max(140.0, zoneRight - 14.0);
                    displayCount = 28;
                }
                break;
            }
            case DockRegion.FullWidth:
                startX = 14.0;
                totalWidth = Math.Max(200.0, width - 28.0);
                displayCount = _smoothBands.Length;
                break;
            default:
                totalWidth = width * 0.76;
                startX = (width - totalWidth) * 0.5;
                displayCount = _smoothBands.Length;
                break;
        }

        if (settings.VisualizerStyle == VisualizerStyle.NeonBars)
        {
            double slotW = totalWidth / displayCount;
            double barW = Math.Max(2.5, slotW * 0.62);
            var capBrush = RenderCache.Brush(Colors.White, opacity * 0.85);

            for (int i = 0; i < displayCount; i++)
            {
                int bandIdx = Math.Clamp((int)(i * (_smoothBands.Length / (double)displayCount)), 0, _smoothBands.Length - 1);
                double norm = i / (double)(displayCount - 1);
                double amp = Math.Clamp(_smoothBands[bandIdx] * sens, 0.0, 1.0);
                double idleWave = isAudioActive ? 0.0 : (0.04 + 0.025 * Math.Sin(_time * 2.2 + i * 0.35));
                double barH = Math.Max(2.5, (amp + idleWave) * maxH);

                double x = startX + i * slotW + (slotW - barW) * 0.5;
                double y = baselineY - barH;

                Color c = GetBandColor(norm, accent, secondary, settings.VisualizerColorMode);

                // Zero-allocation frozen cached brushes
                dc.DrawRoundedRectangle(RenderCache.Brush(c, opacity * 0.22), null, new Rect(x - 2.0, y - 2.0, barW + 4, barH + 4), 3, 3);
                dc.DrawRoundedRectangle(RenderCache.Brush(c, opacity * 0.88), null, new Rect(x, y, barW, barH), 2.5, 2.5);
                // Bright top tip highlight for glossy neon look without gradient allocation
                if (barH > 6)
                {
                    dc.DrawRoundedRectangle(RenderCache.Brush(ColorHelper.Lerp(c, Colors.White, 0.45), opacity * 0.9),
                        null, new Rect(x, y, barW, Math.Min(4.5, barH * 0.35)), 2.0, 2.0);
                }

                double peakH = Math.Clamp(_peaks[bandIdx] * sens, 0.0, 1.0) * maxH;
                if (peakH > 5)
                {
                    dc.DrawRoundedRectangle(capBrush, null, new Rect(x, baselineY - peakH - 4, barW, 2.2), 1.0, 1.0);
                }
            }
        }
        else if (settings.VisualizerStyle == VisualizerStyle.MirrorWave)
        {
            var geom = new StreamGeometry();
            using (var ctx = geom.Open())
            {
                double stepX = totalWidth / (displayCount - 1);
                ctx.BeginFigure(new Point(startX, baselineY), isFilled: true, isClosed: true);

                for (int i = 0; i < displayCount; i++)
                {
                    int mirrorIdx = Math.Abs(i - displayCount / 2) * 2;
                    int bandIdx = Math.Clamp((int)(mirrorIdx * (_smoothBands.Length / (double)displayCount)), 0, _smoothBands.Length - 1);
                    double amp = Math.Clamp(_smoothBands[bandIdx] * sens, 0.0, 1.0);
                    double idle = isAudioActive ? 0.0 : (0.04 + 0.025 * Math.Sin(_time * 2.5 + i * 0.3));
                    double y = baselineY - (amp + idle) * maxH;
                    ctx.LineTo(new Point(startX + i * stepX, y), isStroked: true, isSmoothJoin: true);
                }

                ctx.LineTo(new Point(startX + totalWidth, baselineY), isStroked: false, isSmoothJoin: false);
            }
            geom.Freeze();

            Color leftC = GetBandColor(0.1, accent, secondary, settings.VisualizerColorMode);
            Color rightC = GetBandColor(0.9, accent, secondary, settings.VisualizerColorMode);

            var fillGrad = RenderCache.VerticalGradient(
                ColorHelper.WithAlpha(leftC, opacity * 0.45),
                ColorHelper.WithAlpha(rightC, opacity * 0.12));
            var strokeGrad = RenderCache.HorizontalGradient(
                ColorHelper.WithAlpha(leftC, opacity * 0.95),
                ColorHelper.WithAlpha(rightC, opacity * 0.95));
            var pen = new Pen(strokeGrad, 2.2);
            pen.Freeze();

            dc.DrawGeometry(fillGrad, pen, geom);
        }
        else // FloatingDots
        {
            double slotW = totalWidth / displayCount;
            for (int i = 0; i < displayCount; i++)
            {
                int bandIdx = Math.Clamp((int)(i * (_smoothBands.Length / (double)displayCount)), 0, _smoothBands.Length - 1);
                double norm = i / (double)(displayCount - 1);
                double amp = Math.Clamp(_smoothBands[bandIdx] * sens, 0.0, 1.0);
                double idle = isAudioActive ? 0.0 : (0.05 + 0.03 * Math.Sin(_time * 2.4 + i * 0.4));
                double h = (amp + idle) * maxH;
                double cx = startX + i * slotW + slotW * 0.5;
                double cy = baselineY - 6 - h;
                double r = 2.6 + amp * 3.8;

                Color c = GetBandColor(norm, accent, secondary, settings.VisualizerColorMode);

                if (h > 4)
                {
                    dc.DrawLine(RenderCache.Pen(c, opacity * 0.25, 1.4), new Point(cx, baselineY - 2), new Point(cx, cy));
                }

                var pt = new Point(cx, cy);
                dc.DrawEllipse(RenderCache.Brush(c, opacity * 0.28), null, pt, r * 2.0, r * 2.0);
                dc.DrawEllipse(RenderCache.Brush(ColorHelper.Lerp(c, Colors.White, 0.3), opacity * 0.95), null, pt, r, r);
            }
        }
    }

    private Color GetBandColor(double norm, Color accent, Color secondary, VisualizerColorMode mode)
    {
        return mode switch
        {
            VisualizerColorMode.Rainbow => ColorHelper.FromHsv((norm * 300 + _time * 35) % 360, 0.85, 1.0),
            VisualizerColorMode.CyberNeon => ColorHelper.Lerp(Color.FromRgb(0, 245, 212), Color.FromRgb(255, 42, 133), norm),
            _ => ColorHelper.Lerp(accent, secondary, norm)
        };
    }
}
