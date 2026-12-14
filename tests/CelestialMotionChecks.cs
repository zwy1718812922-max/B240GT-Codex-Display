using B240GTControl;
using System.Diagnostics;

internal static class CelestialMotionChecks
{
    public static void Run(Action<bool, string> check, string? outputDirectory)
    {
        using var renderer = new DashboardRenderer();
        var snapshot = new CodexSnapshot(0, null, 46, null, 186000, 1, CodexTaskState.Running, "", DateTimeOffset.Now,
            HasWeeklyQuota: true, RoundTokens: 12800, ChatTokenCount: 186000, OutputTokensPerSecond: 42, TaskName: "天宫星仪流转");
        var metrics = new SystemMetrics(0, 0, 0, 0, 0, TimeSpan.Zero);
        byte[] Frame(double t, double quota = 46, bool available = true) => renderer.RenderPng(
            snapshot with { WeeklyRemaining = quota, HasWeeklyQuota = available }, metrics, DashboardTheme.CelestialGold, t);
        using var first = RasterImage.Load(Frame(0));
        using var second = RasterImage.Load(Frame(1));
        var changed = 0; var center = 0; var bottom = 0;
        for (var y = 0; y < 480; y++) for (var x = 0; x < 480; x++)
        {
            if (first[x, y] == second[x, y]) continue;
            changed++;
            if (Math.Pow(x - 240, 2) + Math.Pow((y - 158) * 1.04, 2) < 98 * 98) center++;
            if (y >= 306 && y < 376) bottom++;
        }
        check(changed > 8000, "Celestial dial and entire gold material move");
        check(center == 0 && bottom == 0, "Orbital animation leaves central text and lower metrics stable");
        check(Frame(1).SequenceEqual(Frame(1)), "Celestial motion is deterministic");
        // Inspect the material well inside the rim; decorative orbits may still turn at zero quota.
        using var empty = RasterImage.Load(Frame(0, 0));
        using var emptyLater = RasterImage.Load(Frame(1, 0));
        using var unavailable = RasterImage.Load(Frame(1, 46, false));
        var unknownChanges = 0;
        for (var y = 0; y < 296; y++) for (var x = 0; x < 480; x++)
        {
            var r = Math.Sqrt(Math.Pow(x - 240, 2) + Math.Pow((y - 158) * 1.04, 2));
            if (r < 115 || r > 130) continue;
            if (emptyLater[x, y] != unavailable[x, y]) unknownChanges++;
        }
        check(unknownChanges == 0, "Zero and missing quota show the same unlit arc with moving clouds");
        foreach (var area in new[] { new Rectangle(406, 154, 31, 30),
            new Rectangle(0, 38, 61, 39), new Rectangle(200, 443, 135, 32) })
        {
            var movement = 0;
            for (var y = area.Top; y < area.Bottom; y++) for (var x = area.Left; x < area.Right; x++)
                if (first[x, y] != second[x, y]) movement++;
            check(movement > 100, $"Painted planet/cloud moves in region {area}");
        }
        foreach (var quota in new[] { 1, 100 })
        {
            using var edge = RasterImage.Load(Frame(86400, quota));
            using var next = RasterImage.Load(Frame(86400.1, quota));
            var delta = 0d; var n = 0;
            for (var y = 0; y < 296; y++) for (var x = 0; x < 480; x++)
            {
                var a = edge[x, y]; var b = next[x, y];
                delta += Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B);
                if (a != b) n++;
            }
            check(n > 3000 && delta / (480 * 296 * 3) < 8,
                $"Celestial {quota}% keeps moving smoothly at 24-hour timestamp");
        }
        var overspill = 0;
        for (var y = 0; y < 296; y++) for (var x = 0; x < 480; x++)
        {
            var dx = x - 240d; var dy = (y - 158d) * 1.04;
            var r = Math.Sqrt(dx * dx + dy * dy);
            var progress = ((Math.Atan2(dy, dx) - Math.PI * .75) / (Math.PI * 2) + 2) % 1;
            if (r >= 115 && r <= 130 && progress > .49 && progress < .97 && second[x, y] != emptyLater[x, y]) overspill++;
        }
        check(overspill == 0, "Moving energy stays inside the actual quota arc");
        var durations = new List<double>();
        for (var i = 0; i < 16; i++)
        {
            var timer = Stopwatch.StartNew();
            renderer.Render(snapshot, metrics, DashboardTheme.CelestialGold, 3600 + i * .1);
            durations.Add(timer.Elapsed.TotalMilliseconds);
        }
        durations.Sort();
        Console.WriteLine($"Celestial USB-frame render median: {durations[8]:F1} ms; max: {durations[^1]:F1} ms");
        if (outputDirectory is null) return;
        Directory.CreateDirectory(outputDirectory);
        first.SaveAsPng(Path.Combine(outputDirectory, "celestial-motion.png"));
        using var aged = RasterImage.Load(Frame(86400));
        aged.SaveAsPng(Path.Combine(outputDirectory, "celestial-after-24h.png"));
        GifPreview.Write(Path.Combine(outputDirectory, "celestial-living-scene.gif"), 60, 10, i => Frame(3600 + i / 10d),
            Path.Combine(outputDirectory, "celestial-orbit.gif"), new Rectangle(0, 0, 480, 304));
    }
}
