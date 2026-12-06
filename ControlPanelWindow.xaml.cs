using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using LivelyDesk.Models;
using LivelyDesk.Native;
using LivelyDesk.Services;

namespace LivelyDesk;

public partial class ControlPanelWindow : Window
{
    private readonly AppSettings _settings;
    private readonly Action _exitCallback;
    private readonly Func<(double fps, int tier)> _perfProvider;
    private readonly DispatcherTimer _perfTimer;
    private UpdateInfo? _availableUpdate;
    private bool _isUpdating;
    private bool _isLoading = true;

    public ControlPanelWindow(AppSettings settings, Action exitCallback, Func<(double fps, int tier)> perfProvider)
    {
        _settings = settings;
        _exitCallback = exitCallback;
        _perfProvider = perfProvider;
        _isLoading = true;
        InitializeComponent();
        BtnUpdate.Content = AutoUpdater.IsRunningAsMsixPackage
            ? $"🛒 Microsoft Store ({AutoUpdater.CurrentVersionTag})"
            : $"🔄 Cập nhật ({AutoUpdater.CurrentVersionTag})";
        SyncFromSettings();

        _perfTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _perfTimer.Tick += (_, _) =>
        {
            if (!IsVisible) return;
            var (fps, tier) = _perfProvider();
            string tierText = tier >= 2 ? "GPU HW (Tier 2)" : tier == 1 ? "GPU Partial" : "CPU Software";
            TxtPerfBadge.Text = $"{tierText} • {fps:F0} FPS";
        };
        _perfTimer.Start();
    }

    public void SyncFromSettings()
    {
        _isLoading = true;
        try
        {
            ChkPauseAll.IsChecked = _settings.IsPaused;
            ChkParticles.IsChecked = _settings.ParticlesEnabled;
            SelectComboByTag(CmbParticleMode, _settings.ParticleMode.ToString());
            SldParticleDensity.Value = _settings.ParticleDensity;
            SldParticleSpeed.Value = _settings.ParticleSpeed;
            SldParticleOpacity.Value = _settings.ParticleOpacity;

            ChkCursorFx.IsChecked = _settings.CursorFxEnabled;
            SelectComboByTag(CmbCursorStyle, _settings.CursorTrailStyle.ToString());
            SelectComboByTag(CmbClickFxStyle, _settings.ClickFxStyle.ToString());
            SelectComboByTag(CmbCursorColor, _settings.CursorColorMode.ToString());
            ChkCursorGlow.IsChecked = _settings.CursorGlowEnabled;
            SldCursorIntensity.Value = _settings.CursorFxIntensity;

            ChkVisualizer.IsChecked = _settings.VisualizerEnabled;
            SelectComboByTag(CmbVisStyle, _settings.VisualizerStyle.ToString());
            SelectComboByTag(CmbVisColor, _settings.VisualizerColorMode.ToString());
            SldVisSensitivity.Value = _settings.VisualizerSensitivity;
            SldVisHeight.Value = _settings.VisualizerHeight;
            SelectComboByTag(CmbDockRegion, _settings.DockRegion.ToString());
            SldLeftZoneWidth.Value = _settings.LeftZoneWidthPercent;
            ChkAnchorBottom.IsChecked = _settings.AnchorToScreenBottom;
            SldVerticalOffset.Value = _settings.VerticalOffset;

            ChkPet.IsChecked = _settings.PetEnabled;
            SelectComboByTag(CmbPetType, _settings.PetType.ToString());
            SldPetScale.Value = _settings.PetScale;
            SldPetSpeed.Value = _settings.PetSpeed;
            ChkPetFollow.IsChecked = _settings.PetFollowCursor;
            ChkPetDance.IsChecked = _settings.PetDanceToMusic;

            ChkMediaCard.IsChecked = _settings.MediaCardEnabled;
            SldMediaCardWidth.Value = _settings.MediaCardWidth;
            SldMediaCardOpacity.Value = _settings.MediaCardOpacity;
            ChkMediaHidePaused.IsChecked = _settings.MediaCardHideWhenPaused;

            ChkPauseFullscreen.IsChecked = _settings.PauseOnFullscreen;
            ChkDedicatedGpu.IsChecked = _settings.UseDedicatedGpu;
            ChkStartWindows.IsChecked = _settings.StartWithWindows;

            UpdateValueLabels();
        }
        finally
        {
            _isLoading = false;
        }
    }

