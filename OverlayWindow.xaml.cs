using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using LivelyDesk.Audio;
using LivelyDesk.Effects;
using LivelyDesk.Models;
using LivelyDesk.Native;

namespace LivelyDesk;

public partial class OverlayWindow : Window
{
    private readonly AppSettings _settings;
    private readonly WasapiAudioVisualizer _audio;
    private readonly WindowsMediaSessionService _media;
    private readonly GlobalMouseHook _mouseHook;
    private readonly OverlaySurface _surface;

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private double _lastTime;
    private double _fullscreenCheckAccum;
    private double _topmostCheckAccum;
    private bool _isOtherAppFullscreen;

    // Live FPS telemetry
    private int _fpsFrameCount;
    private double _fpsAccum;
    public double CurrentFps { get; private set; }
    public int RenderTier => RenderCapability.Tier >> 16;

    public OverlayWindow(AppSettings settings, WasapiAudioVisualizer audio, WindowsMediaSessionService media, GlobalMouseHook mouseHook)
    {
        InitializeComponent();
        _settings = settings;
        _audio = audio;
        _media = media;
        _mouseHook = mouseHook;

        // Cover primary screen
        Left = 0;
        Top = 0;
        Width = SystemParameters.PrimaryScreenWidth;
        Height = SystemParameters.PrimaryScreenHeight;

        _surface = new OverlaySurface(_settings, _audio, _media);
        RootGrid.Children.Add(_surface);

        _mouseHook.TryCaptureLeftButtonDown = OnTryCaptureLeftDown;
        _mouseHook.LeftButtonUp += OnGlobalLeftButtonUp;
        _mouseHook.MouseClicked += OnGlobalMouseClicked;
        SourceInitialized += (_, _) => Win32Interop.EnableHardwareGpuTransparentOverlay(this);
        Loaded += (_, _) =>
        {
            _lastTime = _clock.Elapsed.TotalSeconds;
            CompositionTarget.Rendering += OnRenderFrame;
        };
        Closed += (_, _) =>
        {
            CompositionTarget.Rendering -= OnRenderFrame;
            _mouseHook.TryCaptureLeftButtonDown = null;
            _mouseHook.LeftButtonUp -= OnGlobalLeftButtonUp;
            _mouseHook.MouseClicked -= OnGlobalMouseClicked;
        };
    }

