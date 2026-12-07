#!/usr/bin/env bash
set -u
BASE="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
# shellcheck source=server/lib.sh
source "$BASE/../lib.sh"
apptunnel_load
systemctl --no-pager --full status apptunnel-tcp-proxy.service || true
echo '--- Redirect rule ---'
iptables -t nat -C PREROUTING -i "$WG_IFACE" -p tcp -j REDIRECT --to-ports 15820 && echo present || echo absent
echo '--- INPUT allow rule ---'
iptables -C INPUT -i "$WG_IFACE" -p tcp --dport 15820 -j ACCEPT && echo present || echo absent
echo '--- Active TCP connections ---'
ss -Htn state established '( sport = :15820 )' | wc -l
echo '--- Last 20 service log lines ---'
journalctl -u apptunnel-tcp-proxy.service -n 20 --no-pager
