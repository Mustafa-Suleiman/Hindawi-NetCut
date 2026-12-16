using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace ArpShaper;

/// <summary>
/// Best-effort friendly name for a LAN device. Reverse DNS, NetBIOS NBSTAT and
/// mDNS reverse lookup run in parallel, then the MAC OUI provides a vendor
/// fallback. Everything is time-boxed so a scan never waits on an offline device.
/// </summary>
internal static class DeviceNames
{
    private static readonly TimeSpan LookupTimeout = TimeSpan.FromMilliseconds(650);
    private static readonly IPEndPoint MdnsEndpoint =
        new(IPAddress.Parse("224.0.0.251"), 5353);
    private static readonly Dictionary<uint, string> Vendors = BuildVendors();

    /// <summary>Friendly vendor name for a globally administered MAC address.</summary>
    public static string? VendorFor(PhysicalAddress mac)
    {
        byte[] bytes = mac.GetAddressBytes();
        if (bytes.Length != 6) return null;
        if ((bytes[0] & 0x03) != 0) return null; // multicast or locally administered

        uint prefix = (uint)((bytes[0] << 16) | (bytes[1] << 8) | bytes[2]);
        return Vendors.TryGetValue(prefix, out string? vendor) ? vendor : null;
    }

    /// <summary>True when the MAC uses the locally-administered bit (random/private).</summary>
    public static bool IsLocallyAdministered(PhysicalAddress mac)
    {
        byte[] bytes = mac.GetAddressBytes();
        return bytes.Length == 6 && (bytes[0] & 0x02) != 0;
    }

    /// <summary>
    /// Resolves a device name, or null when the device does not answer DNS or
    /// NetBIOS. Cancellation and timeouts are treated as "no name".
    /// </summary>
    public static async Task<string?> ResolveAsync(IPAddress ip, CancellationToken token = default)
    {
        if (ip.AddressFamily != AddressFamily.InterNetwork) return null;

        var pending = new List<Task<string?>>
        {
            TryDnsAsync(ip, token),
            TryNbstatAsync(ip, token),
            TryMdnsAsync(ip, token),
        };

        while (pending.Count > 0)
        {
            Task<string?> completed = await Task.WhenAny(pending).ConfigureAwait(false);
            pending.Remove(completed);

            string? name = await completed.ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(name)) return name;

            if (token.IsCancellationRequested) return null;
        }

