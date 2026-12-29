using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using AppTunnel.Core;

namespace AppTunnel.App;

public sealed class AppSettings
{
    public int Version { get; set; } = 1;
    public int LearnedPrefixLength { get; set; } = 24;
    public bool RouteNewServersImmediately { get; set; } = true;
    public bool FullTunnel { get; set; }
    public bool AllowFullTunnel { get; set; }
    public bool StartWithWindows { get; set; }
    public bool AutoConnectWithGame { get; set; }
    public List<string> ProcessNames { get; set; } = [];
    public double LastOffAverageMs { get; set; }
    public bool TcpAckOptimizationEnabled { get; set; } = true;
    public bool TcpAckAdapterRestartPending { get; set; }
    public List<string> PhysicalTcpAckOwnedValues { get; set; } = [];
}

public interface ITcpAckRegistry
{
    object? GetValue(string interfaceId, string name);
    void SetValue(string interfaceId, string name, int value);
    void DeleteValue(string interfaceId, string name);
}

public sealed class WindowsTcpAckRegistry : ITcpAckRegistry
{
    private static string PathFor(string id) => @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\{" + id.Trim('{', '}') + "}";
    public object? GetValue(string interfaceId, string name)
    {
        using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(PathFor(interfaceId));
        return key?.GetValue(name);
    }
    public void SetValue(string interfaceId, string name, int value)
    {
        using var key = Microsoft.Win32.Registry.LocalMachine.CreateSubKey(PathFor(interfaceId), true);
        key.SetValue(name, value, Microsoft.Win32.RegistryValueKind.DWord);
    }
    public void DeleteValue(string interfaceId, string name)
    {
        using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(PathFor(interfaceId), true);
        key?.DeleteValue(name, false);
    }
}

public sealed class AppServices : ITunnelService, IRouteManager, IProfileStore
{
    public static bool DryRun { get; private set; } = Environment.GetEnvironmentVariable("APPTUNNEL_DRYRUN") == "1" || Environment.GetCommandLineArgs().Contains("--dry-run", StringComparer.OrdinalIgnoreCase) || Environment.GetCommandLineArgs().Contains("--demo-data", StringComparer.OrdinalIgnoreCase);
    public static readonly string DataDirectory = DryRun
        ? (Environment.GetEnvironmentVariable("APPTUNNEL_DRYRUN_DIR") ?? Path.Combine(Path.GetTempPath(), $"AppTunnel-dryrun-{Environment.ProcessId}"))
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AppTunnel");
    public static readonly string ProfilePath = Path.Combine(DataDirectory, "AppTunnel.conf");
    public static readonly string ServersPath = Path.Combine(DataDirectory, "servers.txt");
    public static readonly string AppsPath = Path.Combine(DataDirectory, "apps.json");
    public static readonly string SettingsPath = Path.Combine(DataDirectory, "settings.json");
    public static readonly string LogPath = Path.Combine(DataDirectory, "log.txt");
    private static readonly string RoutesPath = Path.Combine(DataDirectory, "owned-routes.json");
    private static readonly string ServiceMarkerPath = Path.Combine(DataDirectory, "owned-service.marker");
    private static readonly string WgPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WireGuard", "wg.exe");
    private static readonly string WireguardPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WireGuard", "wireguard.exe");
    private readonly HashSet<string> ownedRoutes = new(StringComparer.Ordinal);
    private string? resolvedEndpointIp;
    private bool ownsTunnelService;
    private string? vmRouteAddress;
    private readonly ITcpAckRegistry tcpAckRegistry;
    private readonly SemaphoreSlim saveGate = new(1, 1);
    private readonly object logGate = new();
    private readonly LinkedList<string> logTail = new();
    private const int LogTailLines = 400;

    public AppServices(bool dryRun = false, ITcpAckRegistry? tcpAckRegistry = null)
    {
        this.tcpAckRegistry = tcpAckRegistry ?? new WindowsTcpAckRegistry();
        DryRun |= dryRun;
        try { Directory.CreateDirectory(DataDirectory); if (!DryRun) RestrictDirectory(DataDirectory); }
        catch (Exception ex) { Log("Veri klasörü oluşturulamadı: " + ex); }
        LoadOwnedRoutes();
        try
        {
            if (File.Exists(LogPath))
                foreach (var line in File.ReadLines(LogPath).TakeLast(LogTailLines)) logTail.AddLast(line);
        }
        catch { }
    }
    private string? cachedProfileText;
    private DateTime cachedProfileWriteUtc;

    private string? ReadProfileTextCached()
    {
        try
        {
            if (!File.Exists(ProfilePath)) { cachedProfileText = null; cachedProfileWriteUtc = default; return null; }
            var writeUtc = File.GetLastWriteTimeUtc(ProfilePath);
            if (cachedProfileText is not null && writeUtc == cachedProfileWriteUtc) return cachedProfileText;
            cachedProfileText = File.ReadAllText(ProfilePath);
            cachedProfileWriteUtc = writeUtc;
            return cachedProfileText;
        }
        catch { return null; }
    }

