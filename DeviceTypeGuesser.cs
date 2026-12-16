using System.Text.RegularExpressions;

namespace ArpShaper;

/// <summary>A coarse kind of device, used to colour and group the device list.</summary>
internal enum DeviceCategory
{
    Unknown,
    Phone,
    Tablet,
    Computer,
    Television,
    Console,
    Printer,
    Camera,
    Speaker,
    Router,
    Nas,
    SmartHome,
    Streaming,
    Wearable,
    Chromebook,
}

/// <summary>
/// A best-effort device type. <see cref="Name"/> is safe to show in the UI;
/// <see cref="Detail"/> carries the model/OS hint and <see cref="Source"/> says
/// where the guess came from.
/// </summary>
internal sealed record DeviceTypeInfo(
    DeviceCategory Category,
    string Name,
    string? Detail = null,
    string Source = "")
{
    public static readonly DeviceTypeInfo Unknown = new(DeviceCategory.Unknown, "Unknown");

    public bool IsKnown =>
        Category != DeviceCategory.Unknown ||
        !Name.Equals("Unknown", StringComparison.OrdinalIgnoreCase);

    public string Display => Name;

    public string Tooltip
    {
        get
        {
            string detail = string.IsNullOrWhiteSpace(Detail) ? "" : $" ({Detail})";
            string source = string.IsNullOrWhiteSpace(Source) ? "" : $" · from {Source}";
            return Name + detail + source;
        }
    }
}

