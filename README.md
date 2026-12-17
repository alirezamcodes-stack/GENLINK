<div align="center">

<img src="desktop/Assets/genlink-emblem.png" alt="GENLINK" width="96" />

# GENLINK

**Private Virtual LAN for *C&C Generals: Zero Hour (1.04)***

[![Download](https://img.shields.io/badge/Download-Latest-FF8A3D?style=for-the-badge)](https://alirezamcodes-stack.github.io/GENLINK/)
[![Release](https://img.shields.io/github/v/release/alirezamcodes-stack/GENLINK?color=1D273B&style=for-the-badge)](https://github.com/alirezamcodes-stack/GENLINK/releases/latest)
[![License](https://img.shields.io/github/license/alirezamcodes-stack/GENLINK?color=102A24&style=for-the-badge)](LICENSE)

[Download Website](https://alirezamcodes-stack.github.io/GENLINK/) · [راهنمای فارسی](docs/INSTALL-FA.md) · [Troubleshooting](docs/TROUBLESHOOTING.md) · [Changelog](docs/PATCHNOTES.md)

</div>

---

## Quick Start

1. Download and install **`GENLINK-Setup.exe`** from the [Download Page](https://alirezamcodes-stack.github.io/GENLINK/) (Windows 10/11 x64).
2. **Host:** Open GENLINK, click **Create room**, and share the `GL1-` code privately with friends.
3. **Friends:** Open **Join room**, paste the `GL1-` code, and wait for live pings.
4. Click **Launch Zero Hour** → **Multiplayer → Network**.

> **فارسی:** فایل `GENLINK-Setup.exe` را از [صفحه‌ی دانلود](https://alirezamcodes-stack.github.io/GENLINK/) نصب کنید؛ میزبان اتاق می‌سازد و کد `GL1-` را برای دوستان می‌فرستد، سپس روی **اجرای زیرو آور** بزنید. برای جزئیات بیشتر [راهنمای فارسی](docs/INSTALL-FA.md) را ببینید.

---

## Highlights

- **Zero Port Forwarding:** Permanent Frankfurt signaling & WSS relay hub with instant room creation and automatic upgrade to encrypted Direct WebRTC P2P (plus optional self-hosted VPS mode).
- **Built for Unstable Networks:** Adaptive 2× anti-packet-loss redundancy, ~2.5s Direct → Host relay failover, and zero-freeze 180s signaling recovery.
- **Zero Hour Ready:** Alt+Tab safe `-win` & `-quickstart`, one-click unique serial key (`ergc`), automatic `Options.ini` repair, and scoped Windows Firewall rules (`UDP 8086–8094` & `ICMP`).
- **Live Pre-Flight & Auto-Updater:** 6-stage connection check with 1-click adapter auto-fix, plus SHA-256 verified self-updates from GitHub Releases.
- **Clean Bilingual UI:** English & Persian (RTL) interface with 4 Zero Hour faction themes (`Ember`, `USA`, `China`, `GLA`) and in-room player crests.

---

## Build From Source

Requires Windows 10/11 x64, **.NET 8 SDK**, **Go 1.27+**, and **Inno Setup 6.4+**:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

Outputs `out/client/GENLINK.exe`, `out/server/genlink-hub`, `release/GENLINK-Setup.exe`, and `release/SHA256SUMS.txt`.

---

## Documentation

- [Persian Guide (راهنمای فارسی)](docs/INSTALL-FA.md)
- [Architecture & Security](docs/ARCHITECTURE.md)
- [Optional VPS Setup](docs/SERVER.md)
- [Troubleshooting & Removal](docs/TROUBLESHOOTING.md)
- [Test Record](docs/TESTS.md)

---

## License

Released under the [MIT License](LICENSE). Independent community project — not affiliated with Electronic Arts Inc. Third-party open-source notices live under `redist/licenses/`.
