#!/usr/bin/env bash
set -euo pipefail
BASE="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
# shellcheck source=server/lib.sh
source "$BASE/../lib.sh"
apptunnel_require_root
apptunnel_load
install -d -o root -g root -m 0755 /opt/apptunnel-proxy
if ! id apptunnel-proxy >/dev/null 2>&1; then
  useradd --system --no-create-home --shell /usr/sbin/nologin apptunnel-proxy
  touch /var/lib/apptunnel-proxy-user-created
fi
install -o root -g root -m 0644 "$BASE/apptunnel-tcp-proxy.py" /opt/apptunnel-proxy/apptunnel-tcp-proxy.py
cat >/etc/systemd/system/apptunnel-tcp-proxy.service <<UNIT
[Unit]
Description=AppTunnel split-TCP proxy
After=wg-quick@$WG_IFACE.service
BindsTo=wg-quick@$WG_IFACE.service
Requires=wg-quick@$WG_IFACE.service
[Service]
Type=simple
User=apptunnel-proxy
Group=apptunnel-proxy
Environment=APPTUNNEL_PROXY_HOST=$WG_SERVER_IP
ExecStart=/usr/bin/python3 /opt/apptunnel-proxy/apptunnel-tcp-proxy.py
ExecStartPost=+/bin/sh -c 'if ! /usr/sbin/iptables -t nat -C PREROUTING -i $WG_IFACE -p tcp -j REDIRECT --to-ports 15820; then /usr/sbin/iptables -t nat -I PREROUTING 1 -i $WG_IFACE -p tcp -j REDIRECT --to-ports 15820 && touch /run/apptunnel-proxy-nat-owned; fi'
ExecStartPost=+/bin/sh -c 'if ! /usr/sbin/iptables -C INPUT -i $WG_IFACE -p tcp --dport 15820 -j ACCEPT; then /usr/sbin/iptables -I INPUT 1 -i $WG_IFACE -p tcp --dport 15820 -j ACCEPT && touch /run/apptunnel-proxy-input-owned; fi'
ExecStopPost=+/bin/sh -c 'if [ -e /run/apptunnel-proxy-nat-owned ]; then /usr/sbin/iptables -t nat -D PREROUTING -i $WG_IFACE -p tcp -j REDIRECT --to-ports 15820 || true; rm -f /run/apptunnel-proxy-nat-owned; fi'
ExecStopPost=+/bin/sh -c 'if [ -e /run/apptunnel-proxy-input-owned ]; then /usr/sbin/iptables -D INPUT -i $WG_IFACE -p tcp --dport 15820 -j ACCEPT || true; rm -f /run/apptunnel-proxy-input-owned; fi'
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
systemctl enable --now apptunnel-tcp-proxy.service
echo 'AppTunnel proxy installed and started.'
