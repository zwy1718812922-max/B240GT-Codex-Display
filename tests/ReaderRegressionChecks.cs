using System.Net;
using System.Text.Json;
using B240GTControl;

internal static class ReaderRegressionChecks
{
    public static void Run(Action<bool, string> check, string root)
    {
        var clock = new Clock(DateTimeOffset.UtcNow.AddMinutes(-1));
        var now = clock.GetUtcNow();
        using var handler = new Handler();
        using var client = new HttpClient(handler);
        var auth = Path.Combine(root, "fake-login");
        var store = new CodexSnapshotStore(Path.Combine(root, "shared.json"));
        string DirectoryFor(string name) => Directory.CreateDirectory(Path.Combine(root, name)).FullName;
        CodexDataReader Reader(string name, string? login = null) =>
            new(DirectoryFor(name), login ?? auth, client, clock, store);
        void Login(string id) => File.WriteAllText(auth,
            JsonSerializer.Serialize(new { tokens = new { account_id = id, access_token = "local-mock" } }));
        string Event(object payload, int seconds = 0, string type = "event_msg") =>
            JsonSerializer.Serialize(new { timestamp = now.AddSeconds(seconds), type, payload }) + "\n";
        string Started(string turn) => Event(new { type = "task_started", turn_id = turn });
        string Quota(int used, int seconds) => Event(new
        {
            type = "token_count", rate_limits = new { primary = new { used_percent = used, window_minutes = 10080 } }
        }, seconds);

        Login("first");
        var previous = Reader("account");
        var sessionFile = Path.Combine(DirectoryFor("account"), "current.jsonl");
        File.WriteAllText(sessionFile, Started("A") + Quota(45, -1));
        var first = previous.ReadSnapshot();
        store.Save(first);
        check(first.WeeklyRemaining == 63 && first.QuotaSource == "在线" && first.LastOnlineSuccessAt == now,
            "Online results retain their acquisition timestamp and source");
        Login("second");
        handler.Status = HttpStatusCode.ServiceUnavailable;
        var other = previous.ReadSnapshot();
        check(!other.HasQuota && other.LastOnlineError == "HTTP 503" && other.LastOnlineSuccessAt is null,
            "Switching accounts clears prior live quota and ignores unowned historical log data");
        var cold = Reader("account");
        check(!cold.ReadCachedQuota().HasQuota && !cold.ReadSnapshot().HasQuota,
            "Restart under a new account cannot restore the prior user's cached values");
        store.Save(other);
        check(!Reader("account").ReadSnapshot().HasQuota, "Account boundary survives a second restart");
        handler.Status = HttpStatusCode.OK;
        clock.Add(7);
        handler.BeforeSend = () => clock.Add(3);
        var recovered = previous.ReadSnapshot();
        check(recovered.UpdatedAt == clock.GetUtcNow() && recovered.LastOnlineError is null,
            "Sample time is recorded after the request returns, not at the start of the scan");
        handler.BeforeSend = null;
        store.Save(recovered);
        check(!Reader("new-root", Path.Combine(root, "other-login")).ReadCachedQuota().HasQuota,
            "An unrelated source root cannot inherit a cached quota");
        store.Save(recovered with { WeeklyRemaining = 130 });
        check(!Reader("empty").ReadCachedQuota().HasQuota, "Out-of-range stored percentages are rejected");
        store.Save(recovered with { UpdatedAt = clock.GetUtcNow().AddDays(1) });
        check(!Reader("empty").ReadCachedQuota().HasQuota, "A future snapshot cannot block valid updates");
        var ui = Reader("empty");
        ui.ReadCachedQuota();
        store.Save(recovered);
        check(ui.ReadPreviewSnapshot(store).WeeklyRemaining == 63, "Desktop observes the dashboard heartbeat");
        File.SetLastWriteTimeUtc(Path.Combine(root, "shared.json"), DateTime.UtcNow.AddSeconds(-22));
        File.Delete(auth);
        clock.Add(30);
        var fallback = ui.ReadPreviewSnapshot(store);
        check(fallback.HasWeeklyQuota && fallback.WeeklyRemaining == 63 && fallback.UpdatedAt == recovered.UpdatedAt,
            "When heartbeat and online data disappear the control window keeps its newest observed quota");
        Login("third");
        check(!ui.ReadCachedQuota().HasQuota, "Re-authentication as another user invalidates retained quota");
        var logs = DirectoryFor("tasks");
        var one = Path.Combine(logs, "user.jsonl");
        File.WriteAllText(one, Started("A") + Quota(10, 2));
        File.SetLastWriteTimeUtc(one, DateTime.UtcNow.AddDays(-1));
        for (int i = 0; i < 65; i++)
            File.WriteAllText(Path.Combine(logs, i + ".jsonl"), Event(new { thread_source = "subagent" }, 0, "session_meta"));
        var local = Reader("tasks", Path.Combine(root, "no-auth"));
        var current = local.ReadSnapshot(false);
        check(current.TurnId == "A" && current.WeeklyRemaining == 90 && current.LastLogAt == now.AddSeconds(2),
            "Subagent metadata is filtered before the candidate limit");
        File.WriteAllText(one, Started("B") + Quota(20, 3));
        check(local.ReadSnapshot(false).TurnId == "B", "Equal-length replacement invalidates the previous offset");
        File.AppendAllText(one, Event(new { type = "function_call", name = "functions.request_user_input", call_id = "q" }, 4, "response_item")
            + Event(new { type = "function_call_output", call_id = "foreign" }, 5, "response_item"));
        check(local.ReadSnapshot(false).TaskState == CodexTaskState.Waiting, "Unrelated tool outputs do not end a pending request");
        File.AppendAllText(one, Event(new { type = "function_call_output", call_id = "q" }, 6, "response_item")
            + Event(new { turn_id = "B", thread_token_usage = new { total_tokens = 5000 } }, 7, "token_usage_record")
            + Event(new { turn_id = "older", thread_token_usage = new { total_tokens = 2400 } }, 8, "token_usage_record")
            + Event(new { type = "entered_review_mode", turn_id = "B" }, 9));
        current = local.ReadSnapshot(false);
        check(current.ChatTokenCount == 5000 && current.TaskState == CodexTaskState.Running && current.PetActivity == PetActivityScene.Reviewing,
            "Only the corresponding call resumes work and older turns cannot replace totals");
        File.AppendAllText(one, Event(new { type = "task_complete", turn_id = "B" }, 10));
        check(local.ReadSnapshot(false).PetActivity == PetActivityScene.Completed, "Recent completion animates the pet");
        clock.Add(700);
        check(local.ReadSnapshot(false).PetActivity == PetActivityScene.NoTask, "An acknowledged completion yields to idle notifications after ten minutes");
        File.Move(one, Path.Combine(root, "archived.jsonl"));
        current = local.ReadSnapshot(false);
        check(current.TaskState == CodexTaskState.None && current.TurnId is null && current.WeeklyRemaining == 80,
            "Archiving removes stale task state without losing the last known quota");

        var mass = Path.Combine(DirectoryFor("large"), "large.jsonl");
        File.WriteAllText(mass, Event(new { id = "session" }, 0, "session_meta") +
            Event(new { type = "other", value = new string('z', 320000) }) +
            Started("tail") + Quota(36, 3) +
            Event(new { turn_id = "tail", turn_token_usage = new { total_tokens = 25 }, thread_token_usage = new { total_tokens = 4500 } }, 4, "token_usage_record"));
        var fast = Reader("large", Path.Combine(root, "large.no-auth")).ReadSnapshot(false);
        check(fast.SessionId == "session" && fast.TurnId == "tail" && fast.RoundTokens == 25 && fast.WeeklyRemaining == 64,
            "Cold tail loading retains the session header, latest turn and native counts");

        var historyFile = Path.Combine(DirectoryFor("history"), "history.jsonl");
        File.WriteAllText(historyFile, Event(new { id = "history" }, 0, "session_meta") +
            Event(new { type = "token_count", info = new { total_token_usage = new { total_tokens = 4500 } } }, -1) +
            Started("history-turn") + Event(new { type = "other", value = new string('z', 340000) }) +
            Event(new { type = "token_count", info = new { total_token_usage = new { total_tokens = 4600 } } }, 2) +
            Quota(36, 3));
        var history = Reader("history", Path.Combine(root, "history.no-auth"));
        var initial = history.ReadSnapshot(false);
        check(initial.WeeklyRemaining == 64, "Tail quota is usable while legacy baseline is reconstructed");
        File.AppendAllText(historyFile, Quota(37, 4));
        check(SpinWait.SpinUntil(() =>
        {
            var rebuilt = history.ReadSnapshot(false);
            return rebuilt.TurnId == "history-turn" && rebuilt.RoundTokens == 100 && rebuilt.WeeklyRemaining == 63;
        }, 3000), "Reconstruction restores legacy cumulative counts and catches concurrent appends");
        File.AppendAllText(historyFile, Quota(0, 5000) + Quota(38, 6));
        check(history.ReadSnapshot(false).WeeklyRemaining == 62,
            "A future log timestamp cannot suppress subsequent valid quota records");

        var unidentified = Reader("anonymous", Path.Combine(root, "anonymous.login"));
        File.WriteAllText(Path.Combine(DirectoryFor("anonymous"), "current.jsonl"), Quota(75, 1));
        check(unidentified.ReadSnapshot().WeeklyRemaining == 25, "A local quota can be shown without login");
        File.WriteAllText(Path.Combine(root, "anonymous.login"),
            JsonSerializer.Serialize(new { tokens = new { account_id = "known", access_token = "mock" } }));
        handler.Status = HttpStatusCode.ServiceUnavailable;
        check(!unidentified.ReadSnapshot().HasQuota, "A newly identified user cannot inherit anonymous quota");

        handler.Status = HttpStatusCode.OK;
        var blocked = Reader("blocked");
        using var pending = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var requests = 0;
        handler.BeforeSend = () => { Interlocked.Increment(ref requests); pending.Set(); release.Wait(4000); };
        blocked.ReadDashboardSnapshot(default);
        check(pending.Wait(3000), "Online refresh started in the background");
        File.WriteAllText(Path.Combine(DirectoryFor("blocked"), "x.jsonl"), Started("during"));
        var during = blocked.ReadDashboardSnapshot(default);
        var responsive = during.TurnId == "during" && requests == 1 && !during.HasQuota;
        release.Set();
        blocked.ReadSnapshot();
        check(responsive, "Local task updates continue during an in-flight request without duplicate requests");
        handler.BeforeSend = () => { requests++; clock.Add(8); throw new TaskCanceledException(); };
        clock.Add(20);
        blocked.ReadSnapshot();
        clock.Add(1);
        blocked.ReadSnapshot();
        check(requests == 2, "Backoff starts at completion of a slow request");

        using var entered = new ManualResetEventSlim();
        using var proceed = new ManualResetEventSlim();
        handler.BeforeSend = () => { entered.Set(); proceed.Wait(8000); };
        var config = new DashboardSettingsStore(Path.Combine(root, "pump-settings.json"));
        var settings = new DashboardSettings(Theme: DashboardTheme.WarmPaper, FollowCodexPet: false);
        config.Save(settings);
        var testPump = new DashboardDataPump(Reader("pump"), new SystemMetricsCollector(), config, new CustomThemeStore(),
            new CodexPetSelectionReader(DirectoryFor("pets")), new DashboardDataState(first,
                new SystemMetrics(0, 0, 0, 0, 0, TimeSpan.Zero), settings, null, "codex"),
                new CodexSnapshotStore(Path.Combine(root, "pump-snapshot.json")));
        try
        {
            testPump.Start();
            check(entered.Wait(3000), "The dashboard initiated its isolated network request");
            config.Save(settings with { Theme = DashboardTheme.NeonReactor, PetAvatarId = "dewey" });
            File.WriteAllText(Path.Combine(DirectoryFor("pump"), "task.jsonl"), Started("live"));
            check(SpinWait.SpinUntil(() =>
                testPump.Current.Settings.Theme == DashboardTheme.NeonReactor &&
                testPump.Current.ActivePetId == "dewey" && testPump.Current.Snapshot.TurnId == "live", 4500),
                "A blocked online refresh cannot delay theme, pet and local turn updates");
        }
        finally
        {
            proceed.Set();
            testPump.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
        public void Add(int seconds) => now = now.AddSeconds(seconds);
    }
    private sealed class Handler : HttpMessageHandler
    {
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public Action? BeforeSend { get; set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            BeforeSend?.Invoke();
            return Task.FromResult(new HttpResponseMessage(Status)
            {
                Content = new StringContent("""{"rate_limit":{"primary_window":{"used_percent":37,"limit_window_seconds":604800}}}""")
            });
        }
    }
}
