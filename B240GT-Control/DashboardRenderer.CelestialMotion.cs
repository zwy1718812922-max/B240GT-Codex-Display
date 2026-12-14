using Color = B240GTControl.Ink;

namespace B240GTControl;

internal sealed partial class DashboardRenderer
{
    private const double StarTau = Math.PI * 2;
    private readonly RasterImage _celestialMotion = new(480, 296);
    private StarPixel[]? _starPixels;
    private Rgba32[]? _starGold;
    private const int StarTextureWidth = 512, StarTextureHeight = 20;
    private readonly record struct StarPixel(int X, int Y, double Radius, double Angle, double Progress);

    private void DrawCelestialMotion(FrameCanvas context, double ratio, double seconds)
    {
        EnsureStarMaterial();
        var time = double.IsFinite(seconds) ? Math.Max(0, seconds) : 0;
        ratio = Math.Clamp(ratio, 0, 1);
        var background = WeeklyArt("celestial-background.png");
        var active = WeeklyArt("celestial-active.png");
        var outerTurn = time * .09 % StarTau;
        var innerTurn = -time * .15 % StarTau;
        var drift = time * 35 % StarTextureWidth;
        _celestialMotion.ProcessPixelRows(rows =>
        {
            for (var y = 0; y < rows.Height; y++) rows.GetRowSpan(y).Clear();
            foreach (var p in _starPixels!)
            {
                var r = p.Radius;
                Rgba32 color;
                double alpha;
                if (r >= 134)
                {
                    // Rotate the painted engraved dial itself, with feathered radial joins.
                    color = SceneRingSample(background, p.Angle + outerTurn, r, time);
                    alpha = SmoothStep(134, 136, r) * (1 - SmoothStep(143.5, 146, r));
                }
                else if (r <= 110)
                {
                    color = StarArtSample(background, p.Angle + innerTurn, r);
                    alpha = SmoothStep(103, 104.5, r) * (1 - SmoothStep(108.5, 110, r));
                }
                else
                {
                    if (ratio <= 0 || p.Progress >= ratio) continue;
                    // One common drift plus bounded curls: no accumulating shear after hours.
                    var u = p.Angle / StarTau * StarTextureWidth * 3 - drift
                        + 12 * Math.Sin(p.Angle * 5 + r * .17 - time * .7);
                    var v = r - 112 + 2 * Math.Sin(p.Angle * 7 - time * .8);
                    color = StarMaterialSample(u, v);
                    var filament = Math.Pow(.5 + .5 * Math.Sin((r - 111) * .72
                        + 2 * Math.Sin(p.Angle * 4 - time * .55) - time * 1.5), 8);
                    color = MixJade(color, new Rgba32(255, 244, 170), filament * .4);
                    var fade = Math.Min(.012, ratio * .25);
                    alpha = SmoothStep(110.5, 112, r) * (1 - SmoothStep(131, 133, r));
                    // Keep the revolving painted clouds in front of the liquid arc.
                    var front = SceneRingSample(background, p.Angle + outerTurn, r, time);
                    var lit = SceneRingSample(active, p.Angle + outerTurn, r, time);
                    var difference = Math.Abs(front.R - lit.R) + Math.Abs(front.G - lit.G) + Math.Abs(front.B - lit.B);
                    var cloudColor = Math.Max(SmoothStep(8, 24, front.G - front.R) * SmoothStep(30, 55, front.G),
                        SmoothStep(125, 175, front.R) * SmoothStep(75, 115, front.G));
                    alpha *= 1 - (1 - SmoothStep(20, 70, difference)) * cloudColor;
                    if (ratio < .99999)
                        alpha *= SmoothStep(0, fade, p.Progress) * SmoothStep(0, fade, ratio - p.Progress);
                }
                color = color.WithOpacity((byte)Math.Clamp(Math.Round(255 * alpha), 0, 255));
                rows.GetRowSpan(p.Y)[p.X] = color;
            }
        });
        // Compose glow on RGBA first: solid brushes on the RGB device canvas lose alpha.
        _celestialMotion.Draw(c => DrawStarOrbits(c, ratio, time, outerTurn));
        context.DrawImage(_celestialMotion, 1f);
    }

    private static void DrawStarOrbits(FrameCanvas context, double ratio, double time, double outerTurn)
    {
        // Two counter-rotating light rails, with continuous curved comet wakes.
        StarComet(context, time * .27, 140, Color.ParseHex("FFE29A"), 1.9f);
        StarComet(context, time * .27 + Math.PI, 140, Color.ParseHex("FFD16E"), 1.5f);
        StarComet(context, -time * .36 + 1.7, 106, Color.ParseHex("87E3D9"), 1.3f);
        for (var i = 0; i < 36; i++)
        {
            var a = i * StarTau / 36 - outerTurn;
            var major = i % 3 == 0;
            DrawLine(context, StarPoint(a, 137), StarPoint(a, major ? 141 : 139),
                Color.FromRgba(255, 218, 128, major ? (byte)150 : (byte)75), major ? .8f : .5f);
        }
        if (ratio <= 0) return;
        // A traveling sun on the energy arc and fine grains within the actual quota only.
        var sunProgress = (time * .035 % 1) * ratio;
        StarSpark(context, StarPoint(Math.PI * .75 + sunProgress * StarTau, 122),
            2.2f, .8f, Color.ParseHex("FFF1BB"));
        for (var i = 0; i < 28; i++)
        {
            var progress = (i * .61803398875 + time * (.016 + i % 3 * .003)) % 1;
            if (progress >= ratio) continue;
            var a = Math.PI * .75 + progress * StarTau;
            var r = 121 + 7 * Math.Sin(i * 2.4 + time * .35);
            var opacity = (float)(.25 + .5 * Math.Pow(.5 + .5 * Math.Sin(time * 1.8 + i), 2));
            var edge = (float)(SmoothStep(0, .008, progress) * SmoothStep(0, .008, ratio - progress));
            StarSpark(context, StarPoint(a, r), i % 7 == 0 ? 1.3f : .65f,
                opacity * edge, Color.ParseHex("FFF3C2"));
        }
    }