    private void UpdateValueLabels()
    {
        TxtParticleDensity.Text = $"{(int)(_settings.ParticleDensity * 100)}%";
        TxtParticleSpeed.Text = $"{_settings.ParticleSpeed:F1}x";
        TxtParticleOpacity.Text = $"{(int)(_settings.ParticleOpacity * 100)}%";
        TxtCursorIntensity.Text = $"{_settings.CursorFxIntensity:F1}x";
        TxtVisSensitivity.Text = $"{_settings.VisualizerSensitivity:F1}x";
        TxtVisHeight.Text = $"{(int)_settings.VisualizerHeight} px";
        TxtLeftZoneWidth.Text = $"{(int)(_settings.LeftZoneWidthPercent * 100)}%";
        TxtVerticalOffset.Text = $"{(int)_settings.VerticalOffset} px";
        TxtPetScale.Text = $"{_settings.PetScale:F1}x";
        TxtPetSpeed.Text = $"{_settings.PetSpeed:F1}x";
        TxtMediaCardWidth.Text = $"{(int)_settings.MediaCardWidth} px";
        TxtMediaCardOpacity.Text = $"{(int)(_settings.MediaCardOpacity * 100)}%";
    }

    private static void SelectComboByTag(System.Windows.Controls.ComboBox combo, string tag)
    {
        foreach (var item in combo.Items)
        {
            if (item is ComboBoxItem cbi && string.Equals(cbi.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = cbi;
                return;
            }
        }
        if (combo.Items.Count > 0) combo.SelectedIndex = 0;
    }

    private static T GetComboEnum<T>(System.Windows.Controls.ComboBox combo, T fallback) where T : struct
    {
        if (combo.SelectedItem is ComboBoxItem cbi && Enum.TryParse<T>(cbi.Tag?.ToString(), out var val))
            return val;
        return fallback;
    }

    private void SettingChanged(object sender, RoutedEventArgs e)
    {
        if (_isLoading) return;

        _settings.IsPaused = ChkPauseAll.IsChecked == true;
        _settings.ParticlesEnabled = ChkParticles.IsChecked == true;
        _settings.ParticleMode = GetComboEnum(CmbParticleMode, ParticleMode.Sakura);
        _settings.ParticleDensity = SldParticleDensity.Value;
        _settings.ParticleSpeed = SldParticleSpeed.Value;
        _settings.ParticleOpacity = SldParticleOpacity.Value;

        _settings.CursorFxEnabled = ChkCursorFx.IsChecked == true;
        _settings.CursorTrailStyle = GetComboEnum(CmbCursorStyle, CursorTrailStyle.Stardust);
        _settings.ClickFxStyle = GetComboEnum(CmbClickFxStyle, ClickFxStyle.RippleBurst);
        _settings.ClickRippleEnabled = _settings.ClickFxStyle != ClickFxStyle.None;
        _settings.CursorColorMode = GetComboEnum(CmbCursorColor, CursorColorMode.PresetAccent);
        _settings.CursorGlowEnabled = ChkCursorGlow.IsChecked == true;
        _settings.CursorFxIntensity = SldCursorIntensity.Value;

        _settings.VisualizerEnabled = ChkVisualizer.IsChecked == true;
        _settings.VisualizerStyle = GetComboEnum(CmbVisStyle, VisualizerStyle.NeonBars);
        _settings.VisualizerColorMode = GetComboEnum(CmbVisColor, VisualizerColorMode.PresetAccent);
        _settings.VisualizerSensitivity = SldVisSensitivity.Value;
        _settings.VisualizerHeight = SldVisHeight.Value;
        _settings.DockRegion = GetComboEnum(CmbDockRegion, DockRegion.BottomLeft);
        _settings.LeftZoneWidthPercent = SldLeftZoneWidth.Value;
        _settings.AnchorToScreenBottom = ChkAnchorBottom.IsChecked == true;
        _settings.VerticalOffset = SldVerticalOffset.Value;

        _settings.PetEnabled = ChkPet.IsChecked == true;
        _settings.PetType = GetComboEnum(CmbPetType, PetType.Bubbles);
        _settings.PetScale = SldPetScale.Value;
        _settings.PetSpeed = SldPetSpeed.Value;
        _settings.PetFollowCursor = ChkPetFollow.IsChecked == true;
        _settings.PetDanceToMusic = ChkPetDance.IsChecked == true;

        _settings.MediaCardEnabled = ChkMediaCard.IsChecked == true;
        _settings.MediaCardWidth = SldMediaCardWidth.Value;
        _settings.MediaCardOpacity = SldMediaCardOpacity.Value;
        _settings.MediaCardHideWhenPaused = ChkMediaHidePaused.IsChecked == true;

        _settings.PauseOnFullscreen = ChkPauseFullscreen.IsChecked == true;

        bool newDedicatedGpu = ChkDedicatedGpu.IsChecked == true;
        if (newDedicatedGpu != _settings.UseDedicatedGpu)
        {
            _settings.UseDedicatedGpu = newDedicatedGpu;
            Win32Interop.SetHighPerformanceGpuPreference(newDedicatedGpu);
        }

        bool newStartWithWin = ChkStartWindows.IsChecked == true;
        if (newStartWithWin != _settings.StartWithWindows)
        {
            _settings.StartWithWindows = newStartWithWin;
            Win32Interop.SetStartWithWindows(newStartWithWin);
        }

        UpdateValueLabels();
        _settings.Save();
    }

    private void Preset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is string presetName)
        {
            _settings.ApplyPreset(presetName);
            _settings.Save();
            SyncFromSettings();
        }
    }

    private void BtnPickCustomGif_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Chọn ảnh GIF động hoặc PNG làm thú cưng",
            Filter = "Animated GIF / PNG|*.gif;*.png;*.webp|All files|*.*"
        };
        if (dlg.ShowDialog() == true)
        {
            _settings.CustomPetGifPath = dlg.FileName;
            _settings.PetType = PetType.CustomGif;
            _settings.Save();
            SyncFromSettings();
        }
    }

    private void BtnResetPetPos_Click(object sender, RoutedEventArgs e)
    {
        _settings.PetFreePosition = false;
        _settings.PetHomeY = 0;
        _settings.Save();
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
            DragMove();
    }

    public void NotifyUpdateAvailable(UpdateInfo info)
    {
        Dispatcher.BeginInvoke(() =>
        {
            _availableUpdate = info;
            BtnUpdate.Content = $"⬇️ Có bản mới {info.TagName} — Cập nhật ngay!";
            BtnUpdate.Background = new SolidColorBrush(Color.FromRgb(18, 92, 68));
            BtnUpdate.BorderBrush = new SolidColorBrush(Color.FromRgb(38, 214, 152));
        });
    }

    public async Task TriggerUpdateCheckFromTrayAsync()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
        await HandleUpdateButtonAsync();
    }

    private async void BtnUpdate_Click(object sender, RoutedEventArgs e)
    {
        await HandleUpdateButtonAsync();
    }

    private async Task HandleUpdateButtonAsync()
    {
        if (AutoUpdater.IsRunningAsMsixPackage)
        {
            AutoUpdater.OpenMicrosoftStoreUpdates();
            return;
        }

        if (_isUpdating) return;
        _isUpdating = true;
        BtnUpdate.IsEnabled = false;

        try
        {
            if (_availableUpdate == null)
            {
                BtnUpdate.Content = "⏳ Đang kiểm tra...";
                var found = await AutoUpdater.CheckForUpdateAsync();
                if (found == null)
                {
                    BtnUpdate.Content = $"✅ Đã mới nhất ({AutoUpdater.CurrentVersionTag})";
                    return;
                }
                _availableUpdate = found;
                BtnUpdate.Content = $"⬇️ Có bản mới {found.TagName} — Cập nhật ngay!";
                BtnUpdate.Background = new SolidColorBrush(Color.FromRgb(18, 92, 68));
                BtnUpdate.BorderBrush = new SolidColorBrush(Color.FromRgb(38, 214, 152));
            }

            var confirm = System.Windows.MessageBox.Show(
                $"Đã có phiên bản mới {_availableUpdate.TagName} (hiện tại: {AutoUpdater.CurrentVersionTag}).\n\nBạn có muốn tự động tải về và cập nhật ngay không?\n(Mọi cài đặt cá nhân sẽ được giữ nguyên!)",
                "Cập nhật LivelyDesk",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (confirm != MessageBoxResult.Yes)
                return;

            var progress = new Progress<int>(pct =>
            {
                BtnUpdate.Content = pct < 100 ? $"⬇️ Đang tải... {pct}%" : "📦 Đang cài đặt...";
            });

            bool ok = await AutoUpdater.DownloadAndApplyUpdateAsync(_availableUpdate, progress);
            if (ok)
            {
                BtnUpdate.Content = "🔄 Đang khởi động lại...";
                _exitCallback();
            }
            else
            {
                System.Windows.MessageBox.Show(
                    "Không thể tải bản cập nhật lúc này. Vui lòng kiểm tra kết nối mạng và thử lại!",
                    "LivelyDesk Updater",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                BtnUpdate.Content = $"⬇️ Thử cập nhật lại ({_availableUpdate.TagName})";
            }
        }
        finally
        {
            _isUpdating = false;
            BtnUpdate.IsEnabled = true;
        }
    }

    private void BtnMinimize_Click(object sender, RoutedEventArgs e) => Hide();
    private void BtnHideToTray_Click(object sender, RoutedEventArgs e) => Hide();
    private void BtnExitApp_Click(object sender, RoutedEventArgs e) => _exitCallback();

    protected override void OnClosing(CancelEventArgs e)
    {
        // Hide to tray instead of exiting
        e.Cancel = true;
        Hide();
    }
}
