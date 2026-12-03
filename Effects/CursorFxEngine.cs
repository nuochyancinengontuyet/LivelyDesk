using System.Globalization;
using System.Windows;
using System.Windows.Media;
using LivelyDesk.Models;

namespace LivelyDesk.Effects;

public sealed class CursorFxEngine
{
    private enum ParticleKind
    {
        Dot,
        Sparkle,
        Sakura,
        Flame,
        Bubble,
        PawPrint,
        Firework,
        Heart
    }

    private struct FxParticle
    {
        public double X, Y;
        public double PrevX, PrevY;
        public double Vx, Vy;
        public double Gravity;
        public double Size;
        public double Life;
        public double MaxLife;
        public double ColorSeed;
        public double Angle;
        public double Spin;
        public ParticleKind Kind;
    }

    private struct RibbonPoint
    {
        public Point Pos;
        public double Life;
        public double MaxLife;
    }

    private struct ClickWave
    {
        public double X, Y;
        public double Radius;
        public double MaxRadius;
        public double Life;
        public double MaxLife;
        public bool IsRightClick;
        public ClickFxStyle Style;
        public double SeedAngle;
    }

    private readonly List<FxParticle> _particles = new(260);
    private readonly List<RibbonPoint> _ribbon = new(56);
    private readonly List<ClickWave> _waves = new(16);
    private readonly Random _rng = new();

    private Point _lastCursor;
    private Point _smoothCursor;
    private bool _hasLastCursor;
    private double _spawnAccum;
    private double _time;
    private double _orbitAngle;
    private double _orbitBoost;
    private double _reticlePulse;
    private int _pawSide = 1;

    public void OnClick(double x, double y, bool isRightClick, AppSettings settings)
    {
        if (!settings.CursorFxEnabled) return;

        _reticlePulse = 1.0;
        _orbitBoost = Math.Min(12.0, _orbitBoost + 6.0);

        var style = settings.ClickFxStyle;
        if (!settings.ClickRippleEnabled || style == ClickFxStyle.None) return;

        double intensity = Math.Clamp(settings.CursorFxIntensity, 0.3, 1.5);

        if (style == ClickFxStyle.RippleBurst)
        {
            _waves.Add(new ClickWave
            {
                X = x, Y = y, Radius = 4,
                MaxRadius = 46 + 26 * intensity,
                Life = 0, MaxLife = 0.50,
                IsRightClick = isRightClick, Style = style
            });

            int burstCount = (int)(8 + 6 * intensity);
            for (int i = 0; i < burstCount; i++)
            {
                double ang = (Math.PI * 2 * i / burstCount) + (_rng.NextDouble() - 0.5) * 0.35;
                double spd = 65 + _rng.NextDouble() * 110;
                _particles.Add(new FxParticle
                {
                    X = x, Y = y, PrevX = x, PrevY = y,
                    Vx = Math.Cos(ang) * spd, Vy = Math.Sin(ang) * spd,
                    Size = 2.4 + _rng.NextDouble() * 2.8,
                    Life = 0, MaxLife = 0.36 + _rng.NextDouble() * 0.25,
                    ColorSeed = isRightClick ? 0.85 : _rng.NextDouble(),
                    Angle = _rng.NextDouble() * 360, Spin = 120,
                    Kind = ParticleKind.Dot
                });
            }
        }
        else if (style == ClickFxStyle.Fireworks)
        {
            _waves.Add(new ClickWave
            {
                X = x, Y = y, Radius = 2,
                MaxRadius = 26 + 14 * intensity,
                Life = 0, MaxLife = 0.32,
                IsRightClick = isRightClick, Style = ClickFxStyle.RippleBurst
            });

            int count = (int)(16 + 10 * intensity);
            for (int i = 0; i < count; i++)
            {
                double ang = (Math.PI * 2 * i / count) + (_rng.NextDouble() - 0.5) * 0.25;
                double spd = 85 + _rng.NextDouble() * 155 * intensity;
                _particles.Add(new FxParticle
                {
                    X = x, Y = y, PrevX = x, PrevY = y,
                    Vx = Math.Cos(ang) * spd, Vy = Math.Sin(ang) * spd - 35,
                    Gravity = 260,
                    Size = 2.2 + _rng.NextDouble() * 2.2,
                    Life = 0, MaxLife = 0.48 + _rng.NextDouble() * 0.36,
                    ColorSeed = _rng.NextDouble(),
                    Kind = ParticleKind.Firework
                });
            }
        }
        else if (style == ClickFxStyle.HeartBurst)
        {
            int count = (int)(6 + 4 * intensity);
            for (int i = 0; i < count; i++)
            {
                double ang = -Math.PI * 0.5 + (_rng.NextDouble() - 0.5) * 2.2;
                double spd = 45 + _rng.NextDouble() * 85;
                _particles.Add(new FxParticle
                {
                    X = x + (_rng.NextDouble() - 0.5) * 10,
                    Y = y + (_rng.NextDouble() - 0.5) * 10,
                    PrevX = x, PrevY = y,
                    Vx = Math.Cos(ang) * spd,
                    Vy = Math.Sin(ang) * spd - 25,
                    Gravity = -25, // float gently upward
                    Size = 11 + _rng.NextDouble() * 6 * intensity,
                    Life = 0, MaxLife = 0.72 + _rng.NextDouble() * 0.35,
                    ColorSeed = i % 2 == 0 ? 0.15 : 0.75,
                    Kind = ParticleKind.Heart
                });
            }
        }
        else if (style == ClickFxStyle.Shockwave)
        {
            _waves.Add(new ClickWave
            {
                X = x, Y = y, Radius = 6,
                MaxRadius = 58 + 30 * intensity,
                Life = 0, MaxLife = 0.42,
                IsRightClick = isRightClick, Style = ClickFxStyle.Shockwave,
                SeedAngle = _rng.NextDouble() * Math.PI * 2
            });
        }
    }