    public AppSettings Settings { get; private set; } = new();
    public string? ProfileAddress => ReadProfileTextCached() is { } text ? WireGuardProfile.GetAddress(text) : null;
    public string? EndpointIp => ReadProfileTextCached() is { } text ? WireGuardProfile.GetEndpointIp(text, resolvedEndpointIp) : null;
    public List<string> KnownServers { get; set; } = [];
    public AppsDocument Apps { get; set; } = new();
    public string LastLog { get { lock (logGate) return string.Join(Environment.NewLine, logTail); } }
    public int LogVersion { get; private set; }
    /// <summary>Uygulamanın eklediği uygulama rotaları (sunucu /32 rotası hariç).</summary>
    public IReadOnlyCollection<string> OwnedGameRoutes
    {
        get
        {
            var subnet = TunnelSubnetPrefix;
            return ownedRoutes.Where(route => route != vmRouteAddress + "/32" && !route.StartsWith(subnet, StringComparison.Ordinal)).ToArray();
        }
    }
    /// <summary>Tünel alt ağı profildeki Address satırından okunur; sunucu WG_SUBNET ile 10.66.66.0/24 dışında bir /24 kullanabilir.</summary>
    private string TunnelSubnetPrefix => WireGuardProfile.SubnetPrefix(ProfileAddress);
    public int TunnelInterfaceIndex => FindTunnelInterface();
    public Action<string>? Progress { get; set; }

    private void ReportProgress(string message)
    {
        Log(message);
        Progress?.Invoke(message);
    }

    [System.Runtime.InteropServices.DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetBestRoute(uint destination, uint source, out BestRouteRow route);
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct BestRouteRow
    {
        public uint Destination, Mask, Policy, NextHop, InterfaceIndex, Type, Protocol, Age, NextHopAs;
        public uint Metric1, Metric2, Metric3, Metric4, Metric5;
    }
    public bool IsBestRouteTunnel(string remoteIp, int tunnelIndex)
    {
        if (DryRun || tunnelIndex < 0 || !IPAddress.TryParse(remoteIp, out var ip) || ip.AddressFamily != AddressFamily.InterNetwork) return false;
        try { return GetBestRoute(BitConverter.ToUInt32(ip.GetAddressBytes()), 0, out var route) == 0 && route.InterfaceIndex == (uint)tunnelIndex && AppRoutes.Classify((int)route.InterfaceIndex, tunnelIndex) == RouteDisposition.Tunnel; }
        catch { return false; }
    }
    public string? TunnelAddress
    {
        get
        {
            var text = ReadProfileTextCached();
            if (text is null) return null;
            foreach (var line in text.Split('\n'))
                if (line.TrimStart().StartsWith("Address", StringComparison.OrdinalIgnoreCase) && line.Contains('='))
                    return line[(line.IndexOf('=') + 1)..].Trim().Split(',')[0].Split('/')[0];
            return null;
        }
    }

    public async Task ApplyTunnelTcpAckAsync(bool enabled, bool watchedGameRunning, CancellationToken ct, bool waitForAdapter = false)
    {
        if (DryRun) { Log($"DRY-RUN: TCP ACK arayüz ayarı no-op (enabled={enabled})"); return; }
        var nic = FindTunnelNetworkInterface();
        if (nic is null && enabled && waitForAdapter)
        {
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (nic is null && DateTime.UtcNow < deadline) { await Task.Delay(200, ct); nic = FindTunnelNetworkInterface(); }
        }
        if (nic is null) { Log("TCP ACK: AppTunnel arayüz kayıt defteri anahtarı henüz yok."); return; }
        if (enabled)
        {
            var changed = !Equals(tcpAckRegistry.GetValue(nic.Id, "TcpAckFrequency"), 1) || !Equals(tcpAckRegistry.GetValue(nic.Id, "TCPNoDelay"), 1);
            tcpAckRegistry.SetValue(nic.Id, "TcpAckFrequency", 1);
            tcpAckRegistry.SetValue(nic.Id, "TCPNoDelay", 1);
            if (changed) Log($"TCP ACK değerleri yazıldı: {nic.Name} {{{nic.Id}}}.");
            if ((changed || Settings.TcpAckAdapterRestartPending) && nic.OperationalStatus == OperationalStatus.Up)
            {
                if (TcpAckOptimization.ShouldDeferRestart(true, watchedGameRunning))
                {
                    Settings.TcpAckAdapterRestartPending = true;
                    Log("TCP ACK arayüz yeniden başlatması ertelendi: izlenen uygulama çalışıyor; sonraki tünel başlangıcında uygulanacak.");
                }
                else if (TcpAckOptimization.ShouldRestartAdapter(true, watchedGameRunning))
                {
                    await RunAsync("netsh.exe", ["interface", "set", "interface", $"name={nic.Name}", "admin=disabled"], ct);
                    await Task.Delay(700, ct);
                    await RunAsync("netsh.exe", ["interface", "set", "interface", $"name={nic.Name}", "admin=enabled"], ct);
                    Settings.TcpAckAdapterRestartPending = false;
                    Log($"Yalnızca AppTunnel arayüzü yeniden başlatıldı: {nic.Name}.");
                }
            }
            else if (nic.OperationalStatus != OperationalStatus.Up) Settings.TcpAckAdapterRestartPending = false;
        }
        else
        {
            tcpAckRegistry.DeleteValue(nic.Id, "TcpAckFrequency");
            tcpAckRegistry.DeleteValue(nic.Id, "TCPNoDelay");
            Settings.TcpAckAdapterRestartPending = false;
            Log($"TCP ACK değerleri kaldırıldı: {nic.Name} {{{nic.Id}}}.");
        }
    }

    public string GetPhysicalTcpAckStatus()
    {
        if (DryRun) return "DRY-RUN: kayıt defteri okunmadı.";
        var lines = new List<string>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces().Where(IsPhysicalAdapter))
        {
            try
            {
                var ack = tcpAckRegistry.GetValue(nic.Id, "TcpAckFrequency")?.ToString() ?? "varsayılan";
                var noDelay = tcpAckRegistry.GetValue(nic.Id, "TCPNoDelay")?.ToString() ?? "varsayılan";
                lines.Add($"{nic.Name}: TcpAckFrequency={ack}, TCPNoDelay={noDelay}");
            }
            catch (Exception ex) { lines.Add($"{nic.Name}: okunamadı ({ex.Message})"); }
        }
        return lines.Count == 0 ? "Fiziksel ağ kartı bulunamadı." : string.Join(Environment.NewLine, lines);
    }

