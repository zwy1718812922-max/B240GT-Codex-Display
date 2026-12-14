namespace B240GTControl;

// One slider gesture is one history entry, regardless of its intermediate values.
internal sealed class CalibrationHistory
{
    private readonly List<ColorCalibration> _undo = [];
    private readonly Stack<ColorCalibration> _redo = new();
    private ColorCalibration? _gestureStart;
    public ColorCalibration Current { get; private set; } = ColorCalibration.Default;
    public bool CanUndo => _undo.Count > 0 || (_gestureStart is not null && _gestureStart != Current);
    public bool CanRedo => _redo.Count > 0 && (_gestureStart is null || _gestureStart == Current);

    public void Reset(ColorCalibration value)
    {
        Current = value.Normalize();
        _gestureStart = null;
        _undo.Clear(); _redo.Clear();
    }

    public void BeginGesture()
    {
        EndGesture();
        _gestureStart = Current;
    }

    public void EndGesture()
    {
        if (_gestureStart is { } start && start != Current)
        {
            PushUndo(start);
            _redo.Clear();
        }
        _gestureStart = null;
    }

    public void Change(ColorCalibration value)
    {
        value = value.Normalize();
        if (value == Current) return;
        if (_gestureStart is null)
        {
            PushUndo(Current);
            _redo.Clear();
        }
        Current = value;
    }

    public ColorCalibration Undo()
    {
        EndGesture();
        if (_undo.Count == 0) return Current;
        _redo.Push(Current);
        Current = _undo[^1]; _undo.RemoveAt(_undo.Count - 1);
        return Current;
    }

    public ColorCalibration Redo()
    {
        EndGesture();
        if (_redo.Count == 0) return Current;
        PushUndo(Current);
        Current = _redo.Pop();
        return Current;
    }

    private void PushUndo(ColorCalibration value)
    {
        if (_undo.Count == 200) _undo.RemoveAt(0);
        _undo.Add(value);
    }
}
