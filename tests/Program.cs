using System.Text.Json;
using B240GTControl;

using var dataScope = new TestDataScope();

if (args.FirstOrDefault() == "--usage-check")
{
    var usage = new SessionUsageTracker().Read(args[1]);
    Console.WriteLine(JsonSerializer.Serialize(new { usage.TurnTokens, usage.ChatTokens,
        EstimatedTokensPerSecond = usage.AverageOutput(DateTimeOffset.Now),
        PreviousWallClockRate = usage.OutputTokens / Math.Max(1, ((usage.FinishedAt ?? DateTimeOffset.Now) - usage.StartedAt).TotalSeconds) }));
    return;
}

if (args.FirstOrDefault() == "--theme-preview-ui")
{
    ThemePreviewUiChecks.Run();
    return;
}

if (args.FirstOrDefault() == "--calibration-ui")
{
    CalibrationUiChecks.Run(args[1]);
    return;
}

if (args is ["--theme-gallery", var galleryFolder])
{
    FrameRateChecks.ThemeGallery(galleryFolder);
    return;
}

var checks = 0;
void Check(bool condition, string name)
{
    if (!condition) throw new Exception(name);
    checks++;
}
QuotaWindows Parse(string json)
{
    using var doc = JsonDocument.Parse(json);
    return QuotaWindows.Parse(doc.RootElement);
}
var week = Parse("""{"rate_limit":{"primary_window":{"used_percent":23,"limit_window_seconds":604800}}}""");
Check(week.FiveHour is null && week.Weekly?.Remaining == 77, "Weekly-only primary without reset");
var five = Parse("""{"primary":{"used_percent":100,"window_minutes":300,"resets_at":1793300000}}""");
Check(five.FiveHour?.Remaining == 0 && five.Weekly is null, "Exhausted five-hour log window");
var both = Parse("""{"primary":{"used_percent":10,"window_minutes":10080},"secondary":{"used_percent":35,"window_minutes":300}}""");
Check(both.FiveHour?.Remaining == 65 && both.Weekly?.Remaining == 90, "Swapped window order");
Check(!Parse("""{"primary":{"used_percent":20,"resets_at":1793300000}}""").HasData, "No guessing duration from reset");
Check(!Parse("""{"primary":{"window_minutes":300}}""").HasData, "Missing percentage is unknown");
Check(!Parse("""{"primary":{"used_percent":"oops","window_minutes":300}}""").HasData, "Malformed percentage");
Check(!Parse("""{"primary":{"used_percent":-1,"window_minutes":300}}""").HasData, "Negative percentage");
Check(!Parse("""{"primary":{"used_percent":101,"window_minutes":300}}""").HasData, "Percentage above 100");
Check(!Parse("""{"primary":{"used_percent":20,"window_minutes":60}}""").HasData, "Unknown duration");
Check(!Parse("null").HasData && !Parse("[]").HasData, "Non-object payloads");
Check(!Parse("""{"rate_limit":null,"additional_rate_limits":[{"rate_limit":{"primary_window":{"used_percent":20,"limit_window_seconds":18000}}}]}""").HasData,
    "Do not mix unrelated model quotas");
Check(Parse("""{"secondary":{"usedPercent":25,"windowMinutes":10080,"resetsAt":1e30}}""").Weekly is { Remaining: 75, Reset: null }, "Invalid reset preserves valid quota");
var now = DateTimeOffset.Now;
QuotaFallbackChecks.Run(Check);
RuntimeChecks.Run(Check);
FrameRateChecks.Run(Check);
RenderRegressionChecks.Run(Check);
var snapshot = new CodexSnapshot(65, now.AddHours(3), 90, now.AddDays(4), 1234, 1,
    CodexTaskState.Running, "正在构建新的显示体验", now, HasFiveHourQuota: true, HasWeeklyQuota: true);
