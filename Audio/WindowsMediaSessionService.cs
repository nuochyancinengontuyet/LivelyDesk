using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace LivelyDesk.Audio;

public sealed class MediaTrackInfo
{
    public string Title { get; init; } = "";
    public string Artist { get; init; } = "";
    public string SourceApp { get; init; } = "";
    public bool IsPlaying { get; init; }
    public bool HasSession { get; init; }
    public BitmapSource? CoverArt { get; init; }
    public BitmapSource? BlurredBackdrop { get; init; }
    public Color DominantColor { get; init; } = Color.FromRgb(255, 110, 165);
}

/// <summary>
/// Reads live Windows Global System Media Transport Controls (SMTC) — works automatically
/// with YouTube (Chrome/Edge/Brave/Firefox), Spotify, YouTube Music, Apple Music, VLC, etc.
/// Extracts Track Title, Artist/Channel, Playback State, Cover Thumbnail, Pre-blurred Backdrop,
/// and Dominant Accent Color with zero per-frame overhead.
/// </summary>
public sealed class WindowsMediaSessionService : IDisposable
{
    private readonly object _lock = new();
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _currentSession;
    private MediaTrackInfo _current = new();
    private string _lastTrackKey = "";
    private bool _disposed;
    private Timer? _pollTimer;

    public MediaTrackInfo Current
    {
        get
        {
            lock (_lock) return _current;
        }
    }

    public void Start()
    {
        _ = Task.Run(InitializeAsync);
    }

