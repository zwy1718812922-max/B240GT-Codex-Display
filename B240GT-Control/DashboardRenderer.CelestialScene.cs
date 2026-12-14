namespace B240GTControl;

internal sealed partial class DashboardRenderer
{
    private readonly RasterImage _celestialScene = new(480, 480);
    private ScenePixel[]? _scenePixels;
    private readonly record struct ScenePixel(int X, int Y, double Radius, double Angle, double Ring);
    private readonly record struct SkyBody(double X, double Y, double Radius, double Speed, double Travel);
    private static readonly SkyBody[] SkyBodies =
    [
        new(421, 168, 12, .16, 5), new(82, 112, 6.5, -.22, 3),
        new(63, 197, 6, .2, 3), new(449, 59, 32, .035, 1.5)
    ];

    private void DrawCelestialScene(FrameCanvas c, RasterImage background, double seconds)
    {
        var time = double.IsFinite(seconds) ? Math.Max(0, seconds) : 0;
        if (_scenePixels is null)
        {
            var pixels = new List<ScenePixel>();
            for (var y = 0; y < 480; y++) for (var x = 0; x < 480; x++)
            {
                if (y >= 296 && y < 434) continue;
                var dx = x - 240d; var dy = (y - 158d) * 1.04;
                var r = Math.Sqrt(dx * dx + dy * dy);
                if (y < 296 && r < 110) continue;
                var ring = SmoothStep(110, 113, r) * (1 - SmoothStep(155, 164, r));
                ring *= 1 - SmoothStep(289, 296, y);
                pixels.Add(new ScenePixel(x, y, r, Math.Atan2(dy, dx), ring));
            }
            _scenePixels = pixels.ToArray();
        }
        var turn = time * .09 % StarTau;
        _celestialScene.ProcessPixelRows(rows =>
        {
            for (var y = 0; y < rows.Height; y++) rows.GetRowSpan(y).Clear();
            foreach (var p in _scenePixels)
            {
                var x = (double)p.X; var y = (double)p.Y;
                // Clouds and the planets painted into the rim travel with the same dial.
                if (p.Ring > 0)
                {
                    var color = SceneRingSample(background, p.Angle + turn, p.Radius, time);
                    color = color.WithOpacity((byte)Math.Round(255 * p.Ring));
                    rows.GetRowSpan(p.Y)[p.X] = color;
                    if (p.Ring >= .999) continue;
                }
                // Bounded, feathered inverse deformation moves the original painting once:
                // it does not paste a second cloud/planet over a stationary duplicate.
                var dx = 0d; var dy = 0d; var influence = 0d;
                if (p.Radius > 158 || y > 434)
                {
                    var cloud = Math.Max(SkyOval(x, y, 22, 55, 56, 37),
                        Math.Max(SkyOval(x, y, 32, 208, 67, 40), SkyOval(x, y, 441, 205, 65, 35)));
                    cloud = Math.Max(cloud, SkyOval(x, y, 277, 456, 112, 36) * SmoothStep(434, 449, y));
                    dx = cloud * (4 * Math.Sin(time * .23 + y * .016));
                    dy = cloud * (2 * Math.Sin(time * .31 + x * .014));
                    // Independent short-scale curls move the painted veins inside each cloud,
                    // while the slower displacement above carries the whole bank of clouds.
                    dx += cloud * 2.4 * Math.Sin(y * .12 - time * .8 + Math.Sin(x * .06 + time * .3));
                    dy += cloud * 1.8 * Math.Sin(x * .1 + time * .65 + Math.Sin(y * .05 - time * .4));
                    influence = cloud;
                    foreach (var body in SkyBodies)
                    {
                        var tx = body.Travel * Math.Sin(time * .19 + body.X);
                        var ty = body.Travel * .5 * Math.Sin(time * .25 + body.Y);
                        var bx = x - body.X - tx; var by = y - body.Y - ty;
                        var distance = Math.Sqrt(bx * bx + by * by);
                        var weight = 1 - SmoothStep(body.Radius, body.Radius + 9, distance);
                        // The distant moon stays behind the painted mountain ridge.
                        if (body.Radius > 20) weight *= 1 - SmoothStep(60, 83, y);
                        if (weight <= 0) continue;
                        var spin = body.Radius > 20 ? 0 : time * body.Speed % StarTau;
                        var angle = Math.Atan2(by, bx) + spin;
                        // Spin the sphere's surface, not the orbit lines and landscape around it.
                        var core = 1 - SmoothStep(body.Radius * .7, body.Radius, distance);
                        var sx = x - tx + (distance * Math.Cos(angle) - bx) * core;
                        var sy = y - ty + (distance * Math.Sin(angle) - by) * core;
                        dx = dx * (1 - weight) + (sx - x) * weight;
                        dy = dy * (1 - weight) + (sy - y) * weight;
                        influence = Math.Max(influence, weight);
                    }
                }
                if (influence <= 0) continue;
                var sky = SkySample(background, x + dx, y + dy);
                if (p.Ring > 0)
                {
                    // The output buffer is premultiplied. Blend the unmasked
                    // sample here so the feathered edge is not attenuated twice.
                    var ring = SceneRingSample(background, p.Angle + turn, p.Radius, time);
                    sky = MixJade(sky, ring, p.Ring);
                }

                rows.GetRowSpan(p.Y)[p.X] = sky;
            }
        });
        _celestialScene.Draw(layer =>
        {
            var stars = new[] { new System.Drawing.PointF(342, 17), new(65, 57), new(26, 81), new(395, 243), new(363, 401) };
            for (var i = 0; i < stars.Length; i++)
                StarSpark(layer, stars[i], 1.1f, (float)(.2 + .5 * Math.Pow(.5 + .5 * Math.Sin(time * 1.2 + i * 2), 2)),
                    Ink.ParseHex("FFE9A9"));
        });
        c.DrawImage(_celestialScene, 1f);
    }