    private void EnsureStarMaterial()
    {
        if (_starPixels is not null) return;
        var pixels = new List<StarPixel>();
        for (var y = 10; y < 294; y++) for (var x = 92; x < 388; x++)
        {
            var dx = x - 240d; var dy = (y - 158d) * 1.04;
            var r = Math.Sqrt(dx * dx + dy * dy);
            if (r < 103 || r > 146) continue;
            var angle = Math.Atan2(dy, dx);
            var progress = ((angle - Math.PI * .75) / StarTau + 2) % 1;
            pixels.Add(new StarPixel(x, y, r, angle, progress));
        }
        var source = WeeklyArt("celestial-active.png");
        var texture = new Rgba32[StarTextureWidth * StarTextureHeight];
        // Use the unobstructed gold sector; do not pull stationary clouds into the liquid.
        for (var y = 0; y < StarTextureHeight; y++) for (var x = 0; x < StarTextureWidth; x++)
        {
            Rgba32 At(int u) => StarArtSample(source, (195 + u * 85d / 576) * Math.PI / 180, 113 + y * .9);
            texture[y * StarTextureWidth + x] = x < 64
                ? MixJade(At(x + StarTextureWidth), At(x), SmoothStep(0, 64, x)) : At(x);
        }
        _starGold = texture;
        _starPixels = pixels.ToArray();
    }

    private Rgba32 StarMaterialSample(double u, double v)
    {
        u = (u % StarTextureWidth + StarTextureWidth) % StarTextureWidth;
        var period = 2 * (StarTextureHeight - 1);
        v = (v % period + period) % period;
        if (v > StarTextureHeight - 1) v = period - v;
        var x = (int)u; var y = (int)v;
        var nx = (x + 1) % StarTextureWidth; var ny = Math.Min(y + 1, StarTextureHeight - 1);
        return MixJade(MixJade(_starGold![y * StarTextureWidth + x], _starGold[y * StarTextureWidth + nx], u - x),
            MixJade(_starGold[ny * StarTextureWidth + x], _starGold[ny * StarTextureWidth + nx], u - x), v - y);
    }

    private static Rgba32 StarArtSample(RasterImage art, double angle, double radius)
    {
        var p = StarPoint(angle, radius);
        var x = Math.Clamp((int)p.X, 0, art.Width - 2); var y = Math.Clamp((int)p.Y, 0, art.Height - 2);
        return MixJade(MixJade(art[x, y], art[x + 1, y], p.X - x),
            MixJade(art[x, y + 1], art[x + 1, y + 1], p.X - x), p.Y - y);
    }

    private static PointF StarPoint(double angle, double radius) =>
        new((float)(240 + Math.Cos(angle) * radius), (float)(158 + Math.Sin(angle) * radius / 1.04));

    private static void StarComet(FrameCanvas c, double angle, double radius, Color color, float size)
    {
        // Direction follows the corresponding orbit. Sample arcs rather than straight chords.
        var direction = radius < 110 ? -1 : 1;
        for (var i = 0; i < 32; i++)
        {
            var a = angle - direction * i * .018;
            var opacity = (float)Math.Pow(1 - i / 32d, 2);
            DrawLine(c, StarPoint(a, radius), StarPoint(a - direction * .019, radius),
                color.WithAlpha(opacity * .65f), size * 1.3f);
        }
        StarSpark(c, StarPoint(angle, radius), size, .95f, color);
    }

    private static void StarSpark(FrameCanvas c, PointF p, float size, float opacity, Color color)
    {
        if (opacity <= .01f) return;
        c.Fill(color.WithAlpha(opacity * .1f), new Oval(p, size * 4));
        c.Fill(color.WithAlpha(opacity * .3f), new Oval(p, size * 2.2f));
        c.Fill(color.WithAlpha(opacity), new Oval(p, size * .65f));
        if (size < 1.2f) return;
        DrawLine(c, new PointF(p.X - size * 2.8f, p.Y), new PointF(p.X + size * 2.8f, p.Y), color.WithAlpha(opacity * .6f), .65f);
        DrawLine(c, new PointF(p.X, p.Y - size * 2.8f), new PointF(p.X, p.Y + size * 2.8f), color.WithAlpha(opacity * .6f), .65f);
    }
}
