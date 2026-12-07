# Using AppTunnel with your apps

AppTunnel routes only the IPv4 server prefixes of the applications you select. Everything else on your PC stays on your normal internet connection.

> Everything sent through the tunnel exits from your WireGuard server. Only add the apps or prefixes you actually need, and avoid leaving *Tam tünel* (Full tunnel) enabled permanently.

## Picking apps to tunnel

1. Open the *Uygulamalar* (Apps) tab.
2. Click *Çalışan uygulamalardan ekle* (Add from running apps) if the program is already open, or *.exe seç* (Select .exe) to pick its executable on disk.
3. Click *BAĞLAN* (Connect) on the main screen and start (or restart) your application.

As the app opens TCP connections, AppTunnel learns the remote IPv4 prefixes (default `/24`, configurable to `/32` under *Ayarlar* → *Uzman ayarları*) and adds them to the Windows routing table. To avoid cutting an active session, a newly learned prefix is held until any currently open connection to that server closes (or you reconnect).

## Examples

### 1. A voice/chat app (e.g., Discord)

Some chat apps use both web/CDN ranges and separate voice server ranges, and may also be affected by ISP DNS filtering:

1. In *Uygulamalar* (Apps), add the app executable.
2. Optionally, in *Sunucu listesi* (Server list), add known IPv4 prefixes manually and click *Ekle* (Add), for example:
   - `162.159.128.0/19` (chat/CDN)
   - `66.22.192.0/18` (voice servers)
   - `1.1.1.1/32` and `1.0.0.1/32` (if you also want DNS queries to `1.1.1.1` / `1.0.0.1` to go through the tunnel)
3. If you added DNS IPs above, set Windows IPv4 DNS to `1.1.1.1` and `1.0.0.1` in **Settings → Network & Internet → DNS server assignment → Manual**.
4. Connect AppTunnel first (*BAĞLAN*), then restart the chat app completely (quit from the system tray and reopen).

### 2. An online game

1. Add the game's main executable (not just the launcher, if they are separate processes) in *Uygulamalar* (Apps).
2. Under *Ayarlar* (Settings), keep *Yeni sunucuları otomatik ekle (güvenli)* (Auto-add new servers safely) enabled if you want newly discovered game servers to be added automatically once their initial handshake connection closes.
3. You can also import a community preset from [`examples/apps/`](../examples/apps/) using *apps.json içe/dışa aktar* (Import/export apps.json).

### 3. A work tool (e.g., SSH client, database tool, or internal web app)

1. Either add the tool's `.exe` in *Uygulamalar* (Apps) or add the specific server IPv4 CIDR (for example `203.0.113.10/32` or `203.0.113.0/24`) in *Sunucu listesi* (Server list).
2. Note that the server's default firewall blocks peers from reaching RFC 1918 private ranges (`10.0.0.0/8`, `172.16.0.0/12`, `192.168.0.0/16`) and CGNAT (`100.64.0.0/10`) for safety; this mode is intended for public endpoints.

## Importing and exporting `apps.json`

Your watched apps, learned prefixes, and manual prefixes are stored together as an `apps.json` document.

- **Export:** On the *Sunucu listesi* (Server list) tab, click *apps.json içe/dışa aktar* (Import/export apps.json) to save your current configuration and share it across PCs or with friends.
- **Import:** Use the same *apps.json içe/dışa aktar* button to load an existing `apps.json` file, such as a preset from [`examples/apps/`](../examples/apps/).

You can also import or export just the plain-text manual prefix list with *Listeyi içe/dışa aktar* (Import/export list).

## Troubleshooting

- **IPv6:** AppTunnel only tunnels IPv4 traffic. If an app prefers IPv6 and bypasses the tunnel, disable IPv6 on your Windows network adapter.
- **Logs:** If a connection still goes direct, check the *Günlük* (Log) tab and the live connections panel on the main window. Never share your `.conf` WireGuard profile when asking for help—it contains your private key.
