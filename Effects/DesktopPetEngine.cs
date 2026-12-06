using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LivelyDesk.Models;

namespace LivelyDesk.Effects;

/// <summary>
/// High-fidelity 2D Anime Sprite & Animated GIF Desktop Pet Engine.
/// Uses pure unwarped hand-drawn Chimera keyframes combined with natural 144Hz
/// step-land-hop stride physics, landing squash recoil, and smooth turn-around flips.
/// </summary>
public sealed class DesktopPetEngine
{
    private enum PetState
    {
        Walking,
        Idle,
        Sleeping,
        Happy,
        Dancing,
        Dragging
    }

    private struct FloatingEmote
    {
        public double X, Y;
        public double Vy;
        public double Life;
        public double MaxLife;
        public string Symbol;
        public Color Color;
    }

    private readonly Dictionary<PetType, BitmapSource[]> _builtInSprites = new();
    private BitmapSource[]? _customFrames;
    private double[]? _customDelays;
    private string _loadedCustomPath = "";

    private readonly Random _rng = new();
    private readonly List<FloatingEmote> _emotes = new(16);

    private double _x = 140;
    private double _y;                 // Current anchor ground Y (defaults to taskbar, moves wherever dropped!)
    private bool _hasInitializedPos;
    private double _baseSpeed = 24;
    private double _jumpOffset;
    private double _jumpVel;
    private int _facing = 1;           // Target direction: 1 = right, -1 = left
    private double _visualFacing = 1;  // Smoothly animated horizontal scale for natural turn-around
    private PetState _state = PetState.Walking;
    private double _stateTimer = 4.8;
    private double _animTime;
    private double _walkFrameAccum;    // 0.0 .. 1.0 sub-progress inside current keyframe
    private int _walkFrameIdx;         // 0 = Step lift, 1 = Planted down, 2 = Joyful hop, 3 = Planted passing
    private double _customFrameAccum;
    private int _customFrameIdx;
    private double _emoteCooldown;
    private double _petHoverAccum;
    private double _playfulHopCooldown = 2.5;
    private double _musicHopCooldown;

    // Free-drag state
    private bool _isDragging;
    private bool _dragMoved;
    private double _dragStartX;
    private double _dragStartY;
    private double _dragOffsetX;
    private double _dragOffsetY;
    private double _dragTiltDeg;
    private double _lastDragX;

    public bool IsDragging => _isDragging;

    public DesktopPetEngine()
    {
        LoadBuiltInSprite(PetType.Bubbles, "Bubbles");
        LoadBuiltInSprite(PetType.Firebright, "Firebright");
        LoadBuiltInSprite(PetType.Kafkanon, "Kafkanon");
        LoadBuiltInSprite(PetType.SugarcrystalCamera, "SugarcrystalCamera");
    }

    private void LoadBuiltInSprite(PetType petType, string folderName)
    {
        try
        {
            var list = new List<BitmapSource>(4);
            for (int i = 0; i < 4; i++)
            {
                try
                {
                    var uri = new Uri($"pack://application:,,,/Assets/Sprites/{folderName}/frame_{i}.png", UriKind.Absolute);
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.UriSource = uri;
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.EndInit();
                    bmp.Freeze();
                    list.Add(bmp);
                }
                catch
                {
                    break;
                }
            }
            if (list.Count > 0)
                _builtInSprites[petType] = list.ToArray();
        }
        catch
        {
            // Ignore missing resource
        }
    }