    public void Update(double dt, Point cursor, AppSettings settings)
    {
        if (!settings.CursorFxEnabled) return;
        _time += dt;

        if (!_hasLastCursor)
        {
            _lastCursor = cursor;
            _smoothCursor = cursor;
            _hasLastCursor = true;
            return;
        }

        // Smooth follower for OrbitHalo / CyberReticle
        double followLerp = 1.0 - Math.Exp(-dt * 24.0);
        _smoothCursor = new Point(
            _smoothCursor.X + (cursor.X - _smoothCursor.X) * followLerp,
            _smoothCursor.Y + (cursor.Y - _smoothCursor.Y) * followLerp);

        Vector delta = cursor - _lastCursor;
        double dist = delta.Length;
        double intensity = Math.Clamp(settings.CursorFxIntensity, 0.3, 1.5);

        // Update ambient orbiting / reticle energy
        _orbitBoost = Math.Max(0, _orbitBoost - dt * 5.0) + Math.Min(dist * 0.025, 1.2);
        _orbitAngle += dt * (2.6 + Math.Min(_orbitBoost, 9.0));
        _reticlePulse = Math.Max(0, _reticlePulse - dt * 3.8);

        var style = settings.CursorTrailStyle;

        if (dist > 1.2)
        {
            if (style is CursorTrailStyle.NeonRibbon or CursorTrailStyle.Lightning)
            {
                double maxLife = style == CursorTrailStyle.Lightning ? 0.22 : 0.32;
                _ribbon.Add(new RibbonPoint { Pos = cursor, Life = maxLife, MaxLife = maxLife });
                int maxPts = style == CursorTrailStyle.Lightning ? 22 : 48;
                while (_ribbon.Count > maxPts) _ribbon.RemoveAt(0);
            }
            else if (style == CursorTrailStyle.PawPrints)
            {
                _spawnAccum += dist;
                double stepDist = Math.Max(22.0, 34.0 / Math.Sqrt(intensity));
                if (_spawnAccum >= stepDist)
                {
                    _spawnAccum -= stepDist;
                    double moveAngle = Math.Atan2(delta.Y, delta.X) * 180.0 / Math.PI + 90.0;
                    Vector perp = new(-delta.Y / dist, delta.X / dist);
                    _pawSide = -_pawSide;
                    double px = cursor.X + perp.X * (6.0 * _pawSide);
                    double py = cursor.Y + perp.Y * (6.0 * _pawSide);
                    _particles.Add(new FxParticle
                    {
                        X = px, Y = py, PrevX = px, PrevY = py,
                        Size = 5.0 * Math.Clamp(intensity, 0.7, 1.35),
                        Life = 0, MaxLife = 0.95,
                        Angle = moveAngle,
                        ColorSeed = _rng.NextDouble(),
                        Kind = ParticleKind.PawPrint
                    });
                }
            }
            else if (style is not CursorTrailStyle.OrbitHalo and not CursorTrailStyle.CyberReticle)
            {
                _spawnAccum += dist * intensity;
                double threshold = style switch
                {
                    CursorTrailStyle.SakuraPetals => 16.0,
                    CursorTrailStyle.RainbowBubbles => 18.0,
                    CursorTrailStyle.Sparkles => 12.0,
                    CursorTrailStyle.MagicFlame => 7.0,
                    _ => 8.0
                };

                int spawned = 0;
                while (_spawnAccum >= threshold && spawned < 6 && _particles.Count < 240)
                {
                    _spawnAccum -= threshold;
                    spawned++;
                    double t = _rng.NextDouble();
                    double px = _lastCursor.X + delta.X * t + (_rng.NextDouble() - 0.5) * 8;
                    double py = _lastCursor.Y + delta.Y * t + (_rng.NextDouble() - 0.5) * 8;

                    _particles.Add(CreateTrailParticle(style, px, py, delta, intensity));
                }
            }
        }
        else if (style == CursorTrailStyle.MagicFlame && _particles.Count < 220)
        {
            // Keep gentle embers flickering even when cursor is still!
            _spawnAccum += dt * 16.0 * intensity;
            if (_spawnAccum >= 1.0)
            {
                _spawnAccum -= 1.0;
                _particles.Add(CreateTrailParticle(style, cursor.X + (_rng.NextDouble() - 0.5) * 6, cursor.Y, new Vector(0, 0), intensity));
            }
        }

        _lastCursor = cursor;
        double damp = Math.Pow(0.94, dt * 60.0);

        for (int i = _particles.Count - 1; i >= 0; i--)
        {
            var p = _particles[i];
            p.Life += dt;
            if (p.Life >= p.MaxLife)
            {
                _particles.RemoveAt(i);
                continue;
            }
            p.PrevX = p.X;
            p.PrevY = p.Y;
            p.Vy += p.Gravity * dt;
            p.X += p.Vx * dt;
            p.Y += p.Vy * dt;
            if (p.Kind != ParticleKind.Firework)
            {
                p.Vx *= damp;
                p.Vy *= damp;
            }
            else
            {
                p.Vx *= Math.Pow(0.97, dt * 60.0);
            }
            p.Angle += p.Spin * dt;
            _particles[i] = p;
        }

        for (int i = _ribbon.Count - 1; i >= 0; i--)
        {
            var r = _ribbon[i];
            r.Life -= dt;
            if (r.Life <= 0) _ribbon.RemoveAt(i);
            else _ribbon[i] = r;
        }

        for (int i = _waves.Count - 1; i >= 0; i--)
        {
            var w = _waves[i];
            w.Life += dt;
            if (w.Life >= w.MaxLife)
            {
                _waves.RemoveAt(i);
                continue;
            }
            double ease = 1.0 - Math.Pow(1.0 - w.Life / w.MaxLife, 3);
            w.Radius = 4 + w.MaxRadius * ease;
            _waves[i] = w;
        }
    }

