using System.Buffers.Binary;
using System.Net;
using System.Net.NetworkInformation;
using System.Text;
using ArpShaper;
using Xunit;

namespace ArpShaper.Tests;

public class DeviceNamesTests
{
    [Theory]
    [InlineData("DESKTOP-ABC", "192.168.1.10", "DESKTOP-ABC")]
    [InlineData("desktop-abc.lan.", "192.168.1.10", "desktop-abc")]
    [InlineData("Living-Room-TV.local", "192.168.1.42", "Living-Room-TV")]
    [InlineData("localhost", "127.0.0.1", null)]
    [InlineData("192.168.1.10", "192.168.1.10", null)]
    [InlineData("192-168-1-10.lan", "192.168.1.10", null)]
    [InlineData("10.1.168.192.in-addr.arpa", "192.168.1.10", null)]
    [InlineData("", "192.168.1.10", null)]
    [InlineData(null, "192.168.1.10", null)]
    public void NormalizesHostNamesAndRejectsAddressLikeResults(
        string? hostName, string address, string? expected)
    {
        Assert.Equal(expected, DeviceNames.NormalizeHostName(hostName, IPAddress.Parse(address)));
    }

    [Theory]
    [InlineData("00-03-93-AA-BB-CC", "Apple")]
    [InlineData("B8-27-EB-11-22-33", "Raspberry Pi")]
    [InlineData("50-C7-BF-11-22-33", "TP-Link")]
    [InlineData("74-86-6F-5A-5A-3F", "ZTE")]
    [InlineData("18-C5-01-01-19-C2", "Gongjin")]
    [InlineData("B4-2E-99-63-F8-4D", "GIGA-BYTE")]
    [InlineData("00-00-00-11-22-33", null)] // unregistered prefix
    [InlineData("02-00-00-11-22-33", null)] // locally administered
    [InlineData("01-00-5E-11-22-33", null)] // multicast
    public void MapsKnownVendorPrefixesAndRejectsSpecialMacs(string mac, string? expected)
    {
        Assert.Equal(expected, DeviceNames.VendorFor(PhysicalAddress.Parse(mac)));
    }

    [Theory]
    [InlineData("DA-6A-27-92-32-CE", true)]
    [InlineData("A6-BA-2E-51-A6-28", true)]
    [InlineData("BC-45-58-97-91-70", false)]
    [InlineData("74-86-6F-5A-5A-3F", false)]
    public void DetectsPrivateMacAddresses(string mac, bool expected)
    {
        Assert.Equal(expected, DeviceNames.IsLocallyAdministered(PhysicalAddress.Parse(mac)));
    }

    [Fact]
    public void NbstatQueryUsesTheNetBiosWildcardName()
    {
        byte[] query = DeviceNames.BuildNbstatQuery(0x1234);

        Assert.Equal(50, query.Length);
        Assert.Equal(new byte[] { 0x12, 0x34 }, query[..2]);
        Assert.Equal(0, query[2]); // response flag
        Assert.Equal(1, BinaryPrimitives.ReadUInt16BigEndian(query.AsSpan(4, 2))); // QDCOUNT
        Assert.Equal(32, query[12]);
        Assert.Equal("CK" + new string('A', 30), Encoding.ASCII.GetString(query[13..45]));
        Assert.Equal(0, query[45]);
        Assert.Equal(0x0021, BinaryPrimitives.ReadUInt16BigEndian(query.AsSpan(46, 2))); // NBSTAT
        Assert.Equal(1, BinaryPrimitives.ReadUInt16BigEndian(query.AsSpan(48, 2)));      // IN
    }

    [Fact]
    public void NbstatResponseReturnsUniqueWorkstationName()
    {
        byte[] response = NbstatResponse("DESKTOP-ABC", 0x00, group: false);

        Assert.Equal("DESKTOP-ABC", DeviceNames.ParseNbstatResponse(response));
    }

    [Fact]
    public void NbstatResponseFallsBackToGroupName()
    {
        byte[] response = NbstatResponse("WORKGROUP", 0x00, group: true);

        Assert.Equal("WORKGROUP", DeviceNames.ParseNbstatResponse(response));
    }

    [Fact]
    public void NbstatResponseIgnoresTruncatedPackets()
    {
        Assert.Null(DeviceNames.ParseNbstatResponse(ReadOnlySpan<byte>.Empty));
        Assert.Null(DeviceNames.ParseNbstatResponse(new byte[11]));

        byte[] response = NbstatResponse("DESKTOP-ABC");
        Assert.Null(DeviceNames.ParseNbstatResponse(response.AsSpan(0, response.Length - 4)));
    }

    [Fact]
    public void MdnsQueryAsksForTheReverseAddressName()
    {
        byte[] query = DeviceNames.BuildMdnsPtrQuery(IPAddress.Parse("192.168.1.42"));

        Assert.Equal(43, query.Length);
        Assert.Equal(0, BinaryPrimitives.ReadUInt16BigEndian(query.AsSpan(0, 2)));
        Assert.Equal(1, BinaryPrimitives.ReadUInt16BigEndian(query.AsSpan(4, 2)));

        (string name, int next) = ReadDnsName(query, 12);
        Assert.Equal("42.1.168.192.in-addr.arpa", name);
        Assert.Equal(12, BinaryPrimitives.ReadUInt16BigEndian(query.AsSpan(next, 2)));     // PTR
        Assert.Equal(0x8001, BinaryPrimitives.ReadUInt16BigEndian(query.AsSpan(next + 2, 2))); // QU + IN
    }

