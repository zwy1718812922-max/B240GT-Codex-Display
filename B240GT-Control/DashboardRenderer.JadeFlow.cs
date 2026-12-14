namespace B240GTControl;

internal sealed partial class DashboardRenderer
{
    private readonly RasterImage _jadeFlow = new(420, 24);
    private Rgba32[]? _jadeFlowTexture;
    private const int FlowTextureWidth = 340, FlowTextureHeight = 17;

    // Advect the entire green/gold material through a smooth two-dimensional flow field.
    // The moving, curved meniscus fades into the empty bed rather than cutting the art vertically.
    private void DrawJadeFlow(FrameCanvas context, double ratio, double seconds)
    {
        var end = (float)(419 * Math.Clamp(ratio, 0, 1));
        if (end <= 3) return;
        var time = double.IsFinite(seconds) ? Math.Max(0, seconds) : 0;
        EnsureJadeFlowTexture();
        var fadeWidth = Math.Min(12, Math.Max(.8, (end - 3) * .4));
        var capRadius = Math.Min(9, Math.Max(.5, (end - 3) / 2));
        _jadeFlow.ProcessPixelRows(rows =>
        {
            for (var y = 0; y < rows.Height; y++) rows.GetRowSpan(y).Clear();
            for (var y = 2; y <= 21; y++)
            {
                var row = rows.GetRowSpan(y);
                var dy = y - 11.5;
                var yn = Math.Clamp(dy / 9.5, -1, 1);
                var curve = capRadius * (1 - Math.Sqrt(Math.Max(0, 1 - yn * yn)));
                var ripple = (1 - Math.Abs(yn)) * (.8 + .8 * Math.Sin(y * .48 - time * .9));
                var front = end - curve - ripple;
                for (var x = 3; x < Math.Min(417, end); x++)
                {
                    var edgeX = x < 12 ? x - 12 : x > 407 ? x - 407 : 0;
                    var wall = SmoothStep(0, .85, 9.5 - Math.Sqrt(edgeX * edgeX + dy * dy));
                    var liquid = ratio >= .999 ? 1 : SmoothStep(0, fadeWidth, front - x);
                    var alpha = (byte)Math.Round(255 * wall * liquid);
                    if (alpha == 0) continue;
                    // Keep differential displacement bounded: multiplying row-dependent speeds
                    // by elapsed time eventually shears the material into thin horizontal noise.
                    var stream = x - (time * 14 % FlowTextureWidth)
                        - 4 * Math.Cos(yn * Math.PI) * Math.Sin(time * .5);
                    var u = stream + 15 * Math.Sin(x * .033 + y * .15 - time * .55)
                        + 7 * Math.Sin(x * .071 - y * .22 + time * .38);
                    var v = (y - 2) * .75 + 2.8 * Math.Sin(x * .027 - time * .65)
                        + 1.6 * Math.Sin(x * .068 + time * .48);
                    var color = SampleJadeFlow(u, v);
                    row[x] = color.WithOpacity(alpha);
                }
            }
        });
        context.DrawImage(_jadeFlow, new System.Drawing.Point(30, 231), 1f);
    }

    private void EnsureJadeFlowTexture()
    {
        if (_jadeFlowTexture is not null) return;
        var source = WeeklyArt("azure-active.png");
        var pixels = new Rgba32[FlowTextureWidth * FlowTextureHeight];
        const int overlap = 60;
        for (var y = 0; y < FlowTextureHeight; y++)
            for (var x = 0; x < FlowTextureWidth; x++)
            {
                var front = source[38 + x, 234 + y];
                // Crossfade the overlap once, so wrapping flow has no visible texture seam.
                pixels[y * FlowTextureWidth + x] = x < overlap
                    ? MixJade(source[38 + x + FlowTextureWidth, 234 + y], front, SmoothStep(0, overlap, x))
                    : front;
            }
        _jadeFlowTexture = pixels;
    }

    private Rgba32 SampleJadeFlow(double u, double v)
    {
        u = (u % FlowTextureWidth + FlowTextureWidth) % FlowTextureWidth;
        var period = 2 * (FlowTextureHeight - 1);
        v = (v % period + period) % period;
        if (v > FlowTextureHeight - 1) v = period - v;
        var x = (int)u; var y = (int)v;
        var nextX = (x + 1) % FlowTextureWidth; var nextY = Math.Min(y + 1, FlowTextureHeight - 1);
        var pixels = _jadeFlowTexture!;
        return MixJade(MixJade(pixels[y * FlowTextureWidth + x], pixels[y * FlowTextureWidth + nextX], u - x),
            MixJade(pixels[nextY * FlowTextureWidth + x], pixels[nextY * FlowTextureWidth + nextX], u - x), v - y);
    }

    private static Rgba32 MixJade(Rgba32 a, Rgba32 b, double t) => new(
        (byte)Math.Round(a.R + (b.R - a.R) * t), (byte)Math.Round(a.G + (b.G - a.G) * t),
        (byte)Math.Round(a.B + (b.B - a.B) * t), 255);

    private static double SmoothStep(double low, double high, double value)
    {
        var t = Math.Clamp((value - low) / (high - low), 0, 1);
        return t * t * (3 - 2 * t);
    }
}
