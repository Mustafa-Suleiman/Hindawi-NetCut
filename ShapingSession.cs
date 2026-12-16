using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace ArpShaper;

internal sealed record TargetRate(IPAddress Ip, double DownMbps, double UpMbps);

internal sealed record SessionStatus(
    bool Shaping,
    double TotalMbps,
    IReadOnlyDictionary<uint, TargetRate> Targets,
    int QueueDepth,
    long Dropped,
    TimeSpan Elapsed,
    long Captured = 0,
    long Matched = 0,
    long SendErrors = 0,
    long RedirectsBlocked = 0,
    IReadOnlyDictionary<uint, PassiveFingerprint>? Fingerprints = null);

/// <summary>Chooses which discovered hosts to shape.</summary>
internal static class TargetSelector
{
    public static IReadOnlyList<Host> Select(
        IReadOnlyDictionary<uint, Host> hosts,
        IReadOnlyList<IPAddress> requested,
        IPAddress self,
        IPAddress gateway)
    {
        uint selfKey = Lan.Key(self);
        uint gatewayKey = Lan.Key(gateway);

        if (requested.Count == 0)
        {
            return hosts
                .Where(kv => kv.Key != selfKey && kv.Key != gatewayKey)
                .OrderBy(kv => kv.Key)
                .Select(kv => kv.Value)
                .ToList();
        }

        var result = new List<Host>(requested.Count);
        var seen = new HashSet<uint>();

        foreach (var ip in requested)
        {
            if (ip.AddressFamily != AddressFamily.InterNetwork)
                throw new ArgumentException($"target '{ip}' is not an IPv4 address");

            uint key = Lan.Key(ip);
            if (key == selfKey)
                throw new ArgumentException("this PC cannot be a target");
            if (key == gatewayKey)
                throw new ArgumentException("the gateway cannot be a target");

            if (!hosts.TryGetValue(key, out var host))
                throw new ArgumentException($"target {ip} did not answer ARP");

            if (seen.Add(key)) result.Add(host);
        }

        return result;
    }
}

/// <summary>
/// Owns one shaping run: routing setup, ARP spoofing, WinDivert shaping and the
/// live rate meter. Shared by the CLI and the desktop UI.
/// </summary>
internal sealed class ShapingSession : IDisposable
{
    private readonly object _gate = new();
    private readonly object _statusGate = new();

    private readonly AdapterInfo _adapter;
    private readonly Host _gateway;
    private readonly IReadOnlyList<Host> _targets;
    private readonly uint _downKbps;
    private readonly uint _upKbps;
    private readonly bool _noShape;
    private readonly bool _observeTraffic;
    private readonly Action<string>? _log;

    private Lan? _lan;
    private Spoofer? _spoofer;
    private Shaper? _shaper;
    private RedirectBlocker? _redirectBlocker;
    private bool _forwardingSet;
    private int? _ifIndex;
    private bool _running;
    private long _startedTicks;

    private long _lastTicks;
    private long _lastTotal;
    private Dictionary<uint, (long Down, long Up)> _last = new();

    public ShapingSession(
        AdapterInfo adapter,
        Host gateway,
        IReadOnlyList<Host> targets,
        uint downKbps,
        uint upKbps,
        bool noShape,
        Action<string>? log = null,
        bool observeTraffic = false)
    {
        if (targets.Count == 0) throw new ArgumentException("at least one target is required", nameof(targets));
        if (!noShape && (downKbps == 0 || upKbps == 0))
            throw new ArgumentException("down and up rates must be greater than zero");

        _adapter = adapter;
        _gateway = gateway;
        _targets = targets;
        _downKbps = downKbps;
        _upKbps = upKbps;
        _noShape = noShape;
        _log = log;
        _observeTraffic = observeTraffic;
    }

    public AdapterInfo Adapter => _adapter;
    public IReadOnlyList<Host> Targets => _targets;
    public bool ShapingEnabled => !_noShape;

    public bool IsRunning
    {
        get { lock (_gate) return _running; }
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_running) throw new InvalidOperationException("shaping is already running");
            if (!Networks.IsElevated())
                throw new InvalidOperationException(
                    "administrator rights are required. Restart the app as administrator.");

            _log?.Invoke($"opening capture on {_adapter.Name} ({_adapter.LocalIp}) ...");
            var lan = Lan.OpenFor(_adapter);
            Spoofer? spoofer = null;
            Shaper? shaper = null;
            RedirectBlocker? redirectBlocker = null;
            bool forwardingSet = false;
            int? ifIndex = _adapter.Index;

