using System.Text.Json;

namespace B240GTControl;

internal sealed record ColorCalibration(
    int Red = 100, int Green = 100, int Blue = 100,
    int Brightness = 0, int Contrast = 100, int Saturation = 100, int Gamma = 100)
{
    public static ColorCalibration Default { get; } = new();
    public ColorCalibration Normalize() => new(
        Math.Clamp(Red, 0, 200), Math.Clamp(Green, 0, 200), Math.Clamp(Blue, 0, 200),
        Math.Clamp(Brightness, -50, 50), Math.Clamp(Contrast, 50, 150),
        Math.Clamp(Saturation, 0, 200), Math.Clamp(Gamma, 50, 250));
}

internal sealed record ColorOutputOptions(ColorCalibration Calibration, bool TestPattern = false);

// Shared by software preview and USB output, after theme/pet composition and before BGR565 encoding.
internal sealed class ColorCalibrationProcessor
{
    private ColorCalibration? _cached;
    private readonly byte[][] _channels = [new byte[256], new byte[256], new byte[256]];

    public void Apply(RasterImage image, ColorCalibration calibration)
    {
        var settings = calibration.Normalize();
        if (settings == ColorCalibration.Default) return; // Identity must preserve every source byte.
        if (_cached != settings)
        {
            var gains = new[] { settings.Red, settings.Green, settings.Blue };
            for (var channel = 0; channel < 3; channel++)
                for (var value = 0; value < 256; value++)
                {
                    var adjusted = ((value / 255d - .5) * settings.Contrast / 100d + .5 + settings.Brightness / 100d) * gains[channel] / 100d;
                    _channels[channel][value] = (byte)Math.Round(255 * Math.Pow(Math.Clamp(adjusted, 0, 1), 100d / settings.Gamma));
                }
            _cached = settings;
        }
        var saturation = settings.Saturation / 100d;
        image.ProcessPixelRows(rows =>
        {
            for (var y = 0; y < rows.Height; y++)
            {
                var row = rows.GetRowSpan(y);
                for (var x = 0; x < row.Length; x++)
                {
                    var pixel = row[x];
                    if (settings.Saturation != 100)
                    {
                        var gray = pixel.R * .2126 + pixel.G * .7152 + pixel.B * .0722;
                        pixel = new Rgba32(Saturate(pixel.R, gray, saturation), Saturate(pixel.G, gray, saturation), Saturate(pixel.B, gray, saturation));
                    }
                    row[x] = new Rgba32(_channels[0][pixel.R], _channels[1][pixel.G], _channels[2][pixel.B]);
                }
            }
        });
    }

    private static byte Saturate(byte value, double gray, double saturation) =>
        (byte)Math.Clamp((int)Math.Round(gray + (value - gray) * saturation), 0, 255);

    public static void DrawTestPattern(RasterImage image)
    {
        Rgba32[] colors = [new(255, 255, 255), new(255, 0, 0), new(0, 255, 0), new(0, 0, 255), new(0, 255, 255), new(255, 0, 255), new(255, 255, 0), new(0, 0, 0)];
        byte[] nearBlack = [0, 4, 8, 12, 16, 24, 32, 48];
        byte[] nearWhite = [208, 224, 232, 239, 243, 247, 251, 255];
        image.ProcessPixelRows(rows =>
        {
            for (var y = 0; y < rows.Height; y++)
            {
                var row = rows.GetRowSpan(y);
                for (var x = 0; x < row.Length; x++)
                {
                    var column = Math.Min(7, x * 8 / row.Length);
                    var band = y * 5 / rows.Height;
                    var gray = band switch { 1 => (byte)(x * 255 / (row.Length - 1)), 2 => (byte)(column * 255 / 7), 3 => nearBlack[column], _ => nearWhite[column] };
                    row[x] = band == 0 ? colors[column] : new Rgba32(gray, gray, gray);
                }
            }
        });
    }
}

// Short-lived, separate preview lease: crashes never persist an unsaved correction or test pattern.
internal sealed class ColorCalibrationPreviewStore(string? path = null)
{
    private sealed record Preview(string Owner, DateTimeOffset ExpiresAt, ColorOutputOptions Output);
    private readonly string _path = path ?? Path.Combine(AppPaths.DataFolder, "color-calibration-preview.json");
    private long _writeTicks = -1, _length = -1;
    private Preview? _cached;
    public void Publish(string owner, ColorOutputOptions output, DateTimeOffset now)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temporary = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(new Preview(owner, now.AddSeconds(3), output with { Calibration = output.Calibration.Normalize() })));
            File.Move(temporary, _path, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    public ColorOutputOptions Resolve(ColorCalibration? saved, DateTimeOffset now)
    {
        var preview = Read();
        return preview is { Output.Calibration: not null } && preview.ExpiresAt > now && preview.ExpiresAt <= now.AddSeconds(5)
            ? preview.Output with { Calibration = preview.Output.Calibration.Normalize() }
            : new ColorOutputOptions((saved ?? ColorCalibration.Default).Normalize());
    }

    public void Clear(string owner)
    {
        if (Read()?.Owner == owner) File.Delete(_path);
        _cached = null;
        _writeTicks = _length = -1;
    }

    private Preview? Read()
    {
        try
        {
            var info = new FileInfo(_path);
            if (!info.Exists) return _cached = null;
            if (_writeTicks == info.LastWriteTimeUtc.Ticks && _length == info.Length) return _cached;
            var preview = JsonSerializer.Deserialize<Preview>(File.ReadAllText(_path));
            _writeTicks = info.LastWriteTimeUtc.Ticks; _length = info.Length;
            return _cached = preview;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        { return null; }
    }
}
