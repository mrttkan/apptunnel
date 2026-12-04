#!/usr/bin/env bash
set -euo pipefail
[[ $EUID -eq 0 ]] || { echo 'Bu betik sudo ile çalıştırılmalı.' >&2; exit 1; }
[[ $# -eq 1 && $1 =~ ^[a-z0-9_-]{1,32}$ ]] || { echo "Kullanım: sudo $0 <ad>" >&2; exit 2; }
exec /usr/bin/python3 "$(dirname "$0")/peer_admin.py" unblock "$1"
