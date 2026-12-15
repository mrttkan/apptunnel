## What changed

## How I verified it
- [ ] `dotnet test AppTunnel.sln -p:NuGetAudit=false`
- [ ] `bash server/test_lib.sh` and `python -m unittest discover -s server/proxy -v` if server code changed
- [ ] `cargo fmt --check` and `cargo test --locked` in `server/proxy-rs` if the Rust proxy changed
- [ ] Checked the UI with `-c DryRun --demo-data` if the UI changed

## Checklist
- [ ] No `.conf` profiles, keys or tokens in the diff
- [ ] CHANGELOG.md updated
