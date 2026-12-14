namespace B240GTControl;

internal enum PetAction
{
    SmartIdle,
    Idle,
    RunRight,
    RunLeft,
    Wave,
    Jump,
    Failed,
    Waiting,
    Working,
    Review,
    LookAround
}

internal enum PetActivityScene
{
    NoTask,
    Starting,
    Working,
    WaitingForInput,
    Reviewing,
    Completed,
    Failed,
    LowQuota
}

internal sealed record PetActionMappings(
    PetAction NoTask = PetAction.SmartIdle,
    PetAction Starting = PetAction.Wave,
    PetAction Working = PetAction.Working,
    PetAction WaitingForInput = PetAction.Waiting,
    PetAction Reviewing = PetAction.Review,
    PetAction Completed = PetAction.Jump,
    PetAction Failed = PetAction.Failed,
    PetAction LowQuota = PetAction.Waiting)
{
    public static PetActionMappings Recommended { get; } = new();

    public PetAction For(PetActivityScene scene) => scene switch
    {
        PetActivityScene.Starting => Starting,
        PetActivityScene.Working => Working,
        PetActivityScene.WaitingForInput => WaitingForInput,
        PetActivityScene.Reviewing => Reviewing,
        PetActivityScene.Completed => Completed,
        PetActivityScene.Failed => Failed,
        PetActivityScene.LowQuota => LowQuota,
        _ => NoTask
    };

    public PetActionMappings With(PetActivityScene scene, PetAction action) => scene switch
    {
        PetActivityScene.Starting => this with { Starting = action },
        PetActivityScene.Working => this with { Working = action },
        PetActivityScene.WaitingForInput => this with { WaitingForInput = action },
        PetActivityScene.Reviewing => this with { Reviewing = action },
        PetActivityScene.Completed => this with { Completed = action },
        PetActivityScene.Failed => this with { Failed = action },
        PetActivityScene.LowQuota => this with { LowQuota = action },
        _ => this with { NoTask = action }
    };

    public PetActionMappings Normalize() => new(
        NormalizeAction(NoTask, PetAction.SmartIdle),
        NormalizeAction(Starting, PetAction.Wave),
        NormalizeAction(Working, PetAction.Working),
        NormalizeAction(WaitingForInput, PetAction.Waiting),
        NormalizeAction(Reviewing, PetAction.Review),
        NormalizeAction(Completed, PetAction.Jump),
        NormalizeAction(Failed, PetAction.Failed),
        NormalizeAction(LowQuota, PetAction.Waiting));

    private static PetAction NormalizeAction(PetAction action, PetAction fallback) =>
        Enum.IsDefined(action) ? action : fallback;
}

internal sealed record PetActivityChoice(PetActivityScene Scene, string DisplayName)
{
    public override string ToString() => DisplayName;
}

internal sealed record PetActionChoice(PetAction Action, string DisplayName)
{
    public override string ToString() => DisplayName;
}

internal readonly record struct PetAnimationFrame(
    PetAction RequestedAction,
    PetAction EffectiveAction,
    int Row,
    int Column);

internal static class PetAnimationCatalog
{
    public const int MinimumSpeedPercent = 50;
    public const int MaximumSpeedPercent = 200;
    public const int DefaultSpeedPercent = 100;
    public const int MinimumLowQuotaThreshold = 0;
    public const int MaximumLowQuotaThreshold = 50;
    public const int DefaultLowQuotaThreshold = 15;

    public static IReadOnlyList<PetActivityChoice> Scenes { get; } =
    [
        new(PetActivityScene.NoTask, "无任务"),
        new(PetActivityScene.Starting, "任务刚开始"),
        new(PetActivityScene.Working, "正在执行"),
        new(PetActivityScene.WaitingForInput, "等待确认 / 输入"),
        new(PetActivityScene.Reviewing, "整理与复查"),
        new(PetActivityScene.Completed, "任务已完成"),
        new(PetActivityScene.Failed, "任务失败 / 中止"),
        new(PetActivityScene.LowQuota, "额度较低")
    ];

    public static IReadOnlyList<PetActionChoice> Actions { get; } =
    [
        new(PetAction.SmartIdle, "智能待机（待机 / 环视 / 挥手）"),
        new(PetAction.Idle, "安静待机"),
        new(PetAction.RunRight, "向右移动"),
        new(PetAction.RunLeft, "向左移动"),
        new(PetAction.Wave, "挥手"),
        new(PetAction.Jump, "跳跃庆祝"),
        new(PetAction.Failed, "失败 / 沮丧"),
        new(PetAction.Waiting, "等待回应"),
        new(PetAction.Working, "专注工作"),
        new(PetAction.Review, "检查结果"),
        new(PetAction.LookAround, "环视四周")
    ];

