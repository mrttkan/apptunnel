#!/usr/bin/env bash
# Tests for server/lib.sh. Run: bash server/test_lib.sh
set -u
HERE="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
fail=0
check() { if [[ "$2" == "$3" ]]; then echo "ok   $1"; else echo "FAIL $1: got '$2' want '$3'"; fail=1; fi; }
tmp=$(mktemp -d); trap 'rm -rf "$tmp"' EXIT

printf 'PUBLIC_ENDPOINT=vpn.example.com\nWAN_IFACE=eth9\n' > "$tmp/a.env"
out=$(APPTUNNEL_ENV="$tmp/a.env" bash -c "source '$HERE/lib.sh'; apptunnel_load && apptunnel_require_endpoint && echo \"\$WG_IFACE \$WG_NET \$WG_SERVER_IP \$WAN_IFACE \$WG_CONF \$PUBLIC_ENDPOINT\"")
check "defaults and config" "$out" "wg-apptunnel 10.66.66 10.66.66.1 eth9 /etc/wireguard/wg-apptunnel.conf vpn.example.com"

printf 'WAN_IFACE=eth9\n' > "$tmp/b.env"
APPTUNNEL_ENV="$tmp/b.env" bash -c "source '$HERE/lib.sh'; apptunnel_load && apptunnel_require_endpoint" 2>/dev/null
check "missing PUBLIC_ENDPOINT fails" "$?" "1"

printf 'PUBLIC_ENDPOINT=x\nWAN_IFACE=eth9\nWG_SUBNET=10.1.0.0/16\n' > "$tmp/c.env"
APPTUNNEL_ENV="$tmp/c.env" bash -c "source '$HERE/lib.sh'; apptunnel_load" 2>/dev/null
check "non-/24 subnet rejected" "$?" "1"

# Kilit: başka bir işlem tutarken ikinci peer işlemi beklemeden (WAIT=0) reddedilir
printf 'PUBLIC_ENDPOINT=x\nWAN_IFACE=eth9\n' > "$tmp/d.env"
( flock 8; sleep 2 ) 8>"$tmp/lock" &
holder=$!
sleep 0.3
APPTUNNEL_ENV="$tmp/d.env" APPTUNNEL_LOCK="$tmp/lock" APPTUNNEL_LOCK_WAIT=0 bash -c "source '$HERE/lib.sh'; apptunnel_load && apptunnel_lock" 2>/dev/null
check "lock held elsewhere fails" "$?" "1"
wait "$holder"
APPTUNNEL_ENV="$tmp/d.env" APPTUNNEL_LOCK="$tmp/lock" APPTUNNEL_LOCK_WAIT=0 bash -c "source '$HERE/lib.sh'; apptunnel_load && apptunnel_lock"
check "free lock is taken" "$?" "0"

exit $fail
