using ArpShaper;
using Xunit;

namespace ArpShaper.Tests;

public class DeviceTypeGuesserTests
{
    [Fact]
    public void AndroidUserAgentIdentifiesAPhone()
    {
        DeviceTypeInfo type = DeviceTypeGuesser.FromUserAgent(
            "Mozilla/5.0 (Linux; Android 13; SM-S918B Build/TP1A.220624.014; wv) " +
            "AppleWebKit/537.36 (KHTML, like Gecko) Version/4.0 Chrome/119.0 Mobile Safari/537.36");

        Assert.Equal(DeviceCategory.Phone, type.Category);
        Assert.Equal("Samsung Galaxy phone", type.Name);
        Assert.Contains("Android 13", type.Detail);
        Assert.Contains("SM-S918B", type.Detail);
    }

    [Fact]
    public void IPhoneUserAgentCarriesTheIosVersion()
    {
        DeviceTypeInfo type = DeviceTypeGuesser.FromUserAgent(
            "Mozilla/5.0 (iPhone; CPU iPhone OS 17_1 like Mac OS X) " +
            "AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.1 Mobile/15E148 Safari/604.1");

        Assert.Equal(DeviceCategory.Phone, type.Category);
        Assert.Equal("iPhone", type.Name);
        Assert.Equal("iOS 17.1", type.Detail);
    }

    [Fact]
    public void ConsoleUserAgentWinsOverWindows()
    {
        DeviceTypeInfo type = DeviceTypeGuesser.FromUserAgent(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64; Xbox; Xbox One) " +
            "AppleWebKit/537.36 (KHTML, like Gecko) Chrome/119.0 Safari/537.36");

        Assert.Equal(DeviceCategory.Console, type.Category);
        Assert.Equal("Xbox console", type.Name);
    }

    [Fact]
    public void ServerAndUpnpBannersIdentifyAppliances()
    {
        Assert.Equal(
            DeviceCategory.Camera,
            DeviceTypeGuesser.FromServer("Hikvision-Webs").Category);

        DeviceTypeInfo tv = DeviceTypeGuesser.FromUpnp(
            "Samsung Electronics",
            "QA55Q80CAUXEG",
            "MediaRenderer");
        Assert.Equal(DeviceCategory.Television, tv.Category);
        Assert.Equal("Samsung TV", tv.Name);

        DeviceTypeInfo nas = DeviceTypeGuesser.FromUpnp("Synology", "DiskStation DS920+");
        Assert.Equal(DeviceCategory.Nas, nas.Category);
    }

    [Fact]
    public void HostnamesAndDomainsFillInPrivateMacDevices()
    {
        DeviceTypeInfo phone = DeviceTypeGuesser.FromName("Galaxy-S21-FE");
        Assert.Equal(DeviceCategory.Phone, phone.Category);

        DeviceTypeInfo android = DeviceTypeGuesser.FromDomain("android.clients.google.com");
        Assert.Equal(DeviceCategory.Phone, android.Category);

        DeviceTypeInfo cast = DeviceTypeGuesser.FromDomain("_googlecast._tcp.local");
        Assert.Equal(DeviceCategory.Streaming, cast.Category);
        Assert.Equal("Chromecast", cast.Name);

        DeviceTypeInfo xbox = DeviceTypeGuesser.FromDomain("xboxlive.com");
        Assert.Equal(DeviceCategory.Console, xbox.Category);
    }

    [Fact]
    public void UnknownInputStaysUnknown()
    {
        Assert.False(DeviceTypeGuesser.FromUserAgent("").IsKnown);
        Assert.False(DeviceTypeGuesser.FromName("Living Room").IsKnown);
        Assert.False(DeviceTypeGuesser.FromServer("nginx").IsKnown);
        Assert.False(DeviceTypeGuesser.FromDomain("example.com").IsKnown);
    }

    [Fact]
    public void TooltipIncludesDetailAndSource()
    {
        DeviceTypeInfo type = DeviceTypeGuesser.FromUserAgent(
            "Mozilla/5.0 (iPad; CPU OS 17_0 like Mac OS X) Mobile/15E148",
            "HTTP User-Agent");

        Assert.Contains("iPad", type.Tooltip);
        Assert.Contains("iOS 17.0", type.Tooltip);
        Assert.Contains("HTTP User-Agent", type.Tooltip);
    }
}
