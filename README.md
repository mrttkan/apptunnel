# AppTunnel

Self-hosted, per-app WireGuard split tunnel for Windows: pick an app, AppTunnel learns the servers it talks to and routes only those through your own server.

[![CI](https://github.com/mrttkan/apptunnel/actions/workflows/ci.yml/badge.svg)](https://github.com/mrttkan/apptunnel/actions/workflows/ci.yml) [![Release](https://img.shields.io/badge/release-v1.0.0-8b1d3f)](https://github.com/mrttkan/apptunnel/releases/latest) [![License: MIT](https://img.shields.io/github/license/mrttkan/apptunnel?color=blue)](LICENSE) ![Windows client](https://img.shields.io/badge/client-Windows-0078D6?logo=windows&logoColor=white) ![.NET 10](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&logoColor=white) ![WireGuard](https://img.shields.io/badge/WireGuard-88171A?logo=wireguard&logoColor=white)

[Türkçe](README.tr.md) · [Usage guide](docs/usage.md) · [Server setup](server/README.md) · [Releases](https://github.com/mrttkan/apptunnel/releases/latest)

<p align="center">
  <img src="docs/screenshots/main.png" width="620" alt="AppTunnel main window showing tunnel status, learned connections and ping">
</p>

## How it works

```mermaid
flowchart LR
  A[Watched app] -->|connections| L[Learner]
  L -->|IPv4 prefixes| R[OS routes]
  R -->|only learned prefixes| W[WireGuard tunnel]
  W --> S[Your Ubuntu server]
  S -->|optional split-TCP relay| I[Internet]
  A -.->|everything else| D[Direct route]
```

AppTunnel watches the active TCP connections of the applications you select and records the remote IPv4 prefixes they talk to. When it updates the Windows routing table, it computes a diff against the routes it already owns and holds back any new prefix that overlaps a currently open connection, so live sessions are never cut mid-flight. The tunnel profile's WireGuard endpoint is automatically excluded from tunneled routes (with a direct bypass route) so the tunnel never loops into itself. If you need every packet to go through the server for troubleshooting, you can toggle *Tam tünel* (Full tunnel) in *Ayarlar* (Settings).

## Quick start

### Server (Ubuntu 24.04)

1. Run the setup script with your server's public IPv4 address or hostname (for example `203.0.113.10` or `vpn.example.com`):
   ```bash
   sudo ./server/setup.sh <public-ip-or-hostname>
   ```
   On first run this creates `/etc/apptunnel/apptunnel.env` and starts `wg-quick@wg-apptunnel`.
2. Open **UDP 51820** (or your configured `WG_PORT`) in your cloud provider's firewall / security list.
3. Create a client profile:
   ```bash
   sudo ./server/add-peer.sh alice
   ```
   Send the generated `.conf` file to the user securely.
4. *(Optional)* Install the transparent split-TCP relay on the server:
   ```bash
   sudo ./server/proxy/setup-proxy.sh
   ```

See [server/README.md](server/README.md) for configuration keys, peer management, and uninstall instructions.

### Client (Windows)

1. Download `AppTunnel.exe` (or the release zip) from [Releases](https://github.com/mrttkan/apptunnel/releases/latest) and install [WireGuard for Windows](https://www.wireguard.com/install/) if you don't have it yet.
2. Run `AppTunnel.exe` as administrator (needed to manage Windows routes and the WireGuard tunnel service).
3. Click *Profil ekle* (Add profile) and select your `.conf` file (or use *Profil yapıştır* (Paste profile)).
4. Open the *Uygulamalar* (Apps) tab to pick a running app or `.exe`, or import a preset from [`examples/apps/*.json`](examples/apps/) via *apps.json içe/dışa aktar* (Import/export apps.json) on the *Sunucu listesi* (Server list) tab.
5. Click *BAĞLAN* (Connect) and wait for the status to show *TÜNELDE* (Tunneled).

See [docs/usage.md](docs/usage.md) for managing multiple apps, manual prefixes, and `apps.json` import/export.

## Limits (honest)

- **Does not lower physical RTT.** A tunnel adds a hop; the benefit is routing around congested ISP paths and optional split-TCP relaying on lossy last-mile links.
- **IPv4 only.** IPv6 traffic is not tunneled.
- **Windows client only.** There is no macOS or Linux desktop client.
- **Unsigned executable.** Windows SmartScreen will warn on first launch (*More info → Run anyway*). Verify the binary against the release SHA-256 hash:
  ```powershell
  Get-FileHash AppTunnel.exe -Algorithm SHA256
  ```

## How it differs

Conventional SOCKS/HTTP proxy tools or full-device VPNs either require per-app proxy support or send all traffic—including unrelated downloads and local traffic—through a remote server. AppTunnel learns the exact IPv4 prefixes an app uses and programs scoped OS routes into your own self-hosted WireGuard server, leaving everything else on your direct connection.

## Security

- Client profiles (`.conf`) contain private keys and are never bundled with releases or committed to git.
- The server drops traffic from tunnel peers to private/reserved IPv4 ranges (`10.0.0.0/8`, `172.16.0.0/12`, `192.168.0.0/16`, `169.254.0.0/16`, `100.64.0.0/10`) and blocks outbound SMTP (`25`, `465`, `587`).
- The optional split-TCP proxy listens only on the WireGuard server tunnel address (`10.66.66.1:15820` by default).
- See [SECURITY.md](SECURITY.md) for vulnerability reporting and full scope.

## Development

Requires the .NET 10 SDK on Windows for the client, Python 3 / Bash on Linux for server tests, and a Rust toolchain for the optional Rust proxy:

```powershell
dotnet test AppTunnel.sln -p:NuGetAudit=false
```

```bash
python -m unittest discover -s server/proxy -v
bash server/test_lib.sh
cd server/proxy-rs && cargo test --locked
```

For UI work without administrator privileges or route changes, build and run with `-c DryRun --demo-data`. See [CONTRIBUTING.md](CONTRIBUTING.md) and, for project layout and conventions, [AGENTS.md](AGENTS.md).

## History

AppTunnel started as BDO Tunnel, a build for one game; that build lives on the [`bdo` branch](../../tree/bdo).

## License

[MIT](LICENSE)
