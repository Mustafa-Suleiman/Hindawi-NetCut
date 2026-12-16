using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace ArpShaper;

/// <summary>A friendly name discovered through UPnP/SSDP.</summary>
internal sealed record FriendlyDevice(string Name, string? Manufacturer, string? Model)
{
    /// <summary>Where the friendly name came from ("UPnP" or "mDNS/Bonjour").</summary>
    public string Source { get; init; } = "UPnP";

    /// <summary>
    /// Keeps a personal name such as "M.S", but appends the vendor when the name
    /// is a short code or an all-caps identifier.
    /// </summary>
    public string DisplayName
    {
        get
        {
            string name = Name.Trim();
            string? vendor = DeviceDiscovery.ShortVendor(Manufacturer);
            if (string.IsNullOrWhiteSpace(vendor)) return name;
            if (name.Contains(vendor, StringComparison.OrdinalIgnoreCase)) return name;

            bool codeLike = name.Length <= 3 || !name.Any(char.IsLower);
            return codeLike ? $"{name} ({vendor})" : name;
        }
    }
}

/// <summary>
/// Finds friendly device names with SSDP and the UPnP device-description XML.
/// This identifies TVs, consoles, routers, printers and NAS boxes that answer
/// UPnP. It is best effort and every request is time-boxed.
/// </summary>
internal static class DeviceDiscovery
{
    private static readonly IPEndPoint SsdpEndpoint =
        new(IPAddress.Parse("239.255.255.250"), 1900);

    private static readonly HttpClient Http = CreateHttpClient();

