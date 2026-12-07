#!/usr/bin/env python3
"""BDO WireGuard usage monitor. Python standard library only."""
import datetime as dt
import hashlib
import hmac
import json
import os
import re
import subprocess
import time
import urllib.parse
import urllib.request
from pathlib import Path
try:
    from zoneinfo import ZoneInfo, ZoneInfoNotFoundError
except ImportError:  # Python builds without zoneinfo data can still use Istanbul's current UTC+3 rule.
    ZoneInfo = None
    ZoneInfoNotFoundError = Exception

NAME_RE = re.compile(r"^[a-z0-9_-]{1,32}$")
try:
    TZ = ZoneInfo("Europe/Istanbul") if ZoneInfo is not None else dt.timezone(dt.timedelta(hours=3), "Europe/Istanbul")
except ZoneInfoNotFoundError:
    TZ = dt.timezone(dt.timedelta(hours=3), "Europe/Istanbul")
ETC = Path("/etc/bdo-monitor")
STATE_PATH = Path("/var/lib/bdo-monitor/state.json")
WG_CONF = Path("/etc/wireguard/wg-bdo.conf")


def parse_wg_dump(dump):
    peers = {}
    for line in dump.splitlines()[1:]:
        fields = line.split("\t")
        if len(fields) < 8:
            continue
        try:
            peers[fields[0]] = {"endpoint": fields[2], "allowed": fields[3], "handshake": int(fields[4]), "rx": int(fields[5]), "tx": int(fields[6])}
        except ValueError:
            continue
    return peers


def parse_peer_names(text):
    names, pending = {}, None
    for line in text.splitlines():
        if line.startswith("# "):
            candidate = line[2:].strip().lower()
            pending = candidate if NAME_RE.fullmatch(candidate) else None
        elif line.strip() == "[Peer]":
            pending = pending
        elif line.lower().startswith("publickey") and pending:
            names[line.split("=", 1)[1].strip()] = pending
            pending = None
        elif line.startswith("["):
            pending = None
    return names


def account_peer_counters(old, rx, tx, day, now=None):
    """Update cumulative and per-day bytes once; the first sample is only a baseline."""
    state = dict(old or {})
    daily = dict(state.get("daily", {}))
    has_baseline = "rx" in state and "tx" in state
    delta_rx = max(0, rx - int(state["rx"])) if has_baseline and rx >= int(state["rx"]) else max(0, rx) if has_baseline else 0
    delta_tx = max(0, tx - int(state["tx"])) if has_baseline and tx >= int(state["tx"]) else max(0, tx) if has_baseline else 0
    state["total_rx"] = int(state.get("total_rx", 0)) + delta_rx
    state["total_tx"] = int(state.get("total_tx", 0)) + delta_tx
    state["rx"], state["tx"] = rx, tx
    entry = dict(daily.get(day, {}))
    entry.setdefault("rx", 0)
    entry.setdefault("tx", 0)
    entry.setdefault("online_seconds", 0)
    entry["rx"] += delta_rx
    entry["tx"] += delta_tx
    daily[day] = entry
    today = dt.date.fromisoformat(day)
    daily = {key: value for key, value in daily.items()
             if (today - dt.date.fromisoformat(key)).days <= 29}
    state["daily"] = daily
    state["day"] = day
    state["day_rx"], state["day_tx"] = entry["rx"], entry["tx"]
    return state


def payload_for(message, title="BDO Tunnel", tags=None, priority=3, actions=None):
    payload = {"message": message, "title": title, "tags": ["information_source"] if tags is None else tags,
               "priority": int(priority)}
    if actions:
        payload["actions"] = actions
    return payload


