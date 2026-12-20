namespace B240GTControl;

internal enum FrameRateMode { Adaptive, Efficient, Enhanced, Static }

// Uses monotonic time. One frame is rendered and submitted at a time, with no queue.
internal sealed class DisplayFramePacer
{
    private double _deadline, _windowStart;
    private int _samples;
    private double _workMs;
    private int _busyFrames, _lightFrames;
    private bool _underLoad;
    public int Target { get; private set; } = -1;
    public double Actual { get; private set; }

    internal static int ChooseTarget(DashboardDataState data, DateTimeOffset now, bool underLoad)
    {
        var settings = data.Settings;
        if (settings.ShowPet && settings.PetPreviewAction is not null && settings.PetPreviewUntilUtc > now)
            return 15;
        if (settings.FrameRate == FrameRateMode.Static) return 0;
        var snapshot = data.Snapshot;
        if (!settings.ShowPet)
        {
            if (settings.Theme is DashboardTheme.WarmPaper or DashboardTheme.SolarChrome) return 0;
            if (settings.Theme == DashboardTheme.Custom && data.CustomTheme is { } theme &&
                snapshot.TaskState != CodexTaskState.Running &&
                !theme.Elements.Any(e => e.Animation is not null ||
                    e.Text?.Contains("{taskSummary", StringComparison.OrdinalIgnoreCase) == true)) return 0;
        }
        return settings.FrameRate switch
        {
            FrameRateMode.Efficient => 3,
            FrameRateMode.Enhanced => 20,
            _ when snapshot.TaskState == CodexTaskState.Running => underLoad ? 12 : 15,
            _ when snapshot.TaskState == CodexTaskState.None ||
                (snapshot.TaskState is CodexTaskState.Completed or CodexTaskState.Failed &&
                 snapshot.PetActivity == PetActivityScene.NoTask) => 3,
            _ => 8
        };
    }

    public bool Begin(DashboardDataState data, DateTimeOffset now)
    {
        var target = ChooseTarget(data, now, _underLoad);
        var changed = target != Target;
        if (changed)
        {
            Target = target;
            _deadline = Actual = 0;
            _samples = 0;
        }
        return changed;
    }

    public void Sent(double nowMs, double workMs)
    {
        // Ignore one-off stalls, including the initial font and texture load.
        if (_samples == 0 || nowMs - _windowStart > 5000)
        {
            _samples = 1;
            Actual = 0;
            _windowStart = nowMs;
            return;
        }
        _samples++;
        if (nowMs - _windowStart >= 2000)
        {
            Actual = (_samples - 1) * 1000d / (nowMs - _windowStart);
            _samples = 1;
            _windowStart = nowMs;
        }
        _workMs = _workMs == 0 ? workMs : .8 * _workMs + .2 * Math.Min(workMs, 200);
        _busyFrames = _workMs > 60 ? _busyFrames + 1 : 0;
        _lightFrames = _workMs < 52 ? _lightFrames + 1 : 0;
        if (_busyFrames >= 4) _underLoad = true;
        if (_lightFrames >= 20) _underLoad = false;
    }

    public int DelayMs(double startMs, double nowMs)
    {
        if (Target <= 0) return 100;
        double interval = 1000d / Target;
        // Compensate timer jitter, but discard missed deadlines after a stall or suspend.
        if (_deadline <= 0 || Math.Abs(startMs - _deadline) > Math.Min(20, interval / 3))
            _deadline = startMs;
        _deadline += interval;
        if (_deadline < nowMs) _deadline = nowMs;
        return Math.Max(1, (int)Math.Round(_deadline - nowMs));
    }
}

// Compare final calibrated pixels, so a time-only snapshot heartbeat doesn't trigger USB traffic.
internal sealed class StaticFrameGate
{
    private byte[]? _last;
    private double _sentAt;
    private DashboardDataState? _data;
    private ColorOutputOptions? _color;

    public bool NeedsRender(DashboardDataState data, ColorOutputOptions color, double nowMs) =>
        _last is null || nowMs - _sentAt >= 750 || !ReferenceEquals(_data, data) || color != _color;

    public bool Changed(byte[] frame, DashboardDataState data, ColorOutputOptions color, double nowMs)
    {
        _data = data;
        _color = color;
        if (_last is not null && nowMs - _sentAt < 750 && frame.AsSpan().SequenceEqual(_last)) return false;
        _last ??= new byte[frame.Length];
        frame.CopyTo(_last, 0);
        _sentAt = nowMs;
        return true;
    }

    public void Reset() => _last = null;
}
