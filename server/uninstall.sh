#!/usr/bin/env bash
set -euo pipefail
if [[ $EUID -ne 0 ]]; then printf '%b\n' 'Bu beti\304\237i sudo ile \303\247al\304\261\305\237t\304\261r\304\261n.' >&2; exit 1; fi
systemctl disable --now wg-quick@wg-bdo 2>/dev/null || true
rm -f /etc/wireguard/wg-bdo.conf /etc/wireguard/server-bdo.key
if grep -Fxq '# Managed by BDO Tunnel' /etc/sysctl.d/99-wg-bdo.conf 2>/dev/null; then rm -f /etc/sysctl.d/99-wg-bdo.conf; fi
FORWARD_STATE=/etc/wireguard/wg-bdo.ip-forward-original
if [[ -f $FORWARD_STATE ]]; then
  ORIGINAL_FORWARD=$(cat "$FORWARD_STATE")
  if [[ $ORIGINAL_FORWARD == 0 || $ORIGINAL_FORWARD == 1 ]]; then sysctl -w "net.ipv4.ip_forward=$ORIGINAL_FORWARD" >/dev/null; fi
  rm -f "$FORWARD_STATE"
fi
rm -rf /etc/wireguard/bdo-clients
systemctl daemon-reload
echo "wg-bdo kaldırıldı. WireGuard paketleri ve diğer yapılandırmalar korunmuştur."