    private void EnsureCustomLoaded(string path)
    {
        if (string.Equals(_loadedCustomPath, path, StringComparison.OrdinalIgnoreCase))
            return;

        _loadedCustomPath = path;
        _customFrames = null;
        _customDelays = null;
        _customFrameIdx = 0;
        _customFrameAccum = 0;

        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return;

        try
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".gif")
            {
                using var fs = File.OpenRead(path);
                var decoder = new GifBitmapDecoder(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                int n = decoder.Frames.Count;
                if (n > 0)
                {
                    var list = new BitmapSource[n];
                    var delays = new double[n];
                    for (int i = 0; i < n; i++)
                    {
                        var frame = decoder.Frames[i];
                        var cloned = frame.Clone();
                        cloned.Freeze();
                        list[i] = cloned;

                        double delaySec = 0.1;
                        try
                        {
                            if (frame.Metadata is BitmapMetadata meta && meta.ContainsQuery("/grctlext/Delay"))
                            {
                                object? val = meta.GetQuery("/grctlext/Delay");
                                if (val is ushort d && d > 0)
                                    delaySec = Math.Clamp(d / 100.0, 0.03, 0.5);
                            }
                        }
                        catch { }
                        delays[i] = delaySec;
                    }
                    _customFrames = list;
                    _customDelays = delays;
                }
            }
            else
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.UriSource = new Uri(path, UriKind.Absolute);
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.EndInit();
                bmp.Freeze();
                _customFrames = [bmp];
                _customDelays = [0.2];
            }
        }
        catch
        {
            _customFrames = null;
        }
    }

    private double GetActiveGroundY(double defaultGroundY, double screenHeight, AppSettings settings)
    {
        if (_isDragging) return _y;
        if (settings.PetFreePosition && settings.PetHomeY > 0)
        {
            double size = 76 * settings.PetScale;
            double maxH = screenHeight > 100 ? screenHeight : Math.Max(defaultGroundY + 60, 720);
            return Math.Clamp(settings.PetHomeY, size + 8, maxH - 2);
        }
        return defaultGroundY;
    }

    public bool HitTest(double dipX, double dipY, double defaultGroundY, double screenHeight, AppSettings settings)
    {
        if (!settings.PetEnabled) return false;
        double activeY = GetActiveGroundY(defaultGroundY, screenHeight, settings);
        double size = 76 * settings.PetScale;
        double hitRadius = size * 0.56;
        double petCenterY = activeY - size * 0.46 - _jumpOffset;
        double dx = dipX - _x;
        double dy = dipY - petCenterY;
        return dx * dx + dy * dy <= hitRadius * hitRadius;
    }

    public void StartDrag(double dipX, double dipY, double defaultGroundY, double screenHeight, AppSettings settings)
    {
        double activeY = GetActiveGroundY(defaultGroundY, screenHeight, settings);
        _y = activeY;
        _isDragging = true;
        _dragMoved = false;
        _dragStartX = dipX;
        _dragStartY = dipY;
        _dragOffsetX = _x - dipX;
        _dragOffsetY = activeY - dipY;
        _lastDragX = _x;
        _dragTiltDeg = 0;
        _jumpOffset = 0;
        _jumpVel = 0;
    }

    public void EndDrag(double dipX, double dipY, double screenWidth, double screenHeight, double defaultGroundY, AppSettings settings)
    {
        if (!_isDragging) return;
        _isDragging = false;
        _dragTiltDeg = 0;

        double size = 76 * settings.PetScale;
        double margin = 34 * settings.PetScale;

        if (!_dragMoved)
        {
            // Quick tap -> happy jump with hearts!
            TriggerHappy(_y > 0 ? _y : defaultGroundY, settings.PetScale);
            return;
        }

        // Dropped at a new spot -> set new home & roam/hop right there!
        double dropX = Math.Clamp(dipX + _dragOffsetX, margin, Math.Max(margin + 10, screenWidth - margin));
        double dropY = Math.Clamp(dipY + _dragOffsetY, size + 8, Math.Max(size + 20, screenHeight - 2));

        // Soft magnet snap if dropped right near the taskbar baseline
        if (Math.Abs(dropY - defaultGroundY) < 18)
        {
            dropY = defaultGroundY;
        }

        _x = dropX;
        _y = dropY;
        settings.PetFreePosition = true;
        settings.PetHomeX = dropX;
        settings.PetHomeY = dropY;
        settings.Save();

        // Cute landing bounce & sparkles, then start running & hopping around here!
        _state = PetState.Walking;
        _stateTimer = 4.2 + _rng.NextDouble() * 3.5;
        _baseSpeed = 24 + _rng.NextDouble() * 10;
        _jumpVel = 145;
        _playfulHopCooldown = 1.6;

        for (int i = 0; i < 3; i++)
        {
            _emotes.Add(new FloatingEmote
            {
                X = _x + (_rng.NextDouble() - 0.5) * 40 * settings.PetScale,
                Y = _y - 56 * settings.PetScale,
                Vy = -(34 + _rng.NextDouble() * 24),
                Life = 0,
                MaxLife = 0.95 + _rng.NextDouble() * 0.35,
                Symbol = i == 0 ? "✦" : "♥",
                Color = i == 0 ? Color.FromRgb(125, 249, 228) : Color.FromRgb(255, 130, 190)
            });
        }
    }

    public void OnClick(double clickX, double clickY, double groundY, double screenHeight, AppSettings settings)
    {
        if (!settings.PetEnabled || _isDragging) return;
        double activeY = GetActiveGroundY(groundY, screenHeight, settings);
        if (HitTest(clickX, clickY, groundY, screenHeight, settings))
        {
            TriggerHappy(activeY, settings.PetScale);
        }
    }

    private void TriggerHappy(double groundY, double scale)
    {
        _state = PetState.Happy;
        _stateTimer = 2.0;
        _jumpVel = 215;
        for (int i = 0; i < 3; i++)
        {
            _emotes.Add(new FloatingEmote
            {
                X = _x + (_rng.NextDouble() - 0.5) * 38 * scale,
                Y = groundY - 64 * scale,
                Vy = -(38 + _rng.NextDouble() * 24),
                Life = 0,
                MaxLife = 1.1 + _rng.NextDouble() * 0.4,
                Symbol = i == 0 ? "♥" : "✦",
                Color = i == 0 ? Color.FromRgb(255, 105, 165) : Color.FromRgb(255, 225, 110)
            });
        }
    }

    public void Update(double dt, double width, double height, double groundY, Point cursor, float bassEnergy, AppSettings settings, double mediaCardRightEdge = 0)
    {
        if (!settings.PetEnabled) return;

        if (!_hasInitializedPos)
        {
            _hasInitializedPos = true;
            if (settings.PetFreePosition && settings.PetHomeY > 0)
            {
                _x = Math.Clamp(settings.PetHomeX, 40, Math.Max(100, width - 40));
                _y = GetActiveGroundY(groundY, height, settings);
            }
            else
            {
                _y = groundY;
            }
        }

        if (settings.PetType == PetType.CustomGif)
        {
            EnsureCustomLoaded(settings.CustomPetGifPath);
            if (_customFrames != null && _customFrames.Length > 1 && _customDelays != null)
            {
                _customFrameAccum += dt;
                double d = _customDelays[_customFrameIdx];
                if (_customFrameAccum >= d)
                {
                    _customFrameAccum -= d;
                    _customFrameIdx = (_customFrameIdx + 1) % _customFrames.Length;
                }
            }
        }

        _animTime += dt;
        _emoteCooldown -= dt;

        // Handle active mouse dragging anywhere across the screen!
        if (_isDragging)
        {
            double moveDist = double.Hypot(cursor.X - _dragStartX, cursor.Y - _dragStartY);
            if (moveDist > 6.0)
            {
                _dragMoved = true;
                _state = PetState.Dragging;
            }

            if (_dragMoved)
            {
                double sizeDrag = 76 * settings.PetScale;
                double marginDrag = 28 * settings.PetScale;
                double targetX = Math.Clamp(cursor.X + _dragOffsetX, marginDrag, Math.Max(marginDrag + 10, width - marginDrag));
                double targetY = Math.Clamp(cursor.Y + _dragOffsetY, sizeDrag + 6, Math.Max(sizeDrag + 20, height - 2));

                double vx = (targetX - _lastDragX) / Math.Max(0.004, dt);
                _lastDragX = targetX;
                _x = targetX;
                _y = targetY;

                // Playful pendulum dangle tilt & facing flip while carrying the pet!
                double targetTilt = Math.Clamp(-vx * 0.025, -26, 26);
                _dragTiltDeg += (targetTilt - _dragTiltDeg) * Math.Min(1.0, dt * 16.0);
                if (Math.Abs(vx) > 90)
                {
                    _facing = vx > 0 ? 1 : -1;
                }

                // Cute dangling wiggle animation (alternate hop/step frames)
                _walkFrameAccum += dt * 7.0;
                if (_walkFrameAccum >= 1.0)
                {
                    _walkFrameAccum -= 1.0;
                    _walkFrameIdx = _walkFrameIdx == 2 ? 0 : 2;
                }
            }

            // Smooth facing flip even while held
            double dragTurn = dt * 14.0;
            if (_visualFacing < _facing) _visualFacing = Math.Min(_facing, _visualFacing + dragTurn);
            else if (_visualFacing > _facing) _visualFacing = Math.Max(_facing, _visualFacing - dragTurn);
            if (Math.Abs(_visualFacing) < 0.08) _visualFacing = _facing > 0 ? 0.08 : -0.08;

            UpdateEmotes(dt);
            return;
        }

        double activeGroundY = GetActiveGroundY(groundY, height, settings);
        _y = activeGroundY;
        _stateTimer -= dt;
        _playfulHopCooldown -= dt;
        _musicHopCooldown -= dt;

        // Smooth organic turn-around flip (~0.15s) so changing direction never snaps abruptly
        double turnRate = dt * 13.5;
        if (_visualFacing < _facing)
            _visualFacing = Math.Min(_facing, _visualFacing + turnRate);
        else if (_visualFacing > _facing)
            _visualFacing = Math.Max(_facing, _visualFacing - turnRate);
        // Avoid exact 0 scale
        if (Math.Abs(_visualFacing) < 0.08)
            _visualFacing = _facing > 0 ? 0.08 : -0.08;

        // Jump physics
        if (_jumpOffset > 0 || _jumpVel > 0)
        {
            _jumpOffset += _jumpVel * dt;
            _jumpVel -= 640 * dt;
            if (_jumpOffset <= 0)
            {
                _jumpOffset = 0;
                _jumpVel = 0;
            }
        }

        double petSpeed = Math.Clamp(settings.PetSpeed, 0.3, 2.0);
        int frameCount = _builtInSprites.TryGetValue(settings.PetType, out var curFrames) && curFrames.Length > 0
            ? curFrames.Length
            : 4;

        // Natural 4-beat quadruped anime stride timing:
        // Frame 0 (Step forward) -> Frame 1 (Plant/Squash) -> Frame 2 (Joyful hop) -> Frame 3 (Plant/Passing)
        if (_state == PetState.Walking)
        {
            // Slightly hold planted frames (1 & 3) and breeze smoothly through step/hop frames (0 & 2)
            double baseFps = 4.2 * petSpeed;
            double framePace = (_walkFrameIdx == 1 || _walkFrameIdx == 3) ? 0.88 : 1.12;
            _walkFrameAccum += dt * baseFps * framePace;
            if (_walkFrameAccum >= 1.0)
            {
                _walkFrameAccum -= 1.0;
                _walkFrameIdx = (_walkFrameIdx + 1) % frameCount;
            }
        }
        else if (_state == PetState.Dancing)
        {
            // Rhythmic Bubbles Dance beat toggle between planted squash (1) and happy hop (2)
            _walkFrameAccum += dt * (4.4 * petSpeed);
            if (_walkFrameAccum >= 1.0)
            {
                _walkFrameAccum -= 1.0;
                _walkFrameIdx = _walkFrameIdx == 2 ? 1 : 2;
            }
        }
        else if (_state == PetState.Happy)
        {
            _walkFrameIdx = 2; // Joyful ^ ^ jump pose
        }
        else if (_state == PetState.Sleeping)
        {
            _walkFrameIdx = 1; // Cozy planted resting pose
        }
        else // Idle
        {
            _walkFrameIdx = (Math.Sin(_animTime * 0.85) > 0.88) ? 1 : 3;
        }

        // Petting via cursor hover
        double size = 76 * settings.PetScale;
        double petCenterY = activeGroundY - size * 0.45;
        double distToCursor = Math.Sqrt(Math.Pow(cursor.X - _x, 2) + Math.Pow(cursor.Y - petCenterY, 2));
        if (distToCursor < size * 0.55)
        {
            _petHoverAccum += dt;
            if (_petHoverAccum > 0.45 && _emoteCooldown <= 0)
            {
                _petHoverAccum = 0;
                _emoteCooldown = 1.4;
                TriggerHappy(activeGroundY, settings.PetScale);
            }
        }
        else
        {
            _petHoverAccum = Math.Max(0, _petHoverAccum - dt * 2);
        }

        // Gentle music reaction: vibe & hop occasionally on strong beats WITHOUT freezing in place!
        if (settings.PetDanceToMusic && bassEnergy > 0.30f && _state != PetState.Happy)
        {
            if (_state == PetState.Sleeping && bassEnergy > 0.42f)
            {
                _state = PetState.Walking;
                _stateTimer = 4.5 + _rng.NextDouble() * 4.0;
            }
            if (_jumpOffset == 0 && _musicHopCooldown <= 0 && bassEnergy > 0.38f)
            {
                _musicHopCooldown = 1.8 + _rng.NextDouble() * 1.4;
                _jumpVel = 95 + bassEnergy * 75;
            }
            if (_emoteCooldown <= 0)
            {
                _emoteCooldown = 1.9;
                _emotes.Add(new FloatingEmote
                {
                    X = _x + (_rng.NextDouble() - 0.5) * 32 * settings.PetScale,
                    Y = activeGroundY - 68 * settings.PetScale,
                    Vy = -40,
                    Life = 0,
                    MaxLife = 1.2,
                    Symbol = _rng.Next(2) == 0 ? "♪" : "♫",
                    Color = ColorHelper.ParseHex(settings.AccentColorHex, Colors.Cyan)
                });
            }
        }

        // Relaxed state transitions (mostly walking & exploring so pet never feels stuck!)
        if (_stateTimer <= 0)
        {
            double roll = _rng.NextDouble();
            if (roll < 0.72)
            {
                _state = PetState.Walking;
                _stateTimer = 4.5 + _rng.NextDouble() * 5.0;
                _facing = _rng.Next(2) == 0 ? 1 : -1;
                _baseSpeed = 22 + _rng.NextDouble() * 12; // Calm chill stroll (22..34 px/s)
            }
            else if (roll < 0.88)
            {
                _state = PetState.Idle;
                _stateTimer = 1.8 + _rng.NextDouble() * 2.2;
            }
            else
            {
                _state = PetState.Sleeping;
                _stateTimer = 3.5 + _rng.NextDouble() * 3.5;
            }
        }

        // Horizontal patrol bounds:
        // - Free-Drop mode: roams & hops right around where you dropped it!
        // - Default Taskbar mode: respects DockRegion & Now-Playing Media Card
        double petMargin = 34 * settings.PetScale;
        double minX, maxX;
        if (settings.PetFreePosition)
        {
            double roam = Math.Clamp(settings.PetRoamRadius, 80, 450);
            minX = Math.Max(petMargin, settings.PetHomeX - roam);
            maxX = Math.Min(Math.Max(minX + 60, width - petMargin), settings.PetHomeX + roam);
        }
        else
        {
            double leftEdge = settings.DockRegion == DockRegion.BottomLeft && mediaCardRightEdge > 20
                ? mediaCardRightEdge + petMargin * 0.65
                : 12 + petMargin;
            minX = settings.DockRegion == DockRegion.BottomLeft ? leftEdge : petMargin;
            double zoneRight = 14 + width * Math.Clamp(settings.LeftZoneWidthPercent, 0.12, 0.48);
            maxX = settings.DockRegion == DockRegion.BottomLeft
                ? Math.Max(minX + 75, zoneRight - petMargin)
                : width - petMargin;
        }

        if (_x < minX) { _x = minX; _facing = 1; }
        else if (_x > maxX) { _x = maxX; _facing = -1; }

        // Follow cursor gently inside patrol zone
        if (settings.PetFollowCursor && _state is PetState.Walking or PetState.Idle
            && Math.Abs(cursor.Y - activeGroundY) < 220 && cursor.X >= minX - 40 && cursor.X <= maxX + 40)
        {
            double dx = Math.Clamp(cursor.X, minX, maxX) - _x;
            if (Math.Abs(dx) > 48 && Math.Abs(dx) < 360)
            {
                _state = PetState.Walking;
                _facing = dx > 0 ? 1 : -1;
                _baseSpeed = 28;
            }
        }

        // Natural stride-coupled horizontal motion + occasional joyful hops while roaming!
        if (_state == PetState.Walking)
        {
            double strideImpulse = (_walkFrameIdx == 0 || _walkFrameIdx == 2)
                ? (1.15 + 0.45 * Math.Sin(_walkFrameAccum * Math.PI)) // Smooth forward surge during step/hop
                : (0.30 + 0.15 * (1.0 - _walkFrameAccum));            // Paws planted gently slowing on contact

            _x += _facing * _baseSpeed * petSpeed * strideImpulse * dt;

            if (settings.PetFreePosition && _playfulHopCooldown <= 0 && _jumpOffset == 0)
            {
                _playfulHopCooldown = 2.8 + _rng.NextDouble() * 3.8;
                _jumpVel = 125 + _rng.NextDouble() * 55;
            }

            if (_x < minX)
            {
                _x = minX;
                _facing = 1;
            }
            else if (_x > maxX)
            {
                _x = maxX;
                _facing = -1;
            }
        }
        else if (_state == PetState.Sleeping && _emoteCooldown <= 0)
        {
            _emoteCooldown = 1.4;
            _emotes.Add(new FloatingEmote
            {
                X = _x + _facing * 18 * settings.PetScale,
                Y = activeGroundY - 56 * settings.PetScale,
                Vy = -22,
                Life = 0,
                MaxLife = 1.5,
                Symbol = "Z",
                Color = Color.FromRgb(185, 225, 255)
            });
        }

        UpdateEmotes(dt);
    }

    private void UpdateEmotes(double dt)
    {
        for (int i = _emotes.Count - 1; i >= 0; i--)
        {
            var e = _emotes[i];
            e.Life += dt;
            if (e.Life >= e.MaxLife)
            {
                _emotes.RemoveAt(i);
                continue;
            }
            e.Y += e.Vy * dt;
            e.X += Math.Sin(_animTime * 4 + i) * 10 * dt;
            _emotes[i] = e;
        }
    }

    public void Render(DrawingContext dc, double groundY, double screenHeight, AppSettings settings)
    {
        if (!settings.PetEnabled) return;

        BitmapSource? sprite = GetActiveSprite(settings);
        if (sprite == null) return;

        double activeY = _isDragging
            ? _y
            : GetActiveGroundY(groundY, screenHeight, settings);

        double scale = settings.PetScale;
        double drawSize = 76.0 * scale;

        // Natural 144Hz anime arc-hop, landing squash recoil, and subtle playful head/body tilt
        double frameHopY = 0;
        double squashX = 1.0;
        double squashY = 1.0;
        double tiltDeg = 0;

        if (_state == PetState.Dragging && _dragMoved)
        {
            // Cute dangling plushie stretch & pendulum swing while carried!
            double wiggle = Math.Sin(_animTime * 16.0) * 3.5;
            squashX = 0.94;
            squashY = 1.08;
            tiltDeg = _dragTiltDeg + wiggle;
        }
        else if (_state == PetState.Walking)
        {
            double subT = _walkFrameAccum; // 0..1 within current frame
            if (_walkFrameIdx == 0 || _walkFrameIdx == 2)
            {
                // Smooth parabolic hop arc while stepping / hopping!
                double arc = Math.Sin(subT * Math.PI);
                double maxArc = _walkFrameIdx == 2 ? 5.5 : 3.2;
                frameHopY = arc * maxArc * scale;
                squashX = 1.0 - arc * 0.04;
                squashY = 1.0 + arc * 0.045;
                tiltDeg = (0.5 - subT) * 3.0; // tilts slightly up on takeoff, forward on landing
            }
            else
            {
                // Soft spring squash right as paws plant on the ground, easing back to 1.0
                double recoil = Math.Sin(subT * Math.PI);
                frameHopY = 0;
                squashX = 1.0 + recoil * 0.045;
                squashY = 1.0 - recoil * 0.05;
                tiltDeg = -recoil * 1.2;
            }
        }
        else if (_state == PetState.Dancing)
        {
            double spd = Math.Clamp(settings.PetSpeed, 0.3, 2.0);
            double beat = Math.Sin(_animTime * 8.2 * spd);
            frameHopY = Math.Max(0, beat) * 5.0 * scale;
            squashX = 1.0 - beat * 0.05;
            squashY = 1.0 + beat * 0.05;
            tiltDeg = Math.Sin(_animTime * 4.1 * spd) * 3.8;
        }
        else if (_state == PetState.Sleeping)
        {
            double breath = Math.Sin(_animTime * 2.2) * 0.025;
            squashX = 1.05 + breath;
            squashY = 0.91 - breath;
        }
        else // Idle / Happy
        {
            double breath = Math.Sin(_animTime * 3.4) * 0.02;
            squashX = 1.0 - breath;
            squashY = 1.0 + breath;
        }

        double totalLift = _jumpOffset + frameHopY;

        // Soft ground shadow (fades out while being carried in mid-air!)
        if (!(_state == PetState.Dragging && _dragMoved))
        {
            double shadowScale = Math.Max(0.45, 1.0 - totalLift / 110.0);
            dc.DrawEllipse(RenderCache.Brush(Color.FromRgb(12, 16, 28), 0.28), null,
                new Point(_x, activeY - 2.5), drawSize * 0.30 * shadowScale, 4.2 * scale * shadowScale);
        }

        double aspect = sprite.PixelWidth > 0 && sprite.PixelHeight > 0
            ? (double)sprite.PixelWidth / sprite.PixelHeight
            : 1.0;
        double drawW = aspect >= 1.0 ? drawSize : drawSize * aspect;
        double drawH = aspect >= 1.0 ? drawSize / aspect : drawSize;

        // Apply ground-anchored position, smooth turn-around scale, squash/stretch, and gentle tilt
        dc.PushTransform(new TranslateTransform(_x, activeY - totalLift));
        dc.PushTransform(new ScaleTransform(_visualFacing * squashX, squashY));
        if (Math.Abs(tiltDeg) > 0.05)
            dc.PushTransform(new RotateTransform(tiltDeg, 0, -drawH * 0.45));

        dc.DrawImage(sprite, new Rect(-drawW * 0.5, -drawH, drawW, drawH));

        if (Math.Abs(tiltDeg) > 0.05)
            dc.Pop();
        dc.Pop();
        dc.Pop();

        // Floating emotes (hearts, notes, Zzz)
        foreach (var e in _emotes)
        {
            double remain = 1.0 - e.Life / e.MaxLife;
            var ft = new FormattedText(
                e.Symbol,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                new Typeface("Segoe UI Semibold"),
                14 * scale * (0.85 + 0.25 * (1 - remain)),
                RenderCache.Brush(e.Color, remain),
                1.0);
            dc.DrawText(ft, new Point(e.X - ft.Width * 0.5, e.Y - ft.Height * 0.5));
        }
    }

    private BitmapSource? GetActiveSprite(AppSettings settings)
    {
        if (settings.PetType == PetType.CustomGif && _customFrames != null && _customFrames.Length > 0)
        {
            return _customFrames[_customFrameIdx % _customFrames.Length];
        }

        if (_builtInSprites.TryGetValue(settings.PetType, out var frames) && frames.Length > 0)
        {
            return frames[_walkFrameIdx % frames.Length];
        }

        if (_builtInSprites.TryGetValue(PetType.Bubbles, out var fallback) && fallback.Length > 0)
        {
            return fallback[_walkFrameIdx % fallback.Length];
        }

        return null;
    }
}
