#!/usr/bin/env bash
set -euo pipefail
if [[ $EUID -ne 0 ]]; then printf '%b\n' 'Bu beti\304\237i sudo ile \303\247al\304\261\305\237t\304\261r\304\261n.' >&2; exit 1; fi
CONF=/etc/wireguard/wg-bdo.conf
if [[ ! -f $CONF ]]; then echo "wg-bdo yapılandırması bulunamadi."; exit 0; fi
printf 'Ad\tIP\tSon el sikisma\tAlinan bayt\tGonderilen bayt\n'
wg show wg-bdo dump | tail -n +2 | while IFS=$'\t' read -r public psk endpoint allowed handshake rx tx keepalive; do
  [[ -n ${public:-} ]] || continue
  name=$(awk -v public="$public" '
    /^# / { name=substr($0,3) }
    $0 == "PublicKey = " public { print name; exit }
  ' "$CONF")
  [[ -n ${name:-} ]] || name="(adsız)"
  ip=${allowed%%/*}
  if [[ ${handshake:-0} == 0 ]]; then age="yok"; else age="$(date -d "@$handshake" '+%Y-%m-%d %H:%M:%S' 2>/dev/null || echo "$handshake")"; fi
  printf '%s\t%s\t%s\t%s\t%s\n' "$name" "$ip" "$age" "${rx:-0}" "${tx:-0}"
done
if [[ -d /etc/wireguard/bdo-disabled ]]; then
  for peer_file in /etc/wireguard/bdo-disabled/*.peer; do
    [[ -f $peer_file ]] || continue
    name=${peer_file##*/}; name=${name%.peer}
    allowed=$(grep -E '^AllowedIPs[[:space:]]*=' "$peer_file" | head -n1 | cut -d= -f2- | xargs)
    ip=${allowed%%/*}
    printf '%s\t%s\t%s\t%s\t%s\n' "$name" "${ip:-?}" "engelli" "0" "0"
  done
fi