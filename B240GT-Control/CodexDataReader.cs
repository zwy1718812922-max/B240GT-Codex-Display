using System.Text;
using System.Text.Json;
using System.Net.Http.Headers;

namespace B240GTControl;

internal enum CodexTaskState
{
    None,
    Running,
    Completed,
    Waiting,
    Failed
}

internal sealed record CodexSnapshot(
    double FiveHourRemaining,
    DateTimeOffset? FiveHourReset,
    double WeeklyRemaining,
    DateTimeOffset? WeeklyReset,
    long TotalTokens,
    int ActiveTasks,
    CodexTaskState TaskState,
    string TaskSummary,
    DateTimeOffset UpdatedAt,
    PetActivityScene PetActivity = PetActivityScene.NoTask,
    bool HasFiveHourQuota = false,
    bool HasWeeklyQuota = false,
    long? RoundTokens = null,
    long? ChatTokenCount = null,
    double? OutputTokensPerSecond = null,
    string? TaskName = null,
    string? SessionId = null,
    string? TurnId = null,
    string? QuotaRoot = null,
    string? QuotaOwner = null,
    DateTimeOffset? QuotaLogFloor = null,
    string? QuotaSource = null,
    bool UsingCachedQuota = false,
    DateTimeOffset? LastOnlineSuccessAt = null,
    string? LastOnlineError = null,
    DateTimeOffset? LastLogAt = null)
{
    public bool HasQuota => HasFiveHourQuota || HasWeeklyQuota;
    public bool PreferFiveHour => HasFiveHourQuota;
    public double ActiveRemaining => PreferFiveHour ? FiveHourRemaining : WeeklyRemaining;
    public DateTimeOffset? ActiveReset => PreferFiveHour ? FiveHourReset : WeeklyReset;
    public string ActiveQuotaLabel => !HasQuota ? "等待额度数据" : PreferFiveHour ? "5 小时额度" : "每周额度";
}

internal static class CodexDataRoot
{
    public static string Default => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
    public static string Current => Environment.GetEnvironmentVariable("CODEX_HOME") is { } path &&
        !string.IsNullOrWhiteSpace(path) ? Path.GetFullPath(path) : Default;
}

internal sealed class CodexDataReader
{
    private const string UsageEndpoint = "https://chatgpt.com/backend-api/wham/usage?supports_rewardless_invites=true";
    private static readonly HttpClient UsageClient = new() { Timeout = TimeSpan.FromSeconds(8) };
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(10);
    private readonly string _sessionsRoot, _authPath, _rootKey;
    private readonly HttpClient _usageClient;
    private readonly TimeProvider _clock;
    private readonly SessionUsageTracker _tracker;
    private readonly CodexSnapshotStore _store;
    private QuotaReading? _quota;
    private string? _owner, _lastOnlineError;
    private DateTimeOffset? _lastOnlineSuccess, _logFloor;
    private DateTimeOffset _nextAttempt, _lastErrorLog;
    private int _failures;
    private Task<OnlineResult>? _pending;
    private int _accountGeneration;
    private bool _restored;
    private sealed record Auth(string? Token, string? Account, string? Owner);
    private sealed record QuotaReading(DateTimeOffset At, QuotaWindows Values, string Source);
    private sealed record OnlineResult(int Generation, QuotaReading? Reading, DateTimeOffset Finished, string? Error);

    public CodexDataReader() : this(Path.Combine(CodexDataRoot.Current, "sessions"),
        Path.Combine(CodexDataRoot.Current, "auth.json"), UsageClient, TimeProvider.System, new CodexSnapshotStore()) { }

    internal CodexDataReader(string sessionsRoot, string authPath, HttpClient usageClient,
        TimeProvider clock, CodexSnapshotStore snapshotStore)
    {
        _sessionsRoot = sessionsRoot;
        _authPath = authPath;
        _usageClient = usageClient;
        _clock = clock;
        _tracker = new SessionUsageTracker(clock);
        _store = snapshotStore;
        _rootKey = Fingerprint(Path.GetFullPath(authPath).ToUpperInvariant());
    }

