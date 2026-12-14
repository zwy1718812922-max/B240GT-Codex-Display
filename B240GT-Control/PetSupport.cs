using System.Text;
using System.Text.Json;

namespace B240GTControl;

internal sealed record PetInfo(string Id, string DisplayName, string Description = "");

internal sealed record PetAsset(
    string Id,
    string DisplayName,
    string Description,
    int SpriteVersionNumber,
    string SpritesheetPath,
    string Fingerprint);

internal static class PetCatalog
{
    public const int Width = 104;
    public const int Height = 113;
    public const int DefaultX = 368;
    public const int DefaultY = 352;
    public const int DefaultScalePercent = 100;
    public const int MinimumScalePercent = 50;
    public const int MaximumScalePercent = 200;
    public const int CanvasSize = 480;

    public static IReadOnlyList<PetInfo> BuiltIn { get; } =
    [
        new("codex", "Codex", "The original Codex companion."),
        new("dewey", "Dewey", "A tidy duck for calm workspace days."),
        new("fireball", "Fireball", "Hot path energy for fast iteration."),
        new("hoots", "Hoots", "A sharp-eyed owl for polished work."),
        new("rocky", "Rocky", "A steady rock when the diff gets large."),
        new("seedy", "Seedy", "Small green shoots for new ideas."),
        new("stacky", "Stacky"),
        new("bsod", "BSOD"),
        new("null-signal", "Null Signal")
    ];

    private static readonly Dictionary<string, PetInfo> ById = BuiltIn
        .ToDictionary(pet => pet.Id, StringComparer.OrdinalIgnoreCase);
    private static readonly object CustomCacheLock = new();
    private static readonly Dictionary<string, CustomPetCacheEntry> CustomCache =
        new(StringComparer.OrdinalIgnoreCase);

    private sealed record CustomPetCacheEntry(
        long ManifestLength, long ManifestWriteTicks, PetAsset Asset);

    public static bool IsBuiltIn(string? id) =>
        id is not null && ById.ContainsKey(id);

    public static bool IsAvailable(string? id) => TryResolveAsset(id, out _);

    public static string NormalizeBuiltIn(string? id) =>
        id is not null && ById.ContainsKey(id) ? id.ToLowerInvariant() : "codex";

    public static string DisplayName(string? id)
    {
        return TryResolveAsset(id, out var asset)
            ? asset.DisplayName
            : id?.StartsWith("custom:", StringComparison.OrdinalIgnoreCase) == true
                ? id["custom:".Length..]
                : "Codex";
    }

    public static IReadOnlyList<PetInfo> DiscoverAvailable() => DiscoverAvailable(CustomPetRoot);

