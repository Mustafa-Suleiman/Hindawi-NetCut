using System.Text;
using ArpShaper;
using Xunit;

namespace ArpShaper.Tests;

public class DeviceDiscoveryTests
{
    [Fact]
    public void SsdpSearchUsesTheUpnpDiscoveryShape()
    {
        string query = Encoding.ASCII.GetString(DeviceDiscovery.BuildSsdpSearch());

        Assert.StartsWith("M-SEARCH * HTTP/1.1\r\n", query);
        Assert.Contains("HOST: 239.255.255.250:1900\r\n", query);
        Assert.Contains("MAN: \"ssdp:discover\"\r\n", query);
        Assert.Contains("ST: ssdp:all\r\n", query);
        Assert.EndsWith("\r\n\r\n", query);
    }

    [Fact]
    public void SsdpLocationIsReadFromA200Response()
    {
        byte[] response = Encoding.UTF8.GetBytes(
            "HTTP/1.1 200 OK\r\n" +
            "CACHE-CONTROL: max-age=1800\r\n" +
            "LOCATION: http://192.168.1.2:9197/dmr\r\n" +
            "ST: urn:schemas-upnp-org:device:MediaRenderer:1\r\n" +
            "\r\n");

        Uri? location = DeviceDiscovery.ParseSsdpLocation(response);

        Assert.NotNull(location);
        Assert.Equal("192.168.1.2", location!.Host);
        Assert.Equal(9197, location.Port);
        Assert.Equal("/dmr", location.AbsolutePath);
    }

    [Fact]
    public void SsdpRejectsNon200AndHttpsLocations()
    {
        byte[] notFound = Encoding.UTF8.GetBytes(
            "HTTP/1.1 404 Not Found\r\n" +
            "LOCATION: http://192.168.1.2/device.xml\r\n\r\n");
        Assert.Null(DeviceDiscovery.ParseSsdpLocation(notFound));

        byte[] https = Encoding.UTF8.GetBytes(
            "HTTP/1.1 200 OK\r\n" +
            "LOCATION: https://192.168.1.2/device.xml\r\n\r\n");
        Assert.Null(DeviceDiscovery.ParseSsdpLocation(https));
    }

    [Fact]
    public void SamsungDescriptionYieldsThePersonalName()
    {
        FriendlyDevice? device = DeviceDiscovery.ParseDeviceDescription("""
            <?xml version="1.0"?>
            <root xmlns="urn:schemas-upnp-org:device-1-0">
              <specVersion><major>1</major><minor>0</minor></specVersion>
              <device>
                <deviceType>urn:schemas-upnp-org:device:MediaRenderer:1</deviceType>
                <friendlyName>M.S</friendlyName>
                <manufacturer>Samsung Electronics</manufacturer>
                <modelDescription>Samsung TV DMR</modelDescription>
                <modelName>QA55Q80CAUXEG</modelName>
              </device>
            </root>
            """);

        Assert.NotNull(device);
        Assert.Equal("M.S", device!.Name);
        Assert.Equal("Samsung Electronics", device.Manufacturer);
        Assert.Equal("QA55Q80CAUXEG", device.Model);
        Assert.Equal("M.S (Samsung)", device.DisplayName);
    }

    [Fact]
    public void GenericFriendlyNameFallsBackToVendorAndModel()
    {
        FriendlyDevice? device = DeviceDiscovery.ParseDeviceDescription("""
            <root xmlns="urn:schemas-upnp-org:device-1-0">
              <device>
                <friendlyName>MediaRenderer</friendlyName>
                <manufacturer>Samsung Electronics</manufacturer>
                <modelName>QA55Q80CAUXEG</modelName>
              </device>
            </root>
            """);

        Assert.NotNull(device);
        Assert.Equal("Samsung Electronics QA55Q80CAUXEG", device!.Name);
        Assert.Equal("Samsung Electronics QA55Q80CAUXEG", device.DisplayName);
    }

    [Fact]
    public void DescriptionsWithoutAUsableNameAreRejected()
    {
        Assert.Null(DeviceDiscovery.ParseDeviceDescription("<not xml"));
        Assert.Null(DeviceDiscovery.ParseDeviceDescription("<root><device /></root>"));
        Assert.Null(DeviceDiscovery.ParseDeviceDescription("""
            <root><device>
              <friendlyName>UPnP Device</friendlyName>
              <manufacturer>Unknown</manufacturer>
            </device></root>
            """));
    }

    [Theory]
    [InlineData("Samsung Electronics", "Samsung")]
    [InlineData("ZTE Corporation", "ZTE")]
    [InlineData("GIGA-BYTE TECHNOLOGY CO.,LTD.", "GIGA-BYTE")]
    [InlineData("SHENZHEN GONGJIN ELECTRONICS CO.,LT", "SHENZHEN GONGJIN")]
    [InlineData("Roku, Inc.", "Roku")]
    public void VendorNamesAreShortened(string input, string expected)
    {
        Assert.Equal(expected, DeviceDiscovery.ShortVendor(input));
    }

    [Theory]
    [InlineData("Living Room TV", "Samsung", "Living Room TV")]
    [InlineData("M.S", "Samsung", "M.S (Samsung)")]
    [InlineData("QA55Q80CAUXEG", "Samsung", "QA55Q80CAUXEG (Samsung)")]
    [InlineData("M.S", null, "M.S")]
    public void DisplayNameOnlyAddsVendorWhenUseful(
        string name, string? vendor, string expected)
    {
        var device = new FriendlyDevice(name, vendor, null);
        Assert.Equal(expected, device.DisplayName);
    }

    [Fact]
    public void TextIsCollapsedAndControlCharactersAreRemoved()
    {
        Assert.Equal("Living room TV", DeviceDiscovery.CleanText("  Living\n\t room   TV  "));
        Assert.Null(DeviceDiscovery.CleanText(" \r\n\t "));
    }
}
