# Troubleshooting & Clean Removal

| Symptom | Checks & Fixes |
|---|---|
| Setup fails | Requires Windows 10 (1809+) or Windows 11 x64. Close any running `GENLINK.exe` or legacy `WARFYNX.exe` before installing. Verify the `GENLINK-Setup.exe` hash against `SHA256SUMS.txt`. |
| `overlaps WARFYNX LAN` or adapter conflict | GENLINK's 6-stage pre-flight automatically detects legacy `WARFYNX LAN` or adapter conflicts on `10.214.73.0/28` and displays a one-click **Auto-fix & retry** button. You can also reinstall `GENLINK-Setup.exe`, which automatically cleans up legacy `WARFYNX LAN` adapters and firewall rules. |
| No adapter or virtual IP | Check **Network Connections** for `GENLINK LAN` (it normally shows *Network cable unplugged* while idle). Keep IPv4 set to automatic DHCP; do not assign a gateway or bridge it. Ensure no other active VPN occupies `10.214.73.0/28`. |
| Cannot create a home room | Check the 6-stage pre-flight checklist to see the exact failing stage. Confirm internet access, accurate Windows clock, and outbound HTTPS + TCP `7844` to Cloudflare Quick Tunnels. If Cloudflare Quick Tunnels are blocked on your ISP, enable **Dedicated VPS** in Settings and use [SERVER.md](SERVER.md). |
| Cannot create a VPS room | Enter only the domain (with optional `:port`) and your server's `HOST_KEY`. Click **Diagnostics** to test `https://<domain>/health`. Verify DNS, UTC clock, Caddy TLS certificate, and WSS forwarding to `/v1`. |
| Cannot join room | Copy and paste the full `GL2-...` (or legacy `WF2-...`) invitation using the **Paste** button. Check password case/spacing. A room may be full (8 players max), expired, or locked after a kick. Disconnected players keep their seat for up to **180 seconds**. |
| Stuck on `Connecting…` | Wait a few seconds for ICE gathering (uses STUN on port `443` + `3478`). In Home Mode, GENLINK uses **Host relay** immediately and upgrades to **Direct** automatically; if UDP is blocked, enable **Relay only** in Settings on both ends. On VPS mode, check UDP/TCP `3478` and UDP `49160–49559`. |
| Lobby is empty in Zero Hour | 1. Confirm remote players show **Direct** or **Host relay** with live ping bars.<br>2. Close Zero Hour, click **Fix LAN visibility** on the dashboard (reapplies `InterfaceMetric 1`, broadcast route `0`, Private profile, and Firewall rules for `UDP 8086–8094`, `ICMP`, `generals.exe`, and `game.dat`).<br>3. Check `Options.ini` matches your virtual IP (`10.214.73.x`) or click **Repair Options & Network** in Settings.<br>4. Disable competing active VPNs (Radmin, Hamachi, ZeroTier, Tailscale, MiniLAN) while playing.<br>5. Test direct reachability with `ping 10.214.73.x` in PowerShell. |
| "Serial number already in use" in game | Open **Settings → Generate unique serial** to generate a unique 20-character LAN serial key in Registry (`ergc`) with automatic backup, then reconnect. |
| Disconnects when pressing `Alt+Tab` | Keep **Alt+Tab safe (`-win`)** enabled next to the **Launch Zero Hour** button. Classic Direct3D8 fullscreen pauses Zero Hour's network loop during Alt+Tab. If you use GenTool, press `Home` in-game to enable borderless fullscreen. |
| High loss or jitter | GENLINK automatically activates 2× anti-packet-loss redundancy when loss reaches 3–5%, and fails over from Direct to Host Relay in ~2.5 s if UDP stalls. Prefer wired Ethernet, pause background uploads, and compare Direct vs. Relay-only. |
| Mismatch or desync in match | Confirm all players run Zero Hour **1.04** with identical maps, mods, and GenTool versions. Compare the build fingerprint shown in Diagnostics. |
| Auto-Updater fails or cannot verify | Confirm access to `https://api.github.com` and `https://github.com`, close Zero Hour before clicking **Download & install**, and approve the Windows UAC prompt. If GitHub is throttled on your connection, click **Open on GitHub** to download `GENLINK-Setup.exe` manually. |

---

## Backups & Clean Removal

### `Options.ini` Backups
GENLINK only modifies `IPAddress` and `GameSpyIPAddress` in the active `Options.ini`:
- First original copy: `Options.ini.genlink.original` (falls back to legacy `.warfynx.original` if migrated)
- Previous copy before latest edit: `Options.ini.genlink.previous`
- Safety copy made before restore: `Options.ini.genlink.before-restore-*`

To restore your original file, close Zero Hour, disconnect from the room, and click **Settings → Restore original**.

### Clean Uninstall
1. Open **GENLINK → About → Uninstall** (or **Settings → Uninstall GENLINK**, or Windows **Settings → Apps → GENLINK → Uninstall**).
2. GENLINK will optionally offer to restore your original `Options.ini` before removing itself.
3. The uninstaller automatically closes running GENLINK processes, deletes the dedicated `GENLINK LAN` TAP adapter by its saved GUID, removes all GENLINK Windows Firewall rules, and deletes the installation folder.
4. Shared Windows driver store packages and your preferences folder (`%LOCALAPPDATA%\GENLINK\`) are preserved safely so other apps are unaffected; delete `%LOCALAPPDATA%\GENLINK\` manually if you also want to erase preferences and serial backups.

---

## Privacy

Copying an invitation places it on your Windows clipboard (clear clipboard history if shared). Redact invitations, server keys, local paths, and virtual IPs before posting diagnostic logs or screenshots publicly.
