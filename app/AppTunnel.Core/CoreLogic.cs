using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace AppTunnel.Core;

public static class WireGuardProfile
{
    public static string? GetAddress(string text)
    {
        var inInterface = false;
        foreach (var raw in text.Replace("\r", "").Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("[", StringComparison.Ordinal)) { inInterface = line.Equals("[Interface]", StringComparison.OrdinalIgnoreCase); continue; }
            if (!inInterface) continue;
            var equals = line.IndexOf('=');
            if (equals > 0 && line[..equals].Trim().Equals("Address", StringComparison.OrdinalIgnoreCase))
            {
                var address = line[(equals + 1)..].Trim().Split(',')[0].Trim().Split('/')[0];
                return IPAddress.TryParse(address, out var ip) ? ip.ToString() : null;
            }
        }
        return null;
    }
    /// <summary>Tünel alt ağının sabit varsayılanı (sunucunun WG_SUBNET varsayılanı 10.66.66.0/24).</summary>
    public const string DefaultSubnetPrefix = "10.66.66.";

    /// <summary>
    /// Profil adresinin /24 öneki (10.70.1.5 -> "10.70.1."). Sunucu WG_SUBNET ile başka bir /24
    /// kullanabildiği için arayüz ve rota tespiti sabit 10.66.66. yerine bunu kullanır. Adres yoksa
    /// ya da IPv4 değilse varsayılan döner.
    /// </summary>
    public static string SubnetPrefix(string? address)
    {
        if (address is null || !IPAddress.TryParse(address, out var ip) || ip.AddressFamily != AddressFamily.InterNetwork) return DefaultSubnetPrefix;
        var bytes = ip.GetAddressBytes();
        return $"{bytes[0]}.{bytes[1]}.{bytes[2]}.";
    }

    /// <summary>IPv4 address of the [Peer] Endpoint line (e.g. 198.51.100.42:51820 -> 198.51.100.42); null for hostnames.</summary>
    public static string? GetEndpointHost(string text)
    {
        foreach (var raw in text.Replace("\r", "").Split('\n'))
        {
            var line = raw.Trim();
            var equals = line.IndexOf('=');
            if (equals <= 0 || !line[..equals].Trim().Equals("Endpoint", StringComparison.OrdinalIgnoreCase)) continue;
            var value = line[(equals + 1)..].Trim();
            var colon = value.LastIndexOf(':');
            var host = colon > 0 ? value[..colon] : value;
            return IPAddress.TryParse(host, out var ip) && ip.AddressFamily == AddressFamily.InterNetwork ? ip.ToString() : null;
        }
        return null;
    }
    /// <summary>Host part of the [Peer] Endpoint line (IPv4 address or hostname), or null.</summary>
    public static string? GetEndpointName(string text)
    {
        foreach (var raw in text.Replace("\r", "").Split('\n'))
        {
            var line = raw.Trim();
            var equals = line.IndexOf('=');
            if (equals <= 0 || !line[..equals].Trim().Equals("Endpoint", StringComparison.OrdinalIgnoreCase)) continue;
            var value = line[(equals + 1)..].Trim();
            var colon = value.LastIndexOf(':');
            var host = (colon > 0 ? value[..colon] : value).Trim();
            return host.Length == 0 ? null : host;
        }
        return null;
    }
    /// <summary>IPv4 endpoint address from a literal profile endpoint or its resolved hostname.</summary>
    public static string? GetEndpointIp(string text, string? resolvedHostnameIp = null)
    {
        var literal = GetEndpointHost(text);
        if (literal is not null) return literal;
        if (GetEndpointName(text) is null || !IPAddress.TryParse(resolvedHostnameIp, out var resolved) || resolved.AddressFamily != AddressFamily.InterNetwork) return null;
        return resolved.ToString();
    }

    public static string Normalize(string text)
    {
        var lines = text.Replace("\r", "").Split('\n');
        var output = new List<string>();
        var inInterface = false;
        var inPeer = false;
        var sawInterface = false;
        var sawPeer = false;
        var tableWritten = false;
        var peerAllowedWritten = false;
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.StartsWith("[", StringComparison.Ordinal) && line.EndsWith("]", StringComparison.Ordinal))
            {
                if (inInterface && !tableWritten) { output.Add("Table = off"); tableWritten = true; }
                if (inPeer && !peerAllowedWritten) throw new FormatException("Her [Peer] bölümü AllowedIPs alanı içermelidir.");
                inInterface = line.Equals("[Interface]", StringComparison.OrdinalIgnoreCase);
                inPeer = line.Equals("[Peer]", StringComparison.OrdinalIgnoreCase);
                if (inInterface) sawInterface = true;
                if (inPeer) sawPeer = true;
                peerAllowedWritten = false;
                output.Add(line);
                continue;
            }
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith(';')) { output.Add(raw); continue; }
            var equals = line.IndexOf('=');
            var key = equals < 0 ? "" : line[..equals].Trim();
            if (key.Equals("DNS", StringComparison.OrdinalIgnoreCase)) continue;
            if (inInterface && key.Equals("Table", StringComparison.OrdinalIgnoreCase))
            {
                if (!tableWritten) output.Add("Table = off");
                tableWritten = true;
                continue;
            }
            if (inPeer && key.Equals("AllowedIPs", StringComparison.OrdinalIgnoreCase))
            {
                if (!peerAllowedWritten) output.Add("AllowedIPs = 0.0.0.0/0");
                peerAllowedWritten = true;
                continue;
            }
            output.Add(raw);
        }
        if (!sawInterface) throw new FormatException("Profilde [Interface] bölümü bulunamadı.");
        if (inPeer && !peerAllowedWritten) throw new FormatException("[Peer] bölümü AllowedIPs alanı içermelidir.");
        if (!sawPeer) throw new FormatException("Profilde [Peer] bölümü bulunamadı.");
        if (inInterface && !tableWritten) output.Add("Table = off");
        return string.Join(Environment.NewLine, output).Trim() + Environment.NewLine;
    }
}

