#!/usr/bin/env bash
set -euo pipefail
[[ $EUID -eq 0 ]] || { echo 'Run with sudo.' >&2; exit 1; }
systemctl disable --now bdo-tcp-proxy.service 2>/dev/null || true
rm -f /etc/systemd/system/bdo-tcp-proxy.service
rm -f /opt/bdo-proxy/bdo-tcp-proxy.py
rmdir /opt/bdo-proxy 2>/dev/null || true
systemctl daemon-reload
if [[ -e /var/lib/bdo-proxy-user-created ]]; then
  userdel bdoproxy 2>/dev/null || true
  rm -f /var/lib/bdo-proxy-user-created
fi
echo 'BDO proxy removed.'
