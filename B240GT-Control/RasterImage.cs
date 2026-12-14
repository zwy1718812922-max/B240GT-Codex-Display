using SkiaSharp;
using System.Runtime.InteropServices;

namespace B240GTControl;

[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal readonly record struct Rgba32(byte R, byte G, byte B, byte A = 255)
{
    // Skia surfaces store premultiplied RGBA. Art samples are opaque until masked.
    public Rgba32 WithOpacity(byte a) =>
        new((byte)((R * a + 127) / 255), (byte)((G * a + 127) / 255), (byte)((B * a + 127) / 255), a);
}

internal sealed class RasterImage : IDisposable
{
    private readonly Rgba32[] _pixels;
    internal SKBitmap Bitmap { get; }
    public int Width { get; }
    public int Height { get; }
    public Rgba32 this[int x, int y] => _pixels[y * Width + x];
    public Span<Rgba32> GetRowSpan(int y) => _pixels.AsSpan(y * Width, Width);

    public RasterImage(int width, int height)
    {
        if (width < 1 || height < 1 || (long)width * height > 64 * 1024 * 1024)
            throw new InvalidDataException("图片尺寸无效或过大。");
        Width = width;
        Height = height;
        _pixels = GC.AllocateArray<Rgba32>(checked(width * height), pinned: true);
        Bitmap = new SKBitmap();
        var info = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
        // Keep the array alive until Skia releases the last reference to the backing store.
        if (!Bitmap.InstallPixels(info, Marshal.UnsafeAddrOfPinnedArrayElement(_pixels, 0), width * 4,
                static (_, owner) => GC.KeepAlive(owner), _pixels))
        {
            Bitmap.Dispose();
            throw new InvalidOperationException("无法创建渲染画布。");
        }
    }

    public static RasterImage Load(string path)
    {
        using var source = File.OpenRead(path);
        return Decode(source);
    }

    public static RasterImage Load(byte[] encoded)
    {
        using var source = new MemoryStream(encoded, writable: false);
        return Decode(source);
    }

    private static RasterImage Decode(Stream source)
    {
        using var codec = SKCodec.Create(source) ?? throw new InvalidDataException("无法识别图片。");
        var result = new RasterImage(codec.Info.Width, codec.Info.Height);
        try
        {
            if (codec.GetPixels(result.Bitmap.Info, result.Bitmap.GetPixels()) != SKCodecResult.Success)
                throw new InvalidDataException("图片解码失败。");
            result.Bitmap.NotifyPixelsChanged();
            return result;
        }
        catch { result.Dispose(); throw; }
    }

    public void ProcessPixelRows(Action<RasterImage> modify)
    {
        modify(this);
        Bitmap.NotifyPixelsChanged();
    }

    public void Draw(Action<FrameCanvas> draw)
    {
        using var canvas = new FrameCanvas(Bitmap);
        draw(canvas);
    }

    public RasterImage Clone()
    {
        var copy = new RasterImage(Width, Height);
        _pixels.CopyTo(copy._pixels, 0);
        return copy;
    }

    public RasterImage Resize(int width, int height, string fit = "stretch", Rectangle? crop = null)
    {
        var area = crop ?? new Rectangle(0, 0, Width, Height);
        var source = SKRect.Create(area.X, area.Y, area.Width, area.Height);
        var target = SKRect.Create(width, height);
        if (fit != "stretch")
        {
            var sx = width / source.Width;
            var sy = height / source.Height;
            var scale = fit == "cover" ? Math.Max(sx, sy) : Math.Min(sx, sy);
            var w = source.Width * scale;
            var h = source.Height * scale;
            target = SKRect.Create((width - w) / 2, (height - h) / 2, w, h);
        }
        var result = new RasterImage(width, height);
        try
        {
            using var canvas = new SKCanvas(result.Bitmap);
            // Filter the high-resolution dial artwork before sampling it. A single
            // cubic sample aliases fine engraved details during rapid rotation.
            var sampling = source.Width > target.Width || source.Height > target.Height
                ? new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear)
                : new SKSamplingOptions(SKCubicResampler.Mitchell);
            canvas.DrawBitmap(Bitmap, source, target, sampling, null);
            return result;
        }
        catch { result.Dispose(); throw; }
    }

    public void SaveAsPng(Stream stream)
    {
        using var encoded = Bitmap.Encode(SKEncodedImageFormat.Png, 100);
        encoded.SaveTo(stream);
    }

    public void SaveAsPng(string path)
    {
        using var stream = File.Create(path);
        SaveAsPng(stream);
    }

    public void Dispose() => Bitmap.Dispose();
}

