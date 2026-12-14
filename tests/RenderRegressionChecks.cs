using System.Globalization;
using System.Text.Json;
using B240GTControl;

internal static class RenderRegressionChecks
{
    public static void Run(Action<bool, string> check)
    {
        var root = Directory.CreateTempSubdirectory("b240gt-render-checks-");
        try
        {
            foreach (var (n, expected) in new[] { (0d, "0%"), (.5, "1%"), (1.5, "2%"), (62.5, "63%"), (99.5, "100%") })
                check(WeeklyThemes.PercentText(true, n) == expected && $"{WeeklyThemes.RoundPercent(n)}%" == expected,
                    $"All quota surfaces agree at {n}%");
            check(WeeklyThemes.PercentText(false, 0) == "--%", "Missing quota remains distinct from zero");
            check(WeeklyThemes.Normalize(DashboardTheme.Liquid) == DashboardTheme.WarmPaper &&
                BuiltInThemeCatalog.All.All(t => WeeklyThemes.Normalize(t.Theme) == t.Theme) &&
                BuiltInThemeCatalog.All.Select(t => t.Theme).Distinct().Count() == BuiltInThemeCatalog.Count,
                "Only the current registered themes are selected, legacy themes migrate");
            check((int)DashboardTheme.Custom == 7 && (int)DashboardTheme.WarmPaper == 17 &&
                (int)DashboardTheme.CelestialGold == 21, "Saved numeric theme IDs remain stable");
            CheckPets(root.FullName, check);
            CheckMarquee(check);
            CheckThemes(root.FullName, check);
        }
        finally { root.Delete(true); }
    }

    private static void CheckPets(string root, Action<bool, string> check)
    {
        var pets = Path.Combine(root, "pets");
        void Manifest(string id, object version)
        {
            var directory = Directory.CreateDirectory(Path.Combine(pets, id));
            File.WriteAllText(Path.Combine(directory.FullName, "pet.json"), JsonSerializer.Serialize(new
            {
                id, displayName = id, spritesheetPath = "sheet.webp", spriteVersionNumber = version
            }));
            File.WriteAllText(Path.Combine(directory.FullName, "sheet.webp"), "metadata-only");
        }
        Manifest("old", 1);
        Manifest("invalid-version", "2");
        Manifest("invalid-array", new[] { 2 });
        Manifest("valid", 2);
        var dir = Directory.CreateDirectory(Path.Combine(pets, "not-object"));
        File.WriteAllText(Path.Combine(dir.FullName, "pet.json"), "[]");
        var custom = PetCatalog.DiscoverAvailable(pets).Where(p => !PetCatalog.IsBuiltIn(p.Id)).ToList();
        check(custom.Count == 1 && custom[0].Id == "custom:valid",
            "A bad pet manifest does not hide valid pets or abort discovery");
        check(PetAnimationCatalog.Scenes.Any(s => s.Scene == PetActivityScene.Starting) &&
            PetAnimationCatalog.Scenes.Any(s => s.Scene == PetActivityScene.Reviewing),
            "Starting and review events have configurable pet actions");

        foreach (var action in new[] { PetAction.Working, PetAction.LookAround, PetAction.Jump, PetAction.SmartIdle })
        foreach (var speed in new[] { 100, 200 })
        foreach (var days in new[] { 13, 30, 90 })
        {
            var cycle = PetAnimationCatalog.CycleSeconds(action);
            var start = days * 86400d;
            var wraps = Math.Floor(start * speed / 100d / cycle);
            var phase = start - wraps * cycle * 100d / speed;
            var frames = new HashSet<(int, int)>();
            for (var n = 0; n < 40; n++)
            {
                // Sample inside frames to avoid floating-point noise at exact millisecond boundaries.
                var dt = n * .101 + .00325;
                var frame = PetAnimationCatalog.Resolve(action, start + dt, speed);
                var equivalent = PetAnimationCatalog.Resolve(action, phase + dt, speed);
                if (frame != equivalent) throw new InvalidOperationException($"Uptime changed phase of {action} at {days} d / {speed}%");
                frames.Add((frame.Row, frame.Column));
            }
            check(frames.Count > 1, $"{action} advances at {days} d / {speed}%");
        }
    }

