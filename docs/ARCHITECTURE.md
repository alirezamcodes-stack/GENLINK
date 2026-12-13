# Architecture and Trust Model (GENLINK v0.5.0)

## Home Hosting Mode (Default)

When a player creates a room in default Home Mode, `Genlink.Engine.exe` runs a private signaling & relay hub on Windows loopback. A separate local endpoint exposes only a capability-checked WebSocket to a [temporary Cloudflare Quick Tunnel](https://developers.cloudflare.com/tunnel/get-started/quick-tunnels/). The bundled [cloudflared 2026.12.0](https://github.com/cloudflare/cloudflared/releases/tag/2026.12.0) is verified against its pinned SHA-256 hash before launch and bound to the engine's Windows Job Object (`JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE`) so it terminates automatically when the engine exits. No Windows service is installed and no router port forwarding is required. Each room generates a fresh address and secret.

A `GL2-` invitation (with full backward compatibility for `WF2-` / `WF1-`) contains a 128-bit random invitation key, temporary tunnel label, and SHA-256 certificate pin for a single-use room certificate. A second **TLS 1.3** connection inside the public WebSocket verifies this pin before sending membership information or traffic. An outer access token derived from the invitation restricts access to the private room endpoint. Before displaying the invite, GENLINK completes a full external reachability handshake (retrying through Cloudflare DNS-over-HTTPS if local DNS has not yet propagated the new tunnel hostname, without modifying Windows DNS).

Cloudflare can observe connection metadata and the outer access token; the host can observe frames relayed between guests. Home sessions begin on the per-room binary relay inside pinned TLS and automatically upgrade to **Direct encrypted WebRTC P2P** when NAT traversal succeeds. Enabling **Relay only** disables direct attempts. Optional VPS mode (`server/`) provides separate WSS and TURN endpoints.

---

## Pre-Flight & Virtual Adapter Packet Path

1. **Installation & Adapter Ownership:** `GENLINK-Setup.exe` stages signed **TAP-Windows6 9.27.0** with Windows PnPUtil, cleans up any legacy `WARFYNX LAN` adapter/rules, and creates a dedicated root device named `GENLINK LAN` via signed `tapctl.exe`. Its exact GUID is stored in `C:\Program Files\GENLINK\adapter.id`. No existing third-party VPN adapter is hijacked, and no internet route, DNS change, or LAN bridge is configured.
2. **6-Stage Pre-Flight & Overlapped Windows TAP I/O:** Before starting Cloudflare or dialing a VPS, the WPF client cleans up leftover engine/tunnel processes and runs `Preflight()` against `GENLINK LAN` to detect missing devices or active `10.214.73.0/28` subnet overlaps in < 50 ms (ignoring disconnected adapters with deprecated leases). The engine opens the TAP device by GUID using direct overlapped Win32 `ReadFile` / `WriteFile` with independent `OVERLAPPED` events and `CancelIoEx` on close — preventing read/write lock contention.
3. **Scoped Game Subnet:** Slots 1–8 receive `10.214.73.1`–`10.214.73.8` via the TAP driver's internal DHCP responder (`.14` server, `.15` subnet broadcast). Windows `InterfaceMetric = 1`, broadcast/multicast routes (`255.255.255.255/32`, `224.0.0.0/4`) at `RouteMetric = 0`, `Private` network profile, and scoped Windows Firewall rules ensure reliable Zero Hour lobby discovery.
4. **Decoupled Mesh & Iran-ISP Resilience Engine:**
   - Each room member carries a persistent `Member.Instance` identifier, decoupling active WebRTC peer channels (`mesh`) from the signaling WebSocket (`sigSession`). Signaling reconnects smoothly (`1s → 8s` backoff, **180-second** room grace period) without tearing down or freezing active Direct matches.
   - ICE uses multiple STUN servers including port 443 (`stun.cloudflare.com:3478`, `stun.nextcloud.com:443`, `stun.l.google.com:19302`), filters virtual/VPN interfaces (`Hyper-V`, `WSL`, `VMware`, `VirtualBox`, `Radmin`, `Hamachi`, `ZeroTier`, `Tailscale`, `MiniLAN`), and completes gathering within 1.2 s after the first public candidate.
   - **Fast 2.5s Direct → Host Relay Failover & Auto-Recovery:** If Direct UDP stops arriving (`lastDirectRx`), traffic seamlessly shifts to Host Relay in ~2.1–2.5 s while shadow Direct probes (`id == 0`) run every 1 s. Once 2 consecutive Direct probes succeed, traffic automatically returns to `Direct`.
   - **Adaptive 2× Anti-Packet-Loss (`type 3` Frames):** Clean links (< 3% loss) incur 0% overhead. Under packet loss, critical game frames (ARP, lobby broadcasts at ≥ 3% loss, and small game frames ≤ 512 B at ≥ 5% loss) are transmitted with a `uint32` sequence number and a 12 ms delayed duplicate; receivers deduplicate via a 64-bit sliding window (`acceptSeq`).
   - **Priority Probes & Drop-Oldest Relay:** Control/probe packets take strict priority over relay game queues, and saturated relay queues drop the oldest queued frame to prevent bufferbloat.
5. **Filtered Layer-2 Game Policy:**
   - Receivers enforce per-peer slot, MAC, and virtual IP validation.
   - Permits ARP (virtual subnet only), Zero Hour `UDP 8086–8094` (including stateful ephemeral return flows), `ICMP` Echo between authenticated room members, and scoped IPv4 multicast (`224.0.0.0/4`).
   - Optional user-configured `ExtraPort` (and auto-detected `FirewallPortOverride` from `Options.ini`) permits stateful TCP/UDP flows for mods.
   - Drops IPv6, VLAN tags, IP options, fragments, and unrelated Windows LAN/SMB/sharing protocols. Maximum Ethernet frame size is 1514 bytes without FCS.

---

## Membership & Threat Model

- A 128-bit random invitation and optional password derive a room ID, admission proof, and signaling HMAC-SHA256 key; the hub never receives the raw invitation or password.
- WebRTC offers and answers bind both slot numbers, session nonces, adapter addresses, and SDP (including DTLS certificate fingerprints) with an HMAC.
- Anyone holding the shared invitation and password is inside the room trust boundary. Share invitations privately with trusted players only.
- Voluntary host exit closes the room; kicking a member removes their slot and locks new joins.
- Zero telemetry, zero analytics, and zero ads. Preferences are stored locally in `%LOCALAPPDATA%\GENLINK\settings.json` (auto-migrated from legacy `%LOCALAPPDATA%\WARFYNX LAN\`); passwords and invitations are never written to disk.

---

## Auto-Updater Security Model (`desktop/Updater.cs`)

1. Queries `https://api.github.com/repos/alirezamcodes-stack/GENLINK/releases/latest` over HTTPS and ignores drafts and prereleases.
2. Enforces a strict HTTPS host allowlist (`github.com`, `api.github.com`, `objects.githubusercontent.com`, `release-assets.githubusercontent.com`, `github-releases.githubusercontent.com`) both **before the request** and **after any HTTP redirects**.
3. Fetches `SHA256SUMS.txt` from the release assets (when published — required for all official GENLINK releases), computes an incremental **SHA-256** digest while streaming `GENLINK-Setup.exe` to `%LOCALAPPDATA%\GENLINK\updates\`, aborts and deletes partial files on any mismatch, and validates the Windows PE (`MZ`) header and minimum file size.
4. Refuses to run while Zero Hour is active, disconnects any active room cleanly, and launches the verified installer with `/SP- /SILENT /CLOSEAPPLICATIONS /NORESTART /RELAUNCH` (requesting standard Windows UAC elevation), which updates GENLINK in place and relaunches the desktop app as the original user.

---

## Third-Party Components

- **Pion WebRTC** & **coder/websocket** — pinned in `network/go.mod` & `network/go.sum`; license files bundled into `licenses/` during build.
- **TAP-Windows6 9.27.0** (Microsoft-signed) & **tapctl** from OpenVPN 2.7.10 — driver, utility, GPL/MIT notices, and upstream source tarballs included under `redist/`. No OpenVPN client is installed.
- **cloudflared 2026.12.0** — Apache 2.0 (`redist/cloudflare/LICENSE.txt`).
- **Vazirmatn** Persian font — SIL Open Font License 1.1 (`redist/licenses/Vazirmatn-OFL.txt`).
- **Microsoft .NET 8**, **Go**, and **Inno Setup 6.4.3** — notices included in `redist/licenses/`.