def command_actions(base_url, token, peer, include_unblock=False, button_token=""):
    # Özel ntfy sunucusunda buton, yalnız komut konusuna yazabilen ayrı bir token taşır (deny-all ACL).
    headers = {"headers": {"Authorization": "Bearer " + button_token}} if button_token else {}
    actions = [
        {"action": "http", "label": "Bağlantıyı kes", "url": base_url, "method": "POST", "body": token + " kes " + peer, **headers},
        {"action": "http", "label": "Durum", "url": base_url, "method": "POST", "body": token + " durum", **headers},
    ]
    if include_unblock:
        actions.append({"action": "http", "label": "Engeli kaldır", "url": base_url, "method": "POST", "body": token + " ac " + peer, **headers})
    return actions


def usage_totals(peer, today):
    daily = peer.get("daily", {})
    day = dt.date.fromisoformat(today)
    recent = sum(int(row.get("rx", 0)) + int(row.get("tx", 0)) for key, row in daily.items()
                 if 0 <= (day - dt.date.fromisoformat(key)).days < 7)
    current = daily.get(today, {})
    return {"today": int(current.get("rx", 0)) + int(current.get("tx", 0)),
            "7_days": recent, "total": int(peer.get("total_rx", 0)) + int(peer.get("total_tx", 0))}


def status_lines(peer_states, peer_names, blocked, today):
    """Gruplu durum: çevrimiçi (kullanımla), bugün bağlanıp çıkanlar, çevrimdışı ve engelli tek satırda."""
    names = sorted(set(peer_names) | set(peer_states) | set(blocked))
    gb = {n: usage_totals(peer_states.get(n, {}), today)["today"] / 1024**3 for n in names}
    online = [n for n in names if n not in blocked and peer_states.get(n, {}).get("online")]
    used = [n for n in names if n not in blocked and n not in online and gb[n] >= 0.01]
    idle = [n for n in names if n not in blocked and n not in online and n not in used]
    lines = [f"🟢 Çevrimiçi ({len(online)}): " + (", ".join(f"{n} {gb[n]:.2f} GB" for n in online) or "kimse yok")]
    if used:
        lines.append("🔵 Bugün bağlanıp çıkan: " + ", ".join(f"{n} {gb[n]:.2f} GB" for n in used))
    if idle:
        lines.append(f"💤 Çevrimdışı ({len(idle)}): " + ", ".join(idle))
    if blocked & set(names):
        lines.append("⛔ Engelli: " + ", ".join(n for n in names if n in blocked))
    return lines


def usage_lines(peer_states, today):
    rows = []
    for peer, value in sorted(peer_states.items()):
        usage = usage_totals(value, today)
        rows.append(f"{peer}: bugün {usage['today'] / 1024**3:.2f} GB · 7 gün {usage['7_days'] / 1024**3:.2f} GB · toplam {usage['total'] / 1024**3:.2f} GB")
    return rows


def local_day(timestamp):
    return dt.datetime.fromtimestamp(timestamp, TZ).date().isoformat()


def service_transition_message(name, active):
    if name == "wg-bdo":
        return "WireGuard tüneli (wg-bdo) yeniden çalışıyor." if active else "WireGuard tüneli (wg-bdo) durdu; kimse bağlanamaz."
    return "TCP hızlandırma proxy'si yeniden çalışıyor." if active else "TCP hızlandırma proxy'si durdu; tünel proxy'siz çalışır."


ALERT_TEXT = {
    "daily": "günlük kullanım {daily_limit:g} GB sınırını aştı ({usage:.1f} GB)",
    "rate": "sürekli {rate_limit:g} Mbit/s üzerinde kullanım",
    "endpoints": "bugün {endpoints} farklı IP'den bağlandı (sınır {max_endpoints})",
}


def alert_text(kind, **values):
    return ALERT_TEXT.get(kind, kind).format(**values)


