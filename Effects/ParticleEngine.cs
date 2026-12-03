using System.Windows;
using System.Windows.Media;
using LivelyDesk.Models;

namespace LivelyDesk.Effects;

public sealed class ParticleEngine
{
    private struct Particle
    {
        public double X, Y;
        public double Vx, Vy;
        public double Size;
        public double Angle;
        public double AngularVel;
        public double Phase;
        public double Alpha;
        public double Life;
        public double MaxLife;
        public double ColorMix;
        public bool IsSpecial; // e.g. shooting star vs twinkling star
    }

    private readonly List<Particle> _particles = new(160);
    private readonly Random _rng = new();
    private ParticleMode _lastMode = ParticleMode.Sakura;
    private double _time;

    public void Update(double dt, double width, double height, Point cursor, Vector cursorVel, AppSettings settings)
    {
        if (!settings.ParticlesEnabled) return;
        _time += dt;

        if (_lastMode != settings.ParticleMode)
        {
            _lastMode = settings.ParticleMode;
            _particles.Clear();
        }

        int targetCount = settings.ParticleMode switch
        {
            ParticleMode.Sakura => (int)(25 + settings.ParticleDensity * 65),
            ParticleMode.Snow => (int)(40 + settings.ParticleDensity * 95),
            ParticleMode.Fireflies => (int)(20 + settings.ParticleDensity * 45),
            ParticleMode.ShootingStars => (int)(30 + settings.ParticleDensity * 50),
            ParticleMode.NeonBubbles => (int)(18 + settings.ParticleDensity * 40),
            _ => 45
        };

        while (_particles.Count < targetCount)
        {
            _particles.Add(SpawnParticle(width, height, settings.ParticleMode, initial: _particles.Count < targetCount - 3));
        }
        if (_particles.Count > targetCount)
        {
            _particles.RemoveRange(targetCount, _particles.Count - targetCount);
        }

        double speed = settings.ParticleSpeed;
        double cursorSpeed = cursorVel.Length;
        double damp985 = Math.Pow(0.985, dt * 60.0);
        double damp980 = Math.Pow(0.980, dt * 60.0);

        for (int i = 0; i < _particles.Count; i++)
        {
            var p = _particles[i];
            p.Phase += dt * (1.2 + p.ColorMix);

            // Gentle cursor wind interaction
            double dx = p.X - cursor.X;
            double dy = p.Y - cursor.Y;
            double distSq = dx * dx + dy * dy;
            if (distSq < 15000 && distSq > 4 && !p.IsSpecial)
            {
                double dist = Math.Sqrt(distSq);
                double force = (1.0 - dist / 122.0) * (90.0 + Math.Min(cursorSpeed * 0.25, 180.0)) * dt;
                p.Vx += (dx / dist) * force * 0.45;
                p.Vy += (dy / dist) * force * 0.35;
            }

            switch (settings.ParticleMode)
            {
                case ParticleMode.Sakura:
                    p.X += (p.Vx + Math.Sin(p.Phase * 1.4) * 32.0) * dt * speed;
                    p.Y += p.Vy * dt * speed;
                    p.Vx *= damp985;
                    p.Angle += p.AngularVel * dt * speed;
                    if (p.Y > height + 30 || p.X > width + 50 || p.X < -50)
                        p = SpawnParticle(width, height, ParticleMode.Sakura, initial: false);
                    break;

                case ParticleMode.Snow:
                    p.X += (p.Vx + Math.Sin(p.Phase) * 18.0) * dt * speed;
                    p.Y += p.Vy * dt * speed;
                    p.Vx *= damp980;
                    if (p.Y > height + 20)
                        p = SpawnParticle(width, height, ParticleMode.Snow, initial: false);
                    if (p.X < -20) p.X = width + 15;
                    if (p.X > width + 20) p.X = -15;
                    break;

                case ParticleMode.Fireflies:
                    p.Vx += Math.Sin(p.Phase * 0.9) * 18.0 * dt;
                    p.Vy += Math.Cos(p.Phase * 0.7) * 18.0 * dt;
                    p.Vx = Math.Clamp(p.Vx, -45, 45);
                    p.Vy = Math.Clamp(p.Vy, -45, 45);
                    p.X += p.Vx * dt * speed;
                    p.Y += p.Vy * dt * speed;
                    if (p.X < -30) p.X = width + 25;
                    if (p.X > width + 30) p.X = -25;
                    if (p.Y < -30) p.Y = height + 25;
                    if (p.Y > height + 30) p.Y = -25;
                    break;

                case ParticleMode.ShootingStars:
                    if (p.IsSpecial)
                    {
                        p.X += p.Vx * dt * speed;
                        p.Y += p.Vy * dt * speed;
                        p.Life += dt;
                        if (p.Life >= p.MaxLife || p.X > width + 120 || p.Y > height + 120)
                            p = SpawnParticle(width, height, ParticleMode.ShootingStars, initial: false);
                    }
                    else
                    {
                        // Twinkling star slowly drifting
                        p.X += p.Vx * dt * speed * 0.3;
                        if (p.X > width + 10) p.X = -10;
                        if (_rng.NextDouble() < 0.072 * dt * speed)
                        {
                            // Occasionally transform into a shooting star
                            p.IsSpecial = true;
                            p.X = _rng.NextDouble() * width * 0.8;
                            p.Y = _rng.NextDouble() * height * 0.45;
                            p.Vx = 520 + _rng.NextDouble() * 380;
                            p.Vy = 220 + _rng.NextDouble() * 200;
                            p.Life = 0;
                            p.MaxLife = 0.65 + _rng.NextDouble() * 0.55;
                            p.Size = 2.2 + _rng.NextDouble() * 1.8;
                        }
                    }
                    break;

                case ParticleMode.NeonBubbles:
                    p.X += (p.Vx + Math.Sin(p.Phase * 1.1) * 14.0) * dt * speed;
                    p.Y += p.Vy * dt * speed;
                    p.Vx *= damp980;
                    if (p.Y < -40)
                        p = SpawnParticle(width, height, ParticleMode.NeonBubbles, initial: false);
                    break;
            }

            _particles[i] = p;
        }
    }

