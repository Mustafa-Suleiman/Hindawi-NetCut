using System.Net;
using System.Text;
using ArpShaper;
using Xunit;

namespace ArpShaper.Tests;

public class IdentificationTests
{
    // ------------------------------------------------------------------ vendor

    [Theory]
    [InlineData("Gongjin", "Router", "Gongjin router")]
    [InlineData("TP-Link", "Router", "TP-Link router")]
    [InlineData("Roku", "Streaming", "Roku")]
    [InlineData("Sonos", "Speaker", "Sonos speaker")]
    [InlineData("Nintendo", "Console", "Nintendo console")]
    [InlineData("Espressif", "SmartHome", "Smart home device")]
    [InlineData("Synology", "Nas", "NAS")]
    [InlineData("Brother", "Printer", "Printer")]
    [InlineData("Hikvision", "Camera", "IP camera")]
    [InlineData("Raspberry Pi", "Computer", "Raspberry Pi")]
    public void VendorMapsSinglePurposeBrandsToAType(
        string vendor, string category, string name)
    {
        DeviceTypeInfo type = DeviceTypeGuesser.FromVendor(vendor);
        Assert.True(type.IsKnown);
        Assert.Equal(Enum.Parse<DeviceCategory>(category), type.Category);
        Assert.Equal(name, type.Name);
        Assert.Contains("MAC vendor", type.Tooltip);
    }

    [Fact]
    public void BroadConsumerBrandsStayAGenericVendorDevice()
    {
        DeviceTypeInfo apple = DeviceTypeGuesser.FromVendor("Apple");
        Assert.True(apple.IsKnown);
        Assert.Equal(DeviceCategory.Unknown, apple.Category);
        Assert.Equal("Apple device", apple.Name);
    }

    [Fact]
    public void MissingVendorStaysUnknown()
    {
        Assert.False(DeviceTypeGuesser.FromVendor(null).IsKnown);
        Assert.False(DeviceTypeGuesser.FromVendor("").IsKnown);
    }

    // ------------------------------------------------------------------ from name / web labels

    [Theory]
    [InlineData("OpenWrt router", "OpenWrt router")]
    [InlineData("Synology NAS", "Synology NAS")]
    [InlineData("TP-Link router", "TP-Link router")]
    [InlineData("Router", "Router")]
    public void WebStyleLabelsClassifyAsRoutersAndNas(string label, string expected)
    {
        DeviceTypeInfo type = DeviceTypeGuesser.FromName(label, "web interface");
        Assert.True(type.IsKnown);
        Assert.Equal(expected, type.Name);
    }

    // ------------------------------------------------------------------ mDNS

    [Fact]
    public void GoogleCastServicesTypeAChromecast()
    {
        DeviceTypeInfo type = DeviceTypeGuesser.FromMdns(
            new[] { "_googlecast._tcp.local" },
            "Living Room TV",
            "Chromecast Ultra");

        Assert.Equal(DeviceCategory.Streaming, type.Category);
        Assert.Equal("Chromecast", type.Name);
        Assert.Contains("Chromecast Ultra", type.Tooltip);
    }

    [Fact]
    public void AirPlayAndHomeKitServicesTypeDevices()
    {
        DeviceTypeInfo appletv = DeviceTypeGuesser.FromMdns(
            new[] { "_airplay._tcp.local", "_companion-link._tcp.local" },
            "Apple TV",
            "AppleTV14,1");
        Assert.Equal(DeviceCategory.Streaming, appletv.Category);
        Assert.Equal("Apple TV", appletv.Name);

        DeviceTypeInfo laptop = DeviceTypeGuesser.FromMdns(
            new[] { "_companion-link._tcp.local" },
            "Suli's MacBook Pro");
        Assert.Equal(DeviceCategory.Computer, laptop.Category);

        DeviceTypeInfo hue = DeviceTypeGuesser.FromMdns(
            new[] { "_hap._tcp.local" },
            "Hue Bridge");
        Assert.Equal(DeviceCategory.SmartHome, hue.Category);
        Assert.Equal("Philips Hue", hue.Name);
    }

