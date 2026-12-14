using System.Diagnostics;

namespace B240GTControl;

internal sealed record DashboardDataState(
    CodexSnapshot Snapshot,
    SystemMetrics Metrics,
    DashboardSettings Settings,
    CustomThemeDocument? CustomTheme,
    string ActivePetId,
    DateTimeOffset? LastDataAt = null,
    string? LastError = null,
    long Refreshes = 0,
    long SlowRefreshes = 0,
    double LastRefreshMilliseconds = 0,
    double MaxRefreshMilliseconds = 0);

internal sealed class DashboardDataPump : IAsyncDisposable
{
    private readonly CodexDataReader _codex;
    private readonly SystemMetricsCollector _system;
    private readonly DashboardSettingsStore _settingsStore;
    private readonly CustomThemeStore _customThemes;
    private readonly CodexPetSelectionReader _petSelection;
    private readonly CodexSnapshotStore _snapshotStore;
    private readonly CancellationTokenSource _cancellation = new();
    private DashboardDataState _current;
    private Task? _worker;
    private sealed record Reading(CodexSnapshot Snapshot, DateTimeOffset? At, string? Error);
    private Reading _reading;
    private readonly SemaphoreSlim _updated = new(0, 1);
    private readonly SnapshotPublicationPolicy _snapshotPublication = new();

    public DashboardDataState Current => Volatile.Read(ref _current);

    public DashboardDataPump(
        CodexDataReader codex,
        SystemMetricsCollector system,
        DashboardSettingsStore settingsStore,
        CustomThemeStore customThemes,
        CodexPetSelectionReader petSelection,
        DashboardDataState initialState,
        CodexSnapshotStore? snapshotStore = null)
    {
        _codex = codex;
        _snapshotStore = snapshotStore ?? new();
        _system = system;
        _settingsStore = settingsStore;
        _customThemes = customThemes;
        _petSelection = petSelection;
        _current = initialState;
        _reading = new(initialState.Snapshot, null, null);
    }

    public void Start()
    {
        _worker ??= Task.WhenAll(Task.Run(() => ReadCodexAsync(_cancellation.Token)),
            Task.Run(() => RunAsync(_cancellation.Token)));
    }

    // A cold log scan (or slow disk) must never hold up theme and pet changes.
    private async Task ReadCodexAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var snapshot = _codex.ReadDashboardSnapshot(cancellationToken);
                Volatile.Write(ref _reading, new Reading(snapshot, DateTimeOffset.Now, snapshot.LastOnlineError));
                if (_updated.CurrentCount == 0) _updated.Release();
                var stamp = Stopwatch.GetTimestamp();
                if (_snapshotPublication.ShouldPublish(snapshot, stamp))
                {
                    _snapshotStore.Save(snapshot);
                    _snapshotPublication.Published(snapshot, stamp);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { break; }
            catch (Exception error)
            {
                Volatile.Write(ref _reading, _reading with { Error = SafeMessage(error) });
                AppLog.Write(error, "Codex data refresh");
            }
            await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
        }
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            var started = Stopwatch.GetTimestamp();
            var previous = Current;
            var reading = Volatile.Read(ref _reading);
            var snapshot = reading.Snapshot;
            var metrics = previous.Metrics;
            var settings = previous.Settings;
            var customTheme = previous.CustomTheme;
            var activePetId = previous.ActivePetId;
            string? lastError = reading.Error;

            try
            {
                metrics = _system.Sample();
            }
            catch (Exception error)
            {
                lastError ??= SafeMessage(error);
                AppLog.Write(error, "system metrics refresh");
            }

            try
            {
                settings = _settingsStore.Load();
                customTheme = settings.Theme == DashboardTheme.Custom
                    ? _customThemes.Load(settings.CustomThemeFile)
                    : null;
            }
            catch (Exception error)
            {
                lastError ??= SafeMessage(error);
                AppLog.Write(error, "dashboard settings refresh");
            }

            try
            {
                activePetId = settings.FollowCodexPet
                    ? _petSelection.ReadSelectedAvatarId()
                    : settings.PetAvatarId;
            }
            catch (Exception error)
            {
                lastError ??= SafeMessage(error);
                AppLog.Write(error, "Codex pet selection refresh");
            }

            var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            var slowRefreshes = previous.SlowRefreshes + (elapsed >= 1500 ? 1 : 0);
            Volatile.Write(ref _current, new DashboardDataState(
                snapshot, metrics, settings, customTheme, activePetId,
                reading.At, lastError,
                previous.Refreshes + 1, slowRefreshes, elapsed,
                Math.Max(previous.MaxRefreshMilliseconds, elapsed)));

            try
            {
                await _updated.WaitAsync(TimeSpan.FromSeconds(1), cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _cancellation.Cancel();
        if (_worker is not null)
        {
            try
            {
                await _worker;
            }
            catch (OperationCanceledException)
            {
            }
        }
        _updated.Dispose();
        _cancellation.Dispose();
    }

    private static string SafeMessage(Exception error)
    {
        var message = string.Join(' ', error.Message.Split(
            (char[]?)null,
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        return message.Length <= 240 ? message : message[..239] + "…";
    }
}

internal sealed class SnapshotPublicationPolicy
{
    private CodexSnapshot? _last;
    private long _lastStamp;

    public bool ShouldPublish(CodexSnapshot snapshot, long stamp) => _last is null ||
        snapshot != _last with { UpdatedAt = snapshot.UpdatedAt, LastOnlineSuccessAt = snapshot.LastOnlineSuccessAt, LastLogAt = snapshot.LastLogAt } ||
        Stopwatch.GetElapsedTime(_lastStamp, stamp) >= TimeSpan.FromSeconds(10);

    // Called only after the atomic write succeeds, so a failed write is retried.
    public void Published(CodexSnapshot snapshot, long stamp) { _last = snapshot; _lastStamp = stamp; }
}