            try
            {
                if (ifIndex is int idx)
                {
                    try
                    {
                        Networks.SetForwarding(idx, true);
                        forwardingSet = true;
                    }
                    catch (Exception ex)
                    {
                        _log?.Invoke($"warning: could not enable IPv4 forwarding: {ex.Message}");
                    }
                }

                redirectBlocker = new RedirectBlocker();
                spoofer = new Spoofer(lan, _gateway.Mac, _targets);
                spoofer.Start();

                if (!_noShape || _observeTraffic)
                {
                    _log?.Invoke(_noShape
                        ? "opening passive identification capture ..."
                        : "starting packet shaper ...");
                    shaper = new Shaper(
                        _noShape ? 0 : _downKbps * 125.0,
                        _noShape ? 0 : _upKbps * 125.0,
                        _targets.Select(t => Lan.Key(t.Ip)));
                }

                Networks.KeepAwake(true);

                _lan = lan;
                _spoofer = spoofer;
                _shaper = shaper;
                _redirectBlocker = redirectBlocker;
                _forwardingSet = forwardingSet;
                _ifIndex = ifIndex;
                _running = true;
                _startedTicks = Stopwatch.GetTimestamp();
                _lastTicks = _startedTicks;
                _lastTotal = 0;
                _last.Clear();

                _log?.Invoke($"spoofing {_targets.Count} device(s)" +
                             (_noShape
                                 ? _observeTraffic ? " for passive identification" : " with shaping disabled"
                                 : "") + ".");
                if (shaper is not null && !_noShape)
                    _log?.Invoke($"limit: {_downKbps} kbit/s down / {_upKbps} kbit/s up per device.");
            }
            catch
            {
                try { shaper?.Dispose(); } catch { /* best effort */ }
                try { spoofer?.Dispose(); } catch { /* best effort */ }
                try { redirectBlocker?.Dispose(); } catch { /* best effort */ }
                if (forwardingSet && ifIndex is int i)
                {
                    try { Networks.SetForwarding(i, false); } catch { /* best effort */ }
                }
                try { lan.Dispose(); } catch { /* best effort */ }
                Networks.KeepAwake(false);
                _log?.Invoke("start failed; ARP restored and forwarding disabled.");
                throw;
            }
        }
    }

    public void Stop()
    {
        Shaper? shaper;
        Spoofer? spoofer;
        RedirectBlocker? redirectBlocker;
        Lan? lan;
        bool forwardingSet;
        int? ifIndex;

        lock (_gate)
        {
            if (!_running && _lan is null && _spoofer is null && _shaper is null && _redirectBlocker is null)
                return;

            _running = false;
            shaper = _shaper;
            spoofer = _spoofer;
            redirectBlocker = _redirectBlocker;
            lan = _lan;
            forwardingSet = _forwardingSet;
            ifIndex = _ifIndex;
            _shaper = null;
            _spoofer = null;
            _redirectBlocker = null;
            _lan = null;
            _forwardingSet = false;
            _ifIndex = null;
        }

        _log?.Invoke("restoring ARP mappings ...");

        try { shaper?.Dispose(); } catch { /* best effort */ }
        try { spoofer?.Dispose(); } catch { /* best effort */ }
        try { redirectBlocker?.Dispose(); } catch { /* best effort */ }

        if (forwardingSet && ifIndex is int idx)
        {
            try { Networks.SetForwarding(idx, false); } catch { /* best effort */ }
        }

        try { lan?.Dispose(); } catch { /* best effort */ }
        Networks.KeepAwake(false);

        _log?.Invoke("ARP restored; IPv4 forwarding disabled.");
    }

    /// <summary>
    /// One rate sample. Rates are computed from the byte counters since the last
    /// call, so poll this roughly once per second.
    /// </summary>
    public SessionStatus ReadStatus()
    {
        lock (_statusGate)
        {
            Shaper? shaper;
            RedirectBlocker? redirectBlocker;
            bool running;
            long startedTicks;

            lock (_gate)
            {
                shaper = _shaper;
                redirectBlocker = _redirectBlocker;
                running = _running;
                startedTicks = _startedTicks;
            }

            long now = Stopwatch.GetTimestamp();
            TimeSpan elapsed = running && startedTicks != 0
                ? TimeSpan.FromSeconds(Math.Max(0, now - startedTicks) / (double)Stopwatch.Frequency)
                : TimeSpan.Zero;

            var rates = new Dictionary<uint, TargetRate>(_targets.Count);
            foreach (var t in _targets)
                rates[Lan.Key(t.Ip)] = new TargetRate(t.Ip, 0, 0);

            if (shaper is null)
            {
                _last.Clear();
                _lastTotal = 0;
                _lastTicks = now;
                return new SessionStatus(false, 0, rates, 0, 0, elapsed);
            }

            var fingerprints = shaper.Fingerprints;

            var snap = shaper.Snapshot();
            double secs = (now - _lastTicks) / (double)Stopwatch.Frequency;
            secs = Math.Clamp(secs, 0.25, 60.0);

            double totalMbps = Math.Max(0, snap.TotalBytes - _lastTotal) * 8.0 / secs / 1_000_000.0;

            var current = new Dictionary<uint, (long Down, long Up)>(snap.PerTarget.Count);
            foreach (var s in snap.PerTarget)
                current[s.Ip] = (s.Down, s.Up);

            foreach (var t in _targets)
            {
                uint key = Lan.Key(t.Ip);
                current.TryGetValue(key, out var cur);
                _last.TryGetValue(key, out var prev);

                double down = Math.Max(0, cur.Down - prev.Down) * 8.0 / secs / 1_000_000.0;
                double up = Math.Max(0, cur.Up - prev.Up) * 8.0 / secs / 1_000_000.0;
                rates[key] = new TargetRate(t.Ip, down, up);
            }

            _last = current;
            _lastTotal = snap.TotalBytes;
            _lastTicks = now;

            return new SessionStatus(
                true,
                totalMbps,
                rates,
                shaper.QueueDepth,
                shaper.Dropped,
                elapsed,
                shaper.Captured,
                shaper.Matched,
                shaper.SendErrors,
                redirectBlocker?.Blocked ?? 0,
                fingerprints);
        }
    }

    public void Dispose() => Stop();
}
