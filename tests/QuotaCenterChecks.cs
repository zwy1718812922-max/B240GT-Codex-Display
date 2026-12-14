using B240GTControl;
using System.Reflection;

internal static class QuotaCenterChecks
{
    public static void Run(Action<bool, string> check, string? output)
    {
        using var renderer = new DashboardRenderer();
        var hero = typeof(DashboardRenderer).GetMethod("Hero", BindingFlags.Instance | BindingFlags.NonPublic)!;
        foreach (var family in new[] { "GoldDisplay", "Arial", "JadeDisplay", "ChromeDisplay" })
        foreach (var value in new[] { "0%", "1%", "9%", "10%", "99%", "100%", "--%" })
        {
            using var image = new RasterImage(480, 260);
            var box = new RectangleF(146.5f, 80, 187, 84);
            image.Draw(c => hero.Invoke(renderer, [c, value, box, family, Ink.White, Ink.Cyan, true]));
            var left = 480; var right = -1;
            for (var y = 0; y < image.Height; y++) for (var x = 0; x < image.Width; x++)
                if (image[x, y].A > 20) { left = Math.Min(left, x); right = Math.Max(right, x); }
            check(right > left && Math.Abs((left + right) / 2d - 240) <= 1.5,
                $"Quota group is centered for {family} {value} (bounds {left}..{right})");
        }
        if (output is null) return;
        Directory.CreateDirectory(output);
        var sample = new CodexSnapshot(0, null, 9, null, 186000, 1, CodexTaskState.Running, "", DateTimeOffset.Now,
            HasWeeklyQuota: true, RoundTokens: 12800, ChatTokenCount: 186000, OutputTokensPerSecond: 42, TaskName: "额度居中显示");
        foreach (var quota in new[] { 0, 1, 9, 10, 100 })
            File.WriteAllBytes(Path.Combine(output, $"quota-centered-{quota}.png"), renderer.RenderPng(sample with { WeeklyRemaining = quota },
                new SystemMetrics(0, 0, 0, 0, 0, TimeSpan.Zero), DashboardTheme.CelestialGold, 0));
    }
}
