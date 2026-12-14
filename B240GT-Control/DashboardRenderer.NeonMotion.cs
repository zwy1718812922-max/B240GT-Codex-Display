using Color = B240GTControl.Ink;

namespace B240GTControl;

internal sealed partial class DashboardRenderer
{
    private readonly RasterImage _neonMotion = new(480, 480);
    private NeonPixel[]? _neonPixels;
    private Rgba32[]? _neonEnergy, _neonMetal;
    private const int NeonWidth = 512, NeonHeight = 65;
    private readonly record struct NeonPixel(int X, int Y, double Radius, double Angle, double Progress);

    private void DrawNeonMotion(FrameCanvas context, double ratio, double seconds)
    {
        EnsureNeonMaterial();
        var time = double.IsFinite(seconds) ? Math.Max(0, seconds) : 0;
        ratio = Math.Clamp(ratio, 0, 1);
        var drift = time * 42 % NeonWidth;
        _neonMotion.ProcessPixelRows(rows =>
        {
            for (var y = 0; y < rows.Height; y++) rows.GetRowSpan(y).Clear();
            foreach (var p in _neonPixels!)
            {
                var r = p.Radius;
                Rgba32 color; double alpha;
                if (r < 158)
                {
                    if (ratio <= 0 || p.Progress >= ratio) continue;
                    var u = p.Angle / StarTau * NeonWidth * 3 + drift
                        + 10 * Math.Sin(p.Angle * 6 + r * .19 - time * .8);
                    var v = r - 129 + 2.2 * Math.Sin(p.Angle * 8 + time * .65);
                    color = NeonSample(_neonEnergy!, u, v);
                    var wave = Math.Pow(.5 + .5 * Math.Sin(r * .7 + 2 * Math.Sin(p.Angle * 5 - time) + time * 2), 10);
                    color = MixJade(color, new Rgba32(185, 253, 255), wave * .65);
                    alpha = SmoothStep(129, 131, r) * (1 - SmoothStep(155, 158, r));
                    if (ratio < .99999)
                    {
                        var fade = Math.Min(.01, ratio * .25);
                        alpha *= SmoothStep(0, fade, p.Progress) * SmoothStep(0, fade, ratio - p.Progress);
                    }
                }
                else
                {
                    // Separate rigid assemblies counter-rotate; only the energy is deformed.
                    var outer = r >= 176;
                    var u = p.Angle / StarTau * NeonWidth * 4 + time * (outer ? -13 : 22) % NeonWidth;
                    color = NeonSample(_neonMetal!, u, r - 129);
                    alpha = outer ? SmoothStep(176, 178, r) * (1 - SmoothStep(188, 191, r))
                        : SmoothStep(159, 161, r) * (1 - SmoothStep(172, 175, r));
                }
                alpha *= 1 - SmoothStep(262, 269, p.Y);
                color = color.WithOpacity((byte)Math.Clamp(Math.Round(alpha * 255), 0, 255));
                rows.GetRowSpan(p.Y)[p.X] = color;
            }
        });
        _neonMotion.Draw(c => DrawNeonLights(c, time, ratio));
        context.DrawImage(_neonMotion, 1f);
    }

    private void EnsureNeonMaterial()
    {
        if (_neonPixels is not null) return;
        var points = new List<NeonPixel>();
        for (var y = 0; y < 269; y++) for (var x = 45; x < 435; x++)
        {
            var dx = x - 239d; var dy = y - 140d;
            var r = Math.Sqrt(dx * dx + dy * dy);
            if (r < 129 || r > 191) continue;
            var angle = Math.Atan2(dy, dx);
            var progress = ((-65 * Math.PI / 180 - angle) / StarTau + 2) % 1;
            points.Add(new NeonPixel(x, y, r, angle, progress));
        }
        Rgba32[] Tile(RasterImage source)
        {
            var tile = new Rgba32[NeonWidth * NeonHeight];
            for (var y = 0; y < NeonHeight; y++) for (var x = 0; x < NeonWidth; x++)
            {
                Rgba32 At(int n)
                {
                    // Sample a complete side sector, excluding the clipped top and data panel.
                    var angle = (150 + n * 60d / 576) * Math.PI / 180;
                    return SkySample(source, 239 + Math.Cos(angle) * (129 + y), 140 + Math.Sin(angle) * (129 + y));
                }
                tile[y * NeonWidth + x] = x < 64 ? MixJade(At(x + NeonWidth), At(x), SmoothStep(0, 64, x)) : At(x);
            }
            return tile;
        }
        _neonEnergy = Tile(WeeklyArt("neon-active.png"));
        _neonMetal = Tile(WeeklyArt("neon-background.png"));
        _neonPixels = points.ToArray();
    }