    [Fact]
    public void MdnsQueryRejectsIpv6()
    {
        Assert.Throws<ArgumentException>(() => DeviceNames.BuildMdnsPtrQuery(IPAddress.IPv6Loopback));
    }

    [Fact]
    public void MdnsResponseReturnsPtrTarget()
    {
        byte[] response = MdnsPtrResponse(
            "42.1.168.192.in-addr.arpa", "Living-Room-TV.local");

        Assert.Equal(
            "Living-Room-TV.local",
            DeviceNames.ParseMdnsPtrResponse(response, IPAddress.Parse("192.168.1.42")));
    }

    [Fact]
    public void MdnsResponseFollowsCompressedOwnerNames()
    {
        byte[] response = MdnsPtrResponseCompressed(
            "42.1.168.192.in-addr.arpa", "Living-Room-TV.local");

        Assert.Equal(
            "Living-Room-TV.local",
            DeviceNames.ParseMdnsPtrResponse(response, IPAddress.Parse("192.168.1.42")));
    }

    [Fact]
    public void MdnsResponseIgnoresPtrForAnotherAddress()
    {
        byte[] response = MdnsPtrResponse(
            "42.1.168.1.in-addr.arpa", "Other.local");

        Assert.Null(DeviceNames.ParseMdnsPtrResponse(
            response, IPAddress.Parse("192.168.1.42")));
    }

    [Fact]
    public void MdnsResponseIgnoresNonPtrAndMalformedRecords()
    {
        IPAddress ip = IPAddress.Parse("192.168.1.42");
        byte[] response = MdnsPtrResponse(
            "42.1.168.192.in-addr.arpa", "Living-Room-TV.local", type: 1); // A, not PTR
        Assert.Null(DeviceNames.ParseMdnsPtrResponse(response, ip));

        byte[] truncated = MdnsPtrResponse("42.1.168.192.in-addr.arpa", "Living-Room-TV.local");
        Assert.Null(DeviceNames.ParseMdnsPtrResponse(truncated.AsSpan(0, truncated.Length - 2), ip));
    }

    private static byte[] NbstatResponse(string name, byte suffix = 0, bool group = false)
    {
        var packet = new List<byte>(new byte[12]);
        packet[7] = 1; // ANCOUNT

        packet.AddRange(EncodeDnsName("WORKSTATION"));
        packet.AddRange(new byte[] { 0x00, 0x21, 0x00, 0x01 }); // NBSTAT, IN
        packet.AddRange(new byte[] { 0x00, 0x00, 0x00, 0x78 }); // TTL 120
        packet.AddRange(new byte[] { 0x00, 0x13 });             // RDLENGTH 19
        packet.Add(1);                                          // one name

        byte[] padded = new byte[15];
        Encoding.ASCII.GetBytes(name, 0, Math.Min(name.Length, 15), padded, 0);
        packet.AddRange(padded);
        packet.Add(suffix);

        ushort flags = group ? (ushort)0x8000 : (ushort)0;
        packet.Add((byte)(flags >> 8));
        packet.Add((byte)flags);

        return packet.ToArray();
    }

    private static byte[] MdnsPtrResponse(string owner, string target, ushort type = 12)
    {
        var packet = new List<byte>(new byte[12]);
        packet[7] = 1; // ANCOUNT

        packet.AddRange(EncodeDnsName(owner));
        packet.Add((byte)(type >> 8));
        packet.Add((byte)type);
        packet.AddRange(new byte[] { 0x00, 0x01 });             // IN
        packet.AddRange(new byte[] { 0x00, 0x00, 0x00, 0x78 }); // TTL 120

        byte[] encodedTarget = EncodeDnsName(target);
        packet.Add((byte)(encodedTarget.Length >> 8));
        packet.Add((byte)encodedTarget.Length);
        packet.AddRange(encodedTarget);

        return packet.ToArray();
    }

    private static byte[] MdnsPtrResponseCompressed(string owner, string target)
    {
        var packet = new List<byte>(new byte[12]);
        packet[5] = 1; // QDCOUNT
        packet[7] = 1; // ANCOUNT

        byte[] encodedOwner = EncodeDnsName(owner);
        packet.AddRange(encodedOwner);
        packet.AddRange(new byte[] { 0x00, 0x0C, 0x00, 0x01 }); // question PTR, IN

        packet.Add(0xC0); // answer owner points at the question name
        packet.Add(0x0C);
        packet.AddRange(new byte[] { 0x00, 0x0C, 0x00, 0x01, 0x00, 0x00, 0x00, 0x78 });

        byte[] encodedTarget = EncodeDnsName(target);
        packet.Add((byte)(encodedTarget.Length >> 8));
        packet.Add((byte)encodedTarget.Length);
        packet.AddRange(encodedTarget);

        return packet.ToArray();
    }

    private static byte[] EncodeDnsName(string name)
    {
        var bytes = new List<byte>();
        foreach (string label in name.TrimEnd('.').Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            byte[] encoded = Encoding.ASCII.GetBytes(label);
            bytes.Add((byte)encoded.Length);
            bytes.AddRange(encoded);
        }

        bytes.Add(0);
        return bytes.ToArray();
    }

    private static (string Name, int Next) ReadDnsName(byte[] packet, int offset)
    {
        var labels = new List<string>();
        while (true)
        {
            byte length = packet[offset++];
            if (length == 0) break;

            labels.Add(Encoding.ASCII.GetString(packet, offset, length));
            offset += length;
        }

        return (string.Join(".", labels), offset);
    }
}
