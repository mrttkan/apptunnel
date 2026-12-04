# Contributing

Thanks for helping improve BDO Tunnel. `master` is protected: every change goes through a pull request that passes CI and is reviewed by the owner.

## Workflow

1. Create a branch from `master`: `feat/…`, `fix/…` or `docs/…`.
2. Keep changes focused. One topic per pull request.
3. Run the tests locally before pushing:
   ```powershell
   dotnet test BdoTunnel.sln
   python -m unittest discover -s server/monitor
   python -m unittest discover -s server/proxy   # relay tests need Linux
   ```
4. For UI changes, check the app with the safe build, which needs no admin rights and changes no routes:
   ```powershell
   dotnet build app/BdoTunnel.App -c DryRun
   app/BdoTunnel.App/bin/DryRun/net10.0-windows/BdoTunnel.exe --demo-data
   ```
5. Open a pull request, describe what changed and how you verified it, and add an entry to [CHANGELOG.md](CHANGELOG.md).

## Ground rules

- **Never commit WireGuard profiles (`*.conf`), keys or tokens.** `.gitignore` excludes profiles. Double-check before pushing.
- The client uses only the .NET BCL and Windows APIs. Don't add third-party NuGet packages to the app (the test project may use xUnit).
- Server scripts must stay scoped to `wg-bdo`, `bdo-tcp-proxy` and `bdo-monitor`. Don't touch unrelated services or global firewall rules.
- UI text is Turkish with correct characters. Code and comments are in English.

## Releases

Versions are tagged `vN` and published on the [Releases](https://github.com/mrttkan/bdo-tunnel/releases) page as a zip containing `BdoTunnel.exe`, `servers.txt` and `KURULUM.txt`. Profiles are never included.
