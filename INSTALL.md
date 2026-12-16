# Install on Windows

## 1. Download and unzip

Download `HindawiNetCut-1.5.0-win-x64.zip` from the
[GitHub Releases page](https://github.com/Mustafa-Suleiman/Hindawi-NetCut/releases),
then extract it somewhere short, for example `C:\tools\HindawiNetCut`. Keep the
folder intact: the exes need the DLLs that sit next to them.

## 2. Install Npcap

Download it from <https://npcap.com/#download> and run the installer.

- Tick **"Install Npcap in WinPcap API-compatible Mode"**.
- Reboot if the installer asks.

Npcap sends and receives the ARP frames. WinDivert, which shapes the traffic, is
already bundled as `WinDivert.dll` and `WinDivert64.sys`.

## 3. Open the desktop app

Double-click `HindawiNetCut.exe`. The app requests administrator rights by
itself, so Windows shows the normal UAC prompt: click **Yes**. You do not need
to right-click the file.

If the app is ever started without elevation (for example from a restricted
shortcut), it opens in a read-only state with a **Restart as administrator**
link in the header.

1. Choose your network adapter (Ethernet or Wi-Fi).
2. Click **Scan LAN** and wait a few seconds. The gateway and this PC are hidden,
   so only the other devices on the LAN are listed.
3. Optional: let the app identify devices.
   - Names and types fill in automatically from MAC vendor, UPnP, mDNS,
     DNS/NetBIOS and web interfaces.
   - For phones with a private MAC or devices still marked **Unknown**, click
     **Identify types**. The app watches the selected devices (or all listed
     devices if none are ticked) for 30 seconds through this PC without limiting
     them. Open a website, app or video on the device so its `User-Agent`,
     TLS hostname or web page can be seen.
   - Double-click a name to give a device your own label. Custom names are saved
     by MAC address and are never overwritten automatically.
   - Hover over a **Type** cell to see where the guess came from.
4. Tick the devices you want to limit.
5. Set **Download** and **Upload** in Mbit/s per selected device.
6. Click **Start shaping**.

The live panel shows total throughput, queue depth, dropped packets, uptime and
a sparkline. Per-device rates appear in the device list.

The **Game ping** tab ranks PUBG or Steam regions by warm HTTPS round-trip time
with jitter. It is a proxy for in-game ping, not a capture of real game packets.

Click **Stop shaping** or close the window to restore ARP. **Setup help** in the
top-right corner opens this file.

## 4. Command line (optional)

Open Windows Terminal or PowerShell as Administrator:

```powershell
cd C:\tools\HindawiNetCut\dist
.\arpshaper.exe --list
```

Example output:

```
Hindawi NetCut 1.5.0
adapter : Ethernet  (Intel(R) Ethernet Connection I219-V)
address : 192.168.1.10/255.255.255.0  gateway 192.168.1.1
scanning LAN via ARP ...
found 6 hosts:
  192.168.1.1     a4:2b:8c:11:22:33  gateway
  192.168.1.10    3c:7c:3f:44:55:66  this PC
  192.168.1.23    f0:18:98:77:88:99
  ...
```

Limit one device:

```powershell
.\arpshaper.exe --targets 192.168.1.23 --down 2000 --up 500
```

- `--down` and `--up` are kbit/s per target.
- Leave `--targets` out to limit every host except this PC and the gateway.
- `--no-shape` redirects traffic without limiting it.
- `--iface "Ethernet"` picks an adapter by name substring.
- `--adapters` lists adapters without scanning.

Press Ctrl+C to stop; ARP is restored and IPv4 forwarding is turned back off.

## Troubleshooting

| Symptom | Fix |
| --- | --- |
| UAC prompt appears at launch | Normal on most PCs. Click **Yes**. |
| App opens read-only with **Restart as administrator** | Elevation was declined. Click the link and accept UAC. |
| `no capture device ... is Npcap installed?` | Install Npcap in WinPcap API-compatible mode and reboot. |
| `WinDivertOpen failed (win32 2)` | Keep `WinDivert.dll` and `WinDivert64.sys` next to the exe. |
| `WinDivertOpen failed (win32 5)` | Run the app as administrator. |
| Scan finds nothing | Check the adapter choice. Wi-Fi client isolation or IPv6-only networks can hide hosts. |
| A device still says **Unknown** | Click **Identify types**, then use a browser or app on that device for a few seconds. Some devices encrypt everything they send. |
| Devices lose internet after starting | Forwarding may be blocked. Try **Rate limit traffic** unchecked first, and check Windows Firewall. |
| Ping gets worse | On Wi-Fi, shaped traffic crosses the air twice. Use a wired PC where possible. |
| One device is unaffected | Another AP or band with client isolation, or router ARP-spoof protection. |
| Speed test is fast but the app shows little traffic | The phone may have switched to mobile data. Turn mobile data off and retry. |
| Traffic not limited after a crash or shutdown | Stale ARP entries age out in about 1 to 4 minutes. |

If forwarding does not take effect, confirm with
`netsh interface ipv4 show interface` or set `IPEnableRouter=1` under
`HKLM\SYSTEM\CurrentControlSet\Services\Tcpip\Parameters` and reboot.

## Start at logon without a UAC prompt (optional)

Create a Task Scheduler task with **Run with highest privileges** and an
*At logon* trigger, running `HindawiNetCut.exe` (or `arpshaper.exe` with your
arguments). Because the task already has highest privileges, launching it skips
the UAC prompt. Closing the window still restores ARP.

## What is in the folder

```
dist\
  HindawiNetCut.exe      desktop app
  arpshaper.exe          command-line app
  WinDivert.dll
  WinDivert64.sys
  README.md
  INSTALL.md
  THIRD-PARTY-NOTICES.txt
native\                  WinDivert files copied into build output
ui\                      WinForms desktop app source
tests\ArpShaper.Tests\   xUnit test suite (186 tests)
tests\FrameTest\         older ARP wire-format check
*.cs                     shared core source
```

Build and test from the repository root:

```powershell
dotnet build -c Release
dotnet test tests\ArpShaper.Tests\ArpShaper.Tests.csproj -c Release
```

WinDivert 2.2.2 is bundled under the LGPLv3; see `THIRD-PARTY-NOTICES.txt`.
