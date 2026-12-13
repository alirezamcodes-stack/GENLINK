<div align="center">

<img src="desktop/Assets/genlink-emblem.png" alt="GENLINK Logo" width="128" />

# GENLINK

**Private Virtual LAN for *Command & Conquer: Generals – Zero Hour 1.04***  
*Engineered for high-latency & unstable networks · Zero port forwarding · Auto-updating*

[![Website](https://img.shields.io/badge/Download%20Page-Live-FF8A3D?style=for-the-badge)](https://alirezamcodes-stack.github.io/GENLINK/)
[![Latest Release](https://img.shields.io/github/v/release/alirezamcodes-stack/GENLINK?color=1D273B&label=Release&style=for-the-badge)](https://github.com/alirezamcodes-stack/GENLINK/releases/latest)
[![Platform](https://img.shields.io/badge/Windows-10%20%2F%2011%20x64-1D273B?style=for-the-badge&logo=windows)](https://alirezamcodes-stack.github.io/GENLINK/)
[![License](https://img.shields.io/github/license/alirezamcodes-stack/GENLINK?color=102A24&style=for-the-badge)](LICENSE)

[Download Website](https://alirezamcodes-stack.github.io/GENLINK/) · [Latest Release](https://github.com/alirezamcodes-stack/GENLINK/releases/latest) · [راهنمای کامل فارسی (Persian Guide)](docs/INSTALL-FA.md) · [Patch Notes](docs/PATCHNOTES.md) · [Architecture](docs/ARCHITECTURE.md) · [Troubleshooting](docs/TROUBLESHOOTING.md)

</div>

---

## Overview

**GENLINK** is a dedicated Windows x64 virtual LAN launcher built specifically for *Command & Conquer: Generals – Zero Hour (1.04)*. Unlike general-purpose VPNs that hijack your routing table or stall on packet loss, GENLINK creates a strictly scoped Layer-2 game subnet (`10.214.73.0/28`, slots 1–8) with **zero internet rerouting**, automatic **Cloudflare Quick Tunnel** room hosting, and automatic upgrade to **encrypted Direct WebRTC P2P**.

> **فارسی:** نرم‌افزار متن‌باز **GENLINK** یک شبکه‌ی محلی مجازی (LAN) اختصاصی برای بازی *Generals: Zero Hour 1.04* است که بدون نیاز به خرید سرور، باز کردن پورت یا VPNهای سنگین، با سیستم ضدپکت‌لاس برای اینترنت ناپایدار ایران، ضدقطعی `Alt+Tab`، چک‌لیست زنده‌ی ۶مرحله‌ای، تم‌های ۴ جناح و **آپدیت خودکار از گیت‌هاب** کار می‌کند. برای راهنمای گام‌به‌گام فارسی به [INSTALL-FA.md](docs/INSTALL-FA.md) مراجعه کنید.

---

## Key Features

### Network & Iran-ISP Resilience Engine
- **Zero-Config Home Hosting:** One click creates a private room over a temporary Cloudflare Quick Tunnel pinned with an inner TLS 1.3 room certificate (`GL2-` invitations, backward compatible with `WF2-`). Optional self-hosted VPS mode (`Caddy + coturn + genlink-hub`) is also included.
- **Direct WebRTC P2P + 2.5s Seamless Failover:** Automatically upgrades peers to direct encrypted DTLS/SCTP WebRTC (with port-443 STUN fallback and virtual NIC filtering). If UDP is throttled or drops mid-match, traffic fails over to **Host Relay in ~2.1–2.5 seconds** and automatically recovers back to **Direct** via shadow probes once UDP returns.
- **Zero-Freeze Signaling Recovery:** Peer-to-peer data channels are completely decoupled from the signaling WebSocket (`Member.Instance` + 180-second grace window). A brief signaling blip or tunnel reset never freezes an active Direct match.
- **Adaptive 2× Anti-Packet-Loss Redundancy:** On clean links (< 3% loss) adds **0% overhead**. Under packet loss, critical game traffic (ARP, lobby broadcasts, and small game frames ≤ 512 B) automatically uses `type 3` sequence-numbered 2× delayed duplication with 64-bit receiver deduplication — cutting effective game packet drop by up to **94%** at 195 ms / 15% loss.
- **Priority Probes & Drop-Oldest Queueing:** Eliminates relay bufferbloat so game state stays fresh and RTT telemetry stays accurate.

### Zero Hour LAN Toolkit
- **6-Stage Live Pre-Flight Checklist:** Before opening a tunnel, GENLINK automatically cleans stale processes, validates the `GENLINK LAN` adapter & IP subnet, checks internet/Cloudflare reachability, and offers **1-click Auto-Fix** if a legacy adapter or route conflicts.
- **Guaranteed Lobby Visibility:** Allows full Zero Hour `UDP 8086–8094`, `ICMP`, `FirewallPortOverride`, and scoped `224.0.0.0/4` multicast; automatically configures `InterfaceMetric 1`, `255.255.255.255/32` broadcast route `0`, `Private` network profile, and scoped Windows Firewall rules.
- **Alt+Tab Safe Mode (`-win`):** Enabled by default next to the Launch button so Alt+Tabbing does not freeze Direct3D8 and drop LAN matches (compatible with GenTool borderless fullscreen via `Home`).
- **One-Click Duplicate Serial Fix (`ergc`):** Compares anonymized 8-character serial hashes across room players and generates a unique 20-character LAN serial key in Registry (with automatic backup).
- **Safe `Options.ini` & `Network.ini` Manager:** Backs up your original `Options.ini` before writing `IPAddress`/`GameSpyIPAddress`, auto-creates missing/broken INIs, clears corrupt `Network.ini` cache, and restores your original file cleanly on demand.

### Built-In Auto-Updater & Tactical UI
- **Self-Updating from GitHub Releases:** Checks [GitHub Releases](https://github.com/alirezamcodes-stack/GENLINK/releases/latest) automatically on startup (or manually in **About → Check updates**), displays release notes and live MB/% progress, enforces **HTTPS on trusted GitHub hosts** + **SHA-256 verification against `SHA256SUMS.txt`**, and silently upgrades + relaunches GENLINK.
- **Bilingual English & Persian (RTL) Tactical UI:** Frameless dark WPF dashboard with bundled **Vazirmatn** Persian font, 4-bar live signal strength meters, custom dark-themed Inno Setup installer & uninstaller, and clean one-click uninstall.

---

## Quick Start

1. **Download & Install:** Download `GENLINK-Setup.exe` from the [Latest Release](https://github.com/alirezamcodes-stack/GENLINK/releases/latest) and run it (Administrator approval is requested only during installation to set up the Microsoft-signed `GENLINK LAN` TAP adapter and firewall rules).
2. **Host Creates a Room:** Open **GENLINK** (runs as a normal user), enter your callsign, optionally set a password, and click **Create room**. Wait for the 6-stage checklist to complete, then click **Copy invitation** and send the `GL2-` code privately to friends.
3. **Friends Join:** Friends open **GENLINK**, choose **Join room**, paste the `GL2-` invitation, enter the password (if any), and click **Join room**.
4. **Play Zero Hour:** Confirm every player row shows **Direct** or **Host relay** with live ping bars, then click **Launch Zero Hour** → **Multiplayer → Network**.

---

## Repository Structure

```text
GENLINK/
├── desktop/        # WPF (.NET 8) tactical desktop client, Auto-Updater & Zero Hour tools
├── network/        # Go 1.27 virtual L2 mesh engine (Genlink.Engine.exe) & VPS hub (genlink-hub)
├── packaging/      # Dark-themed Inno Setup 6.4.3 installer script (Setup.iss) & DPI wizard assets
├── server/         # Optional self-hosted Linux VPS stack (Docker Compose + Caddy + coturn)
├── checks/         # C# automated unit checks (Options.ini, FirewallPortOverride, Updater)
├── ui-check/       # Headless offscreen WPF screenshot verification (EN + FA + modals)
├── redist/         # Signed TAP-Windows6 9.27.0 driver, tapctl, cloudflared, upstream sources & licenses
├── docs/           # Architecture, Persian guide, VPS deployment, troubleshooting, tests & patch notes
├── build.ps1       # Full build, test, cross-compile, installer & SHA256SUMS.txt pipeline
└── package.ps1     # Release archive bundler & SHA-256 verifier
```

---

## Build From Source (Windows x64)

### Prerequisites
- Windows 10 (1809+) or Windows 11 x64
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (`8.0.x`)
- [Go](https://go.dev/dl/) (`1.27.x` or compatible)
- [Inno Setup 6.4.3+](https://jrsoftware.org/isinfo.php) (`ISCC.exe`)

### Build & Verify

```powershell
# Full build: runs C# checks, Go tests + go vet, publishes GENLINK.exe,
# builds Genlink.Engine.exe & Linux genlink-hub, compiles release/GENLINK-Setup.exe
# and generates release/SHA256SUMS.txt
powershell -ExecutionPolicy Bypass -File .\build.ps1

# If Inno Setup is installed in a custom path:
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Compiler "D:\Tools\Inno Setup 6\ISCC.exe"

# Optional headless UI rendering check (EN + FA):
dotnet run --project ui-check\UiCheck.csproj
```

### Publishing a New Release (Triggers Auto-Updater for All Users)

1. Bump the version in `desktop/Warfynx.csproj`, `packaging/Setup.iss`, `packaging/before.txt`, and `docs/PATCHNOTES.md`.
2. Run `.\build.ps1` to produce `release/GENLINK-Setup.exe` and `release/SHA256SUMS.txt`.
3. Commit, push to `main`, and publish a GitHub Release with both artifacts attached:

```powershell
gh release create v0.5.1 release\GENLINK-Setup.exe release\SHA256SUMS.txt --title "GENLINK v0.5.1" --notes "Release summary..."
```

All installed GENLINK clients automatically detect the new release, verify `SHA256SUMS.txt`, and offer one-click self-update.

---

## Documentation

- [راهنمای کامل نصب و استفاده به زبان فارسی (INSTALL-FA.md)](docs/INSTALL-FA.md)
- [Architecture, Security Boundaries & Trust Model (ARCHITECTURE.md)](docs/ARCHITECTURE.md)
- [Optional Dedicated Linux VPS Setup (SERVER.md)](docs/SERVER.md)
- [Troubleshooting & Clean Uninstall (TROUBLESHOOTING.md)](docs/TROUBLESHOOTING.md)
- [Test Record & Verification Commands (TESTS.md)](docs/TESTS.md)
- [Full Changelog & Patch Notes (PATCHNOTES.md)](docs/PATCHNOTES.md)

---

## License & Disclaimer

**GENLINK** is open-source software distributed under the [MIT License](LICENSE) — maintained at [github.com/alirezamcodes-stack/GENLINK](https://github.com/alirezamcodes-stack/GENLINK).  
GENLINK is an independent community project and is not affiliated with Electronic Arts Inc. No game binaries or copyrighted game assets are distributed. Bundled third-party components (TAP-Windows6, tapctl, cloudflared, Pion WebRTC, Vazirmatn font, .NET 8, Go) retain their respective licenses under `redist/licenses/`.
