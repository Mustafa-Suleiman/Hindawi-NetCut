using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace ArpShaper;

/// <summary>Structured metadata learned from mDNS/Bonjour service announcements.</summary>
internal sealed class MdnsDevice
{
    public string? Name { get; init; }
    public string? InstanceName { get; init; }
    public string? Model { get; init; }
    public string? Manufacturer { get; init; }
    public IReadOnlyList<string> Services { get; init; } = Array.Empty<string>();
    public string? Txt { get; init; }
}

/// <summary>
/// Best-effort mDNS/Bonjour service discovery. Sends PTR queries with the
/// unicast-response bit for common LAN service types and maps SRV/TXT/A records
/// back to IP addresses. This fills in TVs, speakers, printers, Apple devices
/// and smart-home gadgets that do not answer SSDP or reverse DNS.
/// </summary>
internal static class MdnsDiscovery
{
    private static readonly IPEndPoint MdnsEndpoint = new(IPAddress.Parse("224.0.0.251"), 5353);

    internal static readonly string[] ServiceTypes =
    {
        "_googlecast._tcp.local",
        "_airplay._tcp.local",
        "_raop._tcp.local",
        "_companion-link._tcp.local",
        "_androidtvremote2._tcp.local",
        "_samsungmsf._tcp.local",
        "_lg-smart-device._tcp.local",
        "_spotify-connect._tcp.local",
        "_sonos._tcp.local",
        "_ipp._tcp.local",
        "_printer._tcp.local",
        "_pdl-datastream._tcp.local",
        "_hap._tcp.local",
        "_device-info._tcp.local",
        "_workstation._tcp.local",
        "_smb._tcp.local",
    };

    public static async Task<IReadOnlyDictionary<uint, MdnsDevice>> DiscoverAsync(
        IPAddress localIp,
        IReadOnlyCollection<IPAddress> addresses,
        CancellationToken token = default)
    {
        var result = new Dictionary<uint, MdnsDevice>();
        if (localIp.AddressFamily != AddressFamily.InterNetwork || addresses.Count == 0)
            return result;

        HashSet<uint> candidates = addresses
            .Where(ip => ip.AddressFamily == AddressFamily.InterNetwork)
            .Select(Lan.Key)
            .ToHashSet();
        if (candidates.Count == 0) return result;

        var collector = new MdnsCollector();
        try
        {
            using var udp = new UdpClient(new IPEndPoint(localIp, 0));
            udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 255);
            udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastLoopback, false);

            foreach (string service in ServiceTypes)
            {
                if (token.IsCancellationRequested) break;
                byte[] query = BuildPtrQuery(service);
                if (query.Length == 0) continue;

                try
                {
                    await udp.SendAsync(query, query.Length, MdnsEndpoint)
                        .WaitAsync(TimeSpan.FromMilliseconds(500), token)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    // A single dropped datagram must not abort the pass.
                }

                await Task.Delay(12, token).ConfigureAwait(false);
            }

            var deadline = DateTime.UtcNow.AddMilliseconds(1700);
            while (!token.IsCancellationRequested)
            {
                TimeSpan remaining = deadline - DateTime.UtcNow;
                if (remaining <= TimeSpan.Zero) break;

                using var receiveTimeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                receiveTimeout.CancelAfter(remaining);

                UdpReceiveResult response;
                try
                {
                    response = await udp.ReceiveAsync(receiveTimeout.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (SocketException)
                {
                    break;
                }

                if (!candidates.Contains(Lan.Key(response.RemoteEndPoint.Address)))
                    continue;

                collector.Add(response.Buffer, response.RemoteEndPoint.Address);
            }
        }
        catch (OperationCanceledException)
        {
            // Scan canceled or replaced.
        }
        catch
        {
            // Multicast may be blocked; mDNS is an optional extra.
        }

        return collector.BuildDevices(candidates);
    }

    /// <summary>Builds an mDNS PTR query for one service type, asking for a unicast reply.</summary>
    internal static byte[] BuildPtrQuery(string service, ushort id = 0, bool unicastResponse = true)
    {
        string[] labels = service.Trim().TrimEnd('.').Split('.');
        if (labels.Length == 0 || labels.Any(l => l.Length is 0 or > 63))
            return Array.Empty<byte>();

        var bytes = new List<byte>(64);
        bytes.Add((byte)(id >> 8));
        bytes.Add((byte)id);
        bytes.Add(0); // flags: standard query
        bytes.Add(0);
        bytes.Add(0); // QDCOUNT
        bytes.Add(1);
        bytes.Add(0); // ANCOUNT
        bytes.Add(0);
        bytes.Add(0); // NSCOUNT
        bytes.Add(0);
        bytes.Add(0); // ARCOUNT
        bytes.Add(0);

        foreach (string label in labels)
        {
            byte[] raw = Encoding.UTF8.GetBytes(label);
            bytes.Add((byte)raw.Length);
            bytes.AddRange(raw);
        }

        bytes.Add(0); // root label
        bytes.Add(0);
        bytes.Add(12); // PTR
        ushort qclass = unicastResponse ? (ushort)0x8001 : (ushort)1;
        bytes.Add((byte)(qclass >> 8));
        bytes.Add((byte)qclass);
        return bytes.ToArray();
    }
}

