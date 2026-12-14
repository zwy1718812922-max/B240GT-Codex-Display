using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace B240GTControl;

internal sealed class CustomThemeDocument
{
    public int SchemaVersion { get; set; } = 1;
    public string Name { get; set; } = "Imported Theme";
    public string Author { get; set; } = "Unknown";
    public string Description { get; set; } = "Custom 480×480 dashboard theme";
    public string Background { get; set; } = "#080B10";
    public List<CustomThemeElement> Elements { get; set; } = [];
    [JsonIgnore]
    public string? AssetRoot { get; set; }
}

internal sealed class CustomThemeElement
{
    public string Type { get; set; } = "text";
    public float X { get; set; }
    public float Y { get; set; }
    public float Width { get; set; }
    public float Height { get; set; }
    public float Radius { get; set; }
    public float StrokeWidth { get; set; } = 1;
    public float FontSize { get; set; } = 20;
    public string FontFamily { get; set; } = "ui";
    public string FontWeight { get; set; } = "regular";
    public string Color { get; set; } = "#FFFFFF";
    public string SecondaryColor { get; set; } = "#202733";
    public float Opacity { get; set; } = 1;
    public string Text { get; set; } = "";
    public string Value { get; set; } = "";
    public string Source { get; set; } = "";
    public string Fit { get; set; } = "cover";
    public string Align { get; set; } = "left";
    public float StartAngle { get; set; } = -90;
    public float SweepAngle { get; set; } = 360;
    public CustomThemeAnimation? Animation { get; set; }
}

internal sealed class CustomThemeAnimation
{
    public string Type { get; set; } = "pulse";
    public float Amplitude { get; set; } = 4;
    public float Speed { get; set; } = 1;
    public float Phase { get; set; }
}

internal sealed record InstalledCustomTheme(
    string FileName, string FullPath, CustomThemeDocument Document);

