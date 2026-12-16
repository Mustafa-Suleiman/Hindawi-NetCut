using ArpShaper;
using Xunit;

namespace ArpShaper.Tests;

public class TokenBucketSchedulerTests
{
    private static TokenBucketScheduler Scheduler(
        double down = 1000, double up = 500, long ticksPerSecond = 1000, int maxDelayMs = 250) =>
        new(down, up, ticksPerSecond, TimeSpan.FromMilliseconds(maxDelayMs));

    [Fact]
    public void FirstPacketIsDueImmediately()
    {
        var s = Scheduler();
        Assert.True(s.TrySchedule(1, down: true, bytes: 100, nowTicks: 5000, out long due));
        Assert.Equal(5000, due);
        Assert.Equal(0, s.Dropped);
    }

    [Fact]
    public void SubsequentPacketsArePacedByTheirSize()
    {
        var s = Scheduler();

        Assert.True(s.TrySchedule(1, true, 100, 0, out long first));
        Assert.True(s.TrySchedule(1, true, 100, 0, out long second));
        Assert.True(s.TrySchedule(1, true, 50, 0, out long third));

        Assert.Equal(0, first);
        Assert.Equal(100, second);   // 100 B at 1000 B/s = 100 ms
        Assert.Equal(200, third);    // +50 ms

        Assert.True(s.TrySchedule(1, true, 50, 0, out long fourth));
        Assert.Equal(250, fourth);   // exactly at the 250 ms cap is still accepted
        Assert.False(s.TrySchedule(1, true, 50, 0, out _)); // 300 ms is too far behind
    }

    [Fact]
    public void PacketBeyondMaxDelayIsDropped()
    {
        var s = Scheduler();

        Assert.True(s.TrySchedule(1, true, 100, 0, out _)); // next 100
        Assert.True(s.TrySchedule(1, true, 100, 0, out _)); // next 200
        Assert.True(s.TrySchedule(1, true, 100, 0, out _)); // next 300
        Assert.False(s.TrySchedule(1, true, 100, 0, out _)); // due 300 > 250

        Assert.Equal(1, s.Dropped);
    }

    [Fact]
    public void DroppedPacketDoesNotConsumeQueueSpace()
    {
        var s = Scheduler();

        Assert.True(s.TrySchedule(1, true, 100, 0, out _));  // next 100
        Assert.True(s.TrySchedule(1, true, 100, 0, out _));  // next 200
        Assert.True(s.TrySchedule(1, true, 100, 0, out _));  // next 300
        Assert.False(s.TrySchedule(1, true, 100, 0, out _)); // dropped, next stays 300
        Assert.Equal(1, s.Dropped);

        // Once the clock reaches the queued send time, the queue accepts again.
        Assert.True(s.TrySchedule(1, true, 100, 300, out long due));
        Assert.Equal(300, due);
    }

    [Fact]
    public void DirectionsAndTargetsHaveIndependentBuckets()
    {
        var s = Scheduler();

        Assert.True(s.TrySchedule(ip: 1, down: true, 100, 0, out long aDown));
        Assert.True(s.TrySchedule(ip: 1, down: false, 100, 0, out long aUp));
        Assert.True(s.TrySchedule(ip: 2, down: true, 100, 0, out long bDown));

        Assert.Equal(0, aDown);
        Assert.Equal(0, aUp);
        Assert.Equal(0, bDown);

        // The upload bucket uses 500 B/s, so the next upload packet costs 200 ms.
        Assert.True(s.TrySchedule(ip: 1, down: false, 100, 0, out long aUp2));
        Assert.Equal(200, aUp2);
    }

    [Fact]
    public void ZeroRateMeansUnlimited()
    {
        var s = Scheduler(down: 0, up: 0);

        for (int i = 0; i < 100; i++)
            Assert.True(s.TrySchedule(1, true, 1500, i, out long due) && due == i);

        Assert.Equal(0, s.Dropped);
    }

    [Fact]
    public void DroppedCounterAccumulates()
    {
        var s = Scheduler(maxDelayMs: 0);

        Assert.True(s.TrySchedule(1, true, 1, 0, out _));
        Assert.False(s.TrySchedule(1, true, 1, 0, out _));
        Assert.False(s.TrySchedule(1, true, 1, 0, out _));

        Assert.Equal(2, s.Dropped);
    }
}
