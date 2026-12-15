# AGENTS.md

Guidance for AI coding agents (and humans) working in this repository. Public repo: keep everything here generic.

## Project

AppTunnel is a self-hosted, per-app WireGuard split tunnel for Windows. The client watches the TCP
connections of the apps you pick, learns their remote IPv4 prefixes and routes only those through
your own WireGuard server (Ubuntu). The server can relay TCP through an optional split-TCP proxy.
It is a showcase project: no installer wizard, cloud provisioning, code signing or IPv6.

## Layout

| Path | What it is |
|---|---|
| `AppTunnel.sln` | Solution: App, Core, Tests |
| `app/AppTunnel.App/` | WPF client (`net10.0-windows`, output `AppTunnel.exe`): UI, Windows routes, WireGuard service control. Extra `DryRun` configuration (no admin, no route changes) |
| `app/AppTunnel.Core/` | Platform-free logic (`net10.0`): profile parsing, `apps.json`, prefix learning, route planning |
| `app/AppTunnel.Tests/` | xUnit tests for Core |
| `server/*.sh`, `server/lib.sh` | WireGuard server scripts (setup, add/list/remove peer, uninstall); config in `/etc/apptunnel/apptunnel.env` |
| `server/proxy/` | Python split-TCP relay `apptunnel-tcp-proxy` (default) + systemd setup scripts |
| `server/proxy-rs/` | Opt-in Rust drop-in replacement of the Python relay |
| `examples/apps/*.json` | `apps.json` presets users can import |
| `tools/make-package.ps1` | Builds per-user zip packages (exe + `examples/apps` + `KURULUM.txt` + profile) |
| `docs/usage.md`, `server/README.md`, `KURULUM.txt` | User docs (KURULUM.txt is the Turkish end-user guide shipped in packages) |

## Build and test

```powershell
dotnet test AppTunnel.sln -p:NuGetAudit=false
dotnet build app/AppTunnel.App/AppTunnel.App.csproj -c Release -p:NuGetAudit=false
# UI work without admin rights or route changes:
dotnet build app/AppTunnel.App/AppTunnel.App.csproj -c DryRun -p:NuGetAudit=false
app/AppTunnel.App/bin/DryRun/net10.0-windows/AppTunnel.exe --demo-data
```

```bash
python -m unittest discover -s server/proxy -v   # relay tests need Linux
bash server/test_lib.sh
shellcheck -x server/*.sh server/proxy/*.sh
cd server/proxy-rs && cargo fmt --check && cargo test --locked
```

The real client needs administrator rights and WireGuard for Windows; never run it against live routes
from an agent session. Server scripts change system state: run them only on a disposable test VM.

## Conventions

- Client UI text is Turkish with correct characters. Code, comments, docs, server script messages
  and commit messages are English.
- The client uses only the .NET BCL and Windows APIs: no third-party NuGet packages in the app
  (the test project may use xUnit).
- Server scripts stay scoped to `wg-apptunnel` and `apptunnel-tcp-proxy`; no unrelated services or
  global firewall rules. Every script sources `server/lib.sh` instead of repeating names or paths.
- Names: `AppTunnel` (C#, exe, tunnel service, `%ProgramData%\AppTunnel`), `APPTUNNEL_*` (env vars),
  `wg-apptunnel` (interface), `apptunnel-tcp-proxy` (proxy file, service; user `apptunnel-proxy`).
- The WireGuard endpoint and tunnel subnet come only from the imported profile; nothing is
  hard-coded. `PUBLIC_ENDPOINT` is required by `setup.sh` and never guessed from an external service.
- Security behaviour to keep: peers cannot reach private/reserved IPv4 ranges or outbound SMTP
  (25/465/587); the proxy listens only on the tunnel address; per-peer PSK; peer names match
  `^[a-z0-9_-]{1,32}$`.
- Python and Rust proxies must keep the same destination policy; `server/proxy-rs/tests/policy_cases.tsv` pins it.

## Branches and pull requests

- `master` is the default and protected branch: every change is a pull request with passing CI
  (Windows client, Server tools, Rust proxy, No game or personal constants) and the owner's review.
- Branch names: `feat/…`, `fix/…`, `docs/…`. One topic per PR; add an entry to `CHANGELOG.md`.
- The original single-game build lives on a separate legacy branch (linked from the README
  "History" line, release tag `v7`). Its fixes ship from that branch only; nothing game-specific
  comes back to `master`.

## Public repository rules

- Never commit WireGuard profiles (`*.conf`), keys, tokens, real server addresses, host names,
  personal data or game-specific constants. Use documentation addresses (`203.0.113.0/24`,
  `198.51.100.0/24`) and `vpn.example.com` in examples.
- The "No game or personal constants" CI job greps for forbidden words; only `CHANGELOG.md`,
  `examples/apps/` presets and one History line per README are exempt.
- Commits use a GitHub noreply author address, never a personal e-mail. No AI attribution lines
  in commits or PRs.
- Maintainer-only notes about the live deployment live in `.local/NOTES.md`, which is git-ignored and
  exists only on the maintainer's machine. Read it if present; never copy its contents into tracked
  files, issues or PRs.

## Releases

- Tags are `vX.Y.Z`; the release carries `AppTunnel.exe` (or a zip with `examples/apps/` and
  `KURULUM.txt`) and its SHA-256 in the notes. Profiles are never included.
- Before tagging, scan the diff and the package for names, addresses and secrets.
- Do not commit build output (`dist/*.exe`, `paket/`, `artifacts/`).
- The README release badge is static: update the version in `README.md` and `README.tr.md` by hand.