    public void ApplyPhysicalTcpAck(bool enabled)
    {
        if (DryRun) { Log($"DRY-RUN: tüm ağ kartları TCP ACK no-op (enabled={enabled})"); return; }
        Settings.PhysicalTcpAckOwnedValues ??= [];
        if (enabled)
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces().Where(IsPhysicalAdapter))
            {
                foreach (var name in new[] { "TcpAckFrequency", "TCPNoDelay" })
                {
                    if (tcpAckRegistry.GetValue(nic.Id, name) is not null) continue;
                    tcpAckRegistry.SetValue(nic.Id, name, 1);
                    var owned = $"{nic.Id}|{name}";
                    if (!Settings.PhysicalTcpAckOwnedValues.Contains(owned, StringComparer.OrdinalIgnoreCase)) Settings.PhysicalTcpAckOwnedValues.Add(owned);
                    Log($"Fiziksel TCP ACK değeri eklendi: {nic.Name} {name}=1.");
                }
            }
        }
        else
        {
            foreach (var item in Settings.PhysicalTcpAckOwnedValues.ToArray())
            {
                var split = item.Split('|', 2);
                if (split.Length != 2) continue;
                tcpAckRegistry.DeleteValue(split[0], split[1]);
                Log($"Uygulamanın eklediği fiziksel TCP ACK değeri geri alındı: {split[0]} {split[1]}.");
            }
            Settings.PhysicalTcpAckOwnedValues.Clear();
        }
    }

    private NetworkInterface? FindTunnelNetworkInterface()
    {
        var subnet = TunnelSubnetPrefix;
        return NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => n.Name.Equals("AppTunnel", StringComparison.OrdinalIgnoreCase)
            || n.Description.Contains("AppTunnel", StringComparison.OrdinalIgnoreCase)
            || n.GetIPProperties().UnicastAddresses.Any(a => a.Address.ToString().StartsWith(subnet, StringComparison.Ordinal)));
    }

    private static bool IsPhysicalAdapter(NetworkInterface nic)
        => nic.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211
            && !new[] { "virtual", "hyper-v", "vmware", "virtualbox", "wireguard", "tap-", "tunnel", "loopback", "docker", "vpn" }
                .Any(term => nic.Name.Contains(term, StringComparison.OrdinalIgnoreCase) || nic.Description.Contains(term, StringComparison.OrdinalIgnoreCase));
    public string? PhysicalIpv4Address(int interfaceIndex)
    {
        try
        {
            var nic = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => n.GetIPProperties().GetIPv4Properties()?.Index == interfaceIndex);
            return nic?.GetIPProperties().UnicastAddresses.FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork)?.Address.ToString();
        }
        catch { return null; }
    }
    public string? PhysicalAddressForEndpoint(string remoteIp)
    {
        // The app's target may now resolve through AppTunnel. Select the physical interface
        // from the WireGuard endpoint bypass route instead, then bind the direct probe to it.
        string? endpoint = null;
        try
        {
            var text = ReadProfileTextCached();
            if (text is not null)
            {
                foreach (var line in text.Split('\n'))
                {
                    var trimmed = line.Trim();
                    if (!trimmed.StartsWith("Endpoint", StringComparison.OrdinalIgnoreCase) || !trimmed.Contains('=')) continue;
                    var hostPort = trimmed[(trimmed.IndexOf('=') + 1)..].Trim();
                    var host = hostPort[..hostPort.LastIndexOf(':')];
                    if (IPAddress.TryParse(host, out var parsed) && parsed.AddressFamily == AddressFamily.InterNetwork) endpoint = host;
                    break;
                }
            }
            if (endpoint is null) { Log("Profilde IPv4 Endpoint yok; doğrudan yol ölçümü atlandı."); return null; }
            if (!IPAddress.TryParse(endpoint, out var ip)) return null;
            return GetBestRoute(BitConverter.ToUInt32(ip.GetAddressBytes()), 0, out var route) == 0 ? PhysicalIpv4Address((int)route.InterfaceIndex) : null;
        }
        catch { return null; }
    }

    public async Task InitializeAsync(CancellationToken ct)
    {
        try { Settings = await ReadJsonAsync(SettingsPath, new AppSettings(), ct); }
        catch (Exception ex) { Settings = new AppSettings(); Log("Ayarlar okunamadı, varsayılanlar kullanılıyor: " + ex); }
        Settings ??= new AppSettings();
        Settings.ProcessNames ??= [];
        Settings.PhysicalTcpAckOwnedValues ??= [];
        if (Settings.Version < 2) { Settings.RouteNewServersImmediately = true; Settings.Version = 2; }
        // v7: yeni sunucular artık güvenli şekilde (canlı bağlantı yokken) eklenir; rota silip ekleme yok.
        if (Settings.Version < 3) { Settings.RouteNewServersImmediately = true; Settings.TcpAckOptimizationEnabled = true; Settings.Version = 3; }
        var shipped = Path.Combine(AppContext.BaseDirectory, "servers.txt");
        var shippedList = "";
        var storedList = "";
        try { if (File.Exists(shipped)) shippedList = await File.ReadAllTextAsync(shipped, ct); } catch (Exception ex) { Log("Dağıtım sunucu listesi okunamadı: " + ex.Message); }
        try { if (File.Exists(ServersPath)) storedList = await File.ReadAllTextAsync(ServersPath, ct); } catch (Exception ex) { Log("Eski sunucu listesi okunamadı: " + ex.Message); }
        try
        {
            if (File.Exists(AppsPath)) Apps = AppsDocumentJson.Deserialize(await File.ReadAllTextAsync(AppsPath, ct));
            else Apps = AppsDocumentJson.MigrateLegacy(shippedList + Environment.NewLine + storedList, []);
        }
        catch (Exception ex) { Apps = AppsDocumentJson.MigrateLegacy(shippedList + Environment.NewLine + storedList, []); Log("apps.json bozuk, sunucu listesiyle yeniden oluşturuldu: " + ex.Message); }
        KnownServers = Apps.ManualPrefixes.ToList();
        try { await SaveAppsAsync(ct); await SaveServersAsync(ct); } catch (Exception ex) { Log("Başlangıç verisi kaydedilemedi: " + ex.Message); }
        if (!DryRun)
        {
            try
            {
                CleanupOwnedRoutes();
                if (File.Exists(ServiceMarkerPath))
                {
                    ownsTunnelService = true;
                    await UninstallAsync("AppTunnel", ct);
                }
                else
                {
                    var service = await RunAsync("sc.exe", ["query", "WireGuardTunnel$AppTunnel"], ct, allowFailure: true);
                    if (service.ExitCode == 0) Log("Var olan AppTunnel hizmeti bulundu. Tüneli açarken çakışırsa WireGuard GUI'de AppTunnel'i kapatıp kaldırın.");
                }
            }
            catch (Exception ex) { Log("Eski tünel temizlenemedi: " + ex); }
            ApplyAutostart();
        }
        Log("Uygulama hazırlandı.");
    }

    public async Task SaveAppsAsync(CancellationToken ct)
    {
        await saveGate.WaitAsync(ct);
        try { await SaveAppsCoreAsync(ct); }
        finally { saveGate.Release(); }
    }
    private async Task SaveAppsCoreAsync(CancellationToken ct)
    {
        Apps.ManualPrefixes = ServerList.Parse(string.Join(Environment.NewLine, KnownServers)).ToList();
        KnownServers = Apps.ManualPrefixes.ToList();
        await File.WriteAllTextAsync(AppsPath, AppsDocumentJson.Serialize(Apps), ct);
        Settings.ProcessNames = Apps.Apps.Where(app => app.Enabled).Select(app => app.ExeName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        await File.WriteAllTextAsync(SettingsPath, JsonSerializer.Serialize(Settings, new JsonSerializerOptions { WriteIndented = true }), ct);
    }

    public async Task ImportProfileAsync(string text, CancellationToken ct)
    {
        var normalized = WireGuardProfile.Normalize(text);
        resolvedEndpointIp = null;
        await File.WriteAllTextAsync(ProfilePath, normalized, ct);
        if (!DryRun) RestrictFile(ProfilePath);
        Log("WireGuard profili içe aktarıldı.");
    }
    public async Task<string?> GetProfilePathAsync(CancellationToken ct) => File.Exists(ProfilePath) ? ProfilePath : null;

    public async Task InstallAsync(string profilePath, CancellationToken cancellationToken)
    {
        if (DryRun) { Log("DRY-RUN: WireGuard tünel hizmeti kurulum no-op: " + profilePath); return; }
        if (App.SimulateMissingWireGuard) throw new FileNotFoundException("WireGuard kurulu değil.");
        if (!File.Exists(WireguardPath)) throw new FileNotFoundException("WireGuard kurulu değil.");
        if (FindTunnelInterface() >= 0) throw new InvalidOperationException("AppTunnel arayüzü zaten var. WireGuard GUI'de AppTunnel tünelini kapatıp kaldırın, sonra yeniden deneyin.");
        var existing = await RunAsync("sc.exe", ["query", "WireGuardTunnel$AppTunnel"], cancellationToken, allowFailure: true);
        if (existing.ExitCode == 0) throw new InvalidOperationException("AppTunnel hizmeti zaten var (muhtemelen WireGuard GUI tarafından içe aktarıldı). WireGuard GUI'de AppTunnel'i kapatıp kaldırın, sonra yeniden deneyin.");
        ReportProgress("WireGuard tünel hizmeti kuruluyor…");
        ownsTunnelService = true;
        File.WriteAllText(ServiceMarkerPath, "owned");
        var result = await RunAsync(WireguardPath, ["/installtunnelservice", profilePath], cancellationToken);
        Log($"Hizmet kurulumu başarılı (çıkış kodu {result.ExitCode}): {result.Output}");
        ReportProgress("AppTunnel ağ arayüzü bekleniyor…");
        for (var i = 0; i < 30; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (FindTunnelInterface() >= 0) return;
            await Task.Delay(500, cancellationToken);
        }
        throw new TimeoutException("AppTunnel arayüzü 15 saniye içinde görünmedi.");
    }
    public async Task UninstallAsync(string name, CancellationToken cancellationToken)
    {
        if (DryRun) { Log("DRY-RUN: WireGuard hizmet kaldırma no-op: " + name); return; }
        if (ownsTunnelService && File.Exists(WireguardPath))
        {
            try
            {
                await RunAsync(WireguardPath, ["/uninstalltunnelservice", name], cancellationToken);
                ownsTunnelService = false;
                if (File.Exists(ServiceMarkerPath)) File.Delete(ServiceMarkerPath);
            }
            catch (Exception ex) { Log("Tünel hizmeti kaldırılamadı: " + ex.Message); }
        }
    }
    public async Task<string> GetWgDumpAsync(CancellationToken ct) => DryRun ? "private\t0\t0\n" : (await RunAsync(WgPath, ["show", "AppTunnel", "dump"], ct)).Output;

    public async Task AddEndpointBypassAsync(string endpoint, CancellationToken cancellationToken)
    {
        if (!IPAddress.TryParse(endpoint, out var endpointAddress) || endpointAddress.AddressFamily != AddressFamily.InterNetwork)
            throw new InvalidOperationException($"WireGuard uç noktası geçersiz: {endpoint}");
        resolvedEndpointIp = endpointAddress.ToString();
        if (DryRun) { Log("DRY-RUN: endpoint bypass rota no-op: " + endpoint); return; }
        ReportProgress("Fiziksel ağ geçidi üzerinden sunucu atlama rotası ekleniyor…");
        if (GetBestRoute(BitConverter.ToUInt32(endpointAddress.GetAddressBytes()), 0, out var bestRoute) != 0)
            throw new InvalidOperationException("WireGuard uç noktası için Windows fiziksel rota bulamadı; varsayılan ağ geçidini denetleyin.");
        var nic = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n =>
        {
            try { return n.GetIPProperties().GetIPv4Properties()?.Index == bestRoute.InterfaceIndex && n.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211; }
            catch { return false; }
        });
        var index = (int)bestRoute.InterfaceIndex;
        var gateway = bestRoute.NextHop == 0
            ? nic?.GetIPProperties().GatewayAddresses.FirstOrDefault(g => g.Address.AddressFamily == AddressFamily.InterNetwork)?.Address.ToString()
            : new IPAddress(BitConverter.GetBytes(bestRoute.NextHop)).ToString();
        if (nic is null || gateway is null) throw new InvalidOperationException("WireGuard uç noktası için etkin fiziksel varsayılan ağ geçidi bulunamadı.");
        try
        {
            var result = await RunAsync("route.exe", ["ADD", endpoint, "MASK", "255.255.255.255", gateway, "METRIC", "1", "IF", index.ToString()], cancellationToken);
            Log($"Uç nokta atlama rotası eklendi: {endpoint} üzerinden {gateway}. {result.Output}");
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("already exists", StringComparison.OrdinalIgnoreCase) || ex.Message.Contains("zaten mevcut", StringComparison.OrdinalIgnoreCase))
        {
            Log("Uç nokta için fiziksel rota zaten mevcut; olduğu gibi bırakıldı.");
        }
    }
    private int vmRouteInterface = -1;
    // The profile uses Table = off with a /32 address, so the VM's tunnel address has no
    // route of its own; without this on-link route the VM ping leaves via the physical NIC.
    public async Task EnsureVmRouteAsync(CancellationToken cancellationToken)
    {
        if (DryRun) return;
        var index = FindTunnelInterface();
        if (index < 0) { vmRouteInterface = -1; return; }
        var vmAddress = TunnelAddress;
        if (index == vmRouteInterface || vmAddress is null) return;
        var pieces = vmAddress.Split('.');
        if (pieces.Length != 4 || !byte.TryParse(pieces[3], out var last)) return;
        if (last == 1) return;
        pieces[3] = "1";
        var vmIp = string.Join('.', pieces);
        if (vmRouteAddress is not null && vmRouteAddress != vmIp)
        {
            try { await RunAsync("route.exe", ["DELETE", vmRouteAddress, "MASK", "255.255.255.255", "0.0.0.0"], cancellationToken); } catch { }
            ownedRoutes.Remove(vmRouteAddress + "/32");
        }
        var result = await RunAsync("route.exe", ["ADD", vmIp, "MASK", "255.255.255.255", "0.0.0.0", "IF", index.ToString()], cancellationToken, allowFailure: true);
        Log($"VM rotası hazır: {vmIp}/32 (arayüz {index}).");
        vmRouteAddress = vmIp;
        ownedRoutes.Add(vmIp + "/32"); SaveOwnedRoutes();
        vmRouteInterface = index;
    }
    public async Task AddGameRouteAsync(string prefix, CancellationToken cancellationToken)
    {
        if (DryRun) { Log("DRY-RUN: rota ekleme no-op: " + prefix); return; }
        var fullTunnelRoute = AppRoutes.FullTunnelPrefixes.Contains(prefix, StringComparer.Ordinal);
        var normalized = prefix;
        if (!fullTunnelRoute && !ServerPrefix.TryNormalize(prefix, out normalized)) return;
        if (EndpointIp is { } endpoint && normalized == endpoint + "/32") return;
        if (ownedRoutes.Contains(normalized)) return;
        var index = FindTunnelInterface();
        if (index < 0) throw new InvalidOperationException("AppTunnel arayüzü bulunamadı.");
        var pieces = normalized.Split('/');
        var prefixLength = int.Parse(pieces[1]);
        var mask = PrefixMask(prefixLength);
        ReportProgress($"Tünel rotası ekleniyor: {normalized}…");
        var result = await RunAsync("route.exe", ["ADD", pieces[0], "MASK", mask, "0.0.0.0", "IF", index.ToString()], cancellationToken, allowFailure: true);
        if (result.ExitCode != 0 && !result.Output.Contains("zaten var", StringComparison.OrdinalIgnoreCase) && !result.Output.Contains("already exists", StringComparison.OrdinalIgnoreCase) && !result.Output.Contains("nesne zaten", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Rota eklenemedi: {normalized}. {result.Output}");
        Log($"Tünel rotası hazır: {normalized} (arayüz {index}).");
        ownedRoutes.Add(normalized);
        SaveOwnedRoutes();
    }
    public async Task RemoveGameRouteAsync(string prefix, CancellationToken cancellationToken)
    {
        if (DryRun) { Log("DRY-RUN: rota silme no-op: " + prefix); ownedRoutes.Remove(prefix); return; }
        if (!ownedRoutes.Contains(prefix)) return;
        var pieces = prefix.Split('/');
        try { await RunAsync("route.exe", ["DELETE", pieces[0], "MASK", PrefixMask(int.Parse(pieces[1])), "0.0.0.0"], cancellationToken, allowFailure: true); } catch { }
        ownedRoutes.Remove(prefix);
        SaveOwnedRoutes();
        Log($"Tünel rotası kaldırıldı: {prefix}.");
    }
    public async Task RemoveOwnedRoutesAsync(CancellationToken cancellationToken)
    {
        if (DryRun) { Log("DRY-RUN: rota silme no-op"); ownedRoutes.Clear(); return; }
        vmRouteAddress = null; vmRouteInterface = -1;
        foreach (var prefix in ownedRoutes.ToArray())
        {
            var pieces = prefix.Split('/');
            try { await RunAsync("route.exe", ["DELETE", pieces[0], "MASK", PrefixMask(int.Parse(pieces[1])), "0.0.0.0"], cancellationToken); }
            catch { }
            ownedRoutes.Remove(prefix);
        }
        SaveOwnedRoutes();
    }

    public async Task SaveServersAsync(CancellationToken ct)
    {
        await saveGate.WaitAsync(ct);
        try { await SaveServersCoreAsync(ct); }
        finally { saveGate.Release(); }
    }
    private async Task SaveServersCoreAsync(CancellationToken ct)
    {
        KnownServers = ServerList.Parse(string.Join(Environment.NewLine, KnownServers)).ToList();
        Apps.ManualPrefixes = KnownServers.ToList();
        await File.WriteAllTextAsync(ServersPath, "# Uygulama ağları (IPv4 veya CIDR)" + Environment.NewLine + string.Join(Environment.NewLine, KnownServers) + Environment.NewLine, ct);
        await File.WriteAllTextAsync(AppsPath, AppsDocumentJson.Serialize(Apps), ct);
    }
    public async Task SaveSettingsAsync(CancellationToken ct)
    {
        await saveGate.WaitAsync(ct);
        try { await File.WriteAllTextAsync(SettingsPath, JsonSerializer.Serialize(Settings, new JsonSerializerOptions { WriteIndented = true }), ct); }
        finally { saveGate.Release(); }
        if (!DryRun) ApplyAutostart(); else Log("DRY-RUN: otomatik başlatma kayıt defteri no-op");
    }
    public void Log(string message)
    {
        try
        {
            var entry = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}";
            lock (logGate)
            {
                // Döndürme de kilit içinde: iki iş parçacığı aynı anda Move yapınca biri hata alıp
                // satırı kaybediyordu ya da yeni açılan dosyayı .1 ile eziyordu.
                if (File.Exists(LogPath) && new FileInfo(LogPath).Length > 512 * 1024)
                {
                    var old = LogPath + ".1";
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(LogPath, old);
                }
                File.AppendAllText(LogPath, entry + Environment.NewLine);
                foreach (var line in entry.Replace("\r", "").Split('\n')) logTail.AddLast(line);
                while (logTail.Count > LogTailLines) logTail.RemoveFirst();
                LogVersion++;
            }
        }
        catch { }
    }
    public void CleanupOwnedRoutes()
    {
        if (DryRun) { Log("DRY-RUN: başlangıç rota temizliği no-op"); ownedRoutes.Clear(); return; }
        foreach (var prefix in ownedRoutes.ToArray())
        {
            var p = prefix.Split('/');
            try { Process.Start(new ProcessStartInfo("route.exe", $"DELETE {p[0]} MASK {PrefixMask(int.Parse(p[1]))} 0.0.0.0") { CreateNoWindow = true, UseShellExecute = false })?.WaitForExit(3000); } catch { }
            ownedRoutes.Remove(prefix);
        }
        SaveOwnedRoutes();
    }

    private int FindTunnelInterface()
    {
        var subnet = TunnelSubnetPrefix;
        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            try { if (ni.GetIPProperties().UnicastAddresses.Any(ip => ip.Address.ToString().StartsWith(subnet, StringComparison.Ordinal))) return ni.GetIPProperties().GetIPv4Properties()?.Index ?? -1; } catch { }
        return -1;
    }

    private static string PrefixMask(int prefix)
    {
        var mask = prefix == 0 ? 0u : uint.MaxValue << (32 - prefix);
        return string.Join('.', BitConverter.GetBytes(mask).Reverse());
    }
    private void LoadOwnedRoutes()
    {
        try { foreach (var route in JsonSerializer.Deserialize<string[]>(File.ReadAllText(RoutesPath)) ?? []) ownedRoutes.Add(route); } catch { }
    }
    private void SaveOwnedRoutes() { try { File.WriteAllText(RoutesPath, JsonSerializer.Serialize(ownedRoutes)); } catch { } }
    private void ApplyAutostart()
    {
        if (DryRun) { Log("DRY-RUN: başlangıç kayıt defteri no-op"); return; }
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Run", true);
            if (Settings.StartWithWindows) key?.SetValue("AppTunnel", '"' + Environment.ProcessPath + '"'); else key?.DeleteValue("AppTunnel", false);
        }
        catch (Exception ex) { Log("Başlangıç ayarı uygulanamadı: " + ex.Message); }
    }
    private static async Task<T> ReadJsonAsync<T>(string path, T fallback, CancellationToken ct)
    {
        if (!File.Exists(path)) return fallback;
        return JsonSerializer.Deserialize<T>(await File.ReadAllTextAsync(path, ct)) ?? fallback;
    }
    private static async Task<(int ExitCode, string Output)> RunAsync(string file, IEnumerable<string> args, CancellationToken ct, bool allowFailure = false)
    {
        var start = new ProcessStartInfo(file) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new InvalidOperationException(file + " başlatılamadı.");
        var stdout = process.StandardOutput.ReadToEndAsync(ct);
        var stderr = process.StandardError.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct);
        var output = await stdout;
        var error = await stderr;
        if (process.ExitCode != 0 && !allowFailure) throw new InvalidOperationException($"{Path.GetFileName(file)} başarısız (çıkış kodu {process.ExitCode}). Çıktı: {(string.IsNullOrWhiteSpace(error) ? output : error)}");
        return (process.ExitCode, $"stdout: {output}\nstderr: {error}");
    }
    private static void RestrictDirectory(string path)
    {
        if (!OperatingSystem.IsWindows()) return;
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(true, false);
        security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        new DirectoryInfo(path).SetAccessControl(security);
    }
    private static void RestrictFile(string path)
    {
        if (!OperatingSystem.IsWindows()) return;
        var security = new FileSecurity();
        security.SetAccessRuleProtection(true, false);
        security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), FileSystemRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl, AccessControlType.Allow));
        new FileInfo(path).SetAccessControl(security);
    }
}

