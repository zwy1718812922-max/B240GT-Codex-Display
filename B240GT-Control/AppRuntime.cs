using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace B240GTControl;

internal static class AppPaths
{
    public const string DeviceRecoveryTaskName = "B240GT Codex Display Device Recovery";
    public static string DataFolder { get; } = ResolveDataFolder();
    public static string SettingsFile => Path.Combine(DataFolder, "dashboard-settings.json");
    public static string ThemesFolder => Path.Combine(DataFolder, "themes");
    public static string LogFile => Path.Combine(DataFolder, "dashboard-error.log");
    public static string RuntimeStatusFile => Path.Combine(DataFolder, "runtime-status.json");
    public static string CodexSnapshotFile => Path.Combine(DataFolder, "codex-snapshot.json");
    public static string Version =>
        Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "3.4.2";

    private static string ResolveDataFolder()
    {
        var overridePath = Environment.GetEnvironmentVariable("B240GT_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(overridePath) && Path.IsPathFullyQualified(overridePath))
            return Path.GetFullPath(overridePath);
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs", "B240GT-Control");
    }
}

internal sealed class CodexSnapshotStore(string? snapshotPath = null)
{
    private readonly string _snapshotPath = snapshotPath ?? AppPaths.CodexSnapshotFile;
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public CodexSnapshot? LoadFresh(TimeSpan maximumAge)
    {
        try
        {
            if (!File.Exists(_snapshotPath))
                return null;
            var info = new FileInfo(_snapshotPath);
            if (DateTime.UtcNow - info.LastWriteTimeUtc > maximumAge)
                return null;
            return JsonSerializer.Deserialize<CodexSnapshot>(
                File.ReadAllText(_snapshotPath), Options);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
                                      JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    public void Save(CodexSnapshot snapshot)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_snapshotPath)!);
        var temporary = _snapshotPath + "." +
                        Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(snapshot, Options));
            File.Move(temporary, _snapshotPath, true);
        }
        finally
        {
            try
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
            catch
            {
            }
        }
    }
}

internal enum DashboardConnectionState
{
    Starting,
    Connected,
    WaitingForDevice,
    Error,
    Stopped
}

internal sealed record DashboardRuntimeStatus(
    int ProcessId,
    DashboardConnectionState State,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? LastFrameAt = null,
    DateTimeOffset? LastDataAt = null,
    string ActivePetId = "codex",
    string? DevicePath = null,
    string? LastError = null,
    long FramesSent = 0,
    double LastFrameGapMilliseconds = 0,
    double MaxFrameGapMilliseconds = 0,
    double LastUsbWriteMilliseconds = 0,
    double MaxUsbWriteMilliseconds = 0,
    long SlowUsbWrites = 0,
    long UsbWriteFailures = 0,
    int DeviceConnections = 0,
    int ReconnectCount = 0,
    double LastInitializeMilliseconds = 0,
    double MaxInitializeMilliseconds = 0,
    long DataRefreshes = 0,
    long SlowDataRefreshes = 0,
    double LastDataRefreshMilliseconds = 0,
    double MaxDataRefreshMilliseconds = 0,
    string? LastDataError = null,
    string? LastTransportError = null,
    DateTimeOffset? LastTransportErrorAt = null,
    long DisplayModeRecoveries = 0,
    string? LastDisplayRecoveryReason = null,
    DateTimeOffset? LastDisplayRecoveryAt = null,
    double LastRenderMilliseconds = 0,
    double LastScheduleGapMilliseconds = 0,
    DateTimeOffset? LastLogAt = null,
    DateTimeOffset? LastQuotaAt = null,
    string? QuotaSource = null,
    bool UsingCachedQuota = false,
    DateTimeOffset? LastOnlineSuccessAt = null,
    string? LastOnlineError = null,
    int TargetFps = -1,
    double MeasuredFps = 0);

internal sealed class DashboardRuntimeStatusStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public DashboardRuntimeStatus? Load()
    {
        try
        {
            if (!File.Exists(AppPaths.RuntimeStatusFile))
                return null;
            return JsonSerializer.Deserialize<DashboardRuntimeStatus>(
                File.ReadAllText(AppPaths.RuntimeStatusFile), Options);
        }
        catch
        {
            return null;
        }
    }

    public void Save(DashboardRuntimeStatus status)
    {
        Directory.CreateDirectory(AppPaths.DataFolder);
        var temporary = AppPaths.RuntimeStatusFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(status, Options));
            File.Move(temporary, AppPaths.RuntimeStatusFile, true);
        }
        finally
        {
            try { if (File.Exists(temporary)) File.Delete(temporary); }
            catch { }
        }
    }
}

internal static class AppLog
{
    private const long MaximumBytes = 2 * 1024 * 1024;
    private const int MaximumEntries = 500;
    private const string LogMutexName = "Local\\B240GT-Codex-AppLog";
    private static readonly Regex EntryStart = new(
        @"(?m)^(?=\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2})",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static void Write(Exception error, string context)
    {
        try
        {
            using var mutex = new Mutex(false, LogMutexName);
            if (!mutex.WaitOne(TimeSpan.FromSeconds(2)))
                return;
            try
            {
                Directory.CreateDirectory(AppPaths.DataFolder);
                File.AppendAllText(AppPaths.LogFile,
                    $"{DateTimeOffset.Now:O} [{context}] {error}\n");
                TrimIfNeeded();
            }
            finally
            {
                mutex.ReleaseMutex();
            }
        }
        catch
        {
            // Diagnostics must never hide the original error.
        }
    }

    public static void Maintain()
    {
        try
        {
            using var mutex = new Mutex(false, LogMutexName);
            if (!mutex.WaitOne(TimeSpan.FromSeconds(2)))
                return;
            try
            {
                TrimIfNeeded();
            }
            finally
            {
                mutex.ReleaseMutex();
            }
        }
        catch
        {
            // Log maintenance is best effort only.
        }
    }

    private static void TrimIfNeeded()
    {
        var backup = AppPaths.LogFile + ".1";
        if (File.Exists(backup))
            File.Delete(backup);
        if (!File.Exists(AppPaths.LogFile))
            return;

        var text = File.ReadAllText(AppPaths.LogFile);
        var starts = EntryStart.Matches(text);
        var startIndex = starts.Count > MaximumEntries
            ? starts[starts.Count - MaximumEntries].Index
            : 0;

        if (text.Length - startIndex > MaximumBytes)
        {
            var minimumStart = Math.Max(startIndex, text.Length - (int)MaximumBytes);
            startIndex = starts.Cast<Match>()
                .FirstOrDefault(match => match.Index >= minimumStart)?.Index ?? minimumStart;
        }

        if (startIndex <= 0)
            return;
        File.WriteAllText(AppPaths.LogFile, text[startIndex..]);
    }
}

internal static class DashboardProcessState
{
    public const string MutexName = "Local\\B240GT-Codex-Dashboard";

    public static bool IsRunning()
    {
        try
        {
            using var mutex = Mutex.OpenExisting(MutexName);
            return true;
        }
        catch (WaitHandleCannotBeOpenedException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
    }
}
