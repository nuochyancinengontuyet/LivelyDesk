using System.IO;
using System.Text.Json;

namespace LivelyDesk.Models;

public enum ParticleMode
{
    Sakura,
    Snow,
    Fireflies,
    ShootingStars,
    NeonBubbles
}

public enum CursorTrailStyle
{
    Stardust,
    NeonRibbon,
    Sparkles,
    SakuraPetals,
    Lightning,
    MagicFlame,
    RainbowBubbles,
    PawPrints,
    OrbitHalo,
    CyberReticle
}

public enum ClickFxStyle
{
    RippleBurst,
    Fireworks,
    HeartBurst,
    Shockwave,
    None
}

public enum CursorColorMode
{
    PresetAccent,
    Rainbow,
    SakuraPink,
    CyberCyan,
    GoldenStar
}

public enum VisualizerStyle
{
    NeonBars,
    MirrorWave,
    FloatingDots
}

public enum VisualizerColorMode
{
    PresetAccent,
    Rainbow,
    CyberNeon
}

public enum PetType
{
    Bubbles,
    Firebright,
    Kafkanon,
    SugarcrystalCamera,
    CustomGif
}

public enum DockRegion
{
    BottomLeft,
    Center,
    FullWidth
}

public class AppSettings
{
    // Global
    public bool IsPaused { get; set; } = false;
    public bool PauseOnFullscreen { get; set; } = true;
    public bool StartWithWindows { get; set; } = false;
    public bool UseDedicatedGpu { get; set; } = true;
    public string ActivePreset { get; set; } = "Firefly Forest";
    public string AccentColorHex { get; set; } = "#C7F464";
    public string SecondaryColorHex { get; set; } = "#FFD166";

    // Ambient Particles (off by default for a clean desktop — toggle on anytime!)
    public bool ParticlesEnabled { get; set; } = false;
    public ParticleMode ParticleMode { get; set; } = ParticleMode.Fireflies;
    public double ParticleDensity { get; set; } = 0.7;   // 0.1 - 1.0
    public double ParticleSpeed { get; set; } = 0.8;     // 0.3 - 2.0
    public double ParticleOpacity { get; set; } = 0.2;   // 0.2 - 1.0

    // Cursor FX (off by default for a clean desktop — 10 custom modes available!)
    public bool CursorFxEnabled { get; set; } = false;
    public CursorTrailStyle CursorTrailStyle { get; set; } = CursorTrailStyle.NeonRibbon;
    public ClickFxStyle ClickFxStyle { get; set; } = ClickFxStyle.RippleBurst;
    public CursorColorMode CursorColorMode { get; set; } = CursorColorMode.CyberCyan;
    public bool ClickRippleEnabled { get; set; } = true;
    public bool CursorGlowEnabled { get; set; } = false;
    public double CursorFxIntensity { get; set; } = 0.3; // 0.2 - 1.5

    // Audio Visualizer
    public bool VisualizerEnabled { get; set; } = true;
    public VisualizerStyle VisualizerStyle { get; set; } = VisualizerStyle.MirrorWave;
    public VisualizerColorMode VisualizerColorMode { get; set; } = VisualizerColorMode.Rainbow;
    public double VisualizerSensitivity { get; set; } = 2.5; // 0.4 - 2.5
    public double VisualizerHeight { get; set; } = 29.3;     // 20 - 160
    public double VisualizerOpacity { get; set; } = 0.85;    // 0.2 - 1.0

    // Positioning (Taskbar overlay)
    public bool AnchorToScreenBottom { get; set; } = true;   // true = on taskbar (bottom edge), false = above taskbar
    public double VerticalOffset { get; set; } = -1.9;       // -20 to +80 px fine tuning
    public DockRegion DockRegion { get; set; } = DockRegion.BottomLeft;
    public double LeftZoneWidthPercent { get; set; } = 0.286; // 0.12 - 0.45 of screen width

    // Desktop Pet
    public bool PetEnabled { get; set; } = true;
    public PetType PetType { get; set; } = PetType.Firebright;
    public double PetScale { get; set; } = 0.83; // 0.6 - 1.8
    public double PetSpeed { get; set; } = 0.3;  // 0.3 - 2.0 (chill relaxed stroll)
    public bool PetFollowCursor { get; set; } = true;
    public bool PetDanceToMusic { get; set; } = true;
    public string CustomPetGifPath { get; set; } = "";
    public bool PetFreePosition { get; set; } = false;
    public double PetHomeX { get; set; } = 160;
    public double PetHomeY { get; set; } = 0;
    public double PetRoamRadius { get; set; } = 200;

    // Now-Playing Media Card (YouTube / Spotify / Windows Media)
    public bool MediaCardEnabled { get; set; } = true;
    public double MediaCardWidth { get; set; } = 169.0; // 140 - 380 px
    public double MediaCardOpacity { get; set; } = 0.67; // 0.20 - 1.0
    public bool MediaCardHideWhenPaused { get; set; } = false;

