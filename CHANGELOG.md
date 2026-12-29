# Changelog

All notable changes to AppTunnel (formerly BDO Tunnel). The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and each version matches a [release](https://github.com/mrttkan/apptunnel/releases).

## Unreleased

### Added
- Rust build of the split-TCP relay (`server/proxy-rs`), an opt-in drop-in replacement for the Python proxy with the same destination policy and lower CPU and memory use. It stops at start, with a clear message, when it cannot list the host's IPv4 addresses.
- CI: Rust proxy job (`cargo fmt --check`, `cargo test --locked`, start inside a systemd sandbox), Dependabot (NuGet, Actions) and CodeQL (C#, Python, Actions).
- CI check that rejects any public IP address outside the tests.
- `AGENTS.md` with project layout, commands and repository rules.

### Changed
- Reduced client background CPU and disk I/O: cached the WireGuard profile text in memory by file timestamp, moved TCP table and process polling off the UI thread with targeted `Process.GetProcessesByName` lookups, avoided repeated TCP table scans in the apps list, resolved direct probe interfaces only on the 30-second probe tick, and skipped graph drawing and `wg.exe` stats polling while the window is hidden in the tray.
- The client matches the tunnel interface and its routes by the subnet in the profile's `Address` line instead of a fixed `10.66.66.` prefix, and retries TCP table reads when the buffer is too small.
- `add-peer.sh` and `remove-peer.sh` serialise on a shared lock; `uninstall.sh` also removes the TCP proxy (when installed) and the disabled-peer directory.
- Static release badge in the READMEs; refreshed screenshots.

### Fixed
- The TCP ACK option restarted the tunnel adapter while a watched app was running and postponed the restart when none was; it now waits for the next tunnel start only while a watched app is running.

### Removed
- Design and plan notes for the rename (`docs/superpowers/`); lasting rules moved to `AGENTS.md`.

## v1.0.0 — AppTunnel — 2026-12-07

### Changed
- Renamed the project, solution, executable, service, and server units from BDO Tunnel (`BdoTunnel`) to **AppTunnel** (`AppTunnel`, `wg-apptunnel`, `apptunnel-tcp-proxy`).
- Removed built-in game server networks (`dist/servers.txt`, `servers.txt`); added `examples/apps/` JSON presets (including `examples/apps/black-desert.json`) for optional import via `apps.json`.
- Read the WireGuard endpoint exclusively from the imported `.conf` profile, with hostname resolution support in addition to IPv4 literals.
- Added `/etc/apptunnel/apptunnel.env` server configuration with `PUBLIC_ENDPOINT`, `WG_IFACE`, `WG_SUBNET`, `WG_PORT`, and auto-detected `WAN_IFACE`.
- Moved the usage monitor (`server/monitor`) to the `bdo` branch.

### Added
- Usage guide for routing apps through the tunnel (`docs/usage.md`, replacing `docs/diger-uygulamalar.md`) and a Turkish README (`README.tr.md`).
- CI: ShellCheck and `server/test_lib.sh`, actions pinned to commit SHAs, and a check that fails the build on game-specific names or personal addresses.

### Security
- Added outbound SMTP (`25`, `465`, `587`) egress blocking for tunnel peers on the server and in the split-TCP proxy.
- The monitor no longer sends command buttons (they carry the command token) when only public ntfy.sh is configured.

## [v7] — 2026-11-30

### Added
- Built-in map of known BDO server networks, so the client is tunneled from the moment it connects.
- Channel names (Calpheon 1, Arsha, …) resolved from the live server endpoint.
- New UI: large CONNECT button, server display, live game connections list.

### Fixed
- Disconnects on channel and Solare switches: routes are no longer removed and re-added during play. New networks are added only after every open connection to that server has closed.

## [v6] — 2026-11-14 → 2026-11-24

### Added
- Monitor notifications and commands can use a self-hosted, access-controlled ntfy server.
- Grouped, readable status message (online / today / offline / blocked).

### Fixed
- Proxy releases silent or half-closed connections and never leaks the per-client counter.
- Game ping is measured end to end.
- Tunnel peers can't reach link-local (cloud metadata) or CGNAT ranges.
- Monitor setup no longer changes permissions on `/opt`. Notification texts are short and in Turkish.

## [v5] — 2026-11-14

### Added
- Server-side usage monitor with ntfy notifications and one-tap remote kick or block.
- Friend packaging script, automatic profile import, compressed single-file exe.
- Seed list of learned game server prefixes.

## [v4] — 2026-11-14

### Added
- Optional `TcpAckFrequency` / `TCPNoDelay` tweak. The app records the values it changes and restores them.
- Transparent split-TCP relay on the server (`bdo-tcp-proxy`).

## [v3] — 2026-11-14

### Added
- Live tunneled-vs-direct game ping comparison.

### Fixed
- Empty ping fields and the tunnel status indicator.

## [v2] — 2026-11-14

### Added
- App-based selection: server networks are learned from the chosen process's connections.

### Fixed
- Startup crash when WireGuard was missing.
- On-link route for the VM tunnel address, so VM ping works.

## [v1] — 2026-11-13

### Added
- First release: WPF client that routes only game server networks through a WireGuard tunnel.
- Scoped WireGuard server scripts (setup, add/list/remove peer, clean uninstall that restores forwarding state).

[v7]: https://github.com/mrttkan/apptunnel/releases/tag/v7
