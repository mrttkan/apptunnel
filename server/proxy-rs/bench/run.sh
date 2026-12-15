#!/usr/bin/env bash
# Compares the Python proxy and the Rust port on this machine and prints a Markdown table.
#
#   bench/run.sh <python proxy .py> <bench binary (cargo build --release --example bench)>
#
# Both run their real relay code with the destination fixed to a local echo target (no iptables),
# pinned to CPU 0; the load generator and the echo target use the other CPUs. CPU is the proxy
# process's share of one core during each test. SECS (default 10) sets the length of each test.
set -euo pipefail
PY_PROXY=$(realpath "$1")
BENCH=$(realpath "$2")
SECS=${SECS:-10}
HERE=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
CPUS=$(nproc)
[[ $CPUS -ge 2 ]] || { echo 'needs at least 2 CPUs' >&2; exit 1; }
LOAD=(taskset -c "1-$((CPUS - 1))")
ECHO_PORT=17001
PROXY_PORT=17002
HZ=$(getconf CLK_TCK)
TMP=$(mktemp -d)
pids=()
cleanup() { kill "${pids[@]}" 2>/dev/null || true; rm -rf "$TMP"; }
trap cleanup EXIT

wait_port() {
  for _ in $(seq 100); do
    (echo >"/dev/tcp/127.0.0.1/$1") 2>/dev/null && return 0
    sleep 0.1
  done
  echo "port $1 did not open" >&2
  exit 1
}
ticks() { awk '{print $14 + $15}' "/proc/$1/stat"; }
rss_mb() { awk '/^VmRSS/ {printf "%.1f", $2 / 1024}' "/proc/$1/status"; }
field() { tr ' ' '\n' <<<"$1" | sed -n "s/^$2=//p"; }

# load <mode> <args after the port>: runs the load generator against $port, adds the proxy's cpu=.
load() {
  local t0 t1 s0 s1 out
  t0=$(ticks "$proxy")
  s0=$(date +%s.%N)
  out=$("${LOAD[@]}" "$BENCH" "$1" "$port" "${@:2}")
  t1=$(ticks "$proxy")
  s1=$(date +%s.%N)
  echo "$out cpu=$(awk -v a="$t0" -v b="$t1" -v x="$s0" -v y="$s1" -v hz="$HZ" \
    'BEGIN {printf "%.0f", (b - a) / hz / (y - x) * 100}')"
}

declare -A R
run_impl() {
  local name=$1 holder
  shift
  taskset -c 0 "$@" >/dev/null 2>&1 &
  proxy=$!
  pids+=("$proxy")
  port=$PROXY_PORT
  wait_port "$port"
  sleep 1
  R[$name.idle]=$(rss_mb "$proxy")
  R[$name.bulk]=$(load bulk 8 "$SECS")
  R[$name.ping50]=$(load ping 50 64 0 "$SECS")
  R[$name.ping1]=$(load ping 1 64 0 "$SECS")
  R[$name.game]=$(load ping 30 200 30 "$SECS")
  "${LOAD[@]}" "$BENCH" hold "$port" 1000 60 >"$TMP/hold" &
  holder=$!
  for _ in $(seq 600); do
    grep -q open= "$TMP/hold" && break
    sleep 0.1
  done
  sleep 1
  R[$name.hold]="$(rss_mb "$proxy") $(cat "$TMP/hold")"
  kill "$holder" "$proxy" 2>/dev/null || true
  wait "$holder" "$proxy" 2>/dev/null || true
  sleep 1
}

"${LOAD[@]}" "$BENCH" echo "$ECHO_PORT" &
pids+=($!)
wait_port "$ECHO_PORT"

port=$ECHO_PORT
direct=$("${LOAD[@]}" "$BENCH" ping "$port" 30 200 30 "$SECS")
run_impl py python3 "$HERE/py_relay.py" "$PY_PROXY" "$PROXY_PORT" "$ECHO_PORT"
run_impl rs "$BENCH" relay "$PROXY_PORT" "$ECHO_PORT"

cell_bulk() { echo "$(field "${R[$1.bulk]}" mb_per_s) MB/s, CPU $(field "${R[$1.bulk]}" cpu)%"; }
cell_ping() {
  local v=${R[$1.$2]}
  echo "$(field "$v" msgs_per_s) msg/s, p50 $(field "$v" p50_us) µs, p99 $(field "$v" p99_us) µs, CPU $(field "$v" cpu)%"
}
cell_game() {
  local v=${R[$1.game]} base
  base=$(field "$direct" p50_us)
  echo "p50 +$(($(field "$v" p50_us) - base)) µs, p99 $(field "$v" p99_us) µs, CPU $(field "$v" cpu)%"
}

cat <<EOF
### $(uname -m), $(lscpu | sed -n 's/^Model name: *//p' | head -1), $CPUS CPUs, $(python3 --version)

Each test ${SECS} s; proxy pinned to CPU 0. "Game-like" is 30 connections each sending 200 bytes 30 times a second
and waiting for the echo; the direct path without a proxy measured p50 $(field "$direct" p50_us) µs, p99 $(field "$direct" p99_us) µs, so
"+N µs" is what the proxy adds.

| Test | Python (bdo-tcp-proxy.py) | Rust (proxy-rs) |
|---|---|---|
| Game-like, 30 connections, 200 B at 30 Hz | $(cell_game py) | $(cell_game rs) |
| 1 connection, 64 B ping-pong flat out | $(cell_ping py ping1) | $(cell_ping rs ping1) |
| 50 connections, 64 B ping-pong flat out | $(cell_ping py ping50) | $(cell_ping rs ping50) |
| Bulk, 8 connections | $(cell_bulk py) | $(cell_bulk rs) |
| Memory, idle | ${R[py.idle]} MB | ${R[rs.idle]} MB |
| Memory, 1000 open connections | $(cut -d' ' -f1 <<<"${R[py.hold]}") MB | $(cut -d' ' -f1 <<<"${R[rs.hold]}") MB |
EOF
