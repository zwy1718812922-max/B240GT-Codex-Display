using System.Diagnostics;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace B240GTControl;

internal sealed record SystemMetrics(
    double CpuPercent,
    double MemoryPercent,
    long MemoryUsedMb,
    long MemoryTotalMb,
    long CodexMemoryMb,
    TimeSpan Uptime);

internal sealed class SystemMetricsCollector
{
    private ulong _lastIdle;
    private ulong _lastKernel;
    private ulong _lastUser;
    private DateTimeOffset _nextCodexProcessScan = DateTimeOffset.MinValue;
    private long _cachedCodexMemoryMb;

    public SystemMetricsCollector()
    {
        ReadCpuTimes(out _lastIdle, out _lastKernel, out _lastUser);
        Thread.Sleep(150);
    }

    public SystemMetrics Sample()
    {
        ReadCpuTimes(out var idle, out var kernel, out var user);
        var idleDelta = idle - _lastIdle;
        var totalDelta = kernel - _lastKernel + user - _lastUser;
        var cpu = totalDelta == 0 ? 0 : (1 - (double)idleDelta / totalDelta) * 100;
        _lastIdle = idle;
        _lastKernel = kernel;
        _lastUser = user;

        var memory = new MemoryStatusEx();
        if (!GlobalMemoryStatusEx(memory))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "读取内存状态失败");
        var totalMb = (long)(memory.TotalPhysical / 1024 / 1024);
        var usedMb = (long)((memory.TotalPhysical - memory.AvailablePhysical) / 1024 / 1024);
        var now = DateTimeOffset.UtcNow;
        if (now >= _nextCodexProcessScan)
        {
            _cachedCodexMemoryMb = Process.GetProcessesByName("codex")
                .Sum(process =>
                {
                    try { return process.WorkingSet64 / 1024 / 1024; }
                    catch { return 0; }
                    finally { process.Dispose(); }
                });
            _nextCodexProcessScan = now.AddSeconds(5);
        }

        return new SystemMetrics(
            Math.Clamp(cpu, 0, 100),
            memory.MemoryLoad,
            usedMb, totalMb, _cachedCodexMemoryMb,
            TimeSpan.FromMilliseconds(Environment.TickCount64));
    }

    private static void ReadCpuTimes(out ulong idle, out ulong kernel, out ulong user)
    {
        if (!GetSystemTimes(out var idleTime, out var kernelTime, out var userTime))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "读取 CPU 状态失败");
        idle = ToUInt64(idleTime);
        kernel = ToUInt64(kernelTime);
        user = ToUInt64(userTime);
    }

    private static ulong ToUInt64(FILETIME value) =>
        ((ulong)(uint)value.dwHighDateTime << 32) | (uint)value.dwLowDateTime;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private sealed class MemoryStatusEx
    {
        public uint Length = (uint)Marshal.SizeOf<MemoryStatusEx>();
        public uint MemoryLoad;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out FILETIME idle, out FILETIME kernel, out FILETIME user);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx([In, Out] MemoryStatusEx buffer);
}