    private Particle SpawnParticle(double width, double height, ParticleMode mode, bool initial)
    {
        double w = Math.Max(400, width);
        double h = Math.Max(300, height);

        return mode switch
        {
            ParticleMode.Sakura => new Particle
            {
                X = _rng.NextDouble() * w,
                Y = initial ? _rng.NextDouble() * h : -15 - _rng.NextDouble() * 40,
                Vx = 18 + _rng.NextDouble() * 28,
                Vy = 38 + _rng.NextDouble() * 42,
                Size = 5.5 + _rng.NextDouble() * 6.5,
                Angle = _rng.NextDouble() * 360,
                AngularVel = (_rng.NextDouble() - 0.5) * 140,
                Phase = _rng.NextDouble() * Math.PI * 2,
                Alpha = 0.55 + _rng.NextDouble() * 0.45,
                ColorMix = _rng.NextDouble()
            },
            ParticleMode.Snow => new Particle
            {
                X = _rng.NextDouble() * w,
                Y = initial ? _rng.NextDouble() * h : -10 - _rng.NextDouble() * 30,
                Vx = (_rng.NextDouble() - 0.5) * 16,
                Vy = 28 + _rng.NextDouble() * 58,
                Size = 2.0 + _rng.NextDouble() * 4.5,
                Phase = _rng.NextDouble() * Math.PI * 2,
                Alpha = 0.4 + _rng.NextDouble() * 0.55,
                ColorMix = _rng.NextDouble()
            },
            ParticleMode.Fireflies => new Particle
            {
                X = _rng.NextDouble() * w,
                Y = _rng.NextDouble() * h,
                Vx = (_rng.NextDouble() - 0.5) * 35,
                Vy = (_rng.NextDouble() - 0.5) * 35,
                Size = 2.8 + _rng.NextDouble() * 3.8,
                Phase = _rng.NextDouble() * Math.PI * 2,
                Alpha = 0.6 + _rng.NextDouble() * 0.4,
                ColorMix = _rng.NextDouble()
            },
            ParticleMode.ShootingStars => new Particle
            {
                X = _rng.NextDouble() * w,
                Y = _rng.NextDouble() * h * 0.85,
                Vx = 6 + _rng.NextDouble() * 8,
                Vy = 0,
                Size = 1.4 + _rng.NextDouble() * 2.4,
                Phase = _rng.NextDouble() * Math.PI * 2,
                Alpha = 0.4 + _rng.NextDouble() * 0.6,
                ColorMix = _rng.NextDouble(),
                IsSpecial = false
            },
            ParticleMode.NeonBubbles => new Particle
            {
                X = _rng.NextDouble() * w,
                Y = initial ? _rng.NextDouble() * h : h + 20 + _rng.NextDouble() * 50,
                Vx = (_rng.NextDouble() - 0.5) * 20,
                Vy = -(25 + _rng.NextDouble() * 45),
                Size = 6 + _rng.NextDouble() * 14,
                Phase = _rng.NextDouble() * Math.PI * 2,
                Alpha = 0.35 + _rng.NextDouble() * 0.45,
                ColorMix = _rng.NextDouble()
            },
            _ => new Particle()
        };
    }

