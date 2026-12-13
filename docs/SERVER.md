# Optional Dedicated Linux VPS Setup

This guide is **completely optional**. By default, GENLINK runs its hub locally in **Home Mode** over a temporary Cloudflare Quick Tunnel — no VPS, domain, or server fees required.

Enable **Host on a dedicated server (VPS)** in GENLINK Settings only if you want a permanent self-hosted signaling & TURN server (Caddy + coturn + `genlink-hub`).

---

## Requirements

- A Linux VPS (e.g. Ubuntu 24.04 LTS, 1 vCPU / 1 GB RAM minimum; add swap when building Go inside Docker) with a **public IPv4 directly assigned to a network interface** and no other service occupying ports 80/443.
- Note for NAT-mapped cloud VMs (e.g. Azure / AWS): bind `coturn` `--listening-ip` and `--relay-ip` to the VM's private NIC address and supply `--external-ip=<PUBLIC_IP>/<PRIVATE_IP>`.
- A DNS **A record** (e.g. `lan.example.org`, DNS-only — no orange-cloud proxy, remove unused AAAA records) pointing at the VPS IPv4.

---

## Firewall Ports

Preserve your SSH rule before enabling a firewall. Open the following ports at both the VPS provider firewall and OS firewall (`ufw`):

- `80/tcp` & `443/tcp` — Caddy automatic HTTPS & WebSocket signaling
- `3478/tcp` & `3478/udp` — STUN / TURN
- `49160–49559/udp` — TURN relay allocations
- **Never expose `8093/tcp`** — `genlink-hub` binds strictly to `127.0.0.1:8093`.

```sh
sudo ufw allow 80/tcp
sudo ufw allow 443/tcp
sudo ufw allow 3478/tcp
sudo ufw allow 3478/udp
sudo ufw allow 49160:49559/udp
```

---

## Install & Deploy

Install Docker Engine + Compose plugin following [Docker's Ubuntu guide](https://docs.docker.com/engine/install/ubuntu/), then clone the repository (or upload `GENLINK.zip`) onto your VPS:

```sh
sudo -i
mkdir -p /opt/genlink
git clone https://github.com/alirezamcodes-stack/GENLINK.git /opt/genlink
cd /opt/genlink/server
sh configure.sh
docker compose up -d --build
docker compose ps
docker compose logs --tail=50
grep '^HOST_KEY=' .env
```

`configure.sh` prompts for your DNS name and public IPv4, verifies the local interface address, and writes random `HOST_KEY` and `TURN_SECRET` values into `.env` (`umask 077`). Keep `.env` private — only paste the value after `HOST_KEY=` into the host's GENLINK Create Room form. Never share `TURN_SECRET` with clients.

---

## Verification & Operations

1. From an external connection, verify HTTPS health:
   ```powershell
   curl.exe https://lan.example.org/health
   # Expected output: ok
   ```
2. In GENLINK Settings, enable **Host on a dedicated server (VPS)**, create a room using `lan.example.org` + `HOST_KEY`, join from another PC, and confirm live pings. Reconnect both ends with **Relay only** enabled to verify `coturn` UDP/TCP 3478 relay.
3. Useful commands:
   - View logs: `docker compose logs --tail=80 hub relay https`
   - Update: `git pull && docker compose pull && docker compose up -d --build`
   - Stop: `docker compose down` (retains Caddy TLS certificates and `.env`)
4. **Manual binary deployment:** Build or copy `out/server/genlink-hub` (`chmod +x genlink-hub`) and run it behind a TLS reverse proxy with `HOST_KEY`, `STUN_URLS`, `TURN_URLS`, and `TURN_SECRET` in its environment (listens on `127.0.0.1:8093`).