public static class ProfileDiscovery
{
    public static string? SelectCandidate(IEnumerable<string> fileNames)
    {
        var candidates = fileNames.Where(name => string.Equals(Path.GetExtension(name), ".conf", StringComparison.OrdinalIgnoreCase)).ToArray();
        return candidates.Length == 1 ? candidates[0] : null;
    }
}

public static class FullTunnelAccess
{
    public static bool IsAllowed(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return false;
        try { using var document = System.Text.Json.JsonDocument.Parse(json); return document.RootElement.TryGetProperty("AllowFullTunnel", out var value) && value.ValueKind == System.Text.Json.JsonValueKind.True; }
        catch (System.Text.Json.JsonException) { return false; }
    }
}

public static class ServerList
{
    public static IReadOnlyList<string> Parse(string text)
    {
        var result = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var raw in text.Replace("\r", "").Split('\n'))
        {
            var item = raw.Split('#', 2)[0].Trim();
            if (item.Length == 0) continue;
            if (!ServerPrefix.TryNormalize(item, out var normalized)) throw new FormatException($"Geçersiz IPv4/CIDR: {item}");
            result.Add(normalized);
        }
        return result.ToArray();
    }

    public static IReadOnlyList<string> ParseValidEntries(string text)
    {
        var result = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var raw in text.Replace("\r", "").Split('\n'))
        {
            var item = raw.Split('#', 2)[0].Trim();
            if (ServerPrefix.TryNormalize(item, out var normalized)) result.Add(normalized);
        }
        return result.ToArray();
    }
}

public static class ServerPrefix
{
    private static readonly (uint Network, uint Mask)[] NonPublic =
    {
        (0x00000000, 0xff000000), (0x0a000000, 0xff000000), (0x64400000, 0xffc00000),
        (0x7f000000, 0xff000000), (0xa9fe0000, 0xffff0000), (0xac100000, 0xfff00000),
        (0xc0000000, 0xffffff00), (0xc0000200, 0xffffff00), (0xc0a80000, 0xffff0000),
        (0xc6120000, 0xfffe0000), (0xc6336400, 0xffffff00), (0xcb007100, 0xffffff00),
        (0xe0000000, 0xf0000000), (0xf0000000, 0xf0000000)
    };

