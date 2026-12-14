namespace B240GTControl;

// Frame intervals include rendering, scheduling and suspend time. Only transport
// evidence contributes to a hardware reset. Each failed write gets a soft retry first.
internal sealed class DisplayRecoveryPolicy
{
    public const double SlowWriteMs = 250;
    private int _slowWrites, _failedWrites;
    private TimeSpan _armedAt, _retryAt;

    public void Connected(TimeSpan elapsed)
    {
        _armedAt = elapsed + TimeSpan.FromSeconds(5);
        _slowWrites = 0;
    }

    public string? WriteCompleted(TimeSpan elapsed, double usbMilliseconds)
    {
        _failedWrites = 0;
        if (elapsed < _armedAt || elapsed < _retryAt || usbMilliseconds < SlowWriteMs)
        {
            _slowWrites = 0;
            return null;
        }
        if (++_slowWrites < 3) return null;
        return Trip(elapsed, $"USB 连续三次传输缓慢，最近一次 {usbMilliseconds:0} ms");
    }

    public string? WriteFailed(TimeSpan elapsed)
    {
        _slowWrites = 0;
        if (elapsed < _retryAt || ++_failedWrites < 3) return null;
        return Trip(elapsed, "USB 在重新连接后仍连续三次写入失败");
    }

    private string Trip(TimeSpan elapsed, string reason)
    {
        _failedWrites = _slowWrites = 0;
        _retryAt = elapsed + TimeSpan.FromSeconds(30);
        return reason;
    }
}

