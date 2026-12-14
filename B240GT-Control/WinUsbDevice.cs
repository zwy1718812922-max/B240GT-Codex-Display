using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace B240GTControl;

internal sealed class WinUsbDevice : IDisposable
{
    private static readonly byte[] FrameStartCommand =
        Convert.FromHexString("01100400000000080700");
    private readonly byte[] _frameReply = new byte[10];
    private const uint DigcfPresent = 0x2;
    private const uint DigcfDeviceInterface = 0x10;
    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint FileShareRead = 0x1;
    private const uint FileShareWrite = 0x2;
    private const uint OpenExisting = 3;
    private const uint FileAttributeNormal = 0x80;
    private const uint FileFlagOverlapped = 0x40000000;
    private const byte OutPipe = 0x02;
    private const byte InPipe = 0x81;
    private const int FrameSize = 480 * 480 * 2;

    // WinUSB application interface exposed by Vk-Copl-08.
    private static readonly Guid UsbDeviceInterfaceClass =
        new("DEE824EF-729B-4A0E-9C14-B7117D33A817");

    private readonly SafeFileHandle _file;
    private IntPtr _winUsb;

    public string DevicePath { get; }

    private WinUsbDevice(string path)
    {
        DevicePath = path;
        _file = CreateFile(
            path,
            GenericRead | GenericWrite,
            FileShareRead | FileShareWrite,
            IntPtr.Zero,
            OpenExisting,
            FileAttributeNormal | FileFlagOverlapped,
            IntPtr.Zero);
        if (_file.IsInvalid)
        {
            var error = Marshal.GetLastWin32Error();
            _file.Dispose();
            throw new Win32Exception(error,
                "无法打开屏幕。请先从托盘完全退出 Myth.Cool");
        }
        try
        {
            if (!WinUsbInitialize(_file, out _winUsb))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "WinUSB 初始化失败");
            SetPipeTimeout(OutPipe, 3000);
            SetPipeTimeout(InPipe, 3000);
        }
        catch
        {
            if (_winUsb != IntPtr.Zero)
            {
                WinUsbFree(_winUsb);
                _winUsb = IntPtr.Zero;
            }
            _file.Dispose();
            throw;
        }
    }

    public static IReadOnlyList<string> FindB240GtPaths()
    {
        var result = new List<string>();
        var interfaceClass = UsbDeviceInterfaceClass;
        var info = SetupDiGetClassDevs(
            ref interfaceClass,
            null,
            IntPtr.Zero,
            DigcfPresent | DigcfDeviceInterface);
        if (info == new IntPtr(-1))
            throw new Win32Exception(Marshal.GetLastWin32Error());

        try
        {
            for (uint index = 0; ; index++)
            {
                var data = new SpDeviceInterfaceData
                {
                    Size = Marshal.SizeOf<SpDeviceInterfaceData>()
                };
                if (!SetupDiEnumDeviceInterfaces(
                        info, IntPtr.Zero, ref interfaceClass, index, ref data))
                {
                    const int NoMoreItems = 259;
                    if (Marshal.GetLastWin32Error() == NoMoreItems)
                        break;
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                }

                var probed = SetupDiGetDeviceInterfaceDetail(
                    info, ref data, IntPtr.Zero, 0, out var required, IntPtr.Zero);
                const int InsufficientBuffer = 122;
                if (probed || Marshal.GetLastWin32Error() != InsufficientBuffer || required < 8)
                    throw new Win32Exception(Marshal.GetLastWin32Error(),
                        "读取 USB 接口路径长度失败");
                var detail = Marshal.AllocHGlobal((int)required);
                try
                {
                    Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                    if (!SetupDiGetDeviceInterfaceDetail(
                            info, ref data, detail, required, out _, IntPtr.Zero))
                        throw new Win32Exception(Marshal.GetLastWin32Error());
                    var path = Marshal.PtrToStringUni(detail + 4);
                    if (path is not null &&
                        path.Contains("vid_374a&pid_a005", StringComparison.OrdinalIgnoreCase))
                        result.Add(path);
                }
                finally
                {
                    Marshal.FreeHGlobal(detail);
                }
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(info);
        }
        return result;
    }

    public static WinUsbDevice OpenB240Gt()
    {
        var paths = FindB240GtPaths();
        return paths.Count switch
        {
            0 => throw new InvalidOperationException(
                "未找到 Vk-Copl-08（VID_374A/PID_A005）。请检查屏幕 USB 连接"),
            1 => new WinUsbDevice(paths[0]),
            _ => throw new InvalidOperationException("检测到多个 B240-GT 屏幕，暂不自动选择")
        };
    }

    public void InitializeDisplay()
    {
        Exchange("03100400000045230100", 10);
        Exchange("010000000000", 34);
        Exchange("02000100000050", 10);
        Exchange("040000000000", 38);

        // Captured Myth.Cool handshake: device becomes frame-ready after this poll.
        for (var index = 0; index < 36; index++)
        {
            Exchange("0f000400000078563412", 10);
            Thread.Sleep(17);
        }
    }

    public void SendFrame(byte[] bgr565LittleEndian)
    {
        if (bgr565LittleEndian.Length != FrameSize)
            throw new ArgumentException($"帧长度必须是 {FrameSize} 字节");

        Write(FrameStartCommand);
        Read(_frameReply);
        Write(bgr565LittleEndian);
    }

    private void Exchange(string commandHex, int replyLength)
    {
        Write(Convert.FromHexString(commandHex));
        var reply = new byte[replyLength];
        Read(reply);
    }

    private void Write(byte[] data)
    {
        if (!WinUsbWritePipe(_winUsb, OutPipe, data, (uint)data.Length, out var written, IntPtr.Zero))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "USB 写入失败");
        if (written != data.Length)
            throw new IOException($"USB 写入不完整：{written}/{data.Length}");
    }

    private void Read(byte[] data)
    {
        if (!WinUsbReadPipe(_winUsb, InPipe, data, (uint)data.Length, out var read, IntPtr.Zero))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "USB 读取失败");

        // A warm device often answers every handshake command with the same
        // 10-byte ACK, including commands that return 34 or 38 bytes at cold
        // start. No reply payload is consumed, so any non-empty ACK is valid.
        if (read == 0)
            throw new IOException("USB 返回了空确认包");
    }

    private void SetPipeTimeout(byte pipe, uint milliseconds)
    {
        const uint PipeTransferTimeout = 3;
        if (!WinUsbSetPipePolicy(
                _winUsb, pipe, PipeTransferTimeout, sizeof(uint), ref milliseconds))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "设置 USB 超时失败");
    }

    public void Dispose()
    {
        if (_winUsb != IntPtr.Zero)
        {
            WinUsbFree(_winUsb);
            _winUsb = IntPtr.Zero;
        }
        _file.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SpDeviceInterfaceData
    {
        public int Size;
        public Guid InterfaceClassGuid;
        public int Flags;
        public IntPtr Reserved;
    }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevs(
        ref Guid classGuid, string? enumerator, IntPtr hwndParent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInterfaces(
        IntPtr deviceInfoSet, IntPtr deviceInfoData, ref Guid interfaceClassGuid,
        uint memberIndex, ref SpDeviceInterfaceData deviceInterfaceData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceInterfaceDetail(
        IntPtr deviceInfoSet, ref SpDeviceInterfaceData deviceInterfaceData,
        IntPtr deviceInterfaceDetailData, uint deviceInterfaceDetailDataSize,
        out uint requiredSize, IntPtr deviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(
        string fileName, uint desiredAccess, uint shareMode, IntPtr securityAttributes,
        uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

    [DllImport("winusb.dll", EntryPoint = "WinUsb_Initialize", SetLastError = true)]
    private static extern bool WinUsbInitialize(SafeFileHandle deviceHandle, out IntPtr interfaceHandle);

    [DllImport("winusb.dll", EntryPoint = "WinUsb_Free", SetLastError = true)]
    private static extern bool WinUsbFree(IntPtr interfaceHandle);

    [DllImport("winusb.dll", EntryPoint = "WinUsb_WritePipe", SetLastError = true)]
    private static extern bool WinUsbWritePipe(
        IntPtr interfaceHandle, byte pipeId, byte[] buffer, uint bufferLength,
        out uint lengthTransferred, IntPtr overlapped);

    [DllImport("winusb.dll", EntryPoint = "WinUsb_ReadPipe", SetLastError = true)]
    private static extern bool WinUsbReadPipe(
        IntPtr interfaceHandle, byte pipeId, byte[] buffer, uint bufferLength,
        out uint lengthTransferred, IntPtr overlapped);

    [DllImport("winusb.dll", EntryPoint = "WinUsb_SetPipePolicy", SetLastError = true)]
    private static extern bool WinUsbSetPipePolicy(
        IntPtr interfaceHandle, byte pipeId, uint policyType, uint valueLength,
        ref uint value);
}