    internal static IReadOnlyList<PetInfo> DiscoverAvailable(string root)
    {
        var pets = new List<PetInfo>(BuiltIn);
        if (!Directory.Exists(root))
            return pets;

        try
        {
            foreach (var directory in Directory.EnumerateDirectories(root))
            {
                var folderId = Path.GetFileName(directory);
                if (TryResolveCustomAsset(root, folderId, out var asset))
                    pets.Add(new PetInfo(asset.Id, asset.DisplayName, asset.Description));
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }

        var custom = pets
            .Where(pet => !IsBuiltIn(pet.Id))
            .GroupBy(pet => pet.Id, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .OrderBy(pet => pet.DisplayName, StringComparer.CurrentCultureIgnoreCase);
        return BuiltIn.Concat(custom).ToArray();
    }

    public static bool TryResolveAsset(string? id, out PetAsset asset)
    {
        asset = null!;
        if (string.IsNullOrWhiteSpace(id))
            return false;

        var requested = id.Trim();
        if (ById.TryGetValue(requested, out var builtIn))
        {
            var spritePath = Path.Combine(
                AppContext.BaseDirectory, "assets", $"pet-{builtIn.Id}.webp");
            if (!File.Exists(spritePath))
                return false;
            var info = new FileInfo(spritePath);
            asset = new PetAsset(
                builtIn.Id, builtIn.DisplayName, builtIn.Description, 2,
                spritePath, $"builtin|{info.Length}|{info.LastWriteTimeUtc.Ticks}");
            return true;
        }

        var folderId = requested.StartsWith("custom:", StringComparison.OrdinalIgnoreCase)
            ? requested["custom:".Length..]
            : requested;
        return TryResolveCustomAsset(CustomPetRoot, folderId, out asset);
    }

    private static bool TryResolveCustomAsset(string petRoot, string? folderId, out PetAsset asset)
    {
        asset = null!;
        if (!IsSafeFolderName(folderId))
            return false;

        try
        {
            var petFolder = Path.GetFullPath(Path.Combine(petRoot, folderId!));
            var rootWithSeparator = Path.GetFullPath(petRoot)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) +
                Path.DirectorySeparatorChar;
            if (!petFolder.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase))
                return false;

            var manifestPath = Path.Combine(petFolder, "pet.json");
            if (!File.Exists(manifestPath))
            {
                RemoveCustomCache(petFolder);
                return false;
            }
            var manifestInfo = new FileInfo(manifestPath);
            lock (CustomCacheLock)
            {
                if (CustomCache.TryGetValue(petFolder, out var cached) &&
                    cached.ManifestLength == manifestInfo.Length &&
                    cached.ManifestWriteTicks == manifestInfo.LastWriteTimeUtc.Ticks &&
                    File.Exists(cached.Asset.SpritesheetPath))
                {
                    var cachedSpriteInfo = new FileInfo(cached.Asset.SpritesheetPath);
                    var fingerprint =
                        $"custom|{petFolder}|{manifestInfo.Length}|{manifestInfo.LastWriteTimeUtc.Ticks}|" +
                        $"{cachedSpriteInfo.Length}|{cachedSpriteInfo.LastWriteTimeUtc.Ticks}|" +
                        $"{cached.Asset.SpriteVersionNumber}";
                    asset = cached.Asset with { Fingerprint = fingerprint };
                    if (asset.Fingerprint != cached.Asset.Fingerprint)
                        CustomCache[petFolder] = cached with { Asset = asset };
                    return true;
                }
            }
            using var stream = new FileStream(
                manifestPath, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            using var document = JsonDocument.Parse(stream);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return false;
            var manifestId = ReadString(root, "id")?.Trim();
            var displayName = ReadString(root, "displayName")?.Trim();
            var description = ReadString(root, "description")?.Trim() ?? "";
            var relativeSprite = ReadString(root, "spritesheetPath")?.Trim();
            var spriteVersion = ReadInt(root, "spriteVersionNumber");
            if (!IsSafeFolderName(manifestId) ||
                !string.Equals(folderId, manifestId, StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(displayName) ||
                string.IsNullOrWhiteSpace(relativeSprite) || spriteVersion != 2)
                return false;

            var spritePath = Path.GetFullPath(Path.Combine(petFolder, relativeSprite));
            var folderWithSeparator = petFolder.TrimEnd(
                Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) +
                Path.DirectorySeparatorChar;
            if (!spritePath.StartsWith(folderWithSeparator, StringComparison.OrdinalIgnoreCase) ||
                !File.Exists(spritePath))
                return false;

            var spriteInfo = new FileInfo(spritePath);
            var canonicalId = $"custom:{manifestId!.ToLowerInvariant()}";
            asset = new PetAsset(
                canonicalId, displayName!, description, spriteVersion,
                spritePath,
                $"custom|{petFolder}|{manifestInfo.Length}|{manifestInfo.LastWriteTimeUtc.Ticks}|" +
                $"{spriteInfo.Length}|{spriteInfo.LastWriteTimeUtc.Ticks}|{spriteVersion}");
            lock (CustomCacheLock)
                CustomCache[petFolder] = new CustomPetCacheEntry(
                    manifestInfo.Length, manifestInfo.LastWriteTimeUtc.Ticks, asset);
            return true;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (JsonException) { }
        catch (ArgumentException) { }
        catch (NotSupportedException) { }
        return false;
    }

    private static void RemoveCustomCache(string petFolder)
    {
        lock (CustomCacheLock)
            CustomCache.Remove(petFolder);
    }

    private static bool IsSafeFolderName(string? value) =>
        !string.IsNullOrWhiteSpace(value) &&
        value is not "." and not ".." &&
        value.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 &&
        !value.Contains(Path.DirectorySeparatorChar) &&
        !value.Contains(Path.AltDirectorySeparatorChar);

    private static string? ReadString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;

    private static int ReadInt(JsonElement root, string name) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var property) &&
        property.ValueKind == JsonValueKind.Number && property.TryGetInt32(out var value)
            ? value
            : 0;

    private static string CustomPetRoot => Path.Combine(CodexDataRoot.Current, "pets");

    public static int ClampScale(int scalePercent) =>
        Math.Clamp(scalePercent, MinimumScalePercent, MaximumScalePercent);

    public static int DisplayWidth(int scalePercent) =>
        Math.Max(1, (int)Math.Round(Width * ClampScale(scalePercent) / 100d));

    public static int DisplayHeight(int scalePercent) =>
        Math.Max(1, (int)Math.Round(Height * ClampScale(scalePercent) / 100d));

    public static int ClampX(int x, int scalePercent = DefaultScalePercent) =>
        Math.Clamp(x, 0, CanvasSize - DisplayWidth(scalePercent));

    public static int ClampY(int y, int scalePercent = DefaultScalePercent) =>
        Math.Clamp(y, 0, CanvasSize - DisplayHeight(scalePercent));
}

internal sealed record PetRenderOptions(
    bool Visible,
    string AvatarId,
    int X,
    int Y,
    int ScalePercent,
    PetActionMappings ActionMappings,
    int AnimationSpeedPercent,
    int LowQuotaThresholdPercent,
    PetAction? PreviewAction,
    DateTimeOffset? PreviewUntilUtc)
{
    public static PetRenderOptions Hidden { get; } =
        new(false, "codex", PetCatalog.DefaultX, PetCatalog.DefaultY,
            PetCatalog.DefaultScalePercent, PetActionMappings.Recommended,
            PetAnimationCatalog.DefaultSpeedPercent,
            PetAnimationCatalog.DefaultLowQuotaThreshold, null, null);

    public static PetRenderOptions FromSettings(DashboardSettings settings, string avatarId) =>
        new(
            settings.ShowPet,
            avatarId,
            settings.PetX,
            settings.PetY,
            settings.PetScalePercent,
            (settings.PetActions ?? PetActionMappings.Recommended).Normalize(),
            PetAnimationCatalog.ClampSpeed(settings.PetAnimationSpeedPercent),
            PetAnimationCatalog.ClampLowQuotaThreshold(
                settings.PetLowQuotaThresholdPercent),
            settings.PetPreviewAction,
            settings.PetPreviewUntilUtc);
}

internal sealed class CodexPetSelectionReader(string? codexHome = null)
{
    private readonly string _codexHome = codexHome ?? CodexDataRoot.Current;
    private DateTime _lastGlobalWriteUtc = DateTime.MinValue;
    private DateTime _lastConfigWriteUtc = DateTime.MinValue;
    private string _cachedId = "codex";

    public string ConfigPath => Path.Combine(_codexHome, "config.toml");
    public string GlobalStatePath => Path.Combine(_codexHome, ".codex-global-state.json");

    public string ReadSelectedAvatarId()
    {
        try
        {
            var globalWrite = File.GetLastWriteTimeUtc(GlobalStatePath);
            var configWrite = File.GetLastWriteTimeUtc(ConfigPath);
            if (globalWrite == _lastGlobalWriteUtc && configWrite == _lastConfigWriteUtc)
                return _cachedId;

            var parsed = ReadPersistedAtom(GlobalStatePath, "selected-avatar-id")
                         ?? ReadDesktopSetting(ConfigPath, "selected-avatar-id");
            _cachedId = string.IsNullOrWhiteSpace(parsed) ? "codex" : parsed.Trim();
            _lastGlobalWriteUtc = globalWrite;
            _lastConfigWriteUtc = configWrite;
        }
        catch (IOException)
        {
            // Codex may be replacing config.toml atomically; keep the last valid value.
        }
        catch (UnauthorizedAccessException)
        {
            // Keep the last valid value when the configuration cannot be read.
        }
        catch (JsonException)
        {
            // A partial desktop-state write must not replace the user's current pet.
        }
        return _cachedId;
    }

    private static string? ReadPersistedAtom(string path, string key)
    {
        if (!File.Exists(path))
            return null;
        using var stream = new FileStream(
            path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        using var document = JsonDocument.Parse(stream);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("electron-persisted-atom-state", out var persisted) ||
            persisted.ValueKind != JsonValueKind.Object ||
            !persisted.TryGetProperty(key, out var value) ||
            value.ValueKind != JsonValueKind.String)
            return null;
        return value.GetString();
    }

    private static string? ReadDesktopSetting(string path, string key)
    {
        if (!File.Exists(path))
            return null;
        using var stream = new FileStream(
            path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, Encoding.UTF8, true, 4096);
        var inDesktopSection = false;
        while (reader.ReadLine() is { } rawLine)
        {
            var line = rawLine.Trim();
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                inDesktopSection = line.Equals("[desktop]", StringComparison.OrdinalIgnoreCase);
                continue;
            }
            if (!inDesktopSection || line.StartsWith('#'))
                continue;
            var separator = line.IndexOf('=');
            if (separator <= 0 ||
                !line[..separator].Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
                continue;
            var value = line[(separator + 1)..].Trim();
            if (value.Length >= 2 &&
                ((value[0] == '"' && value[^1] == '"') ||
                 (value[0] == '\'' && value[^1] == '\'')))
                value = value[1..^1];
            return value;
        }
        return null;
    }
}
