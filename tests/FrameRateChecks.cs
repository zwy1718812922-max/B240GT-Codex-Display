using B240GTControl;

internal static class FrameRateChecks
{
    public static void Run(Action<bool, string> check)
    {
        var now = DateTimeOffset.UtcNow;
        var idle = new CodexSnapshot(0, null, 65, null, 0, 0, CodexTaskState.None, "", now, HasWeeklyQuota: true);
        var settings = new DashboardSettings(Theme: DashboardTheme.CelestialGold);
        var data = new DashboardDataState(idle, new SystemMetrics(0,0,0,0,0,TimeSpan.Zero), settings, null, "codex");
        var active = data with { Snapshot = idle with { TaskState = CodexTaskState.Running } };
        int Target(DashboardDataState state) => DisplayFramePacer.ChooseTarget(state, now, false);
        check(Target(data) == 3, "Idle animations run at 3 fps");
        check(Target(active) == 15, "Active adaptive target");
        check(Target(data with { Snapshot = idle with { TaskState = CodexTaskState.Waiting } }) == 8, "Waiting target");
        check(Target(data with { Snapshot = idle with { TaskState = CodexTaskState.Completed,
            PetActivity = PetActivityScene.Completed } }) == 8, "Recent completion stays animated");
        check(Target(data with { Snapshot = idle with { TaskState = CodexTaskState.Completed } }) == 3, "Old completion is idle");
        check(Target(active with { Settings = settings with { FrameRate = FrameRateMode.Efficient } }) == 3, "Efficient cap");
        check(Target(data with { Settings = settings with { FrameRate = FrameRateMode.Enhanced } }) == 20, "Enhanced cap");
        var still = settings with { FrameRate = FrameRateMode.Static };
        check(Target(active with { Settings = still }) == 0, "Force static");
        check(Target(data with { Settings = still with { PetPreviewAction = PetAction.Jump,
            PetPreviewUntilUtc = now.AddSeconds(2) } }) == 15, "Temporary preview stays visible");
        check(Target(data with { Settings = settings with { Theme = DashboardTheme.SolarChrome, ShowPet = false } }) == 0,
            "Static built-in artwork with hidden pet");
        var custom = data with { Settings = settings with { Theme = DashboardTheme.Custom, ShowPet = false },
            CustomTheme = new CustomThemeDocument() };
        check(Target(custom) == 0 && Target(custom with { Snapshot = active.Snapshot }) == 15, "Custom status spinner");
        custom.CustomTheme!.Elements.Add(new() { Animation = new() });
        check(Target(custom) == 3, "Custom animation remains live");

        var pace = new DisplayFramePacer();
        pace.Begin(active, now);
        check(pace.DelayMs(0, 50) == 17, "Rendering and USB cost are within the frame budget");
        check(pace.DelayMs(72, 122) == 11, "No accumulated timer drift");
        check(pace.DelayMs(140, 300) == 1 && pace.DelayMs(301, 350) >= 16, "Slow frames cause no catch-up burst");
        check(pace.DelayMs(80000, 80050) == 17, "Suspend rebases the deadline");
        for (var i=0; i<=30; i++) pace.Sent(2000d*i/30, 50);
        check(Math.Abs(pace.Actual-15) < .001, "Measure completed writes over two seconds");
        pace.Sent(20000, 90);
        check(pace.Actual == 0, "No stale measurement after sleep");
        for (var i=1; i<=16; i++) pace.Sent(20000+90*i, 70);
        check(pace.Begin(active, now) && pace.Target == 12, "Sustained load reduces target");
        for (var i=1; i<=36; i++) pace.Sent(22000+85*i, 35);
        check(pace.Begin(active, now) && pace.Target == 15, "Sustained recovery restores target");

        var gate = new StaticFrameGate();
        var color = new ColorOutputOptions(ColorCalibration.Default);
        byte[] frame = [1, 2, 3];
        check(gate.NeedsRender(data, color, 0) && gate.Changed(frame, data, color, 0), "Static first write");
        check(!gate.NeedsRender(data, color, 400) && !gate.Changed(frame, data, color, 450), "Suppress identical pixels");
        check(gate.NeedsRender(active, color, 500) && gate.NeedsRender(data, color with { TestPattern = true }, 500),
            "New data and calibration invalidate static content");
        frame[2] = 0;
        check(gate.Changed(frame, data, color, 500), "Detect changed pixels with reused buffer");
        check(gate.NeedsRender(data, color, 1250) && gate.Changed(frame, data, color, 1250), "Keepalive");
        gate.Reset();
        check(gate.Changed(frame, data, color, 1260), "Reconnect always sends the first frame");

        var path = Path.Combine(AppPaths.DataFolder, "legacy-frame-settings.json");
        File.WriteAllText(path, """{"Theme":21,"PetX":12,"PetY":23}""");
        var store = new DashboardSettingsStore(path);
        var old = store.Load();
        check(old.FrameRate == FrameRateMode.Adaptive && old.Theme == DashboardTheme.CelestialGold && old.PetX == 12,
            "Pre-4.9 preferences default to adaptive without migration");
        store.Save(old with { FrameRate = (FrameRateMode)42 });
        check(store.Load().FrameRate == FrameRateMode.Adaptive, "Unknown mode reset");
        var valid = """{"tag_name":"v4.10.0","draft":false,"prerelease":false}""";
        check(GitHubRelease.Parse(valid) > new Version(4,9,0), "Numerical version comparison");
        foreach (var bad in new[] { valid.Replace("false", "true"), valid.Replace("4.10.0", "beta") })
        {
            try { GitHubRelease.Parse(bad); throw new Exception("Accepted non-release"); }
            catch (InvalidDataException) { check(true, "Only stable version tags"); }
        }
    }

    public static void ThemeGallery(string folder)
    {
        Directory.CreateDirectory(folder);
        var now = DateTimeOffset.Now;
        var example = new CodexSnapshot(0, null, 72, now.AddDays(3).AddHours(8).AddMinutes(1), 186000, 1,
            CodexTaskState.Running, "重构显示主题", now, PetActivity: PetActivityScene.Working, HasWeeklyQuota: true,
            RoundTokens: 12800, ChatTokenCount: 186000, OutputTokensPerSecond: 42, TaskName: "重构显示主题");
        using var renderer = new DashboardRenderer();
        var pet = new PetRenderOptions(true, "codex", PetCatalog.DefaultX, PetCatalog.DefaultY, 100,
            PetActionMappings.Recommended, 100, 10, null, null);
        foreach (var entry in BuiltInThemeCatalog.All)
        {
            GifPreview.Write(Path.Combine(folder, entry.Theme + ".gif"), 24, 10, i =>
            {
                using var image = RasterImage.Load(renderer.RenderPng(example,
                    new SystemMetrics(0,0,0,0,0,TimeSpan.Zero), entry.Theme, i / 10d, pet: pet));
                using var small = image.Resize(264, 264);
                using var png = new MemoryStream();
                small.SaveAsPng(png);
                return png.ToArray();
            });
        }
    }
}