/// <summary>
/// Accumulates mDNS resource records across several response packets and maps
/// service instances to the IP addresses advertised in A records.
/// </summary>
internal sealed class MdnsCollector
{
    private readonly List<(string Service, string Instance)> _ptrs = new();
    private readonly HashSet<(string Service, string Instance)> _seenPtrs = new();
    private readonly Dictionary<string, (string Target, int Port)> _srv = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IPAddress> _srvSource = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<string>> _txt = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IPAddress> _addresses = new(StringComparer.OrdinalIgnoreCase);

    private sealed class DeviceBuilder
    {
        public List<string> Services { get; } = new();
        public List<string> Instances { get; } = new();
        public List<string> Txt { get; } = new();
    }

    public void Add(ReadOnlySpan<byte> packet, IPAddress? source = null)
    {
        if (packet.Length < 12) return;
        if ((packet[2] & 0x80) == 0) return; // only responses

        int questions = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(4, 2));
        int answers = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(6, 2));
        int authority = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(8, 2));
        int additional = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(10, 2));
        if (questions + answers + authority + additional > 512) return;

        int offset = 12;
        for (int i = 0; i < questions; i++)
        {
            if (ReadName(packet, ref offset) is null) return;
            if (offset + 4 > packet.Length) return;
            offset += 4;
        }

        int records = answers + authority + additional;
        for (int i = 0; i < records; i++)
        {
            string? name = ReadName(packet, ref offset);
            if (name is null || offset + 10 > packet.Length) return;

            ushort type = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(offset, 2));
            int length = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(offset + 8, 2));
            offset += 10;
            if (length < 0 || offset + length > packet.Length) return;

            int start = offset;
            int end = offset + length;

            switch (type)
            {
                case 12: // PTR
                {
                    int p = start;
                    string? target = ReadName(packet, ref p);
                    if (target is not null)
                    {
                        string service = Normalize(name);
                        string instanceKey = Normalize(target);
                        if (service.Length > 0 && instanceKey.Length > 0 &&
                            _seenPtrs.Add((service, instanceKey)))
                            _ptrs.Add((service, target));
                    }
                    break;
                }
                case 33: // SRV
                {
                    if (length >= 7)
                    {
                        int port = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(start + 4, 2));
                        int p = start + 6;
                        string? target = ReadName(packet, ref p);
                        if (target is not null)
                        {
                            string key = Normalize(name);
                            _srv[key] = (target, port);
                            if (source is not null) _srvSource[key] = source;
                        }
                    }
                    break;
                }
                case 16: // TXT
                {
                    string key = Normalize(name);
                    if (!_txt.TryGetValue(key, out List<string>? entries))
                    {
                        entries = new List<string>(4);
                        _txt[key] = entries;
                    }

                    int p = start;
                    while (p < end)
                    {
                        int len = packet[p++];
                        if (len == 0) continue;
                        if (p + len > end) break;
                        string entry = Encoding.UTF8.GetString(packet.Slice(p, len));
                        p += len;
                        if (entry.Length > 0 && entries.Count < 32 && !entries.Contains(entry))
                            entries.Add(entry);
                    }
                    break;
                }
                case 1: // A
                {
                    if (length == 4)
                        _addresses[Normalize(name)] = new IPAddress(packet.Slice(start, 4));
                    break;
                }
            }

            offset = end;
        }
    }

    public IReadOnlyDictionary<uint, MdnsDevice> BuildDevices(IReadOnlySet<uint> candidates)
    {
        var builders = new Dictionary<uint, DeviceBuilder>();

        foreach ((string service, string instance) in _ptrs)
        {
            string instanceKey = Normalize(instance);
            if (!_srv.TryGetValue(instanceKey, out var srv)) continue;

            IPAddress? ip = null;
            if (!_addresses.TryGetValue(Normalize(srv.Target), out ip) &&
                !_srvSource.TryGetValue(instanceKey, out ip))
                continue;
            if (ip is null) continue;

            uint key = Lan.Key(ip);
            if (!candidates.Contains(key)) continue;

            if (!builders.TryGetValue(key, out DeviceBuilder? builder))
            {
                builder = new DeviceBuilder();
                builders[key] = builder;
            }

            if (!builder.Services.Contains(service, StringComparer.OrdinalIgnoreCase))
                builder.Services.Add(service);

            if (!builder.Instances.Contains(instance, StringComparer.OrdinalIgnoreCase))
                builder.Instances.Add(instance);

            if (_txt.TryGetValue(instanceKey, out List<string>? entries))
            {
                foreach (string entry in entries)
                {
                    if (!builder.Txt.Contains(entry))
                        builder.Txt.Add(entry);
                }
            }
        }

        var result = new Dictionary<uint, MdnsDevice>();
        foreach (var pair in builders)
        {
            DeviceBuilder b = pair.Value;
            var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string entry in b.Txt)
            {
                int eq = entry.IndexOf('=');
                if (eq <= 0) continue;
                string field = entry[..eq].Trim();
                string value = entry[(eq + 1)..].Trim();
                if (field.Length > 0 && value.Length > 0)
                    fields.TryAdd(field, value);
            }

            string? model = Field(fields, "md") ?? Field(fields, "am") ?? Field(fields, "model") ??
                            Field(fields, "usb_mdl") ?? Field(fields, "ty");
            string? manufacturer = Field(fields, "usb_mfg") ?? Field(fields, "mfg") ??
                                   Field(fields, "manufacturer");

            string? instanceLabel = null;
            foreach (string candidate in b.Instances)
            {
                if (IsUsefulInstanceName(candidate, out string label))
                {
                    instanceLabel = label;
                    break;
                }
            }

            string? name = Field(fields, "fn") ?? Field(fields, "name") ?? instanceLabel;

            result[pair.Key] = new MdnsDevice
            {
                Name = CleanName(name),
                InstanceName = CleanName(instanceLabel),
                Model = CleanName(model),
                Manufacturer = CleanName(manufacturer),
                Services = b.Services.ToArray(),
                Txt = b.Txt.Count == 0 ? null : string.Join(" ", b.Txt),
            };
        }

        return result;
    }

    private static string? Field(Dictionary<string, string> fields, string key) =>
        fields.TryGetValue(key, out string? value) && !string.IsNullOrWhiteSpace(value) ? value : null;

    private static bool IsUsefulInstanceName(string instance, out string label)
    {
        label = FirstLabel(instance);
        if (label.Length is < 2 or > 48) return false;

        string lower = label.ToLowerInvariant();
        if (lower is "android tv" or "chromecast" or "googlecast" or "airplay" or "raop" or
            "printer" or "brother" or "epson" or "sonos" or "spotify")
            return false;

        if (lower.StartsWith("chromecast-", StringComparison.Ordinal) ||
            lower.StartsWith("google-", StringComparison.Ordinal) ||
            lower.StartsWith("googlecast-", StringComparison.Ordinal) ||
            lower.StartsWith("airplay-", StringComparison.Ordinal) ||
            lower.StartsWith("raop-", StringComparison.Ordinal))
            return false;

        if (label.All(c => Uri.IsHexDigit(c) || c is '-' or '_')) return false;
        if (label.Length >= 12 && label.Count(c => c == '-') >= 4) return false;
        return true;
    }

    private static string FirstLabel(string instance)
    {
        string value = instance.Trim().TrimEnd('.');
        int dot = value.IndexOf("._", StringComparison.Ordinal);
        if (dot < 0) dot = value.IndexOf('.');
        return dot > 0 ? value[..dot].Trim() : value.Trim();
    }

    private static string? CleanName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        string cleaned = string.Join(
            " ",
            value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        cleaned = new string(cleaned.Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (cleaned.Length == 0) return null;
        if (cleaned.Length > 64) cleaned = cleaned[..64].TrimEnd();
        return cleaned.Length == 0 ? null : cleaned;
    }

    private static string Normalize(string name) => name.Trim().TrimEnd('.').ToLowerInvariant();

    private static string? ReadName(ReadOnlySpan<byte> packet, ref int offset)
    {
        var labels = new List<string>(4);
        int pos = offset;
        int? end = null;
        int jumps = 0;

        while (pos < packet.Length)
        {
            byte length = packet[pos];
            if (length == 0)
            {
                pos++;
                break;
            }

            if ((length & 0xC0) == 0xC0)
            {
                if (pos + 1 >= packet.Length) return null;
                int pointer = ((length & 0x3F) << 8) | packet[pos + 1];
                if (pointer >= packet.Length || ++jumps > 32) return null;
                end ??= pos + 2;
                pos = pointer;
                continue;
            }

            if ((length & 0xC0) != 0) return null;
            pos++;
            if (pos + length > packet.Length) return null;
            labels.Add(Encoding.UTF8.GetString(packet.Slice(pos, length)));
            pos += length;
        }

        offset = end ?? pos;
        return labels.Count == 0 ? null : string.Join(".", labels);
    }
}
