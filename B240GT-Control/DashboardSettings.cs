using System.Text.Json;

namespace B240GTControl;

internal sealed record DashboardSettings(
    DashboardTheme Theme = DashboardTheme.WarmPaper,
    string? CustomThemeFile = null,
    bool ShowPet = true,
    bool FollowCodexPet = true,
    string PetAvatarId = "codex",
    int PetX = PetCatalog.DefaultX,
    int PetY = PetCatalog.DefaultY,
    int PetScalePercent = PetCatalog.DefaultScalePercent,
    PetActionMappings? PetActions = null,
    int PetAnimationSpeedPercent = PetAnimationCatalog.DefaultSpeedPercent,
    int PetLowQuotaThresholdPercent = PetAnimationCatalog.DefaultLowQuotaThreshold,
    PetAction? PetPreviewAction = null,
    DateTimeOffset? PetPreviewUntilUtc = null,
    int SettingsVersion = 5,
    ColorCalibration? ColorCalibration = null,
    FrameRateMode FrameRate = FrameRateMode.Adaptive);

internal sealed class DashboardSettingsStore(string? settingsPath = null)
{
    private readonly object _cacheLock = new();
    private DashboardSettings? _cachedSettings;
    private long _cachedLength = -1;
    private long _cachedWriteTicks = -1;

    public string SettingsPath { get; } = settingsPath ?? AppPaths.SettingsFile;

    public DashboardSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsPath))
                return new DashboardSettings();
            var info = new FileInfo(SettingsPath);
            lock (_cacheLock)
            {
                if (_cachedSettings is not null &&
                    _cachedLength == info.Length &&
                    _cachedWriteTicks == info.LastWriteTimeUtc.Ticks)
                {
                    return _cachedSettings;
                }
            }

            var settings = JsonSerializer.Deserialize<DashboardSettings>(File.ReadAllText(SettingsPath))
                ?? new DashboardSettings();
            if (!Enum.IsDefined(settings.Theme))
                return new DashboardSettings();
            var normalized = Normalize(settings);
            lock (_cacheLock)
            {
                _cachedSettings = normalized;
                _cachedLength = info.Length;
                _cachedWriteTicks = info.LastWriteTimeUtc.Ticks;
            }
            return normalized;
        }
        catch
        {
            lock (_cacheLock)
                return _cachedSettings ?? new DashboardSettings();
        }
    }

    public void Save(DashboardSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        var normalized = Normalize(settings);
        var temporary = SettingsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(normalized,
                new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporary, SettingsPath, true);
            var info = new FileInfo(SettingsPath);
            lock (_cacheLock)
            {
                _cachedSettings = normalized;
                _cachedLength = info.Length;
                _cachedWriteTicks = info.LastWriteTimeUtc.Ticks;
            }
        }
        finally
        {
            try { if (File.Exists(temporary)) File.Delete(temporary); }
            catch { }
        }
    }

    private static DashboardSettings Normalize(DashboardSettings settings) => settings with
    {
        Theme = settings.Theme == DashboardTheme.Custom ? DashboardTheme.Custom : WeeklyThemes.Normalize(settings.Theme),
        CustomThemeFile = string.IsNullOrWhiteSpace(settings.CustomThemeFile)
            ? null
            : Path.GetFileName(settings.CustomThemeFile),
        PetAvatarId = string.IsNullOrWhiteSpace(settings.PetAvatarId)
            ? "codex"
            : settings.PetAvatarId.Trim(),
        PetScalePercent = PetCatalog.ClampScale(settings.PetScalePercent),
        PetX = PetCatalog.ClampX(settings.PetX, settings.PetScalePercent),
        PetY = PetCatalog.ClampY(settings.PetY, settings.PetScalePercent),
        PetActions = (settings.PetActions ?? PetActionMappings.Recommended).Normalize(),
        PetAnimationSpeedPercent =
            PetAnimationCatalog.ClampSpeed(settings.PetAnimationSpeedPercent),
        PetLowQuotaThresholdPercent =
            PetAnimationCatalog.ClampLowQuotaThreshold(
                settings.PetLowQuotaThresholdPercent),
        PetPreviewAction = settings.PetPreviewAction is { } preview &&
                           Enum.IsDefined(preview)
            ? preview
            : null,
        PetPreviewUntilUtc = settings.PetPreviewUntilUtc,
        ColorCalibration = (settings.ColorCalibration ?? ColorCalibration.Default).Normalize(),
        FrameRate = Enum.IsDefined(settings.FrameRate) ? settings.FrameRate : FrameRateMode.Adaptive,
        SettingsVersion = 5
    };
}
