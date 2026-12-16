using System.Runtime.InteropServices;

namespace ArpShaper;

/// <summary>
/// Drops the ICMP redirects Windows would otherwise send when it forwards a
/// packet back out of the same interface. Without this, a target can learn a
/// direct route to the real gateway and bypass the shaper after the first
/// packet. The handle only matches outbound ICMPv4 type 5, so normal traffic is
/// untouched, and it is closed automatically when shaping stops.
/// </summary>
internal sealed class RedirectBlocker : IDisposable
{
    private const int ErrorOperationAborted = 1167;

    private readonly nint _handle;
    private readonly Thread _thread;
    private volatile bool _running = true;
    private long _blocked;
    private int _disposed;

    public RedirectBlocker()
    {
        _handle = WinDivertNative.WinDivertOpen(
            "outbound and icmp and icmp.Type == 5", WinDivertLayer.Network, 0, 0);

        if (_handle == 0 || _handle == -1)
        {
            throw new Exception(
                $"WinDivertOpen for ICMP redirects failed (win32 {Marshal.GetLastWin32Error()}). " +
                "WinDivert.dll and WinDivert64.sys must be next to the exe, and the app must run as administrator.");
        }

        WinDivertNative.WinDivertSetParam(_handle, WinDivertNative.ParamQueueLength, 128);

        _thread = new Thread(Loop) { IsBackground = true, Name = "windivert-redirects" };
        _thread.Start();
    }

    /// <summary>Number of outbound redirects suppressed since start.</summary>
    public long Blocked => Interlocked.Read(ref _blocked);

    private void Loop()
    {
        var buffer = new byte[65535];
        var addr = new WinDivertAddress();

        while (_running)
        {
            if (!WinDivertNative.WinDivertRecv(_handle, buffer, (uint)buffer.Length, out _, ref addr))
            {
                int err = Marshal.GetLastWin32Error();
                if (!_running || err == ErrorOperationAborted) break;
                Thread.Sleep(1);
                continue;
            }

            // Received but deliberately not re-injected: the redirect is dropped.
            Interlocked.Increment(ref _blocked);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;

        _running = false;
        try { WinDivertNative.WinDivertShutdown(_handle, WinDivertShutdown.Both); } catch { /* best effort */ }
        try { WinDivertNative.WinDivertClose(_handle); } catch { /* best effort */ }
        _thread.Join(TimeSpan.FromSeconds(1));
    }
}
