using System.Net;
using System.Net.NetworkInformation;
using ArpShaper;
using Xunit;

namespace ArpShaper.Tests;

public class ArpTests
{
    private static readonly PhysicalAddress Broadcast = PhysicalAddress.Parse("FF-FF-FF-FF-FF-FF");
    private static readonly PhysicalAddress Pc = PhysicalAddress.Parse("00-11-22-33-44-55");
    private static readonly PhysicalAddress Gateway = PhysicalAddress.Parse("AA-BB-CC-DD-EE-FF");
    private static readonly PhysicalAddress Zero = PhysicalAddress.Parse("00-00-00-00-00-00");

    [Fact]
    public void RequestFrameMatchesTheArpWireFormat()
    {
        byte[] frame = Lan.BuildArp(
            Broadcast, Pc, IPAddress.Parse("192.168.1.10"), Zero, IPAddress.Parse("192.168.1.1"), reply: false);

        string expected =
            "FFFFFFFFFFFF" +   // destination MAC
            "001122334455" +   // source MAC
            "0806" +           // ARP
            "0001" +           // Ethernet
            "0800" +           // IPv4
            "0604" +           // hlen/plen
            "0001" +           // request
            "001122334455" +   // sender MAC
            "C0A8010A" +       // sender IP 192.168.1.10
            "000000000000" +   // target MAC
            "C0A80101";        // target IP 192.168.1.1

        Assert.Equal(42, frame.Length);
        Assert.Equal(expected, Convert.ToHexString(frame));
    }

    [Fact]
    public void ReplyFrameCarriesOpcodeAndBothEndpoints()
    {
        byte[] frame = Lan.BuildArp(
            Pc, Gateway, IPAddress.Parse("192.168.1.1"), Pc, IPAddress.Parse("192.168.1.10"), reply: true);

        Assert.Equal(42, frame.Length);
        Assert.Equal(new byte[] { 0x00, 0x02 }, frame[20..22]);              // reply opcode
        Assert.Equal(Gateway.GetAddressBytes(), frame[22..28]);               // sender MAC
        Assert.Equal(IPAddress.Parse("192.168.1.1").GetAddressBytes(), frame[28..32]);
        Assert.Equal(Pc.GetAddressBytes(), frame[32..38]);                    // target MAC
        Assert.Equal(IPAddress.Parse("192.168.1.10").GetAddressBytes(), frame[38..42]);
        Assert.Equal(0x08, frame[12]);
        Assert.Equal(0x06, frame[13]);
    }

    [Fact]
    public void BuildArpRejectsIpv6()
    {
        Assert.Throws<ArgumentException>(() => Lan.BuildArp(
            Broadcast, Pc, IPAddress.IPv6Loopback, Zero, IPAddress.Parse("192.168.1.1"), reply: false));

        Assert.Throws<ArgumentException>(() => Lan.BuildArp(
            Broadcast, Pc, IPAddress.Parse("192.168.1.10"), Zero, IPAddress.IPv6Loopback, reply: false));
    }

    [Theory]
    [InlineData("0.0.0.0", 0u)]
    [InlineData("192.168.1.1", 0xC0A80101u)]
    [InlineData("10.0.0.255", 0x0A0000FFu)]
    [InlineData("255.255.255.255", 0xFFFFFFFFu)]
    public void IpKeyRoundTrips(string address, uint expectedKey)
    {
        var ip = IPAddress.Parse(address);
        Assert.Equal(expectedKey, Lan.Key(ip));
        Assert.Equal(ip, Lan.FromKey(expectedKey));
    }

    [Theory]
    [InlineData("192.168.1.10", "255.255.255.0", "192.168.1.1", "192.168.1.254")]
    [InlineData("10.5.200.10", "255.255.0.0", "10.5.200.1", "10.5.200.254")] // local /24, not 10.5.0.x
    [InlineData("192.168.16.5", "255.255.240.0", "192.168.16.1", "192.168.31.254")]
    [InlineData("192.168.1.6", "255.255.255.254", "192.168.1.6", "192.168.1.7")] // /31
    [InlineData("192.168.1.7", "255.255.255.255", "192.168.1.7", "192.168.1.7")] // /32
    [InlineData("192.168.1.4", "255.255.255.252", "192.168.1.5", "192.168.1.6")] // /30
    [InlineData("255.255.255.254", "255.255.255.255", "255.255.255.254", "255.255.255.254")]
    public void SubnetRangeSkipsNetworkAndBroadcast(
        string ip, string mask, string expectedStart, string expectedEnd)
    {
        var (start, end) = Lan.SubnetRange(IPAddress.Parse(ip), IPAddress.Parse(mask));

        Assert.Equal(Lan.Key(IPAddress.Parse(expectedStart)), start);
        Assert.Equal(Lan.Key(IPAddress.Parse(expectedEnd)), end);
    }

    [Fact]
    public void LargeSubnetIsTrimmedToTheLocal24()
    {
        var (start, end) = Lan.SubnetRange(
            IPAddress.Parse("10.5.200.10"), IPAddress.Parse("255.255.0.0"), maxHosts: 100);

        Assert.Equal(Lan.Key(IPAddress.Parse("10.5.200.1")), start);
        Assert.Equal(Lan.Key(IPAddress.Parse("10.5.200.254")), end);
    }
}
