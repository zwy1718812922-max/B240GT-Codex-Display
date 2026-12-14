using System.Text.Json;

namespace B240GTControl;

internal sealed record QuotaWindow(double Remaining, DateTimeOffset? Reset);

internal sealed record QuotaWindows(QuotaWindow? FiveHour, QuotaWindow? Weekly)
{
    public bool HasData => FiveHour is not null || Weekly is not null;

    // Window position is not a duration: weekly-only accounts may use primary.
    // Do not infer duration from time until reset, or merge unrelated model limits.
    public static QuotaWindows Parse(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) return new(null, null);
        if (root.TryGetProperty("rate_limit", out var limits)) root = limits;
        if (root.ValueKind != JsonValueKind.Object) return new(null, null);
        QuotaWindow? five = null, week = null;
        foreach (var key in new[] { "primary_window", "secondary_window", "primary", "secondary" })
        {
            if (!root.TryGetProperty(key, out var item) || item.ValueKind != JsonValueKind.Object)
                continue;
            var used = Number(item, "used_percent", "usedPercent");
            var seconds = Number(item, "limit_window_seconds");
            var minutes = seconds is > 0 ? seconds / 60 : Number(item, "window_minutes", "windowMinutes");
            if (used is null || used < 0 || used > 100 || minutes is not (300 or 10080)) continue;
            DateTimeOffset? reset = null;
            var unix = Number(item, "reset_at", "resets_at", "resetsAt");
            if (unix is not null)
            {
                try { reset = DateTimeOffset.FromUnixTimeSeconds(checked((long)unix.Value)).ToLocalTime(); }
                catch (ArgumentOutOfRangeException) { }
                catch (OverflowException) { }
            }
            var window = new QuotaWindow(100 - used.Value, reset);
            if (minutes == 300) five ??= window;
            else week ??= window;
        }
        return new(five, week);
    }

    private static double? Number(JsonElement item, params string[] keys)
    {
        foreach (var key in keys)
            if (item.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number &&
                value.TryGetDouble(out var number) && double.IsFinite(number)) return number;
        return null;
    }
}
