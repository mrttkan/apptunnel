# Changelog

All notable changes to BDO Tunnel. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and each version matches a [release](https://github.com/mrttkan/bdo-tunnel/releases).

## [Unreleased]

### Added
- Guide for routing other apps through the tunnel, with Discord as the example (`docs/diger-uygulamalar.md`).

## [v1-bdo] — 2026-11-30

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

[v1-bdo]: https://github.com/mrttkan/apptunnel/releases/tag/v1-bdo
