using System.Net;
using AppTunnel.Core;

namespace AppTunnel.Tests;

public class CoreLogicTests
{
    [Fact]
    public void Profile_auto_import_requires_exactly_one_conf_file()
    {
        Assert.Equal("friend.conf", ProfileDiscovery.SelectCandidate(["friend.conf"]));
        Assert.Null(ProfileDiscovery.SelectCandidate([]));
        Assert.Null(ProfileDiscovery.SelectCandidate(["one.conf", "two.conf"]));
        Assert.Null(ProfileDiscovery.SelectCandidate(["readme.txt"]));
    }

    [Fact]
    public void Full_tunnel_is_available_only_with_explicit_setting()
    {
        Assert.False(FullTunnelAccess.IsAllowed(null));
        Assert.False(FullTunnelAccess.IsAllowed("{}"));
        Assert.True(FullTunnelAccess.IsAllowed("{\"AllowFullTunnel\":true}"));
        Assert.False(FullTunnelAccess.IsAllowed("{\"AllowFullTunnel\":false}"));
        Assert.False(FullTunnelAccess.IsAllowed("invalid"));
    }

    [Fact]
    public void Profile_address_is_read_for_identity_display()
        => Assert.Equal("10.66.66.3", WireGuardProfile.GetAddress("[Interface]\nAddress = 10.66.66.3/32\nPrivateKey = secret\n"));

    [Theory]
    [InlineData("10.66.66.3", "10.66.66.")]
    [InlineData("10.70.1.5", "10.70.1.")]
    [InlineData("192.168.200.2", "192.168.200.")]
    [InlineData(null, "10.66.66.")]
    [InlineData("not-an-ip", "10.66.66.")]
    [InlineData("fd00::2", "10.66.66.")]
    public void Tunnel_subnet_prefix_comes_from_the_profile_address(string? address, string expected)
        => Assert.Equal(expected, WireGuardProfile.SubnetPrefix(address));

    [Fact]
    public void Tunnel_subnet_prefix_follows_a_custom_server_subnet()
        => Assert.Equal("10.70.1.", WireGuardProfile.SubnetPrefix(WireGuardProfile.GetAddress("[Interface]\nAddress = 10.70.1.4/32\nPrivateKey = secret\n")));

    [Fact]
    public void Remote_tcp_port_bytes_decode_in_network_order()
        => Assert.Equal(8884, RemotePortDecoder.Decode(0x22, 0xB4));

    [Theory]
    [InlineData(true, false, true, false)]
    [InlineData(true, true, false, true)]
    [InlineData(false, false, false, false)]
    public void Tcp_ack_decisions_control_values_and_safe_adapter_restart(bool enabled, bool gameRunning, bool restart, bool defer)
    {
        Assert.Equal(enabled ? new Dictionary<string, int> { ["TcpAckFrequency"] = 1, ["TCPNoDelay"] = 1 } : new Dictionary<string, int>(), TcpAckOptimization.Values(enabled));
        Assert.Equal(restart, TcpAckOptimization.ShouldRestartAdapter(enabled, gameRunning));
        Assert.Equal(defer, TcpAckOptimization.ShouldDeferRestart(enabled, gameRunning));
    }

    [Fact]
    public void Apps_document_round_trips_apps_and_prefix_seen_times()
    {
        var original = new AppsDocument
        {
            ManualPrefixes = ["9.9.9.0/24"],
            LastGameServerIp = "8.8.8.22",
            LastGameServerPort = 8884,
            Apps = [new WatchedApp("game.exe", "C:\\Games\\game.exe", true,
                [new LearnedPrefix("8.8.8.0/24", DateTimeOffset.Parse("2026-01-01T00:00:00Z"), DateTimeOffset.Parse("2026-01-02T00:00:00Z"))])]
        };
        var decoded = AppsDocumentJson.Deserialize(AppsDocumentJson.Serialize(original));
        Assert.Equal(original.ManualPrefixes, decoded.ManualPrefixes);
        Assert.Equal("game.exe", decoded.Apps[0].ExeName);
        Assert.Equal("C:\\Games\\game.exe", decoded.Apps[0].FullPath);
        Assert.Equal(original.Apps[0].Prefixes[0], decoded.Apps[0].Prefixes[0]);
        Assert.Equal(original.LastGameServerIp, decoded.LastGameServerIp);
        Assert.Equal(original.LastGameServerPort, decoded.LastGameServerPort);
    }

