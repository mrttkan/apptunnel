#!/usr/bin/env bash
set -euo pipefail
BASE="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
# shellcheck source=server/lib.sh
source "$BASE/../lib.sh"
apptunnel_require_root
apptunnel_load
systemctl disable --now apptunnel-tcp-proxy.service 2>/dev/null || true
rm -f /etc/systemd/system/apptunnel-tcp-proxy.service
rm -f /opt/apptunnel-proxy/apptunnel-tcp-proxy.py
rmdir /opt/apptunnel-proxy 2>/dev/null || true
systemctl daemon-reload
if [[ -e /var/lib/apptunnel-proxy-user-created ]]; then
  userdel apptunnel-proxy 2>/dev/null || true
  rm -f /var/lib/apptunnel-proxy-user-created
fi
echo 'AppTunnel proxy removed.'
