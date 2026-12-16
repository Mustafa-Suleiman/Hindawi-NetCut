using System.Net;
using System.Net.NetworkInformation;
using ArpShaper;
using Xunit;

namespace ArpShaper.Tests;

public class TargetSelectorTests
{
    private static readonly IPAddress Self = IPAddress.Parse("192.168.1.10");
    private static readonly IPAddress Gateway = IPAddress.Parse("192.168.1.1");

    private static readonly IReadOnlyDictionary<uint, Host> Hosts = new Dictionary<uint, Host>
    {
        [Lan.Key(Gateway)] = new(Gateway, PhysicalAddress.Parse("AA-BB-CC-DD-EE-FF")),
        [Lan.Key(Self)] = new(Self, PhysicalAddress.Parse("00-11-22-33-44-55")),
        [Lan.Key(IPAddress.Parse("192.168.1.23"))] =
            new(IPAddress.Parse("192.168.1.23"), PhysicalAddress.Parse("00-11-22-33-44-66")),
        [Lan.Key(IPAddress.Parse("192.168.1.24"))] =
            new(IPAddress.Parse("192.168.1.24"), PhysicalAddress.Parse("00-11-22-33-44-77")),
    };

    [Fact]
    public void DefaultSelectsEveryHostExceptSelfAndGatewaySortedByIp()
    {
        var targets = TargetSelector.Select(Hosts, Array.Empty<IPAddress>(), Self, Gateway);

        Assert.Equal(
            new[] { "192.168.1.23", "192.168.1.24" },
            targets.Select(t => t.Ip.ToString()));
    }

    [Fact]
    public void RequestedTargetsKeepOrderAndAreDeduplicated()
    {
        var requested = new[]
        {
            IPAddress.Parse("192.168.1.24"),
            IPAddress.Parse("192.168.1.23"),
            IPAddress.Parse("192.168.1.24"),
        };

        var targets = TargetSelector.Select(Hosts, requested, Self, Gateway);

        Assert.Equal(
            new[] { "192.168.1.24", "192.168.1.23" },
            targets.Select(t => t.Ip.ToString()));
    }

    [Fact]
    public void MissingTargetIsRejected()
    {
        var ex = Assert.Throws<ArgumentException>(() => TargetSelector.Select(
            Hosts, new[] { IPAddress.Parse("192.168.1.99") }, Self, Gateway));

        Assert.Contains("did not answer ARP", ex.Message);
    }

    [Fact]
    public void SelfAndGatewayCannotBeTargets()
    {
        Assert.Contains("this PC", Assert.Throws<ArgumentException>(() =>
            TargetSelector.Select(Hosts, new[] { Self }, Self, Gateway)).Message);

        Assert.Contains("gateway", Assert.Throws<ArgumentException>(() =>
            TargetSelector.Select(Hosts, new[] { Gateway }, Self, Gateway)).Message);
    }

    [Fact]
    public void Ipv6TargetIsRejected()
    {
        Assert.Contains("not an IPv4", Assert.Throws<ArgumentException>(() =>
            TargetSelector.Select(Hosts, new[] { IPAddress.IPv6Loopback }, Self, Gateway)).Message);
    }

    [Fact]
    public void EmptyDefaultSelectionIsAllowed()
    {
        var onlyInfrastructure = new Dictionary<uint, Host>
        {
            [Lan.Key(Gateway)] = Hosts[Lan.Key(Gateway)],
            [Lan.Key(Self)] = Hosts[Lan.Key(Self)],
        };

        Assert.Empty(TargetSelector.Select(onlyInfrastructure, Array.Empty<IPAddress>(), Self, Gateway));
    }
}
