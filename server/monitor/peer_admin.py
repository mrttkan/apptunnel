#!/usr/bin/env python3
"""Safely move one named WireGuard peer between active and disabled storage."""
import os
import re
import subprocess
import sys
from pathlib import Path

CONF = Path("/etc/wireguard/wg-bdo.conf")
DISABLED = Path("/etc/wireguard/bdo-disabled")
NAME = re.compile(r"^[a-z0-9_-]{1,32}$")
os.umask(0o077)


def sections(text):
    lines = text.splitlines(keepends=True)
    blocks, current = [], []
    for line in lines:
        if line.startswith("# ") and current:
            if current:
                blocks.append(current)
            current = [line]
        else:
            if line.startswith("[Interface]") and current:
                blocks.append(current)
                current = []
            current.append(line)
    if current:
        blocks.append(current)
    return blocks


def block(name):
    DISABLED.mkdir(mode=0o700, parents=True, exist_ok=True)
    conf = CONF.read_text()
    matches = [b for b in sections(conf) if b and b[0].strip() == "# " + name and any(x.strip() == "[Peer]" for x in b)]
    target = DISABLED / (name + ".peer")
    if target.exists():
        raise SystemExit("Eş zaten engelli.")
    if len(matches) != 1:
        raise SystemExit("Etkin eş bulunamadı.")
    peer = "".join(matches[0])
    key = next((line.split("=", 1)[1].strip() for line in matches[0] if line.strip().startswith("PublicKey")), None)
    if not key:
        raise SystemExit("Eş anahtarı bulunamadı.")
    remaining = conf.replace(peer, "", 1)
    backup = CONF.with_suffix(".conf.bak")
    backup.write_text(conf)
    os.chmod(backup, 0o600)
    temp = CONF.with_suffix(".conf.tmp")
    temp.write_text(remaining)
    os.chmod(temp, 0o600)
    os.replace(temp, CONF)
    target.write_text(peer)
    os.chmod(target, 0o600)
    result = subprocess.run(["wg", "set", "wg-bdo", "peer", key, "remove"], capture_output=True)
    if result.returncode:
        CONF.write_text(conf); target.unlink(missing_ok=True)
        raise SystemExit("Canlı arayüz eşini kaldıramadı.")
    backup.unlink(missing_ok=True)
    print("Eş engellendi:", name)


def unblock(name):
    target = DISABLED / (name + ".peer")
    if not target.is_file():
        raise SystemExit("Engelli eş bulunamadı.")
    conf = CONF.read_text()
    peer = target.read_text()
    if "# " + name not in peer or any(b and b[0].strip() == "# " + name for b in sections(conf)):
        raise SystemExit("Eş yapılandırma çakışması.")
    backup = CONF.with_suffix(".conf.bak")
    backup.write_text(conf); os.chmod(backup, 0o600)
    temp = CONF.with_suffix(".conf.tmp")
    temp.write_text(conf.rstrip() + "\n\n" + peer.lstrip())
    os.chmod(temp, 0o600); os.replace(temp, CONF)
    result = subprocess.run("wg-quick strip wg-bdo", shell=True, capture_output=True)
    if result.returncode:
        CONF.write_text(conf); raise SystemExit("wg-quick strip başarısız.")
    sync = subprocess.run(["wg", "syncconf", "wg-bdo", "/dev/stdin"], input=result.stdout, capture_output=True)
    if sync.returncode:
        CONF.write_text(conf); raise SystemExit("WireGuard eş yapılandırması uygulanamadı.")
    target.unlink()
    backup.unlink(missing_ok=True)
    print("Eş yeniden açıldı:", name)


if __name__ == "__main__":
    if len(sys.argv) != 3 or sys.argv[1] not in ("block", "unblock") or not NAME.fullmatch(sys.argv[2]):
        raise SystemExit("Kullanım: peer_admin.py block|unblock <ad>")
    (block if sys.argv[1] == "block" else unblock)(sys.argv[2])