    private static void CheckMarquee(Action<bool, string> check)
    {
        static string Clip(string s)
        {
            var points = StringInfo.ParseCombiningCharacters(s);
            return points.Length <= 10 ? s : s[..points[10]];
        }
        var value = "abcdefghijklmnop";
        var initial = DashboardRenderer.MarqueeLines(value, 0, Clip);
        var later = DashboardRenderer.MarqueeLines(value, 4, Clip);
        check(initial.First == "abcdefghij" && later.First == "ghijklmnop", "One-line overflow reveals the trailing six characters");
        var two = DashboardRenderer.MarqueeLines(value, 4, Clip, Clip);
        check(two.First + two.Second == value, "Short two-line titles remain stationary and complete");
        var longText = "abcdefghijklmnopqrstuvw";
        var longPair = DashboardRenderer.MarqueeLines(longText, 3, Clip, Clip);
        check(longPair.First + longPair.Second == longText.Substring(3, 20), "Both moving lines share a continuous offset");
        var unicode = DashboardRenderer.MarqueeLines("👨‍👩‍👦á中文12345678", 2.5, Clip);
        check(unicode.First.StartsWith("á中文", StringComparison.Ordinal), "Scrolling does not split an emoji or combining sequence");
    }

    private static void CheckThemes(string root, Action<bool, string> check)
    {
        var examples = Path.Combine(AppContext.BaseDirectory, "theme-kit", "examples");
        var sample = new CodexSnapshot(0, null, 0, null, 0, 0, CodexTaskState.None, "title", DateTimeOffset.Now);
        var metrics = new SystemMetrics(0, 0, 0, 0, 0, TimeSpan.Zero);
        using var renderer = new DashboardRenderer();
        foreach (var name in new[] { "watercolor-ink.b240gt-theme", "terminal-matrix-v3.json", "neon-grid.json" })
        {
            var path = Path.Combine(examples, name);
            string? assetRoot;
            using (var preview = CustomThemeStore.OpenPreview(path))
            {
                assetRoot = preview.Document.AssetRoot;
                if (assetRoot is not null)
                    check(Path.GetFullPath(assetRoot).StartsWith(Path.GetFullPath(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase) &&
                        !Path.GetFullPath(assetRoot).StartsWith(AppPaths.ThemesFolder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase),
                        "Packaged preview uses a temporary workspace");
                byte[] Frame(CodexSnapshot snapshot) => renderer.Render(snapshot, metrics, DashboardTheme.Custom, 0, preview.Document);
                var absent = Frame(sample);
                var week = Frame(sample with { HasWeeklyQuota = true });
                var both = Frame(sample with { HasWeeklyQuota = true, HasFiveHourQuota = true });
                check(!absent.SequenceEqual(week) && !week.SequenceEqual(both), name + ": unknown windows differ from real 0%");
                var waiting = Frame(sample with { TaskState = CodexTaskState.Waiting });
                var failed = Frame(sample with { TaskState = CodexTaskState.Failed });
                check(!waiting.SequenceEqual(failed) && !absent.SequenceEqual(waiting) && !absent.SequenceEqual(failed),
                    name + ": waiting, failure and idle produce different frames");
            }
            if (assetRoot is not null)
                check(!Directory.Exists(assetRoot), "Preview extraction is discarded on dispose");
        }
        var store = new CustomThemeStore(Path.Combine(root, "installed"));
        var package = Path.Combine(examples, "watercolor-ink.b240gt-theme");
        var installed = store.Import(package);
        var original = File.GetLastWriteTimeUtc(installed.FullPath);
        using (var preview = CustomThemeStore.OpenPreview(package))
            check(preview.Document.AssetRoot != installed.Document.AssetRoot, "Repeated package preview uses other assets");
        check(File.GetLastWriteTimeUtc(installed.FullPath) == original && store.ListInstalled().Count == 1,
            "Explicit import remains intact after a preview");
    }
}
