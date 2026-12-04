#!/usr/bin/env bash
set -euo pipefail
if [[ $EUID -ne 0 ]]; then printf '%b\n' 'Bu beti\304\237i sudo ile \303\247al\304\261\305\237t\304\261r\304\261n.' >&2; exit 1; fi
if [[ $# -ne 1 || ! $1 =~ ^[a-z0-9_-]{1,32}$ ]]; then echo "Kullanım: sudo $0 <ad>" >&2; exit 2; fi
NAME=$1
CONF=/etc/wireguard/wg-bdo.conf
CLIENT=/etc/wireguard/bdo-clients/$NAME.conf
DISABLED=/etc/wireguard/bdo-disabled/$NAME.peer
if [[ -f $DISABLED ]]; then rm -f "$DISABLED" "$CLIENT"; echo "Engelli peer removed: $NAME"; exit 0; fi
[[ -f $CONF ]] || { echo "Sunucu yapılandırması bulunamadı." >&2; exit 1; }
BACKUP=$(mktemp /etc/wireguard/wg-bdo.XXXXXX)
cp -p "$CONF" "$BACKUP"
trap 'rm -f "$BACKUP" "$CONF.tmp"' EXIT
awk -v name="# $NAME" '
  /^# / { skip=($0 == name); if (skip) found=1; else print; next }
  skip { next }
  { print }
  END { if (!found) exit 3 }
' "$CONF" > "$CONF.tmp" || { rm -f "$CONF.tmp"; echo "Eş bulunamadı: $NAME" >&2; exit 1; }
chmod 600 "$CONF.tmp"
mv "$CONF.tmp" "$CONF"
if ! wg-quick strip wg-bdo | wg syncconf wg-bdo /dev/stdin; then
  cp -p "$BACKUP" "$CONF"
  echo "Eş canlı yapılandırmadan kaldırılamadı; sunucu dosyası geri alındı." >&2
  exit 1
fi
rm -f "$CLIENT"
echo "Eş kaldırıldı: $NAME"
