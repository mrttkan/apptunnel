#!/usr/bin/env bash
set -euo pipefail
[[ $EUID -eq 0 ]] || { echo 'sudo ile çalıştırın.' >&2; exit 1; }
ENV_FILE=/etc/bdo-monitor/monitor.env
[[ -f "$ENV_FILE" ]] || { echo 'Monitor yapılandırması bulunamadı.' >&2; exit 1; }
python3 - "$ENV_FILE" <<'PY'
from pathlib import Path
import secrets
import sys

path = Path(sys.argv[1])
path.chmod(0o600)
values = {
    "NTFY_CMD_TOPIC": secrets.token_urlsafe(36),
    "CMD_TOKEN": secrets.token_urlsafe(36),
}
lines = path.read_text().splitlines()
seen = set()
updated = []
for line in lines:
    key = line.split("=", 1)[0].strip() if "=" in line else ""
    if key in values:
        updated.append(f"{key}={values[key]}")
        seen.add(key)
    else:
        updated.append(line)
for key, value in values.items():
    if key not in seen:
        updated.append(f"{key}={value}")
path.write_text("\n".join(updated) + "\n")
path.chmod(0o600)
PY
systemctl restart bdo-monitor.service
echo 'Komut konusu ve token yenilendi; bdo-monitor.service yeniden başlatıldı.'
