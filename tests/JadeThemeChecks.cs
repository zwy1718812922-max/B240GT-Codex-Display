using B240GTControl;

internal static class JadeThemeChecks
{
    public static void Run(Action<bool, string> check, string? outputDirectory)
    {
        using var renderer = new DashboardRenderer();
        var snapshot = new CodexSnapshot(0, null, 55, null, 186000, 1, CodexTaskState.Running, "", DateTimeOffset.Now,
            HasWeeklyQuota: true, RoundTokens: 12800, ChatTokenCount: 186000, OutputTokensPerSecond: 42, TaskName: "青绿山水主题");
        var metrics = new SystemMetrics(0, 0, 0, 0, 0, TimeSpan.Zero);
        byte[] Frame(double time, double amount = 55, bool available = true) => renderer.RenderPng(snapshot with { WeeklyRemaining = amount, HasWeeklyQuota = available }, metrics, DashboardTheme.AzureMountains, time);
        using var first = RasterImage.Load(Frame(0));
        using var second = RasterImage.Load(Frame(1));
        var moving = 0; var outside = 0;
        for (var y = 0; y < 480; y++) for (var x = 0; x < 480; x++)
            if (first[x, y] != second[x, y])
            {
                moving++;
                if (x < 33 || x >= 30 + 419 * .55 || y < 233 || y > 252) outside++;
            }
        check(moving > 3500 && outside == 0, "Entire jade material flows within the filled quota area");
        check(Frame(0, 0).SequenceEqual(Frame(1, 0)), "Zero quota has no misleading animated fill");
        check(Frame(0, 55, false).SequenceEqual(Frame(1, 55, false)), "Missing quota has no active flow");
        check(Frame(1).SequenceEqual(Frame(1)), "Material flow is deterministic in animation time");
        foreach (var elapsed in new[] { 0d, 60d, 3600d, 86400d })
        {
            using var aged = RasterImage.Load(Frame(elapsed));
            double variation = 0;
            for (var y = 236; y < 249; y++) for (var x = 45; x < 200; x++)
            {
                var a = aged[x, y]; var b = aged[x, y + 1];
                variation += Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B);
            }
            variation /= 13 * 155 * 3;
            Console.WriteLine($"Flow at {elapsed}s: adjacent-row variation {variation:F2}");
            check(variation < 35, $"Liquid preserves coherent texture after {elapsed}s instead of horizontal noise");
            if (outputDirectory is not null)
            {
                Directory.CreateDirectory(outputDirectory);
                aged.SaveAsPng(Path.Combine(outputDirectory, $"flow-aged-{elapsed:0}.png"));
            }
        }
        foreach (var amount in new[] { 1, 100 })
        {
            using var a = RasterImage.Load(Frame(0, amount));
            using var b = RasterImage.Load(Frame(.7, amount));
            var escaped = false;
            for (var y = 0; y < 480; y++) for (var x = 0; x < 480; x++)
                if (a[x, y] != b[x, y] && (x < 33 || x >= 30 + 419 * amount / 100d || y < 233 || y > 252)) escaped = true;
            check(!escaped, "Liquid stays inside quota boundary " + amount);
        }
        if (outputDirectory is null) return;
        Directory.CreateDirectory(outputDirectory);
        first.SaveAsPng(Path.Combine(outputDirectory, "azure-flow-fonts.png"));
        GifPreview.Write(Path.Combine(outputDirectory, "azure-flow.gif"), 40, 10, i => Frame(i / 10d),
            Path.Combine(outputDirectory, "jade-liquid-detail.gif"), new Rectangle(25, 226, 430, 34), 2);
    }
}
