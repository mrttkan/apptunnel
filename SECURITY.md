# Security policy

## Reporting a vulnerability

Please **don't open a public issue** for security problems. Report them privately through GitHub's [private vulnerability reporting](https://github.com/mrttkan/apptunnel/security/advisories/new) instead.

Include:
- what you found and where (file, script or component),
- steps to reproduce,
- the impact you expect (for example, a peer reaching networks it shouldn't, or a profile or key leaking).

You'll get a reply within a few days. Fixes are released as a new version and noted in [CHANGELOG.md](CHANGELOG.md).

## Scope

- Windows client (`app/`): route handling, profile import and storage, service control.
- Server scripts (`server/`): WireGuard peer management and the split-TCP relay (`apptunnel-tcp-proxy`).

## What is never in this repository

WireGuard profiles (`*.conf`), private keys, and peer configurations are generated on the server or the client and never committed. If you find one in the history, report it as above.
