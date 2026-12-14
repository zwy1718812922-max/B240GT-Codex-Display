using B240GTControl;
using System.Diagnostics;

internal static class NeonMotionChecks
{
    public static void Run(Action<bool, string> check, string? outputDirectory)
    {
        using var renderer = new DashboardRenderer();
        var sample = new CodexSnapshot(0, null, 44, null, 107440000, 1, CodexTaskState.Running, "", DateTimeOffset.Now,
            HasWeeklyQuota: true, RoundTokens: 3930000, ChatTokenCount: 107440000, OutputTokensPerSecond: 39.2, TaskName: "霓虹机械动画测试");
        var metrics = new SystemMetrics(0, 0, 0, 0, 0, TimeSpan.Zero);
        byte[] Frame(double t, double quota = 44, bool available = true) => renderer.RenderPng(sample with
            { WeeklyRemaining = quota, HasWeeklyQuota = available }, metrics, DashboardTheme.NeonReactor, t);
        using var a = RasterImage.Load(Frame(0));
        using var b = RasterImage.Load(Frame(1));
        using var empty = RasterImage.Load(Frame(1, 0));
        using var missing = RasterImage.Load(Frame(1, 44, false));
        var movement = 0; var center = 0; var stats = 0; var spill = 0; var unknown = 0;
        for (var y = 0; y < 480; y++) for (var x = 0; x < 480; x++)
        {
            var dx = x - 239d; var dy = y - 140d; var r = Math.Sqrt(dx * dx + dy * dy);
            if (a[x, y] != b[x, y])
            {
                movement++;
                if (r < 123) center++;
                if (x >= 25 && x < 455 && y >= 287 && y < 344) stats++;
            }
            if (r < 133 || r > 153 || y > 260) continue;
            var progress = ((-65 * Math.PI / 180 - Math.Atan2(dy, dx)) / (Math.PI * 2) + 2) % 1;
            if (progress > .47 && progress < .97 && b[x, y] != empty[x, y]) spill++;
            if (empty[x, y] != missing[x, y]) unknown++;
        }
        check(movement > 15000, "Neon mechanical assemblies and energy material animate");
        check(center == 0 && stats == 0, "Neon central data and metric text stay stationary");
        check(spill == 0 && unknown == 0, "Neon energy respects quota and unavailable state");
        check(Frame(1).SequenceEqual(Frame(1)), "Neon frames are deterministic");
        foreach (var quota in new[] { 0, 1, 100 })
        {
            using var old = RasterImage.Load(Frame(86400, quota));
            using var next = RasterImage.Load(Frame(86400.1, quota));
            var delta = 0d; var changed = 0;
            for (var y = 0; y < 480; y++) for (var x = 0; x < 480; x++)
            {
                var p = old[x, y]; var q = next[x, y];
                delta += Math.Abs(p.R - q.R) + Math.Abs(p.G - q.G) + Math.Abs(p.B - q.B);
                if (p != q) changed++;
            }
            check(changed > 4000 && delta / (480 * 480 * 3) < 8, $"Neon {quota}% remains continuous at 24 hours");
        }
        var timings = new List<double>();
        for (var i = 0; i < 16; i++)
        {
            var timer = Stopwatch.StartNew(); renderer.Render(sample, metrics, DashboardTheme.NeonReactor, 3600 + i * .1);
            timings.Add(timer.Elapsed.TotalMilliseconds);
        }
        timings.Sort(); Console.WriteLine($"Neon render median {timings[8]:F1} ms, max {timings[^1]:F1} ms");
        if (outputDirectory is null) return;
        Directory.CreateDirectory(outputDirectory);
        a.SaveAsPng(Path.Combine(outputDirectory, "neon-motion.png"));
        GifPreview.Write(Path.Combine(outputDirectory, "neon-reactor.gif"), 84, 7, i => Frame(3600 + i * .07));
    }
}
