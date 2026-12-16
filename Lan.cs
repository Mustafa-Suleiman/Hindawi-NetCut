using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using SharpPcap;

namespace ArpShaper;

internal sealed record Host(IPAddress Ip, PhysicalAddress Mac);

/// <summary>Owns the Npcap handle: ARP discovery, ARP frame injection, capture.</summary>
internal sealed class Lan : IDisposable
{
    private static readonly PhysicalAddress Broadcast = new(new byte[] { 0xff, 0xff, 0xff, 0xff, 0xff, 0xff });
    private static readonly PhysicalAddress Zero = new(new byte[6]);

    private readonly ILiveDevice _device;
    private readonly PhysicalAddress _mac;
    private readonly IPAddress _ip;
    private readonly IPAddress _mask;
    private readonly ConcurrentDictionary<uint, Host> _hosts = new();
    private bool _open;

    public Lan(ILiveDevice device, PhysicalAddress mac, IPAddress ip, IPAddress mask, IPAddress gateway)
    {
        _device = device;
        _mac = mac;
        _ip = ip;
        _mask = mask;
        Gateway = gateway;
    }

    public PhysicalAddress Mac => _mac;
    public IPAddress Ip => _ip;
    public IPAddress Gateway { get; }

    public static ILiveDevice FindDevice(IPAddress localIp)
    {
        foreach (var d in CaptureDeviceList.Instance)
        {
            if (d is not SharpPcap.LibPcap.LibPcapLiveDevice live) continue;
            if (live.Interface is not { } iface) continue;
            foreach (var a in iface.Addresses)
            {
                if (a.Addr?.ipAddress is { } ip && ip.Equals(localIp)) return live;
            }
        }

        throw new Exception($"no capture device for {localIp}; is Npcap installed in WinPcap API mode?");
    }

    /// <summary>Opens the Npcap device for an adapter with ARP filtering active.</summary>
    public static Lan OpenFor(AdapterInfo adapter)
    {
        var device = FindDevice(adapter.LocalIp);
        var lan = new Lan(device, adapter.Nic.GetPhysicalAddress(), adapter.LocalIp, adapter.Mask, adapter.Gateway);
        lan.Open();
        return lan;
    }

    public void Open()
    {
        if (_open) return;
        _device.Open(new DeviceConfiguration { Mode = DeviceModes.Promiscuous, ReadTimeout = 200 });
        _device.Filter = "arp";
        _device.OnPacketArrival += OnPacket;
        _device.StartCapture();
        _open = true;
    }

    private void OnPacket(object sender, PacketCapture e)
    {
        var raw = e.GetPacket();
        ReadOnlySpan<byte> data = raw.Data;

        // Ethernet + ARP for IPv4 is 42 bytes. Validate the fixed fields so a
        // malformed frame can't poison the host table with a bogus MAC.
        if (data.Length < 42) return;
        if (data[12] != 0x08 || data[13] != 0x06) return;      // ethertype ARP
        if (data[14] != 0x00 || data[15] != 0x01) return;      // ethernet
        if (data[16] != 0x08 || data[17] != 0x00) return;      // IPv4
        if (data[18] != 6 || data[19] != 4) return;            // hlen, plen

        int op = (data[20] << 8) | data[21];
        if (op is not (1 or 2)) return; // request or reply both reveal the sender

        var ip = new IPAddress(data.Slice(28, 4).ToArray());
        if (ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.Broadcast)) return;

        var mac = new PhysicalAddress(data.Slice(22, 6).ToArray());
        if (mac.Equals(Zero)) return;
        if ((mac.GetAddressBytes()[0] & 1) != 0) return; // multicast/broadcast sender

        _hosts[Key(ip)] = new Host(ip, mac);
    }

    /// <summary>
    /// ARP-sweep the subnet and collect replies for <paramref name="window"/>.
    /// Several sweeps are sent because sleeping phones can miss a single
    /// broadcast request.
    /// </summary>
    public IReadOnlyDictionary<uint, Host> Scan(TimeSpan window)
    {
        var (start, end) = SubnetRange(_ip, _mask);

        int rounds = Math.Clamp((int)(window.TotalMilliseconds / 600), 1, 4);
        int pause = Math.Max(50, (int)(window.TotalMilliseconds / rounds));

        for (int round = 0; round < rounds; round++)
        {
            for (uint k = start; ; k++)
            {
                Send(BuildArp(Broadcast, _mac, _ip, Zero, FromKey(k), reply: false));
                if (k == end) break; // avoids uint wraparound at 255.255.255.255
            }

            int remaining = (int)(window.TotalMilliseconds - round * pause);
            Thread.Sleep(Math.Clamp(remaining, 0, pause));
        }

        return new Dictionary<uint, Host>(_hosts);
    }

    public void Send(byte[] frame)
    {
        try
        {
            _device.SendPacket(frame, frame.Length);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"send: {ex.Message}");
        }
    }

    /// <summary>
    /// Host range to sweep. A subnet larger than <paramref name="maxHosts"/> is
    /// narrowed to the local /24 around this PC (not the subnet's first /24).
    /// </summary>
    public static (uint Start, uint End) SubnetRange(IPAddress ip, IPAddress mask, int maxHosts = 4096)
    {
        uint ipKey = Key(ip);
        uint maskKey = Key(mask);
        uint net = ipKey & maskKey;
        uint bcast = net | ~maskKey;

        if ((long)bcast - net > maxHosts)
        {
            net = ipKey & 0xFFFFFF00u;
            bcast = net | 0xFFu;
        }

        // /31 and /32 have no network/broadcast slots to skip.
        if (bcast <= net + 1) return (net, bcast);
        return (net + 1, bcast - 1);
    }

    public static uint Key(IPAddress ip) => BinaryPrimitives.ReadUInt32BigEndian(ip.GetAddressBytes());

    public static IPAddress FromKey(uint key) => new(new[]
    {
        (byte)(key >> 24), (byte)(key >> 16), (byte)(key >> 8), (byte)key,
    });

    public static byte[] BuildArp(PhysicalAddress dstMac, PhysicalAddress senderMac, IPAddress senderIp,
                                  PhysicalAddress targetMac, IPAddress targetIp, bool reply)
    {
        if (senderIp.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork ||
            targetIp.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
        {
            throw new ArgumentException("ARP frames only carry IPv4 addresses");
        }

        var f = new byte[42];
        dstMac.GetAddressBytes().CopyTo(f, 0);
        senderMac.GetAddressBytes().CopyTo(f, 6);
        f[12] = 0x08; f[13] = 0x06;   // ethertype ARP
        f[14] = 0x00; f[15] = 0x01;   // htype ethernet
        f[16] = 0x08; f[17] = 0x00;   // ptype IPv4
        f[18] = 6; f[19] = 4;         // hlen, plen
        f[21] = (byte)(reply ? 2 : 1);// op
        senderMac.GetAddressBytes().CopyTo(f, 22);
        senderIp.GetAddressBytes().CopyTo(f, 28);
        targetMac.GetAddressBytes().CopyTo(f, 32);
        targetIp.GetAddressBytes().CopyTo(f, 38);
        return f;
    }

    public void Dispose()
    {
        if (!_open) return;
        _open = false;
        try { _device.StopCapture(); } catch { /* already stopped */ }
        _device.OnPacketArrival -= OnPacket;
        try { _device.Close(); } catch { /* already closed */ }
    }
}
