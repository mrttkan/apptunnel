#!/usr/bin/env bash
# Adds a client. Usage: sudo ./add-peer.sh <name> (prints the client profile)
set -euo pipefail
HERE="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
# shellcheck source=server/lib.sh
source "$HERE/lib.sh"
apptunnel_require_root
apptunnel_load
apptunnel_lock
apptunnel_require_endpoint
if [[ $# -ne 1 || ! $1 =~ ^[a-z0-9_-]{1,32}$ ]]; then echo "Usage: sudo $0 <name> (1-32 of a-z 0-9 _ -)" >&2; exit 2; fi
NAME=$1
[[ -f $WG_CONF ]] || { echo "Run setup.sh first." >&2; exit 1; }
install -d -m 0700 "$CLIENT_DIR"
if grep -Fxq "# $NAME" "$WG_CONF" || [[ -e "$CLIENT_DIR/$NAME.conf" || -e "$DISABLED_DIR/$NAME.peer" ]]; then echo "Name already in use." >&2; exit 1; fi

NET_RE=${WG_NET//./\\.}
USED=$({ grep -hEo "AllowedIPs[[:space:]]*=[[:space:]]*$NET_RE\.[0-9]+/32" "$WG_CONF"; grep -hEo "AllowedIPs[[:space:]]*=[[:space:]]*$NET_RE\.[0-9]+/32" "$DISABLED_DIR"/*.peer 2>/dev/null || true; } | grep -Eo '[0-9]+/32$' | cut -d/ -f1 || true)
HOST=
for candidate in $(seq 2 254); do
  if ! grep -qx "$candidate" <<< "$USED"; then HOST=$candidate; break; fi
done
[[ -n $HOST ]] || { echo "No free client address left." >&2; exit 1; }

umask 077
PRIVATE=$(wg genkey)
PUBLIC=$(printf '%s' "$PRIVATE" | wg pubkey)
PSK=$(wg genpsk)
SERVER_PUBLIC=$(wg show "$WG_IFACE" public-key)
CLIENT_TMP=$(mktemp); PEER_TMP=$(mktemp)
trap 'rm -f "$CLIENT_TMP" "$PEER_TMP"' EXIT
cat > "$CLIENT_TMP" <<EOF
[Interface]
PrivateKey = $PRIVATE
Address = $WG_NET.$HOST/32
MTU = 1380
Table = off

[Peer]
PublicKey = $SERVER_PUBLIC
PresharedKey = $PSK
Endpoint = $PUBLIC_ENDPOINT:$WG_PORT
AllowedIPs = 0.0.0.0/0
PersistentKeepalive = 25
EOF
cat > "$PEER_TMP" <<EOF
# $NAME
[Peer]
PublicKey = $PUBLIC
PresharedKey = $PSK
AllowedIPs = $WG_NET.$HOST/32
EOF
cat "$PEER_TMP" >> "$WG_CONF"
chmod 600 "$WG_CONF"
if ! wg-quick strip "$WG_IFACE" | wg syncconf "$WG_IFACE" /dev/stdin; then
  sed -i "\\|^# $NAME$|,\\|^AllowedIPs = $WG_NET.$HOST/32$|d" "$WG_CONF"
  echo "Could not apply the peer to the live interface; server config rolled back." >&2
  exit 1
fi
install -m 0600 "$CLIENT_TMP" "$CLIENT_DIR/$NAME.conf"
cat "$CLIENT_DIR/$NAME.conf"