    [Fact]
    public void TvPrinterAndSpeakerServicesAreTyped()
    {
        Assert.Equal(
            DeviceCategory.Television,
            DeviceTypeGuesser.FromMdns(new[] { "_samsungmsf._tcp.local" }, "Living Room").Category);
        Assert.Equal(
            DeviceCategory.Television,
            DeviceTypeGuesser.FromMdns(new[] { "_lg-smart-device._tcp.local" }, "Bedroom").Category);
        Assert.Equal(
            DeviceCategory.Speaker,
            DeviceTypeGuesser.FromMdns(new[] { "_sonos._tcp.local" }, "Kitchen").Category);

        DeviceTypeInfo printer = DeviceTypeGuesser.FromMdns(
            new[] { "_ipp._tcp.local" },
            "Brother HL-L2350DW");
        Assert.Equal(DeviceCategory.Printer, printer.Category);
    }

    [Fact]
    public void PtrQueryAsksForAUnicastPtrAnswer()
    {
        byte[] query = MdnsDiscovery.BuildPtrQuery("_googlecast._tcp.local", id: 0x1234);

        Assert.True(query.Length > 20);
        Assert.Equal(0x12, query[0]);
        Assert.Equal(0x34, query[1]);
        Assert.Equal(0x00, query[2]); // standard query
        Assert.Equal(0x00, query[3]);
        Assert.Equal(0x00, query[4]);
        Assert.Equal(0x01, query[5]); // QDCOUNT = 1
        Assert.Equal(0x0B, query[12]); // "_googlecast"
        Assert.Equal("_googlecast", Encoding.ASCII.GetString(query, 13, 11));
        Assert.Equal(4, query[24]); // "_tcp"
        int tail = query.Length - 4;
        Assert.Equal(0, query[tail - 1]); // root label
        Assert.Equal(0, query[tail]);
        Assert.Equal(12, query[tail + 1]); // PTR
        Assert.Equal(0x80, query[tail + 2]); // QU bit set
        Assert.Equal(0x01, query[tail + 3]);
    }

    [Fact]
    public void EmptyServiceNameProducesNoQuery()
    {
        Assert.Empty(MdnsDiscovery.BuildPtrQuery(""));
        Assert.Contains("_googlecast._tcp.local", MdnsDiscovery.ServiceTypes);
        Assert.Contains("_airplay._tcp.local", MdnsDiscovery.ServiceTypes);
    }

    [Fact]
    public void CollectorMapsPtrSrvTxtAndARecordsToAnIp()
    {
        var ip = IPAddress.Parse("192.168.1.50");
        uint key = Lan.Key(ip);

        byte[] packet = Response(
            ("_googlecast._tcp.local", 12, EncodeName("Living Room TV._googlecast._tcp.local")),
            ("Living Room TV._googlecast._tcp.local", 33,
                EncodeSrv(8009, "Chromecast-1234.local")),
            ("Living Room TV._googlecast._tcp.local", 16,
                EncodeTxt("md=Chromecast Ultra", "fn=Living Room TV")),
            ("Chromecast-1234.local", 1, new byte[] { 192, 168, 1, 50 }));

        var collector = new MdnsCollector();
        collector.Add(packet);
        var devices = collector.BuildDevices(new HashSet<uint> { key });

        Assert.True(devices.TryGetValue(key, out MdnsDevice? device));
        Assert.NotNull(device);
        Assert.Equal("Living Room TV", device!.Name);
        Assert.Equal("Living Room TV", device.InstanceName);
        Assert.Equal("Chromecast Ultra", device.Model);
        Assert.Contains("_googlecast._tcp.local", device.Services);
        Assert.Contains("md=Chromecast Ultra", device.Txt);

        DeviceTypeInfo type = DeviceTypeGuesser.FromMdns(
            device.Services, device.InstanceName, device.Model, device.Txt);
        Assert.Equal(DeviceCategory.Streaming, type.Category);
    }

    [Fact]
    public void CollectorHandlesCompressedNamesAndFallsBackToTheSourceIp()
    {
        var ip = IPAddress.Parse("192.168.1.60");
        uint key = Lan.Key(ip);

        // PTR target is "Living Room TV" + a pointer to the service name at offset 12.
        byte[] compressedPtr = EncodeNameWithPointer("Living Room TV", 12);
        byte[] packet = Response(
            ("_googlecast._tcp.local", 12, compressedPtr),
            ("Living Room TV._googlecast._tcp.local", 33, EncodeSrv(8009, "living.local")),
            ("Living Room TV._googlecast._tcp.local", 16, EncodeTxt("md=Chromecast")));

        var collector = new MdnsCollector();
        collector.Add(packet, ip);
        var devices = collector.BuildDevices(new HashSet<uint> { key });

        Assert.True(devices.TryGetValue(key, out MdnsDevice? device));
        Assert.Equal("Living Room TV", device!.Name);
        Assert.Equal("Chromecast", device.Model);
    }

