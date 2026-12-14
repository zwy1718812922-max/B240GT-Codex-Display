using B240GTControl;

internal sealed class TestDataScope : IDisposable
{
    private readonly DirectoryInfo _scratch = Directory.CreateTempSubdirectory("b240gt-isolated-");
    private readonly string? _previous = Environment.GetEnvironmentVariable("B240GT_DATA_DIR");
    public TestDataScope() => Environment.SetEnvironmentVariable("B240GT_DATA_DIR", _scratch.FullName);
    public void Dispose()
    {
        Environment.SetEnvironmentVariable("B240GT_DATA_DIR", _previous);
        _scratch.Delete(true);
    }
}

internal static class RuntimeChecks
{
    public static void Run(Action<bool,string> check)
    {
        static TimeSpan At(double t) => TimeSpan.FromSeconds(t);
        var policy = new DisplayRecoveryPolicy();
        policy.Connected(At(0));
        check(policy.WriteCompleted(At(2), 800) is null && policy.WriteCompleted(At(9), 12) is null &&
              policy.WriteCompleted(At(36000), 14) is null, "Startup stutter and long scheduling gaps do not cycle the device");
        check(policy.WriteCompleted(At(36001), 850) is null && policy.WriteCompleted(At(36002), 280) is null &&
              policy.WriteCompleted(At(36003), 300) != null, "Three consecutive slow USB writes request recovery");
        policy.Connected(At(36005));
        check(Enumerable.Range(0, 10).All(i => policy.WriteCompleted(At(36011+i), 800) == null),
            "Reopening does not bypass the hardware cooldown");
        check(policy.WriteFailed(At(36035)) == null, "An isolated write failure gets a soft retry");
        policy.Connected(At(36037));
        check(policy.WriteCompleted(At(36038), 10) == null && policy.WriteFailed(At(36039)) == null,
            "Successful reconnect clears failed-write counter");
        policy.Connected(At(36041));
        check(policy.WriteFailed(At(36042)) == null, "Second failed write still gets a soft retry");
        policy.Connected(At(36044));
        check(policy.WriteFailed(At(36045)) != null, "Repeated write failures through soft reconnects request recovery");

        static bool Enabled(string settings, string trigger) => DashboardLogon.ReadEnabled(
            $"<Task xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\"><Settings>{settings}</Settings>" +
            $"<Triggers><LogonTrigger>{trigger}</LogonTrigger></Triggers></Task>");
        check(Enabled("",""), "Task Scheduler omits enabled defaults");
        check(!Enabled("<Enabled>false</Enabled>","<Enabled>true</Enabled>"), "Old disabled dashboard is not counted as autostart");
        check(!Enabled("<Enabled>true</Enabled>","<Enabled>false</Enabled>"), "Disabled login and manual run remain independent");

        var sample = new CodexSnapshot(0, null, 25, null, 0, 0, CodexTaskState.None, "", DateTimeOffset.Now,
            HasWeeklyQuota:true, QuotaSource:"会话日志");
        check(QuotaStatus.Describe(null).Contains("等待") && QuotaStatus.Describe(sample).Contains("会话日志"),
            "Health status distinguishes unknown and log quota");
        check(QuotaStatus.Describe(sample with { LastOnlineError="HTTP 503",UsingCachedQuota=true }).Contains("沿用")
            && QuotaStatus.Describe(sample with { LastOnlineError="HTTP 503",UsingCachedQuota=true }).Contains("失败"),
            "Online failure and retained quota are both visible");
        check(QuotaStatus.Details(sample).Contains("最近在线成功") && QuotaStatus.Details(sample).Contains("最近会话事件"),
            "Diagnostic details separate online and local timestamps");
        check(File.Exists(AppPaths.LogFile) && Path.GetDirectoryName(AppPaths.LogFile) ==
            Environment.GetEnvironmentVariable("B240GT_DATA_DIR"), "Mock HTTP errors stay in the test directory");
    }
}

