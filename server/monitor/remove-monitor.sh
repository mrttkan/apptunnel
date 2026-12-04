#!/usr/bin/env bash
set -euo pipefail
[[ $EUID -eq 0 ]] || { echo 'sudo ile çalıştırın.' >&2; exit 1; }
systemctl disable --now bdo-monitor.service 2>/dev/null || true
rm -f /etc/systemd/system/bdo-monitor.service /opt/bdo-monitor.py /opt/bdo-peer-admin.py /opt/bdo-usage.py /usr/local/sbin/block-peer.sh /usr/local/sbin/unblock-peer.sh /usr/local/sbin/usage.sh
systemctl daemon-reload
rm -rf /etc/bdo-monitor /var/lib/bdo-monitor
