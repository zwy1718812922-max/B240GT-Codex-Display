namespace B240GTControl;

internal static class FrameEncoder
{
    private const int Width = 480;
    private const int Height = 480;
    public const int FrameByteCount = Width * Height * 2;

    public static byte[] FromImage(string path)
    {
        using var source = RasterImage.Load(path);
        using var image = source.Resize(Width, Height, "cover");
        return ToBgr565(image);
    }

    public static byte[] CreateTestPattern()
    {
        using var image = new RasterImage(Width, Height);
        image.ProcessPixelRows(rows =>
        {
            for (var y = 0; y < Height; y++)
            {
                var row = rows.GetRowSpan(y);
                for (var x = 0; x < Width; x++)
                {
                    var red = (byte)(x * 255 / (Width - 1));
                    var green = (byte)(y * 255 / (Height - 1));
                    var blue = (byte)(255 - red / 2 - green / 2);
                    if (x < 12 || y < 12 || x >= Width - 12 || y >= Height - 12)
                        row[x] = new Rgba32(255, 255, 255);
                    else
                        row[x] = new Rgba32(red, green, blue);
                }
            }
        });
        return ToBgr565(image);
    }

    public static byte[] CreateAnimatedTestPattern(int frameNumber)
    {
        var output = new byte[Width * Height * 2];
        var stripe = frameNumber * 13 % Width;
        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                var red = (byte)((x + frameNumber * 3) % 256);
                var green = (byte)((y + frameNumber * 2) % 256);
                var blue = (byte)(255 - (x + y) * 255 / (Width + Height - 2));
                var inStripe = Math.Abs(x - stripe) < 8;
                if (inStripe)
                    red = green = blue = 255;
                WriteBgr565(output, y * Width + x, red, green, blue);
            }
        }
        return output;
    }

    public static byte[] ToBgr565(RasterImage image)
    {
        var result = new byte[FrameByteCount];
        ToBgr565(image, result);
        return result;
    }

    public static void ToBgr565(RasterImage image, byte[] result)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(result);
        if (image.Width != Width || image.Height != Height)
            throw new ArgumentException($"Image must be {Width} × {Height} pixels.", nameof(image));
        if (result.Length != FrameByteCount)
            throw new ArgumentException($"Frame buffer must contain {FrameByteCount} bytes.", nameof(result));

        image.ProcessPixelRows(rows =>
        {
            for (var y = 0; y < Height; y++)
            {
                var row = rows.GetRowSpan(y);
                for (var x = 0; x < Width; x++)
                {
                    var pixel = row[x];
                    WriteBgr565(result, y * Width + x, pixel.R, pixel.G, pixel.B);
                }
            }
        });
    }

    private static void WriteBgr565(byte[] target, int pixelIndex, byte red, byte green, byte blue)
    {
        // The B240-GT panel interprets the high five bits as blue and the low
        // five bits as red. Writing standard RGB565 swaps red and blue on-screen.
        var value = (ushort)(
            ((blue >> 3) << 11) |
            ((green >> 2) << 5) |
            (red >> 3));
        var offset = pixelIndex * 2;
        target[offset] = (byte)value;
        target[offset + 1] = (byte)(value >> 8);
    }
}