        return null;
    }

    private static async Task<string?> TryDnsAsync(IPAddress ip, CancellationToken token)
    {
        Task<IPHostEntry> lookup;
        try
        {
            lookup = Dns.GetHostEntryAsync(ip);
        }
        catch
        {
            return null;
        }

        try
        {
            IPHostEntry entry = await lookup.WaitAsync(LookupTimeout, token).ConfigureAwait(false);
            return NormalizeHostName(entry.HostName, ip);
        }
        catch
        {
            Observe(lookup);
            return null;
        }
    }

    private static async Task<string?> TryNbstatAsync(IPAddress ip, CancellationToken token)
    {
        UdpClient? udp = null;
        Task<UdpReceiveResult>? receive = null;

        try
        {
            udp = new UdpClient(AddressFamily.InterNetwork);
            byte[] query = BuildNbstatQuery((ushort)Random.Shared.Next(1, ushort.MaxValue));
            var endpoint = new IPEndPoint(ip, 137);

            await udp.SendAsync(query, query.Length, endpoint)
                .WaitAsync(LookupTimeout, token)
                .ConfigureAwait(false);

            receive = udp.ReceiveAsync();
            UdpReceiveResult result = await receive.WaitAsync(LookupTimeout, token).ConfigureAwait(false);
            return ParseNbstatResponse(result.Buffer);
        }
        catch
        {
            if (receive is { IsCompleted: false }) Observe(receive);
            return null;
        }
        finally
        {
            udp?.Dispose();
        }
    }

    /// <summary>
    /// Sends an mDNS reverse PTR query. The QU bit asks responders to answer
    /// unicast to our temporary port, which avoids competing for UDP 5353 with
    /// the Windows mDNS service.
    /// </summary>
    private static async Task<string?> TryMdnsAsync(IPAddress ip, CancellationToken token)
    {
        UdpClient? udp = null;
        Task<UdpReceiveResult>? receive = null;

        try
        {
            udp = new UdpClient(AddressFamily.InterNetwork);
            byte[] query = BuildMdnsPtrQuery(ip);

            await udp.SendAsync(query, query.Length, MdnsEndpoint)
                .WaitAsync(LookupTimeout, token)
                .ConfigureAwait(false);

            receive = udp.ReceiveAsync();
            UdpReceiveResult result = await receive.WaitAsync(LookupTimeout, token).ConfigureAwait(false);
            return NormalizeHostName(ParseMdnsPtrResponse(result.Buffer, ip), ip);
        }
        catch
        {
            if (receive is { IsCompleted: false }) Observe(receive);
            return null;
        }
        finally
        {
            udp?.Dispose();
        }
    }

    /// <summary>Builds an mDNS PTR question for the reverse address name.</summary>
    internal static byte[] BuildMdnsPtrQuery(IPAddress ip)
    {
        if (ip.AddressFamily != AddressFamily.InterNetwork)
            throw new ArgumentException("mDNS reverse lookup supports IPv4 only.", nameof(ip));

        string[] labels = ReverseName(ip).Split('.');

        int length = 12 + 1 + 4;
        foreach (string label in labels)
            length += 1 + label.Length;

        var packet = new byte[length];
        // ID 0, flags 0, QDCOUNT 1, AN/NS/AR 0 (mDNS uses zero IDs).
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(4), 1);

        int offset = 12;
        foreach (string label in labels)
        {
            packet[offset++] = (byte)label.Length;
            offset += Encoding.ASCII.GetBytes(label, packet.AsSpan(offset));
        }

        packet[offset++] = 0;
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(offset), 12);     // PTR
        offset += 2;
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(offset), 0x8001); // QU + IN
        return packet;
    }

    /// <summary>Returns the PTR target from an mDNS response, if one is present.</summary>
    internal static string? ParseMdnsPtrResponse(ReadOnlySpan<byte> packet, IPAddress? expectedIp = null)
    {
        if (packet.Length < 12) return null;

        string? expectedOwner = expectedIp is null ? null : ReverseName(expectedIp);
        int questions = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(4, 2));
        int answers = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(6, 2));
        int offset = 12;

        for (int i = 0; i < questions; i++)
        {
            if (ReadName(packet, offset, out int next) is null) return null;
            if (next < 0 || next + 4 > packet.Length) return null;
            offset = next + 4;
        }

        for (int i = 0; i < answers; i++)
        {
            string? owner = ReadName(packet, offset, out int next);
            if (owner is null) return null;

            offset = next;
            if (offset + 10 > packet.Length) return null;

            ushort type = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(offset, 2));
            offset += 2;
            offset += 2; // class
            offset += 4; // TTL

            ushort length = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(offset, 2));
            offset += 2;
            if (offset + length > packet.Length) return null;

            bool ownerMatches = expectedOwner is null ||
                owner.TrimEnd('.').Equals(expectedOwner, StringComparison.OrdinalIgnoreCase);

            if (type == 12 && length > 0 && ownerMatches)
            {
                string? target = ReadName(packet, offset, out _);
                if (!string.IsNullOrWhiteSpace(target))
                    return target.TrimEnd('.');
            }

            offset += length;
        }

        return null;
    }

    /// <summary>Builds the DNS reverse name for an IPv4 address.</summary>
    private static string ReverseName(IPAddress ip)
    {
        byte[] address = ip.GetAddressBytes();
        var parts = new string[address.Length + 2];
        for (int i = 0; i < address.Length; i++)
            parts[i] = address[address.Length - 1 - i].ToString(CultureInfo.InvariantCulture);

        parts[^2] = "in-addr";
        parts[^1] = "arpa";
        return string.Join(".", parts);
    }

    /// <summary>Reads a DNS name, following compression pointers safely.</summary>
    private static string? ReadName(ReadOnlySpan<byte> packet, int offset, out int next)
    {
        next = -1;
        var labels = new List<string>();
        int position = offset;
        int after = -1;
        int total = 0;

        for (int guard = 0; guard < 128; guard++)
        {
            if (position < 0 || position >= packet.Length) return null;

            byte length = packet[position];
            if (length == 0)
            {
                if (after < 0) after = position + 1;
                next = after;
                return labels.Count == 0 ? null : string.Join(".", labels);
            }

            if ((length & 0xC0) == 0xC0)
            {
                if (position + 1 >= packet.Length) return null;

                int pointer = ((length & 0x3F) << 8) | packet[position + 1];
                if (after < 0) after = position + 2;
                if (pointer >= packet.Length) return null;

                position = pointer;
                continue;
            }

            if ((length & 0xC0) != 0) return null;
            if (position + 1 + length > packet.Length) return null;

            total += length + 1;
            if (total > 255) return null;

            labels.Add(Encoding.ASCII.GetString(packet.Slice(position + 1, length)));
            position += length + 1;
        }

        return null;
    }

    /// <summary>Cleans a PTR hostname and rejects useless loopback/address results.</summary>
    internal static string? NormalizeHostName(string? hostName, IPAddress ip)
    {
        if (string.IsNullOrWhiteSpace(hostName)) return null;

        string name = hostName.Trim().TrimEnd('.');
        if (name.Length == 0) return null;

        int dot = name.IndexOf('.');
        string firstLabel = dot > 0 ? name[..dot] : name;

        if (firstLabel.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return null;
        if (name.Equals(ip.ToString(), StringComparison.OrdinalIgnoreCase)) return null;
        if (name.Equals("in-addr.arpa", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith(".in-addr.arpa", StringComparison.OrdinalIgnoreCase))
            return null;

        // Some routers answer PTR with 192-168-1-23 or 192.168.1.23.
        string compact = new(firstLabel.Where(char.IsLetterOrDigit).ToArray());
        if (compact.Equals(ip.ToString().Replace(".", ""), StringComparison.OrdinalIgnoreCase))
            return null;

        return firstLabel.Length == 0 ? null : firstLabel;
    }

    internal static byte[] BuildNbstatQuery(ushort transactionId)
    {
        var packet = new byte[50];
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(0), transactionId);
        // Flags = query, QDCOUNT = 1, AN/NS/AR = 0.
        packet[5] = 1;

        int offset = 12;
        packet[offset++] = 32;
        packet[offset++] = (byte)'C';
        packet[offset++] = (byte)'K';
        for (int i = 0; i < 15; i++)
        {
            packet[offset++] = (byte)'A';
            packet[offset++] = (byte)'A';
        }

        packet[offset++] = 0;
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(offset), 0x0021); // NBSTAT
        offset += 2;
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(offset), 0x0001); // IN
        return packet;
    }

    /// <summary>Extracts the workstation (suffix 0x00) name from an NBSTAT reply.</summary>
    internal static string? ParseNbstatResponse(ReadOnlySpan<byte> packet)
    {
        if (packet.Length < 12) return null;

        int questions = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(4, 2));
        int answers = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(6, 2));
        int offset = 12;

        for (int i = 0; i < questions; i++)
        {
            int next = SkipName(packet, offset);
            if (next < 0 || next + 4 > packet.Length) return null;
            offset = next + 4;
        }

        string? unique = null;
        string? group = null;

        for (int i = 0; i < answers; i++)
        {
            int next = SkipName(packet, offset);
            if (next < 0 || next + 10 > packet.Length) return null;
            offset = next;

            ushort type = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(offset, 2));
            offset += 2;
            offset += 2; // class
            offset += 4; // TTL

            ushort length = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(offset, 2));
            offset += 2;
            if (offset + length > packet.Length) return null;

            if (type == 0x0021 && length > 1)
            {
                int count = packet[offset];
                int p = offset + 1;
                for (int n = 0; n < count && p + 18 <= offset + length; n++, p += 18)
                {
                    string name = Encoding.ASCII.GetString(packet.Slice(p, 15)).TrimEnd('\0', ' ');
                    if (name.Length == 0) continue;

                    byte suffix = packet[p + 15];
                    ushort flags = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(p + 16, 2));
                    bool isGroup = (flags & 0x8000) != 0;

                    if (suffix is 0x00 or 0x20)
                    {
                        if (isGroup) group ??= name;
                        else unique ??= name;
                    }
                }
            }

            offset += length;
        }

        return unique ?? group;
    }

    private static int SkipName(ReadOnlySpan<byte> packet, int offset)
    {
        for (int guard = 0; guard < 128 && offset < packet.Length; guard++)
        {
            byte length = packet[offset];
            if (length == 0) return offset + 1;
            if ((length & 0xC0) == 0xC0) return offset + 2;
            if ((length & 0xC0) != 0) return -1;

            offset += length + 1;
        }

        return -1;
    }

    private static void Observe(Task task) =>
        _ = task.ContinueWith(
            t => _ = t.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

    private static Dictionary<uint, string> BuildVendors()
    {
        var map = new Dictionary<uint, string>();
        Add(map, "Apple",
            0x000393, 0x000A27, 0x000A95, 0x001B63, 0x001EC2, 0x001F5B, 0x0021E9,
            0x002312, 0x002500, 0x002608, 0x003065, 0x0050E4, 0x3C0754, 0x406C8F,
            0x7CD1C3, 0x8C8590, 0xA483E7, 0xF01898);
        Add(map, "Samsung",
            0x0012FB, 0x001599, 0x001632, 0x001D25, 0x002119, 0x0023D6, 0x3423BA,
            0x5C0A5B, 0x781FDB, 0x8C7712, 0xC819F7, 0xE8508B);
        Add(map, "Intel",
            0x001B21, 0x001E64, 0x00216A, 0x3C970E, 0x7C7A91, 0x8C1645, 0xA0369F,
            0xB46BFC, 0xE4A471);
        Add(map, "Realtek", 0x00E04C);
        Add(map, "TP-Link",
            0x50C7BF, 0x98DAC4, 0xC025E9, 0xEC086B, 0xA42B8C);
        Add(map, "Xiaomi",
            0x64CC2E, 0x7811DC, 0x8CBEBE, 0xF0B429, 0x508F4C);
        Add(map, "Huawei",
            0x00E0FC, 0x286ED4, 0x48DB50, 0x5C7D5E, 0x70723C, 0x8C34FD);
        Add(map, "Google",
            0x546009, 0xA47733, 0xF4F5D8, 0x94EB2C);
        Add(map, "Amazon",
            0x44650D, 0x50DCE7, 0x6837E9, 0x74C246, 0x84D6D0);
        Add(map, "Espressif",
            0x240AC4, 0x246F28, 0x30AEA4, 0x3C6105, 0x5CCF7F, 0x84F3EB, 0xA4CF12,
            0xDC4F22);
        Add(map, "Raspberry Pi",
            0xB827EB, 0xDCA632, 0xE45F01, 0x28CDC1);
        Add(map, "Dell",
            0x001422, 0x001C23, 0x180373, 0x24B6FD, 0x44A842, 0xB82A72);
        Add(map, "HP",
            0x001F29, 0x3CD92B, 0x6805CA, 0x9457A5, 0xA0481C);
        Add(map, "Lenovo",
            0x28D244, 0x54E1AD, 0x70F1A1, 0x80FA5B);
        Add(map, "Microsoft",
            0x00125A, 0x00155D, 0x0017FA, 0x281878, 0x7C1E52, 0xC83F26);
        Add(map, "Sony",
            0x0013A9, 0x0024BE, 0x30F9ED, 0x78843C);
        Add(map, "LG",
            0x001C62, 0x001E75, 0x10F96F, 0x2C54CF, 0x58A2B5);
        Add(map, "Roku",
            0x000D4B, 0xAC3A7A, 0xB0A737, 0xD83134);
        Add(map, "Sonos",
            0x000E58, 0x5CAAFD, 0x7828CA, 0xB8E937);
        Add(map, "Nintendo",
            0x0009BF, 0x0017AB, 0x58BDA3, 0x98B6E9);
        Add(map, "Philips", 0x001788);
        Add(map, "Tuya",
            0x10D561, 0x68572D, 0x84E342);
        Add(map, "Shelly",
            0x84CCA8, 0xC45BBE);
        Add(map, "Netgear",
            0x000FB5, 0x204E7F, 0x44944A, 0x9C3DCF, 0xC40415);
        Add(map, "D-Link",
            0x001195, 0x001CF0, 0x1CBDB9, 0x28107B);
        Add(map, "ASUS",
            0x001731, 0x002215, 0x04D4C4, 0x1C872C, 0x2C56DC, 0x50465D);
        Add(map, "Cisco",
            0x000142, 0x0012D9, 0x001B0C, 0x2C3ECF, 0x58BC27);
        Add(map, "Ubiquiti",
            0x002722, 0x0418D6, 0x245A4C, 0x788A20, 0x802AA8, 0xB4FBE4, 0xF09FC2);
        Add(map, "NVIDIA",
            0x00044B, 0x48B02D);
        Add(map, "Aruba",
            0x000B86, 0x6CF37F, 0x94B40F);
        Add(map, "ZTE", 0x74866F);
        Add(map, "GIGA-BYTE", 0xB42E99);
        Add(map, "Gongjin", 0x18C501);
        return map;
    }

    private static void Add(Dictionary<uint, string> map, string vendor, params uint[] prefixes)
    {
        foreach (uint prefix in prefixes)
            map[prefix] = vendor;
    }
}
