using System.Buffers.Binary;
using System.Text;
using ArpShaper;
using Xunit;

namespace ArpShaper.Tests;

public class PassiveSnifferTests
{
    [Fact]
    public void ReadsUserAgentAndHostFromAnHttpRequest()
    {
        string request =
            "GET /index.html HTTP/1.1\r\n" +
            "Host: example.test\r\n" +
            "User-Agent: Mozilla/5.0 (Linux; Android 14; Pixel 8) Mobile\r\n" +
            "Accept: */*\r\n\r\n";

        byte[] payload = Encoding.ASCII.GetBytes(request);
        byte[] packet = Ipv4Tcp(payload);

        Assert.True(PassiveSniffer.TryObserve(packet, out PassiveObservation observation));
        Assert.Contains("Pixel 8", observation.UserAgent);
        Assert.Equal("example.test", observation.Domain);
        Assert.Null(observation.Sni);
    }

    [Fact]
    public void ReadsSniFromATlsClientHello()
    {
        byte[] hello = BuildClientHello("www.youtube.com");
        byte[] packet = Ipv4Tcp(hello);

        Assert.True(PassiveSniffer.TryObserve(packet, out PassiveObservation observation));
        Assert.Equal("www.youtube.com", observation.Sni);
        Assert.Null(observation.UserAgent);
    }

    [Fact]
    public void IgnoresUdpAndGarbage()
    {
        byte[] request = Encoding.ASCII.GetBytes("GET / HTTP/1.1\r\nHost: x\r\n\r\n");
        byte[] udp = Ipv4Tcp(request);
        udp[9] = 17;

        Assert.False(PassiveSniffer.TryObserve(udp, out _));
        Assert.False(PassiveSniffer.TryObserve(Array.Empty<byte>(), out _));
        Assert.False(PassiveSniffer.TryObserve(new byte[19], out _));

        byte[] binary = Ipv4Tcp(new byte[] { 0x01, 0x02, 0x03, 0x04 });
        Assert.False(PassiveSniffer.TryObserve(binary, out _));
    }

    [Fact]
    public void TrackerKeepsTheFirstUsefulHint()
    {
        var tracker = new PassiveFingerprintTracker();
        tracker.Observe(0x0A000005, new PassiveObservation("UA-1", "one.test", null));
        tracker.Observe(0x0A000005, new PassiveObservation("UA-2", "two.test", "sni.test"));

        PassiveFingerprint fingerprint = tracker.Snapshot()[0x0A000005];
        Assert.Equal("UA-1", fingerprint.UserAgent);
        Assert.Equal("one.test", fingerprint.Domain);
        Assert.Equal("sni.test", fingerprint.Sni);
        Assert.Equal(2, fingerprint.Observations);
    }

    private static byte[] Ipv4Tcp(byte[] payload)
    {
        var packet = new byte[20 + 20 + payload.Length];
        packet[0] = 0x45;
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(2), (ushort)packet.Length);
        packet[8] = 64;
        packet[9] = 6;

        // Source 10.0.0.5, destination 10.0.0.1.
        packet[12] = 10;
        packet[15] = 5;
        packet[16] = 10;
        packet[19] = 1;

        packet[32] = 0x50; // TCP data offset: 5 words
        payload.CopyTo(packet.AsSpan(40));
        return packet;
    }

    private static byte[] BuildClientHello(string host)
    {
        byte[] hostBytes = Encoding.ASCII.GetBytes(host);

        // server_name extension: list length, name type, name length, name.
        var serverName = new List<byte>();
        int listLength = 1 + 2 + hostBytes.Length;
        serverName.Add((byte)(listLength >> 8));
        serverName.Add((byte)listLength);
        serverName.Add(0);
        serverName.Add((byte)(hostBytes.Length >> 8));
        serverName.Add((byte)hostBytes.Length);
        serverName.AddRange(hostBytes);

        var extension = new List<byte>();
        extension.Add(0); // server_name
        extension.Add(0);
        extension.Add((byte)(serverName.Count >> 8));
        extension.Add((byte)serverName.Count);
        extension.AddRange(serverName);

        var body = new List<byte>();
        body.Add(0x03); // client version 3.3
        body.Add(0x03);
        body.AddRange(new byte[32]); // random
        body.Add(0); // session id length

        body.Add(0);
        body.Add(2); // one cipher suite
        body.Add(0x13);
        body.Add(0x01);

        body.Add(1); // compression methods length
        body.Add(0);

        body.Add((byte)(extension.Count >> 8));
        body.Add((byte)extension.Count);
        body.AddRange(extension);

        int handshakeLength = body.Count;
        var record = new List<byte>
        {
            0x01,
            (byte)(handshakeLength >> 16),
            (byte)(handshakeLength >> 8),
            (byte)handshakeLength,
        };
        record.AddRange(body);

        var packet = new List<byte>
        {
            0x16,
            0x03,
            0x01,
            (byte)(record.Count >> 8),
            (byte)record.Count,
        };
        packet.AddRange(record);
        return packet.ToArray();
    }
}
