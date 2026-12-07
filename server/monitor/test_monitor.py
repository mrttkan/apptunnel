import datetime as dt
import unittest
from bdo_monitor import parse_wg_dump, session_transition, threshold_alerts, parse_command, disconnect_due, account_peer_counters, payload_for, usage_totals, is_new_online_transition, local_day, service_transition_message, command_actions, status_lines, usage_lines

class MonitorLogicTests(unittest.TestCase):
    def test_first_counter_sample_is_baseline_and_day_rollover_is_single_sourced(self):
        peer = account_peer_counters({}, 500, 700, "2026-11-14")
        self.assertEqual((peer["total_rx"], peer["day_rx"], peer["total_tx"]), (0, 0, 0))
        peer = account_peer_counters(peer, 550, 740, "2026-11-14")
        self.assertEqual((peer["total_rx"], peer["day_rx"], peer["day_tx"]), (50, 50, 40))
        peer = account_peer_counters(peer, 580, 760, "2026-11-15")
        self.assertEqual((peer["total_rx"], peer["day_rx"], peer["day_tx"]), (80, 30, 20))
        self.assertEqual(set(peer["daily"]), {"2026-11-14", "2026-11-15"})

    def test_counter_history_prunes_days_older_than_30(self):
        peer = {"rx": 0, "tx": 0, "daily": {"2026-10-15": {"rx": 1}, "2026-10-16": {"rx": 2}}}
        result = account_peer_counters(peer, 1, 1, "2026-11-14")
        self.assertEqual(set(result["daily"]), {"2026-10-16", "2026-11-14"})

    def test_counter_reset_preserves_total_and_adds_only_post_reset_bytes(self):
        peer = account_peer_counters({}, 100, 200, "2026-11-14")
        peer = account_peer_counters(peer, 150, 250, "2026-11-14")
        peer = account_peer_counters(peer, 5, 8, "2026-11-14")
        self.assertEqual((peer["total_rx"], peer["total_tx"], peer["day_rx"], peer["day_tx"]), (55, 58, 55, 58))

    def test_local_day_rolls_at_istanbul_midnight(self):
        before = dt.datetime(2026, 11, 14, 20, 59, tzinfo=dt.timezone.utc).timestamp()
        after = dt.datetime(2026, 11, 14, 21, 0, tzinfo=dt.timezone.utc).timestamp()
        self.assertEqual(local_day(before), "2026-11-14")
        self.assertEqual(local_day(after), "2026-11-15")

    def test_service_notifications_report_wireguard_recovery_as_started(self):
        self.assertEqual(service_transition_message("wg-bdo", True), "WireGuard tüneli (wg-bdo) yeniden çalışıyor.")
        self.assertEqual(service_transition_message("wg-bdo", False), "WireGuard tüneli (wg-bdo) durdu; kimse bağlanamaz.")

    def test_alert_text_is_turkish_and_explains_limit(self):
        from bdo_monitor import alert_text
        self.assertEqual(alert_text("daily", daily_limit=5.0, usage=6.24), "günlük kullanım 5 GB sınırını aştı (6.2 GB)")
        self.assertEqual(alert_text("endpoints", endpoints=4, max_endpoints=3), "bugün 4 farklı IP'den bağlandı (sınır 3)")

    def test_payload_can_skip_tags(self):
        self.assertEqual(payload_for("x", "🎮 BDO durumu", [])["tags"], [])
        self.assertEqual(payload_for("x")["tags"], ["information_source"])

    def test_payload_actions_are_structured_and_can_offer_unblock(self):
        actions = command_actions("https://ntfy.example/cmd", "secret", "ada", include_unblock=True)
        payload = payload_for("notice", "Engellendi", actions=actions)
        self.assertEqual(payload["message"], "notice")
        self.assertEqual(payload["actions"][-1]["label"], "Engeli kaldır")
        self.assertEqual(payload["actions"][-1]["body"], "secret ac ada")

    def test_private_server_buttons_carry_write_only_button_token(self):
        actions = command_actions("https://ntfy.ozel/bdo-komut", "secret", "ada", include_unblock=True, button_token="tk_buton")
        self.assertTrue(all(a["headers"] == {"Authorization": "Bearer tk_buton"} for a in actions))
        self.assertNotIn("headers", command_actions("https://ntfy.sh/x", "secret", "ada")[0])

    def test_status_payload_has_no_actions_and_usage_command_is_accepted(self):
        self.assertNotIn("actions", payload_for("Durum"))
        self.assertEqual(parse_command("secret kullanim", "secret", {"ada"}), ("kullanim", None))

    def test_persisted_online_peer_does_not_announce_again_after_restart(self):
        self.assertFalse(is_new_online_transition({"online": True}, True))
        self.assertTrue(is_new_online_transition({"online": False}, True))

    def test_usage_totals_cover_today_seven_days_and_total(self):
        peer = {"total_rx": 100, "total_tx": 50, "daily": {
            "2026-11-14": {"rx": 5, "tx": 3}, "2026-11-13": {"rx": 7, "tx": 2},
            "2026-11-01": {"rx": 40, "tx": 20}}}
        self.assertEqual(usage_totals(peer, "2026-11-14"), {"today": 8, "7_days": 17, "total": 150})

    def test_status_marks_blocked_peers_and_usage_lists_three_periods(self):
        states = {"online": {"online": True, "daily": {"2026-11-14": {"rx": 10, "tx": 5}}, "total_rx": 20, "total_tx": 15}}
        lines = status_lines(states, ["online", "blocked", "idle"], {"blocked"}, "2026-11-14")
        self.assertEqual(lines[0], "🟢 Çevrimiçi (1): online 0.00 GB")
        self.assertIn("💤 Çevrimdışı (1): idle", lines)
        self.assertIn("⛔ Engelli: blocked", lines)
        usage = usage_lines(states, "2026-11-14")[0]
        self.assertIn("bugün", usage)
        self.assertIn("7 gün", usage)
        self.assertIn("toplam", usage)
    def test_dump_maps_public_keys_and_counters(self):
        dump = "private\tpublic\t51820\toff\nkey-a\t(none)\t198.51.100.7:5\t10.66.66.2/32\t100\t12\t34\t25\n"
        self.assertEqual(parse_wg_dump(dump)["key-a"]["rx"], 12)

    def test_reconnect_inside_three_minutes_keeps_session(self):
        result = session_transition({"online": False, "session_start": 100, "last_offline": 200}, True, 350)
        self.assertEqual(result["session_start"], 100)

    def test_disconnect_notification_waits_for_three_minute_debounce(self):
        state = {"online": False, "last_offline": 100, "session_reported": False}
        self.assertFalse(disconnect_due(state, 279))
        self.assertTrue(disconnect_due(state, 280))
        state["session_reported"] = True
        self.assertFalse(disconnect_due(state, 400))

    def test_threshold_only_emits_once_per_peer_per_day(self):
        state = {}
        self.assertEqual(threshold_alerts(state, "ada", "2026-11-14", 6, 0, 1), ["daily"])
        self.assertEqual(threshold_alerts(state, "ada", "2026-11-14", 7, 0, 1), [])

    def test_commands_require_exact_token_and_known_peer(self):
        self.assertEqual(parse_command("secret kes ada", "secret", {"ada"}), ("kes", "ada"))
        self.assertIsNone(parse_command("wrong kes ada", "secret", {"ada"}))
        self.assertIsNone(parse_command("secret kes ../x", "secret", {"../x"}))

class PublicChannelButtonTests(unittest.TestCase):
    def _monitor(self, private_base):
        from bdo_monitor import Monitor
        m = object.__new__(Monitor)
        m.private_base = private_base
        m.url = (private_base or "https://ntfy.sh") + "/konu"
        m.cmd_topic = "komut"
        m.token = "t" * 40
        m.button_token = "tk_buton"
        return m

    def test_buttons_carrying_cmd_token_are_not_sent_to_public_ntfy(self):
        self.assertIsNone(self._monitor("")._actions("ada", include_unblock=True))

    def test_private_server_still_gets_buttons(self):
        actions = self._monitor("https://ntfy.ozel")._actions("ada")
        self.assertTrue(actions)
        self.assertTrue(all("ntfy.ozel" in a["url"] for a in actions))

if __name__ == "__main__":
    unittest.main()
from bdo_monitor import account_peer_counters, payload_for, usage_totals