    private static Rgba32 NeonSample(Rgba32[] tile, double u, double v)
    {
        u = (u % NeonWidth + NeonWidth) % NeonWidth;
        v = Math.Clamp(v, 0, NeonHeight - 1.001);
        var x = (int)u; var y = (int)v; var nx = (x + 1) % NeonWidth;
        return MixJade(MixJade(tile[y * NeonWidth + x], tile[y * NeonWidth + nx], u - x),
            MixJade(tile[(y + 1) * NeonWidth + x], tile[(y + 1) * NeonWidth + nx], u - x), v - y);
    }

    private static PointF NeonPoint(double angle, double radius) =>
        new((float)(239 + Math.Cos(angle) * radius), (float)(140 + Math.Sin(angle) * radius));

    private static void DrawNeonLights(FrameCanvas c, double time, double ratio)
    {
        var cyan = Color.ParseHex("65F4FF"); var violet = Color.ParseHex("B17BFF");
        for (var ring = 0; ring < 2; ring++)
        {
            var r = ring == 0 ? 167 : 183;
            var angle = time * (ring == 0 ? -.42 : .28) + ring * 2.4;
            var color = ring == 0 ? cyan : violet;
            for (var i = 0; i < 36; i++)
            {
                var a = angle + (ring == 0 ? 1 : -1) * i * .018;
                var from = NeonPoint(a, r); var to = NeonPoint(a + (ring == 0 ? .019 : -.019), r);
                if (from.Y > 260 || to.Y > 260) continue;
                DrawLine(c, from, to, color.WithAlpha((float)Math.Pow(1 - i / 36d, 2) * .8f), 2);
            }
            var head = NeonPoint(angle, r);
            if (head.Y < 257) StarSpark(c, head, 1.8f, .9f, color);
            for (var i = 0; i < 24; i++)
            {
                var a = i * StarTau / 24 + time * (ring == 0 ? .075 : -.045);
                var p = NeonPoint(a, r + 3);
                if (p.Y > 260) continue;
                var strength = (float)(.15 + .65 * Math.Pow(.5 + .5 * Math.Sin(time * 1.5 - i * .5), 3));
                DrawLine(c, p, NeonPoint(a + .026, r + 3), color.WithAlpha(strength), 1.6f);
            }
        }
        for (var i = 0; i < 22; i++)
        {
            var progress = (i * .61803398875 + time * .045) % 1;
            if (progress >= ratio) continue;
            var opacity = (float)(SmoothStep(0, .008, progress) * SmoothStep(0, .008, ratio - progress));
            StarSpark(c, NeonPoint(-65 * Math.PI / 180 - progress * StarTau, 143 + 8 * Math.Sin(i * 2.3 + time * .5)),
                i % 5 == 0 ? 1.15f : .6f, opacity * .7f, cyan);
        }
        // Actuator lights breathe at different phases instead of full-screen strobing.
        foreach (var side in new[] { -1, 1 })
        {
            var x = side < 0 ? 19f : 459f;
            var y = 140f + (float)Math.Sin(time * .75 + side) * 3;
            DrawLine(c, new PointF(x - 12, y), new PointF(x + 12, y), cyan.WithAlpha(.25f), 5);
            StarSpark(c, new PointF(x, y), 2.1f, (float)(.5 + .25 * Math.Sin(time * 1.4 + side)), side < 0 ? cyan : violet);
        }
        // Traveling electrical pulses follow the existing bevel, outside the metric text.
        var route = new[] { new PointF(28, 277), new(452, 277), new(465, 290), new(465, 340),
            new(452, 353), new(27, 353), new(15, 340), new(15, 290), new(28, 277) };
        var lengths = new double[route.Length - 1]; var total = 0d;
        for (var i = 0; i < lengths.Length; i++)
            total += lengths[i] = Math.Sqrt(Math.Pow(route[i + 1].X - route[i].X, 2) + Math.Pow(route[i + 1].Y - route[i].Y, 2));
        PointF At(double distance)
        {
            distance = (distance % total + total) % total;
            for (var i = 0; i < lengths.Length; i++)
            {
                if (distance <= lengths[i])
                {
                    var t = (float)(distance / lengths[i]);
                    return new PointF(route[i].X + (route[i + 1].X - route[i].X) * t, route[i].Y + (route[i + 1].Y - route[i].Y) * t);
                }
                distance -= lengths[i];
            }
            return route[0];
        }
        for (var pulse = 0; pulse < 2; pulse++) for (var i = 0; i < 28; i++)
        {
            var d = time * 90 + pulse * total / 2 - i * 2;
            DrawLine(c, At(d), At(d - 2), (pulse == 0 ? cyan : violet).WithAlpha((1 - i / 28f) * .8f), 1.5f);
        }
    }
}
