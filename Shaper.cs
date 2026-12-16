using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ArpShaper;

/// <summary>
/// Captures forwarded IP packets (WinDivert NETWORK_FORWARD layer), paces each target
/// through a token bucket and re-injects. Packets are scheduled, not slept on, so several
/// flows can be in flight at once without blocking each other.
/// </summary>
internal sealed class Shaper : IDisposable
{
    private const int ErrorTimeout = 258;
    private const int ErrorOperationAborted = 1167;
    private const int AddressSize = 80;

    private readonly nint _handle;
    private readonly HashSet<uint> _targets;
    private readonly TokenBucketScheduler _scheduler;
    private readonly PassiveFingerprintTracker _fingerprints = new();

    private readonly ConcurrentDictionary<uint, Stat> _stats = new();
    private readonly PriorityQueue<Item, long> _pending = new();
    private readonly object _lock = new();

    private readonly Thread _rx;
    private readonly Thread _tx;
    private volatile bool _running = true;
    private int _disposed;
    private long _sentBytes;
    private long _captured;
    private long _matched;
    private long _sendErrors;

    private sealed class Item
    {
        public byte[] Data = [];
        public int Len;
        public WinDivertAddress Addr;
        public uint Ip;
        public bool Down;
    }

    private sealed class Stat
    {
        public long Down;
        public long Up;
    }

    public Shaper(double downBytesPerSec, double upBytesPerSec, IEnumerable<uint> targets)
    {
        _targets = targets.ToHashSet();
        _scheduler = new TokenBucketScheduler(
            downBytesPerSec,
            upBytesPerSec,
            Stopwatch.Frequency,
            TimeSpan.FromMilliseconds(250)); // 250 ms of virtual queue, then tail-drop

        timeBeginPeriod(1);

        if (Marshal.SizeOf<WinDivertAddress>() != AddressSize)
        {
            throw new Exception(
                $"WinDivertAddress is {Marshal.SizeOf<WinDivertAddress>()} bytes, expected {AddressSize}");
        }

        _handle = WinDivertNative.WinDivertOpen("ip", WinDivertLayer.NetworkForward, 0, 0);
        if (_handle == 0 || _handle == -1)
        {
            throw new Exception(
                $"WinDivertOpen failed (win32 {Marshal.GetLastWin32Error()}). " +
                "WinDivert.dll and WinDivert64.sys must be next to the exe, and the app must run as administrator.");
        }

        WinDivertNative.WinDivertSetParam(_handle, WinDivertNative.ParamQueueLength, 8192);

        _rx = new Thread(ReceiveLoop) { IsBackground = true, Name = "windivert-rx" };
        _tx = new Thread(SendLoop) { IsBackground = true, Name = "windivert-tx" };
        _rx.Start();
        _tx.Start();
    }

    private void ReceiveLoop()
    {
        var buffer = new byte[65535];
        var addr = new WinDivertAddress();

        while (_running)
        {
            if (!WinDivertNative.WinDivertRecv(_handle, buffer, (uint)buffer.Length, out uint len, ref addr))
            {
                int err = Marshal.GetLastWin32Error();
                if (!_running || err == ErrorOperationAborted) break;
                if (err == ErrorTimeout) continue;

                Thread.Sleep(1);
                continue;
            }

            Interlocked.Increment(ref _captured);

            if (!PacketClassifier.TryClassify(buffer.AsSpan(0, (int)len), _targets, out uint ip, out bool down))
            {
                SendNow(buffer, (int)len, addr);
                continue;
            }

            Interlocked.Increment(ref _matched);

            // Traffic coming *from* a client device is the only place a phone,
            // laptop or console reveals its own User-Agent or TLS SNI.
            if (!down)
            {
                try
                {
                    if (PassiveSniffer.TryObserve(buffer.AsSpan(0, (int)len), out var observation))
                        _fingerprints.Observe(ip, observation);
                }
                catch
                {
                    // Malformed traffic must never interrupt shaping.
                }
            }

            double rate = down ? _scheduler.DownBytesPerSec : _scheduler.UpBytesPerSec;
            if (rate <= 0)
            {
                SendNow(buffer, (int)len, addr);
                continue;
            }

            Enqueue(buffer, (int)len, addr, ip, down);
        }
    }

