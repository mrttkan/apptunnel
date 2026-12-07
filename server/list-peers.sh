#!/usr/bin/env bash
set -euo pipefail
HERE="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
# shellcheck source=server/lib.sh
source "$HERE/lib.sh"
apptunnel_require_root
apptunnel_load

if [[ ! -f $WG_CONF ]]; then echo "WireGuard configuration not found."; exit 0; fi
printf 'Name\tIP\tLast handshake\tReceived bytes\tSent bytes\n'
wg show "$WG_IFACE" dump | tail -n +2 | while IFS=$'\t' read -r public psk endpoint allowed handshake rx tx keepalive; do
  [[ -n ${public:-} ]] || continue
  name=$(awk -v public="$public" '
    /^# / { name=substr($0,3) }
    $0 == "PublicKey = " public { print name; exit }
  ' "$WG_CONF")
  [[ -n ${name:-} ]] || name="(unnamed)"
  ip=${allowed%%/*}
  if [[ ${handshake:-0} == 0 ]]; then age="none"; else age="$(date -d "@$handshake" '+%Y-%m-%d %H:%M:%S' 2>/dev/null || echo "$handshake")"; fi
  printf '%s\t%s\t%s\t%s\t%s\n' "$name" "$ip" "$age" "${rx:-0}" "${tx:-0}"
done
if [[ -d $DISABLED_DIR ]]; then
  for peer_file in "$DISABLED_DIR"/*.peer; do
    [[ -f $peer_file ]] || continue
    name=${peer_file##*/}; name=${name%.peer}
    allowed=$(grep -E '^AllowedIPs[[:space:]]*=' "$peer_file" | head -n1 | cut -d= -f2- | xargs)
    ip=${allowed%%/*}
    printf '%s\t%s\t%s\t%s\t%s\n' "$name" "${ip:-?}" "disabled" "0" "0"
  done
fi