    public static IReadOnlyList<string> FromLearnedAddresses(IEnumerable<string> addresses, int prefixLength = 24)
    {
        if (prefixLength is < 8 or > 32) throw new ArgumentOutOfRangeException(nameof(prefixLength));
        var results = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var address in addresses)
        {
            if (!TryGetV4(address, out var value) || IsNonPublic(value)) continue;
            var mask = prefixLength == 0 ? 0u : uint.MaxValue << (32 - prefixLength);
            results.Add($"{Format(value & mask)}/{prefixLength}");
        }
        return results.ToArray();
    }

    public static bool TryNormalize(string value, out string normalized)
    {
        normalized = "";
        var pieces = value.Split('/');
        if (pieces.Length > 2 || !TryGetV4(pieces[0], out var ip)) return false;
        var prefix = 32;
        if (pieces.Length == 2 && (!int.TryParse(pieces[1], NumberStyles.None, CultureInfo.InvariantCulture, out prefix) || prefix is < 8 or > 32)) return false;
        var mask = prefix == 0 ? 0u : uint.MaxValue << (32 - prefix);
        normalized = $"{Format(ip & mask)}/{prefix}";
        return true;
    }

    private static bool IsNonPublic(uint address) => NonPublic.Any(range => (address & range.Mask) == range.Network);
    private static bool TryGetV4(string value, out uint parsed)
    {
        parsed = 0;
        if (!IPAddress.TryParse(value, out var ip) || ip.AddressFamily != AddressFamily.InterNetwork) return false;
        parsed = ToUInt32(ip);
        return true;
    }
    private static uint ToUInt32(IPAddress ip) => BitConverter.ToUInt32(ip.GetAddressBytes().Reverse().ToArray());
    private static string Format(uint ip) => new IPAddress(BitConverter.GetBytes(ip).Reverse().ToArray()).ToString();
}

public sealed record WgPeer(string PublicKey, long LatestHandshakeUnix, long ReceiveBytes, long TransmitBytes);
public static class WireGuardDump
{
    public static IReadOnlyList<WgPeer> Parse(string dump)
    {
        var peers = new List<WgPeer>();
        var lines = dump.Replace("\r", "").Split('\n');
        foreach (var line in lines.Skip(1))
        {
            var fields = line.Split('\t');
            if (fields.Length < 8 || !long.TryParse(fields[4], out var handshake) || !long.TryParse(fields[5], out var rx) || !long.TryParse(fields[6], out var tx)) continue;
            peers.Add(new WgPeer(fields[0], handshake, rx, tx));
        }
        return peers;
    }
}

public sealed record PingSummary(double? CurrentMs, double AverageMs, double JitterMs, double LossPercent);

public sealed record GameEndpoint(string Ip, int Port);

public static class GamePingLogic
{
    /// <summary>
    /// Picks the connection to measure: the most recent live connection to a public address that is not
    /// plain HTTPS (443 is usually CDN/web traffic, not the app's own server); otherwise the remembered one.
    /// </summary>
    public static GameEndpoint? SelectTarget(IEnumerable<(string Ip, int Port)> liveConnections, GameEndpoint? persisted)
    {
        var live = liveConnections.ToArray();
        foreach (var connection in live.Reverse())
            if (connection.Port != 443 && ServerPrefix.FromLearnedAddresses([connection.Ip], 32).Count > 0)
                return new GameEndpoint(connection.Ip, connection.Port);
        return persisted is { Port: not 443 } && ServerPrefix.FromLearnedAddresses([persisted.Ip], 32).Count > 0 ? persisted : null;
    }

    public static string Verdict(PingSummary direct, PingSummary tunnel)
    {
        if (direct.CurrentMs is null || tunnel.CurrentMs is null)
            return "Tünel karşılaştırması için yeterli ölçüm yok";
        var difference = Math.Abs(direct.AverageMs - tunnel.AverageMs);
        var direction = tunnel.AverageMs < direct.AverageMs ? "daha hızlı" : tunnel.AverageMs > direct.AverageMs ? "daha yavaş" : "aynı hızda";
        var result = $"Tünel {difference:0} ms {direction}";
        if (direct.LossPercent > 0 || tunnel.LossPercent > 0)
            result += $", kayıp %{direct.LossPercent:0} → %{tunnel.LossPercent:0}";
        return result;
    }
}