    private static string SettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "LivelyDesk",
        "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json);
                if (loaded != null)
                {
                    if (!Enum.IsDefined(typeof(PetType), loaded.PetType))
                        loaded.PetType = PetType.Bubbles;
                    if (!Enum.IsDefined(typeof(CursorTrailStyle), loaded.CursorTrailStyle))
                        loaded.CursorTrailStyle = CursorTrailStyle.Stardust;
                    if (!Enum.IsDefined(typeof(ClickFxStyle), loaded.ClickFxStyle))
                        loaded.ClickFxStyle = ClickFxStyle.RippleBurst;
                    if (!Enum.IsDefined(typeof(CursorColorMode), loaded.CursorColorMode))
                        loaded.CursorColorMode = CursorColorMode.PresetAccent;
                    return loaded;
                }
            }
        }
        catch
        {
            // Fallback to defaults if corrupted
        }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            var dir = Path.GetDirectoryName(SettingsPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }
            var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(SettingsPath, json);
        }
        catch
        {
            // Ignore write errors
        }
    }

    public void ApplyPreset(string presetName)
    {
        ActivePreset = presetName;
        switch (presetName)
        {
            case "Sakura Chill":
                AccentColorHex = "#FF85B3";
                SecondaryColorHex = "#FFD1E3";
                ParticlesEnabled = true;
                ParticleMode = ParticleMode.Sakura;
                ParticleDensity = 0.65;
                ParticleSpeed = 0.9;
                ParticleOpacity = 0.85;
                CursorFxEnabled = true;
                CursorTrailStyle = CursorTrailStyle.Stardust;
                ClickRippleEnabled = true;
                VisualizerEnabled = true;
                VisualizerStyle = VisualizerStyle.MirrorWave;
                VisualizerColorMode = VisualizerColorMode.PresetAccent;
                PetEnabled = true;
                PetType = PetType.SugarcrystalCamera;
                break;

            case "Cyberpunk Neon":
                AccentColorHex = "#00F5D4";
                SecondaryColorHex = "#FF2A85";
                ParticlesEnabled = true;
                ParticleMode = ParticleMode.NeonBubbles;
                ParticleDensity = 0.6;
                ParticleSpeed = 1.1;
                ParticleOpacity = 0.8;
                CursorFxEnabled = true;
                CursorTrailStyle = CursorTrailStyle.NeonRibbon;
                ClickRippleEnabled = true;
                VisualizerEnabled = true;
                VisualizerStyle = VisualizerStyle.NeonBars;
                VisualizerColorMode = VisualizerColorMode.CyberNeon;
                PetEnabled = true;
                PetType = PetType.Kafkanon;
                break;

            case "Winter Night":
                AccentColorHex = "#90E0EF";
                SecondaryColorHex = "#CAF0F8";
                ParticlesEnabled = true;
                ParticleMode = ParticleMode.Snow;
                ParticleDensity = 0.75;
                ParticleSpeed = 0.85;
                ParticleOpacity = 0.9;
                CursorFxEnabled = true;
                CursorTrailStyle = CursorTrailStyle.Sparkles;
                ClickRippleEnabled = true;
                VisualizerEnabled = true;
                VisualizerStyle = VisualizerStyle.FloatingDots;
                VisualizerColorMode = VisualizerColorMode.PresetAccent;
                PetEnabled = true;
                PetType = PetType.Bubbles;
                break;

            case "Firefly Forest":
                AccentColorHex = "#C7F464";
                SecondaryColorHex = "#FFD166";
                ParticlesEnabled = true;
                ParticleMode = ParticleMode.Fireflies;
                ParticleDensity = 0.7;
                ParticleSpeed = 0.8;
                ParticleOpacity = 0.9;
                CursorFxEnabled = true;
                CursorTrailStyle = CursorTrailStyle.Stardust;
                ClickRippleEnabled = true;
                VisualizerEnabled = true;
                VisualizerStyle = VisualizerStyle.MirrorWave;
                VisualizerColorMode = VisualizerColorMode.PresetAccent;
                PetEnabled = true;
                PetType = PetType.Firebright;
                break;

            case "Starry Night":
                AccentColorHex = "#A78BFA";
                SecondaryColorHex = "#38BDF8";
                ParticlesEnabled = true;
                ParticleMode = ParticleMode.ShootingStars;
                ParticleDensity = 0.65;
                ParticleSpeed = 1.15;
                ParticleOpacity = 0.9;
                CursorFxEnabled = true;
                CursorTrailStyle = CursorTrailStyle.Sparkles;
                ClickRippleEnabled = true;
                VisualizerEnabled = true;
                VisualizerStyle = VisualizerStyle.NeonBars;
                VisualizerColorMode = VisualizerColorMode.Rainbow;
                PetEnabled = true;
                PetType = PetType.Bubbles;
                break;
        }
    }
}
