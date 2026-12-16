using System.Net;
using System.Net.Sockets;

namespace ArpShaper;

internal sealed class Options
{
    public string? Adapter { get; private set; }
    public uint DownKbps { get; private set; } = 3000;
    public uint UpKbps { get; private set; } = 800;
    public List<IPAddress> Targets { get; } = new();
    public bool ListOnly { get; private set; }
    public bool ListAdapters { get; private set; }
    public bool NoShape { get; private set; }
    public bool Help { get; private set; }

    public const string Usage = """
        Hindawi NetCut - rate-limit other devices on your LAN without router access

        usage: arpshaper [options]

          --iface NAME     adapter to use (matches name or description substring)
          --targets a,b    limit only these IPv4 addresses (default: every host
                           found except this PC and the gateway)
          --down KBPS      download limit per target in kbit/s (default 3000)
          --up KBPS        upload limit per target in kbit/s (default 800)
          --list           scan and print hosts, then exit
          --adapters       list usable adapters and exit
          --no-shape       spoof only, forward with no rate limit
          -h, --help       this text

        Requires: Windows x64, administrator, Npcap (WinPcap API mode),
                  WinDivert.dll + WinDivert64.sys next to the exe.

        Desktop UI (Hindawi NetCut): run HindawiNetCut.exe
        """;

    public static Options Parse(string[] args)
    {
        var o = new Options();
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            switch (a)
            {
                case "-h" or "--help": o.Help = true; break;
                case "--list": o.ListOnly = true; break;
                case "--adapters": o.ListAdapters = true; break;
                case "--no-shape": o.NoShape = true; break;
                case "--iface": o.Adapter = Next(args, ref i, a); break;
                case "--down": o.DownKbps = Kbps(Next(args, ref i, a)); break;
                case "--up": o.UpKbps = Kbps(Next(args, ref i, a)); break;
                case "--targets":
                    foreach (string s in Next(args, ref i, a).Split(
                                 ',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        if (!IPAddress.TryParse(s, out var ip))
                            throw new ArgumentException($"bad target IP '{s}'");
                        if (ip.AddressFamily != AddressFamily.InterNetwork)
                            throw new ArgumentException($"target '{s}' is not an IPv4 address");
                        o.Targets.Add(ip);
                    }
                    break;
                default: throw new ArgumentException($"unknown option '{a}'");
            }
        }
        return o;
    }

    private static string Next(string[] args, ref int i, string name)
    {
        if (i + 1 >= args.Length) throw new ArgumentException($"{name} needs a value");
        return args[++i];
    }

    private static uint Kbps(string s) => uint.TryParse(s, out uint v) && v > 0
        ? v
        : throw new ArgumentException($"bad rate '{s}'");
}
