#!/usr/bin/env bash
set -euo pipefail

if [[ $EUID -ne 0 ]]; then printf '%b\n' 'Bu beti\304\237i sudo ile \303\247al\304\261\305\237t\304\261r\304\261n.' >&2; exit 1; fi
if [[ $# -ne 1 || ! $1 =~ ^[a-z0-9_-]{1,32}$ ]]; then echo "Kullanım: sudo $0 <ad> (1-32 harf/rakam/_/-)" >&2; exit 2; fi
NAME=$1
CONF=/etc/wireguard/wg-bdo.conf
CLIENT_DIR=/etc/wireguard/bdo-clients
[[ -f $CONF ]] || { echo "Once setup.sh calistirilmali." >&2; exit 1; }
install -d -m 0700 "$CLIENT_DIR"
if grep -Fxq "# $NAME" "$CONF" || [[ -e "$CLIENT_DIR/$NAME.conf" ]] || [[ -e "/etc/wireguard/bdo-disabled/$NAME.peer" ]]; then echo "Bu ad zaten kullanılıyor." >&2; exit 1; fi

# Choose the first free host address from the client range, excluding server .1.
USED=$({ grep -hEo 'AllowedIPs[[:space:]]*=[[:space:]]*10\.66\.66\.[0-9]+/32' "$CONF"; grep -hEo 'AllowedIPs[[:space:]]*=[[:space:]]*10\.66\.66\.[0-9]+/32' /etc/wireguard/bdo-disabled/*.peer 2>/dev/null || true; } | grep -Eo '[0-9]+/32$' | cut -d/ -f1 || true)
HOST=
for candidate in $(seq 2 254); do
  if ! grep -qx "$candidate" <<< "$USED"; then HOST=$candidate; break; fi
done
[[ -n $HOST ]] || { echo "Boş istemci IP adresi kalmadı." >&2; exit 1; }

umask 077
PRIVATE=$(wg genkey)
PUBLIC=$(printf '%s' "$PRIVATE" | wg pubkey)
PSK=$(wg genpsk)
SERVER_ENDPOINT="${SERVER_ENDPOINT:-$(curl -4 -fsS https://ifconfig.me):51820}"
SERVER_PUBLIC=$(wg show wg-bdo public-key)
CLIENT_TMP=$(mktemp)
PEER_TMP=$(mktemp)
trap 'rm -f "$CLIENT_TMP" "$PEER_TMP"' EXIT
cat > "$CLIENT_TMP" <<EOF
[Interface]
PrivateKey = $PRIVATE
Address = 10.66.66.$HOST/32
MTU = 1380
Table = off

[Peer]
PublicKey = $SERVER_PUBLIC
PresharedKey = $PSK
Endpoint = $SERVER_ENDPOINT
AllowedIPs = 0.0.0.0/0
PersistentKeepalive = 25
EOF
cat > "$PEER_TMP" <<EOF
# $NAME
[Peer]
PublicKey = $PUBLIC
PresharedKey = $PSK
AllowedIPs = 10.66.66.$HOST/32
EOF
cat "$PEER_TMP" >> "$CONF"
chmod 600 "$CONF"
if ! wg-quick strip wg-bdo | wg syncconf wg-bdo /dev/stdin; then
  sed -i "\\|^# $NAME$|,\\|^AllowedIPs = 10.66.66.$HOST/32$|d" "$CONF"
  echo "Eş canlı yapılandırmaya uygulanamadı; sunucu yapılandırması geri alındı." >&2
  exit 1
fi
install -m 0600 "$CLIENT_TMP" "$CLIENT_DIR/$NAME.conf"
cat "$CLIENT_DIR/$NAME.conf"