    public void Render(DrawingContext dc, AppSettings settings)
    {
        if (!settings.ParticlesEnabled) return;

        Color accent = ColorHelper.ParseHex(settings.AccentColorHex, Colors.HotPink);
        Color secondary = ColorHelper.ParseHex(settings.SecondaryColorHex, Colors.SkyBlue);
        double globalOpacity = settings.ParticleOpacity;

        foreach (var p in _particles)
        {
            double alpha = Math.Clamp(p.Alpha * globalOpacity, 0, 1);

            switch (settings.ParticleMode)
            {
                case ParticleMode.Sakura:
                {
                    Color petalColor = ColorHelper.Lerp(
                        Color.FromRgb(255, 168, 204),
                        Color.FromRgb(255, 224, 238),
                        p.ColorMix);
                    var brush = RenderCache.Brush(petalColor, alpha);
                    dc.PushTransform(new RotateTransform(p.Angle, p.X, p.Y));
                    double rx = p.Size;
                    double ry = p.Size * (0.48 + 0.22 * Math.Sin(p.Phase * 2));
                    dc.DrawEllipse(brush, null, new Point(p.X, p.Y), rx, ry);
                    var hi = RenderCache.Brush(Colors.White, alpha * 0.35);
                    dc.DrawEllipse(hi, null, new Point(p.X - rx * 0.2, p.Y - ry * 0.2), rx * 0.4, ry * 0.35);
                    dc.Pop();
                    break;
                }

                case ParticleMode.Snow:
                {
                    var glow = RenderCache.Brush(secondary, alpha * 0.28);
                    var core = RenderCache.Brush(Colors.White, alpha);
                    var pt = new Point(p.X, p.Y);
                    dc.DrawEllipse(glow, null, pt, p.Size * 1.9, p.Size * 1.9);
                    dc.DrawEllipse(core, null, pt, p.Size, p.Size);
                    break;
                }

                case ParticleMode.Fireflies:
                {
                    double pulse = 0.35 + 0.65 * (0.5 + 0.5 * Math.Sin(p.Phase * 2.2));
                    Color c = ColorHelper.Lerp(accent, secondary, p.ColorMix);
                    var outer = RenderCache.Brush(c, alpha * pulse * 0.22);
                    var mid = RenderCache.Brush(c, alpha * pulse * 0.55);
                    var core = RenderCache.Brush(Colors.White, alpha * pulse);
                    var pt = new Point(p.X, p.Y);
                    dc.DrawEllipse(outer, null, pt, p.Size * 4.0, p.Size * 4.0);
                    dc.DrawEllipse(mid, null, pt, p.Size * 1.8, p.Size * 1.8);
                    dc.DrawEllipse(core, null, pt, p.Size * 0.75, p.Size * 0.75);
                    break;
                }

                case ParticleMode.ShootingStars:
                {
                    if (p.IsSpecial)
                    {
                        double lifeT = 1.0 - (p.Life / Math.Max(0.01, p.MaxLife));
                        double tailLen = 0.14;
                        Point head = new(p.X, p.Y);
                        Point mid = new(p.X - p.Vx * tailLen * 0.45, p.Y - p.Vy * tailLen * 0.45);
                        Point tail = new(p.X - p.Vx * tailLen, p.Y - p.Vy * tailLen);
                        dc.DrawLine(RenderCache.Pen(accent, alpha * lifeT * 0.4, p.Size * 1.3, true), mid, tail);
                        dc.DrawLine(RenderCache.Pen(Colors.White, alpha * lifeT * 0.9, p.Size * 1.4, true), head, mid);
                        dc.DrawEllipse(RenderCache.Brush(Colors.White, alpha * lifeT), null, head, p.Size * 1.4, p.Size * 1.4);
                    }
                    else
                    {
                        double twinkle = 0.25 + 0.75 * (0.5 + 0.5 * Math.Sin(p.Phase * 2.8));
                        Color starC = ColorHelper.Lerp(Colors.White, secondary, p.ColorMix * 0.5);
                        dc.DrawEllipse(RenderCache.Brush(starC, alpha * twinkle), null, new Point(p.X, p.Y), p.Size, p.Size);
                    }
                    break;
                }

                case ParticleMode.NeonBubbles:
                {
                    Color c = ColorHelper.Lerp(accent, secondary, p.ColorMix);
                    var fill = RenderCache.Brush(c, alpha * 0.12);
                    var pen = RenderCache.Pen(c, alpha * 0.75, 1.6);
                    var pt = new Point(p.X, p.Y);
                    dc.DrawEllipse(fill, pen, pt, p.Size, p.Size);
                    var spec = RenderCache.Brush(Colors.White, alpha * 0.55);
                    dc.DrawEllipse(spec, null, new Point(p.X - p.Size * 0.35, p.Y - p.Size * 0.35), p.Size * 0.22, p.Size * 0.15);
                    break;
                }
            }
        }
    }
}
