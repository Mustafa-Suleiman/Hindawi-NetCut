using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace ArpShaper;

/// <summary>A usable IPv4 adapter: address, mask, default gateway and interface index.</summary>
internal sealed record AdapterInfo(
    NetworkInterface Nic,
    IPAddress LocalIp,
    IPAddress Mask,
    IPAddress Gateway,
    int? Index)
{
    public string Name => Nic.Name;

    public override string ToString() => $"{Nic.Name}  ·  {LocalIp}";
}

internal static class Networks
{
    /// <summary>All active adapters that have an IPv4 address, a mask and a default gateway.</summary>
    public static IReadOnlyList<AdapterInfo> ListAdapters()
    {
        var list = new List<AdapterInfo>();

        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up) continue;
            if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;

            try
            {
                var props = nic.GetIPProperties();
                var uni = props.UnicastAddresses.FirstOrDefault(u =>
                    u.Address.AddressFamily == AddressFamily.InterNetwork && u.IPv4Mask is not null);
                var gw = props.GatewayAddresses.FirstOrDefault(g =>
                    g.Address.AddressFamily == AddressFamily.InterNetwork &&
                    !g.Address.Equals(IPAddress.Any));

                if (uni?.IPv4Mask is null || gw is null) continue;

                int? index = null;
                try { index = props.GetIPv4Properties()?.Index; } catch { /* adapter without IPv4 */ }

                list.Add(new AdapterInfo(nic, uni.Address, uni.IPv4Mask, gw.Address, index));
            }
            catch (NetworkInformationException)
            {
                // Adapter disappeared or is not ready; skip it.
            }
        }

        return list
            .OrderBy(a => a.Index ?? int.MaxValue)
            .ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static AdapterInfo FindAdapter(string? name)
    {
        var adapters = ListAdapters();

        if (string.IsNullOrWhiteSpace(name))
        {
            return adapters.FirstOrDefault()
                   ?? throw new Exception("no active IPv4 adapter with a default gateway found");
        }

        foreach (var a in adapters)
        {
            if (a.Nic.Name.Contains(name, StringComparison.OrdinalIgnoreCase) ||
                a.Nic.Description.Contains(name, StringComparison.OrdinalIgnoreCase))
            {
                return a;
            }
        }

        throw new Exception($"no active IPv4 adapter matching '{name}' found");
    }

    public static bool IsElevated()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Per-interface IPv4 forwarding, effective immediately.</summary>
    public static void SetForwarding(int ifIndex, bool enabled)
    {
        string arg = $"interface ipv4 set interface {ifIndex} forwarding={(enabled ? "enabled" : "disabled")}";
        var psi = new ProcessStartInfo("netsh", arg)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        using var p = Process.Start(psi) ?? throw new Exception("could not start netsh");
        string output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0) throw new Exception($"netsh {arg} failed: {output.Trim()}");
    }

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);

    private const uint EsContinuous = 0x80000000;
    private const uint EsSystemRequired = 0x00000001;

    /// <summary>Keep the machine (and this app) awake while shaping is active.</summary>
    public static void KeepAwake(bool on) =>
        SetThreadExecutionState(on ? EsContinuous | EsSystemRequired : EsContinuous);
}