    [Fact]
    public void CollectorIgnoresQueriesAndOtherSubnets()
    {
        var ip = IPAddress.Parse("192.168.1.70");
        byte[] query = new byte[]
        {
            0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0,
            0x0B, (byte)'_', (byte)'g', (byte)'o', (byte)'o', (byte)'g', (byte)'l', (byte)'e',
            (byte)'c', (byte)'a', (byte)'s', (byte)'t', 4, (byte)'_', (byte)'t', (byte)'c',
            (byte)'p', 5, (byte)'l', (byte)'o', (byte)'c', (byte)'a', (byte)'l', 0, 0, 12, 0, 1,
        };

        var collector = new MdnsCollector();
        collector.Add(query, ip);
        Assert.Empty(collector.BuildDevices(new HashSet<uint> { Lan.Key(ip) }));

        var other = IPAddress.Parse("192.168.1.80");
        byte[] packet = Response(
            ("_googlecast._tcp.local", 12, EncodeName("TV._googlecast._tcp.local")),
            ("TV._googlecast._tcp.local", 33, EncodeSrv(8009, "tv.local")),
            ("_googlecast._tcp.local", 1, new byte[] { 192, 168, 1, 80 }));
        collector.Add(packet);
        Assert.Empty(collector.BuildDevices(new HashSet<uint> { Lan.Key(ip) }));
    }

    // ------------------------------------------------------------------ mDNS packet helpers

    private static byte[] Response(params (string Name, ushort Type, byte[] Data)[] records)
    {
        var bytes = new List<byte>
        {
            0, 0, 0x84, 0,
            0, 0,
            (byte)(records.Length >> 8), (byte)records.Length,
            0, 0, 0, 0,
        };

        foreach (var record in records)
        {
            WriteName(bytes, record.Name);
            bytes.Add((byte)(record.Type >> 8));
            bytes.Add((byte)record.Type);
            bytes.Add(0);
            bytes.Add(1);
            bytes.Add(0);
            bytes.Add(0);
            bytes.Add(0);
            bytes.Add(120);
            bytes.Add((byte)(record.Data.Length >> 8));
            bytes.Add((byte)record.Data.Length);
            bytes.AddRange(record.Data);
        }

        return bytes.ToArray();
    }

    private static byte[] EncodeName(string name)
    {
        var bytes = new List<byte>();
        WriteName(bytes, name);
        return bytes.ToArray();
    }

    private static byte[] EncodeNameWithPointer(string prefix, int pointerOffset)
    {
        var bytes = new List<byte>();
        foreach (string label in prefix.Split('.'))
        {
            byte[] raw = Encoding.UTF8.GetBytes(label);
            bytes.Add((byte)raw.Length);
            bytes.AddRange(raw);
        }

        bytes.Add((byte)(0xC0 | (pointerOffset >> 8)));
        bytes.Add((byte)(pointerOffset & 0xFF));
        return bytes.ToArray();
    }

    private static void WriteName(List<byte> bytes, string name)
    {
        foreach (string label in name.TrimEnd('.').Split('.'))
        {
            byte[] raw = Encoding.UTF8.GetBytes(label);
            bytes.Add((byte)raw.Length);
            bytes.AddRange(raw);
        }
        bytes.Add(0);
    }

    private static byte[] EncodeSrv(ushort port, string target)
    {
        var bytes = new List<byte> { 0, 0, 0, 0, (byte)(port >> 8), (byte)port };
        WriteName(bytes, target);
        return bytes.ToArray();
    }

    private static byte[] EncodeTxt(params string[] entries)
    {
        var bytes = new List<byte>();
        foreach (string entry in entries)
        {
            byte[] raw = Encoding.UTF8.GetBytes(entry);
            bytes.Add((byte)raw.Length);
            bytes.AddRange(raw);
        }
        return bytes.ToArray();
    }
}
