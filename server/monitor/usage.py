#!/usr/bin/env python3
import datetime as dt
import json
import sys
from pathlib import Path
from zoneinfo import ZoneInfo

state = json.loads(Path('/var/lib/bdo-monitor/state.json').read_text())
peers = state.get('peers', {})
today = dt.datetime.now(ZoneInfo('Europe/Istanbul')).date()
first_day = today - dt.timedelta(days=6)
requested = sys.argv[1].lower() if len(sys.argv) > 1 else None
print('Ad\tBugün\tSon 7 gün\tToplam\tDurum\tSon görülme')
for name, peer in sorted(peers.items()):
    if requested and requested != name:
        continue
    daily = peer.get('daily', {})
    day_bytes = lambda item: int(item.get('rx', 0)) + int(item.get('tx', 0))
    today_bytes = day_bytes(daily.get(today.isoformat(), {}))
    week_bytes = sum(day_bytes(item) for date, item in daily.items() if first_day.isoformat() <= date <= today.isoformat())
    total_bytes = int(peer.get('total_rx', 0)) + int(peer.get('total_tx', 0))
    last = int(peer.get('last_seen', 0))
    seen = dt.datetime.fromtimestamp(last, ZoneInfo('Europe/Istanbul')).strftime('%Y-%m-%d %H:%M') if last else 'yok'
    print(f"{name}\t{today_bytes / 1024**3:.2f} GB\t{week_bytes / 1024**3:.2f} GB\t{total_bytes / 1024**3:.2f} GB\t{'çevrimiçi' if peer.get('online') else 'çevrimdışı'}\t{seen}")
