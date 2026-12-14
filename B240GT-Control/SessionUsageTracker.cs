using System.Buffers;
using System.Text.Json;

namespace B240GTControl;

// Keep offsets in bytes. A UTF-8 codepoint or an entire final row can span refreshes.
internal sealed class SessionUsageTracker(TimeProvider? clock = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private const int TailBytes = 128 * 1024;
    private readonly Dictionary<string, SessionUsage> _sessions = new(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyCollection<SessionUsage> Sessions => _sessions.Values;
    private KeyValuePair<SessionUsage, Task<SessionUsage?>>? _history;

    public void Refresh(string root, CancellationToken cancellationToken)
    {
        FileInfo[] files;
        try
        {
            files = new DirectoryInfo(root).EnumerateFiles("*.jsonl", SearchOption.AllDirectories)
                .OrderByDescending(f => f.LastWriteTimeUtc).ToArray();
        }
        catch (DirectoryNotFoundException) when (!Directory.Exists(root)) { files = []; }
        // Only remove missing entries after a successful enumeration. An individual file
        // can be briefly locked by the writer without its current turn being lost.
        var present = files.Select(f => f.FullName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var path in _sessions.Keys.Where(p => !present.Contains(p)).ToArray())
            _sessions.Remove(path);

        if (_history is { } job && job.Value.IsCompleted)
        {
            _history = null;
            var full = job.Value.GetAwaiter().GetResult();
            if (full is not null && _sessions.GetValueOrDefault(full.Path) == job.Key)
                _sessions[full.Path] = full;
        }

        var selected = LatestUserTask()?.Path;
        int users = 0;
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (users >= 64 && file.FullName != selected) continue;
            try
            {
                var session = Update(file, quickStart: true, cancellationToken);
                if (session.IsSubagent) continue;
                users++;
                if (session.NeedsHistory && _history is null)
                {
                    // Only one history scan at a time. The live state continues processing
                    // appends; the completed scan catches up before replacing it on refresh.
                    var path = file.FullName;
                    _history = new(session, Task.Run(() => Rebuild(path, cancellationToken)));
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            { AppLog.Write(e, "session read"); }
        }
    }

    private SessionUsage? Rebuild(string path, CancellationToken cancellationToken)
    {
        try { return new SessionUsageTracker(_clock).Update(new FileInfo(path), false, cancellationToken); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException)
        { return null; }
    }

    public SessionUsage Read(string path) => Update(new FileInfo(path), false, default);

    private SessionUsage Update(FileInfo info, bool quickStart, CancellationToken cancellationToken)
    {
        var path = info.FullName;
        var length = info.Length;
        var stamp = info.LastWriteTimeUtc.Ticks;
        var created = info.CreationTimeUtc.Ticks;
        var state = _sessions.GetValueOrDefault(path);
        if (state is not null && state.CreationTicks == created &&
            state.SeenLength == length && state.WriteTicks == stamp) return state;
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
        if (state is null || created != state.CreationTicks || length <= state.SeenLength ||
            !MatchesCheckpoint(stream, state))
        {
            state = new SessionUsage(path) { CreationTicks = created };
            _sessions[path] = state;
            if (quickStart && length > TailBytes * 2)
            {
                // Establish the role and session id from the header before inspecting the tail.
                ReadRows(stream, state, length, cancellationToken, firstOnly: true);
                if (!state.IsSubagent && state.Offset < length - TailBytes)
                {
                    state.NeedsHistory = true;
                    state.Offset = length - TailBytes;
                    ReadRows(stream, state, length, cancellationToken, skipPartial: true);
                    // A native cumulative record plus a full current turn and quota in the
                    // tail are self-contained; no historical token baseline is needed.
                    state.NeedsHistory = state.StartedAt == default || !state.HasNativeTotals || state.Quota is null;
                }
            }
        }
        if (!state.IsSubagent && state.Offset < length)
            ReadRows(stream, state, length, cancellationToken);
        state.SeenLength = length;
        state.WriteTicks = stamp;
        var checkpoint = new byte[(int)Math.Min(64, state.Offset)];
        if (checkpoint.Length > 0)
        {
            stream.Position = state.Offset - checkpoint.Length;
            stream.ReadExactly(checkpoint);
        }
        state.Checkpoint = checkpoint;
        return state;
    }

    private static bool MatchesCheckpoint(FileStream stream, SessionUsage state)
    {
        if (state.Offset > stream.Length) return false;
        var bytes = state.Checkpoint;
        if (bytes.Length == 0) return true;
        Span<byte> actual = stackalloc byte[bytes.Length];
        stream.Position = state.Offset - bytes.Length;
        stream.ReadExactly(actual);
        return bytes.AsSpan().SequenceEqual(actual);
    }

    private void ReadRows(FileStream stream, SessionUsage state, long end, CancellationToken cancellationToken,
        bool firstOnly = false, bool skipPartial = false)
    {
        var latestQuotaTime = _clock.GetUtcNow();
        stream.Position = state.Offset;
        var buffer = ArrayPool<byte>.Shared.Rent(firstOnly ? 16 * 1024 : 64 * 1024);
        int used = 0;
        try
        {
            while (stream.Position < end)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (used == buffer.Length)
                {
                    var larger = ArrayPool<byte>.Shared.Rent(checked(used * 2));
                    buffer.AsSpan(0, used).CopyTo(larger);
                    ArrayPool<byte>.Shared.Return(buffer);
                    buffer = larger;
                }
                var count = stream.Read(buffer, used, (int)Math.Min(end - stream.Position, buffer.Length - used));
                if (count == 0) break;
                var start = 0;
                var total = used + count;
                int nl;
                while ((nl = Array.IndexOf(buffer, (byte)'\n', used, total - used)) >= 0)
                {
                    var line = buffer.AsMemory(start, nl - start);
                    if (state.Offset == 0 && line.Span.StartsWith(EncodingBom)) line = line[3..];
                    state.Offset += nl + 1 - start;
                    used = start = nl + 1;
                    if (skipPartial) { skipPartial = false; continue; }
                    try
                    {
                        using var doc = JsonDocument.Parse(line);
                        if (doc.RootElement.ValueKind == JsonValueKind.Object) state.Accept(doc.RootElement, latestQuotaTime);
                    }
                    catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or OverflowException) { }
                    if (state.IsSubagent || firstOnly) return;
                }
                used = total - start;
                if (used > 0 && start > 0) buffer.AsSpan(start, used).CopyTo(buffer);
            }
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    private static ReadOnlySpan<byte> EncodingBom => [0xEF, 0xBB, 0xBF];

    public SessionUsage? LatestUserTask() => _sessions.Values
        .Where(s => !s.IsSubagent && s.StartedAt != DateTimeOffset.MinValue)
        .OrderByDescending(s => s.StartedAt).ThenBy(s => s.Path, StringComparer.Ordinal).FirstOrDefault();
}

internal sealed class SessionUsage(string path)
{
    public string Path { get; } = path;
    public long Offset { get; set; }
    internal long SeenLength, WriteTicks, CreationTicks;
    internal byte[] Checkpoint = [];
    internal bool NeedsHistory;
    internal bool HasNativeTotals => _nativeChatUsage && _nativeTurnUsage;
    private readonly HashSet<string> _waitingCalls = new(StringComparer.Ordinal);
    private DateTimeOffset _chatUsageAt;
    public bool IsSubagent { get; private set; }
    public string SessionId { get; private set; } = System.IO.Path.GetFileNameWithoutExtension(path);
    public string? TurnId { get; private set; }
    public bool Reviewing { get; private set; }
    public DateTimeOffset StartedAt { get; private set; }
    public DateTimeOffset? FinishedAt { get; private set; }
    public DateTimeOffset LastEventAt { get; private set; }
    public DateTimeOffset UsageAt { get; private set; }
    public string TaskName { get; private set; } = "最新任务";
    public CodexTaskState State { get; private set; } = CodexTaskState.None;
    public long TurnTokens { get; private set; }
    public long ChatTokens { get; private set; }
    public long OutputTokens { get; private set; }
    public bool HasTurnUsage { get; private set; }
    public bool HasChatUsage { get; private set; }
    public QuotaWindows? Quota { get; private set; }
    public DateTimeOffset QuotaAt { get; private set; }
    private long _baselineTokens, _baselineOutput, _chatOutput;
    private bool _baselineKnown = true, _nativeTurnUsage, _nativeChatUsage;
    private readonly GenerationSpeedEstimator _generationSpeed = new();

    public void Accept(JsonElement root, DateTimeOffset? latestQuotaTime = null)
    {
        if (!root.TryGetProperty("payload", out var p) || p.ValueKind != JsonValueKind.Object) return;
        var top = Text(root, "type");
        if (top == "session_meta")
        {
            // First metadata in forked rollouts identifies a child; copied parent metadata must not undo it.
            IsSubagent |= Text(p, "thread_source") == "subagent" ||
                (p.TryGetProperty("source", out var src) && src.ValueKind == JsonValueKind.Object && src.TryGetProperty("subagent", out _));
            SessionId = Text(p, "id") ?? SessionId;
            return;
        }
        if (IsSubagent || !DateTimeOffset.TryParse(Text(root, "timestamp"), out var at)) return;
        LastEventAt = at > LastEventAt ? at : LastEventAt;
        var kind = Text(p, "type");
        if (kind == "task_started")
        {
            var id = Text(p, "turn_id");
            if (at < StartedAt || (id is not null && id == TurnId)) return;
            StartedAt = at;
            TurnId = id;
            FinishedAt = null;
            State = CodexTaskState.Running;
            TaskName = "最新任务";
            _baselineTokens = ChatTokens;
            _baselineOutput = _chatOutput;
            _baselineKnown = HasChatUsage || !NeedsHistory;
            TurnTokens = OutputTokens = 0;
            HasTurnUsage = false;
            _nativeTurnUsage = false;
            _waitingCalls.Clear();
            Reviewing = false;
            _generationSpeed.Begin(at, id);
        }
        else if (kind is "task_complete" or "turn_aborted" or "task_failed")
        {
            if (!BelongsToCurrent(p, at)) return;
            State = kind == "task_complete" ? CodexTaskState.Completed : CodexTaskState.Failed;
            FinishedAt = at;
        }
        else if (kind is "function_call" or "custom_tool_call")
        {
            if (!BelongsToCurrent(p, at) || FinishedAt is not null) return;
            var name = Text(p, "name") ?? Text(p, "tool_name") ?? "";
            if (name.Contains("request_user_input", StringComparison.OrdinalIgnoreCase))
                _waitingCalls.Add(Text(p, "call_id") ?? "");
            State = _waitingCalls.Count > 0 ? CodexTaskState.Waiting : CodexTaskState.Running;
        }
        else if (kind is "function_call_output" or "custom_tool_call_output")
        {
            if (!BelongsToCurrent(p, at) || FinishedAt is not null) return;
            if (_waitingCalls.Remove(Text(p, "call_id") ?? "") && _waitingCalls.Count == 0)
                State = CodexTaskState.Running;
        }

        if (kind is "entered_review_mode" or "exited_review_mode" && BelongsToCurrent(p, at))
            Reviewing = kind == "entered_review_mode";
        _generationSpeed.Accept(top, p, at);

        string? userText = null;
        if (kind == "user_message") userText = Text(p, "message");
        if (kind == "message" && Text(p, "role") == "user" && p.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array)
            userText = string.Join("\n", content.EnumerateArray().Select(item => Text(item, "text")).Where(s => s is not null));
        if (!string.IsNullOrWhiteSpace(userText))
        {
            var request = userText.LastIndexOf("## My request:", StringComparison.Ordinal);
            if (request >= 0) userText = userText[(request + 14)..];
            var title = userText.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault(line => !line.StartsWith('<') && !line.StartsWith('#') && !line.StartsWith("Image "));
            // Environment/context messages do not rename a task.
            if (title is not null && !userText.TrimStart().StartsWith("<environment_context>"))
                TaskName = title.Length > 80 ? title[..80] : title;
        }

        if (top == "token_usage_record")
        {
            if (StartedAt != default && !BelongsToCurrent(p, at)) return;
            if (at >= _chatUsageAt && p.TryGetProperty("thread_token_usage", out var thread) && Count(thread, "total_tokens") is { } chat)
            {
                _chatUsageAt = at;
                _nativeChatUsage = true; ChatTokens = chat; _chatOutput = Count(thread, "output_tokens") ?? _chatOutput; HasChatUsage = true;
            }
            if (at >= UsageAt && BelongsToCurrent(p, at) && p.TryGetProperty("turn_token_usage", out var turn) && Count(turn, "total_tokens") is { } total)
            {
                TurnTokens = total; OutputTokens = Count(turn, "output_tokens") ?? 0;
                HasTurnUsage = true; _nativeTurnUsage = true; UsageAt = at;
            }
        }
        if (kind == "token_count")
        {
            if (p.TryGetProperty("rate_limits", out var limits) && limits.ValueKind == JsonValueKind.Object &&
                (latestQuotaTime is null || at <= latestQuotaTime.Value) &&
                (at >= QuotaAt || QuotaAt > latestQuotaTime))
            {
                var quota = QuotaWindows.Parse(limits);
                if (quota.HasData) { Quota = quota; QuotaAt = at; }
            }
            if (_nativeChatUsage || at < _chatUsageAt || (StartedAt != default && !BelongsToCurrent(p, at))) return;
            if (p.TryGetProperty("info", out var info) && info.ValueKind == JsonValueKind.Object &&
                info.TryGetProperty("total_token_usage", out var total) && Count(total, "total_tokens") is { } count)
            {
                var output = Count(total, "output_tokens") ?? 0;
                // Older log formats can reset cumulative counters after compaction.
                if (count < ChatTokens) { _baselineKnown = false; HasTurnUsage = false; }
                _chatUsageAt = at;
                ChatTokens = count; _chatOutput = output; HasChatUsage = true;
                if (!_nativeTurnUsage && _baselineKnown && StartedAt != DateTimeOffset.MinValue && at >= StartedAt)
                {
                    TurnTokens = Math.Max(0, count - _baselineTokens);
                    OutputTokens = Math.Max(0, output - _baselineOutput);
                    HasTurnUsage = true; UsageAt = at;
                }
            }
        }
    }

    public double? AverageOutput(DateTimeOffset now)
    {
        // Keep the last measured estimate while tools run or the user is deciding.
        // Missing model timing is unknown, not a wall-clock fallback.
        return _generationSpeed.Rate;
    }
    private bool BelongsToCurrent(JsonElement p, DateTimeOffset at) =>
        StartedAt != DateTimeOffset.MinValue && at >= StartedAt &&
        (Text(p, "turn_id") is not { } id || TurnId is null || id == TurnId);
    private static string? Text(JsonElement p, string key) => p.ValueKind == JsonValueKind.Object &&
        p.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    private static long? Count(JsonElement p, string key) => p.ValueKind == JsonValueKind.Object &&
        p.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var result) && result >= 0 ? result : null;
}
