# apptunnel-tcp-proxy (Rust)

A Rust port of `server/proxy/apptunnel-tcp-proxy.py`. It is a drop-in replacement: same listen
address (`APPTUNNEL_PROXY_HOST`, default `10.66.66.1`), same port (15820), same destination policy,
same limits and timeouts, and the same `connect` / `close` log lines. The Python proxy is unchanged
and stays the default; `setup-proxy.sh` is not modified on this branch.

## BDO Tunnel (this branch)

`bdo-tcp-proxy.py` and `apptunnel-tcp-proxy.py` differ only in the listen address being configurable,
and the default is the same `10.66.66.1`, so the binary runs unchanged here. The destination policy
matches the Python 3.12.3 on the server as well: all 630 recorded cases give the same answer there.

```
# CI builds it: Actions -> CI -> artifact "bdo-tcp-proxy-aarch64" (or x86_64)
sudo server/proxy/use-rust-proxy.sh ./apptunnel-tcp-proxy   # refuses while games are connected (--force)
sudo server/proxy/use-rust-proxy.sh --revert                # back to bdo-tcp-proxy.py
```

`bench/run.sh` compares the two on one machine; CI runs it on x86_64 and aarch64 and puts the table in
the job summary.

## What is kept the same

| | Python | Rust |
|---|---|---|
| Original destination | `SO_ORIGINAL_DST`, IPv4 only | same (`socket2::original_dst`, no `unsafe`) |
| Destination policy | `ipaddress.is_global`, not own address, port > 0, not 25/465/587 | same; Python 3.13's special-purpose table copied in `src/policy.rs` |
| Per-client limit | 200 | 200 |
| Connect timeout | 5 s | 5 s |
| Client that never sends | closed after 60 s | closed after 60 s |
| Half-close grace | 10 s (0 s if the client sent nothing) | same |
| Socket options | NODELAY, KEEPALIVE, QUICKACK re-armed after each read | same |
| Buffer | 4 KiB | 8 KiB |

Small differences: error texts in `reason=` come from Rust (`Connection reset by peer (os error 104)`
instead of `[Errno 104] Connection reset by peer`); log timestamps are UTC; sockets are closed at once
instead of waiting up to 3 s for `wait_closed`. `local_ipv4_addresses()` lists every IPv4 address of
every interface (Python asked each interface for its primary one), so the own-address check is never
looser.

The policy is the part that has to match exactly. It was checked against the Python function with
[rust-anything](https://github.com/erkamyaman/rust-anything): 855 recorded cases and 99 held-out
inputs, results and error messages included. That check caught one table mistake (192.0.0.0/24) before
this branch. `tests/policy_cases.tsv` keeps 630 of those cases as a unit test. Note that the Python
proxy's answer depends on the Python version on the server, because `ipaddress` changed its table in
3.13; the Rust port pins the 3.13 behaviour.

## Build and test

```
cd server/proxy-rs
cargo test
cargo build --release   # target/release/apptunnel-tcp-proxy
```

The tests cover the policy and the same relay scenarios as `server/proxy/test_proxy.py` (relay and
half-close, a probe that closes without sending, a silent client, a talking client that outlives the
silent timeout), plus the per-client limit and a refused destination.

## Switching the server to it

On the VM, as root, after building or copying the binary:

```
install -m 0755 target/release/apptunnel-tcp-proxy /opt/apptunnel-proxy/apptunnel-tcp-proxy
systemctl edit apptunnel-tcp-proxy        # override ExecStart and allow netlink:
#   [Service]
#   ExecStart=
#   ExecStart=/opt/apptunnel-proxy/apptunnel-tcp-proxy
#   RestrictAddressFamilies=AF_INET AF_UNIX AF_NETLINK
systemctl restart apptunnel-tcp-proxy
journalctl -u apptunnel-tcp-proxy -f      # expect the usual connect/close lines
```

The unit written by `setup-proxy.sh` allows only `AF_INET AF_UNIX`. The Rust proxy lists the host's
addresses with getifaddrs(3), which glibc implements over netlink, so the override must add `AF_NETLINK`
(the lists are merged). Without it the proxy stops at start with "cannot list this host's IPv4
addresses" rather than running with an incomplete own-address check. The Python proxy uses
`SIOCGIFADDR` ioctls on an `AF_INET` socket and does not need netlink.

Going back is `systemctl revert apptunnel-tcp-proxy && systemctl restart apptunnel-tcp-proxy`.
`APPTUNNEL_PROXY_WORKERS=2` (or more) uses more cores; the default is one thread.

## Measurements

Loopback on a 4-core cloud VM, proxy pinned to one core, load generator and target on other cores.
The Python numbers run the real `relay()` from `apptunnel-tcp-proxy.py` with a fixed destination.

| Test | Python (current, 4 KiB) | Rust port (this branch) |
|---|---|---|
| Bulk transfer, 8 connections | 205 MB/s | 890 MB/s |
| 50 connections, 64-byte ping-pong | 21,400 msg/s, p50 2.3 ms, p99 3.8 ms | 53,200 msg/s, p50 0.9 ms, p99 1.6 ms |
| 1 connection, 64-byte ping-pong | 13,200 msg/s, CPU 94% | 15,300 msg/s, CPU 53% |
| Memory, idle | 20 MB | 2.6 MB |
| Memory, 1000 open connections | 35.5 MB | 20.9 MB |

These are loopback numbers, not a WireGuard path over the internet. With a few users and tens of
milliseconds of internet round trip, the proxy's own sub-millisecond delay is not what players feel;
the gain is mostly CPU and memory headroom on a small VM, and room for more users per server.
