using ArpShaper;
using Xunit;

namespace ArpShaper.Tests;

public class HttpDeviceProbeTests
{
    [Theory]
    [InlineData("<html><head><title>OpenWrt</title></head></html>", "OpenWrt")]
    [InlineData("<TITLE class=\"x\">\n  Living   Room TV\n</TITLE>", "Living Room TV")]
    [InlineData("<html><title>Router &amp; AP</title></html>", "Router & AP")]
    [InlineData("<html><body>no title</body></html>", null)]
    [InlineData("", null)]
    public void ParsesHtmlTitle(string html, string? expected)
    {
        Assert.Equal(expected, HttpDeviceProbe.ParseHtmlTitle(html));
    }

    [Theory]
    [InlineData("Basic realm=\"Synology DiskStation\"", "Synology DiskStation")]
    [InlineData("Digest realm=Router, qop=auth", "Router")]
    [InlineData("Basic realm=\"\"", null)]
    [InlineData("", null)]
    public void ParsesAuthenticationRealm(string header, string? expected)
    {
        Assert.Equal(expected, HttpDeviceProbe.ParseRealm(header));
    }

    [Theory]
    [InlineData("LuCI - Lua Configuration Interface", null, null, null, "OpenWrt router")]
    [InlineData("admin", "nginx", null, "<a href=\"cgi-bin/luci/\">LuCI</a>", "OpenWrt router")]
    [InlineData(null, "nginx", "Synology DiskStation", null, "Synology NAS")]
    [InlineData("IP Camera", null, null, null, "IP camera")]
    [InlineData("HP LaserJet", null, null, null, "Printer")]
    [InlineData("Plex Media Server", null, null, null, "Plex server")]
    [InlineData("TP-LINK Archer", null, null, null, "TP-Link router")]
    [InlineData("Chromecast", null, null, null, "Chromecast")]
    [InlineData("LG-7200", "uhttpd", null, null, "OpenWrt router")]
    [InlineData("Login", "uhttpd/1.0", null, "<link href=\"/luci-static/resources/style.css\">", "OpenWrt router")]
    [InlineData("MikroTik RouterOS", null, null, null, "MikroTik router")]
    [InlineData("ASUSWRT", null, null, null, "ASUS router")]
    [InlineData("NETGEAR genie", null, null, null, "Netgear router")]
    [InlineData("Dahua Technology", null, null, null, "Dahua camera")]
    [InlineData("Sonos", null, null, null, "Sonos speaker")]
    [InlineData("Setup", null, null, "<script>var d={type:\"shelly\"}</script>", "Shelly device")]
    [InlineData("Living Room TV", null, null, null, "Living Room TV")]
    public void ClassifiesUsefulWebPages(
        string? title, string? server, string? realm, string? body, string expected)
    {
        Assert.Equal(expected, HttpDeviceProbe.Classify(title, server, realm, body));
    }

    [Theory]
    [InlineData("Login", "nginx", null, null)]
    [InlineData("Web Interface", null, null, null)]
    [InlineData("404 Not Found", null, null, null)]
    [InlineData("192.168.1.1", null, null, null)]
    [InlineData(null, "lighttpd", null, null)]
    [InlineData("", null, null, null)]
    public void RejectsGenericPages(string? title, string? server, string? realm, string? body)
    {
        Assert.Null(HttpDeviceProbe.Classify(title, server, realm, body));
    }

    [Fact]
    public void TextIsCollapsed()
    {
        Assert.Equal("Living room TV", HttpDeviceProbe.Clean("  Living\n\t room   TV  "));
        Assert.Null(HttpDeviceProbe.Clean(" \r\n "));
    }
}