    private static Rgba32 SceneRingSample(RasterImage image, double angle, double radius, double time)
    {
        var a = (angle % StarTau + StarTau) % StarTau;
        var cloud = Math.Max(SmoothStep(.3, .65, a) * (1 - SmoothStep(2.3, 2.65, a)),
            SmoothStep(4.9, 5.2, a) * (1 - SmoothStep(5.8, 6.0, a)));
        cloud *= SmoothStep(114, 122, radius) * (1 - SmoothStep(151, 160, radius));
        radius += cloud * 1.8 * Math.Sin(a * 13 - time * .85 + Math.Sin(radius * .17 + time * .3));
        angle += cloud * .018 * Math.Sin(radius * .28 + a * 5 + time * .7);
        var sine = Math.Sin(angle);
        if (sine > 0)
        {
            // Compress the lower rim into its painted bounds instead of sampling the table
            // or stretching a clamped row into a moving gold streak.
            var limit = Math.Min(164, 134 * 1.04 / sine);
            if (radius > 110) radius = 110 + (radius - 110) * (limit - 110) / 54;
        }
        var p = StarPoint(angle, radius);
        return SkySample(image, p.X, p.Y);
    }

    private static double SkyOval(double x, double y, double cx, double cy, double rx, double ry) =>
        1 - SmoothStep(.35, 1, Math.Sqrt(Math.Pow((x - cx) / rx, 2) + Math.Pow((y - cy) / ry, 2)));

    private static Rgba32 SkySample(RasterImage image, double x, double y)
    {
        x = Math.Clamp(x, 0, image.Width - 1.001); y = Math.Clamp(y, 0, image.Height - 1.001);
        var ix = (int)x; var iy = (int)y;
        return MixJade(MixJade(image[ix, iy], image[ix + 1, iy], x - ix),
            MixJade(image[ix, iy + 1], image[ix + 1, iy + 1], x - ix), y - iy);
    }
}
