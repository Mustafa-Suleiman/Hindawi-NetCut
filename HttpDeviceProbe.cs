using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;

namespace ArpShaper;

/// <summary>Result of probing a device's web interface on HTTP and HTTPS.</summary>
internal sealed record HttpProbeResult(
    string? Name,
    string? Title = null,
    string? Server = null,
    string? Realm = null);

/// <summary>
/// A small, best-effort fingerprint of a device's web interface. Many routers,
/// NAS boxes, printers, cameras and TVs answer HTTP or HTTPS on the LAN even
/// when DNS, NetBIOS and UPnP are silent. Only the page title, the
/// authentication realm, the Server header, redirect target and a few known
/// product names are used; the response body is never displayed.
/// </summary>
internal static class HttpDeviceProbe
{
    private static readonly (bool Https, int Port)[] Ports =
    {
        (false, 80),
        (true, 443),
        (false, 8080),
        (true, 8443),
        (false, 5000),
    };

    private const int MaxHosts = 64;
    private static readonly HttpClient Http = CreateHttpClient(https: false);
    private static readonly HttpClient Https = CreateHttpClient(https: true);

    private static readonly Regex TitlePattern = new(
        @"<title[^>]*>(?<title>.*?)</title>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

    private static readonly Regex RealmPattern = new(
        @"realm\s*=\s*(?:""(?<quoted>[^""]*)""|(?<plain>[^,\s]+))",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly HashSet<string> GenericTitles = new(StringComparer.OrdinalIgnoreCase)
    {
        "admin",
        "administration",
        "configuration",
        "dashboard",
        "default",
        "device",
        "document",
        "error",
        "gateway",
        "home",
        "index",
        "login",
        "log in",
        "management",
        "not found",
        "router",
        "setup",
        "sign in",
        "status",
        "untitled",
        "web interface",
        "web ui",
        "webui",
        "welcome",
        "wizard",
        "404",
    };

    private sealed record Observation(string? Name, string? Title, string? Server, string? Realm);

    public static async Task<IReadOnlyDictionary<uint, string>> FindNamesAsync(
        IReadOnlyCollection<IPAddress> addresses,
        CancellationToken token = default)
    {
        var devices = await FindDevicesAsync(addresses, token).ConfigureAwait(false);
        var names = new Dictionary<uint, string>();
        foreach (var pair in devices)
        {
            if (!string.IsNullOrWhiteSpace(pair.Value.Name))
                names[pair.Key] = pair.Value.Name!;
        }
        return names;
    }

    public static async Task<IReadOnlyDictionary<uint, HttpProbeResult>> FindDevicesAsync(
        IReadOnlyCollection<IPAddress> addresses,
        CancellationToken token = default)
    {
        var found = new Dictionary<uint, HttpProbeResult>();
        if (addresses.Count == 0) return found;

        using var gate = new SemaphoreSlim(10, 10);
        var tasks = new List<Task>();

        foreach (IPAddress address in addresses.Take(MaxHosts))
        {
            if (address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
                continue;

            tasks.Add(ProbeHostAsync(address, gate, found, token));
        }

        await Task.WhenAll(tasks).ConfigureAwait(false);
        return found;
    }

    private static async Task ProbeHostAsync(
        IPAddress address,
        SemaphoreSlim gate,
        Dictionary<uint, HttpProbeResult> found,
        CancellationToken token)
    {
        uint key = Lan.Key(address);
        try
        {
            var probes = Ports
                .Select(port => ProbePortAsync(address, port.Https, port.Port, gate, token))
                .ToArray();
            Observation?[] observations = await Task.WhenAll(probes).ConfigureAwait(false);

            if (token.IsCancellationRequested) return;

            HttpProbeResult? merged = Merge(observations);
            if (merged is null) return;

            lock (found)
                found.TryAdd(key, merged);
        }
        catch (OperationCanceledException)
        {
            // A new scan or adapter change replaced this probe.
        }
        catch
        {
            // Web interfaces are an optional extra.
        }
    }

    private static HttpProbeResult? Merge(Observation?[] observations)
    {
        string? name = null;
        string? title = null;
        string? server = null;
        string? realm = null;

        foreach (Observation? observation in observations)
        {
            if (observation is null) continue;
            name ??= observation.Name;
            title ??= observation.Title;
            server ??= observation.Server;
            realm ??= observation.Realm;
        }

        if (name is null && title is null && server is null && realm is null)
            return null;

        if (name is null)
        {
            string? cleanTitle = Clean(title);
            if (cleanTitle is not null && IsUsefulTitle(cleanTitle)) name = cleanTitle;
        }

        return new HttpProbeResult(name, title, server, realm);
    }

    private static async Task<Observation?> ProbePortAsync(
        IPAddress address,
        bool https,
        int port,
        SemaphoreSlim gate,
        CancellationToken token)
    {
        bool acquired = false;
        try
        {
            await gate.WaitAsync(token).ConfigureAwait(false);
            acquired = true;

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromMilliseconds(1500));

            var uri = new Uri($"{(https ? "https" : "http")}://{address}:{port}/");
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.ConnectionClose = true;
            request.Headers.UserAgent.ParseAdd("HindawiNetCut/1.5");

            HttpClient client = https ? Https : Http;
            using HttpResponseMessage response = await client
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                .ConfigureAwait(false);

            string? body = null;
            string? mediaType = response.Content.Headers.ContentType?.MediaType;
            if (mediaType is null or "text/html" or "application/xhtml+xml" or "text/plain"
                or "text/xml" or "application/xml")
            {
                try
                {
                    body = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
                    if (body.Length > 64 * 1024) body = body[..(64 * 1024)];
                }
                catch
                {
                    // A slow or broken body should not discard a useful title/realm.
                }
            }

            string? title = ParseHtmlTitle(body);
            string? realm = ParseRealm(response.Headers.WwwAuthenticate.ToString());
            string? server = Clean(response.Headers.Server?.ToString());
            string? location = response.Headers.Location?.ToString();
            string? name = Classify(title, server, realm, body, location);

            if (name is null && title is null && server is null && realm is null)
                return null;

            return new Observation(name, title, server, realm);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (acquired) gate.Release();
        }
    }

    internal static string? ParseHtmlTitle(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return null;

        Match match = TitlePattern.Match(html);
        if (!match.Success) return null;

        return Clean(match.Groups["title"].Value);
    }

    internal static string? ParseRealm(string? authenticateHeader)
    {
        if (string.IsNullOrWhiteSpace(authenticateHeader)) return null;

        Match match = RealmPattern.Match(authenticateHeader);
        if (!match.Success) return null;

        string value = match.Groups["quoted"].Success
            ? match.Groups["quoted"].Value
            : match.Groups["plain"].Value;

        return Clean(value);
    }

    /// <summary>
    /// Turns a page title, authentication realm, Server header, redirect target
    /// or known product name into a short device label. Returns null when there
    /// is nothing specific.
    /// </summary>
    internal static string? Classify(
        string? title,
        string? server,
        string? realm,
        string? body = null,
        string? location = null)
    {
        string titleText = Clean(title) ?? "";
        string realmText = Clean(realm) ?? "";
        string serverText = Clean(server) ?? "";
        string locationText = Clean(location) ?? "";
        string headerText = $"{titleText} {realmText} {serverText} {locationText}".Trim();
        string header = headerText.ToLowerInvariant();
        string bodyText = body is null ? "" : body.ToLowerInvariant();
        string all = $"{header} {bodyText}".Trim();

        if (Has(all, "luci", "openwrt", "uhttpd", "luci-static", "cgi-bin/luci"))
            return "OpenWrt router";
        if (Has(all, "synology", "diskstation")) return "Synology NAS";
        if (Has(all, "qnap")) return "QNAP NAS";
        if (Has(header, "plex")) return "Plex server";
        if (Has(all, "mikrotik", "routeros")) return "MikroTik router";
        if (Has(all, "unifi", "ubiquiti")) return "UniFi device";
        if (Has(all, "asuswrt", "asus router")) return "ASUS router";
        if (Has(all, "tp-link", "tplink", "archer")) return "TP-Link router";
        if (Has(all, "netgear", "nighthawk")) return "Netgear router";
        if (Has(all, "d-link", "dlink")) return "D-Link router";
        if (Has(header, "keenetic", "zyxel", "tenda", "mercusys", "gl.inet", "gl-inet"))
            return "Router";
        if (Has(all, "dahua")) return "Dahua camera";
        if (Has(all, "hikvision")) return "Hikvision camera";
        if (Has(all, "reolink")) return "Reolink camera";
        if (Has(all, "chromecast", "google cast")) return "Chromecast";
        if (Has(all, "roku")) return "Roku";
        if (Has(all, "sonos")) return "Sonos speaker";
        if (Has(all, "shelly")) return "Shelly device";
        if (Has(all, "tasmota")) return "Tasmota device";
        if (Has(all, "sonoff")) return "Sonoff device";
        if (Has(all, "tuya")) return "Smart device";
        if (Has(all, "esp32", "espressif")) return "ESP32 device";
        if (Has(all, "philips hue", "hue bridge")) return "Philips Hue";
        if (Has(all, "home assistant")) return "Home Assistant";
        if (Has(header, "printer", "laserjet", "officejet", "deskjet", "epson", "brother", "xerox") ||
            Has(all, "laserjet", "officejet", "deskjet", "epson"))
            return "Printer";
        if (Has(header, "ip camera", "ipcam", "camera")) return "IP camera";
        if (Has(header, "smart tv", "android tv", "google tv", "webos", "tizen", "bravia", "viera"))
            return "Smart TV";
        if (Has(header, "access point")) return "Access point";
        if (Has(header, "router", "gateway")) return "Router";
        if (Has(header, "nas", "network storage")) return "NAS";

        // A specific page title is often the best name available.
        if (IsUsefulTitle(titleText)) return titleText;
        if (IsUsefulTitle(realmText)) return realmText;

        return null;
    }

    private static bool IsUsefulTitle(string value)
    {
        if (value.Length is < 3 or > 48) return false;
        if (GenericTitles.Contains(value)) return false;
        if (value.StartsWith("404", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("not found", StringComparison.OrdinalIgnoreCase))
            return false;
        if (value.All(c => char.IsDigit(c) || c is '.' or ':' or '-')) return false;
        if (value.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return false;

        return true;
    }

    private static bool Has(string haystack, params string[] needles) =>
        needles.Any(n => haystack.Contains(n, StringComparison.OrdinalIgnoreCase));

    internal static string? Clean(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;

        string decoded = WebUtility.HtmlDecode(value);
        string cleaned = string.Join(
            " ",
            decoded.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

        cleaned = new string(cleaned.Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (cleaned.Length == 0) return null;
        if (cleaned.Length > 64) cleaned = cleaned[..64].TrimEnd();
        return cleaned.Length == 0 ? null : cleaned;
    }

    private static HttpClient CreateHttpClient(bool https)
    {
        var handler = new SocketsHttpHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromMilliseconds(900),
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(1),
        };

        if (https)
        {
            handler.SslOptions.RemoteCertificateValidationCallback = (_, _, _, _) => true;
        }

        return new HttpClient(handler)
        {
            Timeout = TimeSpan.FromMilliseconds(1600),
            MaxResponseContentBufferSize = 256 * 1024,
        };
    }
}