    private void Enqueue(byte[] buffer, int len, WinDivertAddress addr, uint ip, bool down)
    {
        lock (_lock)
        {
            if (!_scheduler.TrySchedule(ip, down, len, Stopwatch.GetTimestamp(), out long due))
                return; // virtual queue full: tail-drop, scheduler counted it

            _pending.Enqueue(new Item
            {
                Data = buffer.AsSpan(0, len).ToArray(),
                Len = len,
                Addr = addr,
                Ip = ip,
                Down = down,
            }, due);
        }
    }

    private void SendLoop()
    {
        while (_running)
        {
            Item? item = null;
            lock (_lock)
            {
                if (_pending.TryPeek(out var head, out long due) && due <= Stopwatch.GetTimestamp())
                    item = _pending.Dequeue();
            }

            if (item is null)
            {
                Thread.Sleep(1);
                continue;
            }

            Send(item);
        }
    }

    private void SendNow(byte[] buffer, int len, WinDivertAddress addr)
    {
        if (!WinDivertNative.WinDivertSend(_handle, buffer, (uint)len, out _, ref addr))
        {
            Interlocked.Increment(ref _sendErrors);
            return;
        }

        Interlocked.Add(ref _sentBytes, len);
    }

    private void Send(Item it)
    {
        if (!WinDivertNative.WinDivertSend(_handle, it.Data, (uint)it.Len, out _, ref it.Addr))
        {
            Interlocked.Increment(ref _sendErrors);
            return;
        }

        Interlocked.Add(ref _sentBytes, it.Len);
        var stat = _stats.GetOrAdd(it.Ip, _ => new Stat());
        if (it.Down) Interlocked.Add(ref stat.Down, it.Len);
        else Interlocked.Add(ref stat.Up, it.Len);
    }

    public int QueueDepth
    {
        get { lock (_lock) return _pending.Count; }
    }

    public long Dropped => _scheduler.Dropped;

    /// <summary>All forwarded IPv4 packets seen by WinDivert.</summary>
    public long Captured => Interlocked.Read(ref _captured);

    /// <summary>Forwarded packets that belong to one of the shaped targets.</summary>
    public long Matched => Interlocked.Read(ref _matched);

    /// <summary>Packets WinDivert refused to re-inject.</summary>
    public long SendErrors => Interlocked.Read(ref _sendErrors);

    /// <summary>User-Agent / SNI hints observed from target devices so far.</summary>
    public IReadOnlyDictionary<uint, PassiveFingerprint> Fingerprints =>
        _fingerprints.Snapshot();

    public (long TotalBytes, List<(uint Ip, long Down, long Up)> PerTarget) Snapshot()
    {
        var list = new List<(uint, long, long)>(_stats.Count);
        foreach (var kv in _stats)
            list.Add((kv.Key, Interlocked.Read(ref kv.Value.Down), Interlocked.Read(ref kv.Value.Up)));
        return (Interlocked.Read(ref _sentBytes), list);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;

        _running = false;
        try { WinDivertNative.WinDivertShutdown(_handle, WinDivertShutdown.Both); } catch { /* best effort */ }
        try { WinDivertNative.WinDivertClose(_handle); } catch { /* best effort */ }
        _rx.Join(TimeSpan.FromSeconds(1));
        _tx.Join(TimeSpan.FromSeconds(1));
        timeEndPeriod(1);
    }

    [DllImport("winmm.dll")]
    private static extern uint timeBeginPeriod(uint ms);

    [DllImport("winmm.dll")]
    private static extern uint timeEndPeriod(uint ms);
}
