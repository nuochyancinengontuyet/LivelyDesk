using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;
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
    public BitmapSource? SquareThumb { get; init; }
    public BitmapSource? BlurredBackdrop { get; init; }
    public Color DominantColor { get; init; } = Color.FromRgb(255, 110, 165);
}

/// <summary>
/// Reads live Windows Global System Media Transport Controls (SMTC) for YouTube, Spotify, etc.
/// Automatically detects when browsers send a generic Chrome/Edge icon instead of real video art,
/// refreshes whenever SMTC artwork updates, and falls back to fetching the real YouTube thumbnail!
/// </summary>
public sealed class WindowsMediaSessionService : IDisposable
{
    private static readonly HttpClient Http = CreateHttpClient();
    private static readonly Regex VideoIdRegex = new("\"videoId\":\"([a-zA-Z0-9_-]{11})\"", RegexOptions.Compiled);

    private readonly object _lock = new();
    private readonly Dictionary<string, (BitmapSource? art, BitmapSource? square, Color dominant)> _ytThumbCache = new();
    private readonly HashSet<string> _ytFetchInFlight = new();

    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _currentSession;
    private MediaTrackInfo _current = new();
    private string _lastTrackKey = "";
    private long _lastThumbSignature;
    private bool _hasRealArtwork;
    private bool _disposed;
    private Timer? _pollTimer;

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent",
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Safari/537.36");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "en-US,en;q=0.9");
        return client;
    }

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

            _pollTimer = new Timer(_ => _ = UpdateMediaInfoAsync(), null, 1500, 1500);
        }
        catch { }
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
                    _lastThumbSignature = 0;
                    _hasRealArtwork = false;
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

            string title = CleanTitle((props.Title ?? "").Trim());
            string artist = (props.Artist ?? "").Trim();
            if (string.IsNullOrEmpty(artist))
                artist = (props.AlbumArtist ?? props.Subtitle ?? "").Trim();

            string sourceApp = FormatSourceApp(session.SourceAppUserModelId);
            bool isBrowser = sourceApp is "Chrome" or "Edge" or "Brave" or "Firefox" or "Opera";

            if (string.IsNullOrEmpty(title))
            {
                lock (_lock)
                {
                    _current = new MediaTrackInfo();
                    _lastTrackKey = "";
                    _lastThumbSignature = 0;
                    _hasRealArtwork = false;
                }
                return;
            }

            string trackKey = $"{title}|{artist}|{sourceApp}";
            bool trackChanged;
            BitmapSource? coverArt;
            BitmapSource? squareThumb;
            Color dominantColor;
            long prevSig;
            bool alreadyHasReal;

            lock (_lock)
            {
                trackChanged = trackKey != _lastTrackKey;
                coverArt = trackChanged ? null : _current.CoverArt;
                squareThumb = trackChanged ? null : _current.SquareThumb;
                dominantColor = trackChanged ? Color.FromRgb(255, 110, 165) : _current.DominantColor;
                prevSig = trackChanged ? 0 : _lastThumbSignature;
                alreadyHasReal = !trackChanged && _hasRealArtwork;
            }

            // Always inspect SMTC thumbnail when track changed OR when we don't have real artwork yet!
            bool gotRealFromSmtc = alreadyHasReal;
            long newSig = prevSig;

            if (props.Thumbnail != null && (trackChanged || !alreadyHasReal))
            {
                var (bytes, sig) = await ReadStreamBytesAsync(props.Thumbnail);
                if (bytes != null && bytes.Length > 0 && (sig != prevSig || trackChanged))
                {
                    newSig = sig;
                    var decoded = DecodeArtwork(bytes);
                    if (decoded.art != null && !decoded.isBrowserLogo)
                    {
                        coverArt = decoded.art;
                        squareThumb = decoded.square;
                        dominantColor = decoded.dominant;
                        gotRealFromSmtc = true;
                    }
                    // Notice: if decoded.isBrowserLogo is true (Google Chrome / Edge icon!),
                    // we intentionally REJECT it instead of showing the Google logo!
                }
            }

            // Check cached YouTube thumbnail if SMTC gave no artwork or only gave the Google Chrome logo
            if (!gotRealFromSmtc && isBrowser)
            {
                bool foundCached = false;
                lock (_lock)
                {
                    if (_ytThumbCache.TryGetValue(trackKey, out var cached) && cached.art != null)
                    {
                        coverArt = cached.art;
                        squareThumb = cached.square;
                        dominantColor = cached.dominant;
                        gotRealFromSmtc = true;
                        foundCached = true;
                    }
                }

                if (!foundCached)
                {
                    TriggerYouTubeThumbnailFetch(trackKey, title, artist);
                }
            }

            lock (_lock)
            {
                _lastTrackKey = trackKey;
                _lastThumbSignature = newSig;
                _hasRealArtwork = gotRealFromSmtc;
                _current = new MediaTrackInfo
                {
                    Title = title,
                    Artist = string.IsNullOrEmpty(artist) ? sourceApp : artist,
                    SourceApp = sourceApp,
                    IsPlaying = isPlaying,
                    HasSession = true,
                    CoverArt = coverArt,
                    SquareThumb = squareThumb,
                    BlurredBackdrop = coverArt,
                    DominantColor = dominantColor
                };
            }
        }
        catch
        {
            // Ignore transient WinRT COM errors when a tab closes mid-query
        }
    }

    private void TriggerYouTubeThumbnailFetch(string trackKey, string title, string artist)
    {
        lock (_lock)
        {
            if (!_ytFetchInFlight.Add(trackKey)) return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                string query = string.IsNullOrWhiteSpace(artist) || artist is "Chrome" or "Edge" or "Brave" or "Firefox" or "YouTube"
                    ? title
                    : $"{title} {artist}";

                string url = $"https://www.youtube.com/results?search_query={Uri.EscapeDataString(query)}";
                string html = await Http.GetStringAsync(url);
                var match = VideoIdRegex.Match(html);
                if (!match.Success) return;

                string videoId = match.Groups[1].Value;
                byte[]? imgBytes = null;

                // Try high-res YouTube thumbnail first, fall back to hqdefault
                foreach (string variant in new[] { "maxresdefault.jpg", "sddefault.jpg", "hqdefault.jpg" })
                {
                    try
                    {
                        using var resp = await Http.GetAsync($"https://i.ytimg.com/vi/{videoId}/{variant}");
                        if (resp.IsSuccessStatusCode)
                        {
                            var data = await resp.Content.ReadAsByteArrayAsync();
                            if (data.Length > 4000)
                            {
                                imgBytes = data;
                                break;
                            }
                        }
                    }
                    catch { }
                }

                if (imgBytes == null) return;

                var decoded = DecodeArtwork(imgBytes);
                if (decoded.art == null) return;

                lock (_lock)
                {
                    if (_ytThumbCache.Count > 40) _ytThumbCache.Clear();
                    _ytThumbCache[trackKey] = (decoded.art, decoded.square, decoded.dominant);

                    // Update active track immediately if still playing the same song!
                    if (_lastTrackKey == trackKey)
                    {
                        _hasRealArtwork = true;
                        _current = new MediaTrackInfo
                        {
                            Title = _current.Title,
                            Artist = _current.Artist,
                            SourceApp = _current.SourceApp,
                            IsPlaying = _current.IsPlaying,
                            HasSession = _current.HasSession,
                            CoverArt = decoded.art,
                            SquareThumb = decoded.square,
                            BlurredBackdrop = decoded.art,
                            DominantColor = decoded.dominant
                        };
                    }
                }
            }
            catch
            {
                // Network unavailable — silently keep clean ambient gradient
            }
            finally
            {
                lock (_lock) _ytFetchInFlight.Remove(trackKey);
            }
        });
    }

    private static string CleanTitle(string raw)
    {
        // Strip leading browser notification badge like "(2) " and trailing " - YouTube"
        raw = Regex.Replace(raw, @"^\(\d+\)\s*", "");
        const string suffix = " - YouTube";
        if (raw.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && raw.Length > suffix.Length)
            return raw[..^suffix.Length].Trim();
        return raw.Trim();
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

    private static async Task<(byte[]? bytes, long signature)> ReadStreamBytesAsync(IRandomAccessStreamReference thumbRef)
    {
        try
        {
            using IRandomAccessStreamWithContentType winrtStream = await thumbRef.OpenReadAsync();
            using var mem = new MemoryStream();
            using (var netStream = winrtStream.AsStreamForRead())
            {
                await netStream.CopyToAsync(mem);
            }
            byte[] arr = mem.ToArray();
            if (arr.Length == 0) return (null, 0);

            // Lightweight signature combining length + sampled bytes
            long sig = arr.Length * 31L;
            int step = Math.Max(1, arr.Length / 32);
            for (int i = 0; i < arr.Length; i += step)
                sig = sig * 131L + arr[i];
            return (arr, sig);
        }
        catch
        {
            return (null, 0);
        }
    }

    private static (BitmapSource? art, BitmapSource? square, Color dominant, bool isBrowserLogo) DecodeArtwork(byte[] imgBytes)
    {
        try
        {
            using var mem = new MemoryStream(imgBytes);
            var rawBmp = new BitmapImage();
            rawBmp.BeginInit();
            rawBmp.StreamSource = mem;
            rawBmp.CacheOption = BitmapCacheOption.OnLoad;
            rawBmp.DecodePixelWidth = 640; // High-resolution decode for ultra-sharp square cover & backdrop
            rawBmp.EndInit();
            rawBmp.Freeze();

            var formatted = new FormatConvertedBitmap(rawBmp, PixelFormats.Bgra32, null, 0);
            formatted.Freeze();

            int w = formatted.PixelWidth;
            int h = formatted.PixelHeight;
            int stride = w * 4;
            byte[] pixels = new byte[h * stride];
            formatted.CopyPixels(pixels, stride, 0);

            bool isBrowserLogo = DetectBrowserLogo(pixels, w, h, stride);
            if (isBrowserLogo)
            {
                return (null, null, Color.FromRgb(255, 105, 165), true);
            }

            var (cleanFullArt, cleanPixels, cw, ch) = TrimBlackLetterbox(formatted, pixels, w, h, stride);
            BitmapSource crispSquare = CreateCrispSquareThumbnail(cleanPixels, cw, ch, targetSize: 96);
            Color dominant = ExtractVibrantColor(pixels, w, h, stride);
            return (cleanFullArt, crispSquare, dominant, false);
        }
        catch
        {
            return (null, null, Color.FromRgb(255, 105, 165), false);
        }
    }

    private static BitmapSource CreateCrispSquareThumbnail(byte[] pixels, int w, int h, int targetSize)
    {
        // Exact area-averaging downscale + subtle sharpening -> razor-sharp 40x40 square cover on any DPI!
        int side = Math.Min(w, h);
        int cropX = (w - side) / 2;
        int cropY = (h - side) / 2;
        int srcStride = w * 4;

        byte[] dst = new byte[targetSize * targetSize * 4];
        int dstStride = targetSize * 4;
        double scale = (double)side / targetSize;

        for (int dy = 0; dy < targetSize; dy++)
        {
            double sy0 = cropY + dy * scale;
            double sy1 = cropY + (dy + 1) * scale;
            int iy0 = Math.Clamp((int)Math.Floor(sy0), 0, h - 1);
            int iy1 = Math.Clamp((int)Math.Ceiling(sy1), iy0 + 1, h);

            for (int dx = 0; dx < targetSize; dx++)
            {
                double sx0 = cropX + dx * scale;
                double sx1 = cropX + (dx + 1) * scale;
                int ix0 = Math.Clamp((int)Math.Floor(sx0), 0, w - 1);
                int ix1 = Math.Clamp((int)Math.Ceiling(sx1), ix0 + 1, w);

                double bSum = 0, gSum = 0, rSum = 0, cnt = 0;
                for (int sy = iy0; sy < iy1; sy++)
                {
                    int row = sy * srcStride;
                    for (int sx = ix0; sx < ix1; sx++)
                    {
                        int idx = row + sx * 4;
                        bSum += pixels[idx];
                        gSum += pixels[idx + 1];
                        rSum += pixels[idx + 2];
                        cnt += 1.0;
                    }
                }

                int dIdx = dy * dstStride + dx * 4;
                dst[dIdx] = (byte)Math.Clamp((int)(bSum / cnt), 0, 255);
                dst[dIdx + 1] = (byte)Math.Clamp((int)(gSum / cnt), 0, 255);
                dst[dIdx + 2] = (byte)Math.Clamp((int)(rSum / cnt), 0, 255);
                dst[dIdx + 3] = 255;
            }
        }

        // Gentle unsharp-mask pass (amount 0.35) so tiny 40x40 thumbnail looks razor-crisp ("nét căng")!
        byte[] sharp = (byte[])dst.Clone();
        const double amount = 0.35;
        for (int y = 1; y < targetSize - 1; y++)
        {
            for (int x = 1; x < targetSize - 1; x++)
            {
                int i = y * dstStride + x * 4;
                int u = (y - 1) * dstStride + x * 4;
                int d = (y + 1) * dstStride + x * 4;
                int l = y * dstStride + (x - 1) * 4;
                int r = y * dstStride + (x + 1) * 4;
                for (int c = 0; c < 3; c++)
                {
                    double blur = (dst[u + c] + dst[d + c] + dst[l + c] + dst[r + c]) * 0.25;
                    double v = dst[i + c] + (dst[i + c] - blur) * amount;
                    sharp[i + c] = (byte)Math.Clamp((int)Math.Round(v), 0, 255);
                }
            }
        }

        var wb = BitmapSource.Create(targetSize, targetSize, 96, 96, PixelFormats.Bgra32, null, sharp, dstStride);
        wb.Freeze();
        return wb;
    }

    private static bool DetectBrowserLogo(byte[] pixels, int w, int h, int stride)
    {
        // Real YouTube thumbnails & Spotify covers are full-bleed opaque rectangles (all 4 corners opaque!).
        // Browser fallback logos (Google Chrome / Edge / Brave round icon) have transparent or pure-white corners!
        int inset = Math.Max(1, Math.Min(w, h) / 28);
        (int x, int y)[] corners =
        [
            (inset, inset),
            (w - 1 - inset, inset),
            (inset, h - 1 - inset),
            (w - 1 - inset, h - 1 - inset)
        ];

        int transparentCorners = 0;
        foreach (var (cx, cy) in corners)
        {
            int idx = cy * stride + cx * 4;
            byte alpha = pixels[idx + 3];
            if (alpha < 60) transparentCorners++;
        }

        // 2+ transparent corners -> circular/padded browser app icon (Chrome/Edge/Firefox logo!), NOT real video art!
        if (transparentCorners >= 2)
            return true;

        // Also detect Google Chrome logo drawn on solid white square (all 4 corners pure white + classic Chrome colors)
        if (Math.Abs(w - h) <= 4)
        {
            int pureWhiteCorners = 0;
            foreach (var (cx, cy) in corners)
            {
                int idx = cy * stride + cx * 4;
                if (pixels[idx] > 246 && pixels[idx + 1] > 246 && pixels[idx + 2] > 246)
                    pureWhiteCorners++;
            }
            // Check center pixel for Chrome's signature blue circle (R<95, G:115..175, B>215)
            int midIdx = (h / 2) * stride + (w / 2) * 4;
            byte mb = pixels[midIdx], mg = pixels[midIdx + 1], mr = pixels[midIdx + 2];
            bool chromeCenterBlue = mb > 205 && mg is >= 100 and <= 185 && mr < 105;
            if (pureWhiteCorners == 4 && chromeCenterBlue)
                return true;
        }

        return false;
    }

    private static (BitmapSource bmp, byte[] pixels, int w, int h) TrimBlackLetterbox(
        FormatConvertedBitmap src, byte[] pixels, int w, int h, int stride)
    {
        int top = 0;
        int bottom = h - 1;
        while (top < h / 4 && IsDarkRow(pixels, top, w, stride)) top++;
        while (bottom > h * 3 / 4 && IsDarkRow(pixels, bottom, w, stride)) bottom--;

        int cleanH = Math.Max(24, bottom - top + 1);
        if (top == 0 && cleanH == h)
            return (src, pixels, w, h);

        var cropped = new CroppedBitmap(src, new System.Windows.Int32Rect(0, top, w, cleanH));
        cropped.Freeze();

        byte[] cleanPixels = new byte[cleanH * stride];
        System.Buffer.BlockCopy(pixels, top * stride, cleanPixels, 0, cleanPixels.Length);
        return (cropped, cleanPixels, w, cleanH);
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
                if (max < 40) continue;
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

    public void Dispose()
    {
        _disposed = true;
        _pollTimer?.Dispose();
    }
}
