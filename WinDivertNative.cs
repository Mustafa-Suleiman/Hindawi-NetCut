using System.Runtime.InteropServices;

namespace ArpShaper;

internal enum WinDivertLayer
{
    Network = 0,
    NetworkForward = 1,
}

internal enum WinDivertShutdown
{
    Recv = 0x1,
    Send = 0x2,
    Both = 0x3,
}

/// <summary>
/// WinDivert 2.2 ABI. The native struct is 80 bytes:
///   8  timestamp
///   4  layer/event/flags bitfield
///   4  reserved
///  64  union (network data / flow data / socket data / reflect data)
/// IfIdx/SubIfIdx live at offsets 16/20 inside that union. Getting this wrong
/// corrupts memory on the first packet, so the size and offsets are asserted
/// when the native handle is opened.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct WinDivertAddress
{
    public long Timestamp;   // offset 0
    public uint Flags;       // offset 8  (Layer:8, Event:8, Sniffed:1, Outbound:1, ...)
    public uint Reserved2;   // offset 12
    public uint IfIdx;       // offset 16 (union)
    public uint SubIfIdx;    // offset 20 (union)
    private ulong _union0;   // offset 24
    private ulong _union1;   // offset 32
    private ulong _union2;   // offset 40
    private ulong _union3;   // offset 48
    private ulong _union4;   // offset 56
    private ulong _union5;   // offset 64
    private ulong _union6;   // offset 72
    // total: 80 bytes
}

internal static class WinDivertNative
{
    private const string Dll = "WinDivert.dll";

    public const int ParamQueueLength = 0;
    public const int ParamQueueTime = 1;

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, SetLastError = true)]
    public static extern nint WinDivertOpen(
        [MarshalAs(UnmanagedType.LPStr)] string filter, WinDivertLayer layer, short priority, ulong flags);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, SetLastError = true)]
    public static extern bool WinDivertRecv(
        nint handle, byte[] packet, uint packetLen, out uint recvLen, ref WinDivertAddress addr);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, SetLastError = true)]
    public static extern bool WinDivertSend(
        nint handle, byte[] packet, uint packetLen, out uint sendLen, ref WinDivertAddress addr);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, SetLastError = true)]
    public static extern bool WinDivertShutdown(nint handle, WinDivertShutdown how);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, SetLastError = true)]
    public static extern bool WinDivertClose(nint handle);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, SetLastError = true)]
    public static extern bool WinDivertSetParam(nint handle, int param, ulong value);
}
