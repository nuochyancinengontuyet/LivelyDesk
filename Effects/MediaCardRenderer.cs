using System.Globalization;
using System.Windows;
using System.Windows.Media;
using LivelyDesk.Audio;
using LivelyDesk.Models;

namespace LivelyDesk.Effects;

/// <summary>
/// Renders a sleek, glassmorphic Now-Playing media card in the bottom-left corner of the Windows taskbar
/// featuring the active YouTube/Spotify thumbnail as an ambient blurred background, rounded cover art,
/// dominant-color reactive glow border, and silky-smooth 144Hz marquee title scrolling.
/// </summary>
public sealed class MediaCardRenderer
{
    private double _fadeAlpha;
    private double _marqueeOffset;
    private double _marqueePause = 1.8;
    private string _lastTitle = "";
    private double _time;

    private MediaTrackInfo _cachedTrack = new();
    private FormattedText? _titleFt;
    private FormattedText? _artistFt;
    private string _builtTitle = "";
    private string _builtArtist = "";

    public bool IsVisible => _fadeAlpha > 0.02;

    public Rect GetCardRect(double baselineY, AppSettings settings)
    {
        double cardW = Math.Clamp(settings.MediaCardWidth, 140, 360);
        const double cardH = 42.0;
        double x = 8.0;
        double y = baselineY - cardH - 3.0;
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

        double targetAlpha = shouldShow ? Math.Clamp(settings.MediaCardOpacity, 0.25, 1.0) : 0.0;
        double fadeRate = 1.0 - Math.Exp(-dt * 8.0);
        _fadeAlpha += (targetAlpha - _fadeAlpha) * fadeRate;
        if (_fadeAlpha < 0.005) _fadeAlpha = 0.0;

        if (!string.Equals(_lastTitle, track.Title, StringComparison.Ordinal))
        {
            _lastTitle = track.Title;
            _marqueeOffset = 0;
            _marqueePause = 1.8;
        }

        // Advance marquee scrolling smoothly at 144Hz
        if (shouldShow && _titleFt != null)
        {
            double textAvailW = Math.Clamp(settings.MediaCardWidth, 140, 360) - 56.0;
            if (_titleFt.Width > textAvailW)
            {
                if (_marqueePause > 0)
                {
                    _marqueePause -= dt;
                }
                else
                {
                    _marqueeOffset += dt * 28.0; // smooth readable pace
                    double loopSpan = _titleFt.Width + 36.0;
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
        const double radius = 10.0;

        dc.PushOpacity(_fadeAlpha);

        // Clip rounded card interior
        var clipGeom = new RectangleGeometry(rect, radius, radius);
        clipGeom.Freeze();
        dc.PushClip(clipGeom);

        // 1. Live Thumbnail Ambient Background!
        if (track.BlurredBackdrop != null)
        {
            // Cover-fill blurred thumbnail cleanly across card
            dc.DrawImage(track.BlurredBackdrop, rect);
            // Sleek dark glass scrim so white text stays crisp even on bright thumbnails
            var scrim = RenderCache.HorizontalGradient(
                Color.FromArgb(148, 12, 15, 26),
                Color.FromArgb(208, 12, 15, 26));
            dc.DrawRectangle(scrim, null, rect);
        }
        else
        {
            // Fallback stylish gradient tinted with accent
            Color accent = ColorHelper.ParseHex(settings.AccentColorHex, Colors.HotPink);
            var fallbackBg = RenderCache.HorizontalGradient(
                ColorHelper.WithAlpha(ColorHelper.Lerp(accent, Color.FromRgb(18, 22, 38), 0.55), 0.92),
                Color.FromArgb(225, 16, 20, 34));
            dc.DrawRectangle(fallbackBg, null, rect);
        }

        // Subtle dominant-color ambient shimmer along left side reacting gently to bass
        double pulse = track.IsPlaying ? (0.18 + Math.Clamp(bassEnergy * 0.25, 0, 0.25)) : 0.10;
        dc.DrawEllipse(RenderCache.Brush(track.DominantColor, pulse), null,
            new Point(rect.X + 26, rect.Y + rect.Height * 0.5), 42, 34);

        // 2. Crisp Mini Square Thumbnail on left (34x34 rounded)
        const double artSize = 32.0;
        var artRect = new Rect(rect.X + 5, rect.Y + (rect.Height - artSize) * 0.5, artSize, artSize);
        var artClip = new RectangleGeometry(artRect, 7, 7);
        artClip.Freeze();
        dc.PushClip(artClip);
        if (track.CoverArt != null)
        {
            dc.DrawImage(track.CoverArt, artRect);
        }
        else
        {
            dc.DrawRectangle(RenderCache.Brush(track.DominantColor, 0.75), null, artRect);
            var note = new FormattedText("♪", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI Semibold"), 16, Brushes.White, 1.0);
            dc.DrawText(note, new Point(artRect.X + (artSize - note.Width) * 0.5, artRect.Y + (artSize - note.Height) * 0.5));
        }

        // Tiny live 3-bar equalizer indicator at bottom-right of mini cover art when playing
        if (track.IsPlaying)
        {
            var badgeBg = RenderCache.Brush(Color.FromRgb(8, 10, 18), 0.68);
            dc.DrawRoundedRectangle(badgeBg, null, new Rect(artRect.Right - 13, artRect.Bottom - 11, 12, 10), 3, 3);
            for (int b = 0; b < 3; b++)
            {
                double bh = 2.5 + (0.5 + 0.5 * Math.Sin(_time * 9.0 + b * 1.9)) * (4.0 + bassEnergy * 3.0);
                bh = Math.Min(7.5, bh);
                dc.DrawRectangle(RenderCache.Brush(track.DominantColor, 0.95), null,
                    new Rect(artRect.Right - 11 + b * 3.2, artRect.Bottom - 2.5 - bh, 2.0, bh));
            }
        }
        dc.Pop(); // pop artClip

        // Crisp subtle rim around mini cover art
        dc.DrawRoundedRectangle(null, RenderCache.Pen(Colors.White, 0.28, 1.0), artRect, 7, 7);

        // 3. Clipped Title (with smooth marquee) & Artist / Channel name
        double textX = artRect.Right + 8.0;
        double textW = Math.Max(20.0, rect.Right - textX - 8.0);
        var textClip = new RectangleGeometry(new Rect(textX, rect.Y + 2, textW, rect.Height - 4));
        textClip.Freeze();
        dc.PushClip(textClip);

        if (_titleFt != null)
        {
            double titleY = rect.Y + 5.5;
            if (_titleFt.Width > textW)
            {
                double loopSpan = _titleFt.Width + 36.0;
                dc.DrawText(_titleFt, new Point(textX - _marqueeOffset, titleY));
                if (_marqueeOffset > 0)
                    dc.DrawText(_titleFt, new Point(textX - _marqueeOffset + loopSpan, titleY));
            }
            else
            {
                dc.DrawText(_titleFt, new Point(textX, titleY));
            }
        }

        if (_artistFt != null)
        {
            double artistY = rect.Y + 22.5;
            dc.DrawText(_artistFt, new Point(textX, artistY));
        }

        dc.Pop(); // pop textClip
        dc.Pop(); // pop card clip

        // 4. Reactive Glowing Border Rim tinted with thumbnail's dominant color
        double rimAlpha = track.IsPlaying ? (0.52 + Math.Clamp(bassEnergy * 0.38, 0, 0.38)) : 0.32;
        dc.DrawRoundedRectangle(null, RenderCache.Pen(track.DominantColor, rimAlpha, 1.35), rect, radius, radius);

        dc.Pop(); // pop _fadeAlpha
    }

    private void RebuildTextIfNeeded(MediaTrackInfo track)
    {
        if (!string.Equals(_builtTitle, track.Title, StringComparison.Ordinal))
        {
            _builtTitle = track.Title;
            _titleFt = new FormattedText(
                track.Title,
                CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
                12.0,
                RenderCache.Brush(Color.FromRgb(248, 250, 252), 0.98),
                1.0);
        }

        string artistLine = track.IsPlaying ? track.Artist : $"⏸ {track.Artist}";
        if (!string.Equals(_builtArtist, artistLine, StringComparison.Ordinal))
        {
            _builtArtist = artistLine;
            _artistFt = new FormattedText(
                artistLine,
                CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                new Typeface("Segoe UI"),
                10.0,
                RenderCache.Brush(Color.FromRgb(203, 213, 225), 0.88),
                1.0);
        }
    }
}