internal sealed class CustomThemeStore(string? themesFolder = null)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };
    private readonly object _loadCacheLock = new();
    private readonly Dictionary<string, CachedTheme> _loadCache =
        new(StringComparer.OrdinalIgnoreCase);

    private sealed record CachedTheme(
        long Length, long LastWriteTicks, CustomThemeDocument Document);

    public string ThemesFolder { get; } = themesFolder ?? AppPaths.ThemesFolder;

    // Share validation with explicit imports, without touching the user's installed library.
    public static ThemePreview OpenPreview(string sourcePath) => new(sourcePath);

    internal sealed class ThemePreview : IDisposable
    {
        private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("b240gt-theme-preview-");
        public CustomThemeDocument Document { get; }

        internal ThemePreview(string sourcePath)
        {
            try { Document = new CustomThemeStore(_folder.FullName).Import(sourcePath).Document; }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            try { _folder.Delete(recursive: true); }
            catch (DirectoryNotFoundException) { }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            { AppLog.Write(error, "remove temporary theme preview"); }
        }
    }

    public InstalledCustomTheme Import(string sourcePath)
    {
        var info = new FileInfo(sourcePath);
        if (!info.Exists)
            throw new FileNotFoundException("找不到主题文件。", sourcePath);
        if (string.Equals(info.Extension, ".b240gt-theme", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(info.Extension, ".zip", StringComparison.OrdinalIgnoreCase))
            return ImportPackage(info);
        if (!string.Equals(info.Extension, ".json", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("主题文件必须使用 .json 或 .b240gt-theme 扩展名。");
        if (info.Length > 512 * 1024)
            throw new InvalidDataException("主题文件不能超过 512 KB。");

        var json = File.ReadAllText(sourcePath, Encoding.UTF8);
        var document = DeserializeAndValidate(json);
        if (document.SchemaVersion >= 2 && document.Elements.Any(element =>
                element.Type.Equals("image", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("包含图片的 Schema 2 主题必须打包为 .b240gt-theme。");
        Directory.CreateDirectory(ThemesFolder);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)))[..8].ToLowerInvariant();
        var fileName = $"{SanitizeFileName(document.Name)}-{hash}.json";
        var destination = Path.Combine(ThemesFolder, fileName);
        File.WriteAllText(destination, JsonSerializer.Serialize(document, JsonOptions), new UTF8Encoding(false));
        InvalidateLoadCache(destination);
        return new InstalledCustomTheme(fileName, destination, document);
    }

    private InstalledCustomTheme ImportPackage(FileInfo info)
    {
        if (info.Length > 32 * 1024 * 1024)
            throw new InvalidDataException("主题包不能超过 32 MB。");
        using var archive = ZipFile.OpenRead(info.FullName);
        if (archive.Entries.Count is < 2 or > 64)
            throw new InvalidDataException("主题包必须包含 manifest.json 和资源，且最多 64 个文件。");
        var manifestEntry = archive.Entries.FirstOrDefault(entry =>
            string.Equals(NormalizeEntry(entry.FullName), "manifest.json", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException("主题包缺少 manifest.json。");
        if (manifestEntry.Length > 512 * 1024)
            throw new InvalidDataException("manifest.json 不能超过 512 KB。");

        long totalBytes = 0;
        foreach (var entry in archive.Entries)
        {
            var normalized = NormalizeEntry(entry.FullName);
            if (string.IsNullOrEmpty(normalized) || normalized.EndsWith('/'))
                continue;
            if (!IsSafeRelativePath(normalized))
                throw new InvalidDataException($"主题包路径无效：{entry.FullName}");
            totalBytes += entry.Length;
            if (totalBytes > 48 * 1024 * 1024)
                throw new InvalidDataException("主题包解压后不能超过 48 MB。");
            var extension = Path.GetExtension(normalized).ToLowerInvariant();
            if (!string.Equals(normalized, "manifest.json", StringComparison.OrdinalIgnoreCase) &&
                extension is not ".png" and not ".jpg" and not ".jpeg" and not ".webp")
                throw new InvalidDataException($"不支持的主题资源：{normalized}");
            if (entry.Length > 16 * 1024 * 1024)
                throw new InvalidDataException($"单个主题资源不能超过 16 MB：{normalized}");
        }

        string json;
        using (var reader = new StreamReader(manifestEntry.Open(), Encoding.UTF8, true))
            json = reader.ReadToEnd();
        var document = DeserializeAndValidate(json);
        if (document.SchemaVersion != 2)
            throw new InvalidDataException(".b240gt-theme 主题包必须使用 schemaVersion = 2。");

        Directory.CreateDirectory(ThemesFolder);
        var archiveHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(info.FullName)))
            [..8].ToLowerInvariant();
        var stem = $"{SanitizeFileName(document.Name)}-{archiveHash}";
        var fileName = stem + ".json";
        var destination = Path.Combine(ThemesFolder, fileName);
        var assetFolder = Path.Combine(ThemesFolder, stem + ".assets");
        var staging = assetFolder + ".staging-" + Guid.NewGuid().ToString("N");
        try
        {
            Directory.CreateDirectory(staging);
            foreach (var entry in archive.Entries)
            {
                var normalized = NormalizeEntry(entry.FullName);
                if (string.IsNullOrEmpty(normalized) || normalized.EndsWith('/') ||
                    string.Equals(normalized, "manifest.json", StringComparison.OrdinalIgnoreCase))
                    continue;
                var output = Path.GetFullPath(Path.Combine(staging,
                    normalized.Replace('/', Path.DirectorySeparatorChar)));
                var stagingRoot = Path.GetFullPath(staging) + Path.DirectorySeparatorChar;
                if (!output.StartsWith(stagingRoot, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("主题资源路径越界。");
                Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                entry.ExtractToFile(output, true);
                ValidateImage(output);
            }
            ValidateImageReferences(document, staging);
            if (Directory.Exists(assetFolder))
                Directory.Delete(assetFolder, true);
            Directory.Move(staging, assetFolder);
            File.WriteAllText(destination, JsonSerializer.Serialize(document, JsonOptions),
                new UTF8Encoding(false));
            document.AssetRoot = assetFolder;
            InvalidateLoadCache(destination);
            return new InstalledCustomTheme(fileName, destination, document);
        }
        catch
        {
            try { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
            catch { }
            throw;
        }
    }

    public IReadOnlyList<InstalledCustomTheme> ListInstalled()
    {
        if (!Directory.Exists(ThemesFolder))
            return [];
        var result = new List<InstalledCustomTheme>();
        foreach (var path in Directory.EnumerateFiles(ThemesFolder, "*.json").OrderBy(path => path))
        {
            try
            {
                var document = DeserializeAndValidate(File.ReadAllText(path, Encoding.UTF8));
                AttachAssetRoot(path, document);
                result.Add(new InstalledCustomTheme(Path.GetFileName(path), path, document));
            }
            catch
            {
                // Invalid files are ignored here; Import reports validation errors directly.
            }
        }
        return result;
    }

    public CustomThemeDocument? Load(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
            return null;
        var safeName = Path.GetFileName(fileName);
        var path = Path.Combine(ThemesFolder, safeName);
        if (!File.Exists(path))
            return null;
        try
        {
            var info = new FileInfo(path);
            lock (_loadCacheLock)
            {
                if (_loadCache.TryGetValue(path, out var cached) &&
                    cached.Length == info.Length &&
                    cached.LastWriteTicks == info.LastWriteTimeUtc.Ticks)
                {
                    return cached.Document;
                }
            }

            var document = DeserializeAndValidate(File.ReadAllText(path, Encoding.UTF8));
            AttachAssetRoot(path, document);
            lock (_loadCacheLock)
            {
                _loadCache[path] = new CachedTheme(
                    info.Length, info.LastWriteTimeUtc.Ticks, document);
            }
            return document;
        }
        catch { return null; }
    }

    public void Delete(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
            throw new ArgumentException("未选择可删除的导入主题。", nameof(fileName));
        var safeName = Path.GetFileName(fileName);
        if (!string.Equals(safeName, fileName, StringComparison.Ordinal))
            throw new InvalidDataException("主题文件名无效。");
        var folder = Path.GetFullPath(ThemesFolder);
        var path = Path.GetFullPath(Path.Combine(folder, safeName));
        if (!path.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("主题路径超出主题目录。");
        if (!File.Exists(path))
            throw new FileNotFoundException("主题文件已经不存在。", path);
        InvalidateLoadCache(path);
        File.Delete(path);
        var assets = Path.Combine(ThemesFolder,
            Path.GetFileNameWithoutExtension(safeName) + ".assets");
        if (Directory.Exists(assets))
            Directory.Delete(assets, true);
    }

    private void InvalidateLoadCache(string path)
    {
        lock (_loadCacheLock)
            _loadCache.Remove(path);
    }

    public static CustomThemeDocument DeserializeAndValidate(string json)
    {
        CustomThemeDocument document;
        try
        {
            document = JsonSerializer.Deserialize<CustomThemeDocument>(json, JsonOptions)
                ?? throw new InvalidDataException("主题内容为空。");
        }
        catch (JsonException error)
        {
            throw new InvalidDataException($"JSON 格式错误：{error.Message}", error);
        }

        if (document.SchemaVersion is not (1 or 2))
            throw new InvalidDataException("仅支持 schemaVersion = 1 或 2。");
        if (string.IsNullOrWhiteSpace(document.Name) || document.Name.Length > 48)
            throw new InvalidDataException("主题名称必须为 1–48 个字符。");
        if (document.Author is null || document.Author.Length > 80)
            throw new InvalidDataException("author 不能超过 80 个字符。");
        if (document.Description is null || document.Description.Length > 240)
            throw new InvalidDataException("description 不能超过 240 个字符。");
        if (!IsColor(document.Background))
            throw new InvalidDataException("background 必须是 #RRGGBB 或 #RRGGBBAA。");
        if (document.Elements is null || document.Elements.Count is < 1 or > 160)
            throw new InvalidDataException("elements 数量必须为 1–160。");

        var allowedTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "text", "rect", "line", "ellipse", "progress", "ring", "statusIcon" };
        if (document.SchemaVersion >= 2)
            allowedTypes.Add("image");
        var allowedFonts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "ui", "condensed", "mono" };
        var allowedAnimations = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "pulse", "driftX", "driftY" };
        var allowedAlignments = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "left", "center", "right" };
        var allowedWeights = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "regular", "bold" };

        for (var index = 0; index < document.Elements.Count; index++)
        {
            var element = document.Elements[index];
            var prefix = $"elements[{index}]";
            if (element is null)
                throw new InvalidDataException($"{prefix} 不能为空。");
            if (!AreFinite(element.X, element.Y, element.Width, element.Height,
                    element.Radius, element.StrokeWidth, element.FontSize, element.Opacity,
                    element.StartAngle, element.SweepAngle))
                throw new InvalidDataException($"{prefix} 包含非有限数值。");
            if (!allowedTypes.Contains(element.Type))
                throw new InvalidDataException($"{prefix}.type 不受支持。");
            if (element.X is < -480 or > 960 || element.Y is < -480 or > 960 ||
                element.Width is < 0 or > 960 || element.Height is < 0 or > 960 ||
                element.Radius is < 0 or > 480)
                throw new InvalidDataException($"{prefix} 的坐标或尺寸超出安全范围。");
            if (!IsColor(element.Color) || !IsColor(element.SecondaryColor))
                throw new InvalidDataException($"{prefix} 包含无效颜色。");
            if (element.Opacity is < 0 or > 1 || element.StrokeWidth is < 0 or > 64 ||
                element.FontSize is < 6 or > 180)
                throw new InvalidDataException($"{prefix} 的透明度、线宽或字体大小无效。");
            if (!allowedFonts.Contains(element.FontFamily))
                throw new InvalidDataException($"{prefix}.fontFamily 仅支持 ui、condensed、mono。");
            if (!allowedWeights.Contains(element.FontWeight))
                throw new InvalidDataException($"{prefix}.fontWeight 仅支持 regular、bold。");
            if (!allowedAlignments.Contains(element.Align))
                throw new InvalidDataException($"{prefix}.align 仅支持 left、center、right。");
            if (element.Text is null || element.Text.Length > 1024 ||
                element.Value is null || element.Value.Length > 80 ||
                element.Source is null || element.Source.Length > 240)
                throw new InvalidDataException($"{prefix} 的 text 或 value 过长/为空值。");
            if (element.Type.Equals("image", StringComparison.OrdinalIgnoreCase))
            {
                if (document.SchemaVersion < 2 || !IsSafeRelativePath(element.Source) ||
                    string.IsNullOrWhiteSpace(element.Source))
                    throw new InvalidDataException($"{prefix}.source 必须是主题包内的安全相对路径。");
                element.Fit = element.Fit?.ToLowerInvariant() ?? "";
                if (element.Fit is not ("cover" or "contain" or "stretch"))
                    throw new InvalidDataException($"{prefix}.fit 仅支持 cover、contain、stretch。");
                if (element.Width <= 0 || element.Height <= 0)
                    throw new InvalidDataException($"{prefix} 图片尺寸必须大于 0。");
            }
            if (element.StartAngle is < -720 or > 720 ||
                element.SweepAngle is < -720 or > 720)
                throw new InvalidDataException($"{prefix} 的角度必须位于 -720–720 度。");
            if (element.Animation is not null && !allowedAnimations.Contains(element.Animation.Type))
                throw new InvalidDataException($"{prefix}.animation.type 不受支持。");
            if (element.Animation is not null &&
                (!AreFinite(element.Animation.Amplitude, element.Animation.Speed, element.Animation.Phase) ||
                 Math.Abs(element.Animation.Amplitude) > 120 ||
                 element.Animation.Speed is < 0 or > 20 ||
                 Math.Abs(element.Animation.Phase) > 10000))
                throw new InvalidDataException($"{prefix}.animation 参数超出安全范围。");
        }
        return document;
    }

    private static void AttachAssetRoot(string manifestPath, CustomThemeDocument document)
    {
        if (document.SchemaVersion < 2)
            return;
        var folder = Path.Combine(Path.GetDirectoryName(manifestPath)!,
            Path.GetFileNameWithoutExtension(manifestPath) + ".assets");
        if (Directory.Exists(folder))
            document.AssetRoot = folder;
    }

    private static string NormalizeEntry(string value) => value.Replace('\\', '/');

    private static bool IsSafeRelativePath(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || Path.IsPathFullyQualified(value) ||
            Path.IsPathRooted(value) || value.StartsWith('/') || value.StartsWith('\\'))
            return false;
        var normalized = NormalizeEntry(value);
        return !normalized.Split('/').Any(part => part is "" or "." or "..");
    }

    private static void ValidateImage(string path)
    {
        using var codec = SkiaSharp.SKCodec.Create(path)
            ?? throw new InvalidDataException("无法识别主题图片资源。");
        var info = codec.Info;
        if (info.Width is < 1 or > 2048 || info.Height is < 1 or > 2048 ||
            (long)info.Width * info.Height > 4_194_304)
            throw new InvalidDataException("主题图片尺寸不能超过 2048×2048。");
    }

    private static void ValidateImageReferences(CustomThemeDocument document, string root)
    {
        foreach (var element in document.Elements.Where(element =>
                     element.Type.Equals("image", StringComparison.OrdinalIgnoreCase)))
        {
            var path = Path.GetFullPath(Path.Combine(root,
                NormalizeEntry(element.Source).Replace('/', Path.DirectorySeparatorChar)));
            var safeRoot = Path.GetFullPath(root) + Path.DirectorySeparatorChar;
            if (!path.StartsWith(safeRoot, StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
                throw new InvalidDataException($"主题图片不存在：{element.Source}");
        }
    }

    private static bool IsColor(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value[0] != '#' || value.Length is not (7 or 9))
            return false;
        return value[1..].All(character => Uri.IsHexDigit(character));
    }

    private static bool AreFinite(params float[] values) => values.All(float.IsFinite);

    private static string SanitizeFileName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sanitized = new string(value.Select(character =>
            invalid.Contains(character) || char.IsWhiteSpace(character) ? '-' : character).ToArray());
        sanitized = sanitized.Trim('-', '.');
        return string.IsNullOrWhiteSpace(sanitized) ? "theme" : sanitized[..Math.Min(40, sanitized.Length)];
    }
}