    private FxParticle CreateTrailParticle(CursorTrailStyle style, double px, double py, Vector delta, double intensity)
    {
        return style switch
        {
            CursorTrailStyle.SakuraPetals => new FxParticle
            {
                X = px, Y = py, PrevX = px, PrevY = py,
                Vx = (_rng.NextDouble() - 0.5) * 38 + 12,
                Vy = 22 + _rng.NextDouble() * 34,
                Gravity = 18,
                Size = (4.2 + _rng.NextDouble() * 3.8) * Math.Clamp(intensity, 0.6, 1.35),
                Life = 0, MaxLife = 0.75 + _rng.NextDouble() * 0.45,
                ColorSeed = _rng.NextDouble(),
                Angle = _rng.NextDouble() * 360,
                Spin = (_rng.NextDouble() - 0.5) * 220,
                Kind = ParticleKind.Sakura
            },
            CursorTrailStyle.MagicFlame => new FxParticle
            {
                X = px, Y = py, PrevX = px, PrevY = py,
                Vx = (_rng.NextDouble() - 0.5) * 26 - delta.X * 0.15,
                Vy = -(38 + _rng.NextDouble() * 52),
                Gravity = -55,
                Size = (3.4 + _rng.NextDouble() * 3.8) * Math.Clamp(intensity, 0.6, 1.35),
                Life = 0, MaxLife = 0.36 + _rng.NextDouble() * 0.28,
                ColorSeed = _rng.NextDouble(),
                Kind = ParticleKind.Flame
            },
            CursorTrailStyle.RainbowBubbles => new FxParticle
            {
                X = px, Y = py, PrevX = px, PrevY = py,
                Vx = (_rng.NextDouble() - 0.5) * 28,
                Vy = -(24 + _rng.NextDouble() * 38),
                Gravity = -18,
                Size = (4.5 + _rng.NextDouble() * 6.5) * Math.Clamp(intensity, 0.6, 1.35),
                Life = 0, MaxLife = 0.70 + _rng.NextDouble() * 0.45,
                ColorSeed = _rng.NextDouble(),
                Kind = ParticleKind.Bubble
            },
            CursorTrailStyle.Sparkles => new FxParticle
            {
                X = px, Y = py, PrevX = px, PrevY = py,
                Vx = (_rng.NextDouble() - 0.5) * 32 - delta.X * 0.35,
                Vy = (_rng.NextDouble() - 0.5) * 32 + 14,
                Size = (2.4 + _rng.NextDouble() * 3.2) * Math.Clamp(intensity, 0.5, 1.4),
                Life = 0, MaxLife = 0.45 + _rng.NextDouble() * 0.35,
                ColorSeed = _rng.NextDouble(),
                Angle = _rng.NextDouble() * 360,
                Spin = 110,
                Kind = ParticleKind.Sparkle
            },
            _ => new FxParticle
            {
                X = px, Y = py, PrevX = px, PrevY = py,
                Vx = (_rng.NextDouble() - 0.5) * 32 - delta.X * 0.35,
                Vy = (_rng.NextDouble() - 0.5) * 32 + 16,
                Size = (2.0 + _rng.NextDouble() * 3.2) * Math.Clamp(intensity, 0.5, 1.4),
                Life = 0, MaxLife = 0.42 + _rng.NextDouble() * 0.32,
                ColorSeed = _rng.NextDouble(),
                Kind = ParticleKind.Dot
            }
        };
    }

