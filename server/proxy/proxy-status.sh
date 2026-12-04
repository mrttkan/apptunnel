#!/usr/bin/env bash
set -u
systemctl --no-pager --full status bdo-tcp-proxy.service || true
echo '--- Redirect rule ---'
iptables -t nat -C PREROUTING -i wg-bdo -p tcp -j REDIRECT --to-ports 15820 && echo present || echo absent
echo '--- INPUT allow rule ---'
iptables -C INPUT -i wg-bdo -p tcp --dport 15820 -j ACCEPT && echo present || echo absent
echo '--- Active TCP connections ---'
ss -Htn state established '( sport = :15820 )' | wc -l
echo '--- Last 20 service log lines ---'
journalctl -u bdo-tcp-proxy.service -n 20 --no-pager
