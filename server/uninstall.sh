#!/usr/bin/env bash
set -euo pipefail
HERE="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
# shellcheck source=server/lib.sh
source "$HERE/lib.sh"
apptunnel_require_root
apptunnel_load
if [[ $# -gt 1 || ( $# -eq 1 && $1 != --purge ) ]]; then echo "Usage: sudo $0 [--purge]" >&2; exit 2; fi

# İsteğe bağlı TCP proxy kuruluysa önce o kaldırılır: servisi, iptables kuralları ve
# kullanıcısı WireGuard arayüzü gittikten sonra yetim kalıyordu.
if [[ -e /etc/systemd/system/apptunnel-tcp-proxy.service ]]; then
  "$HERE/proxy/remove-proxy.sh"
fi
systemctl disable --now "wg-quick@$WG_IFACE" 2>/dev/null || true
rm -f "$WG_CONF" "$WG_KEY"
if grep -Fxq '# Managed by AppTunnel' "$SYSCTL_FILE" 2>/dev/null; then rm -f "$SYSCTL_FILE"; fi
if [[ -f $FORWARD_STATE ]]; then
  ORIGINAL_FORWARD=$(cat "$FORWARD_STATE")
  if [[ $ORIGINAL_FORWARD == 0 || $ORIGINAL_FORWARD == 1 ]]; then sysctl -w "net.ipv4.ip_forward=$ORIGINAL_FORWARD" >/dev/null; fi
  rm -f "$FORWARD_STATE"
fi
rm -rf "$CLIENT_DIR" "$DISABLED_DIR"
if [[ ${1:-} == --purge ]]; then rm -f "$APPTUNNEL_ENV"; fi
systemctl daemon-reload
echo "AppTunnel removed. WireGuard packages and other configurations were kept."