    [Fact]
    public void Apps_document_migrates_legacy_servers_to_manual_prefixes()
    {
        var migrated = AppsDocumentJson.MigrateLegacy("# old list\n8.8.8.8\n9.9.9.0/24\n", [new WatchedApp("game.exe", null, true, [])]);
        Assert.Equal(new[] { "8.8.8.8/32", "9.9.9.0/24" }, migrated.ManualPrefixes);
        Assert.Contains(migrated.Apps, app => app.ExeName == "game.exe");
    }

    [Fact]
    public void Legacy_migration_keeps_valid_prefixes_around_invalid_lines()
    {
        var migrated = AppsDocumentJson.MigrateLegacy("8.8.8.8\nnot-an-ip\n9.9.9.8/24\n", []);
        Assert.Equal(new[] { "8.8.8.8/32", "9.9.9.0/24" }, migrated.ManualPrefixes);
    }

    [Fact]
    public void Apps_json_merges_case_insensitive_duplicate_executable_identities()
    {
        var firstSeen = DateTimeOffset.Parse("2026-01-01T00:00:00Z");
        var lastSeen = DateTimeOffset.Parse("2026-01-03T00:00:00Z");
        var data = new AppsDocument
        {
            Apps =
            [
                new WatchedApp("Game.exe", "C:\\Games\\Game.exe", true, [new LearnedPrefix("8.8.8.0/24", firstSeen, firstSeen)]),
                new WatchedApp("game.EXE", "D:\\Games\\Game.exe", true, [new LearnedPrefix("9.9.9.0/24", lastSeen, lastSeen)])
            ]
        };
        var merged = AppsDocumentJson.Deserialize(AppsDocumentJson.Serialize(data));
        Assert.Single(merged.Apps);
        Assert.Equal(new[] { "8.8.8.0/24", "9.9.9.0/24" }, merged.Apps[0].Prefixes.Select(prefix => prefix.Prefix));
    }

    [Fact]
    public void Route_union_deduplicates_prefixes_across_enabled_apps_and_manual_entries()
    {
        var document = new AppsDocument
        {
            ManualPrefixes = ["8.8.8.0/24", "1.1.1.1/32"],
            Apps = [new WatchedApp("game.exe", null, true, [new LearnedPrefix("8.8.8.0/24", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch), new LearnedPrefix("4.4.4.0/24", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch)]),
                    new WatchedApp("off.exe", null, false, [new LearnedPrefix("5.5.5.0/24", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch)])]
        };
        Assert.Equal(new[] { "1.1.1.1/32", "4.4.4.0/24", "8.8.8.0/24" }, AppRoutes.BuildUnion(document));
    }

    [Fact]
    public void Route_union_has_no_built_in_networks()
        => Assert.Empty(AppRoutes.BuildUnion(new AppsDocument()));

    [Fact]
    public void Route_union_never_routes_the_wireguard_endpoint_into_the_tunnel()
    {
        var document = new AppsDocument { ManualPrefixes = ["198.51.100.0/24", "8.8.8.0/24", "198.51.100.42/32"] };
        Assert.Equal(new[] { "8.8.8.0/24" }, AppRoutes.BuildUnion(document, "198.51.100.42"));
    }

    [Fact]
    public void Legacy_migration_does_not_add_a_default_app()
        => Assert.Empty(AppsDocumentJson.MigrateLegacy("", []).Apps);
    [Theory]
    [InlineData(8, true, RouteDisposition.Tunnel)]
    [InlineData(3, false, RouteDisposition.Direct)]
    public void Route_decision_uses_interface_index(int bestRouteIndex, bool tunnelIndex, RouteDisposition expected)
    {
        Assert.Equal(expected, AppRoutes.Classify(bestRouteIndex, tunnelIndex ? 8 : 9));
    }

    [Fact]
    public void Full_tunnel_uses_two_ipv4_half_default_routes()
    {
        Assert.Equal(new[] { "0.0.0.0/1", "128.0.0.0/1" }, AppRoutes.BuildRoutes(new AppsDocument { ManualPrefixes = ["8.8.8.0/24"] }, true));
    }

