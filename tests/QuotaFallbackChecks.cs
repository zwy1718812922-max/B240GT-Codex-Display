using B240GTControl;
using System.Net;
using System.Text.Json;

internal static class QuotaFallbackChecks
{
    public static void Run(Action<bool, string> check)
    {
        var root = Path.Combine(Path.GetTempPath(), "b240gt-quota-tests-" + Guid.NewGuid().ToString("N"));
        var sessions = Path.Combine(root, "sessions");
        var emptySessions = Path.Combine(root, "empty-sessions");
        Directory.CreateDirectory(sessions);
        Directory.CreateDirectory(emptySessions);
        try
        {
            ReaderRegressionChecks.Run(check, root);
            var origin = new DateTimeOffset(2026, 11, 20, 4, 0, 0, TimeSpan.Zero);
            var clock = new TestClock(origin);
            using var handler = new UsageHandler();
            using var client = new HttpClient(handler);
            var authPath = Path.Combine(root, "auth.json");
            var store = new CodexSnapshotStore(Path.Combine(root, "snapshot.json"));
            void WriteAuth() => File.WriteAllText(authPath, """{"tokens":{"access_token":"test-only"}}""");
            void Quota(string file, DateTimeOffset at, string data) => File.AppendAllText(
                Path.Combine(sessions, file), JsonSerializer.Serialize(new
                {
                    timestamp = at, type = "event_msg",
                    payload = new { type = "token_count", rate_limits = JsonSerializer.Deserialize<JsonElement>(data) }
                }) + "\n");
            CodexDataReader Reader(string? directory = null) => new(
                directory ?? sessions, authPath, client, clock, store);

            var oldAt = origin.AddDays(-3);
            var reset = origin.AddDays(-1).ToUnixTimeSeconds();
            Quota("old.jsonl", oldAt,
                JsonSerializer.Serialize(new { primary = new { used_percent = 28, window_minutes = 10080, resets_at = reset } }));
            var reader = Reader();
            var sample = reader.ReadSnapshot(false);
            check(sample.HasWeeklyQuota && sample.WeeklyRemaining == 72 && sample.UpdatedAt == oldAt,
                "Quota older than fifteen minutes remains available with its original timestamp");
            check(sample.WeeklyReset?.ToUnixTimeSeconds() == reset,
                "Passing the reset time does not invent a fresh quota or reset date");

            Quota("old.jsonl", oldAt.AddMinutes(1), "{}");
            Quota("old.jsonl", oldAt.AddMinutes(2), "null");
            Quota("old.jsonl", oldAt.AddMinutes(3),
                """{"primary":{"used_percent":"invalid","window_minutes":10080}}""");
            Quota("newer-empty.jsonl", origin, "{}");
            sample = reader.ReadSnapshot(false);
            check(sample.HasWeeklyQuota && sample.WeeklyRemaining == 72 && sample.UpdatedAt == oldAt,
                "Empty or malformed records in the same or a newer session preserve the last valid quota");

            var zeroAt = origin.AddHours(-1);
            Quota("newer-empty.jsonl", zeroAt,
                """{"primary":{"used_percent":100,"window_minutes":10080},"secondary":{"used_percent":40,"window_minutes":300}}""");
            sample = reader.ReadSnapshot(false);
            check(sample.HasWeeklyQuota && sample.WeeklyRemaining == 0 && sample.FiveHourRemaining == 60 &&
                sample.HasFiveHourQuota && sample.UpdatedAt == zeroAt,
                "A valid zero and both quota windows replace older data");
            Quota("touched-later.jsonl", origin.AddHours(-2),
                """{"primary":{"used_percent":1,"window_minutes":10080}}""");
            check(reader.ReadSnapshot(false).UpdatedAt == zeroAt,
                "Quota selection follows event time rather than file modification order");

            WriteAuth();
            handler.Body = """{"rate_limit":{"primary_window":{"used_percent":37,"limit_window_seconds":604800}}}""";
            sample = reader.ReadSnapshot();
            check(sample.WeeklyRemaining == 63 && sample.HasWeeklyQuota && !sample.HasFiveHourQuota &&
                sample.UpdatedAt == origin,
                "New valid live data replaces log data without merging obsolete window types");

            clock.Advance(TimeSpan.FromDays(1));
            handler.Status = HttpStatusCode.ServiceUnavailable;
            sample = reader.ReadSnapshot();
            check(sample.WeeklyRemaining == 63 && sample.HasWeeklyQuota && sample.UpdatedAt == origin,
                "Network failures retain live quota beyond the old forty-five-second expiry");
            handler.Status = HttpStatusCode.OK;
            foreach (var body in new[] { "{}", "{\"rate_limit\":null}", "{", "{\"rate_limit\":[]}" })
            {
                clock.Advance(TimeSpan.FromMinutes(1));
                handler.Body = body;
                sample = reader.ReadSnapshot();
                check(sample.WeeklyRemaining == 63 && sample.HasWeeklyQuota && sample.UpdatedAt == origin,
                    "Empty or malformed live response cannot clear a valid quota: " + body);
            }
            File.Delete(authPath);
            clock.Advance(TimeSpan.FromMinutes(1));
            check(reader.ReadSnapshot().WeeklyRemaining == 63,
                "Temporarily unavailable authentication preserves the last valid quota");

            WriteAuth();
            clock.Advance(TimeSpan.FromMinutes(2));
            handler.Body = """{"rate_limit":{"primary_window":{"used_percent":100,"limit_window_seconds":604800}}}""";
            sample = reader.ReadSnapshot();
            check(sample.HasWeeklyQuota && sample.WeeklyRemaining == 0 && sample.UpdatedAt == clock.GetUtcNow(),
                "Live refresh recovers automatically and accepts a genuine exhausted quota");

            clock.Advance(TimeSpan.FromMinutes(1));
            var logAt = clock.GetUtcNow();
            Quota("newer-empty.jsonl", logAt,
                """{"primary":{"used_percent":8,"window_minutes":10080}}""");
            handler.Status = HttpStatusCode.BadGateway;
            sample = reader.ReadSnapshot();
            check(sample.WeeklyRemaining == 92 && sample.UpdatedAt == logAt,
                "Older cached live data cannot override a newer valid log quota");

            store.Save(sample with { TotalTokens = 12345, TaskState = CodexTaskState.Running, ActiveTasks = 1 });
            File.SetLastWriteTimeUtc(Path.Combine(root, "snapshot.json"), origin.AddDays(-7).UtcDateTime);
            clock.Advance(TimeSpan.FromDays(2));
            var restarted = Reader(emptySessions);
            sample = restarted.ReadCachedQuota();
            check(sample.HasWeeklyQuota && sample.WeeklyRemaining == 92 && sample.UpdatedAt == logAt,
                "Startup displays saved quota before any session scan or network request");
            check(sample.TaskState == CodexTaskState.None && sample.TotalTokens == 0 && sample.SessionId is null,
                "Startup quota cache does not revive an old task or chat");
            sample = restarted.ReadSnapshot(false);
            check(sample.HasWeeklyQuota && sample.WeeklyRemaining == 92 && sample.UpdatedAt == logAt,
                "Restart restores saved quota even when no logs or recent snapshot heartbeat are available");
            check(sample.TaskState == CodexTaskState.None && sample.ActiveTasks == 0 &&
                sample.TotalTokens == 0 && sample.RoundTokens is null && sample.ChatTokenCount is null,
                "Restoring quota does not revive stale task state or token counts");
            check(Reader().ReadSnapshot(false).UpdatedAt == logAt,
                "Older session records cannot roll back the saved latest quota after restart");

            File.WriteAllText(Path.Combine(root, "snapshot.json"), "{");
            var noHistory = Reader(emptySessions);
            check(!noHistory.ReadCachedQuota().HasQuota, "Startup with no valid cache keeps quota unknown");
            sample = noHistory.ReadSnapshot(false);
            check(!sample.HasQuota && sample.ActiveQuotaLabel == "等待额度数据",
                "Without any valid history, missing data remains unknown rather than a fake zero");
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    private sealed class TestClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance(TimeSpan duration) => now += duration;
    }

    private sealed class UsageHandler : HttpMessageHandler
    {
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public string Body { get; set; } = "{}";
        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken) =>
            new(Status) { Content = new StringContent(Body) };
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(Send(request, cancellationToken));
    }
}