    private static string Fingerprint(string value) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    // The snapshot holds a one-way scope identifier, never the credential or raw account.
    private Auth ReadAuth()
    {
        try
        {
            using var stream = new FileStream(_authPath, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            using var document = JsonDocument.Parse(stream);
            if (document.RootElement.ValueKind == JsonValueKind.Object &&
                document.RootElement.TryGetProperty("tokens", out var tokens) && tokens.ValueKind == JsonValueKind.Object)
            {
                string? Get(string key) => tokens.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String
                    ? v.GetString()?.Trim() : null;
                var account = Get("account_id");
                var owner = !string.IsNullOrEmpty(account) ? Fingerprint(account) : null;
                return new(Get("access_token"), account, owner);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        return new(null, null, null);
    }

    private void Prepare(string? owner)
    {
        var now = _clock.GetLocalNow();
        if (!_restored)
        {
            _restored = true;
            var saved = _store.LoadFresh(TimeSpan.MaxValue);
            if (saved is not null && RootMatches(saved))
            {
                _owner = saved.QuotaOwner;
                _logFloor = saved.QuotaLogFloor <= now ? saved.QuotaLogFloor : null;
                MergeStored(saved, true);
            }
        }
        if (owner is not null && owner != _owner)
        {
            if (_owner is not null || _quota is not null || _lastOnlineSuccess is not null)
            {
                // Logs predating an observed switch have no trustworthy account tag.
                _quota = null;
                _logFloor = now;
                _lastOnlineSuccess = null;
                _lastOnlineError = null;
                _failures = 0;
            }
            _accountGeneration++;
            _owner = owner;
            _nextAttempt = default;
        }
        // Discard future cache timestamps after local clock correction. Retry timers
        // must not stay in the future for longer than the maximum backoff.
        if (_quota?.At > now) _quota = null;
        if (_lastOnlineSuccess > now) _lastOnlineSuccess = null;
        if (_nextAttempt > now.AddMinutes(1)) _nextAttempt = default;
        if (_logFloor > now) _logFloor = now;
    }

    private bool RootMatches(CodexSnapshot snapshot) => snapshot.QuotaRoot == _rootKey ||
        (snapshot.QuotaRoot is null && string.Equals(CodexDataRoot.Current, CodexDataRoot.Default, StringComparison.OrdinalIgnoreCase));

    private void MergeStored(CodexSnapshot snapshot, bool cold)
    {
        var now = _clock.GetLocalNow();
        if (snapshot.LastOnlineSuccessAt is { } online && online <= now && online > (_lastOnlineSuccess ?? default))
            _lastOnlineSuccess = online;
        _lastOnlineError = snapshot.LastOnlineError;
        if (!snapshot.HasQuota || snapshot.UpdatedAt == default || snapshot.UpdatedAt > now ||
            snapshot.UpdatedAt < (_quota?.At ?? default)) return;
        static QuotaWindow? Window(bool has, double value, DateTimeOffset? reset) =>
            has && value is >= 0 and <= 100 ? new(value, reset) : null;
        var windows = new QuotaWindows(
            Window(snapshot.HasFiveHourQuota, snapshot.FiveHourRemaining, snapshot.FiveHourReset),
            Window(snapshot.HasWeeklyQuota, snapshot.WeeklyRemaining, snapshot.WeeklyReset));
        if (windows.HasData) _quota = new(snapshot.UpdatedAt, windows,
            cold ? "历史缓存" : snapshot.QuotaSource ?? "历史缓存");
    }

    public CodexSnapshot ReadCachedQuota()
    {
        Prepare(ReadAuth().Owner);
        return WithQuota(Empty());
    }

    private CodexSnapshot Empty() => new(0, null, 0, null, 0, 0,
        CodexTaskState.None, "等待新任务", _clock.GetLocalNow(), TaskName: "等待新任务");

    private CodexSnapshot WithQuota(CodexSnapshot snapshot)
    {
        var values = _quota?.Values;
        var now = _clock.GetLocalNow();
        var cached = _quota is { } q && (q.Source == "历史缓存" || now - q.At > TimeSpan.FromSeconds(30) ||
            (q.Source == "在线" && _lastOnlineError is not null));
        return snapshot with
        {
            HasWeeklyQuota = values?.Weekly is not null, WeeklyRemaining = values?.Weekly?.Remaining ?? 0,
            WeeklyReset = values?.Weekly?.Reset, HasFiveHourQuota = values?.FiveHour is not null,
            FiveHourRemaining = values?.FiveHour?.Remaining ?? 0, FiveHourReset = values?.FiveHour?.Reset,
            UpdatedAt = _quota?.At ?? now, QuotaSource = _quota?.Source, UsingCachedQuota = cached,
            QuotaRoot = _rootKey, QuotaOwner = _owner, QuotaLogFloor = _logFloor,
            LastOnlineSuccessAt = _lastOnlineSuccess, LastOnlineError = _lastOnlineError
        };
    }

    public CodexSnapshot ReadPreviewSnapshot(CodexSnapshotStore store)
    {
        var auth = ReadAuth();
        Prepare(auth.Owner);
        var shared = store.LoadFresh(TimeSpan.FromSeconds(15));
        if (shared is not null && RootMatches(shared) &&
            shared.QuotaOwner == _owner)
        {
            MergeStored(shared, false);
            return WithQuota(shared);
        }
        return Refresh(auth, false, default);
    }

    // The pump and desktop poll asynchronously; explicit one-shot exports can wait
    // for a live value. Portable log-only previews never open the credential file.
    public CodexSnapshot ReadSnapshot(bool fetchLiveQuota = true)
    {
        var auth = fetchLiveQuota ? ReadAuth() : null;
        Prepare(auth?.Owner);
        return Refresh(auth, true, default);
    }

    public CodexSnapshot ReadDashboardSnapshot(CancellationToken cancellationToken)
    {
        var auth = ReadAuth();
        Prepare(auth.Owner);
        return Refresh(auth, false, cancellationToken);
    }

    private CodexSnapshot Refresh(Auth? auth, bool waitForOnline, CancellationToken ct)
    {
        if (auth is not null)
        {
            CollectOnline(waitForOnline);
            if (_pending is null && (auth.Owner is null || auth.Owner == _owner) && _clock.GetLocalNow() >= _nextAttempt)
            {
                if (string.IsNullOrWhiteSpace(auth.Token)) _lastOnlineError = "暂时没有可用登录信息";
                else
                {
                    var generation = _accountGeneration;
                    _pending = Task.Run(() => RequestOnlineAsync(auth, generation, ct));
                }
            }
        }

        try { _tracker.Refresh(_sessionsRoot, ct); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { AppLog.Write(error, "session scan"); }

        if (auth is not null) CollectOnline(waitForOnline);
        var now = _clock.GetLocalNow();
        var source = _tracker.Sessions.Where(s => !s.IsSubagent && s.Quota?.HasData == true &&
                s.QuotaAt <= now && s.QuotaAt > (_logFloor ?? default))
            .MaxBy(s => s.QuotaAt);
        if (source is not null && source.QuotaAt > (_quota?.At ?? default))
            _quota = new(source.QuotaAt, source.Quota!, "会话日志");
        var task = _tracker.LatestUserTask();
        var lastLog = _tracker.Sessions.Where(s => !s.IsSubagent && s.LastEventAt != default && s.LastEventAt <= now)
            .Max(s => (DateTimeOffset?)s.LastEventAt);
        if (task is null) return WithQuota(Empty() with { LastLogAt = lastLog });
        var state = task.State;
        var activity = state switch
        {
            CodexTaskState.Running when now - task.StartedAt < TimeSpan.FromSeconds(2) => PetActivityScene.Starting,
            CodexTaskState.Running when task.Reviewing => PetActivityScene.Reviewing,
            CodexTaskState.Running => PetActivityScene.Working,
            CodexTaskState.Waiting => PetActivityScene.WaitingForInput,
            CodexTaskState.Completed or CodexTaskState.Failed when task.FinishedAt is { } finished &&
                now - finished >= TimeSpan.FromMinutes(10) => PetActivityScene.NoTask,
            CodexTaskState.Completed => PetActivityScene.Completed,
            CodexTaskState.Failed => PetActivityScene.Failed,
            _ => PetActivityScene.NoTask
        };
        return WithQuota(new CodexSnapshot(0, null, 0, null, task.ChatTokens,
            state is CodexTaskState.Running or CodexTaskState.Waiting ? 1 : 0, state, task.TaskName, now,
            PetActivity: activity, RoundTokens: task.HasTurnUsage ? task.TurnTokens : null,
            ChatTokenCount: task.HasChatUsage ? task.ChatTokens : null,
            OutputTokensPerSecond: task.AverageOutput(now), TaskName: task.TaskName,
            SessionId: task.SessionId, TurnId: task.TurnId, LastLogAt: lastLog));
    }

    private async Task<OnlineResult> RequestOnlineAsync(Auth auth, int generation, CancellationToken ct)
    {
        try
        {
            var uri = UsageEndpoint + "&_=" + _clock.GetUtcNow().ToUnixTimeMilliseconds();
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
            request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true, NoStore = true };
            request.Headers.Pragma.ParseAdd("no-cache");
            if (!string.IsNullOrWhiteSpace(auth.Account))
                request.Headers.TryAddWithoutValidation("ChatGPT-Account-Id", auth.Account);
            using var response = await _usageClient.SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return new(generation, null, _clock.GetLocalNow(), $"HTTP {(int)response.StatusCode}");
            using var document = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false));
            var windows = QuotaWindows.Parse(document.RootElement);
            var finished = _clock.GetLocalNow();
            return windows.HasData ? new(generation, new(finished, windows, "在线"), finished, null)
                : new(generation, null, finished, "未返回有效额度");
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or
                                      JsonException or InvalidOperationException or FormatException)
        {
            return new(generation, null, _clock.GetLocalNow(),
                e is OperationCanceledException ? "请求超时或取消" : e.GetType().Name);
        }
    }

    private void CollectOnline(bool wait)
    {
        if (_pending is null || (!wait && !_pending.IsCompleted)) return;
        var finished = _pending.GetAwaiter().GetResult();
        _pending = null;
        Prepare(ReadAuth().Owner);
        if (finished.Generation != _accountGeneration || finished.Finished > _clock.GetLocalNow()) return;
        _lastOnlineError = finished.Error;
        if (finished.Reading is { } online)
        {
            if (online.At >= (_quota?.At ?? default)) _quota = online;
            _lastOnlineSuccess = online.At;
            _failures = 0;
            _nextAttempt = finished.Finished + RefreshInterval;
            return;
        }
        _failures = Math.Min(_failures + 1, 4);
        _nextAttempt = finished.Finished.AddSeconds(Math.Min(30, 5 << (_failures - 1)));
        if (_failures == 1 || finished.Finished - _lastErrorLog >= TimeSpan.FromMinutes(5))
        {
            AppLog.Write(new HttpRequestException(finished.Error), "Codex live usage read");
            _lastErrorLog = finished.Finished;
        }
    }
}
