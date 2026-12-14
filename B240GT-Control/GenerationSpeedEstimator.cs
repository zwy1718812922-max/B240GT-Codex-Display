using System.Text.Json;

namespace B240GTControl;

// Timing is available only at completed output boundaries, not for each streamed token.
// Pair response output counts with model-item timing; never divide by the task's wall clock.
internal sealed class GenerationSpeedEstimator
{
    private DateTimeOffset _turnStart;
    private readonly List<(DateTimeOffset Start, DateTimeOffset End)> _segments = [];
    private string? _turnId;
    private long _output;
    private double _seconds;
    private readonly HashSet<string> _responses = new(StringComparer.Ordinal);
    public double? Rate => _seconds > 0 ? _output / _seconds : null;

    public void Begin(DateTimeOffset at, string? turnId)
    {
        _turnStart = at; _turnId = turnId;
        _segments.Clear(); _output = 0; _seconds = 0; _responses.Clear();
    }

    public void Accept(string? top, JsonElement p, DateTimeOffset at)
    {
        if (_turnStart == default || at < _turnStart ||
            (Text(p, "turn_id") is { } id && _turnId is not null && id != _turnId)) return;
        var kind = Text(p, "type");
        if (kind == "item_completed" && p.TryGetProperty("item", out var item) &&
            Text(item, "type") is "Reasoning" or "AgentMessage" &&
            Milliseconds(p, "started_at_ms") is { } start && Milliseconds(p, "completed_at_ms") is { } end &&
            end > start && start >= _turnStart && end <= at.AddSeconds(5))
        {
            _segments.Add((start, end));
        }
        // A generated tool call ends argument generation. Its output arrives after
        // arbitrary execution time, so never bridge from it to the next model item.
        if (top == "response_item" && kind is ("function_call" or "custom_tool_call") &&
            _segments.Count > 0 && at > _segments[^1].End)
            _segments.Add((_segments[^1].End, at));
        if (top != "token_usage_record") return;
        var responseId = Text(p, "response_id");
        // Without an attributable response, matching counts to timing would be speculative.
        if (responseId is not null && !_responses.Add(responseId)) return;
        var duration = 0d;
        var countedThrough = _turnStart;
        foreach (var segment in _segments.OrderBy(s => s.Start))
        {
            if (segment.End <= countedThrough || segment.End > at.AddSeconds(5)) continue;
            var from = segment.Start > countedThrough ? segment.Start : countedThrough;
            duration += (segment.End - from).TotalSeconds;
            countedThrough = segment.End;
        }
        if (responseId is not null && duration >= .1 &&
            p.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object &&
            usage.TryGetProperty("output_tokens", out var count) && count.ValueKind == JsonValueKind.Number &&
            count.TryGetInt64(out var tokens) && tokens >= 0)
        {
            _output += tokens;
            _seconds += duration;
        }
        _segments.Clear();
    }

    private static string? Text(JsonElement p, string key) => p.ValueKind == JsonValueKind.Object &&
        p.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static DateTimeOffset? Milliseconds(JsonElement p, string key)
    {
        if (!p.TryGetProperty(key, out var v) || v.ValueKind != JsonValueKind.Number || !v.TryGetInt64(out var n)) return null;
        try { return DateTimeOffset.FromUnixTimeMilliseconds(n); }
        catch (ArgumentOutOfRangeException) { return null; }
    }
}
