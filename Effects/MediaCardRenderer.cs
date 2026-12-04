using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LivelyDesk.Audio;
using LivelyDesk.Models;

namespace LivelyDesk.Effects;

/// <summary>
/// Renders a borderless, translucent Now-Playing backdrop directly in the bottom-left corner
/// of the Windows taskbar using the ACTUAL crisp YouTube / Spotify thumbnail (UniformToFill,
/// never stretched, zero border/outline, seamlessly feathered to transparent on the right edge)
/// with floating drop-shadowed title & artist text.
/// </summary>
public sealed class MediaCardRenderer
{
    private static readonly LinearGradientBrush RightFadeMask = CreateRightFadeMask();

    private double _fadeAlpha;
    private double _marqueeOffset;
    private double _marqueePause = 1.8;
    private string _lastTitle = "";
    private double _time;

    private MediaTrackInfo _cachedTrack = new();
    private FormattedText? _titleFt;
    private FormattedText? _titleShadowFt;
    private FormattedText? _artistFt;
    private FormattedText? _artistShadowFt;
    private string _builtTitle = "";
    private string _builtArtist = "";

    public bool IsVisible => _fadeAlpha > 0.02;

    private static LinearGradientBrush CreateRightFadeMask()
    {
        // Seamless transparent feather on the right edge so the YouTube backdrop melts into the taskbar!
        var mask = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0.5),
            EndPoint = new Point(1, 0.5)
        };
        mask.GradientStops.Add(new GradientStop(Color.FromArgb(245, 255, 255, 255), 0.0));
        mask.GradientStops.Add(new GradientStop(Color.FromArgb(235, 255, 255, 255), 0.62));
        mask.GradientStops.Add(new GradientStop(Color.FromArgb(120, 255, 255, 255), 0.84));
        mask.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 1.0));
        mask.Freeze();
        return mask;
    }

    public Rect GetCardRect(double baselineY, AppSettings settings)
    {
        double cardW = Math.Clamp(settings.MediaCardWidth, 140, 380);
        const double cardH = 48.0; // Matches Windows 11 taskbar height seamlessly
        double x = 0.0;            // Flush to far-left taskbar edge, zero gap!
        double y = baselineY - cardH;
        return new Rect(x, y, cardW, cardH);
    }

    public void Update(double dt, WindowsMediaSessionService media, AppSettings settings)
    {
        _time += dt;
        var track = media.Current;
        _cachedTrack = track;

        bool shouldShow = settings.MediaCardEnabled
            && track.HasSession
            && !string.IsNullOrWhiteSpace(track.Title)
            && (!settings.MediaCardHideWhenPaused || track.IsPlaying);

        double targetAlpha = shouldShow ? Math.Clamp(settings.MediaCardOpacity, 0.2, 1.0) : 0.0;
        double fadeRate = 1.0 - Math.Exp(-dt * 8.0);
        _fadeAlpha += (targetAlpha - _fadeAlpha) * fadeRate;
        if (_fadeAlpha < 0.005) _fadeAlpha = 0.0;

        if (!string.Equals(_lastTitle, track.Title, StringComparison.Ordinal))
        {
            _lastTitle = track.Title;
            _marqueeOffset = 0;
            _marqueePause = 1.8;
        }

        if (shouldShow && _titleFt != null)
        {
            double textAvailW = Math.Clamp(settings.MediaCardWidth, 140, 380) - 42.0;
            if (_titleFt.Width > textAvailW)
            {
                if (_marqueePause > 0)
                {
                    _marqueePause -= dt;
                }
                else
                {
                    _marqueeOffset += dt * 28.0;
                    double loopSpan = _titleFt.Width + 40.0;
                    if (_marqueeOffset >= loopSpan)
                    {
                        _marqueeOffset = 0;
                        _marqueePause = 1.6;
                    }
                }
            }
            else
            {
                _marqueeOffset = 0;
            }
        }
    }

    public void Render(DrawingContext dc, double baselineY, float bassEnergy, AppSettings settings)
    {
        if (!settings.MediaCardEnabled || _fadeAlpha <= 0.01) return;

        var track = _cachedTrack;
        if (string.IsNullOrWhiteSpace(track.Title)) return;

        RebuildTextIfNeeded(track);

        Rect rect = GetCardRect(baselineY, settings);

        // 1. Borderless, Translucent Real YouTube Thumbnail Backdrop (fades smoothly to transparent on right!)
        dc.PushOpacity(_fadeAlpha);
        dc.PushOpacityMask(RightFadeMask);

        var clipGeom = new RectangleGeometry(rect);
        clipGeom.Freeze();
        dc.PushClip(clipGeom);

        BitmapSource? art = track.CoverArt ?? track.BlurredBackdrop;
        if (art != null && art.PixelWidth > 0 && art.PixelHeight > 0)
        {
            // UniformToFill draw rect: preserves true aspect ratio of the YouTube thumbnail (ZERO stretching!)
            double imgAspect = (double)art.PixelWidth / art.PixelHeight;
            double boxAspect = rect.Width / rect.Height;

            double drawW, drawH;
            if (imgAspect > boxAspect)
            {
                // Wider than strip -> match height, overflow width centered
                drawH = rect.Height;
                drawW = drawH * imgAspect;
            }
            else
            {
                // Taller/square cover (like Oracle!) -> match width, center vertically on upper-mid focal area (38%)
                drawW = rect.Width;
                drawH = drawW / imgAspect;
            }

            double drawX = rect.X + (rect.Width - drawW) * 0.5;
            // Focal point slightly above center (0.36) so anime/portrait eyes & YouTube titles stay right in view!
            double drawY = rect.Y - (drawH - rect.Height) * 0.36;

            // Gentle translucent YouTube artwork directly on the taskbar (no opaque box, no border!)
            dc.PushOpacity(0.76);
            dc.DrawImage(art, new Rect(drawX, drawY, drawW, drawH));
            dc.Pop();

            // Very light subtle dark gradient only so white song text stays readable without hiding the artwork
            var lightScrim = RenderCache.VerticalGradient(
                Color.FromArgb(45, 8, 10, 18),
                Color.FromArgb(105, 8, 10, 18));
            dc.DrawRectangle(lightScrim, null, rect);
        }
        else
        {
            // Soft translucent ambient fallback if media source has no thumbnail
            var fallbackGrad = RenderCache.HorizontalGradient(
                ColorHelper.WithAlpha(track.DominantColor, 0.38),
                Color.FromArgb(0, 12, 16, 28));
            dc.DrawRectangle(fallbackGrad, null, rect);
        }

        dc.Pop(); // clip
        dc.Pop(); // opacity mask
        dc.Pop(); // _fadeAlpha

        // 2. Clean Floating Text (Title + Artist/Channel) + subtle 3-bar equalizer, zero box/border!
        dc.PushOpacity(Math.Min(1.0, _fadeAlpha * 1.15));

        double textLeft = rect.X + 12.0;
        if (track.IsPlaying)
        {
            // Tiny clean floating 3-bar live indicator on far left
            for (int b = 0; b < 3; b++)
            {
                double bh = 3.5 + (0.5 + 0.5 * Math.Sin(_time * 9.0 + b * 1.9)) * (6.0 + bassEnergy * 5.0);
                bh = Math.Min(13.0, bh);
                dc.DrawRoundedRectangle(RenderCache.Brush(Colors.White, 0.92), null,
                    new Rect(rect.X + 10.0 + b * 3.8, rect.Y + 30.0 - bh, 2.2, bh), 1, 1);
            }
            textLeft = rect.X + 26.0;
        }

        double textW = Math.Max(30.0, rect.Width - (textLeft - rect.X) - 24.0);
        var textClip = new RectangleGeometry(new Rect(textLeft, rect.Y + 4, textW, rect.Height - 8));
        textClip.Freeze();
        dc.PushClip(textClip);

        if (_titleFt != null && _titleShadowFt != null)
        {
            double titleY = rect.Y + 8.5;
            if (_titleFt.Width > textW)
            {
                double loopSpan = _titleFt.Width + 40.0;
                dc.DrawText(_titleShadowFt, new Point(textLeft - _marqueeOffset + 1.0, titleY + 1.0));
                dc.DrawText(_titleFt, new Point(textLeft - _marqueeOffset, titleY));
                if (_marqueeOffset > 0)
                {
                    dc.DrawText(_titleShadowFt, new Point(textLeft - _marqueeOffset + loopSpan + 1.0, titleY + 1.0));
                    dc.DrawText(_titleFt, new Point(textLeft - _marqueeOffset + loopSpan, titleY));
                }
            }
            else
            {
                dc.DrawText(_titleShadowFt, new Point(textLeft + 1.0, titleY + 1.0));
                dc.DrawText(_titleFt, new Point(textLeft, titleY));
            }
        }

        if (_artistFt != null && _artistShadowFt != null)
        {
            double artistY = rect.Y + 25.5;
            dc.DrawText(_artistShadowFt, new Point(textLeft + 1.0, artistY + 1.0));
            dc.DrawText(_artistFt, new Point(textLeft, artistY));
        }

        dc.Pop(); // textClip
        dc.Pop(); // text opacity
    }

    private void RebuildTextIfNeeded(MediaTrackInfo track)
    {
        if (!string.Equals(_builtTitle, track.Title, StringComparison.Ordinal))
        {
            _builtTitle = track.Title;
            var tf = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
            _titleFt = new FormattedText(track.Title, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                tf, 12.5, RenderCache.Brush(Colors.White, 0.98), 1.0);
            _titleShadowFt = new FormattedText(track.Title, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                tf, 12.5, RenderCache.Brush(Colors.Black, 0.85), 1.0);
        }

        string artistLine = track.IsPlaying ? track.Artist : $"⏸ {track.Artist}";
        if (!string.Equals(_builtArtist, artistLine, StringComparison.Ordinal))
        {
            _builtArtist = artistLine;
            var tf = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
            _artistFt = new FormattedText(artistLine, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                tf, 10.2, RenderCache.Brush(Color.FromRgb(235, 242, 250), 0.92), 1.0);
            _artistShadowFt = new FormattedText(artistLine, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                tf, 10.2, RenderCache.Brush(Colors.Black, 0.82), 1.0);
        }
    }
}