Check(snapshot.PreferFiveHour && snapshot.ActiveRemaining == 65, "Both windows choose limiting quota");
Check((snapshot with { WeeklyRemaining = 12 }).ActiveQuotaLabel == "5 小时额度", "Five-hour account type has priority");
Check(!(snapshot with { HasFiveHourQuota = false }).PreferFiveHour, "Weekly-only selection");
Check(!(snapshot with { HasFiveHourQuota = false, HasWeeklyQuota = false }).HasQuota, "Unknown distinct from exhausted");
Check(JsonSerializer.Deserialize<CodexSnapshot>(JsonSerializer.Serialize(snapshot)) == snapshot, "Snapshot cache round trip");
var publishing = new SnapshotPublicationPolicy();
var tick = System.Diagnostics.Stopwatch.GetTimestamp();
long Later(int seconds) => tick + seconds * System.Diagnostics.Stopwatch.Frequency;
Check(publishing.ShouldPublish(snapshot, tick), "First snapshot publishes immediately");
publishing.Published(snapshot, tick);
Check(!publishing.ShouldPublish(snapshot with { UpdatedAt = now.AddSeconds(2) }, Later(2)), "Clock-only changes do not rewrite the snapshot");
Check(publishing.ShouldPublish(snapshot with { RoundTokens = 123 }, Later(2)), "Token changes publish immediately");
Check(publishing.ShouldPublish(snapshot with { TaskState = CodexTaskState.Completed }, Later(2)), "Task state changes publish immediately");
Check(publishing.ShouldPublish(snapshot, Later(10)), "Unchanged snapshot refreshes its heartbeat after ten seconds");

JsonElement Event(string kind, object payload, int seconds) => JsonSerializer.SerializeToElement(new
    { timestamp = now.AddSeconds(seconds), type = kind, payload });
void Send(SessionUsage state, string type, int time, string? id = "turn-a") =>
    state.Accept(Event("event_msg", new { type, turn_id = id }, time));
void Usage(SessionUsage state, long round, long chat, long output, int time, string id = "turn-a") =>
    state.Accept(Event("token_usage_record", new { turn_id = id,
        turn_token_usage = new { total_tokens = round, output_tokens = output },
        thread_token_usage = new { total_tokens = chat, output_tokens = output + 100 } }, time));
var session = new SessionUsage("latest.jsonl");
Send(session, "task_started", 0);
session.Accept(Event("response_item", new { type = "message", role = "user",
    content = new[] { new { type = "input_text", text = "重构显示主题" } } }, 1));
Usage(session, 12800, 186000, 420, 10);
Check(session.TurnTokens == 12800 && session.ChatTokens == 186000 && session.TaskName == "重构显示主题", "Native per-turn and per-chat counts");
Check(session.AverageOutput(now.AddSeconds(10)) is null, "Missing generation timing does not invent speed from task wall time");
Usage(session, 12800, 186000, 420, 10);
Check(session.TurnTokens == 12800, "Repeated cumulative events do not double count");
session.Accept(Event("response_item", new { type = "function_call", name = "functions.request_user_input", call_id = "wait-1" }, 11));
Check(session.State == CodexTaskState.Waiting, "Waiting state");
Send(session, "task_complete", 12, "older-turn");
Check(session.State == CodexTaskState.Waiting, "Old completion cannot finish latest turn");
Send(session, "task_complete", 20);
Check(session.State == CodexTaskState.Completed && session.AverageOutput(now.AddDays(1)) is null, "Missing timing remains unknown after completion");
Send(session, "task_started", 30, "turn-b");
Check(!session.HasTurnUsage && session.ChatTokens == 186000, "New turn clears round only");
Send(session, "turn_aborted", 31, "turn-b");
Check(session.State == CodexTaskState.Failed, "Abort state");

var child = new SessionUsage("child.jsonl");
child.Accept(Event("session_meta", new { id = "child", thread_source = "subagent" }, 0));
child.Accept(Event("session_meta", new { id = "parent", thread_source = "user" }, 1));
Send(child, "task_started", 50);
Check(child.IsSubagent, "Inherited metadata cannot turn a subagent into a user task");

var legacy = new SessionUsage("legacy.jsonl");
void LegacyUsage(long total, long output, int at) => legacy.Accept(Event("event_msg", new { type = "token_count",
    info = new { total_token_usage = new { total_tokens = total, output_tokens = output } } }, at));
LegacyUsage(1000, 100, 0);
Send(legacy, "task_started", 1);
LegacyUsage(1500, 200, 11);
Check(legacy.TurnTokens == 500 && legacy.OutputTokens == 100, "Legacy cumulative delta");
LegacyUsage(1500, 200, 12);
Check(legacy.TurnTokens == 500, "Duplicate legacy counts");
Check(WeeklyThemes.IsAvailable(snapshot with { HasFiveHourQuota = false }), "Weekly-only themes available");
Check(!WeeklyThemes.IsAvailable(snapshot), "Dual-window accounts require deferred five-hour themes");
Check(!WeeklyThemes.IsAvailable(snapshot with { HasWeeklyQuota = false, HasFiveHourQuota = false }), "Missing quota unavailable");

