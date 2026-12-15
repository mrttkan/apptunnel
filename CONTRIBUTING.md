# Contributing

Thanks for helping improve AppTunnel. `master` is protected: every change goes through a pull request that passes CI and is reviewed by the owner. Project layout and conventions are summarised in [AGENTS.md](AGENTS.md).

## Workflow

1. Create a branch from `master`: `feat/…`, `fix/…` or `docs/…`.
2. Keep changes focused. One topic per pull request.
3. Run the tests locally before pushing:
   ```powershell
   dotnet test AppTunnel.sln -p:NuGetAudit=false
   python -m unittest discover -s server/proxy -v   # relay tests need Linux
   bash server/test_lib.sh
   shellcheck -x server/*.sh server/proxy/*.sh
   cd server/proxy-rs && cargo fmt --check && cargo test --locked   # if the Rust proxy changed
   ```
4. For UI changes, check the app with the safe build, which needs no admin rights and changes no routes:
   ```powershell
   dotnet build app/AppTunnel.App/AppTunnel.App.csproj -c DryRun -p:NuGetAudit=false
   app/AppTunnel.App/bin/DryRun/net10.0-windows/AppTunnel.exe --demo-data
   ```
5. Open a pull request, describe what changed and how you verified it, and add an entry to [CHANGELOG.md](CHANGELOG.md).

## Ground rules

- **Never commit WireGuard profiles (`*.conf`), keys or tokens.** `.gitignore` excludes profiles. Double-check before pushing.
- The client uses only the .NET BCL and Windows APIs. Don't add third-party NuGet packages to the app (the test project may use xUnit).
- Server scripts must stay scoped to `wg-apptunnel` and `apptunnel-tcp-proxy`. Don't touch unrelated services or global firewall rules.
- UI text is Turkish with correct characters. Code and comments are in English.

## Releases

Versions are tagged `vX.Y.Z` and published on the [Releases](https://github.com/mrttkan/apptunnel/releases) page as `AppTunnel.exe` or a zip containing `AppTunnel.exe`, `examples/apps/`, and `KURULUM.txt`. Profiles are never included.
