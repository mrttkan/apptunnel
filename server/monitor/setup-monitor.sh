#!/usr/bin/env bash
set -euo pipefail
[[ $EUID -eq 0 ]] || { echo 'sudo ile çalıştırın.' >&2; exit 1; }
ROOT=$(cd "$(dirname "$0")" && pwd)
ETC=/etc/bdo-monitor
install -d -m 0700 "$ETC" /var/lib/bdo-monitor
if [[ ! -e "$ETC/monitor.env" ]]; then
  umask 077
  CMD_TOPIC=$(python3 -c 'import secrets; print(secrets.token_urlsafe(36))')
  CMD_TOKEN=$(python3 -c 'import secrets; print(secrets.token_urlsafe(36))')
  cat > "$ETC/monitor.env" <<EOF
NTFY_CMD_TOPIC=$CMD_TOPIC
CMD_TOKEN=$CMD_TOKEN
DAILY_LIMIT_GB=5
RATE_LIMIT_MBIT=20
MAX_ENDPOINTS=3
OWNER_PEER=sahip
EOF
  chmod 0600 "$ETC/monitor.env"
fi
install -m 0755 "$ROOT/bdo_monitor.py" /opt/bdo-monitor.py
install -m 0755 "$ROOT/peer_admin.py" /opt/bdo-peer-admin.py
install -m 0755 "$ROOT/usage.py" /opt/bdo-usage.py
install -m 0755 "$ROOT/block-peer.sh" /usr/local/sbin/block-peer.sh
install -m 0755 "$ROOT/unblock-peer.sh" /usr/local/sbin/unblock-peer.sh
sed -i 's|"$(dirname "$0")/peer_admin.py"|/opt/bdo-peer-admin.py|' /usr/local/sbin/block-peer.sh /usr/local/sbin/unblock-peer.sh
sed 's|"$(dirname "$0")/usage.py"|/opt/bdo-usage.py|' "$ROOT/usage.sh" > /usr/local/sbin/usage.sh
chmod 0755 /usr/local/sbin/usage.sh
cat > /etc/systemd/system/bdo-monitor.service <<'UNIT'
[Unit]
Description=BDO WireGuard usage monitor and ntfy control
After=network-online.target wg-quick@wg-bdo.service
Wants=network-online.target

[Service]
Type=simple
User=root
Group=root
ExecStart=/usr/bin/python3 /opt/bdo-monitor.py
Restart=always
RestartSec=5
NoNewPrivileges=true
PrivateTmp=true
ProtectSystem=strict
ProtectHome=true
ProtectKernelTunables=true
ProtectKernelModules=true
ProtectControlGroups=true
RestrictAddressFamilies=AF_UNIX AF_INET AF_INET6 AF_NETLINK
ReadOnlyPaths=/etc/vm-backup/vm.env /etc/bdo-monitor
ReadWritePaths=/var/lib/bdo-monitor /etc/wireguard
UMask=0077

[Install]
WantedBy=multi-user.target
UNIT
systemctl daemon-reload
systemctl enable --now bdo-monitor.service
systemctl --no-pager --full status bdo-monitor.service
