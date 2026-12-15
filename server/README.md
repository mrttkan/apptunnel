# AppTunnel server setup

These scripts configure a WireGuard server (`wg-apptunnel`) on Ubuntu 24.04 (Debian/Ubuntu with `apt-get`). Firewall changes are scoped to the WireGuard interface and `WG_PORT` so unrelated services on the host are left untouched.

## Configuration (`/etc/apptunnel/apptunnel.env`)

`setup.sh` creates `/etc/apptunnel/apptunnel.env` on first run (or you can create it beforehand). Override the path with `APPTUNNEL_ENV` if needed.

| Key | Default | Description |
|---|---|---|
| `PUBLIC_ENDPOINT` | *(required on first run)* | Public IPv4 address or hostname written to client profiles (e.g. `203.0.113.10` or `vpn.example.com`). |
| `WAN_IFACE` | Auto-detected default IPv4 route interface | Internet-facing network interface used for `MASQUERADE` and forwarding rules. |
| `WG_IFACE` | `wg-apptunnel` | WireGuard interface and systemd unit name (`wg-quick@<WG_IFACE>`). |
| `WG_SUBNET` | `10.66.66.0/24` | IPv4 `/24` tunnel subnet ending in `.0`; the server takes `.1` (`10.66.66.1`). |
| `WG_PORT` | `51820` | UDP listen port for WireGuard. |

## Commands

Review the scripts before running them with `sudo`:

1. **Install and start the WireGuard server:**
   ```bash
   sudo ./server/setup.sh <public-ip-or-hostname>
   ```
   > **Firewall note:** Open **UDP `WG_PORT`** (default `51820`) in your provider's firewall/security list. The host `iptables` rule added by `setup.sh` does not replace your cloud provider's security group or network ACL.

2. **Add a client profile:**
   ```bash
   sudo ./server/add-peer.sh <name>
   ```
   Peer names must match `^[a-z0-9_-]{1,32}$`. The generated `.conf` is saved under `/etc/wireguard/apptunnel-clients/` and printed to stdout. Deliver it securely—it contains the client's private key.

3. **List and remove peers:**
   ```bash
   sudo ./server/list-peers.sh
   sudo ./server/remove-peer.sh <name>
   ```

4. **Uninstall:**
   ```bash
   sudo ./server/uninstall.sh          # keeps /etc/apptunnel/apptunnel.env
   sudo ./server/uninstall.sh --purge  # also removes /etc/apptunnel/apptunnel.env
   ```
   `uninstall.sh` stops `wg-quick@$WG_IFACE`, removes its WireGuard config/keys, client directory, and AppTunnel's `sysctl` file (restoring the previous `net.ipv4.ip_forward` value), while leaving installed packages untouched.

## Transparent split-TCP proxy (optional)

`server/proxy/setup-proxy.sh` installs `apptunnel-tcp-proxy.service`, a Python `SO_ORIGINAL_DST` split-TCP relay running as an unprivileged `apptunnel-proxy` user and listening only on the WireGuard server IP (`10.66.66.1:15820` by default). It applies only to TCP traffic arriving on `$WG_IFACE`; UDP continues through standard WireGuard forwarding.

```bash
sudo ./server/proxy/setup-proxy.sh
sudo ./server/proxy/proxy-status.sh
sudo ./server/proxy/remove-proxy.sh
```

An opt-in Rust build of the same relay, with lower CPU and memory use, is in [`proxy-rs/`](proxy-rs/README.md).

## Server tests

```bash
bash server/test_lib.sh
python3 -m unittest discover -s server/proxy -v
(cd server/proxy-rs && cargo test --locked)
```
