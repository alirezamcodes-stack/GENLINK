# Test Record & Verification Checklist (GENLINK v0.5.0)

## Verified Automated & Live Coverage (Windows 10/11 x64)

| Area | Verification & Results |
|---|---|
| **Build & Packaging** | Go `1.27.5`, .NET `8.0` self-contained WPF Release build (`GENLINK.exe`), `Genlink.Engine.exe`, Linux `amd64` `genlink-hub` cross-build, Inno Setup `6.4.3` dark-themed `GENLINK-Setup.exe` + `SHA256SUMS.txt`. Microsoft hardware signatures verified on `tap0901.sys`, `tap0901.cat`, and `tapctl.exe`. |
| **Auto-Updater (`desktop/Updater.cs`)** | Unit tests verify semantic version parsing (`v0.5.0`, `1.2.3-rc1`, malformed tags), version comparison (`IsNewer`), strict HTTPS GitHub host allowlist (`IsTrustedDownloadUrl`), and `SHA256SUMS.txt` parsing (`ParseSha256Sums`). Live GitHub Releases API check verified against `alirezamcodes-stack/GENLINK`. |
| **Iran-ISP Resilience (`TestIranNetworkBaseline`)** | Stress suite at 25 pkt/s Zero Hour `UDP 8088`:<br>• 185 ms + 10% one-way loss: **`98.4%`** delivery (up from `92.8%`)<br>• 195 ms + 15% one-way loss: **`99.2%`** delivery (up from `86.4%`)<br>• Mid-match signaling WS drop (185 ms): **`97.6%`** delivery, max gap **`0.133 s`** (zero freeze, down from `4.52 s`)<br>• 100% Direct UDP blackhole failover: **`2.07 s`** to Host relay (5.2× faster, down from `10.83 s`)<br>• Automatic Direct recovery when UDP returns: **`1.61 s`** |
| **Live Cloudflare Quick Tunnel (`TestHomeLive`)** | Opens a real Cloudflare Quick Tunnel from `Genlink.Engine.exe` with the installed `GENLINK LAN` TAP adapter; second client authenticates through the public tunnel + pinned inner TLS 1.3, receives live relay pings and real Windows `UDP 8086` broadcast frames. |
| **Live Windows TAP (`TestWindowsTAP`)** | Tests overlapped concurrent `ReadFile` + `WriteFile` (deadlock-free), DHCP leases `10.214.73.1` / `.2`, ARP request/reply, `UDP 8086` limited broadcast, unicast, and clean teardown on the real `GENLINK LAN` adapter. |
| **Rooms, Mesh & NAT/TURN** | Automated Go suite validates 2–8 player full mesh (28 WebRTC pairs, 56 unicast directions, broadcast fan-out), password enforcement, 9th-player rejection, kick + room lock, multi-room isolation, host leave, reconnect grace, endpoint-independent Direct vs. symmetric NAT Relay selection, and UDP/TCP TURN loopback. |
| **Packet Filtering** | Verifies Zero Hour `UDP 8086–8094`, stateful ephemeral return flows, authenticated `ICMP` Echo, scoped `224.0.0.0/4` multicast, `ExtraPort` / `FirewallPortOverride`, and rejection of spoofed MAC/IP, fragments, and unauthorized ports. |
| **Zero Hour `Options.ini` & Serial** | `Checks` validates game/INI detection, byte-exact backup/edit/restore across Latin-1, UTF-8 BOM, and UTF-16LE fixtures, `FirewallPortOverride` parsing, and `Network.ini` cache cleanup. |
| **UI & Installer Audit (`UiCheck`)** | Headless offscreen WPF visual audit verified across English & Persian (RTL) dashboards, active 4-player squad view, 6-stage live pre-flight checklist, error + 1-click Auto-fix screen, Settings, About, and Auto-Updater modal with progress bar. Live Inno Setup visual audit verified across Welcome, Installing, and Finish dark-themed pages. |

---

## Repeatable Verification Commands

### 1. Standard Build + All Unit & Integration Tests
```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

### 2. Iran-ISP Stress Suite (185–195 ms, 10–15% Loss, Blip & UDP Failover)
```powershell
Push-Location network
$env:WARFYNX_IRAN_STRESS = '1'
go test -count=1 -v -run TestIranNetworkBaseline .
Remove-Item Env:WARFYNX_IRAN_STRESS
Pop-Location
```

### 3. Live Windows TAP + Live Cloudflare Quick Tunnel Test
Close GENLINK first, then run from the repository root:
```powershell
New-Item -ItemType Directory -Force out\tap-check | Out-Null
Copy-Item 'C:\Program Files\GENLINK\adapter.id' out\tap-check\
Copy-Item -Recurse -Force 'C:\Program Files\GENLINK\components' out\tap-check\
Push-Location network
go test -c ./cmd/engine -o ../out/tap-check/engine.test.exe
Pop-Location
$env:WARFYNX_TAP_TEST = '1'
$env:WARFYNX_LIVE_HOME = '1'
.\out\tap-check\engine.test.exe '-test.v' '-test.count=1' '-test.timeout=150s'
Remove-Item Env:WARFYNX_TAP_TEST, Env:WARFYNX_LIVE_HOME
Remove-Item -Recurse -Force out\tap-check
```

### 4. Headless UI Render Check
```powershell
dotnet run --project ui-check\UiCheck.csproj
```
