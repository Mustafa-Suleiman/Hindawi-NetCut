namespace ArpShaper;

/// <summary>
/// Per-(target, direction) virtual queue. Each packet is assigned a send
/// timestamp based on the target's rate; when the virtual queue is more than
/// <c>maxDelay</c> behind real time the packet is dropped instead of queued,
/// which is what makes TCP back off.
///
/// Pure time arithmetic (no clock, no native calls) so it can be tested with a
/// synthetic clock.
/// </summary>
internal sealed class TokenBucketScheduler
{
    private readonly double _downBytesPerSec;
    private readonly double _upBytesPerSec;
    private readonly long _ticksPerSecond;
    private readonly long _maxDelayTicks;
    private readonly Dictionary<(uint Ip, bool Down), long> _nextFree = new();
    private long _dropped;

    public TokenBucketScheduler(
        double downBytesPerSec,
        double upBytesPerSec,
        long ticksPerSecond,
        TimeSpan maxDelay)
    {
        if (ticksPerSecond <= 0) throw new ArgumentOutOfRangeException(nameof(ticksPerSecond));
        if (maxDelay < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(maxDelay));

        _downBytesPerSec = downBytesPerSec;
        _upBytesPerSec = upBytesPerSec;
        _ticksPerSecond = ticksPerSecond;
        _maxDelayTicks = (long)(maxDelay.TotalSeconds * ticksPerSecond);
    }

    public double DownBytesPerSec => _downBytesPerSec;
    public double UpBytesPerSec => _upBytesPerSec;

    public long Dropped => Interlocked.Read(ref _dropped);

    /// <summary>
    /// Computes the send time for a packet. Returns false when the packet must be
    /// dropped because the target's queue is already saturated.
    /// </summary>
    public bool TrySchedule(uint ip, bool down, int bytes, long nowTicks, out long dueTicks)
    {
        dueTicks = nowTicks;

        double rate = down ? _downBytesPerSec : _upBytesPerSec;
        if (rate <= 0)
        {
            // No limit configured for this direction: send immediately.
            return true;
        }

        long cost = (long)Math.Ceiling(bytes * (double)_ticksPerSecond / rate);
        if (cost < 0) cost = 0;

        var key = (ip, down);
        if (!_nextFree.TryGetValue(key, out long nextFree))
            nextFree = nowTicks;

        long due = Math.Max(nowTicks, nextFree);
        if (due - nowTicks > _maxDelayTicks)
        {
            Interlocked.Increment(ref _dropped);
            return false;
        }

        _nextFree[key] = due + cost;
        dueTicks = due;
        return true;
    }
}