def session_transition(peer, online, now):
    state = dict(peer or {})
    was_online = bool(state.get("online"))
    if online and not was_online:
        if now - int(state.get("last_offline", 0)) > 180 or not state.get("session_start"):
            state["session_start"] = now
            state["session_rx_start"] = int(state.get("total_rx", 0))
            state["session_tx_start"] = int(state.get("total_tx", 0))
            state["session_reported"] = False
        state["last_offline"] = 0
    elif was_online and not online:
        state["last_offline"] = now
    state["online"] = bool(online)
    return state


def is_new_online_transition(peer, online):
    return bool(online) and not bool((peer or {}).get("online"))


def disconnect_due(peer, now):
    return not peer.get("online") and bool(peer.get("last_offline")) and not peer.get("session_reported") and now - int(peer["last_offline"]) >= 180


def threshold_alerts(state, name, day, daily_gb, sustained_rate_mbit, endpoint_count, daily_limit=5, rate_limit=20, max_endpoints=3):
    key = state.setdefault(name, {})
    if key.get("alert_day") != day:
        key["alert_day"] = day
        key["alerts"] = []
    emitted = []
    for kind, condition in (("daily", daily_gb > daily_limit), ("rate", sustained_rate_mbit > rate_limit), ("endpoints", endpoint_count > max_endpoints)):
        if condition and kind not in key["alerts"]:
            key["alerts"].append(kind)
            emitted.append(kind)
    return emitted


def parse_command(body, token, known_peers):
    fields = body.strip().split()
    if len(fields) < 2 or not hmac.compare_digest(fields[0].encode(), token.encode()):
        return None
    command = fields[1].lower()
    if command in ("durum", "liste", "kullanim") and len(fields) == 2:
        return command, None
    if command in ("kes", "ac") and len(fields) == 3 and NAME_RE.fullmatch(fields[2]) and fields[2] in known_peers:
        return command, fields[2]
    return None


def load_env(path):
    values = {}
    try:
        for line in path.read_text().splitlines():
            line = line.strip()
            if line.startswith("export "):
                line = line[7:].lstrip()
            if not line or line.startswith("#") or "=" not in line:
                continue
            key, value = line.split("=", 1)
            values[key.strip()] = value.strip().strip("\"'")
    except FileNotFoundError:
        pass
    return values


def atomic_json(path, data):
    path.parent.mkdir(parents=True, exist_ok=True)
    temp = path.with_suffix(".tmp")
    with temp.open("w") as stream:
        json.dump(data, stream, ensure_ascii=False, separators=(",", ":"))
        stream.flush()
        os.fsync(stream.fileno())
    os.replace(temp, path)