    public void Render(DrawingContext dc, AppSettings settings)
    {
        if (!settings.CursorFxEnabled) return;

        var (c1, c2) = ResolvePalette(settings);
        double intensity = Math.Clamp(settings.CursorFxIntensity, 0.3, 1.5);

        // Optional ambient Cursor Glow halo around pointer
        if (settings.CursorGlowEnabled && _hasLastCursor)
        {
            double r = 24 * intensity;
            dc.DrawEllipse(RenderCache.Brush(c1, 0.14), null, _smoothCursor, r * 1.4, r * 1.4);
            dc.DrawEllipse(RenderCache.Brush(c2, 0.22), null, _smoothCursor, r * 0.72, r * 0.72);
        }

        // OrbitHalo mode: 3 glowing orbs whirling smoothly around the cursor
        if (settings.CursorTrailStyle == CursorTrailStyle.OrbitHalo && _hasLastCursor)
        {
            double orbitR = 20 * Math.Clamp(intensity, 0.7, 1.45) + _reticlePulse * 8;
            dc.DrawEllipse(null, RenderCache.Pen(c1, 0.22, 1.1), _smoothCursor, orbitR, orbitR);
            for (int k = 0; k < 3; k++)
            {
                double baseAng = _orbitAngle + k * (Math.PI * 2.0 / 3.0);
                Color oc = settings.CursorColorMode == CursorColorMode.Rainbow
                    ? ColorHelper.FromHsv((_time * 90 + k * 120) % 360, 0.85, 1.0)
                    : ColorHelper.Lerp(c1, c2, k / 2.0);

                // Tiny comet tail along orbit arc
                for (int t = 1; t <= 4; t++)
                {
                    double ta = baseAng - t * 0.14;
                    var tp = new Point(_smoothCursor.X + Math.Cos(ta) * orbitR, _smoothCursor.Y + Math.Sin(ta) * orbitR);
                    double tr = (3.4 - t * 0.6) * Math.Clamp(intensity, 0.7, 1.3);
                    dc.DrawEllipse(RenderCache.Brush(oc, 0.45 - t * 0.09), null, tp, tr, tr);
                }

                var op = new Point(_smoothCursor.X + Math.Cos(baseAng) * orbitR, _smoothCursor.Y + Math.Sin(baseAng) * orbitR);
                double sz = 3.6 * Math.Clamp(intensity, 0.7, 1.35);
                dc.DrawEllipse(RenderCache.Brush(oc, 0.35), null, op, sz * 2.3, sz * 2.3);
                dc.DrawEllipse(RenderCache.Brush(Colors.White, 0.95), null, op, sz * 0.85, sz * 0.85);
            }
        }
        // CyberReticle mode: rotating sci-fi segmented ring around cursor
        else if (settings.CursorTrailStyle == CursorTrailStyle.CyberReticle && _hasLastCursor)
        {
            double r = (17 + _reticlePulse * 9) * Math.Clamp(intensity, 0.7, 1.4);
            double rOuter = r + 5.5;
            var pen1 = RenderCache.Pen(c1, 0.82, 1.8, true);
            var pen2 = RenderCache.Pen(c2, 0.58, 1.2, true);

            for (int seg = 0; seg < 4; seg++)
            {
                double a0 = _time * 1.6 + seg * (Math.PI * 0.5);
                double a1 = a0 + 0.65;
                Point p0 = new(_smoothCursor.X + Math.Cos(a0) * r, _smoothCursor.Y + Math.Sin(a0) * r);
                Point p1 = new(_smoothCursor.X + Math.Cos(a1) * r, _smoothCursor.Y + Math.Sin(a1) * r);
                dc.DrawLine(pen1, p0, p1);

                // Outer tick marks rotating opposite direction
                double ta = -_time * 1.1 + seg * (Math.PI * 0.5) + Math.PI * 0.25;
                Point t0 = new(_smoothCursor.X + Math.Cos(ta) * (rOuter - 3), _smoothCursor.Y + Math.Sin(ta) * (rOuter - 3));
                Point t1 = new(_smoothCursor.X + Math.Cos(ta) * (rOuter + 3), _smoothCursor.Y + Math.Sin(ta) * (rOuter + 3));
                dc.DrawLine(pen2, t0, t1);
            }
        }

        // NeonRibbon & Lightning trails
        if (_ribbon.Count >= 2)
        {
            if (settings.CursorTrailStyle == CursorTrailStyle.NeonRibbon)
            {
                for (int i = 1; i < _ribbon.Count; i++)
                {
                    double t = i / (double)_ribbon.Count;
                    double alpha = Math.Clamp((_ribbon[i].Life / _ribbon[i].MaxLife) * t, 0, 1);
                    Color c = SampleColor(c1, c2, t, settings);
                    double width = (1.4 + 5.4 * t) * Math.Clamp(intensity, 0.5, 1.4);

                    dc.DrawLine(RenderCache.Pen(c, alpha * 0.35, width * 2.2, true), _ribbon[i - 1].Pos, _ribbon[i].Pos);
                    dc.DrawLine(RenderCache.Pen(Colors.White, alpha * 0.85, width * 0.7, true), _ribbon[i - 1].Pos, _ribbon[i].Pos);
                }
            }
            else if (settings.CursorTrailStyle == CursorTrailStyle.Lightning)
            {
                for (int i = 1; i < _ribbon.Count; i++)
                {
                    double t = i / (double)_ribbon.Count;
                    double alpha = Math.Clamp((_ribbon[i].Life / _ribbon[i].MaxLife) * t, 0, 1);
                    Point a = _ribbon[i - 1].Pos;
                    Point b = _ribbon[i].Pos;
                    // Deterministic high-frequency electric jitter
                    double jitter = (Math.Sin(_time * 75 + i * 7.3) * 6.5) * intensity;
                    Point mid = new((a.X + b.X) * 0.5 + jitter, (a.Y + b.Y) * 0.5 - jitter * 0.7);
                    Color c = SampleColor(c1, c2, t, settings);

                    dc.DrawLine(RenderCache.Pen(c, alpha * 0.42, 4.6 * intensity, true), a, mid);
                    dc.DrawLine(RenderCache.Pen(c, alpha * 0.42, 4.6 * intensity, true), mid, b);
                    dc.DrawLine(RenderCache.Pen(Colors.White, alpha * 0.95, 1.5, true), a, mid);
                    dc.DrawLine(RenderCache.Pen(Colors.White, alpha * 0.95, 1.5, true), mid, b);
                }
            }
        }

        // Particles (all 8 particle kinds rendered via zero-allocation RenderCache)
        foreach (var p in _particles)
        {
            double progress = p.Life / p.MaxLife;
            double remain = 1.0 - progress;
            Color c = SampleColor(c1, c2, p.ColorSeed, settings);

            switch (p.Kind)
            {
                case ParticleKind.Dot:
                {
                    double sz = p.Size * (0.4 + 0.6 * remain);
                    var pt = new Point(p.X, p.Y);
                    dc.DrawEllipse(RenderCache.Brush(c, remain * 0.34), null, pt, sz * 2.2, sz * 2.2);
                    dc.DrawEllipse(RenderCache.Brush(Colors.White, remain * 0.92), null, pt, sz * 0.85, sz * 0.85);
                    break;
                }
                case ParticleKind.Sparkle:
                {
                    double sz = p.Size * (0.4 + 0.6 * remain);
                    DrawStarSparkle(dc, p.X, p.Y, sz * 1.9, p.Angle, c, remain);
                    break;
                }
                case ParticleKind.Sakura:
                {
                    Color petal = ColorHelper.Lerp(Color.FromRgb(255, 165, 202), Color.FromRgb(255, 228, 240), p.ColorSeed);
                    if (settings.CursorColorMode != CursorColorMode.PresetAccent && settings.CursorColorMode != CursorColorMode.SakuraPink)
                        petal = ColorHelper.Lerp(c, Colors.White, 0.35);
                    dc.PushTransform(new RotateTransform(p.Angle, p.X, p.Y));
                    dc.DrawEllipse(RenderCache.Brush(petal, remain * 0.9), null, new Point(p.X, p.Y), p.Size, p.Size * 0.52);
                    dc.DrawEllipse(RenderCache.Brush(Colors.White, remain * 0.35), null, new Point(p.X - p.Size * 0.2, p.Y - p.Size * 0.15), p.Size * 0.35, p.Size * 0.25);
                    dc.Pop();
                    break;
                }
                case ParticleKind.Flame:
                {
                    Color flameC = progress < 0.35
                        ? ColorHelper.Lerp(Colors.White, Color.FromRgb(255, 225, 95), progress / 0.35)
                        : ColorHelper.Lerp(Color.FromRgb(255, 130, 42), c, (progress - 0.35) / 0.65);
                    double sz = p.Size * (0.3 + 0.85 * remain);
                    var pt = new Point(p.X, p.Y);
                    dc.DrawEllipse(RenderCache.Brush(flameC, remain * 0.35), null, pt, sz * 2.0, sz * 2.0);
                    dc.DrawEllipse(RenderCache.Brush(flameC, remain * 0.92), null, pt, sz, sz);
                    break;
                }
                case ParticleKind.Bubble:
                {
                    Color bc = ColorHelper.FromHsv((p.ColorSeed * 360 + _time * 80) % 360, 0.75, 1.0);
                    if (settings.CursorColorMode != CursorColorMode.Rainbow && settings.CursorColorMode != CursorColorMode.PresetAccent)
                        bc = c;
                    double sz = p.Size * (0.75 + 0.35 * progress);
                    var pt = new Point(p.X, p.Y);
                    dc.DrawEllipse(RenderCache.Brush(bc, remain * 0.14), RenderCache.Pen(bc, remain * 0.82, 1.4), pt, sz, sz);
                    dc.DrawEllipse(RenderCache.Brush(Colors.White, remain * 0.72), null, new Point(p.X - sz * 0.32, p.Y - sz * 0.32), sz * 0.22, sz * 0.16);
                    break;
                }
                case ParticleKind.PawPrint:
                {
                    DrawPawPrint(dc, p.X, p.Y, p.Size, p.Angle, c, remain * 0.82);
                    break;
                }
                case ParticleKind.Firework:
                {
                    var head = new Point(p.X, p.Y);
                    var tail = new Point(p.PrevX - p.Vx * 0.025, p.PrevY - p.Vy * 0.025);
                    Color fc = ColorHelper.FromHsv((p.ColorSeed * 360 + _time * 60) % 360, 0.9, 1.0);
                    if (settings.CursorColorMode != CursorColorMode.Rainbow && settings.CursorColorMode != CursorColorMode.PresetAccent)
                        fc = c;
                    dc.DrawLine(RenderCache.Pen(fc, remain * 0.88, p.Size * 0.95, true), head, tail);
                    dc.DrawEllipse(RenderCache.Brush(Colors.White, remain), null, head, p.Size * 0.65, p.Size * 0.65);
                    break;
                }
                case ParticleKind.Heart:
                {
                    Color hc = p.ColorSeed < 0.5 ? Color.FromRgb(255, 102, 166) : c;
                    string sym = p.ColorSeed < 0.5 ? "♥" : "✦";
                    var ft = new FormattedText(sym, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                        new Typeface("Segoe UI Semibold"), p.Size * (0.75 + 0.35 * remain),
                        RenderCache.Brush(hc, remain), 1.0);
                    dc.DrawText(ft, new Point(p.X - ft.Width * 0.5, p.Y - ft.Height * 0.5));
                    break;
                }
            }
        }

        // Click Waves
        foreach (var w in _waves)
        {
            double remain = 1.0 - w.Life / w.MaxLife;
            Color c = w.IsRightClick ? c2 : c1;
            var center = new Point(w.X, w.Y);

            if (w.Style == ClickFxStyle.Shockwave)
            {
                // Expanding electric hexagon + radial lightning ticks
                var pen = RenderCache.Pen(c, remain * 0.88, 2.2 * remain + 0.8, true);
                var corePen = RenderCache.Pen(Colors.White, remain * 0.7, 1.1, true);
                const int sides = 6;
                for (int s = 0; s < sides; s++)
                {
                    double a0 = w.SeedAngle + s * (Math.PI * 2 / sides);
                    double a1 = w.SeedAngle + (s + 1) * (Math.PI * 2 / sides);
                    Point p0 = new(w.X + Math.Cos(a0) * w.Radius, w.Y + Math.Sin(a0) * w.Radius);
                    Point p1 = new(w.X + Math.Cos(a1) * w.Radius, w.Y + Math.Sin(a1) * w.Radius);
                    dc.DrawLine(pen, p0, p1);
                    dc.DrawLine(corePen, p0, p1);

                    Point pOut = new(w.X + Math.Cos(a0) * (w.Radius + 10 * remain), w.Y + Math.Sin(a0) * (w.Radius + 10 * remain));
                    dc.DrawLine(pen, p0, pOut);
                }
            }
            else
            {
                dc.DrawEllipse(null, RenderCache.Pen(c, remain * 0.78, 2.4 * remain + 0.8), center, w.Radius, w.Radius);
                if (w.Radius > 10)
                {
                    dc.DrawEllipse(null, RenderCache.Pen(Colors.White, remain * 0.52, 1.2), center, w.Radius * 0.68, w.Radius * 0.68);
                }
            }
        }
    }