    public static string SceneName(PetActivityScene scene) =>
        Scenes.FirstOrDefault(item => item.Scene == scene)?.DisplayName ?? "无任务";

    public static string ActionName(PetAction action) =>
        Actions.FirstOrDefault(item => item.Action == action)?.DisplayName ?? "安静待机";

    public static string ActionShortName(PetAction action) => action switch
    {
        PetAction.SmartIdle => "智能待机",
        PetAction.RunRight => "向右移动",
        PetAction.RunLeft => "向左移动",
        PetAction.Wave => "挥手",
        PetAction.Jump => "跳跃庆祝",
        PetAction.Failed => "失败 / 沮丧",
        PetAction.Waiting => "等待回应",
        PetAction.Working => "专注工作",
        PetAction.Review => "检查结果",
        PetAction.LookAround => "环视四周",
        _ => "安静待机"
    };

    public static int ClampSpeed(int value) =>
        Math.Clamp(value, MinimumSpeedPercent, MaximumSpeedPercent);

    public static int ClampLowQuotaThreshold(int value) =>
        Math.Clamp(value, MinimumLowQuotaThreshold, MaximumLowQuotaThreshold);

    public static PetAnimationFrame Resolve(PetAction requestedAction, double seconds, int speedPercent)
    {
        var adjustedSeconds = double.IsFinite(seconds) ? Math.Max(0, seconds) * (ClampSpeed(speedPercent) / 100d) : 0;
        var effectiveAction = requestedAction;
        var localSeconds = adjustedSeconds;

        if (requestedAction == PetAction.SmartIdle)
        {
            const double cycleSeconds = 20;
            var phase = adjustedSeconds % cycleSeconds;
            if (phase is >= 10 and < 12.88)
            {
                effectiveAction = PetAction.LookAround;
                localSeconds = phase - 10;
            }
            else if (phase is >= 16 and < 17.12)
            {
                effectiveAction = PetAction.Wave;
                localSeconds = phase - 16;
            }
            else
            {
                effectiveAction = PetAction.Idle;
                localSeconds = phase < 10 ? phase : phase < 16 ? phase - 12.88 : phase - 17.12;
            }
        }

        if (effectiveAction == PetAction.LookAround)
        {
            const int directionDurationMs = 180;
            var index = CycleMilliseconds(localSeconds, directionDurationMs * 16) / directionDurationMs;
            return new PetAnimationFrame(
                requestedAction, effectiveAction,
                index < 8 ? 9 : 10,
                index < 8 ? index : index - 8);
        }

        var (row, durations) = Definition(effectiveAction);
        return new PetAnimationFrame(
            requestedAction, effectiveAction, row, AnimationFrame(durations, localSeconds));
    }

    public static (int Row, int[] DurationsMs) Definition(PetAction action) => action switch
    {
        PetAction.RunRight => (1, [120, 120, 120, 120, 120, 120, 120, 220]),
        PetAction.RunLeft => (2, [120, 120, 120, 120, 120, 120, 120, 220]),
        PetAction.Wave => (3, [140, 140, 140, 280]),
        PetAction.Jump => (4, [140, 140, 140, 140, 280]),
        PetAction.Failed => (5, [140, 140, 140, 140, 140, 140, 140, 240]),
        PetAction.Waiting => (6, [150, 150, 150, 150, 150, 260]),
        PetAction.Working => (7, [120, 120, 120, 120, 120, 220]),
        PetAction.Review => (8, [150, 150, 150, 150, 150, 280]),
        _ => (0, [280, 110, 110, 140, 140, 320])
    };

    public static double CycleSeconds(PetAction action)
    {
        if (action == PetAction.LookAround)
            return 2.88;
        if (action == PetAction.SmartIdle)
            return 20;
        return Definition(action).DurationsMs.Sum() / 1000d;
    }

    // Converting the full uptime to Int32 first would freeze frames after ~25 days at 1x.
    private static int CycleMilliseconds(double seconds, int cycleMs) =>
        (int)(seconds * 1000 % cycleMs);

    private static int AnimationFrame(IReadOnlyList<int> durationsMs, double seconds)
    {
        var total = durationsMs.Sum();
        var elapsed = CycleMilliseconds(seconds, total);
        for (var index = 0; index < durationsMs.Count; index++)
        {
            if (elapsed < durationsMs[index])
                return index;
            elapsed -= durationsMs[index];
        }
        return durationsMs.Count - 1;
    }
}
