using System.Text.Json;
using System.Text.Json.Serialization;

namespace BdoTunnel.Core;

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

    public static AppsDocument MigrateLegacy(string serversText, IEnumerable<WatchedApp> apps)
    {
        var watchedApps = apps.ToList();
        if (watchedApps.Count == 0) watchedApps.Add(new WatchedApp("BlackDesert64.exe", null, true, []));
        return Normalize(new AppsDocument { Apps = watchedApps, ManualPrefixes = ServerList.ParseValidEntries(serversText).ToList() });
    }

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
        ServerPrefix.TryNormalize(prefix.Prefix, out var normalized) && normalized != "92.5.137.228/32"
            ? prefix with { Prefix = normalized }
            : null;
}

public static class AppRoutes
{
    public static IReadOnlyList<string> FullTunnelPrefixes { get; } = ["0.0.0.0/1", "128.0.0.0/1"];

    public static IReadOnlyList<string> BuildRoutes(AppsDocument document, bool fullTunnel) =>
        fullTunnel ? FullTunnelPrefixes : BuildUnion(document);

    public static IReadOnlyList<string> BuildUnion(AppsDocument document)
    {
        var prefixes = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var (prefix, _) in BdoServers.BuiltIn) prefixes.Add(prefix);
        foreach (var prefix in document.ManualPrefixes) if (ServerPrefix.TryNormalize(prefix, out var value) && value != "92.5.137.228/32") prefixes.Add(value);
        foreach (var app in document.Apps.Where(app => app.Enabled))
            foreach (var prefix in app.Prefixes)
                if (ServerPrefix.TryNormalize(prefix.Prefix, out var value) && value != "92.5.137.228/32") prefixes.Add(value);
        return prefixes.ToArray();
    }

    public static RouteDisposition Classify(int bestRouteInterfaceIndex, int tunnelInterfaceIndex) =>
        bestRouteInterfaceIndex == tunnelInterfaceIndex ? RouteDisposition.Tunnel : RouteDisposition.Direct;
}

/// <summary>
/// Oyun içinde gözlenen BDO TR/MENA sunucu ağları. Tünel açılır açılmaz baştan yönlendirilir;
/// böylece oyun sırasında rota eklenip silinmez ve kanal geçişlerinde bağlantı kopmaz.
/// </summary>
public static class BdoServers
{
    public static IReadOnlyList<(string Prefix, string Label)> BuiltIn { get; } =
    [
        ("123.253.173.0/24", "Oyun / kanallar / Solare"),
        ("45.223.26.0/24", "Oyun servisi"),
        ("103.97.48.0/24", "Oyun servisi"),
        ("54.150.104.0/24", "Oyun servisi"),
        ("13.115.152.0/24", "Oyun servisi"),
        ("104.237.62.0/24", "Oyun servisi"),
        ("23.215.2.0/24", "İçerik (CDN)"),
        ("2.17.251.0/24", "İçerik (CDN)"),
        ("23.73.2.0/24", "İçerik (CDN)"),
    ];

    private static readonly Dictionary<string, string> Channels = new(StringComparer.Ordinal)
    {
        ["123.253.173.131:8889"] = "Calpheon 2",
        ["123.253.173.132:8889"] = "Calpheon 1",
        ["123.253.173.137:8889"] = "Serendia 2",
        ["123.253.173.138:8889"] = "Balenos 2",
        ["123.253.173.139:8889"] = "Odyllita 1",
        ["123.253.173.145:8889"] = "Arsha: Anonymous",
        ["123.253.173.147:8889"] = "Balenos 1",
        ["123.253.173.149:8889"] = "Serendia 1",
        ["123.253.173.140:8889"] = "Marni 1",
        ["123.253.173.142:8889"] = "Valencia 1",
        ["123.253.173.143:8889"] = "Arsha",
        ["123.253.173.148:8889"] = "Ulukita 1",
        ["123.253.173.150:8889"] = "Mediah 1",
        ["123.253.173.151:8889"] = "Edania 1",
        ["123.253.173.134:8889"] = "Marni 2 / Solare",
        ["123.253.173.128:8888"] = "Giriş sunucusu",
        ["123.253.173.134:8885"] = "Ortak servis",
        ["123.253.173.129:8884"] = "Ortak servis",
    };

    public static string? ChannelName(string ip, int port) => Channels.TryGetValue($"{ip}:{port}", out var name) ? name : null;

    public static string? LabelFor(string prefix) => BuiltIn.FirstOrDefault(item => item.Prefix == prefix).Label;

    public static bool IsBuiltIn(string prefix) => BuiltIn.Any(item => item.Prefix == prefix);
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
    /// Yeni öğrenilen bir ağ, o ağa açık bir oyun bağlantısı varken yönlendirilirse o bağlantı kopar.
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