    private static readonly HashSet<string> GenericNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "device",
        "genericdevice",
        "rootdevice",
        "upnpdevice",
        "upnprootdevice",
        "internetgatewaydevice",
        "mediarenderer",
        "digitalmediarenderer",
        "mediaserver",
        "digitalmediaserver",
        "networkdevice",
        "wirelessrouter",
        "router",
        "unknown",
        "unnamed",
        "dlna",
        "dlp",
        "windowsmediaplayer",
    };

    public static async Task<IReadOnlyDictionary<uint, FriendlyDevice>> FindFriendlyNamesAsync(
        IPAddress localIp,
        IReadOnlyCollection<IPAddress> addresses,
        CancellationToken token = default)
    {
        var found = new Dictionary<uint, FriendlyDevice>();
        if (localIp.AddressFamily != AddressFamily.InterNetwork || addresses.Count == 0)
            return found;

        HashSet<uint> candidates = addresses
            .Where(ip => ip.AddressFamily == AddressFamily.InterNetwork)
            .Select(Lan.Key)
            .ToHashSet();

        if (candidates.Count == 0) return found;

        try
        {
            var locations = await DiscoverLocationsAsync(localIp, candidates, token).ConfigureAwait(false);
            if (locations.Count == 0) return found;

            var work = locations
                .SelectMany(pair => pair.Value.Select(uri => (key: pair.Key, uri)))
                .Take(24)
                .ToList();

            using var gate = new SemaphoreSlim(6, 6);
            var tasks = work.Select(async item =>
            {
                await gate.WaitAsync(token).ConfigureAwait(false);
                try
                {
                    FriendlyDevice? device = await FetchDeviceAsync(item.uri, token).ConfigureAwait(false);
                    if (device is null || token.IsCancellationRequested) return;

                    lock (found)
                        found.TryAdd(item.key, device);
                }
                finally
                {
                    gate.Release();
                }
            });

            await Task.WhenAll(tasks).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // A new scan or adapter change replaced this discovery.
        }
        catch
        {
            // UPnP is optional; other name sources still run.
        }

        return found;
    }

    internal static byte[] BuildSsdpSearch() => Encoding.ASCII.GetBytes(
        "M-SEARCH * HTTP/1.1\r\n" +
        "HOST: 239.255.255.250:1900\r\n" +
        "MAN: \"ssdp:discover\"\r\n" +
        "MX: 1\r\n" +
        "ST: ssdp:all\r\n" +
        "\r\n");

    /// <summary>Extracts the LOCATION header from an SSDP 200 OK response.</summary>
    internal static Uri? ParseSsdpLocation(ReadOnlySpan<byte> response)
    {
        if (response.Length == 0) return null;

        string text = Encoding.UTF8.GetString(response);
        string[] lines = text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
        if (lines.Length == 0) return null;

        string status = lines[0].Trim();
        if (!status.StartsWith("HTTP/", StringComparison.OrdinalIgnoreCase) ||
            status.IndexOf(" 200", StringComparison.Ordinal) < 0)
            return null;

        foreach (string line in lines.Skip(1))
        {
            int colon = line.IndexOf(':');
            if (colon <= 0) continue;

            string header = line[..colon].Trim();
            if (!header.Equals("LOCATION", StringComparison.OrdinalIgnoreCase)) continue;

            string value = line[(colon + 1)..].Trim();
            if (Uri.TryCreate(value, UriKind.Absolute, out Uri? uri) &&
                uri.Scheme == Uri.UriSchemeHttp &&
                string.IsNullOrEmpty(uri.UserInfo))
                return uri;
        }

        return null;
    }

    /// <summary>Parses the UPnP device description and picks a useful name.</summary>
    internal static FriendlyDevice? ParseDeviceDescription(string xml)
    {
        try
        {
            using var text = new StringReader(xml);
            using var reader = XmlReader.Create(text, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                IgnoreComments = true,
                IgnoreWhitespace = true,
            });

            XDocument document = XDocument.Load(reader);
            string? friendly = CleanText(FindValue(document, "friendlyName"));
            string? manufacturer = CleanText(FindValue(document, "manufacturer"));
            string? model = CleanText(FindValue(document, "modelName"));
            string? description = CleanText(FindValue(document, "modelDescription"));

            string? name = ChooseName(friendly, manufacturer, model, description);
            if (name is null) return null;

            return new FriendlyDevice(name, manufacturer, model);
        }
        catch
        {
            return null;
        }
    }

    internal static string? ShortVendor(string? manufacturer)
    {
        string? value = CleanText(manufacturer);
        if (value is null) return null;

        int co = value.IndexOf(" CO.,", StringComparison.OrdinalIgnoreCase);
        if (co > 0) value = value[..co];

        int comma = value.IndexOf(',');
        if (comma > 0) value = value[..comma];

        string[] suffixes =
        {
            " ELECTRONICS", " ELECTRONIC", " CORPORATION", " CORP.", " CORP",
            " INC.", " INC", " COMPANY", " TECHNOLOGIES", " TECHNOLOGY",
            " LTD.", " LTD", " LIMITED", " GMBH",
        };

        bool changed;
        do
        {
            changed = false;
            foreach (string suffix in suffixes)
            {
                if (!value.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) continue;
                value = value[..^suffix.Length].TrimEnd();
                changed = true;
            }
        }
        while (changed);

        value = value.Trim();
        if (value.Length > 24) value = value[..24].TrimEnd();
        return value.Length == 0 ? null : value;
    }

    private static async Task<Dictionary<uint, List<Uri>>> DiscoverLocationsAsync(
        IPAddress localIp,
        HashSet<uint> candidates,
        CancellationToken token)
    {
        var locations = new Dictionary<uint, List<Uri>>();

        try
        {
            using var udp = new UdpClient(new IPEndPoint(localIp, 0));
            udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 2);
            udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastLoopback, false);

            byte[] query = BuildSsdpSearch();
            await udp.SendAsync(query, query.Length, SsdpEndpoint)
                .WaitAsync(TimeSpan.FromMilliseconds(600), token)
                .ConfigureAwait(false);

            await Task.Delay(120, token).ConfigureAwait(false);

            await udp.SendAsync(query, query.Length, SsdpEndpoint)
                .WaitAsync(TimeSpan.FromMilliseconds(600), token)
                .ConfigureAwait(false);

            var deadline = DateTime.UtcNow.AddMilliseconds(1400);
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

                if (!candidates.Contains(Lan.Key(response.RemoteEndPoint.Address))) continue;

                Uri? uri = ParseSsdpLocation(response.Buffer);
                if (uri is null) continue;

                uri = NormalizeLocation(uri, response.RemoteEndPoint.Address, candidates);
                if (uri is null) continue;

                uint key = Lan.Key(response.RemoteEndPoint.Address);
                if (!locations.TryGetValue(key, out List<Uri>? list))
                {
                    list = new List<Uri>(2);
                    locations[key] = list;
                }

                if (list.Count < 3 && !list.Contains(uri))
                    list.Add(uri);
            }
        }
        catch (OperationCanceledException)
        {
            // Scan canceled.
        }
        catch
        {
            // Multicast may be blocked; this is a best-effort extra.
        }

        return locations;
    }

    private static Uri? NormalizeLocation(Uri uri, IPAddress remoteIp, HashSet<uint> candidates)
    {
        if (uri.Scheme != Uri.UriSchemeHttp ||
            !string.IsNullOrEmpty(uri.UserInfo) ||
            uri.Port is < 1 or > 65535)
            return null;

        if (IPAddress.TryParse(uri.Host, out IPAddress? hostIp) &&
            candidates.Contains(Lan.Key(hostIp)))
            return uri;

        // The XML can occasionally point at a hostname or another interface.
        // Fetching the device that answered SSDP is safer than following it.
        var builder = new UriBuilder(uri) { Host = remoteIp.ToString() };
        return builder.Uri;
    }

    private static async Task<FriendlyDevice?> FetchDeviceAsync(Uri location, CancellationToken token)
    {
        try
        {
            using HttpResponseMessage response = await Http
                .GetAsync(location, HttpCompletionOption.ResponseHeadersRead, token)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode) return null;
            if (response.Content.Headers.ContentLength is > 512 * 1024) return null;

            string xml = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
            return ParseDeviceDescription(xml);
        }
        catch
        {
            return null;
        }
    }

    private static string? ChooseName(
        string? friendly,
        string? manufacturer,
        string? model,
        string? description)
    {
        if (!IsGeneric(friendly)) return friendly;

        string? combined = CleanText($"{manufacturer} {model}");
        if (!IsGeneric(combined)) return combined;

        if (!IsGeneric(description)) return description;
        return null;
    }

    private static bool IsGeneric(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return true;

        var normalized = new string(value.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
        if (GenericNames.Contains(normalized)) return true;

        if (normalized.StartsWith("uuid", StringComparison.Ordinal) && normalized.Length > 20)
            return true;

        // A bare MAC/serial-like value is not a useful name.
        if (normalized.Length >= 12 && normalized.All(Uri.IsHexDigit))
            return true;

        return false;
    }

    private static string? FindValue(XDocument document, string localName) =>
        document.Descendants()
            .FirstOrDefault(e => e.Name.LocalName.Equals(localName, StringComparison.OrdinalIgnoreCase))
            ?.Value;

    internal static string? CleanText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;

        string cleaned = string.Join(
            " ",
            value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

        cleaned = new string(cleaned.Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (cleaned.Length == 0) return null;
        if (cleaned.Length > 80) cleaned = cleaned[..80].TrimEnd();
        return cleaned.Length == 0 ? null : cleaned;
    }

    private static HttpClient CreateHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromMilliseconds(1200),
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(1),
        };

        return new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(2),
            MaxResponseContentBufferSize = 512 * 1024,
        };
    }
}
