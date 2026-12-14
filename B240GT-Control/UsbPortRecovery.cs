using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace B240GTControl;

internal static class UsbPortRecovery
{
    private const uint CrSuccess = 0;
    private const uint CmGetDeviceInterfaceListPresent = 0;
    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint FileShareRead = 0x1;
    private const uint FileShareWrite = 0x2;
    private const uint OpenExisting = 3;
    private const uint FileAttributeNormal = 0x80;
    private const uint IoctlUsbHubCyclePort = 0x220444;

    private static readonly Guid UsbHubInterfaceClass =
        new("F18A0E88-C30C-11D0-8815-00A0C906BED8");
    private static DevPropKey DeviceAddressKey = new(
        new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), 30);

    public static void CycleB240GtPort()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        if (!principal.IsInRole(WindowsBuiltInRole.Administrator))
            throw new UnauthorizedAccessException("USB 端口复位需要管理员权限");

        var paths = WinUsbDevice.FindB240GtPaths();
        if (paths.Count != 1)
            throw new InvalidOperationException(paths.Count == 0
                ? "未找到 B240GT 水冷屏 USB 设备"
                : "检测到多个 B240GT 水冷屏，拒绝自动复位端口");

        var instanceId = ParseInstanceId(paths[0]);
        ThrowIfConfigManagerFailed(
            CmLocateDevNode(out var currentNode, instanceId, 0),
            "定位 B240GT USB 设备失败");

        for (var depth = 0; depth < 8; depth++)
        {
            var connectionIndex = ReadConnectionIndex(currentNode);
            ThrowIfConfigManagerFailed(
                CmGetParent(out var parentNode, currentNode, 0),
                "读取 B240GT USB 父设备失败");
            var parentInstanceId = ReadDeviceInstanceId(parentNode);
            var hubInterface = TryGetHubInterface(parentInstanceId);
            if (hubInterface is not null)
            {
                CycleHubPort(hubInterface, connectionIndex);
                return;
            }
            currentNode = parentNode;
        }

        throw new InvalidOperationException("未找到承载 B240GT 的 USB Hub 接口");
    }

    private static string ParseInstanceId(string interfacePath)
    {
        var normalized = interfacePath.StartsWith("\\\\?\\", StringComparison.Ordinal)
            ? interfacePath[4..]
            : interfacePath;
        var parts = normalized.Split('#');
        if (parts.Length < 3 ||
            !parts[1].Equals("vid_374a&pid_a005", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("B240GT USB 接口路径格式无效");
        return $"{parts[0]}\\{parts[1]}\\{parts[2]}".ToUpperInvariant();
    }

    private static uint ReadConnectionIndex(uint deviceNode)
    {
        uint propertyType;
        uint connectionIndex = 0;
        uint size = sizeof(uint);
        var key = DeviceAddressKey;
        ThrowIfConfigManagerFailed(
            CmGetDevNodeProperty(
                deviceNode, ref key, out propertyType,
                ref connectionIndex, ref size, 0),
            "读取 B240GT USB 端口号失败");
        if (connectionIndex == 0)
            throw new InvalidDataException("B240GT USB 端口号为 0");
        return connectionIndex;
    }

    private static string ReadDeviceInstanceId(uint deviceNode)
    {
        var buffer = new StringBuilder(512);
        ThrowIfConfigManagerFailed(
            CmGetDeviceId(deviceNode, buffer, (uint)buffer.Capacity, 0),
            "读取 USB Hub 实例 ID 失败");
        return buffer.ToString();
    }

    private static string? TryGetHubInterface(string hubInstanceId)
    {
        var interfaceClass = UsbHubInterfaceClass;
        var result = CmGetDeviceInterfaceListSize(
            out var characterCount, ref interfaceClass, hubInstanceId,
            CmGetDeviceInterfaceListPresent);
        if (result != CrSuccess || characterCount <= 1)
            return null;
        var buffer = new char[characterCount];
        result = CmGetDeviceInterfaceList(
            ref interfaceClass, hubInstanceId, buffer, characterCount,
            CmGetDeviceInterfaceListPresent);
        if (result != CrSuccess)
            return null;
        var end = Array.IndexOf(buffer, '\0');
        return end > 0 ? new string(buffer, 0, end) : null;
    }

    private static void CycleHubPort(string hubInterface, uint connectionIndex)
    {
        using var hub = CreateFile(
            hubInterface, GenericRead | GenericWrite,
            FileShareRead | FileShareWrite, IntPtr.Zero,
            OpenExisting, FileAttributeNormal, IntPtr.Zero);
        if (hub.IsInvalid)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "无法打开 B240GT 所在 USB Hub");

        var parameters = new UsbCyclePortParameters
        {
            ConnectionIndex = connectionIndex,
            StatusReturned = 0
        };
        if (!DeviceIoControl(
                hub, IoctlUsbHubCyclePort,
                ref parameters, Marshal.SizeOf<UsbCyclePortParameters>(),
                ref parameters, Marshal.SizeOf<UsbCyclePortParameters>(),
                out _, IntPtr.Zero))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "USB Hub 端口掉电复位失败");
        if (parameters.StatusReturned != 0)
            throw new IOException(
                $"USB Hub 返回端口复位状态 0x{parameters.StatusReturned:X8}");
    }

    private static void ThrowIfConfigManagerFailed(uint result, string message)
    {
        if (result == CrSuccess)
            return;
        throw new Win32Exception(CmMapCrToWin32Err(result, 1168), message);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DevPropKey(Guid formatId, uint propertyId)
    {
        public Guid FormatId = formatId;
        public uint PropertyId = propertyId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct UsbCyclePortParameters
    {
        public uint ConnectionIndex;
        public uint StatusReturned;
    }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Locate_DevNodeW")]
    private static extern uint CmLocateDevNode(out uint deviceInstance, string deviceId, uint flags);

    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_Parent")]
    private static extern uint CmGetParent(out uint parentDeviceInstance, uint deviceInstance, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_IDW")]
    private static extern uint CmGetDeviceId(
        uint deviceInstance, StringBuilder buffer, uint bufferLength, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_DevNode_PropertyW")]
    private static extern uint CmGetDevNodeProperty(
        uint deviceInstance, ref DevPropKey propertyKey, out uint propertyType,
        ref uint propertyBuffer, ref uint propertyBufferSize, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_Interface_List_SizeW")]
    private static extern uint CmGetDeviceInterfaceListSize(
        out uint bufferLength, ref Guid interfaceClass, string deviceId, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_Interface_ListW")]
    private static extern uint CmGetDeviceInterfaceList(
        ref Guid interfaceClass, string deviceId, [Out] char[] buffer,
        uint bufferLength, uint flags);

    [DllImport("cfgmgr32.dll", EntryPoint = "CM_MapCrToWin32Err")]
    private static extern int CmMapCrToWin32Err(uint configManagerResult, int defaultError);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(
        string fileName, uint desiredAccess, uint shareMode, IntPtr securityAttributes,
        uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(
        SafeFileHandle device, uint controlCode,
        ref UsbCyclePortParameters inputBuffer, int inputBufferSize,
        ref UsbCyclePortParameters outputBuffer, int outputBufferSize,
        out uint bytesReturned, IntPtr overlapped);
}