class Monitor:
    def __init__(self):
        self.env = load_env(Path("/etc/vm-backup/vm.env"))
        self.env.update(load_env(ETC / "monitor.env"))
        # /etc/izleme/bdo.env (ayrı bir ntfy kurulum betiği yazar) varsa bildirimler ve komutlar erişim kontrollü
        # kendi ntfy sunucusuna gider: peer adları ve komut token'ı herkese açık ntfy.sh'te görünmez.
        self.env.update(load_env(Path("/etc/izleme/bdo.env")))
        self.public_url = self.env.get("NTFY_URL", "").rstrip("/")
        self.private_base = self.env.get("BDO_NTFY_URL", "").rstrip("/")
        self.private_token = self.env.get("BDO_NTFY_TOKEN", "")
        self.button_token = self.env.get("BDO_BUTON_TOKEN", "")
        if self.private_base and self.private_token:
            self.url = self.private_base + "/bdo"
            self.cmd_topic = "bdo-komut"
        else:
            self.private_base = ""
            self.url = self.public_url
            self.cmd_topic = self.env.get("NTFY_CMD_TOPIC", "")
        self.token = self.env.get("CMD_TOKEN", "")
        if not self.url or not self.cmd_topic or len(self.token) < 32:
            raise RuntimeError("Monitor yapılandırması eksik.")
        self.state = self._read_state()
        self.last_command = 0
        self.rate_samples = {}
        self.last_day = ""

    def _read_state(self):
        try:
            return json.loads(STATE_PATH.read_text())
        except (FileNotFoundError, ValueError):
            return {"peers": {}, "last_services": {}, "daily_summary": ""}

    def _auth(self):
        return {"Authorization": "Bearer " + self.private_token} if self.private_base else {}

    def _send(self, url, body, title, tags, priority, actions, headers):
        # JSON publishing keeps Turkish titles and action labels intact; HTTP headers are latin-1 only.
        base, topic = url.rsplit("/", 1)
        payload = {"topic": topic, **payload_for(body, title, [t for t in tags.split(",") if t], priority, actions)}
        request = urllib.request.Request(base, data=json.dumps(payload).encode(),
                                         headers={"Content-Type": "application/json", **headers}, method="POST")
        try:
            urllib.request.urlopen(request, timeout=8).read(1024)
        except Exception as exc:
            print("ntfy bildirimi gönderilemedi:", type(exc).__name__, flush=True)

    def _publish(self, body, title="BDO Tunnel", tags="information_source", priority=3, actions=None, health=False):
        self._send(self.url, body, title, tags, priority, actions, self._auth())
        # Sağlık uyarısı (servis kapandı/açıldı) VM'den bağımsız kanal olan ntfy.sh'e de gider: peer adı ve buton yok.
        if health and self.private_base and self.public_url:
            self._send(self.public_url, "BDO Tunnel: " + body, title, tags, priority, None, {})

    def _actions(self, peer, include_unblock=False):
        # Button bodies carry CMD_TOKEN. On public ntfy.sh (no private server configured) anyone who
        # knows the topic could read it and cut peers, so buttons are sent only to the private server.
        if not self.private_base:
            return None
        base = self.url.rsplit("/", 1)[0] + "/" + urllib.parse.quote(self.cmd_topic, safe="")
        return command_actions(base, self.token, peer, include_unblock, self.button_token if self.private_base else "")

    def _peers(self):
        names = parse_peer_names(WG_CONF.read_text())
        try:
            disabled = {p.stem: p for p in Path("/etc/wireguard/bdo-disabled").glob("*.peer")}
            for peer_file in disabled.values():
                for key, name in parse_peer_names(peer_file.read_text()).items():
                    names[key] = name
        except OSError:
            pass
        return names

    def _message(self, name, body, title="BDO Tunnel", tags="information_source", priority=3):
        self._publish(body, title, tags, priority, self._actions(name) if name else None)

    def _day(self, now):
        return local_day(now)

    def _format_bytes(self, value):
        return f"{value / (1024**3):.2f} GB"

    def tick(self):
        now = int(time.time())
        self._service_events(now)
        day = self._day(now)
        names = self._peers()
        dump = subprocess.run(["wg", "show", "wg-bdo", "dump"], capture_output=True, text=True, timeout=5, check=True).stdout
        current = parse_wg_dump(dump)
        known_names = set(names.values())
        peer_states = self.state.setdefault("peers", {})
        for key, name in names.items():
            row = current.get(key)
            peer = peer_states.setdefault(name, {})
            if peer.get("day") != day:
                peer["online_seconds"] = 0
            if row:
                old_online = peer.get("online", False)
                peer = account_peer_counters(peer, row["rx"], row["tx"], day)
                daily_row = peer["daily"][day]
                online = row["handshake"] > 0 and now - row["handshake"] < 180
                peer = session_transition(peer, online, now)
                endpoint = row["endpoint"].rsplit(":", 1)[0] if row["endpoint"] not in ("(none)", "") else ""
                if endpoint:
                    endpoints = peer.setdefault("endpoints", {})
                    endpoints[endpoint] = now
                peer["last_endpoint"] = endpoint or peer.get("last_endpoint", "")
                peer["last_seen"] = now if online else peer.get("last_seen", 0)
                peer["day"] = day
                if online:
                    peer["online_seconds"] = peer.get("online_seconds", 0) + 30
                    daily_row["online_seconds"] += 30
                if is_new_online_transition({"online": old_online}, online):
                    self._message(name, f"IP: {endpoint or 'bilinmiyor'} · {dt.datetime.fromtimestamp(now, TZ):%H:%M}", f"{name} bağlandı", "white_check_mark", 4)
                if old_online and not online:
                    peer["last_offline"] = now
                samples = self.rate_samples.setdefault(name, [])
                rate = (row["rx"] + row["tx"] - peer.get("last_sum", row["rx"] + row["tx"])) * 8 / (30 * 1_000_000)
                peer["last_sum"] = row["rx"] + row["tx"]
                samples.append((now, max(0, rate)))
                samples[:] = [(t, value) for t, value in samples if now - t <= 300]
                sustained = len(samples) >= 11 and samples[-1][0] - samples[-11][0] >= 300 and all(value > float(self.env.get("RATE_LIMIT_MBIT", 20)) for _, value in samples[-11:])
                endpoints = peer.get("endpoints", {})
                peer["endpoints"] = {ip: stamp for ip, stamp in endpoints.items() if now - stamp < 86400}
                usage_gb = peer.get("day_rx", 0) + peer.get("day_tx", 0)
                usage_gb /= 1024**3
                alerts = threshold_alerts(self.state.setdefault("alerts", {}), name, day, usage_gb, float(self.env.get("RATE_LIMIT_MBIT", 20)) + 1 if sustained else 0, len(peer["endpoints"]), float(self.env.get("DAILY_LIMIT_GB", 5)), float(self.env.get("RATE_LIMIT_MBIT", 20)), int(self.env.get("MAX_ENDPOINTS", 3)))
                for alert in alerts:
                    text = alert_text(alert, daily_limit=float(self.env.get("DAILY_LIMIT_GB", 5)), usage=usage_gb,
                                      rate_limit=float(self.env.get("RATE_LIMIT_MBIT", 20)),
                                      endpoints=len(peer["endpoints"]), max_endpoints=int(self.env.get("MAX_ENDPOINTS", 3)))
                    self._message(name, f"{name}: {text}", f"Kullanım uyarısı: {name}", "warning", 4)
            else:
                was_online = peer.get("online", False)
                peer = session_transition(peer, False, now)
                if was_online:
                    peer["last_offline"] = now
            if disconnect_due(peer, now):
                duration = max(0, int(peer["last_offline"]) - int(peer.get("session_start", peer["last_offline"])))
                if duration > 60:
                    used = (peer.get("total_rx", 0) - peer.get("session_rx_start", 0)) + (peer.get("total_tx", 0) - peer.get("session_tx_start", 0))
                    self._message(name, f"Süre: {duration // 60} dk · Kullanım: {self._format_bytes(used)}", f"{name} ayrıldı", "zzz", 3)
                peer["session_reported"] = True
                peer["session_start"] = 0
            peer_states[name] = peer
        local = dt.datetime.fromtimestamp(now, TZ)
        if local.hour == 23 and local.minute == 55 and self.state.get("daily_summary") != day:
            rows = [f"{name}: {(p.get('day_rx', 0) + p.get('day_tx', 0)) / 1024**3:.2f} GB · {p.get('online_seconds', 0) // 60} dk" for name, p in peer_states.items()]
            if any(p.get("online_seconds", 0) for p in peer_states.values()):
                self._publish("\n".join(rows), "🎮 BDO günlük kullanım", "", 3)
            self.state["daily_summary"] = day
        atomic_json(STATE_PATH, self.state)

    def _service_events(self, now):
        checks = {"wg-bdo": ["systemctl", "is-active", "wg-quick@wg-bdo"], "proxy": ["systemctl", "is-active", "bdo-tcp-proxy.service"]}
        previous = self.state.setdefault("last_services", {})
        for key, command in checks.items():
            result = subprocess.run(command, capture_output=True, text=True, timeout=3).stdout.strip()
            active = result == "active"
            if key not in previous:
                previous[key] = active
                if key == "wg-bdo" and not active:
                    self._publish(service_transition_message("wg-bdo", False), "BDO tüneli kapalı", "warning", 4, health=True)
            elif previous[key] != active:
                previous[key] = active
                self._publish(service_transition_message(key, active), "BDO hizmeti düzeldi" if active else "BDO hizmeti durdu",
                              "warning" if not active else "white_check_mark", 4 if not active else 3, health=True)

    def command_loop(self):
        url = self.url.rsplit("/", 1)[0] + "/" + urllib.parse.quote(self.cmd_topic, safe="") + "/json"
        delay = 2
        while True:
            try:
                with urllib.request.urlopen(urllib.request.Request(url, headers=self._auth()), timeout=70) as response:
                    delay = 2
                    for raw in response:
                        try:
                            item = json.loads(raw)
                            if item.get("event") != "message":
                                continue
                            stamp = int(item.get("time", 0))
                            if not stamp or time.time() - stamp > 60 or time.time() - stamp < -5:
                                continue
                            body = item.get("message", "")
                            command = parse_command(body, self.token, set(self._peers().values()))
                            if command is None or time.time() - self.last_command < 2:
                                continue
                            self.last_command = time.time()
                            self.handle_command(*command)
                        except (ValueError, TypeError):
                            continue
            except Exception as exc:
                print("Komut akışı yeniden bağlanacak:", type(exc).__name__, flush=True)
                time.sleep(delay)
                delay = min(60, delay * 2)

    def handle_command(self, command, name):
        peers = self.state.get("peers", {})
        if command == "durum":
            blocked = {path.stem for path in Path("/etc/wireguard/bdo-disabled").glob("*.peer")}
            today = self._day(time.time())
            result = status_lines(peers, self._peers().values(), blocked, today)
            self._publish("\n".join(result), "🎮 BDO durumu", "", 3)
        elif command == "kullanim":
            today = self._day(time.time())
            rows = usage_lines(peers, today)
            self._publish("\n".join(rows) or "Kayıt yok.", "🎮 BDO kullanımı (bugün · 7 gün · toplam)", "", 3)
        elif command == "liste":
            self._publish(", ".join(sorted(set(self._peers().values()))) or "Kayıtlı kullanıcı yok.", "BDO kullanıcıları", "busts_in_silhouette", 3)
        elif command == "kes" and name != self.env.get("OWNER_PEER", "sahip"):
            result = subprocess.run(["/usr/local/sbin/block-peer.sh", name], capture_output=True, timeout=10)
            if result.returncode == 0:
                self._publish(f"{name} engellendi; engel kaldırılana kadar bağlanamaz.", f"Bağlantı kesildi: {name}", "no_entry", 4, self._actions(name, include_unblock=True))
        elif command == "ac":
            result = subprocess.run(["/usr/local/sbin/unblock-peer.sh", name], capture_output=True, timeout=10)
            if result.returncode == 0:
                self._publish(f"{name} yeniden bağlanabilir.", f"Engel kaldırıldı: {name}", "white_check_mark", 3)

    def run(self):
        online = sorted(name for name, peer in self.state.get("peers", {}).items()
                        if peer.get("online") and time.time() - int(peer.get("last_seen", 0)) < 180)
        summary = "Çevrimiçi: " + ", ".join(online) if online else "Şu an çevrimiçi kimse yok."
        self._publish(summary, "BDO izleyicisi başladı", "white_check_mark", 3)
        import threading
        thread = threading.Thread(target=self.command_loop, daemon=True)
        thread.start()
        while True:
            try:
                self.tick()
            except Exception as exc:
                print("İzleme adımı başarısız:", type(exc).__name__, flush=True)
            time.sleep(30)


if __name__ == "__main__":
    Monitor().run()