    [Fact]
    public void Profile_normalization_forces_split_tunnel_and_strips_dns()
    {
        var profile = WireGuardProfile.Normalize("[Interface]\nPrivateKey = key\nAddress = 10.66.66.2/32\nDNS = 1.1.1.1\nTable = auto\n\n[Peer]\nPublicKey = server\nAllowedIPs = 10.66.66.0/24\nEndpoint = 198.51.100.42:51820\n");
        Assert.Contains("Table = off", profile);
        Assert.Contains("AllowedIPs = 0.0.0.0/0", profile);
        Assert.DoesNotContain("DNS", profile, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Profile_rejects_peer_without_allowed_ips()
    {
        Assert.Throws<FormatException>(() => WireGuardProfile.Normalize("[Interface]\nPrivateKey = key\n\n[Peer]\nPublicKey = server\n"));
    }

    [Fact]
    public void Server_list_parses_ipv4_and_cidr_and_ignores_comments()
    {
        var result = ServerList.Parse("# servers\n8.8.8.7\n1.1.1.0/24\n");
        Assert.Equal(new[] { "1.1.1.0/24", "8.8.8.7/32" }, result);
    }

    [Fact]
    public void Server_list_deduplicates_canonical_prefixes_and_rejects_invalid_ranges()
    {
        var result = ServerList.Parse("8.8.8.7\n8.8.8.7/32\n1.1.1.99/24\n");
        Assert.Equal(new[] { "1.1.1.0/24", "8.8.8.7/32" }, result);
        Assert.Throws<FormatException>(() => ServerList.Parse("0.0.0.0/33"));
        Assert.Throws<FormatException>(() => ServerList.Parse("0.0.0.0/0"));
    }

    [Fact]
    public void Learning_widens_public_ip_deduplicates_and_filters_private_addresses()
    {
        var result = ServerPrefix.FromLearnedAddresses(new[] { "8.8.8.17", "8.8.8.99", "10.1.2.3", "127.0.0.1" }, 24);
        Assert.Equal(new[] { "8.8.8.0/24" }, result);
    }

    [Fact]
    public void Wg_dump_parses_peer_counters_and_handshake()
    {
        const string dump = "private\t51820\t0\nserverkey\tpsk\t198.51.100.42:51820\t0.0.0.0/0\t1710000000\t2048\t4096\t25\n";
        var peer = WireGuardDump.Parse(dump).Single();
        Assert.Equal("serverkey", peer.PublicKey);
        Assert.Equal(1710000000, peer.LatestHandshakeUnix);
        Assert.Equal(2048, peer.ReceiveBytes);
        Assert.Equal(4096, peer.TransmitBytes);
    }

    [Fact]
    public void Ping_statistics_calculates_average_jitter_and_loss()
    {
        var stats = PingStatistics.Calculate(new double?[] { 10, 20, null, 30 });
        Assert.Equal(20, stats.AverageMs);
        Assert.Equal(10, stats.JitterMs);
        Assert.Equal(25, stats.LossPercent);
    }

    [Fact]
    public void Game_ping_target_prefers_live_non_web_connection_then_persisted_endpoint()
    {
        var live = GamePingLogic.SelectTarget([("8.8.8.10", 443), ("8.8.8.11", 8884)], new GameEndpoint("8.8.8.12", 8885));
        Assert.Equal(new GameEndpoint("8.8.8.11", 8884), live);
        Assert.Equal(new GameEndpoint("8.8.8.12", 8885), GamePingLogic.SelectTarget([("8.8.8.10", 443)], new GameEndpoint("8.8.8.12", 8885)));
        Assert.Null(GamePingLogic.SelectTarget([("8.8.8.10", 443)], null));
    }

    [Fact]
    public void Game_ping_verdict_compares_average_and_reports_loss()
    {
        var direct = PingStatistics.Calculate([40d, null, 40d]);
        var tunnel = PingStatistics.Calculate([15d, 15d, 15d]);
        Assert.Equal("Tünel 25 ms daha hızlı, kayıp %33 → %0", GamePingLogic.Verdict(direct, tunnel));
    }

    [Theory]
    [InlineData("10.66.66.2", "10.66.66.2", true)]
    [InlineData("192.168.1.20", "10.66.66.2", false)]
    public void Connection_path_uses_local_address(string local, string tunnel, bool expected)
        => Assert.Equal(expected, ConnectionPath.IsTunnel(local, tunnel));

    [Fact]
    public void Example_app_list_parses_and_contains_only_valid_prefixes()
    {
        var root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "AppTunnel.sln"))) root = Path.GetDirectoryName(root);
        Assert.NotNull(root);
        var document = AppsDocumentJson.Deserialize(File.ReadAllText(Path.Combine(root!, "examples", "apps", "black-desert.json")));
        Assert.Contains(document.Apps, app => app.ExeName == "Black" + "Desert64.exe");
        Assert.NotEmpty(document.ManualPrefixes);
    }
    [Fact]
    public void Resolved_hostname_endpoint_is_available_for_route_filtering()
    {
        const string profile = "[Peer]\nEndpoint = vpn.example.com:51820\n";
        Assert.Equal("203.0.113.7", WireGuardProfile.GetEndpointIp(profile, "203.0.113.7"));
        Assert.Null(WireGuardProfile.GetEndpointIp(profile));
    }
    [Theory]
    [InlineData("[Peer]\nEndpoint = vpn.example.com:51820\n", "vpn.example.com")]
    [InlineData("[Peer]\nEndpoint = 198.51.100.42:51820\n", "198.51.100.42")]
    [InlineData("[Peer]\nPublicKey = x\n", null)]
    public void Endpoint_name_is_read_from_profile(string profile, string? expected)
        => Assert.Equal(expected, WireGuardProfile.GetEndpointName(profile));

    [Fact]
    public async Task Tunnel_coordinator_resolves_hostname_endpoint()
    {
        var events = new List<string>();
        var profilePath = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(profilePath, "[Peer]\nEndpoint = vpn.example.com:51820\n");
            var coordinator = new TunnelCoordinator(new FakeTunnel(events), new FakeRoutes(events), new FakeProfiles(profilePath),
                (host, _) => Task.FromResult(new[] { IPAddress.Parse("203.0.113.7") }));
            await coordinator.StartAsync(CancellationToken.None);
            Assert.Equal(new[] { "install", "bypass:203.0.113.7" }, events);
        }
        finally { File.Delete(profilePath); }
    }

    [Fact]
    public async Task Tunnel_coordinator_refuses_profile_without_endpoint_before_installing()
    {
        var events = new List<string>();
        var profilePath = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(profilePath, "[Peer]\nPublicKey = x\n");
            var coordinator = new TunnelCoordinator(new FakeTunnel(events), new FakeRoutes(events), new FakeProfiles(profilePath));
            await Assert.ThrowsAsync<InvalidOperationException>(() => coordinator.StartAsync(CancellationToken.None));
            Assert.Empty(events);
        }
        finally { File.Delete(profilePath); }
    }
    [Fact]
    public async Task Tunnel_coordinator_installs_bypass_and_cleans_routes_before_service()
    {
        var events = new List<string>();
        var profilePath = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(profilePath, "[Peer]\nEndpoint = 198.51.100.42:51820\n");
            var coordinator = new TunnelCoordinator(new FakeTunnel(events), new FakeRoutes(events), new FakeProfiles(profilePath));
            await coordinator.StartAsync(CancellationToken.None);
            await coordinator.StopAsync(CancellationToken.None);
            Assert.Equal(new[] { "install", "bypass:198.51.100.42", "remove-routes", "uninstall:AppTunnel" }, events);
        }
        finally
        {
            File.Delete(profilePath);
        }
    }

    private sealed class FakeTunnel(List<string> events) : ITunnelService
    {
        public Task InstallAsync(string profilePath, CancellationToken cancellationToken) { events.Add("install"); return Task.CompletedTask; }
        public Task UninstallAsync(string name, CancellationToken cancellationToken) { events.Add("uninstall:" + name); return Task.CompletedTask; }
    }
    private sealed class FakeRoutes(List<string> events) : IRouteManager
    {
        public Task RemoveOwnedRoutesAsync(CancellationToken cancellationToken) { events.Add("remove-routes"); return Task.CompletedTask; }
        public Task AddEndpointBypassAsync(string endpoint, CancellationToken cancellationToken) { events.Add("bypass:" + endpoint); return Task.CompletedTask; }
        public Task AddGameRouteAsync(string prefix, CancellationToken cancellationToken) => Task.CompletedTask;
    }
    private sealed class FakeProfiles(string profilePath) : IProfileStore
    {
        public Task<string?> GetProfilePathAsync(CancellationToken cancellationToken) => Task.FromResult<string?>(profilePath);
    }
}