    private (Color c1, Color c2) ResolvePalette(AppSettings settings)
    {
        return settings.CursorColorMode switch
        {
            CursorColorMode.Rainbow => (
                ColorHelper.FromHsv((_time * 95) % 360, 0.88, 1.0),
                ColorHelper.FromHsv((_time * 95 + 110) % 360, 0.88, 1.0)),
            CursorColorMode.SakuraPink => (Color.FromRgb(255, 130, 182), Color.FromRgb(255, 210, 232)),
            CursorColorMode.CyberCyan => (Color.FromRgb(0, 245, 212), Color.FromRgb(185, 85, 255)),
            CursorColorMode.GoldenStar => (Color.FromRgb(255, 208, 82), Color.FromRgb(255, 246, 185)),
            _ => (
                ColorHelper.ParseHex(settings.AccentColorHex, Colors.HotPink),
                ColorHelper.ParseHex(settings.SecondaryColorHex, Colors.Cyan))
        };
    }

    private Color SampleColor(Color c1, Color c2, double seed, AppSettings settings)
    {
        if (settings.CursorColorMode == CursorColorMode.Rainbow)
            return ColorHelper.FromHsv((_time * 95 + seed * 180) % 360, 0.88, 1.0);
        return ColorHelper.Lerp(c1, c2, seed);
    }

