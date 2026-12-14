using System.Numerics;
using SixLabors.Fonts;
using SkiaSharp;
using Font = SixLabors.Fonts.Font;

namespace B240GTControl;

internal readonly record struct Ink(SKColor Value)
{
    public static Ink Black => new(SKColors.Black);
    public static Ink White => new(SKColors.White);
    public static Ink Cyan => new(SKColors.Cyan);
    public static Ink Transparent => new(SKColors.Transparent);
    public byte A => Value.Alpha;
    public Ink WithAlpha(float alpha) => new(Value.WithAlpha((byte)Math.Round(255 * Math.Clamp(alpha, 0, 1))));
    public static Ink FromRgba(byte r, byte g, byte b, byte a) => new(new SKColor(r, g, b, a));
    public static Ink ParseHex(string hex)
    {
        // Theme colors use RRGGBBAA, whereas SKColor.Parse uses AARRGGBB.
        var value = hex.TrimStart('#');
        return new(SKColor.Parse(value.Length == 8 ? value[6..] + value[..6] : value));
    }
}

internal readonly record struct ColorStop(float At, Ink Color);
internal readonly record struct Oval(float X, float Y, float RadiusX, float RadiusY)
{
    public Oval(float x, float y, float radius) : this(x, y, radius, radius) { }
    public Oval(PointF center, float radius) : this(center.X, center.Y, radius, radius) { }
}

internal sealed class FrameCanvas(SKBitmap bitmap) : IDisposable
{
    private readonly SKCanvas _canvas = new(bitmap);
    private readonly SKPaint _paint = new() { IsAntialias = true };
    private SKPaint Brush(Ink color, float width = 0)
    {
        _paint.Color = color.Value;
        _paint.Style = width > 0 ? SKPaintStyle.Stroke : SKPaintStyle.Fill;
        _paint.StrokeWidth = width;
        return _paint;
    }

    public void Clear(Ink color) => _canvas.Clear(color.Value);
    public void Fill(Ink color) => _canvas.DrawColor(color.Value);
    public void Fill(Ink color, RectangleF r) => _canvas.DrawRect(r.X, r.Y, r.Width, r.Height, Brush(color));
    public void Draw(Ink color, float width, RectangleF r) => _canvas.DrawRect(r.X, r.Y, r.Width, r.Height, Brush(color, width));
    public void Fill(Ink color, Oval oval) => _canvas.DrawOval(oval.X, oval.Y, oval.RadiusX, oval.RadiusY, Brush(color));
    public void Draw(Ink color, float width, Oval oval) => _canvas.DrawOval(oval.X, oval.Y, oval.RadiusX, oval.RadiusY, Brush(color, width));
    public void Line(PointF from, PointF to, Ink color, float width) =>
        _canvas.DrawLine(from.X, from.Y, to.X, to.Y, Brush(color, width));
    public void RoundedPanel(float x, float y, float w, float h, float radius, Ink fill, Ink border)
    {
        var bounds = SKRect.Create(x, y, w, h);
        _canvas.DrawRoundRect(bounds, radius, radius, Brush(fill));
        if (border.A != 0) _canvas.DrawRoundRect(bounds, radius, radius, Brush(border, 1));
    }
    public void Arc(PointF center, float radius, double start, double sweep, Ink color, float width)
    {
        if (radius <= 0 || Math.Abs(sweep) < .001) return;
        var bounds = SKRect.Create(center.X - radius, center.Y - radius, radius * 2, radius * 2);
        _canvas.DrawArc(bounds, (float)start, (float)sweep, false, Brush(color, width));
    }
    public void DrawImage(RasterImage image, float opacity) => DrawImage(image, Point.Empty, opacity);
    public void DrawImage(RasterImage image, Point at, float opacity) =>
        _canvas.DrawBitmap(image.Bitmap, at.X, at.Y, SKSamplingOptions.Default, opacity >= 1 ? null : Brush(Ink.White.WithAlpha(opacity)));
    public void DrawText(string text, Font font, Ink color, PointF origin)
    {
        using var outline = GlyphOutline.Make(text, font, origin);
        _canvas.DrawPath(outline, Brush(color));
    }

    public void DrawGradientText(string text, Font font, PointF origin, float top, float bottom, ColorStop[] stops)
    {
        using var outline = GlyphOutline.Make(text, font, origin);
        using var gradient = SKShader.CreateLinearGradient(new SKPoint(0, top), new SKPoint(0, bottom),
            stops.Select(s => s.Color.Value).ToArray(), stops.Select(s => s.At).ToArray(), SKShaderTileMode.Clamp);
        var paint = Brush(Ink.White);
        paint.Shader = gradient;
        try { _canvas.DrawPath(outline, paint); }
        finally { paint.Shader = null; }
    }

    public void Dispose() { _paint.Dispose(); _canvas.Dispose(); }

    // Render the outlines with the very same font engine and origin used for layout.
    private sealed class GlyphOutline : IGlyphRenderer
    {
        private readonly SKPathBuilder _path = new();
        public static SKPath Make(string text, Font font, PointF origin)
        {
            var glyphs = new GlyphOutline();
            try
            {
                SixLabors.Fonts.TextRenderer.RenderTextTo(glyphs, text,
                    new TextOptions(font) { Origin = new Vector2(origin.X, origin.Y) });
                return glyphs._path.Detach();
            }
            finally { glyphs._path.Dispose(); }
        }
        public void BeginText(in FontRectangle bounds) { }
        public void EndText() { }
        public bool BeginGlyph(in FontRectangle bounds, in GlyphRendererParameters parameters) => true;
        public void EndGlyph() { }
        public void BeginFigure() { }
        public void EndFigure() => _path.Close();
        public void LineTo(Vector2 p) => _path.LineTo(p.X, p.Y);
        public void MoveTo(Vector2 p) => _path.MoveTo(p.X, p.Y);
        public void QuadraticBezierTo(Vector2 a, Vector2 b) => _path.QuadTo(a.X, a.Y, b.X, b.Y);
        public void CubicBezierTo(Vector2 a, Vector2 b, Vector2 c) => _path.CubicTo(a.X, a.Y, b.X, b.Y, c.X, c.Y);
        public TextDecorations EnabledDecorations() => TextDecorations.None;
        public void SetDecoration(TextDecorations decoration, Vector2 start, Vector2 end, float thickness) { }
    }
}