    private Point PhysicalToDip(int px, int py)
    {
        var source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget != null)
        {
            var m = source.CompositionTarget.TransformFromDevice;
            return m.Transform(new Point(px, py));
        }
        return new Point(px, py);
    }

    private double GetBaselineY()
    {
        double baseY = _settings.AnchorToScreenBottom
            ? (ActualHeight > 0 ? ActualHeight : SystemParameters.PrimaryScreenHeight)
            : SystemParameters.WorkArea.Bottom;
        return baseY - _settings.VerticalOffset;
    }

    private bool OnTryCaptureLeftDown(int px, int py)
    {
        if (_settings.IsPaused || (_settings.PauseOnFullscreen && _isOtherAppFullscreen) || !_settings.PetEnabled)
            return false;

        var pt = PhysicalToDip(px, py);
        double h = ActualHeight > 0 ? ActualHeight : SystemParameters.PrimaryScreenHeight;
        return _surface.TryStartPetDrag(pt.X, pt.Y, GetBaselineY(), h);
    }

    private void OnGlobalLeftButtonUp(int px, int py)
    {
        var pt = PhysicalToDip(px, py);
        double w = ActualWidth > 0 ? ActualWidth : SystemParameters.PrimaryScreenWidth;
        double h = ActualHeight > 0 ? ActualHeight : SystemParameters.PrimaryScreenHeight;
        _surface.EndPetDrag(pt.X, pt.Y, w, h, GetBaselineY());
    }

    private void OnGlobalMouseClicked(int px, int py, bool isRightClick)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_settings.IsPaused || (_settings.PauseOnFullscreen && _isOtherAppFullscreen))
                return;

            var pt = PhysicalToDip(px, py);
            double h = ActualHeight > 0 ? ActualHeight : SystemParameters.PrimaryScreenHeight;
            _surface.OnClick(pt.X, pt.Y, isRightClick, GetBaselineY(), h);
        });
    }

    private void OnRenderFrame(object? sender, EventArgs e)
    {
        double now = _clock.Elapsed.TotalSeconds;
        double rawDt = now - _lastTime;
        if (rawDt <= 0.0005) return; // Guard duplicate same-timestamp callback in WPF
        _lastTime = now;

        // Track actual rendered FPS (uncapped native monitor VSync: 60/120/144/165/240Hz!)
        _fpsFrameCount++;
        _fpsAccum += rawDt;
        if (_fpsAccum >= 0.5)
        {
            CurrentFps = _fpsFrameCount / _fpsAccum;
            _fpsFrameCount = 0;
            _fpsAccum = 0;
        }

        double dt = Math.Clamp(rawDt, 0.001, 0.05);

        // Check fullscreen app every 0.8s
        _fullscreenCheckAccum += dt;
        if (_fullscreenCheckAccum >= 0.8)
        {
            _fullscreenCheckAccum = 0;
            if (_settings.PauseOnFullscreen)
            {
                var source = PresentationSource.FromVisual(this);
                double scaleX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
                double scaleY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;
                int screenW = (int)(SystemParameters.PrimaryScreenWidth * scaleX);
                int screenH = (int)(SystemParameters.PrimaryScreenHeight * scaleY);
                _isOtherAppFullscreen = Win32Interop.IsOtherAppFullscreen(screenW, screenH);
            }
            else
            {
                _isOtherAppFullscreen = false;
            }
        }

        bool suspended = _settings.IsPaused || (_settings.PauseOnFullscreen && _isOtherAppFullscreen);
        if (suspended)
        {
            if (_surface.HasVisibleContent)
            {
                _surface.SetSuspended(true);
            }
            return;
        }

        var rawCursor = Win32Interop.GetPhysicalCursorPosition();
        var cursorDip = PhysicalToDip(rawCursor.X, rawCursor.Y);
        double baselineY = GetBaselineY();

        // Keep overlay cleanly above taskbar
        _topmostCheckAccum += dt;
        if (_topmostCheckAccum >= 1.5)
        {
            _topmostCheckAccum = 0;
            if (_settings.AnchorToScreenBottom)
            {
                Win32Interop.EnsureTopmost(this);
            }
        }

        _surface.SetSuspended(false);
        _surface.Tick(dt, ActualWidth, ActualHeight, baselineY, cursorDip);
    }

    private sealed class OverlaySurface : FrameworkElement
    {
        private readonly AppSettings _settings;
        private readonly WasapiAudioVisualizer _audio;
        private readonly WindowsMediaSessionService _media;
        private readonly ParticleEngine _particles = new();
        private readonly CursorFxEngine _cursorFx = new();
        private readonly AudioVisualizerRenderer _visualizer = new();
        private readonly DesktopPetEngine _pet = new();
        private readonly MediaCardRenderer _mediaCard = new();

        private Point _lastCursor;
        private double _workBottom;
        private bool _suspended;

        public bool HasVisibleContent => !_suspended;

        public OverlaySurface(AppSettings settings, WasapiAudioVisualizer audio, WindowsMediaSessionService media)
        {
            _settings = settings;
            _audio = audio;
            _media = media;
            IsHitTestVisible = false;
            // Hardware linear GPU sampling — silky smooth at 144Hz+ with crisp quality
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.Linear);
        }

        public void SetSuspended(bool suspended)
        {
            if (_suspended != suspended)
            {
                _suspended = suspended;
                InvalidateVisual();
            }
        }

        public bool TryStartPetDrag(double x, double y, double workBottom, double screenHeight)
        {
            if (_suspended || !_settings.PetEnabled) return false;
            if (_pet.HitTest(x, y, workBottom, screenHeight, _settings))
            {
                _pet.StartDrag(x, y, workBottom, screenHeight, _settings);
                return true;
            }
            return false;
        }

        public void EndPetDrag(double x, double y, double screenWidth, double screenHeight, double workBottom)
        {
            _pet.EndDrag(x, y, screenWidth, screenHeight, workBottom, _settings);
        }

        public void OnClick(double x, double y, bool isRightClick, double workBottom, double screenHeight)
        {
            _cursorFx.OnClick(x, y, isRightClick, _settings);
            _pet.OnClick(x, y, workBottom, screenHeight, _settings);
        }

        public void Tick(double dt, double width, double height, double workBottom, Point cursor)
        {
            _workBottom = workBottom;
            Vector cursorVel = (cursor - _lastCursor) / dt;
            _lastCursor = cursor;

            _mediaCard.Update(dt, width, _media, _settings);

            // Unified bottom-left taskbar dock + free-draggable Chimera Pet anywhere on screen!
            _particles.Update(dt, width, height, cursor, cursorVel, _settings);
            _cursorFx.Update(dt, cursor, _settings);
            _visualizer.Update(dt, _audio);
            _pet.Update(dt, width, height, workBottom, cursor, _audio.BassEnergy, _settings, mediaCardRightEdge: 0);

            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (_suspended) return;

            double w = ActualWidth > 0 ? ActualWidth : SystemParameters.PrimaryScreenWidth;
            double h = ActualHeight > 0 ? ActualHeight : SystemParameters.PrimaryScreenHeight;
            double baseline = _workBottom > 0 ? _workBottom : SystemParameters.WorkArea.Bottom;

            // Layered compositing: Particles -> YouTube Backdrop -> Audio Wave -> Track Title -> Chimera Pet -> Cursor FX
            _particles.Render(dc, _settings);
            _mediaCard.RenderBackdrop(dc, w, baseline, _settings);
            _visualizer.Render(dc, w, baseline, _settings, _audio.IsAudioActive, mediaCardRightEdge: 0);
            _mediaCard.RenderText(dc, w, baseline, _audio.BassEnergy, _settings);
            _pet.Render(dc, baseline, h, _settings);
            _cursorFx.Render(dc, _settings);
        }
    }
}
