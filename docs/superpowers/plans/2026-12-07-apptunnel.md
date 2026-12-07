# AppTunnel Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Turn the public BDO Tunnel repo into AppTunnel, a general self-hosted per-app WireGuard split tunnel, while keeping the BDO build on a `bdo` branch.

**Architecture:** Same three parts as today — WPF client (`app/`), Ubuntu WireGuard scripts (`server/`), split-TCP proxy (`server/proxy/`). The work is renaming, removing game/personal constants, reading the server endpoint from the profile/config, and docs/CI. No new features.

**Tech Stack:** .NET 10 WPF + xUnit, Bash + iptables + WireGuard tools, Python 3 asyncio proxy + unittest, GitHub Actions.

Spec: `docs/superpowers/specs/2026-12-07-apptunnel-design.md`.

**Corrections found while planning (they change the spec's PR 1):**
1. `server/monitor` is **already** in the public repo. Instead of adding it to `bdo`, it is **removed from `master`** in Task 7.
2. The 2026-12-07 security fix (SMTP egress block, no command buttons on public ntfy) exists only in the private dev repo. Task 1 ports it to the public repo **before** `bdo` is branched, so friends' builds get it.

## Global Constraints

- Repo: `mrttkan/bdo-tunnel` (renamed to `mrttkan/apptunnel` in Task 9). Default branch `master`. Branch protection: PR + review; owner merges.
- Commit author email must be the GitHub noreply address (already set in the local clone). Commit messages in English. No "Co-Authored-By: Claude" / "Generated with Claude Code" lines.
- Client UI text stays Turkish. Code identifiers, comments, docs, server script messages: English.
- After Task 5 no file on `master` may contain `BlackDesert`, `Black Desert`, `Pearl Abyss`, `BDO`, `Bdo`, `bdo`, `Frankfurt`, `Oracle` or `92.5.137.228`, except: `CHANGELOG.md`, `docs/superpowers/**`, `examples/apps/black-desert.json`, and one "History" line per README.
- Never write a personal IP, key, token or profile into the repo.
- New names: `AppTunnel` (C#/exe/tunnel service/ProgramData folder), `APPTUNNEL_*` (env vars), `wg-apptunnel` (WireGuard iface), `apptunnel-clients` / `apptunnel-disabled` (server dirs), `apptunnel-tcp-proxy` (proxy file/service/user `apptunnel-proxy`), `/etc/apptunnel/apptunnel.env` (server config).
- Server defaults: `WG_SUBNET=10.66.66.0/24` (server `.1`), `WG_PORT=51820`, proxy port `15820`, MTU `1380`.
- Work in a worktree under `.claude/worktrees/<name>` of `Projeler/apptunnel`; one PR per Task group as listed.

## File Map

| Path | Change | Task |
|---|---|---|
| `server/proxy/bdo-tcp-proxy.py`, `server/proxy/test_proxy.py`, `server/setup.sh`, `server/monitor/bdo_monitor.py`, `server/monitor/test_monitor.py` | port security fix | 1 |
| `BdoTunnel.sln`, `app/BdoTunnel.*/**` → `AppTunnel.sln`, `app/AppTunnel.*/**` | rename | 2 |
| `app/AppTunnel.Core/AppRouting.cs` | remove `BdoServers`, endpoint-aware `BuildUnion` | 3 |
| `app/AppTunnel.Core/CoreLogic.cs`, `app/AppTunnel.App/WindowsServices.cs`, `app/AppTunnel.App/App.xaml.cs` | endpoint from profile only | 4 |
| `app/AppTunnel.App/MainWindow.xaml(.cs)`, `WindowsServices.cs`, `examples/apps/black-desert.json` | UI text, defaults, example | 5 |
| `server/lib.sh`, `server/test_lib.sh`, `server/*.sh` | config + generic scripts | 6 |
| `server/proxy/*` → `apptunnel-tcp-proxy*`, delete `server/monitor/` | proxy rename, monitor removal | 7 |
| `README.md`, `README.tr.md`, `KURULUM.txt`, `server/README.md`, `docs/`, `CHANGELOG.md`, `CONTRIBUTING.md`, `SECURITY.md`, `.github/*`, `tools/make-package.ps1`, `dist/servers.txt`, `servers.txt` | docs, CI, packaging | 8 |
| GitHub settings, release | rename + v8.0.0 | 9 |

PR grouping: **PR 1** = Task 1 (+ spec and this plan). After merge: branch `bdo` + tag `v7-bdo`. **PR 2** = Tasks 2–5. **PR 3** = Tasks 6–7. **PR 4** = Task 8. **Task 9** = settings/release (no PR).

---

### Task 1: Port the 2026-12-07 security fix to the public repo

**Files:**
- Modify: `server/proxy/bdo-tcp-proxy.py` (function `allowed_destination`)
- Modify: `server/proxy/test_proxy.py` (add class before `if __name__ == "__main__":`)
- Modify: `server/setup.sh` (PostUp/PostDown lines)
- Modify: `server/monitor/bdo_monitor.py` (method `Monitor._actions`)
- Modify: `server/monitor/test_monitor.py` (add class before `if __name__ == "__main__":`)

**Interfaces:**
- Produces: `BLOCKED_PORTS = frozenset({25, 465, 587})` in the proxy module; `Monitor._actions()` returns `None` when `self.private_base` is empty.

Reference implementation: private repo `mrttkan/bdo-tunnel-dev` PR #6 (commit `ef117ce`). Files use CRLF line endings — preserve them.

- [ ] **Step 1: Add the failing tests**

In `server/proxy/test_proxy.py`, before `if __name__ == "__main__":`:

```python
class DestinationPolicyTests(unittest.TestCase):
    def test_mail_submission_ports_are_refused(self):
        source = pathlib.Path(__file__).with_name("bdo-tcp-proxy.py")
        spec = importlib.util.spec_from_file_location("bdo_proxy_policy", source)
        proxy = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(proxy)
        for port in (25, 465, 587):
            self.assertFalse(proxy.allowed_destination("8.8.8.8", port))
        self.assertTrue(proxy.allowed_destination("8.8.8.8", 443))
        self.assertFalse(proxy.allowed_destination("10.0.0.5", 443))
```

In `server/monitor/test_monitor.py`, before `if __name__ == "__main__":`:

```python
class PublicChannelButtonTests(unittest.TestCase):
    def _monitor(self, private_base):
        from bdo_monitor import Monitor
        m = object.__new__(Monitor)
        m.private_base = private_base
        m.url = (private_base or "https://ntfy.sh") + "/konu"
        m.cmd_topic = "komut"
        m.token = "t" * 40
        m.button_token = "tk_buton"
        return m

    def test_buttons_carrying_cmd_token_are_not_sent_to_public_ntfy(self):
        self.assertIsNone(self._monitor("")._actions("ada", include_unblock=True))

    def test_private_server_still_gets_buttons(self):
        actions = self._monitor("https://ntfy.ozel")._actions("ada")
        self.assertTrue(actions)
        self.assertTrue(all("ntfy.ozel" in a["url"] for a in actions))
```

- [ ] **Step 2: Run, expect failures**

Run: `python -m unittest discover -s server/proxy -v` → `test_mail_submission_ports_are_refused` FAILS (25 allowed).
Run: `python -m unittest discover -s server/monitor -v` → `test_buttons_carrying_cmd_token_are_not_sent_to_public_ntfy` FAILS (list returned).

- [ ] **Step 3: Implement**

`server/proxy/bdo-tcp-proxy.py` — replace `allowed_destination` with:

```python
# Mail submission ports: a leaked peer profile must not turn the server into a spam relay.
# The same ports are dropped in the WireGuard FORWARD chain (server/setup.sh).
BLOCKED_PORTS = frozenset({25, 465, 587})


def allowed_destination(ip, port, own_addresses=()):
    address = ipaddress.ip_address(ip)
    if address.version != 4 or not address.is_global or ip in own_addresses:
        return False
    return port > 0 and port not in BLOCKED_PORTS
```

`server/setup.sh` — in the `PostUp =` line insert before `iptables -I FORWARD -i wg-bdo -d 10.0.0.0/8 -j DROP; `:
`iptables -I FORWARD -i wg-bdo -p tcp -m multiport --dports 25,465,587 -j DROP; `
and in the `PostDown =` line insert before `iptables -D FORWARD -i wg-bdo -d 10.0.0.0/8 -j DROP; `:
`iptables -D FORWARD -i wg-bdo -p tcp -m multiport --dports 25,465,587 -j DROP; `

`server/monitor/bdo_monitor.py` — at the top of `def _actions(self, peer, include_unblock=False):` add:

```python
        # Button bodies carry CMD_TOKEN: on public ntfy.sh anyone who knows the topic could read it.
        if not self.private_base:
            return None
```

- [ ] **Step 4: Run tests and syntax check, expect pass**

Run: `python -m unittest discover -s server/proxy -v` → OK (Linux-only relay tests skipped on Windows).
Run: `python -m unittest discover -s server/monitor -v` → OK.
Run: `bash -n server/setup.sh` → no output. `grep -c "25,465,587" server/setup.sh` → `2`.

- [ ] **Step 5: Commit (with the spec and this plan already on the branch)**

```bash
git add server/proxy server/setup.sh server/monitor
git commit -m "fix(security): block SMTP egress; no command buttons on public ntfy"
```

Open PR 1 → owner merges. Then, from updated `master`:

```bash
git fetch origin && git checkout -B bdo origin/master && git push -u origin bdo
git tag -a v7-bdo -m "Last BDO Tunnel build (game-specific)" origin/master && git push origin v7-bdo
```

---

### Task 2: Rename solution, projects and namespaces to AppTunnel

**Files:**
- Rename: `BdoTunnel.sln` → `AppTunnel.sln`; `app/BdoTunnel.App/` → `app/AppTunnel.App/` (csproj `AppTunnel.App.csproj`); `app/BdoTunnel.Core/` → `app/AppTunnel.Core/` (`AppTunnel.Core.csproj`); `app/BdoTunnel.Tests/` → `app/AppTunnel.Tests/` (`AppTunnel.Tests.csproj`)
- Modify: every `*.cs`, `*.xaml`, `*.csproj`, `*.sln`, `*.manifest` under `app/` and the solution

**Interfaces:**
- Produces: namespaces `AppTunnel.App`, `AppTunnel.Core`, `AppTunnel.Tests`; assembly/exe name `AppTunnel`; tunnel service name `"AppTunnel"` (literal used by `TunnelCoordinator.StopAsync` and `WindowsServices`); data dir `%ProgramData%\AppTunnel`; profile file `AppTunnel.conf`; env vars `APPTUNNEL_DRYRUN`, `APPTUNNEL_DRYRUN_DIR`.

- [ ] **Step 1: Update the test that pins the service name (failing first)**

In `CoreLogicTests.cs` change the expectation in `Tunnel_coordinator_installs_bypass_and_cleans_routes_before_service`:

```csharp
Assert.Equal(new[] { "install", "bypass:198.51.100.42", "remove-routes", "uninstall:AppTunnel" }, events);
```

Run: `dotnet test BdoTunnel.sln -p:NuGetAudit=false` → this test FAILS (`uninstall:BdoTunnel`).

- [ ] **Step 2: Move files with git**

```bash
git mv BdoTunnel.sln AppTunnel.sln
git mv app/BdoTunnel.App app/AppTunnel.App
git mv app/BdoTunnel.Core app/AppTunnel.Core
git mv app/BdoTunnel.Tests app/AppTunnel.Tests
git mv app/AppTunnel.App/BdoTunnel.App.csproj app/AppTunnel.App/AppTunnel.App.csproj
git mv app/AppTunnel.Core/BdoTunnel.Core.csproj app/AppTunnel.Core/AppTunnel.Core.csproj
git mv app/AppTunnel.Tests/BdoTunnel.Tests.csproj app/AppTunnel.Tests/AppTunnel.Tests.csproj
```

- [ ] **Step 3: Replace identifiers**

Apply to all text files under `app/` plus `AppTunnel.sln`, preserving BOM and CRLF (use a small Python script that reads bytes, decodes `utf-8-sig`, replaces, and writes back with the original BOM/line endings):

| Old | New |
|---|---|
| `BdoTunnel` | `AppTunnel` |
| `BDOTUNNEL_` | `APPTUNNEL_` |

Then verify the remaining hits are only game strings handled in Tasks 3–5:
`git grep -n "Bdo\|BDO" -- app AppTunnel.sln` → only `BdoServers` (Task 3) and UI strings containing `BDO` (Task 5).

- [ ] **Step 4: Build and test**

Run: `dotnet test AppTunnel.sln -p:NuGetAudit=false --verbosity minimal` → all pass.
Run: `dotnet build app/AppTunnel.App/AppTunnel.App.csproj -c Release -p:NuGetAudit=false` → succeeds; output `AppTunnel.exe`.

- [ ] **Step 5: Commit**

```bash
git add -A app AppTunnel.sln
git commit -m "refactor: rename solution, projects and namespaces to AppTunnel"
```

---

### Task 3: Remove built-in game networks; endpoint-aware route union

**Files:**
- Modify: `app/AppTunnel.Core/AppRouting.cs` (delete class `BdoServers`; change `AppRoutes.BuildRoutes`, `AppRoutes.BuildUnion`, `AppsDocumentJson.NormalizeLearned`, `AppsDocumentJson.MigrateLegacy`)
- Modify: `app/AppTunnel.App/MainWindow.xaml.cs` (3 call sites of `BdoServers`, 2 call sites of `BuildRoutes`/`BuildUnion`)
- Modify: `app/AppTunnel.App/WindowsServices.cs` (add `EndpointIp` property)
- Test: `app/AppTunnel.Tests/CoreLogicTests.cs`

**Interfaces:**
- Consumes: `RoutePlanner.Contains(string prefix, string address)`, `WireGuardProfile.GetEndpointHost(string text)`.
- Produces:
  - `AppRoutes.BuildRoutes(AppsDocument document, bool fullTunnel, string? endpointIp = null)`
  - `AppRoutes.BuildUnion(AppsDocument document, string? endpointIp = null)` — union of manual prefixes and enabled apps' learned prefixes, excluding any prefix that contains `endpointIp`.
  - `AppsDocumentJson.MigrateLegacy(string serversText, IEnumerable<WatchedApp> apps)` no longer injects a default app.
  - `AppServices.EndpointIp` (`string?`): IPv4 endpoint from the stored profile, or `null`.

- [ ] **Step 1: Write failing tests**

Replace the body of `Route_union_deduplicates_prefixes_across_enabled_apps_and_manual_entries` expectation and add two tests:

```csharp
    [Fact]
    public void Route_union_deduplicates_prefixes_across_enabled_apps_and_manual_entries()
    {
        var document = new AppsDocument
        {
            ManualPrefixes = ["8.8.8.0/24", "1.1.1.1/32"],
            Apps = [new WatchedApp("game.exe", null, true, [new LearnedPrefix("8.8.8.0/24", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch), new LearnedPrefix("4.4.4.0/24", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch)]),
                    new WatchedApp("off.exe", null, false, [new LearnedPrefix("5.5.5.0/24", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch)])]
        };
        Assert.Equal(new[] { "1.1.1.1/32", "4.4.4.0/24", "8.8.8.0/24" }, AppRoutes.BuildUnion(document));
    }

    [Fact]
    public void Route_union_has_no_built_in_networks()
        => Assert.Empty(AppRoutes.BuildUnion(new AppsDocument()));

    [Fact]
    public void Route_union_never_routes_the_wireguard_endpoint_into_the_tunnel()
    {
        var document = new AppsDocument { ManualPrefixes = ["198.51.100.0/24", "8.8.8.0/24", "198.51.100.42/32"] };
        Assert.Equal(new[] { "8.8.8.0/24" }, AppRoutes.BuildUnion(document, "198.51.100.42"));
    }

    [Fact]
    public void Legacy_migration_does_not_add_a_default_app()
        => Assert.Empty(AppsDocumentJson.MigrateLegacy("", []).Apps);
```

Also in the existing legacy-migration test that asserts `BlackDesert64.exe` (around old line 70), pass an explicit app: `AppsDocumentJson.MigrateLegacy("...", [new WatchedApp("game.exe", null, true, [])])` and assert `"game.exe"`. Replace other `BlackDesert64.exe` test literals with `game.exe` and `C:\\Games\\BlackDesert64.exe` with `C:\\Games\\game.exe`.

Run: `dotnet test AppTunnel.sln -p:NuGetAudit=false` → new tests FAIL (built-in networks present, endpoint not excluded, default app added).

- [ ] **Step 2: Implement in `AppRouting.cs`**

Delete the whole `BdoServers` class and its XML comment. Replace `MigrateLegacy`, `NormalizeLearned`, `BuildRoutes`, `BuildUnion` with:

```csharp
    public static AppsDocument MigrateLegacy(string serversText, IEnumerable<WatchedApp> apps) =>
        Normalize(new AppsDocument { Apps = apps.ToList(), ManualPrefixes = ServerList.ParseValidEntries(serversText).ToList() });
```

```csharp
    private static LearnedPrefix? NormalizeLearned(LearnedPrefix prefix) =>
        ServerPrefix.TryNormalize(prefix.Prefix, out var normalized) ? prefix with { Prefix = normalized } : null;
```

```csharp
    public static IReadOnlyList<string> BuildRoutes(AppsDocument document, bool fullTunnel, string? endpointIp = null) =>
        fullTunnel ? FullTunnelPrefixes : BuildUnion(document, endpointIp);

    /// <summary>
    /// Manual prefixes plus the learned prefixes of enabled apps. A prefix that contains the WireGuard
    /// endpoint is skipped: routing the endpoint into its own tunnel would cut the tunnel.
    /// </summary>
    public static IReadOnlyList<string> BuildUnion(AppsDocument document, string? endpointIp = null)
    {
        var prefixes = new SortedSet<string>(StringComparer.Ordinal);
        void Add(string candidate)
        {
            if (!ServerPrefix.TryNormalize(candidate, out var value)) return;
            if (endpointIp is not null && RoutePlanner.Contains(value, endpointIp)) return;
            prefixes.Add(value);
        }
        foreach (var prefix in document.ManualPrefixes) Add(prefix);
        foreach (var app in document.Apps.Where(app => app.Enabled))
            foreach (var prefix in app.Prefixes) Add(prefix.Prefix);
        return prefixes.ToArray();
    }
```

- [ ] **Step 3: Update callers**

`WindowsServices.cs` (class `AppServices`), next to `ProfilePath`:

```csharp
    /// <summary>IPv4 address of the profile's [Peer] Endpoint, or null (no profile, or a hostname endpoint).</summary>
    public string? EndpointIp => File.Exists(ProfilePath) ? WireGuardProfile.GetEndpointHost(File.ReadAllText(ProfilePath)) : null;
```

`MainWindow.xaml.cs`:
- `AppRoutes.BuildRoutes(services.Apps, services.Settings.FullTunnel)` → `AppRoutes.BuildRoutes(services.Apps, services.Settings.FullTunnel, services.EndpointIp)`
- `AppRoutes.BuildUnion(services.Apps)` → `AppRoutes.BuildUnion(services.Apps, services.EndpointIp)`
- `var name = BdoServers.ChannelName(target.Ip, target.Port);` → `string? name = null;`
- `var name = BdoServers.ChannelName(connection.Ip, connection.Port) ?? "Servis";` → `var name = $"{connection.Ip}:{connection.Port}";`
- `var label = BdoServers.LabelFor(prefix) ?? (services.KnownServers.Contains(prefix) ? "Elle eklendi" : "Öğrenildi");` → `var label = services.KnownServers.Contains(prefix) ? "Elle eklendi" : "Öğrenildi";`

Read the code around each `name` use (old lines 686–712) and make sure a `null` channel name falls back to showing `IP:port` (no empty label).

- [ ] **Step 4: Build and test**

Run: `dotnet test AppTunnel.sln -p:NuGetAudit=false --verbosity minimal` → all pass.
Run: `git grep -n "BdoServers\|92\.5\.137" -- app` → only `CoreLogic.cs`, `WindowsServices.cs`, `App.xaml.cs` hits (Task 4).

- [ ] **Step 5: Commit**

```bash
git add -A app
git commit -m "refactor: drop built-in game networks; never route the endpoint into the tunnel"
```

---

### Task 4: Endpoint comes only from the profile

**Files:**
- Modify: `app/AppTunnel.Core/CoreLogic.cs` (`WireGuardProfile.GetEndpointHost` doc comment, new `GetEndpointName`, `TunnelCoordinator.StartAsync`)
- Modify: `app/AppTunnel.App/WindowsServices.cs` (`PhysicalAddressForEndpoint`)
- Modify: `app/AppTunnel.App/App.xaml.cs` (dry-run profile)
- Test: `app/AppTunnel.Tests/CoreLogicTests.cs`

**Interfaces:**
- Produces:
  - `WireGuardProfile.GetEndpointName(string text)` → raw host part of `Endpoint` (IP or hostname, without port), or `null`.
  - `TunnelCoordinator(ITunnelService tunnel, IRouteManager routes, IProfileStore profiles, Func<string, CancellationToken, Task<IPAddress[]>>? resolve = null)`; `StartAsync` throws `InvalidOperationException("Profilde [Peer] Endpoint satırı yok.")` **before** installing when there is no endpoint, and resolves hostnames to the first IPv4 address.

- [ ] **Step 1: Write failing tests**

```csharp
    [Theory]
    [InlineData("[Peer]\nEndpoint = vpn.example.com:51820\n", "vpn.example.com")]
    [InlineData("[Peer]\nEndpoint = 198.51.100.42:51820\n", "198.51.100.42")]
    [InlineData("[Peer]\nPublicKey = x\n", null)]
    public void Endpoint_name_is_read_from_profile(string profile, string? expected)
        => Assert.Equal(expected, WireGuardProfile.GetEndpointName(profile));

    [Fact]
    public async Task Tunnel_coordinator_resolves_hostname_endpoint()
    {
        var events = new List<string>();
        var profilePath = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(profilePath, "[Peer]\nEndpoint = vpn.example.com:51820\n");
            var coordinator = new TunnelCoordinator(new FakeTunnel(events), new FakeRoutes(events), new FakeProfiles(profilePath),
                (host, _) => Task.FromResult(new[] { IPAddress.Parse("203.0.113.7") }));
            await coordinator.StartAsync(CancellationToken.None);
            Assert.Equal(new[] { "install", "bypass:203.0.113.7" }, events);
        }
        finally { File.Delete(profilePath); }
    }

    [Fact]
    public async Task Tunnel_coordinator_refuses_profile_without_endpoint_before_installing()
    {
        var events = new List<string>();
        var profilePath = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(profilePath, "[Peer]\nPublicKey = x\n");
            var coordinator = new TunnelCoordinator(new FakeTunnel(events), new FakeRoutes(events), new FakeProfiles(profilePath));
            await Assert.ThrowsAsync<InvalidOperationException>(() => coordinator.StartAsync(CancellationToken.None));
            Assert.Empty(events);
        }
        finally { File.Delete(profilePath); }
    }
```

Add `using System.Net;` at the top of the test file if missing.

Run: `dotnet test AppTunnel.sln -p:NuGetAudit=false` → new tests FAIL (method/ctor missing).

- [ ] **Step 2: Implement in `CoreLogic.cs`**

Change the doc comment of `GetEndpointHost` to: `/// <summary>IPv4 address of the [Peer] Endpoint line (e.g. 198.51.100.42:51820 → 198.51.100.42); null for hostnames.</summary>`

Add next to it:

```csharp
    /// <summary>Host part of the [Peer] Endpoint line (IPv4 address or hostname), or null.</summary>
    public static string? GetEndpointName(string text)
    {
        foreach (var raw in text.Replace("\r", "").Split('\n'))
        {
            var line = raw.Trim();
            var equals = line.IndexOf('=');
            if (equals <= 0 || !line[..equals].Trim().Equals("Endpoint", StringComparison.OrdinalIgnoreCase)) continue;
            var value = line[(equals + 1)..].Trim();
            var colon = value.LastIndexOf(':');
            var host = (colon > 0 ? value[..colon] : value).Trim();
            return host.Length == 0 ? null : host;
        }
        return null;
    }
```

Replace `TunnelCoordinator` header and `StartAsync`/`StopAsync` with:

```csharp
public sealed class TunnelCoordinator(ITunnelService tunnel, IRouteManager routes, IProfileStore profiles,
    Func<string, CancellationToken, Task<IPAddress[]>>? resolve = null)
{
    private readonly Func<string, CancellationToken, Task<IPAddress[]>> resolveHost = resolve ?? Dns.GetHostAddressesAsync;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var path = await profiles.GetProfilePathAsync(cancellationToken) ?? throw new InvalidOperationException("Önce WireGuard profili ekleyin.");
        var text = await File.ReadAllTextAsync(path, cancellationToken);
        var endpoint = WireGuardProfile.GetEndpointHost(text) ?? await ResolveIpv4Async(WireGuardProfile.GetEndpointName(text), cancellationToken);
        await tunnel.InstallAsync(path, cancellationToken);
        await routes.AddEndpointBypassAsync(endpoint, cancellationToken);
    }

    private async Task<string> ResolveIpv4Async(string? host, CancellationToken cancellationToken)
    {
        if (host is null) throw new InvalidOperationException("Profilde [Peer] Endpoint satırı yok.");
        var addresses = await resolveHost(host, cancellationToken);
        return addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)?.ToString()
            ?? throw new InvalidOperationException($"Endpoint adı IPv4 adresine çözülemedi: {host}");
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await routes.RemoveOwnedRoutesAsync(cancellationToken);
        await tunnel.UninstallAsync("AppTunnel", cancellationToken);
    }
```

(`System.Net` and `System.Net.Sockets` are already imported in `CoreLogic.cs`; add them if the build says otherwise.)

- [ ] **Step 3: Remove the remaining hard-coded endpoint**

`WindowsServices.cs` `PhysicalAddressForEndpoint`: change `var endpoint = "92.5.137.228";` to `string? endpoint = null;`, and after the profile-reading loop add `if (endpoint is null) { Log("Profilde IPv4 Endpoint yok; doğrudan yol ölçümü atlandı."); return null; }`. Replace the comment "The game target may now resolve through AppTunnel." with "The app's target may now resolve through AppTunnel."

`App.xaml.cs` dry-run profile: `Endpoint = 92.5.137.228:51820` → `Endpoint = 198.51.100.1:51820` (RFC 5737 documentation address).

- [ ] **Step 4: Build and test**

Run: `dotnet test AppTunnel.sln -p:NuGetAudit=false --verbosity minimal` → all pass.
Run: `git grep -n "92\.5\.137" -- app` → no output.

- [ ] **Step 5: Commit**

```bash
git add -A app
git commit -m "fix: read the WireGuard endpoint only from the profile; resolve hostnames"
```

---

### Task 5: Generic UI text, empty defaults, example app list

**Files:**
- Modify: `app/AppTunnel.App/MainWindow.xaml`, `MainWindow.xaml.cs`, `WindowsServices.cs`
- Create: `examples/apps/black-desert.json`
- Test: `app/AppTunnel.Tests/CoreLogicTests.cs` (example file parses)

**Interfaces:**
- Consumes: `AppsDocumentJson.Deserialize(string json)`.
- Produces: `AppSettings.ProcessNames` default `[]`; empty watched-app list on first run.

- [ ] **Step 1: Write the failing test**

```csharp
    [Fact]
    public void Example_app_list_parses_and_contains_only_valid_prefixes()
    {
        var root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "AppTunnel.sln"))) root = Path.GetDirectoryName(root);
        Assert.NotNull(root);
        var document = AppsDocumentJson.Deserialize(File.ReadAllText(Path.Combine(root!, "examples", "apps", "black-desert.json")));
        Assert.Contains(document.Apps, app => app.ExeName == "BlackDesert64.exe");
        Assert.NotEmpty(document.ManualPrefixes);
    }
```

Run: `dotnet test AppTunnel.sln -p:NuGetAudit=false` → FAILS (file missing).

- [ ] **Step 2: Create `examples/apps/black-desert.json`**

Built from the prefixes of the removed `BdoServers.BuiltIn` (the import feature reads this format):

```json
{
  "Apps": [
    { "ExeName": "BlackDesert64.exe", "FullPath": null, "Enabled": true, "Prefixes": [] }
  ],
  "ManualPrefixes": [
    "123.253.173.0/24", "45.223.26.0/24", "103.97.48.0/24", "54.150.104.0/24", "13.115.152.0/24",
    "104.237.62.0/24", "23.215.2.0/24", "2.17.251.0/24", "23.73.2.0/24"
  ],
  "LastGameServerIp": null,
  "LastGameServerPort": 0
}
```

- [ ] **Step 3: Replace UI strings and defaults**

`MainWindow.xaml`:
- `Text="BDO TUNNEL"` → `Text="APPTUNNEL"`
- `Text="Black Desert için Frankfurt tüneli"` → `Text="Seçtiğin uygulamalar için kendi WireGuard tünelin"`
- comment `TR → Frankfurt rotası` → `istemci → sunucu rotası`

`MainWindow.xaml.cs`:
- Remove the two `new WatchedApp("BlackDesert64.exe", ...)` / `new WatchedApp("BDO Regional Launcher Helper.exe", ...)` entries (around old line 66): demo data uses `new WatchedApp("Discord.exe", @"C:\Users\Demo\AppData\Local\Discord\app\Discord.exe", true, [])`.
- `"BDO sunucuları Frankfurt üzerinden yönlendiriliyor."` → `"Uygulama ağları tünele yönlendiriliyor."`; the not-connected branch starting `"Oyunu açmadan önce BAĞLAN` → `"Uygulamayı açmadan önce BAĞLAN'a bas."` (read the full original string and keep any trailing sentence that is not game-specific).
- `"BDO Tunnel · Tünelde"` → `"AppTunnel · Tünelde"`; `"BDO Tunnel · Bağlı değil"` → `"AppTunnel · Bağlı değil"`; `tray.Text = "BDO Tunnel";` → `tray.Text = "AppTunnel";`
- `"3/4 BDO sunucu rotaları ekleniyor…"` → `"3/4 Uygulama rotaları ekleniyor…"`
- Demo checks `app.ExeName.Equals("BlackDesert64.exe", ...)` → `"Discord.exe"`.
- Empty-state text `"BlackDesert64.exe dahil izlenecek uygul…"` → `"İzlemek istediğin uygulamayı ekle: çalışan bir programı seç ya da .exe dosyasını bul."`
- ServerCount text `"(yerleşik BDO ağları her zaman eklidi…)"` → remove the parenthesised part.

`WindowsServices.cs`:
- `public List<string> ProcessNames { get; set; } = ["BlackDesert64.exe"];` → `= [];`
- `Settings.ProcessNames ??= ["BlackDesert64.exe"];` → `Settings.ProcessNames ??= [];`
- In the two `AppsDocumentJson.MigrateLegacy(..., [new WatchedApp("BlackDese…", …)])` calls pass `[]`.
- Delete `if (Apps.Apps.Count == 0) Apps.Apps.Add(new WatchedApp("BlackDesert64.exe", null, true, []));`.

Then: `git grep -n -i "black ?desert\|blackdesert\|pearl abyss\|frankfurt\|\bbdo\b\|oyun" -- app` → only test-neutral words; reword any remaining "oyun" UI string to "uygulama".

- [ ] **Step 4: Build, test, smoke-run demo**

Run: `dotnet test AppTunnel.sln -p:NuGetAudit=false --verbosity minimal` → all pass.
Run: `dotnet run --project app/AppTunnel.App -- --demo-data --dry-run-fake-profile` (`--demo-data` implies dry-run) and check the window title, empty state and Discord demo row. Take `docs/screenshots/main.png` for Task 8.

- [ ] **Step 5: Commit and open PR 2**

```bash
git add -A app examples
git commit -m "feat: generic AppTunnel UI; ship the game list as an importable example"
```

PR 2 title: "Generalise the Windows client as AppTunnel". Body: summary of Tasks 2–5, test output, screenshot.

---

### Task 6: Server config (`lib.sh`) and generic WireGuard scripts

**Files:**
- Create: `server/lib.sh`, `server/test_lib.sh`
- Modify (rewrite): `server/setup.sh`, `server/add-peer.sh`, `server/list-peers.sh`, `server/remove-peer.sh`, `server/uninstall.sh`

**Interfaces:**
- Produces (from `apptunnel_load` in `server/lib.sh`): `APPTUNNEL_ENV`, `PUBLIC_ENDPOINT`, `WAN_IFACE`, `WG_IFACE`, `WG_SUBNET`, `WG_PORT`, `WG_NET` (first three octets, e.g. `10.66.66`), `WG_SERVER_IP`, `WG_DIR`, `WG_CONF`, `WG_KEY`, `CLIENT_DIR`, `DISABLED_DIR`, `SYSCTL_FILE`, `FORWARD_STATE`; function `apptunnel_require_endpoint`.

- [ ] **Step 1: Write the failing test `server/test_lib.sh`**

```bash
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

exit $fail
```

Run: `bash server/test_lib.sh` → FAILS (`lib.sh` missing).

- [ ] **Step 2: Create `server/lib.sh`**

```bash
#!/usr/bin/env bash
# Shared settings for the AppTunnel server scripts. Source it; do not run it.
# Values come from $APPTUNNEL_ENV (default /etc/apptunnel/apptunnel.env); see server/README.md.

APPTUNNEL_ENV=${APPTUNNEL_ENV:-/etc/apptunnel/apptunnel.env}

apptunnel_load() {
  if [[ -f $APPTUNNEL_ENV ]]; then
    # shellcheck disable=SC1090
    source "$APPTUNNEL_ENV"
  fi
  WG_IFACE=${WG_IFACE:-wg-apptunnel}
  WG_SUBNET=${WG_SUBNET:-10.66.66.0/24}
  WG_PORT=${WG_PORT:-51820}
  WAN_IFACE=${WAN_IFACE:-$(ip -o -4 route show default 2>/dev/null | awk '{print $5; exit}')}
  if [[ ! $WG_SUBNET =~ ^([0-9]{1,3}\.[0-9]{1,3}\.[0-9]{1,3})\.0/24$ ]]; then
    echo "WG_SUBNET must be an IPv4 /24 ending in .0 (got: $WG_SUBNET)" >&2
    return 1
  fi
  WG_NET=${BASH_REMATCH[1]}
  WG_SERVER_IP="$WG_NET.1"
  if [[ -z $WAN_IFACE ]]; then
    echo "Could not detect the internet-facing interface; set WAN_IFACE in $APPTUNNEL_ENV" >&2
    return 1
  fi
  WG_DIR=/etc/wireguard
  WG_CONF="$WG_DIR/$WG_IFACE.conf"
  WG_KEY="$WG_DIR/$WG_IFACE.key"
  CLIENT_DIR="$WG_DIR/apptunnel-clients"
  DISABLED_DIR="$WG_DIR/apptunnel-disabled"
  SYSCTL_FILE=/etc/sysctl.d/99-apptunnel.conf
  FORWARD_STATE="$WG_DIR/$WG_IFACE.ip-forward-original"
}

apptunnel_require_endpoint() {
  if [[ -z ${PUBLIC_ENDPOINT:-} ]]; then
    echo "PUBLIC_ENDPOINT is not set. Put PUBLIC_ENDPOINT=<public IP or hostname> in $APPTUNNEL_ENV" >&2
    return 1
  fi
}

apptunnel_require_root() {
  if [[ $EUID -ne 0 ]]; then echo "Run this script with sudo." >&2; exit 1; fi
}
```

Run: `bash server/test_lib.sh` → three `ok` lines, exit 0.

- [ ] **Step 3: Rewrite `server/setup.sh`**

```bash
#!/usr/bin/env bash
# Installs the AppTunnel WireGuard server. Usage: sudo ./setup.sh <public IP or hostname>
set -euo pipefail
HERE="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
# shellcheck source=server/lib.sh
source "$HERE/lib.sh"
apptunnel_require_root

if [[ ! -f $APPTUNNEL_ENV ]]; then
  [[ $# -eq 1 ]] || { echo "Usage: sudo $0 <public IP or hostname> (first run creates $APPTUNNEL_ENV)" >&2; exit 2; }
  install -d -m 0755 "$(dirname "$APPTUNNEL_ENV")"
  printf 'PUBLIC_ENDPOINT=%s\n# WAN_IFACE=eth0\n# WG_IFACE=wg-apptunnel\n# WG_SUBNET=10.66.66.0/24\n# WG_PORT=51820\n' "$1" > "$APPTUNNEL_ENV"
  chmod 644 "$APPTUNNEL_ENV"
fi
apptunnel_load
apptunnel_require_endpoint
command -v apt-get >/dev/null || { echo "This script is for Ubuntu/Debian (apt-get required)." >&2; exit 1; }

export DEBIAN_FRONTEND=noninteractive
apt-get update
apt-get install -y wireguard-tools qrencode
if [[ -e $SYSCTL_FILE ]] && ! grep -Fxq 'net.ipv4.ip_forward=1' "$SYSCTL_FILE"; then
  echo "$SYSCTL_FILE exists with different content; leaving it unchanged." >&2
  exit 1
fi
install -d -m 0700 "$WG_DIR"
if [[ ! -s $WG_KEY ]]; then umask 077; wg genkey > "$WG_KEY"; fi
chmod 600 "$WG_KEY"
SERVER_PUBLIC=$(wg pubkey < "$WG_KEY")

I=$WG_IFACE W=$WAN_IFACE
RULES=(
  "INPUT -p udp --dport $WG_PORT -j ACCEPT"
  "INPUT -i $I -j DROP"
  "INPUT -i $I -p icmp -d $WG_SERVER_IP -j ACCEPT"
  "FORWARD -i $I -o $W -j ACCEPT"
  "FORWARD -i $W -o $I -m state --state RELATED,ESTABLISHED -j ACCEPT"
  "FORWARD -i $I -p tcp -m multiport --dports 25,465,587 -j DROP"
  "FORWARD -i $I -d 10.0.0.0/8 -j DROP"
  "FORWARD -i $I -d 172.16.0.0/12 -j DROP"
  "FORWARD -i $I -d 192.168.0.0/16 -j DROP"
  "FORWARD -i $I -d 169.254.0.0/16 -j DROP"
  "FORWARD -i $I -d 100.64.0.0/10 -j DROP"
  "-t nat POSTROUTING -s $WG_SUBNET -o $W -j MASQUERADE"
  "-t mangle FORWARD -i $I -p tcp --tcp-flags SYN,RST SYN -j TCPMSS --clamp-mss-to-pmtu"
  "-t mangle FORWARD -o $I -p tcp --tcp-flags SYN,RST SYN -j TCPMSS --clamp-mss-to-pmtu"
)
rule_cmd() { # $1 = -I|-D, $2 = rule. "-t nat CHAIN ..." becomes "iptables -t nat -I CHAIN ..."
  local action=$1 rule=$2
  if [[ $rule == "-t "* ]]; then
    local rest=${rule#-t }
    local table=${rest%% *}
    echo "iptables -t $table $action ${rest#* }"
  else
    echo "iptables $action $rule"
  fi
}
POSTUP="" POSTDOWN=""
for r in "${RULES[@]}"; do POSTUP+="$(rule_cmd -I "$r"); "; done
for (( i=${#RULES[@]}-1; i>=0; i-- )); do POSTDOWN+="$(rule_cmd -D "${RULES[$i]}"); "; done

if [[ -e $WG_CONF ]]; then
  echo "$WG_CONF already exists; keeping it (and its peers) unchanged."
else
  umask 077
  cat > "$WG_CONF" <<EOF
[Interface]
Address = $WG_SERVER_IP/24
ListenPort = $WG_PORT
PrivateKey = $(cat "$WG_KEY")
MTU = 1380
PostUp = ${POSTUP%; }
PostDown = ${POSTDOWN%; }
EOF
  chmod 600 "$WG_CONF"
fi

install -d -m 0755 /etc/sysctl.d
if [[ ! -e $FORWARD_STATE ]]; then sysctl -n net.ipv4.ip_forward > "$FORWARD_STATE"; chmod 600 "$FORWARD_STATE"; fi
if [[ ! -e $SYSCTL_FILE ]]; then printf '# Managed by AppTunnel\nnet.ipv4.ip_forward=1\n' > "$SYSCTL_FILE"; chmod 644 "$SYSCTL_FILE"; fi
sysctl -w net.ipv4.ip_forward=1 >/dev/null
systemctl enable --now "wg-quick@$WG_IFACE"
printf 'WireGuard server public key: %s\n' "$SERVER_PUBLIC"
systemctl --no-pager --full status "wg-quick@$WG_IFACE"
wg show "$WG_IFACE"
```

Note on `rule_cmd`: for `"-t nat POSTROUTING …"` it must print `iptables -t nat -I POSTROUTING …`. Verify in Step 6.

- [ ] **Step 4: Rewrite `server/add-peer.sh`**

Same logic as today with config values:

```bash
#!/usr/bin/env bash
# Adds a client. Usage: sudo ./add-peer.sh <name>   (prints the client profile)
set -euo pipefail
HERE="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
# shellcheck source=server/lib.sh
source "$HERE/lib.sh"
apptunnel_require_root
apptunnel_load
apptunnel_require_endpoint
if [[ $# -ne 1 || ! $1 =~ ^[a-z0-9_-]{1,32}$ ]]; then echo "Usage: sudo $0 <name> (1-32 of a-z 0-9 _ -)" >&2; exit 2; fi
NAME=$1
[[ -f $WG_CONF ]] || { echo "Run setup.sh first." >&2; exit 1; }
install -d -m 0700 "$CLIENT_DIR"
if grep -Fxq "# $NAME" "$WG_CONF" || [[ -e "$CLIENT_DIR/$NAME.conf" || -e "$DISABLED_DIR/$NAME.peer" ]]; then echo "Name already in use." >&2; exit 1; fi

NET_RE=${WG_NET//./\\.}
USED=$({ grep -hEo "AllowedIPs[[:space:]]*=[[:space:]]*$NET_RE\.[0-9]+/32" "$WG_CONF"; grep -hEo "AllowedIPs[[:space:]]*=[[:space:]]*$NET_RE\.[0-9]+/32" "$DISABLED_DIR"/*.peer 2>/dev/null || true; } | grep -Eo '[0-9]+/32$' | cut -d/ -f1 || true)
HOST=
for candidate in $(seq 2 254); do
  if ! grep -qx "$candidate" <<< "$USED"; then HOST=$candidate; break; fi
done
[[ -n $HOST ]] || { echo "No free client address left." >&2; exit 1; }

umask 077
PRIVATE=$(wg genkey)
PUBLIC=$(printf '%s' "$PRIVATE" | wg pubkey)
PSK=$(wg genpsk)
SERVER_PUBLIC=$(wg show "$WG_IFACE" public-key)
CLIENT_TMP=$(mktemp); PEER_TMP=$(mktemp)
trap 'rm -f "$CLIENT_TMP" "$PEER_TMP"' EXIT
cat > "$CLIENT_TMP" <<EOF
[Interface]
PrivateKey = $PRIVATE
Address = $WG_NET.$HOST/32
MTU = 1380
Table = off

[Peer]
PublicKey = $SERVER_PUBLIC
PresharedKey = $PSK
Endpoint = $PUBLIC_ENDPOINT:$WG_PORT
AllowedIPs = 0.0.0.0/0
PersistentKeepalive = 25
EOF
cat > "$PEER_TMP" <<EOF
# $NAME
[Peer]
PublicKey = $PUBLIC
PresharedKey = $PSK
AllowedIPs = $WG_NET.$HOST/32
EOF
cat "$PEER_TMP" >> "$WG_CONF"
chmod 600 "$WG_CONF"
if ! wg-quick strip "$WG_IFACE" | wg syncconf "$WG_IFACE" /dev/stdin; then
  sed -i "\\|^# $NAME$|,\\|^AllowedIPs = $WG_NET.$HOST/32$|d" "$WG_CONF"
  echo "Could not apply the peer to the live interface; server config rolled back." >&2
  exit 1
fi
install -m 0600 "$CLIENT_TMP" "$CLIENT_DIR/$NAME.conf"
cat "$CLIENT_DIR/$NAME.conf"
```

- [ ] **Step 5: Rewrite `list-peers.sh`, `remove-peer.sh`, `uninstall.sh`**

Each starts with:

```bash
#!/usr/bin/env bash
set -euo pipefail
HERE="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
# shellcheck source=server/lib.sh
source "$HERE/lib.sh"
apptunnel_require_root
apptunnel_load
```

and then keeps today's body with these substitutions: `/etc/wireguard/wg-bdo.conf` → `$WG_CONF`; `wg-bdo` (interface/service) → `$WG_IFACE` (quoted, e.g. `"wg-quick@$WG_IFACE"`); `/etc/wireguard/bdo-clients` → `$CLIENT_DIR`; `/etc/wireguard/bdo-disabled` → `$DISABLED_DIR`; `/etc/wireguard/server-bdo.key` → `$WG_KEY`; `/etc/sysctl.d/99-wg-bdo.conf` → `$SYSCTL_FILE`; `wg-bdo.ip-forward-original` → `$FORWARD_STATE`; `mktemp /etc/wireguard/wg-bdo.XXXXXX` → `mktemp "$WG_DIR/$WG_IFACE.XXXXXX"`; `'# Managed by BDO Tunnel'` → `'# Managed by AppTunnel'`. Translate Turkish messages to English (e.g. "Eş kaldırıldı" → "Peer removed", "(adsız)" → "(unnamed)", "engelli" → "disabled", header `Name\tIP\tLast handshake\tReceived bytes\tSent bytes`). `uninstall.sh` additionally removes `$APPTUNNEL_ENV` only when passed `--purge`.

- [ ] **Step 6: Verify**

Run: `bash server/test_lib.sh` → all ok.
Run: `for f in server/*.sh; do bash -n "$f"; done` → no output.
Run (needs shellcheck; in CI if not local): `shellcheck -x server/*.sh` → no findings.
Dry check of the generated firewall lines without root:

```bash
APPTUNNEL_ENV=/dev/null WAN_IFACE=eth0 bash -c 'source server/lib.sh; apptunnel_load; sed -n "/^I=\$WG_IFACE/,/^for (( i/p" server/setup.sh > /tmp/r.sh; source /tmp/r.sh; echo "$POSTUP"' | tr ';' '\n' | grep -E "nat -I POSTROUTING|25,465,587"
```
Expected: one `iptables -t nat -I POSTROUTING -s 10.66.66.0/24 -o eth0 -j MASQUERADE` line and one SMTP DROP line.

- [ ] **Step 7: Commit**

```bash
git add server/lib.sh server/test_lib.sh server/*.sh
git commit -m "feat(server): one config file, auto WAN interface, generic WireGuard scripts"
```

---

### Task 7: Rename the proxy, read its address from config, remove the monitor

**Files:**
- Rename: `server/proxy/bdo-tcp-proxy.py` → `server/proxy/apptunnel-tcp-proxy.py`
- Modify: `server/proxy/apptunnel-tcp-proxy.py` (docstring, `LISTEN_HOST`), `server/proxy/test_proxy.py`, `server/proxy/setup-proxy.sh`, `server/proxy/proxy-status.sh`, `server/proxy/remove-proxy.sh`
- Delete: `server/monitor/` (whole directory; it lives on the `bdo` branch)

**Interfaces:**
- Consumes: `apptunnel_load` (`WG_IFACE`, `WG_SERVER_IP`).
- Produces: env var `APPTUNNEL_PROXY_HOST` read by the proxy (default `10.66.66.1`); service `apptunnel-tcp-proxy.service`; system user `apptunnel-proxy`; install dir `/opt/apptunnel-proxy`.

- [ ] **Step 1: Failing test**

In `server/proxy/test_proxy.py` replace every `with_name("bdo-tcp-proxy.py")` with `with_name("apptunnel-tcp-proxy.py")` and module names `bdo_proxy*` with `apptunnel_proxy*`; add:

```python
class ListenAddressTests(unittest.TestCase):
    def test_listen_host_comes_from_environment(self):
        import os
        source = pathlib.Path(__file__).with_name("apptunnel-tcp-proxy.py")
        os.environ["APPTUNNEL_PROXY_HOST"] = "10.77.0.1"
        try:
            spec = importlib.util.spec_from_file_location("apptunnel_proxy_env", source)
            proxy = importlib.util.module_from_spec(spec)
            spec.loader.exec_module(proxy)
            self.assertEqual(proxy.LISTEN_HOST, "10.77.0.1")
        finally:
            del os.environ["APPTUNNEL_PROXY_HOST"]
```

Run: `python -m unittest discover -s server/proxy -v` → FAILS (file not found).

- [ ] **Step 2: Rename and implement**

```bash
git mv server/proxy/bdo-tcp-proxy.py server/proxy/apptunnel-tcp-proxy.py
```

In the proxy: docstring → `"""Transparent split-TCP proxy for AppTunnel WireGuard clients."""`; `LISTEN_HOST = "10.66.66.1"` → `LISTEN_HOST = os.environ.get("APPTUNNEL_PROXY_HOST", "10.66.66.1")` (add `import os` if missing).

`setup-proxy.sh`: source `lib.sh` from `"$BASE/../lib.sh"`, `apptunnel_require_root`, `apptunnel_load`; replace `/opt/bdo-proxy` → `/opt/apptunnel-proxy`, user `bdoproxy` → `apptunnel-proxy`, marker `/var/lib/bdo-proxy-user-created` → `/var/lib/apptunnel-proxy-user-created`, `/run/bdo-proxy-*-owned` → `/run/apptunnel-proxy-*-owned`, file/service names → `apptunnel-tcp-proxy`. Because the unit is written with a quoted heredoc today, switch to an unquoted heredoc and escape `$` where the shell must not expand it; substitute `wg-bdo` → `$WG_IFACE` and add under `[Service]`: `Environment=APPTUNNEL_PROXY_HOST=$WG_SERVER_IP`. `Description=AppTunnel split-TCP proxy`. Final echo: `AppTunnel proxy installed and started.`

`proxy-status.sh` and `remove-proxy.sh`: same renames; source `lib.sh` + `apptunnel_load` for `$WG_IFACE`.

- [ ] **Step 3: Remove the monitor from master**

```bash
git rm -r server/monitor
```

- [ ] **Step 4: Verify**

Run: `python -m unittest discover -s server/proxy -v` → OK.
Run: `for f in server/proxy/*.sh; do bash -n "$f"; done` and `shellcheck -x server/proxy/*.sh` → clean.
Run: `git grep -n -i "bdo" -- server` → no output.

- [ ] **Step 5: Commit and open PR 3**

```bash
git add -A server
git commit -m "feat(server): AppTunnel proxy naming and config; monitor moves to the bdo branch"
```

PR 3 title: "Generic server: config file, auto interface, AppTunnel proxy". Body notes: existing BDO servers keep running from the `bdo` branch; nothing on a live server changes until someone runs the new scripts.

---

### Task 8: Docs, packaging and CI

**Files:**
- Rewrite: `README.md` (English), create `README.tr.md`
- Modify: `KURULUM.txt`, `server/README.md`, `docs/diger-uygulamalar.md` → `docs/usage.md` (git mv; English), `CHANGELOG.md`, `CONTRIBUTING.md`, `SECURITY.md`, `.github/pull_request_template.md`, `.github/CODEOWNERS` (only if it names BDO), `tools/make-package.ps1`, `.github/workflows/ci.yml`
- Delete: `dist/servers.txt`, `servers.txt` (game server lists; the example JSON replaces them)
- Replace: `docs/screenshots/*` with demo-mode screenshots from Task 5

- [ ] **Step 1: CI first (it enforces the rest)**

Replace `.github/workflows/ci.yml` with:

```yaml
name: CI

on:
  push:
    branches: [master]
  pull_request:

permissions:
  contents: read

jobs:
  client:
    name: Windows client (.NET 10)
    runs-on: windows-latest
    steps:
      - uses: actions/checkout@<SHA of actions/checkout v4> # v4
      - uses: actions/setup-dotnet@<SHA of actions/setup-dotnet v4> # v4
        with:
          dotnet-version: 10.0.x
      - name: Test
        run: dotnet test AppTunnel.sln -p:NuGetAudit=false --verbosity minimal
      - name: Build (Release)
        run: dotnet build app/AppTunnel.App/AppTunnel.App.csproj -c Release -p:NuGetAudit=false --verbosity minimal

  server:
    name: Server tools
    runs-on: ubuntu-latest
    steps:
      - uses: actions/checkout@<SHA of actions/checkout v4> # v4
      - uses: actions/setup-python@<SHA of actions/setup-python v5> # v5
        with:
          python-version: "3.12"
      - name: Proxy tests
        run: python -m unittest discover -s server/proxy -v
      - name: lib.sh tests
        run: bash server/test_lib.sh
      - name: ShellCheck
        run: shellcheck -x server/*.sh server/proxy/*.sh

  generic:
    name: No game or personal constants
    runs-on: ubuntu-latest
    steps:
      - uses: actions/checkout@<SHA of actions/checkout v4> # v4
      - name: Forbidden words
        run: |
          if git grep -n -I -i -E "blackdesert|black desert|pearl abyss|frankfurt|oracle|92\.5\.137\.228|\bbdo\b|bdotunnel" -- . \
               ':!CHANGELOG.md' ':!docs/superpowers/**' ':!examples/apps/black-desert.json' ':!README.md' ':!README.tr.md' ':!.github/workflows/ci.yml'; then
            echo "Game-specific or personal constants found (see above)."; exit 1
          fi
          for f in README.md README.tr.md; do
            n=$(grep -c -i -E "bdo|black desert" "$f" || true)
            [ "$n" -le 1 ] || { echo "$f: only one History line may mention the BDO build ($n found)"; exit 1; }
          done
```

Resolve each `<SHA …>` with `gh api repos/actions/checkout/git/ref/tags/v4 --jq .object.sha` (dereference annotated tags via `gh api repos/<owner>/<repo>/git/tags/<sha> --jq .object.sha` until `.object.type == "commit"`), and write the real 40-char SHA. Note: `NuGetAudit=false` is kept because restore runs with offline sources in this project (see CONTRIBUTING); do not remove it here.

Run locally what is possible: `bash server/test_lib.sh`; the forbidden-words command (it should list only doc files you are about to change in Step 2).

- [ ] **Step 2: Rewrite README.md (English)**

Sections, in this order:
1. `# AppTunnel` + one line: "Self-hosted, per-app WireGuard split tunnel for Windows: pick an app, AppTunnel learns the servers it talks to and routes only those through your own server."
2. Screenshot `docs/screenshots/main.png`.
3. **How it works** — Mermaid:
   ```mermaid
   flowchart LR
     A[Watched app] -->|connections| L[Learner]
     L -->|IPv4 prefixes| R[OS routes]
     R -->|only learned prefixes| W[WireGuard tunnel]
     W --> S[Your Ubuntu server]
     S -->|optional split-TCP relay| I[Internet]
     A -.->|everything else| D[Direct route]
   ```
   plus 4–5 sentences: learning, route diff without breaking live connections, endpoint bypass route, full-tunnel switch.
4. **Quick start** — server: `sudo ./server/setup.sh <public-ip-or-hostname>`, open UDP 51820 in the cloud firewall, `sudo ./server/add-peer.sh alice`; optional `sudo ./server/proxy/setup-proxy.sh`. Client: download `AppTunnel.exe` from Releases, run as admin, *Profil ekle*, *Uygulamalar* → pick app, *BAĞLAN*. Mention `examples/apps/*.json` import.
5. **Limits (honest)** — does not lower RTT; benefit is routing and split-TCP; IPv4 only; Windows client only; exe unsigned → verify SHA-256 (`Get-FileHash AppTunnel.exe -Algorithm SHA256`).
6. **How it differs** — fixed SOCKS/proxy tools vs. learning the app's servers and using your own WireGuard server.
7. **Security** — profiles contain private keys; server drops private ranges and SMTP; proxy listens only on the tunnel address; see SECURITY.md.
8. **Development** — `dotnet test AppTunnel.sln`, `python -m unittest discover -s server/proxy`, `bash server/test_lib.sh`.
9. **History** — exactly one line: "AppTunnel started as BDO Tunnel, a build for one game; that build lives on the [`bdo` branch](../../tree/bdo)."
10. License MIT.

`README.tr.md`: same structure in Turkish, with its own single History line.

- [ ] **Step 3: Remaining docs and packaging**

- `docs/diger-uygulamalar.md` → `git mv` to `docs/usage.md`; English; generic examples (Discord, a game, a work tool); explain import/export of `apps.json`.
- `server/README.md`: config table (`PUBLIC_ENDPOINT`, `WAN_IFACE`, `WG_IFACE`, `WG_SUBNET`, `WG_PORT`), commands, firewall note "open UDP `WG_PORT` in your provider's firewall/security list".
- `KURULUM.txt`: Turkish quick guide for non-technical users with AppTunnel names; no game names.
- `CHANGELOG.md`: new top entry `## v8.0.0 — AppTunnel` listing: rename, no built-in networks (example JSON), endpoint only from profile + hostname support, server config file + auto WAN interface, SMTP egress block, monitor moved to `bdo` branch.
- `CONTRIBUTING.md`, `SECURITY.md`, `.github/pull_request_template.md`, `.github/CODEOWNERS`: replace names; SECURITY keeps the private-report instructions.
- `tools/make-package.ps1`: `BdoTunnel` → `AppTunnel` (paths, exe, zip `AppTunnel-<name>.zip`, temp dir names); drop `dist/servers.txt` from the package and include `examples/apps` instead.
- `git rm dist/servers.txt servers.txt`.

- [ ] **Step 4: Verify**

Run the forbidden-words block from CI locally (Git Bash) → no output, exit 0.
Run: `dotnet test AppTunnel.sln -p:NuGetAudit=false`, `python -m unittest discover -s server/proxy`, `bash server/test_lib.sh` → pass.
Preview README rendering on GitHub after pushing the branch (Mermaid renders).

- [ ] **Step 5: Commit and open PR 4**

```bash
git add -A
git commit -m "docs: AppTunnel README (EN/TR), usage guide, packaging; CI: shellcheck, pinned actions, generic check"
```

---

### Task 9: Rename the repository, release v8.0.0, archive the dev repo

No code. Each step is an outward-facing action — confirm with the owner before running.

- [ ] **Step 1: Rename and describe**

```bash
gh repo rename apptunnel --repo mrttkan/bdo-tunnel --yes
gh repo edit mrttkan/apptunnel --description "Self-hosted per-app WireGuard split tunnel for Windows — learns the servers an app uses and routes only those through your own server (split-TCP relay included)." \
  --remove-topic black-desert-online --remove-topic oracle-cloud \
  --add-topic windows --add-topic per-app-vpn --add-topic self-hosted-vpn
git remote set-url origin https://github.com/mrttkan/apptunnel.git
```

Check: `gh api repos/mrttkan/bdo-tunnel --jq .full_name` → `mrttkan/apptunnel` (redirect works).

- [ ] **Step 2: Build and release**

```powershell
dotnet publish app/AppTunnel.App/AppTunnel.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:NuGetAudit=false -o artifacts/release
Get-FileHash artifacts/release/AppTunnel.exe -Algorithm SHA256
```

```bash
gh release create v8.0.0 artifacts/release/AppTunnel.exe --repo mrttkan/apptunnel --title "AppTunnel v8.0.0" \
  --notes "First general release (formerly BDO Tunnel). SHA-256: <hash from Get-FileHash>. The BDO build stays at tag v7-bdo on the bdo branch."
```

Check that release `v7` (BDO) is still listed and downloadable.

- [ ] **Step 3: Archive the private dev repo and update local notes**

```bash
gh repo archive mrttkan/bdo-tunnel-dev --yes
```

Update `C:\Users\PC\Desktop\AiAgents\AGENTS.md` folder list (`Projeler\apptunnel` — public `mrttkan/apptunnel`, default branch `master`; `Projeler\bdo-tunnel` — archived dev repo) and the `bdo-tunnel` memory note.

- [ ] **Step 4: Final acceptance (spec "Acceptance")**

- CI green on `master` (all three jobs).
- Owner: `setup.sh` on a fresh Ubuntu VM with only the public address → `add-peer.sh test` → profile imports and connects in the AppTunnel client.
- `git checkout v7-bdo && dotnet build BdoTunnel.sln -p:NuGetAudit=false` builds the unchanged BDO client.
