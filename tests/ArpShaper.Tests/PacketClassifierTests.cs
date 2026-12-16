using System.Buffers.Binary;
using System.Net;
using ArpShaper;
using Xunit;

namespace ArpShaper.Tests;

public class PacketClassifierTests
{
    private static readonly HashSet<uint> Targets =
    [
        Lan.Key(IPAddress.Parse("192.168.1.23")),
        Lan.Key(IPAddress.Parse("192.168.1.24")),
    ];

    private static byte[] Ipv4(string src, string dst, int ihl = 5)
    {
        var packet = new byte[ihl * 4];
        packet[0] = (byte)(0x40 | ihl);
        packet[8] = 64; // ttl, just to make the header less empty
        packet[9] = 6;  // tcp
        BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(12, 4), Lan.Key(IPAddress.Parse(src)));
        BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(16, 4), Lan.Key(IPAddress.Parse(dst)));
        return packet;
    }

    [Fact]
    public void PacketToATargetCountsAsDownload()
    {
        bool result = PacketClassifier.TryClassify(
            Ipv4("8.8.8.8", "192.168.1.23"), Targets, out uint ip, out bool down);

        Assert.True(result);
        Assert.True(down);
        Assert.Equal(Lan.Key(IPAddress.Parse("192.168.1.23")), ip);
    }

    [Fact]
    public void PacketFromATargetCountsAsUpload()
    {
        bool result = PacketClassifier.TryClassify(
            Ipv4("192.168.1.24", "8.8.8.8"), Targets, out uint ip, out bool down);

        Assert.True(result);
        Assert.False(down);
        Assert.Equal(Lan.Key(IPAddress.Parse("192.168.1.24")), ip);
    }

    [Fact]
    public void LanToLanTrafficBetweenTargetsIsNotShaped()
    {
        Assert.False(PacketClassifier.TryClassify(
            Ipv4("192.168.1.23", "192.168.1.24"), Targets, out _, out _));
    }

    [Fact]
    public void UnrelatedTrafficIsNotShaped()
    {
        Assert.False(PacketClassifier.TryClassify(
            Ipv4("192.168.1.10", "8.8.8.8"), Targets, out _, out _));
    }

    [Fact]
    public void Ipv4OptionsAreAllowed()
    {
        Assert.True(PacketClassifier.TryClassify(
            Ipv4("8.8.8.8", "192.168.1.23", ihl: 6), Targets, out _, out bool down));
        Assert.True(down);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(12)]
    [InlineData(19)]
    public void ShortPacketsAreRejected(int length)
    {
        Assert.False(PacketClassifier.TryClassify(new byte[length], Targets, out _, out _));
    }

    [Fact]
    public void NonIpv4PacketsAreRejected()
    {
        var packet = Ipv4("8.8.8.8", "192.168.1.23");
        packet[0] = 0x60; // IPv6 version nibble
        Assert.False(PacketClassifier.TryClassify(packet, Targets, out _, out _));
    }

    [Fact]
    public void InvalidHeaderLengthIsRejected()
    {
        var packet = Ipv4("8.8.8.8", "192.168.1.23");
        packet[0] = 0x44; // IHL = 4 words = 16 bytes
        Assert.False(PacketClassifier.TryClassify(packet, Targets, out _, out _));
    }

    [Fact]
    public void TruncatedHeaderIsRejected()
    {
        var packet = Ipv4("8.8.8.8", "192.168.1.23", ihl: 6);
        Assert.False(PacketClassifier.TryClassify(packet.AsSpan(0, 20), Targets, out _, out _));
    }
}
