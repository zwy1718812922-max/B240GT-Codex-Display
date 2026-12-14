using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows;

internal static class GifPreview
{
    public static void Write(string path, int count, ushort delay, Func<int, byte[]> renderPng,
        string? detailPath = null, System.Drawing.Rectangle crop = default, int scale = 1)
    {
        var full = new GifBitmapEncoder();
        var detail = detailPath is null ? null : new GifBitmapEncoder();
        for (var i = 0; i < count; i++)
        {
            using var stream = new MemoryStream(renderPng(i), writable: false);
            var image = new PngBitmapDecoder(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
            full.Frames.Add(image);
            if (detail is null) continue;
            BitmapSource part = new CroppedBitmap(image, new Int32Rect(crop.X, crop.Y, crop.Width, crop.Height));
            if (scale != 1) part = new TransformedBitmap(part, new ScaleTransform(scale, scale));
            detail.Frames.Add(BitmapFrame.Create(part));
        }
        SaveLooping(full, path, delay);
        if (detail is not null) SaveLooping(detail, detailPath!, delay);
    }

    private static int PaletteSize(byte packed) => (packed & 0x80) != 0 ? 3 * (2 << (packed & 7)) : 0;

    private static void SaveLooping(GifBitmapEncoder encoder, string path, ushort delay)
    {
        using var encoded = new MemoryStream();
        encoder.Save(encoded);
        var gif = encoded.GetBuffer().AsSpan(0, checked((int)encoded.Length));
        // WPF drops animation metadata. Walk complete blocks, never compressed pixels,
        // to write an infinite loop plus one delay (in hundredths) for every frame.
        var start = 13 + PaletteSize(gif[10]);
        using var file = File.Create(path);
        file.Write("GIF89a"u8);
        file.Write(gif[6..start]);
        file.Write([0x21, 0xFF, 0x0B]);
        file.Write("NETSCAPE2.0"u8);
        file.Write([0x03, 0x01, 0x00, 0x00, 0x00]);
        var hasDelay = false;
        while (gif[start] != 0x3B)
        {
            int next;
            if (gif[start] == 0x21)
            {
                if (gif[start + 1] == 0xF9)
                {
                    System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(gif[(start + 4)..], delay);
                    hasDelay = true;
                }
                next = start + 2;
            }
            else if (gif[start] == 0x2C)
            {
                if (!hasDelay)
                    file.Write([0x21, 0xF9, 4, 0, (byte)delay, (byte)(delay >> 8), 0, 0]);
                hasDelay = false;
                next = start + 11 + PaletteSize(gif[start + 9]);
            }
            else throw new InvalidDataException("Unexpected GIF block from Windows encoder.");
            while (gif[next] != 0) next += gif[next] + 1;
            next++;
            file.Write(gif[start..next]);
            start = next;
        }
        file.WriteByte(0x3B);
    }
}
