using B240GTControl;

internal static class TaskRotationChecks
{
    public static void Run(Action<bool, string> check)
    {
        var running = new CodexSnapshot(0, null, 50, null, 0, 1, CodexTaskState.Running, "", DateTimeOffset.Now,
            SessionId: "chat", TurnId: "one");
        var clock = new TaskRotationClock();
        var phase = clock.Advance(running, 0);
        check(clock.Speed == 1, "Task rotation starts at normal speed");
        clock.Advance(running, 30); var early = clock.Speed;
        clock.Advance(running, 60); var middle = clock.Speed;
        clock.Advance(running, 100);
        check(early > 1.8 && middle > early && clock.Speed > 3.99 && clock.Speed <= 4, "Longer work smoothly accelerates to a bounded 4x");
        phase = clock.Advance(running, 101);
        check(clock.Advance(running, 101) == phase, "Rendering the same animation time does not advance rotation");
        check(clock.Advance(running with { TaskState = CodexTaskState.Waiting }, 101) == phase, "Entering waiting does not jump the rotation angle");
        var later = clock.Advance(running with { TaskState = CodexTaskState.Waiting }, 111);
        check(later > phase && clock.Speed < 1.01 && clock.Speed >= 1, "Waiting smoothly decelerates while continuing forward");
        var next = running with { TurnId = "two" };
        check(clock.Advance(next, 111) == later, "A new task preserves angular continuity");
        clock.Advance(next, 141);
        check(clock.Speed < 2.1 && clock.Speed > 1.8, "New task acceleration starts over");
        clock.Advance(next, 86400);
        check(double.IsFinite(clock.Advance(next, 86400.1)) && clock.Speed <= 4, "Long-running rotation stays finite and capped");
        clock.Advance(next with { TaskState = CodexTaskState.Completed }, 86400.1);
        clock.Advance(next with { TaskState = CodexTaskState.Completed }, 86415);
        check(clock.Speed < 1.001, "Completed task settles to normal speed");
        var continuous = new TaskRotationClock(); var sampled = new TaskRotationClock();
        continuous.Advance(running, 0); sampled.Advance(running, 0);
        for (var i = 1; i <= 100; i++) sampled.Advance(running, i);
        check(Math.Abs(continuous.Advance(running, 100) - sampled.Advance(running, 100)) < .00001,
            "Acceleration is independent of frame rate");
    }
}
