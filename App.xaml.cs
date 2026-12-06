using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows;
using LivelyDesk.Audio;
using LivelyDesk.Models;
using LivelyDesk.Native;
using LivelyDesk.Services;
using WinForms = System.Windows.Forms;

namespace LivelyDesk;

public partial class App : System.Windows.Application
{
    private Mutex? _singleInstanceMutex;
    private AppSettings _settings = null!;
    private WasapiAudioVisualizer _audio = null!;
    private WindowsMediaSessionService _media = null!;
    private GlobalMouseHook _mouseHook = null!;
    private OverlayWindow _overlay = null!;
    private ControlPanelWindow _controlPanel = null!;
    private WinForms.NotifyIcon _trayIcon = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += (_, args) =>
        {
            LogCrash(args.Exception);
            System.Windows.MessageBox.Show($"LivelyDesk gặp lỗi:\n{args.Exception.Message}", "LivelyDesk Error",
                MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex) LogCrash(ex);
        };

        try
        {
            _singleInstanceMutex = new Mutex(true, "LivelyDesk_SingleInstance_Mutex", out bool createdNew);
            if (!createdNew)
            {
                System.Windows.MessageBox.Show("LivelyDesk đang chạy ở khay hệ thống (System Tray) rồi!", "LivelyDesk",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                Shutdown();
                return;
            }

            // Enforce full DirectX GPU hardware rendering mode
            System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.Default;

            _settings = AppSettings.Load();
            if (_settings.UseDedicatedGpu)
            {
                Win32Interop.SetHighPerformanceGpuPreference(true);
            }
            if (_settings.StartWithWindows)
            {
                // Keep Windows Startup Registry pointing to the latest running executable path
                Win32Interop.SetStartWithWindows(true);
            }

            _audio = new WasapiAudioVisualizer();
            _audio.Start();

            _media = new WindowsMediaSessionService();
            _media.Start();

            _mouseHook = new GlobalMouseHook();
            try { _mouseHook.Start(); } catch { }

            _overlay = new OverlayWindow(_settings, _audio, _media, _mouseHook);
            _overlay.Show();

            _controlPanel = new ControlPanelWindow(_settings, ExitApp, () => (_overlay.CurrentFps, _overlay.RenderTier));
            SetupTrayIcon();

            // Show control panel on first launch so user sees everything immediately
            _controlPanel.Show();
            _controlPanel.Activate();

            // Silent background check for GitHub Releases update after 3s
            _ = CheckUpdateOnStartupAsync();
        }
        catch (Exception ex)
        {
            LogCrash(ex);
            System.Windows.MessageBox.Show($"Không thể khởi động LivelyDesk:\n{ex.Message}", "LivelyDesk Error",
                MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
        }
    }

    private static void LogCrash(Exception ex)
    {
        try
        {
            var dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LivelyDesk");
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.AppendAllText(System.IO.Path.Combine(dir, "crash.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\n\n");
        }
        catch { }
    }

    private void SetupTrayIcon()
    {
        _trayIcon = new WinForms.NotifyIcon
        {
            Text = "LivelyDesk — Làm sống động màn hình",
            Icon = CreateSparkleTrayIcon(),
            Visible = true
        };

        var menu = new WinForms.ContextMenuStrip();

        menu.Items.Add("🎛️ Mở bảng điều khiển", null, (_, _) => ShowControlPanel());
        menu.Items.Add(new WinForms.ToolStripSeparator());

        // Quick preset submenu
        var presetMenu = new WinForms.ToolStripMenuItem("🎨 Đổi Preset nhanh");
        string[] presets = ["Sakura Chill", "Cyberpunk Neon", "Winter Night", "Firefly Forest", "Starry Night"];
        foreach (var p in presets)
        {
            presetMenu.DropDownItems.Add(p, null, (_, _) =>
            {
                _settings.ApplyPreset(p);
                _settings.Save();
                _controlPanel.SyncFromSettings();
            });
        }
        menu.Items.Add(presetMenu);

        // Quick Cursor FX submenu
        var cursorMenu = new WinForms.ToolStripMenuItem("✨ Đổi nhanh hiệu ứng chuột");
        (string label, CursorTrailStyle style)[] cursorModes =
        [
            ("✨ Bụi sao (Stardust)", CursorTrailStyle.Stardust),
            ("🌈 Dải lụa Neon", CursorTrailStyle.NeonRibbon),
            ("⭐ Ngôi sao xoay", CursorTrailStyle.Sparkles),
            ("🌸 Cánh hoa anh đào", CursorTrailStyle.SakuraPetals),
            ("⚡ Tia sét Cyber", CursorTrailStyle.Lightning),
            ("🔥 Lửa ma thuật", CursorTrailStyle.MagicFlame),
            ("🫧 Bong bóng cầu vồng", CursorTrailStyle.RainbowBubbles),
            ("🐾 Dấu chân Chimera", CursorTrailStyle.PawPrints),
            ("🪐 Quỹ đạo tinh vân", CursorTrailStyle.OrbitHalo),
            ("🎯 Vòng ngắm Cyber", CursorTrailStyle.CyberReticle),
        ];
        foreach (var (label, style) in cursorModes)
        {
            cursorMenu.DropDownItems.Add(label, null, (_, _) =>
            {
                _settings.CursorFxEnabled = true;
                _settings.CursorTrailStyle = style;
                _settings.Save();
                _controlPanel.SyncFromSettings();
            });
        }
        menu.Items.Add(cursorMenu);

        var toggleParticles = new WinForms.ToolStripMenuItem("🌸 Bật/Tắt Hạt phủ") { CheckOnClick = true, Checked = _settings.ParticlesEnabled };
        toggleParticles.Click += (_, _) => { _settings.ParticlesEnabled = toggleParticles.Checked; _settings.Save(); _controlPanel.SyncFromSettings(); };

        var toggleCursor = new WinForms.ToolStripMenuItem("✨ Bật/Tắt Hiệu ứng chuột") { CheckOnClick = true, Checked = _settings.CursorFxEnabled };
        toggleCursor.Click += (_, _) => { _settings.CursorFxEnabled = toggleCursor.Checked; _settings.Save(); _controlPanel.SyncFromSettings(); };

        var toggleVis = new WinForms.ToolStripMenuItem("🎵 Bật/Tắt Sóng nhạc") { CheckOnClick = true, Checked = _settings.VisualizerEnabled };
        toggleVis.Click += (_, _) => { _settings.VisualizerEnabled = toggleVis.Checked; _settings.Save(); _controlPanel.SyncFromSettings(); };

        var togglePet = new WinForms.ToolStripMenuItem("🐾 Bật/Tắt Thú cưng") { CheckOnClick = true, Checked = _settings.PetEnabled };
        togglePet.Click += (_, _) => { _settings.PetEnabled = togglePet.Checked; _settings.Save(); _controlPanel.SyncFromSettings(); };

        var toggleMedia = new WinForms.ToolStripMenuItem("🎧 Bật/Tắt Thẻ nhạc đang phát") { CheckOnClick = true, Checked = _settings.MediaCardEnabled };
        toggleMedia.Click += (_, _) => { _settings.MediaCardEnabled = toggleMedia.Checked; _settings.Save(); _controlPanel.SyncFromSettings(); };

        var togglePause = new WinForms.ToolStripMenuItem("⏸️ Tạm dừng tất cả") { CheckOnClick = true, Checked = _settings.IsPaused };
        togglePause.Click += (_, _) => { _settings.IsPaused = togglePause.Checked; _settings.Save(); _controlPanel.SyncFromSettings(); };

        menu.Opening += (_, _) =>
        {
            toggleParticles.Checked = _settings.ParticlesEnabled;
            toggleCursor.Checked = _settings.CursorFxEnabled;
            toggleVis.Checked = _settings.VisualizerEnabled;
            togglePet.Checked = _settings.PetEnabled;
            toggleMedia.Checked = _settings.MediaCardEnabled;
            togglePause.Checked = _settings.IsPaused;
        };

        menu.Items.Add(toggleParticles);
        menu.Items.Add(toggleCursor);
        menu.Items.Add(toggleVis);
        menu.Items.Add(togglePet);
        menu.Items.Add(toggleMedia);
        menu.Items.Add(new WinForms.ToolStripSeparator());
        string updateMenuLabel = AutoUpdater.IsRunningAsMsixPackage
            ? "🛒 Kiểm tra cập nhật (MS Store)"
            : "🔄 Kiểm tra cập nhật online";
        menu.Items.Add(updateMenuLabel, null, (_, _) => _ = _controlPanel.TriggerUpdateCheckFromTrayAsync());
        menu.Items.Add(togglePause);
        menu.Items.Add("❌ Thoát LivelyDesk", null, (_, _) => ExitApp());

        _trayIcon.ContextMenuStrip = menu;
        _trayIcon.DoubleClick += (_, _) => ShowControlPanel();
        _trayIcon.BalloonTipClicked += (_, _) => _ = _controlPanel.TriggerUpdateCheckFromTrayAsync();
    }

    private async Task CheckUpdateOnStartupAsync()
    {
        // Microsoft Store manages MSIX updates automatically — skip GitHub self-overwrite check
        if (AutoUpdater.IsRunningAsMsixPackage) return;

        try
        {
            await Task.Delay(3000);
            var update = await AutoUpdater.CheckForUpdateAsync();
            if (update != null)
            {
                _controlPanel.NotifyUpdateAvailable(update);
                _trayIcon.ShowBalloonTip(
                    5000,
                    $"LivelyDesk có bản cập nhật mới {update.TagName}!",
                    "Bấm vào đây hoặc mở Bảng điều khiển để cập nhật tự động 1-click.",
                    WinForms.ToolTipIcon.Info);
            }
        }
        catch { }
    }

    private void ShowControlPanel()
    {
        _controlPanel.SyncFromSettings();
        _controlPanel.Show();
        _controlPanel.WindowState = WindowState.Normal;
        _controlPanel.Activate();
    }

    private void ExitApp()
    {
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        _mouseHook.Dispose();
        _media.Dispose();
        _audio.Dispose();
        _overlay.Close();
        _singleInstanceMutex?.ReleaseMutex();
        _singleInstanceMutex?.Dispose();
        Shutdown();
    }

    private static Icon CreateSparkleTrayIcon()
    {
        try
        {
            var uri = new Uri("pack://application:,,,/Assets/app.ico", UriKind.Absolute);
            var streamInfo = System.Windows.Application.GetResourceStream(uri);
            if (streamInfo != null)
            {
                using var s = streamInfo.Stream;
                return new Icon(s, 32, 32);
            }
        }
        catch { }

        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            using var bgBrush = new LinearGradientBrush(
                new Rectangle(2, 2, 28, 28),
                Color.FromArgb(255, 255, 110, 175),
                Color.FromArgb(255, 65, 210, 255),
                45f);
            g.FillEllipse(bgBrush, 2, 2, 28, 28);

            // 4-point star sparkle in center
            PointF[] star =
            [
                new(16, 6), new(18.8f, 13.2f), new(26, 16), new(18.8f, 18.8f),
                new(16, 26), new(13.2f, 18.8f), new(6, 16), new(13.2f, 13.2f)
            ];
            g.FillPolygon(Brushes.White, star);
        }
        IntPtr hIcon = bmp.GetHicon();
        return Icon.FromHandle(hIcon);
    }
}
