#!/usr/bin/env bash
# Runs bdo-tcp-proxy.service on the Rust build (server/proxy-rs) instead of Python, or back.
#
#   sudo ./use-rust-proxy.sh <binary> [--force]   switch to the Rust proxy
#   sudo ./use-rust-proxy.sh --revert [--force]   back to bdo-tcp-proxy.py
#
# <binary> is target/release/apptunnel-tcp-proxy for this machine's architecture (CI builds an
# aarch64 one as the "bdo-tcp-proxy-aarch64" artifact). Only a drop-in (10-rust.conf) is added: the
# unit from setup-proxy.sh, its iptables rules and any other drop-in stay as they are. Restarting the
# service drops the open game connections, so it refuses while there are any unless --force is given.
# If the Rust proxy is not listening 3 s after the restart, the Python proxy is restored.
set -euo pipefail
[[ $EUID -eq 0 ]] || { echo 'Run with sudo.' >&2; exit 1; }

UNIT=bdo-tcp-proxy.service
DROPIN_DIR=/etc/systemd/system/$UNIT.d
DROPIN=$DROPIN_DIR/10-rust.conf
BIN=/opt/bdo-proxy/bdo-tcp-proxy

src='' revert=0 force=0
for arg in "$@"; do
  case $arg in
    --revert) revert=1 ;;
    --force) force=1 ;;
    *) src=$arg ;;
  esac
done
[[ $revert -eq 1 || -n $src ]] || { echo "usage: $0 <binary> [--force] | --revert [--force]" >&2; exit 1; }
[[ -f /etc/systemd/system/$UNIT ]] || { echo "$UNIT is not installed; run setup-proxy.sh first." >&2; exit 1; }

open=$(ss -Htn state established '( sport = :15820 )' | wc -l)
if [[ $open -gt 0 && $force -eq 0 ]]; then
  echo "$open game connection(s) open through the proxy; a restart drops them. Retry when nobody plays, or add --force." >&2
  exit 1
fi

use_python() {
  rm -f "$DROPIN" "$BIN"
  rmdir "$DROPIN_DIR" 2>/dev/null || true
  systemctl daemon-reload
  systemctl restart "$UNIT"
}

if [[ $revert -eq 1 ]]; then
  use_python
  echo 'Python proxy restored.'
  exit 0
fi

install -o root -g root -m 0755 "$src" "$BIN"
install -d -m 0755 "$DROPIN_DIR"
# The Rust proxy lists this host's addresses with getifaddrs(3), which needs a netlink socket.
cat >"$DROPIN" <<UNIT
[Service]
ExecStart=
ExecStart=$BIN
RestrictAddressFamilies=AF_INET AF_UNIX AF_NETLINK
UNIT
systemctl daemon-reload
since=$(date '+%Y-%m-%d %H:%M:%S')
systemctl restart "$UNIT"
sleep 3
if systemctl is-active --quiet "$UNIT" && journalctl -u "$UNIT" --since "$since" -o cat | grep -q 'listening on'; then
  journalctl -u "$UNIT" --since "$since" -o cat | tail -3
  echo "Rust proxy is running. Back to Python: sudo $0 --revert"
else
  journalctl -u "$UNIT" --since "$since" -o cat | tail -20 >&2
  use_python
  echo 'The Rust proxy did not start; the Python proxy is running again.' >&2
  exit 1
fi