/// <summary>
/// Turns User-Agent strings, hostnames, DNS/SNI names and UPnP metadata into a
/// human-friendly device type. This is deliberately conservative: a wrong type
/// is worse than "Unknown", so only strong signatures are accepted.
/// </summary>
internal static class DeviceTypeGuesser
{
    private static readonly Regex AndroidVersion = new(
        @"Android\s+(?<version>\d+(?:\.\d+)*)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex AndroidModel = new(
        @"Android\s+\d+(?:\.\d+)*;\s*(?:[a-z]{2}[-_][a-z]{2};\s*)?(?<model>[^;)]+?)(?:\s+Build[/;]|\)|;|$)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex AppleVersion = new(
        @"(?:CPU\s+)?(?:iPhone|iPad|iPod)\s+OS\s+(?<version>[\d_]+)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex AppleCpuOsVersion = new(
        @"CPU\s+(?:iPhone\s+)?OS\s+(?<version>[\d_]+)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex MacVersion = new(
        @"Mac OS X\s+(?<version>[\d_]+)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex WindowsVersion = new(
        @"Windows NT\s+(?<version>[\d.]+)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Classify a User-Agent header value.</summary>
    public static DeviceTypeInfo FromUserAgent(string? userAgent, string source = "User-Agent")
    {
        if (string.IsNullOrWhiteSpace(userAgent)) return DeviceTypeInfo.Unknown;

        string ua = userAgent.Trim();
        if (ua.StartsWith("User-Agent:", StringComparison.OrdinalIgnoreCase))
            ua = ua["User-Agent:".Length..].Trim();

        // TVs and consoles first: several of them also mention Android, Linux
        // or Windows in the same header.
        if (Has(ua, "SmartTV", "Smart-TV", "SMART-TV", "Tizen", "Web0S", "WebOS",
                    "NetCast", "HbbTV", "BRAVIA", "Viera", "Android TV", "GoogleTV",
                    "Google TV", "CrKey", "AFT", "Fire TV", "FireTV"))
        {
            string name = Has(ua, "CrKey", "Chromecast") ? "Chromecast"
                : Has(ua, "AFT", "Fire TV", "FireTV") ? "Fire TV"
                : Has(ua, "Tizen") ? "Samsung TV"
                : Has(ua, "Web0S", "WebOS", "NetCast") ? "LG TV"
                : Has(ua, "BRAVIA", "Viera") ? "Sony TV"
                : "Smart TV";
            return new DeviceTypeInfo(
                name is "Chromecast" or "Fire TV" ? DeviceCategory.Streaming : DeviceCategory.Television,
                name,
                Source: source);
        }

        if (Has(ua, "Xbox"))
            return new DeviceTypeInfo(DeviceCategory.Console, "Xbox console", Source: source);

        if (Has(ua, "PlayStation", "PS5", "PS4", "PS Vita"))
            return new DeviceTypeInfo(DeviceCategory.Console, "PlayStation", Source: source);

        if (Has(ua, "Nintendo Switch", "Nintendo"))
            return new DeviceTypeInfo(DeviceCategory.Console, "Nintendo console", Source: source);

        if (Has(ua, "Roku"))
            return new DeviceTypeInfo(DeviceCategory.Streaming, "Roku", Source: source);

        if (Has(ua, "AppleTV", "Apple TV"))
            return new DeviceTypeInfo(DeviceCategory.Streaming, "Apple TV", Source: source);

        if (Has(ua, "iPhone", "iPod"))
            return new DeviceTypeInfo(
                DeviceCategory.Phone,
                Has(ua, "iPod") ? "iPod" : "iPhone",
                AppleDetail(ua),
                source);

        if (Has(ua, "iPad"))
            return new DeviceTypeInfo(DeviceCategory.Tablet, "iPad", AppleDetail(ua), source);

        if (Has(ua, "Windows Phone"))
            return new DeviceTypeInfo(DeviceCategory.Phone, "Windows phone", Source: source);

        if (Has(ua, "Android"))
        {
            bool tablet = Has(ua, "Tablet") || Has(ua, "Android Tablet");
            string? model = AndroidModelOf(ua);
            string name = AndroidName(model, tablet);
            string? detail = string.Join(" · ", new[]
            {
                AndroidVersionOf(ua) is string version ? $"Android {version}" : null,
                model,
            }.Where(value => !string.IsNullOrWhiteSpace(value)));
            if (string.IsNullOrWhiteSpace(detail)) detail = null;

            return new DeviceTypeInfo(
                tablet ? DeviceCategory.Tablet : DeviceCategory.Phone,
                name,
                detail,
                source);
        }

        if (Has(ua, "CrOS"))
            return new DeviceTypeInfo(DeviceCategory.Chromebook, "Chromebook", Source: source);

        if (Has(ua, "Windows NT", "Windows"))
        {
            string? version = Capture(WindowsVersion, ua);
            return new DeviceTypeInfo(
                DeviceCategory.Computer,
                "Windows PC",
                version is null ? null : $"Windows NT {version}",
                source);
        }

        if (Has(ua, "Macintosh", "Mac OS X", "MacBook", "iMac"))
        {
            string? version = Capture(MacVersion, ua)?.Replace('_', '.');
            return new DeviceTypeInfo(
                DeviceCategory.Computer,
                "Mac",
                version is null ? null : $"macOS {version}",
                source);
        }

        if (Has(ua, "Sonos"))
            return new DeviceTypeInfo(DeviceCategory.Speaker, "Sonos speaker", Source: source);

        if (Has(ua, "Printer", "LaserJet", "OfficeJet", "DeskJet", "Epson", "Brother"))
            return new DeviceTypeInfo(DeviceCategory.Printer, "Printer", Source: source);

        if (Has(ua, "IP camera", "IPCam", "Hikvision", "Dahua", "Reolink"))
            return new DeviceTypeInfo(DeviceCategory.Camera, "IP camera", Source: source);

        if (Has(ua, "Dalvik", "okhttp", "Android SDK"))
            return new DeviceTypeInfo(DeviceCategory.Phone, "Android device", Source: source);

        if (Has(ua, "CFNetwork", "Darwin"))
            return new DeviceTypeInfo(DeviceCategory.Unknown, "Apple device", Source: source);

        if (Has(ua, "Linux", "X11", "Ubuntu", "Debian", "Fedora"))
            return new DeviceTypeInfo(DeviceCategory.Computer, "Linux PC", Source: source);

        if (Has(ua, "curl/", "Wget/", "python-requests", "Go-http-client", "Java/"))
            return new DeviceTypeInfo(DeviceCategory.Computer, "Computer", Source: source);

        if (Has(ua, "Valve/Steam"))
            return new DeviceTypeInfo(DeviceCategory.Computer, "Steam PC", Source: source);

        if (Has(ua, "Mobile"))
            return new DeviceTypeInfo(DeviceCategory.Phone, "Mobile device", Source: source);

        if (Has(ua, "Mozilla/", "AppleWebKit", "Gecko/"))
            return new DeviceTypeInfo(DeviceCategory.Computer, "Computer", Source: source);

        return DeviceTypeInfo.Unknown;
    }

    /// <summary>Classify an HTTP Server header or UPnP SERVER value.</summary>
    public static DeviceTypeInfo FromServer(string? server, string source = "HTTP server")
    {
        if (string.IsNullOrWhiteSpace(server)) return DeviceTypeInfo.Unknown;

        string value = server.Trim();
        if (Has(value, "Hikvision", "Dahua", "Reolink"))
            return new DeviceTypeInfo(DeviceCategory.Camera, "IP camera", Source: source);
        if (Has(value, "Sonos"))
            return new DeviceTypeInfo(DeviceCategory.Speaker, "Sonos speaker", Source: source);
        if (Has(value, "Roku"))
            return new DeviceTypeInfo(DeviceCategory.Streaming, "Roku", Source: source);
        if (Has(value, "Web0S", "WebOS", "NetCast"))
            return new DeviceTypeInfo(DeviceCategory.Television, "LG TV", Source: source);
        if (Has(value, "Tizen"))
            return new DeviceTypeInfo(DeviceCategory.Television, "Samsung TV", Source: source);
        if (Has(value, "Synology", "DiskStation"))
            return new DeviceTypeInfo(DeviceCategory.Nas, "Synology NAS", Source: source);
        if (Has(value, "QNAP"))
            return new DeviceTypeInfo(DeviceCategory.Nas, "QNAP NAS", Source: source);
        if (Has(value, "OpenWrt", "LuCI", "uhttpd"))
            return new DeviceTypeInfo(DeviceCategory.Router, "OpenWrt router", Source: source);
        if (Has(value, "RouterOS", "MikroTik"))
            return new DeviceTypeInfo(DeviceCategory.Router, "MikroTik router", Source: source);
        if (Has(value, "UniFi", "Ubiquiti"))
            return new DeviceTypeInfo(DeviceCategory.Router, "UniFi device", Source: source);
        if (Has(value, "TP-LINK", "TPLink", "Archer"))
            return new DeviceTypeInfo(DeviceCategory.Router, "TP-Link router", Source: source);
        if (Has(value, "Netgear", "Nighthawk"))
            return new DeviceTypeInfo(DeviceCategory.Router, "Netgear router", Source: source);
        if (Has(value, "ASUSWRT", "Keenetic", "Zyxel", "Tenda"))
            return new DeviceTypeInfo(DeviceCategory.Router, "Router", Source: source);
        if (Has(value, "D-Link", "DLink", "DIR-"))
            return new DeviceTypeInfo(DeviceCategory.Router, "D-Link router", Source: source);
        if (Has(value, "EPSON", "Brother", "LaserJet", "OfficeJet", "CUPS", "Printer"))
            return new DeviceTypeInfo(DeviceCategory.Printer, "Printer", Source: source);
        if (Has(value, "Microsoft-Windows", "Microsoft-HTTPAPI"))
            return new DeviceTypeInfo(DeviceCategory.Computer, "Windows PC", Source: source);

        return DeviceTypeInfo.Unknown;
    }

    /// <summary>Classify a hostname or a human-readable device name.</summary>
    public static DeviceTypeInfo FromName(string? name, string source = "device name")
    {
        if (string.IsNullOrWhiteSpace(name)) return DeviceTypeInfo.Unknown;

        string value = name.Trim().TrimEnd('.');
        int dot = value.IndexOf('.');
        string host = dot > 0 ? value[..dot] : value;
        string text = value.ToLowerInvariant();
        string compact = new(text.Where(char.IsLetterOrDigit).ToArray());

        if (Has(text, "ipad"))
            return new DeviceTypeInfo(DeviceCategory.Tablet, "iPad", Source: source);

        if (Has(text, "iphone"))
            return new DeviceTypeInfo(DeviceCategory.Phone, "iPhone", Source: source);

        if (Has(text, "apple tv", "appletv"))
            return new DeviceTypeInfo(DeviceCategory.Streaming, "Apple TV", Source: source);

        if (Has(text, "chromecast", "google cast", "googlecast"))
            return new DeviceTypeInfo(DeviceCategory.Streaming, "Chromecast", Source: source);

        if (Has(text, "fire tv", "firetv", "fire-tv"))
            return new DeviceTypeInfo(DeviceCategory.Streaming, "Fire TV", Source: source);

        if (Has(text, "roku"))
            return new DeviceTypeInfo(DeviceCategory.Streaming, "Roku", Source: source);

        if (Has(text, "sonos"))
            return new DeviceTypeInfo(DeviceCategory.Speaker, "Sonos speaker", Source: source);

        if (Has(text, "xbox"))
            return new DeviceTypeInfo(DeviceCategory.Console, "Xbox console", Source: source);

        if (Has(text, "playstation", "ps5", "ps4"))
            return new DeviceTypeInfo(DeviceCategory.Console, "PlayStation", Source: source);

        if (Has(text, "nintendo switch", "nintendo"))
            return new DeviceTypeInfo(DeviceCategory.Console, "Nintendo console", Source: source);

        if (Has(text, "samsung") && Has(text, "tv", "television", "qled", "the frame"))
            return new DeviceTypeInfo(DeviceCategory.Television, "Samsung TV", Source: source);

        if (Has(text, "lg") && Has(text, "tv", "oled", "webos"))
            return new DeviceTypeInfo(DeviceCategory.Television, "LG TV", Source: source);

        if (Has(text, "sony") && Has(text, "tv", "bravia"))
            return new DeviceTypeInfo(DeviceCategory.Television, "Sony TV", Source: source);

        if (Has(text, "bravia", "viera", "webos", "tizen", "smart tv", "smarttv",
                    "android tv", "google tv", "hbbtv"))
            return new DeviceTypeInfo(DeviceCategory.Television, "Smart TV", Source: source);

        if (Has(text, "synology", "diskstation"))
            return new DeviceTypeInfo(DeviceCategory.Nas, "Synology NAS", Source: source);

        if (Has(text, "qnap"))
            return new DeviceTypeInfo(DeviceCategory.Nas, "QNAP NAS", Source: source);

        if (Has(text, "openwrt", "luci", "uhttpd"))
            return new DeviceTypeInfo(DeviceCategory.Router, "OpenWrt router", Source: source);
        if (Has(text, "routeros", "mikrotik"))
            return new DeviceTypeInfo(DeviceCategory.Router, "MikroTik router", Source: source);
        if (Has(text, "unifi", "ubiquiti"))
            return new DeviceTypeInfo(DeviceCategory.Router, "UniFi device", Source: source);
        if (Has(text, "tp-link", "tplink", "archer"))
            return new DeviceTypeInfo(DeviceCategory.Router, "TP-Link router", Source: source);
        if (Has(text, "netgear", "nighthawk"))
            return new DeviceTypeInfo(DeviceCategory.Router, "Netgear router", Source: source);
        if (Has(text, "d-link", "dlink"))
            return new DeviceTypeInfo(DeviceCategory.Router, "D-Link router", Source: source);
        if (Has(text, "asuswrt", "asus router"))
            return new DeviceTypeInfo(DeviceCategory.Router, "ASUS router", Source: source);
        if (Has(text, "keenetic", "zyxel", "tenda", "mercusys", "router", "gateway",
                    "access point"))
            return new DeviceTypeInfo(DeviceCategory.Router, "Router", Source: source);

        if (Has(text, "printer", "laserjet", "officejet", "deskjet", "epson", "brother"))
            return new DeviceTypeInfo(DeviceCategory.Printer, "Printer", Source: source);

        if (Has(text, "hikvision", "dahua", "reolink", "ipcam", "ip camera", "camera"))
            return new DeviceTypeInfo(DeviceCategory.Camera, "IP camera", Source: source);

        if (Has(text, "shelly", "tasmota", "tuya", "sonoff", "smartthings", "smart life",
                    "home assistant", "philips hue"))
            return new DeviceTypeInfo(DeviceCategory.SmartHome, "Smart home device", Source: source);

        if (compact == "nas" || compact.StartsWith("nas-") || compact.StartsWith("nas_") ||
            Has(text, "network storage", "disk station"))
            return new DeviceTypeInfo(DeviceCategory.Nas, "NAS", Source: source);

        if (Has(text, "airplay speaker", "homepod", "speaker"))
            return new DeviceTypeInfo(DeviceCategory.Speaker, "Speaker", Source: source);

        if (Has(text, "raspberry pi", "raspberrypi"))
            return new DeviceTypeInfo(DeviceCategory.Computer, "Raspberry Pi", Source: source);

        if (Has(text, "android"))
            return new DeviceTypeInfo(DeviceCategory.Phone, "Android device", Source: source);

        if (Has(text, "windows") || compact.StartsWith("desktop") || compact.StartsWith("laptop"))
            return new DeviceTypeInfo(DeviceCategory.Computer, "Windows PC", Source: source);

        if (Has(text, "macbook", "imac", "mac mini", "mac-mini"))
            return new DeviceTypeInfo(DeviceCategory.Computer, "Mac", Source: source);

        if (Has(text, "ubuntu", "debian", "fedora", "linux"))
            return new DeviceTypeInfo(DeviceCategory.Computer, "Linux PC", Source: source);

        if (Has(text, "phone", "galaxy", "pixel", "oneplus", "redmi", "xiaomi", "oppo",
                    "vivo", "realme", "huawei", "honor", "infinix", "tecno", "itel",
                    "motorola", "moto ", "nokia"))
            return new DeviceTypeInfo(DeviceCategory.Phone, "Phone", Source: source);

        if (Has(text, "tablet", "tab "))
            return new DeviceTypeInfo(DeviceCategory.Tablet, "Tablet", Source: source);

        if (Has(text, "watch", "wearable"))
            return new DeviceTypeInfo(DeviceCategory.Wearable, "Wearable", Source: source);

        if (Has(text, "tv", "television"))
            return new DeviceTypeInfo(DeviceCategory.Television, "TV", Source: source);

        if (Has(text, "server"))
            return new DeviceTypeInfo(DeviceCategory.Computer, "Server", Source: source);

        if (Has(text, "pc", "desktop", "laptop", "notebook", "computer"))
            return new DeviceTypeInfo(DeviceCategory.Computer, "Computer", Source: source);

        return DeviceTypeInfo.Unknown;
    }

    /// <summary>Classify a DNS question or TLS SNI hostname.</summary>
    public static DeviceTypeInfo FromDomain(string? domain, string source = "network traffic")
    {
        if (string.IsNullOrWhiteSpace(domain)) return DeviceTypeInfo.Unknown;

        string value = domain.Trim().TrimEnd('.').ToLowerInvariant();
        if (value.Length == 0) return DeviceTypeInfo.Unknown;

        if (value.Contains("_airplay._tcp", StringComparison.Ordinal) ||
            value.Contains("_raop._tcp", StringComparison.Ordinal) ||
            value.Contains("_companion-link._tcp", StringComparison.Ordinal))
            return new DeviceTypeInfo(DeviceCategory.Unknown, "Apple device", Source: source);

        if (value.Contains("_googlecast._tcp", StringComparison.Ordinal))
            return new DeviceTypeInfo(DeviceCategory.Streaming, "Chromecast", Source: source);

        if (value.Contains("_ipp._tcp", StringComparison.Ordinal) ||
            value.Contains("_printer._tcp", StringComparison.Ordinal) ||
            value.Contains("_pdl-datastream._tcp", StringComparison.Ordinal) ||
            value.Contains("_uscan._tcp", StringComparison.Ordinal) ||
            value.Contains("_scanner._tcp", StringComparison.Ordinal))
            return new DeviceTypeInfo(DeviceCategory.Printer, "Printer", Source: source);

        if (value.Contains("_sonos._tcp", StringComparison.Ordinal))
            return new DeviceTypeInfo(DeviceCategory.Speaker, "Sonos speaker", Source: source);

        if (value.Contains("_spotify-connect._tcp", StringComparison.Ordinal))
            return new DeviceTypeInfo(DeviceCategory.Speaker, "Speaker", Source: source);

        if (value.Contains("_hap._tcp", StringComparison.Ordinal))
            return new DeviceTypeInfo(DeviceCategory.SmartHome, "Smart home device", Source: source);

        if (value.Contains("_androidtvremote2._tcp", StringComparison.Ordinal))
            return new DeviceTypeInfo(DeviceCategory.Television, "Android TV", Source: source);

        if (value.Contains("_samsungmsf._tcp", StringComparison.Ordinal))
            return new DeviceTypeInfo(DeviceCategory.Television, "Samsung TV", Source: source);

        if (value.Contains("_lg-smart-device._tcp", StringComparison.Ordinal))
            return new DeviceTypeInfo(DeviceCategory.Television, "LG TV", Source: source);

        if (value.Contains("_xbox._tcp", StringComparison.Ordinal))
            return new DeviceTypeInfo(DeviceCategory.Console, "Xbox console", Source: source);

        if (value.EndsWith("android.clients.google.com", StringComparison.Ordinal) ||
            value.EndsWith("mtalk.google.com", StringComparison.Ordinal) ||
            value.EndsWith("android.googleapis.com", StringComparison.Ordinal) ||
            value.Contains("androidtv", StringComparison.Ordinal))
            return new DeviceTypeInfo(DeviceCategory.Phone, "Android device", Source: source);

        // Consoles first: xboxlive.com also ends with live.com.
        if (value.EndsWith("xboxlive.com", StringComparison.Ordinal) ||
            value.EndsWith("xbox.com", StringComparison.Ordinal))
            return new DeviceTypeInfo(DeviceCategory.Console, "Xbox console", Source: source);

        if (value.EndsWith("playstation.net", StringComparison.Ordinal) ||
            value.EndsWith("playstation.com", StringComparison.Ordinal) ||
            value.EndsWith("sonyentertainmentnetwork.com", StringComparison.Ordinal))
            return new DeviceTypeInfo(DeviceCategory.Console, "PlayStation", Source: source);

        if (value.EndsWith("nintendo.net", StringComparison.Ordinal) ||
            value.EndsWith("nintendo.com", StringComparison.Ordinal))
            return new DeviceTypeInfo(DeviceCategory.Console, "Nintendo console", Source: source);

        if (value.EndsWith("windowsupdate.com", StringComparison.Ordinal) ||
            value.EndsWith("msftconnecttest.com", StringComparison.Ordinal) ||
            value.EndsWith("windows.com", StringComparison.Ordinal) ||
            value.EndsWith("microsoft.com", StringComparison.Ordinal) ||
            value.EndsWith("live.com", StringComparison.Ordinal) ||
            value.EndsWith("office.net", StringComparison.Ordinal) ||
            value.EndsWith("msedge.net", StringComparison.Ordinal))
            return new DeviceTypeInfo(DeviceCategory.Computer, "Windows PC", Source: source);

        if (value.EndsWith("apple.com", StringComparison.Ordinal) ||
            value.EndsWith("icloud.com", StringComparison.Ordinal) ||
            value.EndsWith("mzstatic.com", StringComparison.Ordinal) ||
            value.EndsWith("cdn-apple.com", StringComparison.Ordinal) ||
            value.EndsWith("apple-cloudkit.com", StringComparison.Ordinal))
            return new DeviceTypeInfo(DeviceCategory.Unknown, "Apple device", Source: source);

        if (value.EndsWith("samsung.com", StringComparison.Ordinal) ||
            value.EndsWith("samsungapps.com", StringComparison.Ordinal) ||
            value.EndsWith("samsungcloud.com", StringComparison.Ordinal) ||
            value.EndsWith("samsungtv.com", StringComparison.Ordinal))
            return new DeviceTypeInfo(DeviceCategory.Unknown, "Samsung device", Source: source);

        if (value.EndsWith("lge.com", StringComparison.Ordinal) ||
            value.EndsWith("lgappstv.com", StringComparison.Ordinal) ||
            value.EndsWith("lg.com", StringComparison.Ordinal))
            return new DeviceTypeInfo(DeviceCategory.Unknown, "LG device", Source: source);

        if (value.EndsWith("roku.com", StringComparison.Ordinal))
            return new DeviceTypeInfo(DeviceCategory.Streaming, "Roku", Source: source);

        if (value.EndsWith("sonos.com", StringComparison.Ordinal))
            return new DeviceTypeInfo(DeviceCategory.Speaker, "Sonos speaker", Source: source);

        if (value.EndsWith("hikvision.com", StringComparison.Ordinal) ||
            value.EndsWith("dahuasecurity.com", StringComparison.Ordinal) ||
            value.EndsWith("reolink.com", StringComparison.Ordinal))
            return new DeviceTypeInfo(DeviceCategory.Camera, "IP camera", Source: source);

        if (value.EndsWith("synology.com", StringComparison.Ordinal) ||
            value.EndsWith("qnap.com", StringComparison.Ordinal))
            return new DeviceTypeInfo(DeviceCategory.Nas, "NAS", Source: source);

        if (value.Contains("tplink", StringComparison.Ordinal) ||
            value.Contains("netgear", StringComparison.Ordinal) ||
            value.Contains("mikrotik", StringComparison.Ordinal) ||
            value.Contains("ubnt", StringComparison.Ordinal))
            return new DeviceTypeInfo(DeviceCategory.Router, "Router", Source: source);

        if (value.EndsWith("tuya.com", StringComparison.Ordinal) ||
            value.EndsWith("shelly.cloud", StringComparison.Ordinal) ||
            value.EndsWith("sonoff.tech", StringComparison.Ordinal))
            return new DeviceTypeInfo(DeviceCategory.SmartHome, "Smart home device", Source: source);

        return DeviceTypeInfo.Unknown;
    }

    /// <summary>
    /// Classify a device from its NIC vendor (OUI). Vendor-only guesses stay
    /// conservative: single-purpose vendors map to a category, while broad
    /// consumer brands only produce a "<vendor> device" label.
    /// </summary>
    public static DeviceTypeInfo FromVendor(string? vendor, string? model = null, string source = "MAC vendor")
    {
        string? cleanVendor = Clean(vendor);
        if (cleanVendor is null) return DeviceTypeInfo.Unknown;

        string v = cleanVendor.ToLowerInvariant();
        string? cleanModel = Clean(model);
        string? detail = cleanModel is not null &&
                         !cleanModel.Equals(cleanVendor, StringComparison.OrdinalIgnoreCase)
            ? $"{cleanVendor} · {cleanModel}"
            : cleanVendor;

        if (Has(v, "gongjin", "tp-link", "tplink", "netgear", "d-link", "dlink", "asus",
                   "cisco", "ubiquiti", "aruba", "zte", "giga-byte", "mikrotik", "zyxel",
                   "fortinet", "juniper", "sagemcom", "technicolor", "arris", "tenda",
                   "mercusys"))
        {
            string name = Has(v, "ubiquiti", "aruba", "cisco") ? "Network device"
                : Has(v, "gongjin") ? "Gongjin router"
                : $"{cleanVendor} router";
            return new DeviceTypeInfo(DeviceCategory.Router, name, detail, source);
        }

        if (Has(v, "roku"))
            return new DeviceTypeInfo(DeviceCategory.Streaming, "Roku", detail, source);
        if (Has(v, "sonos"))
            return new DeviceTypeInfo(DeviceCategory.Speaker, "Sonos speaker", detail, source);
        if (Has(v, "nintendo"))
            return new DeviceTypeInfo(DeviceCategory.Console, "Nintendo console", detail, source);
        if (Has(v, "raspberry pi"))
            return new DeviceTypeInfo(DeviceCategory.Computer, "Raspberry Pi", detail, source);
        if (Has(v, "espressif"))
            return new DeviceTypeInfo(DeviceCategory.SmartHome, "Smart home device", detail, source);
        if (Has(v, "tuya", "shelly", "sonoff"))
            return new DeviceTypeInfo(DeviceCategory.SmartHome, "Smart home device", detail, source);
        if (Has(v, "hikvision", "dahua", "reolink"))
            return new DeviceTypeInfo(DeviceCategory.Camera, "IP camera", detail, source);
        if (Has(v, "synology", "qnap"))
            return new DeviceTypeInfo(DeviceCategory.Nas, "NAS", detail, source);
        if (Has(v, "brother", "epson", "xerox", "lexmark"))
            return new DeviceTypeInfo(DeviceCategory.Printer, "Printer", detail, source);

        if (Has(v, "apple", "samsung", "lg", "huawei", "xiaomi", "google", "amazon", "sony",
                   "philips", "canon", "hp", "dell", "lenovo", "microsoft", "motorola", "nokia",
                   "oneplus", "oppo", "vivo", "realme"))
            return new DeviceTypeInfo(DeviceCategory.Unknown, $"{cleanVendor} device", detail, source);

        return DeviceTypeInfo.Unknown;
    }

    /// <summary>Classify a device from mDNS/Bonjour services, instance name, SRV/TXT model data.</summary>
    public static DeviceTypeInfo FromMdns(
        IReadOnlyCollection<string>? services,
        string? instanceName = null,
        string? model = null,
        string? txt = null,
        string source = "mDNS")
    {
        string serviceText = services is null
            ? ""
            : string.Join(" ", services).ToLowerInvariant();
        string all = $"{serviceText} {instanceName} {model} {txt}".ToLowerInvariant();
        string? detail = Clean(model) ?? Clean(instanceName);

        if (serviceText.Contains("_googlecast._tcp", StringComparison.Ordinal) ||
            Has(all, "chromecast", "google cast"))
            return new DeviceTypeInfo(DeviceCategory.Streaming, "Chromecast", detail, source);

        if (serviceText.Contains("_androidtvremote2._tcp", StringComparison.Ordinal) ||
            Has(all, "android tv", "androidtv"))
            return new DeviceTypeInfo(DeviceCategory.Television, "Android TV", detail, source);

        if (serviceText.Contains("_samsungmsf._tcp", StringComparison.Ordinal) ||
            (Has(all, "samsung") && Has(all, "tv", "qled", "the frame")))
            return new DeviceTypeInfo(DeviceCategory.Television, "Samsung TV", detail, source);

        if (serviceText.Contains("_lg-smart-device._tcp", StringComparison.Ordinal))
            return new DeviceTypeInfo(DeviceCategory.Television, "LG TV", detail, source);

        if (serviceText.Contains("_sonos._tcp", StringComparison.Ordinal) || Has(all, "sonos"))
            return new DeviceTypeInfo(DeviceCategory.Speaker, "Sonos speaker", detail, source);

        if (serviceText.Contains("_airplay._tcp", StringComparison.Ordinal) ||
            serviceText.Contains("_raop._tcp", StringComparison.Ordinal) ||
            serviceText.Contains("_companion-link._tcp", StringComparison.Ordinal))
        {
            if (Has(all, "appletv", "apple tv"))
                return new DeviceTypeInfo(DeviceCategory.Streaming, "Apple TV", detail, source);
            if (Has(all, "homepod"))
                return new DeviceTypeInfo(DeviceCategory.Speaker, "HomePod", detail, source);

            DeviceTypeInfo named = FromName(instanceName, source);
            if (named.IsKnown) return named;

            if (serviceText.Contains("_raop._tcp", StringComparison.Ordinal))
                return new DeviceTypeInfo(DeviceCategory.Speaker, "AirPlay speaker", detail, source);

            return new DeviceTypeInfo(DeviceCategory.Unknown, "Apple device", detail, source);
        }

        if (serviceText.Contains("_spotify-connect._tcp", StringComparison.Ordinal))
            return new DeviceTypeInfo(DeviceCategory.Speaker, "Speaker", detail, source);

        if (serviceText.Contains("_ipp._tcp", StringComparison.Ordinal) ||
            serviceText.Contains("_printer._tcp", StringComparison.Ordinal) ||
            serviceText.Contains("_pdl-datastream._tcp", StringComparison.Ordinal))
        {
            string name = Has(all, "epson") ? "Epson printer"
                : Has(all, "brother") ? "Brother printer"
                : "Printer";
            return new DeviceTypeInfo(DeviceCategory.Printer, name, detail, source);
        }

        if (serviceText.Contains("_hap._tcp", StringComparison.Ordinal))
            return new DeviceTypeInfo(
                DeviceCategory.SmartHome,
                Has(all, "hue") ? "Philips Hue" : "Smart home device",
                detail,
                source);

        DeviceTypeInfo byInstance = FromName(instanceName, source);
        if (byInstance.IsKnown) return byInstance;

        if (Has(all, "macbook", "imac", "mac mini", "macmini", "mac studio", "mac pro", "macos"))
            return new DeviceTypeInfo(DeviceCategory.Computer, "Mac", detail, source);
        if (Has(all, "windows"))
            return new DeviceTypeInfo(DeviceCategory.Computer, "Windows PC", detail, source);

        DeviceTypeInfo byModel = FromName(model, source);
        return byModel.IsKnown ? byModel : DeviceTypeInfo.Unknown;
    }

    /// <summary>Classify a UPnP/SSDP device description.</summary>
    public static DeviceTypeInfo FromUpnp(
        string? manufacturer,
        string? model,
        string? deviceType = null,
        string source = "UPnP")
    {
        string all = $"{manufacturer} {model} {deviceType}".Trim();
        if (all.Length == 0) return DeviceTypeInfo.Unknown;

        if (Has(all, "InternetGatewayDevice", "WirelessRouter", "Router"))
            return new DeviceTypeInfo(DeviceCategory.Router, "Router", ManufacturerDetail(manufacturer, model), source);
        if (Has(all, "Printer", "PrintBasic"))
            return new DeviceTypeInfo(DeviceCategory.Printer, "Printer", ManufacturerDetail(manufacturer, model), source);
        if (Has(all, "Hikvision", "Dahua", "Reolink"))
            return new DeviceTypeInfo(DeviceCategory.Camera, "IP camera", ManufacturerDetail(manufacturer, model), source);
        if (Has(all, "Sonos"))
            return new DeviceTypeInfo(DeviceCategory.Speaker, "Sonos speaker", ManufacturerDetail(manufacturer, model), source);
        if (Has(all, "Roku"))
            return new DeviceTypeInfo(DeviceCategory.Streaming, "Roku", ManufacturerDetail(manufacturer, model), source);
        if (Has(all, "Xbox"))
            return new DeviceTypeInfo(DeviceCategory.Console, "Xbox console", ManufacturerDetail(manufacturer, model), source);
        if (Has(all, "PlayStation"))
            return new DeviceTypeInfo(DeviceCategory.Console, "PlayStation", ManufacturerDetail(manufacturer, model), source);
        if (Has(all, "Nintendo"))
            return new DeviceTypeInfo(DeviceCategory.Console, "Nintendo console", ManufacturerDetail(manufacturer, model), source);
        if (Has(all, "Synology", "DiskStation", "QNAP", "MediaServer"))
            return new DeviceTypeInfo(DeviceCategory.Nas, "NAS", ManufacturerDetail(manufacturer, model), source);
        if (Has(all, "Samsung") && Has(all, "TV", "Television", "QLED", "The Frame", "MediaRenderer"))
            return new DeviceTypeInfo(DeviceCategory.Television, "Samsung TV", ManufacturerDetail(manufacturer, model), source);
        if (Has(all, "LG") && Has(all, "TV", "OLED", "WebOS", "MediaRenderer"))
            return new DeviceTypeInfo(DeviceCategory.Television, "LG TV", ManufacturerDetail(manufacturer, model), source);
        if (Has(all, "Sony") && Has(all, "TV", "BRAVIA", "MediaRenderer"))
            return new DeviceTypeInfo(DeviceCategory.Television, "Sony TV", ManufacturerDetail(manufacturer, model), source);
        if (Has(all, "MediaRenderer"))
            return new DeviceTypeInfo(DeviceCategory.Streaming, "Media player", ManufacturerDetail(manufacturer, model), source);
        if (Has(all, "MediaServer"))
            return new DeviceTypeInfo(DeviceCategory.Nas, "Media server", ManufacturerDetail(manufacturer, model), source);
        if (Has(all, "Google") && Has(all, "Chromecast", "Cast"))
            return new DeviceTypeInfo(DeviceCategory.Streaming, "Chromecast", ManufacturerDetail(manufacturer, model), source);
        if (Has(all, "Amazon") && Has(all, "Fire TV", "FireTV"))
            return new DeviceTypeInfo(DeviceCategory.Streaming, "Fire TV", ManufacturerDetail(manufacturer, model), source);

        return FromName(all, source);
    }

    private static string? ManufacturerDetail(string? manufacturer, string? model)
    {
        string? vendor = Clean(manufacturer);
        string? name = Clean(model);
        if (vendor is null) return name;
        if (name is null || name.Contains(vendor, StringComparison.OrdinalIgnoreCase)) return name ?? vendor;
        return $"{vendor} {name}";
    }

    private static string AndroidName(string? model, bool tablet)
    {
        string suffix = tablet ? "tablet" : "phone";
        string value = (model ?? "").ToUpperInvariant();

        if (value.StartsWith("SM-") || value.StartsWith("SAMSUNG"))
            return $"Samsung Galaxy {suffix}";
        if (value.Contains("PIXEL"))
            return $"Pixel {suffix}";
        if (value.Contains("ONEPLUS"))
            return $"OnePlus {suffix}";
        if (value.Contains("REDMI") || value.Contains("POCO") || value.StartsWith("MI "))
            return $"Xiaomi {suffix}";
        if (value.StartsWith("CPH") || value.Contains("OPPO"))
            return $"Oppo {suffix}";
        if (value.StartsWith("V2") || value.Contains("VIVO"))
            return $"Vivo {suffix}";
        if (value.StartsWith("RMX") || value.Contains("REALME"))
            return $"Realme {suffix}";
        if (value.StartsWith("MOTO") || value.Contains("MOTOROLA"))
            return $"Motorola {suffix}";
        if (value.Contains("HUAWEI") || value.StartsWith("ELE-") || value.StartsWith("VOG-"))
            return $"Huawei {suffix}";
        if (value.Contains("NOKIA"))
            return $"Nokia {suffix}";
        if (value.Contains("INFINIX"))
            return $"Infinix {suffix}";
        if (value.Contains("TECNO"))
            return $"Tecno {suffix}";
        if (value.Contains("ITEL"))
            return $"itel {suffix}";

        return $"Android {suffix}";
    }

    private static string? AndroidModelOf(string ua)
    {
        string? model = Clean(Capture(AndroidModel, ua));
        if (model is null) return null;

        // UAs sometimes use placeholders such as "K", "wv" or "Mobile".
        if (model.Length <= 2) return null;
        if (model.Equals("wv", StringComparison.OrdinalIgnoreCase) ||
            model.Equals("Mobile", StringComparison.OrdinalIgnoreCase) ||
            model.Equals("Tablet", StringComparison.OrdinalIgnoreCase) ||
            model.Equals("Build", StringComparison.OrdinalIgnoreCase) ||
            model.Equals("Linux", StringComparison.OrdinalIgnoreCase) ||
            model.Equals("U", StringComparison.OrdinalIgnoreCase))
            return null;

        return model;
    }

    private static string? AndroidVersionOf(string ua) =>
        Clean(Capture(AndroidVersion, ua));

    private static string? AppleDetail(string ua)
    {
        string? version = Capture(AppleVersion, ua) ?? Capture(AppleCpuOsVersion, ua);
        version = version?.Replace('_', '.');
        return version is null ? null : $"iOS {version}";
    }

    private static string? Capture(Regex regex, string value)
    {
        Match match = regex.Match(value);
        return match.Success ? match.Groups["version"].Success
            ? match.Groups["version"].Value
            : match.Groups["model"].Value
            : null;
    }

    private static string? Clean(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;

        string cleaned = string.Join(
            " ",
            value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        cleaned = new string(cleaned.Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (cleaned.Length > 48) cleaned = cleaned[..48].TrimEnd();
        return cleaned.Length == 0 ? null : cleaned;
    }

    private static bool Has(string haystack, params string[] needles) =>
        needles.Any(needle => haystack.Contains(needle, StringComparison.OrdinalIgnoreCase));
}
