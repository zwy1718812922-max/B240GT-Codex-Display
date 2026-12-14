namespace B240GTControl;

// Integrate angular speed rather than multiplying absolute time by the current speed:
// changing state or starting a task must not jump the dial to another angle.
internal sealed class TaskRotationClock
{
    private double _last, _phase, _age, _speed = 1;
    private bool _initialized, _working;
    private string? _task;
    public double Speed => _speed;

    public double Advance(CodexSnapshot snapshot, double time)
    {
        time = double.IsFinite(time) ? Math.Max(0, time) : 0;
        var key = snapshot.SessionId + ":" + snapshot.TurnId;
        var working = snapshot.TaskState == CodexTaskState.Running;
        if (!_initialized || time < _last)
        {
            _initialized = true; _last = time; _phase = time; _age = 0; _speed = 1;
            _task = key; _working = working;
            return _phase;
        }
        var dt = time - _last;
        if (_working)
        {
            var ramp = Math.Min(dt, Math.Max(0, 90 - _age));
            if (ramp > 0) Integrate(1 + _age / 30, 1d / 30, ramp);
            if (dt > ramp) Integrate(4, 0, dt - ramp);
            _age += dt;
        }
        else Integrate(1, 0, dt);
        _last = time;
        // The just-observed state takes effect from this frame forward. This avoids
        // retrospectively assigning an entire sampling gap to a new task/state.
        if (key != _task || working != _working) _age = 0;
        _task = key; _working = working;
        return _phase;
    }

    private void Integrate(double target, double slope, double dt)
    {
        const double inertia = 1.5;
        var decay = Math.Exp(-dt / inertia);
        var offset = _speed - target + slope * inertia;
        _phase += target * dt + slope * (dt * dt / 2 - inertia * dt) + offset * inertia * (1 - decay);
        _speed = target + slope * (dt - inertia) + offset * decay;
    }
}