    private static void DrawPawPrint(DrawingContext dc, double x, double y, double sz, double angle, Color c, double alpha)
    {
        dc.PushTransform(new RotateTransform(angle, x, y));
        var br = RenderCache.Brush(c, alpha);
        var hi = RenderCache.Brush(Colors.White, alpha * 0.4);
        // Main center pad
        dc.DrawEllipse(br, null, new Point(x, y + sz * 0.25), sz * 0.72, sz * 0.58);
        // 3 cute little toe beans
        dc.DrawEllipse(br, null, new Point(x - sz * 0.68, y - sz * 0.42), sz * 0.30, sz * 0.36);
        dc.DrawEllipse(br, null, new Point(x, y - sz * 0.66), sz * 0.31, sz * 0.38);
        dc.DrawEllipse(br, null, new Point(x + sz * 0.68, y - sz * 0.42), sz * 0.30, sz * 0.36);
        // Tiny shine
        dc.DrawEllipse(hi, null, new Point(x, y + sz * 0.15), sz * 0.28, sz * 0.20);
        dc.Pop();
    }

    private static void DrawStarSparkle(DrawingContext dc, double x, double y, double radius, double angle, Color c, double alpha)
    {
        var geom = new StreamGeometry();
        using (var ctx = geom.Open())
        {
            double inner = radius * 0.28;
            ctx.BeginFigure(new Point(x, y - radius), isFilled: true, isClosed: true);
            ctx.LineTo(new Point(x + inner, y - inner), false, false);
            ctx.LineTo(new Point(x + radius, y), false, false);
            ctx.LineTo(new Point(x + inner, y + inner), false, false);
            ctx.LineTo(new Point(x, y + radius), false, false);
            ctx.LineTo(new Point(x - inner, y + inner), false, false);
            ctx.LineTo(new Point(x - radius, y), false, false);
            ctx.LineTo(new Point(x - inner, y - inner), false, false);
        }
        geom.Freeze();

        dc.PushTransform(new RotateTransform(angle, x, y));
        dc.DrawGeometry(RenderCache.Brush(c, alpha * 0.9), null, geom);
        dc.DrawEllipse(RenderCache.Brush(Colors.White, alpha), null, new Point(x, y), radius * 0.25, radius * 0.25);
        dc.Pop();
    }
}