    private async Task InitializeAsync()
    {
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            if (_disposed || _manager == null) return;

            _manager.CurrentSessionChanged += (_, _) => _ = RefreshSessionAsync();
            await RefreshSessionAsync();

            // Lightweight safety poll every 2.0s (catches browsers that update title without firing events)
            _pollTimer = new Timer(_ => _ = UpdateMediaInfoAsync(), null, 2000, 2000);
        }
        catch
        {
            // SMTC unavailable on this OS config
        }
    }

    private async Task RefreshSessionAsync()
    {
        if (_disposed || _manager == null) return;
        try
        {
            if (_currentSession != null)
            {
                try
                {
                    _currentSession.MediaPropertiesChanged -= OnSessionChanged;
                    _currentSession.PlaybackInfoChanged -= OnSessionChanged;
                }
                catch { }
            }

            _currentSession = PickBestSession(_manager);

            if (_currentSession != null)
            {
                _currentSession.MediaPropertiesChanged += OnSessionChanged;
                _currentSession.PlaybackInfoChanged += OnSessionChanged;
            }

            await UpdateMediaInfoAsync();
        }
        catch { }
    }

    private static GlobalSystemMediaTransportControlsSession? PickBestSession(GlobalSystemMediaTransportControlsSessionManager mgr)
    {
        // Prefer any actively playing session first, otherwise fall back to CurrentSession
        try
        {
            var sessions = mgr.GetSessions();
            if (sessions != null)
            {
                foreach (var s in sessions)
                {
                    var pb = s.GetPlaybackInfo();
                    if (pb?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                        return s;
                }
            }
        }
        catch { }

        return mgr.GetCurrentSession();
    }

    private void OnSessionChanged(GlobalSystemMediaTransportControlsSession sender, object args)
    {
        _ = UpdateMediaInfoAsync();
    }

    private async Task UpdateMediaInfoAsync()
    {
        if (_disposed || _manager == null) return;
        try
        {
            var session = PickBestSession(_manager);
            if (session == null)
            {
                lock (_lock)
                {
                    _current = new MediaTrackInfo();
                    _lastTrackKey = "";
                }
                return;
            }

            if (_currentSession?.SourceAppUserModelId != session.SourceAppUserModelId)
            {
                _currentSession = session;
                try
                {
                    _currentSession.MediaPropertiesChanged += OnSessionChanged;
                    _currentSession.PlaybackInfoChanged += OnSessionChanged;
                }
                catch { }
            }

            var pb = session.GetPlaybackInfo();
            bool isPlaying = pb?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

            var props = await session.TryGetMediaPropertiesAsync();
            if (props == null) return;

            string title = (props.Title ?? "").Trim();
            string artist = (props.Artist ?? "").Trim();
            if (string.IsNullOrEmpty(artist))
                artist = (props.AlbumArtist ?? props.Subtitle ?? "").Trim();

            string sourceApp = FormatSourceApp(session.SourceAppUserModelId);
            if (string.IsNullOrEmpty(title))
            {
                lock (_lock)
                {
                    _current = new MediaTrackInfo();
                    _lastTrackKey = "";
                }
                return;
            }

            string trackKey = $"{title}|{artist}|{sourceApp}";
            BitmapSource? coverArt = null;
            BitmapSource? blurredBg = null;
            Color dominantColor = Color.FromRgb(255, 110, 165);

            bool needThumbnail;
            lock (_lock)
            {
                needThumbnail = trackKey != _lastTrackKey || _current.CoverArt == null;
                if (!needThumbnail)
                {
                    coverArt = _current.CoverArt;
                    blurredBg = _current.BlurredBackdrop;
                    dominantColor = _current.DominantColor;
                }
            }

            if (needThumbnail && props.Thumbnail != null)
            {
                (coverArt, blurredBg, dominantColor) = await LoadThumbnailAndBackdropAsync(props.Thumbnail);
            }

            lock (_lock)
            {
                _lastTrackKey = trackKey;
                _current = new MediaTrackInfo
                {
                    Title = title,
                    Artist = string.IsNullOrEmpty(artist) ? sourceApp : artist,
                    SourceApp = sourceApp,
                    IsPlaying = isPlaying,
                    HasSession = true,
                    CoverArt = coverArt,
                    BlurredBackdrop = blurredBg,
                    DominantColor = dominantColor
                };
            }
        }
        catch
        {
            // Ignore transient WinRT COM errors when a tab closes mid-query
        }
    }

    private static string FormatSourceApp(string? appId)
    {
        if (string.IsNullOrWhiteSpace(appId)) return "Media";
        string lower = appId.ToLowerInvariant();
        if (lower.Contains("chrome")) return "Chrome";
        if (lower.Contains("msedge") || lower.Contains("edge")) return "Edge";
        if (lower.Contains("brave")) return "Brave";
        if (lower.Contains("firefox")) return "Firefox";
        if (lower.Contains("opera")) return "Opera";
        if (lower.Contains("spotify")) return "Spotify";
        if (lower.Contains("music")) return "Music";
        if (lower.Contains("vlc")) return "VLC";
        return Path.GetFileNameWithoutExtension(appId);
    }

    private static async Task<(BitmapSource? cover, BitmapSource? blurred, Color dominant)> LoadThumbnailAndBackdropAsync(
        IRandomAccessStreamReference thumbRef)
    {
        try
        {
            using IRandomAccessStreamWithContentType winrtStream = await thumbRef.OpenReadAsync();
            using var mem = new MemoryStream();
            using (var netStream = winrtStream.AsStreamForRead())
            {
                await netStream.CopyToAsync(mem);
            }
            if (mem.Length == 0) return (null, null, Color.FromRgb(255, 110, 165));

            mem.Position = 0;
            var rawBmp = new BitmapImage();
            rawBmp.BeginInit();
            rawBmp.StreamSource = mem;
            rawBmp.CacheOption = BitmapCacheOption.OnLoad;
            rawBmp.DecodePixelWidth = 180; // Crisp yet super lightweight
            rawBmp.EndInit();
            rawBmp.Freeze();

            // Convert to Bgra32 for fast dominant-color extraction & velvety pre-blurred backdrop
            var formatted = new FormatConvertedBitmap(rawBmp, PixelFormats.Bgra32, null, 0);
            formatted.Freeze();

            int w = formatted.PixelWidth;
            int h = formatted.PixelHeight;
            int stride = w * 4;
            byte[] pixels = new byte[h * stride];
            formatted.CopyPixels(pixels, stride, 0);

            // 1. Center-crop square CoverArt (trims black YouTube 16:9 letterbox bars automatically!)
            BitmapSource coverArt = CropCenterClean(formatted, pixels, w, h, stride);

            // 2. Extract vibrant dominant accent color from the artwork
            Color dominant = ExtractVibrantColor(pixels, w, h, stride);

            // 3. Create velvety pre-blurred ambient backdrop (downscaled + 3-pass box blur)
            BitmapSource blurred = CreatePreBlurredBackdrop(formatted);

            return (coverArt, blurred, dominant);
        }
        catch
        {
            return (null, null, Color.FromRgb(255, 110, 165));
        }
    }

    private static BitmapSource CropCenterClean(FormatConvertedBitmap src, byte[] pixels, int w, int h, int stride)
    {
        // Detect & trim dark horizontal letterbox bars (very common on YouTube 4:3/16:9 SMTC thumbnails)
        int top = 0;
        int bottom = h - 1;
        while (top < h / 4 && IsDarkRow(pixels, top, w, stride)) top++;
        while (bottom > h * 3 / 4 && IsDarkRow(pixels, bottom, w, stride)) bottom--;

        int cleanH = Math.Max(16, bottom - top + 1);
        int side = Math.Min(w, cleanH);
        int x = Math.Max(0, (w - side) / 2);
        int y = Math.Max(0, top + (cleanH - side) / 2);

        var cropped = new CroppedBitmap(src, new System.Windows.Int32Rect(x, y, side, side));
        cropped.Freeze();
        return cropped;
    }

    private static bool IsDarkRow(byte[] pixels, int y, int w, int stride)
    {
        int sum = 0;
        int rowOffset = y * stride;
        int step = Math.Max(1, w / 24);
        int samples = 0;
        for (int x = 0; x < w; x += step)
        {
            int idx = rowOffset + x * 4;
            sum += pixels[idx] + pixels[idx + 1] + pixels[idx + 2];
            samples++;
        }
        return samples > 0 && (sum / (samples * 3)) < 18;
    }

    private static Color ExtractVibrantColor(byte[] pixels, int w, int h, int stride)
    {
        double rSum = 0, gSum = 0, bSum = 0, weightSum = 0;
        for (int y = h / 6; y < h * 5 / 6; y += 3)
        {
            int row = y * stride;
            for (int x = w / 6; x < w * 5 / 6; x += 3)
            {
                int idx = row + x * 4;
                byte b = pixels[idx];
                byte g = pixels[idx + 1];
                byte r = pixels[idx + 2];
                int max = Math.Max(r, Math.Max(g, b));
                int min = Math.Min(r, Math.Min(g, b));
                if (max < 40) continue; // ignore near-black letterbox
                double sat = (max - min) / (double)Math.Max(1, max);
                double weight = 0.25 + sat * sat * 4.0;
                rSum += r * weight;
                gSum += g * weight;
                bSum += b * weight;
                weightSum += weight;
            }
        }

        if (weightSum < 1.0)
            return Color.FromRgb(255, 105, 165);

        byte fr = (byte)Math.Clamp((int)(rSum / weightSum * 1.12), 55, 255);
        byte fg = (byte)Math.Clamp((int)(gSum / weightSum * 1.12), 55, 255);
        byte fb = (byte)Math.Clamp((int)(bSum / weightSum * 1.12), 55, 255);
        return Color.FromRgb(fr, fg, fb);
    }

    private static BitmapSource CreatePreBlurredBackdrop(BitmapSource src)
    {
        // Scale down to 96x32 and apply 2 fast box-blur passes -> smooth glass-blur with ZERO runtime cost!
        const int bw = 96;
        const int bh = 32;
        var scaled = new TransformedBitmap(src, new ScaleTransform(bw / (double)src.PixelWidth, bh / (double)src.PixelHeight));
        var fmt = new FormatConvertedBitmap(scaled, PixelFormats.Bgra32, null, 0);

        int stride = bw * 4;
        byte[] bufA = new byte[bh * stride];
        byte[] bufB = new byte[bh * stride];
        fmt.CopyPixels(bufA, stride, 0);

        for (int pass = 0; pass < 2; pass++)
        {
            // Horizontal 5-tap blur
            for (int y = 0; y < bh; y++)
            {
                int row = y * stride;
                for (int x = 0; x < bw; x++)
                {
                    int bSum = 0, gSum = 0, rSum = 0, cnt = 0;
                    for (int dx = -2; dx <= 2; dx++)
                    {
                        int nx = Math.Clamp(x + dx, 0, bw - 1);
                        int i = row + nx * 4;
                        bSum += bufA[i]; gSum += bufA[i + 1]; rSum += bufA[i + 2]; cnt++;
                    }
                    int dst = row + x * 4;
                    bufB[dst] = (byte)(bSum / cnt);
                    bufB[dst + 1] = (byte)(gSum / cnt);
                    bufB[dst + 2] = (byte)(rSum / cnt);
                    bufB[dst + 3] = 255;
                }
            }
            // Vertical 3-tap blur
            for (int y = 0; y < bh; y++)
            {
                for (int x = 0; x < bw; x++)
                {
                    int bSum = 0, gSum = 0, rSum = 0, cnt = 0;
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        int ny = Math.Clamp(y + dy, 0, bh - 1);
                        int i = ny * stride + x * 4;
                        bSum += bufB[i]; gSum += bufB[i + 1]; rSum += bufB[i + 2]; cnt++;
                    }
                    int dst = y * stride + x * 4;
                    bufA[dst] = (byte)(bSum / cnt);
                    bufA[dst + 1] = (byte)(gSum / cnt);
                    bufA[dst + 2] = (byte)(rSum / cnt);
                    bufA[dst + 3] = 255;
                }
            }
        }

        var wb = BitmapSource.Create(bw, bh, 96, 96, PixelFormats.Bgra32, null, bufA, stride);
        wb.Freeze();
        return wb;
    }

    public void Dispose()
    {
        _disposed = true;
        _pollTimer?.Dispose();
    }
}