var testDir = Path.Combine(Path.GetTempPath(), "b240gt-tests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(testDir);
try
{
    var a = Path.Combine(testDir, "a.jsonl"); var b = Path.Combine(testDir, "b.jsonl");
    var startA = Event("event_msg", new { type = "task_started", turn_id = "a" }, 0).GetRawText();
    var startB = Event("event_msg", new { type = "task_started", turn_id = "b" }, 10).GetRawText();
    File.WriteAllText(a, startA + "\n"); File.WriteAllText(b, startB[..20]);
    var tracker = new SessionUsageTracker(); tracker.Read(a); tracker.Read(b);
    Check(tracker.LatestUserTask()?.Path == a, "Partial final line is not consumed");
    File.AppendAllText(b, startB[20..] + "\n"); tracker.Read(b);
    File.AppendAllText(a, Event("event_msg", new { type = "task_complete", turn_id = "a" }, 50).GetRawText() + "\n");
    tracker.Read(a);
    Check(tracker.LatestUserTask()?.Path == b, "Older task finishing does not steal focus");
    Check(tracker.Read(b).State == CodexTaskState.Running, "Unchanged file retains state");
    var quotaFile = Path.Combine(testDir, "quota.jsonl");
    File.WriteAllText(quotaFile, Event("event_msg", new { type = "token_count",
        rate_limits = new { primary = new { used_percent = 28, window_minutes = 10080 } } }, 0).GetRawText() + "\n");
    Check(tracker.Read(quotaFile).Quota?.Weekly?.Remaining == 72, "Session quota ingestion");
    var bomFile = Path.Combine(testDir, "bom.jsonl");
    File.WriteAllText(bomFile, startB + "\r\n", new System.Text.UTF8Encoding(true));
    Check(tracker.Read(bomFile).State == CodexTaskState.Running, "UTF8 BOM and CRLF session ingestion");
    Usage(session, 100, 190000, 10, 32, "turn-b");
    session.Accept(Event("event_msg", new { type = "token_count", info = new { total_token_usage = new { total_tokens = 200, output_tokens = 20 } } }, 33));
    Check(session.ChatTokens == 190000 && session.TurnTokens == 100, "Legacy events cannot overwrite canonical native counts");

    var config = Path.Combine(testDir, "config.toml");
    var global = Path.Combine(testDir, ".codex-global-state.json");
    File.WriteAllText(config, "[desktop]\nselected-avatar-id = \"dewey\"\n");
    var selection = new CodexPetSelectionReader(testDir);
    Check(selection.ReadSelectedAvatarId() == "dewey", "Pet follows desktop config");
    File.WriteAllText(global, "{\"electron-persisted-atom-state\":{\"selected-avatar-id\":\"custom:my-pet\"}}");
    Check(selection.ReadSelectedAvatarId() == "custom:my-pet", "Selected custom pet takes precedence");
    File.WriteAllText(global, "{");
    File.SetLastWriteTimeUtc(global, DateTime.UtcNow.AddSeconds(1));
    Check(selection.ReadSelectedAvatarId() == "custom:my-pet", "Partial settings write preserves selected pet");
    File.WriteAllText(global, "{\"electron-persisted-atom-state\":{\"selected-avatar-id\":\"hoots\"}}");
    File.SetLastWriteTimeUtc(global, DateTime.UtcNow.AddSeconds(2));
    Check(selection.ReadSelectedAvatarId() == "hoots", "Pet changes on next refresh without restart");
    Check(PetActionMappings.Recommended.For(PetActivityScene.Working) == PetAction.Working &&
        PetActionMappings.Recommended.For(PetActivityScene.WaitingForInput) == PetAction.Waiting &&
        PetActionMappings.Recommended.For(PetActivityScene.Completed) == PetAction.Jump &&
        PetActionMappings.Recommended.For(PetActivityScene.Failed) == PetAction.Failed, "Task states select pet actions");
}
finally { Directory.Delete(testDir, true); }

if (args.Length > 0)
{
    Directory.CreateDirectory(args[0]);
    using var renderer = new DashboardRenderer();
    var themes = new[] { DashboardTheme.WarmPaper, DashboardTheme.NeonReactor, DashboardTheme.SolarChrome,
        DashboardTheme.AzureMountains, DashboardTheme.CelestialGold };
    var metrics = new SystemMetrics(0, 0, 0, 0, 0, TimeSpan.Zero);
    var petId = new CodexPetSelectionReader().ReadSelectedAvatarId();
    Console.WriteLine("Preview pet: " + PetCatalog.DisplayName(petId));
    var pet = new PetRenderOptions(true, petId, PetCatalog.DefaultX, PetCatalog.DefaultY, 100,
        PetActionMappings.Recommended, 100, 10, null, null);
    snapshot = snapshot with { HasFiveHourQuota = false, WeeklyRemaining = 72, WeeklyReset = now.AddDays(3).AddHours(8).AddMinutes(1),
        RoundTokens = 12800, ChatTokenCount = 186000, OutputTokensPerSecond = 42, TaskName = "重构显示主题",
        PetActivity = PetActivityScene.Working };
    foreach (var theme in themes)
    {
        File.WriteAllBytes(Path.Combine(args[0], theme + ".png"), renderer.RenderPng(snapshot, metrics, theme, 1.5, pet: pet));
        foreach (var amount in new[] { 0, 9, 100 })
            File.WriteAllBytes(Path.Combine(args[0], $"{theme}-{amount}.png"), renderer.RenderPng(snapshot with
                { WeeklyRemaining = amount, TaskName = "这是一条用于验证长任务标题安全截断的测试任务名称", RoundTokens = 98765432, ChatTokenCount = 9876543210 }, metrics, theme, 0, pet: pet));
        File.WriteAllBytes(Path.Combine(args[0], theme + "-unknown.png"), renderer.RenderPng(snapshot with
            { HasWeeklyQuota = false, RoundTokens = null, ChatTokenCount = null, OutputTokensPerSecond = null }, metrics, theme, 0, pet: pet));
    }
    foreach (var state in new[] { CodexTaskState.None, CodexTaskState.Waiting, CodexTaskState.Completed, CodexTaskState.Failed })
    {
        var activity = state switch { CodexTaskState.Waiting => PetActivityScene.WaitingForInput,
            CodexTaskState.Completed => PetActivityScene.Completed, CodexTaskState.Failed => PetActivityScene.Failed, _ => PetActivityScene.NoTask };
        File.WriteAllBytes(Path.Combine(args[0], $"state-{state}.png"), renderer.RenderPng(snapshot with { TaskState = state, PetActivity = activity },
            metrics, DashboardTheme.WarmPaper, 1.5, pet: pet));
    }
    Check(true, "Rendered five themes with current user pet and edge states");
    using var petA = RasterImage.Load(renderer.RenderPng(snapshot, metrics, DashboardTheme.WarmPaper, 1.5, pet: pet with { AvatarId = "codex" }));
    using var petB = RasterImage.Load(renderer.RenderPng(snapshot, metrics, DashboardTheme.WarmPaper, 1.5, pet: pet with { AvatarId = "dewey" }));
    var insideChanges = 0; var outsideChanges = 0;
    for (var y = 0; y < 480; y++) for (var x = 0; x < 480; x++)
        if (petA[x, y] != petB[x, y])
        { if (x >= pet.X && x < pet.X + 104 && y >= pet.Y && y < pet.Y + 113) insideChanges++; else outsideChanges++; }
    Check(insideChanges > 100 && outsideChanges == 0, "Changing pet changes only the pet area, never theme artwork");
    petB.SaveAsPng(Path.Combine(args[0], "pet-switch-Dewey.png"));
    if (args.Length > 1)
    {
        var sources = new[] { "approved-warm-paper", "variant-neon-reactor", "variant-solar-chrome", "variant-azure-mountains", "variant-celestial-gold" };
        using var gallery = new RasterImage(960, 480 * themes.Length);
        for (var i = 0; i < themes.Length; i++)
        {
            using var source = RasterImage.Load(Path.Combine(args[1], sources[i] + ".png"));
            using var reference = source.Resize(480, 480);
            using var actual = RasterImage.Load(Path.Combine(args[0], themes[i] + ".png"));
            gallery.Draw(c =>
            {
                c.DrawImage(reference, new Point(0, i * 480), 1f);
                c.DrawImage(actual, new Point(480, i * 480), 1f);
            });
        }
        gallery.SaveAsPng(Path.Combine(args[0], "reference-vs-render.png"));
    }
}
CalibrationChecks.Run(Check, args.FirstOrDefault());
JadeThemeChecks.Run(Check, args.FirstOrDefault());
CelestialMotionChecks.Run(Check, args.FirstOrDefault());
NeonMotionChecks.Run(Check, args.FirstOrDefault());
GenerationSpeedChecks.Run(Check);
TaskRotationChecks.Run(Check);
QuotaCenterChecks.Run(Check, args.FirstOrDefault());
Console.WriteLine($"PASS: {checks} checks");