public sealed class GameConnectionWatcher
{
    private const int TcpTableOwnerPidAll = 5;
    private const int TcpEstablished = 5;
    private const uint ErrorInsufficientBuffer = 122;
    [System.Runtime.InteropServices.DllImport("iphlpapi.dll", SetLastError = true)] private static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool order, int family, int tableClass, uint reserved);
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] private struct TcpRow { public uint State, LocalAddress; public byte LocalPort1, LocalPort2, LocalPort3, LocalPort4; public uint RemoteAddress; public byte RemotePort1, RemotePort2, RemotePort3, RemotePort4; public uint Pid; }

    public IReadOnlyList<(string Ip, int Port)> GetGameConnections(IEnumerable<string> processNames)
        => GetDetailedGameConnections(processNames).Select(connection => (connection.Ip, connection.Port)).ToArray();

    public IReadOnlyList<GameConnection> GetDetailedGameConnections(IEnumerable<string> processNames)
    {
        var names = processNames.Select(Path.GetFileNameWithoutExtension).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // Eskiden her 2 sn'de Process.GetProcesses() ile tüm süreçler açılıyordu. Artık önce TCP
        // tablosu okunuyor ve yalnızca kurulu bağlantısı olan PID'lerin adı çözülüyor.
        var pids = new Dictionary<uint, string?>();
        string? NameOf(uint pid)
        {
            if (pids.TryGetValue(pid, out var cached)) return cached;
            string? name = null;
            try { using var process = Process.GetProcessById((int)pid); if (names.Contains(process.ProcessName)) name = process.ProcessName + ".exe"; } catch { }
            return pids[pid] = name;
        }
        // Boyut sorgusu ile doldurma arasında yeni bağlantı açılırsa ikinci çağrı
        // ERROR_INSUFFICIENT_BUFFER döner ve yeni boyutu yazar. Eskiden bu durumda sessizce boş
        // liste dönülüyordu (o turda oyun bağlantıları görünmüyordu); şimdi birkaç kez yeniden denenir.
        var size = 0;
        _ = GetExtendedTcpTable(IntPtr.Zero, ref size, true, 2, TcpTableOwnerPidAll, 0);
        if (size <= 0) return [];
        var table = IntPtr.Zero;
        try
        {
            uint result = ErrorInsufficientBuffer;
            for (var attempt = 0; attempt < 4 && result == ErrorInsufficientBuffer; attempt++)
            {
                if (table != IntPtr.Zero) System.Runtime.InteropServices.Marshal.FreeHGlobal(table);
                size += 16 * System.Runtime.InteropServices.Marshal.SizeOf<TcpRow>(); // birkaç yeni bağlantı için pay
                table = System.Runtime.InteropServices.Marshal.AllocHGlobal(size);
                result = GetExtendedTcpTable(table, ref size, true, 2, TcpTableOwnerPidAll, 0);
            }
            if (result != 0) return [];
            var count = System.Runtime.InteropServices.Marshal.ReadInt32(table);
            var rowSize = System.Runtime.InteropServices.Marshal.SizeOf<TcpRow>();
            var found = new HashSet<GameConnection>();
            for (var i = 0; i < count; i++)
            {
                var row = System.Runtime.InteropServices.Marshal.PtrToStructure<TcpRow>(IntPtr.Add(table, 4 + i * rowSize));
                if (row.State != TcpEstablished || row.Pid == 0 || NameOf(row.Pid) is not { } processName) continue;
                var ip = new IPAddress(BitConverter.GetBytes(row.RemoteAddress)).ToString();
                var port = RemotePortDecoder.Decode(row.RemotePort1, row.RemotePort2);
                var localIp = new IPAddress(BitConverter.GetBytes(row.LocalAddress)).ToString();
                found.Add(new GameConnection(processName, ip, port, localIp));
            }
            return found.ToArray();
        }
        finally { if (table != IntPtr.Zero) System.Runtime.InteropServices.Marshal.FreeHGlobal(table); }
    }
}

