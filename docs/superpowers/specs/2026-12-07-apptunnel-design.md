# AppTunnel — generalising BDO Tunnel (design)

Date: 2026-12-07 · Status: approved in brainstorming, pending spec review

## Goal

Turn BDO Tunnel, a split tunnel built for one game and one friend group, into **AppTunnel**: a
general, self-hosted, per-app WireGuard split tunnel for Windows. The primary audience is a
technical reader (an employer reviewing the code), so the bar is clean code, honest docs, tests and
CI — not a consumer product. The existing BDO build stays available to its current users.

What the tool does: on Windows, it watches the apps you choose, learns the IPv4 networks they
connect to, and routes only those networks through your own WireGuard server; the server can relay
TCP through an optional split-TCP proxy.

## Decisions

| Topic | Decision |
|---|---|
| Purpose | Showcase (option A). No installer wizard, multi-cloud automation or signed builds. |
| Repository | Rename the public repo `mrttkan/bdo-tunnel` → `mrttkan/apptunnel` (GitHub redirects the old URL). |
| BDO build | Preserved on a `bdo` branch, tagged `v7-bdo`. Future BDO fixes ship from that branch as `v7.x-bdo`. |
| Source of truth | The public repo. The private `bdo-tunnel-dev` repo is archived (read-only, not deleted). |
| Components | Windows client, server WireGuard setup, split-TCP proxy. The ntfy monitor stays only on `bdo`. |
| UI language | Turkish stays. README is English (`README.md`) plus Turkish (`README.tr.md`). |
| Name | AppTunnel. Several small repos share the name (≤7★); the README states how this one differs. |

## 1. Repository and branches

1. From current `master`, create branch `bdo` and tag `v7-bdo`. The `v7` release and its download
   link are unchanged.
2. `server/monitor` is already in the public repo (found while planning), so it simply stays on
   `bdo` and is removed from `master`. Before branching, port the 2026-12-07 security fix (SMTP
   egress block, no command buttons on public ntfy) from the private dev repo, so `bdo` has it too.
3. Convert `master` to AppTunnel through reviewable PRs (client, server, docs/CI) rather than one
   large change.
4. When done, rename the repository, update description and topics.
5. Archive `bdo-tunnel-dev`.

Branch protection (required review, admin bypass) stays; PRs are merged by the owner.

## 2. Windows client

**Rename.** Projects and namespaces `BdoTunnel.*` → `AppTunnel.*`; output `AppTunnel.exe`. WireGuard
tunnel/service name `AppTunnel`, data folder `%ProgramData%\AppTunnel`, environment variables
`APPTUNNEL_*`. Because every identifier changes, the BDO build and AppTunnel can coexist on one PC.

**Remove game-specific code.**
- Delete `BdoServers` (built-in BDO prefixes and channel-name table).
- Ship the BDO list as `examples/apps/black-desert.json`, loadable with the existing apps.json
  import. This keeps the knowledge and demonstrates the import feature.
- Where a channel name was shown, show `IP:port`.
- The watched-app list starts empty; the empty state says "İzlemek istediğin uygulamayı ekle".
- Remove the hard-coded fallback endpoint IP. The endpoint is read from the profile's `Endpoint`
  line; if there is no IPv4 endpoint, the physical-interface binding step is skipped and logged.

**UI text (Turkish).** Title `APPTUNNEL`, subtitle "Seçtiğin uygulamalar için kendi WireGuard
tünelin". Status strings that mention BDO, Frankfurt or "oyun" become generic (e.g. "Uygulama
ağları tünele yönlendiriliyor"). Demo mode shows a generic example app (Discord, as in the docs).

**Unchanged.** Learning and routing logic, layout, TCP ACK tuning.

**Tests.** Update `CoreLogicTests`; add tests for the removal of built-in networks and for the
missing-endpoint case.

## 3. Server (Ubuntu)

**One config file:** `/etc/apptunnel/apptunnel.env`, created by `setup.sh`.

| Key | Default | Notes |
|---|---|---|
| `PUBLIC_ENDPOINT` | none (required) | Public IP or hostname written into client profiles. Setup stops with a clear message if missing; it is never guessed from an external service. |
| `WAN_IFACE` | auto | From `ip route show default`; replaces the hard-coded `enp0s6`. |
| `WG_IFACE` | `wg-apptunnel` | |
| `WG_SUBNET` | `10.66.66.0/24` | Server takes `.1`. |
| `WG_PORT` | `51820` | |

**Shared helper.** `server/lib.sh` loads the config and defines paths; every script sources it
instead of repeating names.

**Renames.** `bdo-clients`/`bdo-disabled` → `apptunnel-clients`/`apptunnel-disabled`;
`bdo-tcp-proxy.py` → `apptunnel-tcp-proxy.py`, service `apptunnel-tcp-proxy`.

**Behaviour kept.** Private-range blocks, the SMTP egress block (25/465/587, added 2026-12-07),
proxy listening only on the tunnel address, per-peer PSK, peer-name validation.

**Out of scope.** IPv6, cloud provisioning, web panel.

**Tests.** Existing proxy tests under the new names; `shellcheck` on all `.sh`; a small test that
`lib.sh` reads the config and fails clearly without `PUBLIC_ENDPOINT`.

## 4. Docs, CI, release

**README.md (English) + README.tr.md.** One-line pitch and screenshot; "How it works" with a Mermaid
diagram (learn app networks → OS routes → WireGuard → optional split-TCP relay); quick start (server
with `PUBLIC_ENDPOINT`, add peer, client: profile + app); honest limits (does not lower RTT; IPv4
only; Windows client only); "How it differs" paragraph; security notes (profiles contain private
keys; server blocks private ranges and SMTP).

**Other docs.** `docs/diger-uygulamalar.md` becomes the general usage guide. CHANGELOG entry
"v8: generalised as AppTunnel". Update names in CONTRIBUTING, SECURITY, CODEOWNERS. Retake
screenshots in demo mode with no personal data.

**CI** (`ci.yml`). .NET build + test, Python proxy tests, `shellcheck`, `permissions: contents:
read`, actions pinned to SHA.

**Release.** Tag `v8.0.0`; attach `AppTunnel.exe` and its SHA-256. The exe is unsigned; the README
says so and explains SHA-256 verification.

**GitHub settings.** New description; remove topics `black-desert-online`, `oracle-cloud`; add
`windows`, `per-app-vpn`, `self-hosted-vpn`. License stays MIT.

## PR order

1. Security-fix port (plus this spec and the plan on `master`); after merge, `bdo` branch and `v7-bdo` tag.
2. Client.
3. Server.
4. Docs and CI.
5. Repository rename and `v8.0.0` release.

## Acceptance

- No occurrence of `BlackDesert`, `BDO`, `Bdo`, `Pearl Abyss`, `Frankfurt` or a personal IP on
  `master` outside `examples/apps/black-desert.json`, `CHANGELOG.md`, this spec, and one
  "History" line in each README that links to the `bdo` branch.
- `dotnet test`, proxy tests and `shellcheck` pass in CI.
- `setup.sh` on a fresh Ubuntu VM with only `PUBLIC_ENDPOINT` set produces a working server; a
  generated client profile connects from the AppTunnel client (manual check by the owner).
- The `v7-bdo` tag builds the unchanged BDO client.
