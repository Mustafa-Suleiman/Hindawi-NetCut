# Hindawi NetCut

Shape the internet speed of other devices on your home LAN, right from your
Windows PC. No router login, no app on the phone. Hindawi NetCut also names and
types the devices on your network and ranks game-server ping by region.

## Download

Grab the ready-to-run Windows build from the
[Releases page](https://github.com/Mustafa-Suleiman/Hindawi-NetCut/releases):
download `HindawiNetCut-1.5.0-win-x64.zip`, extract it and keep its files
together.

```
target  ->  your PC (shaped)  ->  router  ->  internet
```

## How it works

The app tells each selected device that the gateway is at this PC's MAC address,
and tells the gateway that the device is at this PC. Traffic from those devices
then passes through this PC, where it is paced to the limit you choose and sent
on its way. Windows ICMP redirects are suppressed during shaping so a device
cannot learn a shortcut around the limiter.

## What you get

- **Desktop app (`HindawiNetCut.exe`)** — scan, identify, tick devices, set
  download/upload limits and test game ping.
- **Command line (`arpshaper.exe`)** — the same shaping engine for scripts and
  headless use.

Both share the same core, so shaping behaves the same way.

## Quick start

1. **Install Npcap once.** Download it from <https://npcap.com/#download> and
   tick **"Install Npcap in WinPcap API-compatible Mode"**. Hindawi NetCut needs
   Npcap to send and receive ARP frames; it is not bundled. WinDivert, which
   shapes the traffic, is included in the release zip.
2. Double-click `HindawiNetCut.exe`. It asks Windows for administrator rights
   by default; click **Yes** in the UAC prompt. (No right-click needed.)
3. Pick your network adapter and click **Scan LAN**.
4. Tick the devices you want to limit.
5. Set **Download** and **Upload** in Mbit/s per device and click
   **Start shaping**.
6. Click **Stop shaping** or close the window. The real ARP mappings are
   restored and internet is normal again.

The gateway and this PC never appear in the list, so you cannot limit them by
mistake.

### Device names and types

Each row shows a pastel icon and a **Type** guess: phone, computer, tablet, TV,
console, printer, camera, speaker, router, NAS, streaming box and so on.

Names and types come from the best source available:

1. A custom name you set (double-click a name to edit it)
2. UPnP / SSDP device descriptions
3. mDNS / Bonjour services (Chromecast, AirPlay, printers, smart home, TVs)
4. DNS, NetBIOS and web-interface fingerprints (routers, NAS, printers, cameras)
5. The MAC vendor (e.g. Roku, Sonos, Nintendo, Espressif, router makers)
6. Passively observed traffic: HTTP `User-Agent`, HTTP `Host` and TLS SNI

Custom names are saved by MAC address in
`%LOCALAPPDATA%\ArpShaper\device-names.json` and are never overwritten by
automatic discovery.

Phones with a random/private MAC hide their vendor, and many devices only reveal
themselves while traffic flows. Click **Identify types** in the device list:
Hindawi NetCut then watches the selected devices for 30 seconds through this PC
without applying any rate limit. Open a website, app or video on the device
during that window and its type fills in live. Hover over a Type cell to see
which source produced the guess.

### Game ping

Open the **Game ping** tab, pick **PUBG** or **Steam** and click **Run test**.
It measures warm HTTPS round trips to cloud regions near the game servers and
ranks them fastest first with jitter. This is a proxy for in-game ping, not a
packet-level game test, so use the ranking rather than the exact number.

## Requirements

- Windows 10 or 11, x64
- Administrator rights (requested automatically by the app)
- [Npcap](https://npcap.com/) 1.x installed with *"Install Npcap in WinPcap
  API-compatible Mode"*
- WinDivert 2.2 (`WinDivert.dll` and `WinDivert64.sys`), already included in
  the published `dist\` folder

## Command line

Run from an administrator terminal:

```powershell
.\arpshaper.exe --adapters                  # list adapters
.\arpshaper.exe --list                      # list devices on the LAN
.\arpshaper.exe --targets 192.168.1.23 --down 2000 --up 500
.\arpshaper.exe --no-shape                  # redirect without limiting
```

`--down` and `--up` are kbit/s per target. Leave `--targets` out to shape every
host except this PC and the gateway. Add `--iface "Ethernet"` to pick an adapter.
Ctrl+C restores ARP and turns forwarding back off.

## Good to know

- IPv4 only. IPv6 traffic ignores the redirect and stays unshaped.
- A wired PC gives the cleanest result. On Wi-Fi, shaped traffic crosses the air
  twice and can add airtime contention.
- **Stop**, Ctrl+C or closing the window restores ARP immediately. If the PC
  loses power or the lid closes while shaping, the router and devices age out
  the stale ARP entries in about 1 to 4 minutes.
- Wi-Fi client isolation and router ARP-spoofing protection can block the
  redirect. If forwarding does not work, see the troubleshooting table in
  [INSTALL.md](INSTALL.md).
- Only traffic that crosses the router is shaped. Two devices talking to each
  other on the same LAN are not affected.
- Device types are best-effort guesses, not a guarantee.

## Build and test

```powershell
dotnet build -c Release
dotnet test tests\ArpShaper.Tests\ArpShaper.Tests.csproj -c Release
```

The xUnit suite currently has 186 tests covering options, ARP, pacing, target
selection, name and type identification, mDNS parsing, game ping and more.

Publish both apps into `dist\` (framework-dependent, win-x64):

```powershell
dotnet publish -c Release -r win-x64 --self-contained false -o dist
dotnet publish ui\ArpShaper.UI.csproj -c Release -r win-x64 --self-contained false -o dist
```

`WinDivert.dll`, `WinDivert64.sys` and the docs are copied next to the exes.

## Project layout

| File | Role |
| --- | --- |
| `ShapingSession.cs` | Shared start/stop engine and live status for UI and CLI |
| `Shaper.cs` | WinDivert capture, per-target pacing and forwarding |
| `Spoofer.cs` | ARP poisoning with replies and requests, plus restore rounds |
| `RedirectBlocker.cs` | Suppresses Windows ICMP redirects while shaping |
| `Lan.cs` | Npcap ARP sweep and frame injection |
| `Networks.cs` | Adapter/gateway detection and IPv4 forwarding |
| `DeviceNames.cs` | DNS / NetBIOS / mDNS lookup and OUI vendor table |
| `DeviceDiscovery.cs` | UPnP / SSDP friendly-name discovery |
| `MdnsDiscovery.cs` | mDNS / Bonjour service discovery |
| `HttpDeviceProbe.cs` | Web-interface fingerprinting (HTTP and HTTPS) |
| `DeviceTypeGuesser.cs` | Type rules for vendor, UPnP, mDNS, web, names and traffic |
| `PassiveSniffer.cs` | Passive HTTP `User-Agent` / `Host` and TLS SNI capture |
| `GamePing.cs` | Game region presets and warm HTTPS latency test |
| `DeviceNameStore.cs` | Persistent per-MAC custom names |
| `ui\` | WinForms desktop app with pastel theme and device icons |
| `tests\ArpShaper.Tests\` | xUnit test suite |
| `tests\FrameTest\` | Standalone ARP wire-format check |

Third-party components bundled with the app (WinDivert, SharpPcap) are listed in
[THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
