#!/usr/bin/env bash
set -euo pipefail
[[ $EUID -eq 0 ]] || { echo 'Run with sudo.' >&2; exit 1; }
BASE="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
install -d -o root -g root -m 0755 /opt/bdo-proxy
if ! id bdoproxy >/dev/null 2>&1; then
  useradd --system --no-create-home --shell /usr/sbin/nologin bdoproxy
  touch /var/lib/bdo-proxy-user-created
fi
install -o root -g root -m 0644 "$BASE/bdo-tcp-proxy.py" /opt/bdo-proxy/bdo-tcp-proxy.py
cat >/etc/systemd/system/bdo-tcp-proxy.service <<'UNIT'
[Unit]
Description=BDO split TCP proxy
After=wg-quick@wg-bdo.service
BindsTo=wg-quick@wg-bdo.service
Requires=wg-quick@wg-bdo.service
[Service]
Type=simple
User=bdoproxy
Group=bdoproxy
ExecStart=/usr/bin/python3 /opt/bdo-proxy/bdo-tcp-proxy.py
ExecStartPost=+/bin/sh -c 'if ! /usr/sbin/iptables -t nat -C PREROUTING -i wg-bdo -p tcp -j REDIRECT --to-ports 15820; then /usr/sbin/iptables -t nat -I PREROUTING 1 -i wg-bdo -p tcp -j REDIRECT --to-ports 15820 && touch /run/bdo-proxy-nat-owned; fi'
ExecStartPost=+/bin/sh -c 'if ! /usr/sbin/iptables -C INPUT -i wg-bdo -p tcp --dport 15820 -j ACCEPT; then /usr/sbin/iptables -I INPUT 1 -i wg-bdo -p tcp --dport 15820 -j ACCEPT && touch /run/bdo-proxy-input-owned; fi'
ExecStopPost=+/bin/sh -c 'if [ -e /run/bdo-proxy-nat-owned ]; then /usr/sbin/iptables -t nat -D PREROUTING -i wg-bdo -p tcp -j REDIRECT --to-ports 15820 || true; rm -f /run/bdo-proxy-nat-owned; fi'
ExecStopPost=+/bin/sh -c 'if [ -e /run/bdo-proxy-input-owned ]; then /usr/sbin/iptables -D INPUT -i wg-bdo -p tcp --dport 15820 -j ACCEPT || true; rm -f /run/bdo-proxy-input-owned; fi'
Restart=always
RestartSec=2
NoNewPrivileges=true
CapabilityBoundingSet=
AmbientCapabilities=
ProtectSystem=strict
ProtectHome=true
PrivateTmp=true
PrivateDevices=true
ProtectKernelTunables=true
ProtectKernelModules=true
ProtectControlGroups=true
RestrictAddressFamilies=AF_INET AF_UNIX
LockPersonality=true
MemoryDenyWriteExecute=true
RestrictSUIDSGID=true
UMask=0077
[Install]
WantedBy=multi-user.target
UNIT
systemctl daemon-reload
systemctl enable --now bdo-tcp-proxy.service
echo 'BDO proxy installed and started.'
