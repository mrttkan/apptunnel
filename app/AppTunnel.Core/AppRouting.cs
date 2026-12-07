using System.Text.Json;
using System.Text.Json.Serialization;

namespace AppTunnel.Core;

public sealed record LearnedPrefix(string Prefix, DateTimeOffset FirstSeen, DateTimeOffset LastSeen);
public sealed record WatchedApp(string ExeName, string? FullPath, bool Enabled, IReadOnlyList<LearnedPrefix> Prefixes);
public sealed class AppsDocument
{
    public List<WatchedApp> Apps { get; set; } = [];
    public List<string> ManualPrefixes { get; set; } = [];
    public string? LastGameServerIp { get; set; }
    public int LastGameServerPort { get; set; }
}

public enum RouteDisposition { Direct, Tunnel }

public static class AppsDocumentJson
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    public static string Serialize(AppsDocument document) => JsonSerializer.Serialize(document, Options);

    public static AppsDocument Deserialize(string json)
    {
        var document = JsonSerializer.Deserialize<AppsDocument>(json, Options) ?? new AppsDocument();
        document.Apps ??= [];
        document.ManualPrefixes = ServerList.ParseValidEntries(string.Join(Environment.NewLine, document.ManualPrefixes ?? [])).ToList();
        return Normalize(document);
    }

    public static AppsDocument MigrateLegacy(string serversText, IEnumerable<WatchedApp> apps) =>
        Normalize(new AppsDocument { Apps = apps.ToList(), ManualPrefixes = ServerList.ParseValidEntries(serversText).ToList() });

    private static AppsDocument Normalize(AppsDocument document)
    {
        var normalized = document.Apps.Where(app => !string.IsNullOrWhiteSpace(app.ExeName))
            .Select(app => app with
            {
                ExeName = Path.GetFileName(app.ExeName),
                Prefixes = (app.Prefixes ?? []).Select(NormalizeLearned).Where(prefix => prefix is not null).Select(prefix => prefix!).ToArray()
            })
            .GroupBy(app => app.ExeName, StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                var selected = group.Last();
                var learned = group.SelectMany(app => app.Prefixes)
                    .GroupBy(prefix => prefix.Prefix, StringComparer.Ordinal)
                    .Select(prefixGroup => new LearnedPrefix(prefixGroup.Key, prefixGroup.Min(prefix => prefix.FirstSeen), prefixGroup.Max(prefix => prefix.LastSeen)))
                    .OrderBy(prefix => prefix.Prefix, StringComparer.Ordinal).ToArray();
                return selected with { Enabled = group.Any(app => app.Enabled), Prefixes = learned };
            }).OrderBy(app => app.ExeName, StringComparer.OrdinalIgnoreCase).ToList();
        return new AppsDocument { Apps = normalized, ManualPrefixes = ServerList.ParseValidEntries(string.Join(Environment.NewLine, document.ManualPrefixes)).ToList(), LastGameServerIp = document.LastGameServerIp, LastGameServerPort = document.LastGameServerPort };
    }
    private static LearnedPrefix? NormalizeLearned(LearnedPrefix prefix) =>
        ServerPrefix.TryNormalize(prefix.Prefix, out var normalized) ? prefix with { Prefix = normalized } : null;
}

public static class AppRoutes
{
    public static IReadOnlyList<string> FullTunnelPrefixes { get; } = ["0.0.0.0/1", "128.0.0.0/1"];

    public static IReadOnlyList<string> BuildRoutes(AppsDocument document, bool fullTunnel, string? endpointIp = null) =>
        fullTunnel ? FullTunnelPrefixes : BuildUnion(document, endpointIp);

    /// <summary>
    /// Manual prefixes plus the learned prefixes of enabled apps. A prefix that contains the WireGuard
    /// endpoint is skipped: routing the endpoint into its own tunnel would cut the tunnel.
    /// </summary>
    public static IReadOnlyList<string> BuildUnion(AppsDocument document, string? endpointIp = null)
    {
        var prefixes = new SortedSet<string>(StringComparer.Ordinal);
        void Add(string candidate)
        {
            if (!ServerPrefix.TryNormalize(candidate, out var value)) return;
            if (endpointIp is not null && RoutePlanner.Contains(value, endpointIp)) return;
            prefixes.Add(value);
        }
        foreach (var prefix in document.ManualPrefixes) Add(prefix);
        foreach (var app in document.Apps.Where(app => app.Enabled))
            foreach (var prefix in app.Prefixes) Add(prefix.Prefix);
        return prefixes.ToArray();
    }

    public static RouteDisposition Classify(int bestRouteInterfaceIndex, int tunnelInterfaceIndex) =>
        bestRouteInterfaceIndex == tunnelInterfaceIndex ? RouteDisposition.Tunnel : RouteDisposition.Direct;
}

/// <summary>Fark tabanlı rota planı: var olan rotaya dokunmaz, yalnızca eksikleri ekler, fazlaları kaldırır.</summary>
public static class RoutePlanner
{
    public static (IReadOnlyList<string> Add, IReadOnlyList<string> Remove) Diff(IEnumerable<string> current, IEnumerable<string> desired)
    {
        var have = current.ToHashSet(StringComparer.Ordinal);
        var want = desired.ToHashSet(StringComparer.Ordinal);
        return (want.Where(prefix => !have.Contains(prefix)).OrderBy(prefix => prefix, StringComparer.Ordinal).ToArray(),
                have.Where(prefix => !want.Contains(prefix)).OrderBy(prefix => prefix, StringComparer.Ordinal).ToArray());
    }

    /// <summary>
    /// Yeni öğrenilen bir ağ, o ağa açık bir uygulama bağlantısı varken yönlendirilirse o bağlantı kopar.
    /// Bu yüzden canlı bağlantısı olan yeni ağlar bekletilir ve bağlantı kapanınca eklenir.
    /// </summary>
    public static IReadOnlyList<string> SafeToAdd(IEnumerable<string> missing, IEnumerable<string> liveRemoteIps)
    {
        var live = liveRemoteIps.ToArray();
        return missing.Where(prefix => !live.Any(ip => Contains(prefix, ip))).ToArray();
    }

    public static bool Contains(string prefix, string address)
    {
        if (!ServerPrefix.TryNormalize(prefix, out var normalized) || !System.Net.IPAddress.TryParse(address, out var ip) || ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) return false;
        var parts = normalized.Split('/');
        var network = System.Net.IPAddress.Parse(parts[0]).GetAddressBytes();
        var candidate = ip.GetAddressBytes();
        var bits = int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture);
        for (var i = 0; i < 4; i++)
        {
            var n = Math.Min(8, Math.Max(0, bits));
            var mask = n == 0 ? 0 : (0xff << (8 - n)) & 0xff;
            if ((network[i] & mask) != (candidate[i] & mask)) return false;
            bits -= 8;
        }
        return true;
    }
}
