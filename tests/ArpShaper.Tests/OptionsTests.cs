using ArpShaper;
using Xunit;

namespace ArpShaper.Tests;

public class OptionsTests
{
    [Fact]
    public void DefaultsAreSensible()
    {
        var opt = Options.Parse(Array.Empty<string>());

        Assert.Equal(3000u, opt.DownKbps);
        Assert.Equal(800u, opt.UpKbps);
        Assert.Null(opt.Adapter);
        Assert.Empty(opt.Targets);
        Assert.False(opt.ListOnly);
        Assert.False(opt.ListAdapters);
        Assert.False(opt.NoShape);
        Assert.False(opt.Help);
    }

    [Fact]
    public void ParsesEverySupportedOption()
    {
        var opt = Options.Parse(new[]
        {
            "--iface", "Ethernet",
            "--targets", "192.168.1.23, 192.168.1.24",
            "--down", "2000",
            "--up", "500",
            "--list",
            "--adapters",
            "--no-shape",
        });

        Assert.Equal("Ethernet", opt.Adapter);
        Assert.Equal(new[] { "192.168.1.23", "192.168.1.24" }, opt.Targets.Select(t => t.ToString()));
        Assert.Equal(2000u, opt.DownKbps);
        Assert.Equal(500u, opt.UpKbps);
        Assert.True(opt.ListOnly);
        Assert.True(opt.ListAdapters);
        Assert.True(opt.NoShape);
    }

    [Theory]
    [InlineData("-h")]
    [InlineData("--help")]
    public void HelpFlagWorks(string flag)
    {
        var opt = Options.Parse(new[] { flag });
        Assert.True(opt.Help);
    }

    [Theory]
    [InlineData("--down", "0")]
    [InlineData("--down", "-5")]
    [InlineData("--down", "fast")]
    [InlineData("--up", "0")]
    [InlineData("--up", "1.5")]
    public void RejectsBadRates(string flag, string value)
    {
        var ex = Assert.Throws<ArgumentException>(() => Options.Parse(new[] { flag, value }));
        Assert.Contains("bad rate", ex.Message);
    }

    [Fact]
    public void RejectsMissingValues()
    {
        Assert.Throws<ArgumentException>(() => Options.Parse(new[] { "--targets" }));
        Assert.Throws<ArgumentException>(() => Options.Parse(new[] { "--iface" }));
        Assert.Throws<ArgumentException>(() => Options.Parse(new[] { "--down" }));
    }

    [Fact]
    public void RejectsUnknownOptions()
    {
        var ex = Assert.Throws<ArgumentException>(() => Options.Parse(new[] { "--turbo" }));
        Assert.Contains("unknown option", ex.Message);
    }

    [Fact]
    public void RejectsMalformedAndIpv6Targets()
    {
        Assert.Throws<ArgumentException>(() => Options.Parse(new[] { "--targets", "not-an-ip" }));

        var ex = Assert.Throws<ArgumentException>(() => Options.Parse(new[] { "--targets", "2001:db8::1" }));
        Assert.Contains("not an IPv4", ex.Message);
    }

    [Fact]
    public void UsageMentionsRequirementsAndUi()
    {
        Assert.Contains("--adapters", Options.Usage);
        Assert.Contains("Npcap", Options.Usage);
        Assert.Contains("HindawiNetCut.exe", Options.Usage);
    }
}