public static class ConnectionPath
{
    public static bool IsTunnel(string localAddress, string tunnelAddress)
        => IPAddress.TryParse(localAddress, out var local) && IPAddress.TryParse(tunnelAddress, out var tunnel)
            && local.AddressFamily == AddressFamily.InterNetwork && tunnel.AddressFamily == AddressFamily.InterNetwork && local.Equals(tunnel);
}

public static class TcpAckOptimization
{
    public static IReadOnlyDictionary<string, int> Values(bool enabled) => enabled
        ? new Dictionary<string, int> { ["TcpAckFrequency"] = 1, ["TCPNoDelay"] = 1 }
        : new Dictionary<string, int>();

    public static bool ShouldRestartAdapter(bool valuesWereWrittenAfterAdapterUp, bool watchedGameRunning)
        => valuesWereWrittenAfterAdapterUp && !watchedGameRunning;

    public static bool ShouldDeferRestart(bool valuesWereWrittenAfterAdapterUp, bool watchedGameRunning)
        => valuesWereWrittenAfterAdapterUp && watchedGameRunning;
}

public static class RemotePortDecoder
{
    public static int Decode(byte highNetworkByte, byte lowNetworkByte) => (highNetworkByte << 8) | lowNetworkByte;
}

public static class PingStatistics
{
    public static PingSummary Calculate(IReadOnlyList<double?> samples)
    {
        if (samples.Count == 0) return new PingSummary(null, 0, 0, 100);
        var successes = samples.Where(sample => sample.HasValue && double.IsFinite(sample.Value) && sample.Value >= 0).Select(sample => sample!.Value).ToArray();
        var average = successes.Length == 0 ? 0 : successes.Average();
        var jitter = successes.Length < 2 ? 0 : successes.Zip(successes.Skip(1), (a, b) => Math.Abs(b - a)).Average();
        return new PingSummary(samples[^1], average, jitter, 100d * (samples.Count - successes.Length) / samples.Count);
    }
}

public interface ITunnelService { Task InstallAsync(string profilePath, CancellationToken cancellationToken); Task UninstallAsync(string name, CancellationToken cancellationToken); }
public interface IRouteManager { Task RemoveOwnedRoutesAsync(CancellationToken cancellationToken); Task AddEndpointBypassAsync(string endpoint, CancellationToken cancellationToken); Task AddGameRouteAsync(string prefix, CancellationToken cancellationToken); }
public interface IProfileStore { Task<string?> GetProfilePathAsync(CancellationToken cancellationToken); }
public sealed class TunnelCoordinator(ITunnelService tunnel, IRouteManager routes, IProfileStore profiles,
    Func<string, CancellationToken, Task<IPAddress[]>>? resolve = null)
{
    private readonly Func<string, CancellationToken, Task<IPAddress[]>> resolveHost = resolve ?? Dns.GetHostAddressesAsync;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var path = await profiles.GetProfilePathAsync(cancellationToken) ?? throw new InvalidOperationException("Önce WireGuard profili ekleyin.");
        var text = await File.ReadAllTextAsync(path, cancellationToken);
        var endpoint = WireGuardProfile.GetEndpointHost(text) ?? await ResolveIpv4Async(WireGuardProfile.GetEndpointName(text), cancellationToken);
        await tunnel.InstallAsync(path, cancellationToken);
        await routes.AddEndpointBypassAsync(endpoint, cancellationToken);
    }

    private async Task<string> ResolveIpv4Async(string? host, CancellationToken cancellationToken)
    {
        if (host is null) throw new InvalidOperationException("Profilde [Peer] Endpoint satırı yok.");
        var addresses = await resolveHost(host, cancellationToken);
        return addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)?.ToString()
            ?? throw new InvalidOperationException($"Endpoint adı IPv4 adresine çözülemedi: {host}");
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await routes.RemoveOwnedRoutesAsync(cancellationToken);
        await tunnel.UninstallAsync("AppTunnel", cancellationToken);
    }

    public async Task CleanupAsync(CancellationToken cancellationToken) => await StopAsync(cancellationToken);
}