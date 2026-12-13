#!/bin/sh
set -eu
cd "$(dirname "$0")"
if [ -e .env ]; then echo 'Existing .env preserved.'; exit 1; fi
printf 'DNS name (no scheme) > '
read -r domain
printf 'Public IPv4 bound directly on the VPS > '
read -r ip
case "$domain" in *[!a-zA-Z0-9.-]*|"") exit 2;; esac
case "$ip" in *[!0-9.]*|"") exit 2;; esac
ip -4 -o addr show | awk '{print $4}' | cut -d/ -f1 | grep -Fxq "$ip" || { echo "Address must be assigned to this server"; exit 2; }
umask 077
host=$(openssl rand -hex 24)
secret=$(openssl rand -hex 32)
printf 'DOMAIN=%s\nPUBLIC_IP=%s\nHOST_KEY=%s\nTURN_SECRET=%s\n' "$domain" "$ip" "$host" "$secret" > .env
echo 'Saved .env with private keys. Only the host needs HOST_KEY.'
docker compose config --quiet
