using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace ArpShaper;

internal static class Program
{
    private static readonly ManualResetEventSlim StopSignal = new(false);
    private static readonly ConsoleCtrlHandlerRoutine ConsoleHandler = OnConsoleCtrl;
    private static ShapingSession? Session;

    private static int Main(string[] args)
    {
        Options opt;
        try
        {
            opt = Options.Parse(args);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"error: {ex.Message}");
            Console.Error.WriteLine(Options.Usage);
            return 2;
        }

        if (opt.Help)
        {
            Console.WriteLine(Options.Usage);
            return 0;
        }

        try
        {
            if (opt.ListAdapters)
            {
                PrintAdapters();
                return 0;
            }
            return Run(opt);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"fatal: {ex.Message}");
            return 1;
        }
        finally
        {
            Session?.Dispose();
            Session = null;
        }
    }

    private static int Run(Options opt)
    {
        if (!Networks.IsElevated())
        {
            Console.Error.WriteLine("error: administrator rights are required to scan and shape.");
            Console.Error.WriteLine(
                "Open an elevated terminal, or use HindawiNetCut.exe and click 'Restart as administrator'.");
            return 1;
        }

        var adapter = Networks.FindAdapter(opt.Adapter);

        Console.WriteLine($"Hindawi NetCut {typeof(Program).Assembly.GetName().Version?.ToString(3) ?? ""}".TrimEnd());
        Console.WriteLine($"adapter : {adapter.Nic.Name}  ({adapter.Nic.Description})");
        Console.WriteLine($"address : {adapter.LocalIp}/{adapter.Mask}  gateway {adapter.Gateway}");

        IReadOnlyDictionary<uint, Host> hosts;
        Console.WriteLine("scanning LAN via ARP ...");
        using (var lan = Lan.OpenFor(adapter))
        {
            hosts = lan.Scan(TimeSpan.FromSeconds(2.5));
        }

        uint selfKey = Lan.Key(adapter.LocalIp);
        uint gatewayKey = Lan.Key(adapter.Gateway);

        Console.WriteLine($"found {hosts.Count} hosts:");
        foreach (var kv in hosts.OrderBy(k => k.Key))
        {
            string note = kv.Key == gatewayKey ? "gateway" : kv.Key == selfKey ? "this PC" : "";
            Console.WriteLine($"  {kv.Value.Ip,-15} {kv.Value.Mac,-18} {note}");
        }

        if (!hosts.TryGetValue(gatewayKey, out var gatewayHost))
        {
            Console.Error.WriteLine($"gateway {adapter.Gateway} did not answer ARP");
            return 1;
        }

        IReadOnlyList<Host> targets;
        try
        {
            targets = TargetSelector.Select(hosts, opt.Targets, adapter.LocalIp, adapter.Gateway);
        }
        catch (ArgumentException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }

        if (targets.Count == 0)
        {
            Console.Error.WriteLine("no targets found; pass --targets manually");
            return 1;
        }

        Console.WriteLine($"targets : {string.Join(", ", targets.Select(t => t.Ip))}");
        Console.WriteLine(opt.NoShape
            ? "limit   : shaping disabled (spoof only)"
            : $"limit   : {opt.DownKbps} kbit/s down, {opt.UpKbps} kbit/s up per target");

        if (opt.ListOnly) return 0;

        using var session = new ShapingSession(
            adapter, gatewayHost, targets, opt.DownKbps, opt.UpKbps, opt.NoShape, Console.WriteLine);
        Session = session;
        RegisterCleanup();

        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            StopSignal.Set();
        };

        session.Start();
        Console.WriteLine("running - Ctrl+C to stop and restore ARP");

        StatusLoop(session, targets);

        session.Stop();
        Session = null;
        return 0;
    }

    private static void StatusLoop(ShapingSession session, IReadOnlyList<Host> targets)
    {
        while (!StopSignal.Wait(TimeSpan.FromSeconds(2)))
        {
            string stamp = DateTime.Now.ToString("HH:mm:ss");
            var status = session.ReadStatus();

            var line = new StringBuilder();
            line.Append($"[{stamp}] {status.TotalMbps,6:0.00} Mbit/s ");

            foreach (var t in targets)
            {
                status.Targets.TryGetValue(Lan.Key(t.Ip), out var rate);
                double down = rate?.DownMbps ?? 0;
                double up = rate?.UpMbps ?? 0;
                line.Append($"| {t.Ip.ToString().Split('.')[3],3}: {down,5:0.00}↓ {up,5:0.00}↑ ");
            }

            line.Append(status.Shaping
                ? $"| q={status.QueueDepth} d={status.Dropped} seen={status.Matched} err={status.SendErrors}"
                : "| spoof-only");

            if (status.RedirectsBlocked > 0)
                line.Append($" redir={status.RedirectsBlocked}");

            Console.WriteLine(line.ToString());
        }

        Console.WriteLine("stopping ...");
    }

    private static void PrintAdapters()
    {
        var adapters = Networks.ListAdapters();
        if (adapters.Count == 0)
        {
            Console.Error.WriteLine("no active IPv4 adapters with a default gateway found");
            return;
        }

        Console.WriteLine("usable IPv4 adapters:");
        foreach (var a in adapters)
        {
            Console.WriteLine(
                $"  [{a.Index?.ToString() ?? "-"}] {a.Name,-20} {a.LocalIp}/{a.Mask}  gateway {a.Gateway}");
            Console.WriteLine($"      {a.Nic.Description}");
        }
    }

    private static void RegisterCleanup()
    {
        try { SetConsoleCtrlHandler(ConsoleHandler, true); } catch { /* best effort */ }
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try { Session?.Stop(); } catch { /* best effort */ }
        };
    }

    /// <summary>
    /// Restores ARP when the console window is closed, or the user logs off/shuts
    /// down. Ctrl+C is handled by CancelKeyPress instead.
    /// </summary>
    private static bool OnConsoleCtrl(uint ctrlType)
    {
        if (ctrlType is 2 or 5 or 6) // CLOSE_EVENT, LOGOFF_EVENT, SHUTDOWN_EVENT
        {
            try { Session?.Stop(); } catch { /* best effort */ }
            return true;
        }
        return false;
    }

    private delegate bool ConsoleCtrlHandlerRoutine(uint ctrlType);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetConsoleCtrlHandler(ConsoleCtrlHandlerRoutine handler, bool add);
}
