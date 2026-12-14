#!/usr/bin/env bash
set -euo pipefail
HERE="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
# shellcheck source=server/lib.sh
source "$HERE/lib.sh"
apptunnel_require_root
apptunnel_load
apptunnel_lock
if [[ $# -ne 1 || ! $1 =~ ^[a-z0-9_-]{1,32}$ ]]; then echo "Usage: sudo $0 <name>" >&2; exit 2; fi
NAME=$1
CLIENT="$CLIENT_DIR/$NAME.conf"
DISABLED="$DISABLED_DIR/$NAME.peer"
if [[ -f $DISABLED ]]; then rm -f "$DISABLED" "$CLIENT"; echo "Disabled peer removed: $NAME"; exit 0; fi
[[ -f $WG_CONF ]] || { echo "Server configuration not found." >&2; exit 1; }
BACKUP=$(mktemp "$WG_DIR/$WG_IFACE.XXXXXX")
cp -p "$WG_CONF" "$BACKUP"
trap 'rm -f "$BACKUP" "$WG_CONF.tmp"' EXIT
awk -v name="# $NAME" '
  /^# / { skip=($0 == name); if (skip) found=1; else print; next }
  skip { next }
  { print }
  END { if (!found) exit 3 }
' "$WG_CONF" > "$WG_CONF.tmp" || { rm -f "$WG_CONF.tmp"; echo "Peer not found: $NAME" >&2; exit 1; }
chmod 600 "$WG_CONF.tmp"
mv "$WG_CONF.tmp" "$WG_CONF"
if ! wg-quick strip "$WG_IFACE" | wg syncconf "$WG_IFACE" /dev/stdin; then
  cp -p "$BACKUP" "$WG_CONF"
  echo "Could not remove the peer from the live configuration; server file rolled back." >&2
  exit 1
fi
rm -f "$CLIENT"
echo "Peer removed: $NAME"