public sealed record GameConnection(string ProcessName, string Ip, int Port, string LocalIp);

public static class NetworkProbe
{
    public static async Task<double?> PingAsync(string host, CancellationToken ct)
    {
        try { using var ping = new Ping(); var reply = await ping.SendPingAsync(host, TimeSpan.FromSeconds(2), cancellationToken: ct); return reply.Status == IPStatus.Success ? reply.RoundtripTime : null; } catch { return null; }
    }
    public static async Task<double?> TcpPingAsync(string ip, int port, CancellationToken ct, string? localAddress = null)
        => (await TcpPingDetailedAsync(ip, port, ct, localAddress)).Milliseconds;

    public static async Task<(double? Milliseconds, string? Failure)> TcpPingDetailedAsync(string ip, int port, CancellationToken ct, string? localAddress = null)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(2));
        try
        {
            using var client = new TcpClient(AddressFamily.InterNetwork);
            if (IPAddress.TryParse(localAddress, out var local)) client.Client.Bind(new IPEndPoint(local, 0));
            var sw = Stopwatch.StartNew();
            await client.ConnectAsync(ip, port, timeout.Token);
            var connectMs = sw.Elapsed.TotalMilliseconds;
            // Tünelde bağlantıyı VM'deki proxy karşılar; bağlanma süresi yalnızca PC-VM arasını gösterir.
            // Uygulama bağlantısı ilk baytı gönderene kadar geçen süre uçtan uca
            // iki gidiş-dönüş eder, yarısı gerçek gecikmedir. Bayt gelmezse bağlanma süresine dönülür.
            try
            {
                using var first = CancellationTokenSource.CreateLinkedTokenSource(ct);
                first.CancelAfter(TimeSpan.FromMilliseconds(1500));
                var buffer = new byte[1];
                if (await client.GetStream().ReadAsync(buffer.AsMemory(0, 1), first.Token) > 0) return (sw.Elapsed.TotalMilliseconds / 2, null);
            }
            catch (Exception) when (!ct.IsCancellationRequested) { }
            return (connectMs, null);
        }
        catch (Exception ex) { return (null, ex is SocketException se ? $"{se.SocketErrorCode}: {se.Message}" : ex is OperationCanceledException && timeout.IsCancellationRequested && !ct.IsCancellationRequested ? "zaman aşımı" : ex.Message); }
    }
}
