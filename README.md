# BDO Tunnel

[![CI](https://github.com/mrttkan/bdo-tunnel/actions/workflows/ci.yml/badge.svg)](https://github.com/mrttkan/bdo-tunnel/actions/workflows/ci.yml)
[![Release](https://img.shields.io/github/v/release/mrttkan/bdo-tunnel)](https://github.com/mrttkan/bdo-tunnel/releases/latest)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4)
![Platform](https://img.shields.io/badge/platform-Windows%20x64-0078D4)
[![License: MIT](https://img.shields.io/badge/license-MIT-green)](LICENSE)

A self-hosted, game-aware split tunnel for **Black Desert Online** (TR/MENA servers). A Windows WPF client sends only the game's server networks through a WireGuard tunnel to a self-managed cloud VM. A small server stack adds a split-TCP relay and usage monitoring with push notifications. It's a free, self-hosted take on what paid "game VPN" services offer, built for and used by a small group of friends.

> **Türkçe:** Black Desert Online trafiğini kendi Oracle Cloud VM'iniz üzerinden WireGuard tüneline yönlendiren Windows uygulaması. Arkadaşlar için kurulum: [KURULUM.txt](KURULUM.txt) · İndir: [Releases](https://github.com/mrttkan/bdo-tunnel/releases/latest)

<p align="center">
  <img src="docs/screenshots/main.png" width="620" alt="BDO Tunnel main window showing tunnel status, current channel, ping and live game connections (demo data)">
</p>
<p align="center"><sub>Main window, rendered from the app's built-in <code>--demo-data --screenshot</code> mode.</sub></p>

## Features

- **Split tunneling by destination.** Only the game's server prefixes are routed through the tunnel. Everything else stays on your normal connection. A *full tunnel* mode is also available.
- **Built-in server map.** Known BDO server networks ship with the app, so the client is in the tunnel the moment it connects. Channel names (Calpheon 1, Arsha, …) are resolved from the live server endpoint.
- **Routes change without dropping connections.** New server networks are learned from the game's live TCP connections. A new route is added only after every open connection to that server has closed, so channel and Solare switches never cut an active session.
- **Live dashboard.** Game ping and VM ping, loss and jitter, tunnel-vs-direct latency comparison, traffic counters, and a list of every live game connection marked as tunneled or direct.
- **Not just for BDO.** Add any IPv4 network on the server list (for example Discord's ranges) and it shares the same tunnel. See the [Turkish guide](docs/diger-uygulamalar.md).
- **Per-app learning.** Pick any running process or `.exe`. Its server networks are learned and can be exported or imported as `apps.json`.
- **Optional TCP latency tweak.** Sets `TcpAckFrequency`/`TCPNoDelay` on the network adapters. The app records exactly which values it changed and restores them when the tweak is turned off.
- **Friendly onboarding.** Detects a missing WireGuard install, imports `.conf` profiles by file or clipboard, and stores them in `%ProgramData%\BdoTunnel` so updates never need re-importing.

## Architecture

```mermaid
flowchart LR
    subgraph PC["Windows PC"]
        Game["BlackDesert64.exe"]
        App["BDO Tunnel (WPF)<br/>route planner · monitor"]
        WG["WireGuard for Windows<br/>tunnel service"]
    end
    subgraph VM["Ubuntu VM (Oracle Cloud, Frankfurt)"]
        WGS["wg-bdo<br/>UDP 51820"]
        Proxy["bdo-tcp-proxy<br/>split-TCP relay"]
        Mon["bdo-monitor<br/>usage · ntfy commands"]
    end
    Servers["BDO game servers"]
    Phone["Owner's phone<br/>(ntfy)"]

    App -- "adds/removes /24 routes" --> WG
    Game -- "game prefixes only" --> WG
    WG == "encrypted UDP" ==> WGS
    WGS --> Proxy --> Servers
    Mon -. "notifications / kick · block" .-> Phone
    Mon --- WGS
```

| Component | Stack | Role |
|---|---|---|
| `app/BdoTunnel.App` | .NET 10, WPF | UI, WireGuard service control, Windows route table (`route.exe` + IP Helper API), live TCP connection polling |
| `app/BdoTunnel.Core` | .NET 10 class library | Platform-independent logic: profile parsing, route diffing, safe-to-add planning, server map |
| `app/BdoTunnel.Tests` | xUnit | Unit tests for the core logic |
| `server/` | Bash | WireGuard server setup, peer add/list/remove, clean uninstall (scoped `iptables` rules only) |
| `server/proxy` | Python (stdlib) | Transparent split-TCP relay using `SO_ORIGINAL_DST`, as a systemd service |
| `server/monitor` | Python (stdlib) | Peer usage tracking, daily thresholds, one-tap ntfy actions (status / kick / block), token rotation |

## Engineering notes

- **Never drop a live session.** `RoutePlanner.SafeToAdd` checks each missing prefix against the remote IPs of currently open game connections, so a route can't be installed under an active connection. Changing the route mid-connection would make Windows send it out a different interface, and the game would disconnect.
- **The app owns its routes.** Every route the app creates is saved in `owned-routes.json`, and cleanup removes only those, so other VPNs and system routes are left alone, even after a crash.
- **Dry-run build configuration.** `-c DryRun` runs the full UI against fake services, with no admin rights, routes or WireGuard changes. The README screenshots are rendered by the app itself in this mode.
- **No third-party runtime dependencies.** The client uses only the .NET BCL plus Windows APIs. The server tools use only the Python standard library and Bash.
- **Measured, not promised.** Whether the tunnel helps depends on your ISP's routing at the time. In the first controlled test, the direct route to the game servers was about 47–51 ms and the tunneled route about 53–63 ms (VM to game server: about 8.5 ms). In everyday use, players sometimes see a lower ping through the tunnel, typically when their ISP's direct path is congested or badly routed. That's why the dashboard measures tunneled and direct latency side by side instead of assuming one is better. The split-TCP relay and faster ACK handling are aimed at lossy last-mile links.

## Getting started (players)

1. Download `BdoTunnel-vX.zip` from [Releases](https://github.com/mrttkan/bdo-tunnel/releases/latest) and extract it.
2. Install [WireGuard for Windows](https://www.wireguard.com/install/), or use the in-app button.
3. Run `BdoTunnel.exe`. It asks for administrator rights because it manages routes and the tunnel service.
4. **Add profile** and choose the personal `.conf` file the server owner sent you. You only need to do this once.
5. Press **CONNECT**, wait for **TÜNELDE** (tunneled), then start the game.

The app is unsigned, so on first launch SmartScreen asks you to confirm: *More info → Run anyway*. You can check the download against the SHA-256 hash in the release notes.

<p align="center">
  <img src="docs/screenshots/apps.png" width="420" alt="Apps tab: learned server networks for BlackDesert64.exe">
  <img src="docs/screenshots/wireguard-missing.png" width="420" alt="Onboarding banner when WireGuard is not installed">
</p>

## Self-hosting the server

The server side targets Ubuntu 24.04 on any VM with a public IPv4 address. The original runs on Oracle Cloud's Always Free tier.

```bash
sudo bash server/setup.sh               # wg-bdo interface + scoped iptables rules
sudo bash server/add-peer.sh alice      # prints alice's client .conf
sudo bash server/proxy/setup-proxy.sh   # optional split-TCP relay
sudo bash server/monitor/setup-monitor.sh  # optional usage monitor + ntfy
```

Open **UDP 51820** in your cloud firewall as well. Full details, including the ntfy command format and token rotation, are in [server/README.md](server/README.md) (Turkish).

## Building from source

Requires the .NET 10 SDK on Windows.

```powershell
dotnet test BdoTunnel.sln                                    # 27 unit tests
dotnet build app/BdoTunnel.App -c DryRun                     # safe UI build, no admin
dotnet publish app/BdoTunnel.App -c Release -r win-x64 `
  --self-contained true -p:PublishSingleFile=true -o artifacts/release
```

Server tests: `python -m unittest discover -s server/monitor` and `python -m unittest discover -s server/proxy` (the relay tests need Linux).

## Security model

- Each player has their own WireGuard key pair. Without a peer key registered on the server, the endpoint doesn't respond at all.
- Profiles (`.conf`) contain the private key and are **never** bundled with releases or committed. `.gitignore` excludes them.
- The server owner can see per-peer usage and revoke or block a peer at any time. Players are told this in the setup guide.

## Acknowledgements

Thanks to [@furxienn-oss](https://github.com/furxienn-oss) for help with versioning and code.

## License

[MIT](LICENSE). This is an independent hobby project and isn't affiliated with or endorsed by Pearl Abyss. *Black Desert* is a trademark of its respective owner.
