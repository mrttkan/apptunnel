using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Interop;
using System.Windows.Shapes;
using System.Windows.Threading;
using System.Windows.Media.Imaging;
using BdoTunnel.Core;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace BdoTunnel.App;

public partial class MainWindow : Window
{
    private readonly AppServices services = App.Services;
    private readonly TunnelCoordinator coordinator = new(App.Services, App.Services, App.Services);
    private readonly GameConnectionWatcher watcher = new();
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly Queue<double?> vmSamples = new();
    private readonly Queue<double?> gameSamples = new();
    private DateTime lastGameProbeUtc = DateTime.MinValue;
    private (double?, string?) lastDirectProbe, lastTunnelProbe;
    private readonly Queue<double?> directGameSamples = new();
    private readonly Forms.NotifyIcon tray = new();
    private bool exiting;
    private bool updatingToggle;
    private bool updatingSettingsUi;
    private bool previousGameRunning;
    private long lastRx;
    private long lastTx;
    private DateTime lastStats = DateTime.UtcNow;
    private (string Ip, int Port)? lastGameServer;
    private (string Ip, int Port)? pingTarget;
    private readonly HashSet<string> loggedProbeFailures = new(StringComparer.Ordinal);
    private bool refreshing;
    private int tickCount;
    private int shownLogVersion = -1;
    private readonly HashSet<string> pendingPrefixes = new(StringComparer.Ordinal);
    private readonly HashSet<string> routeFailuresLogged = new(StringComparer.Ordinal);

    public MainWindow()
    {
        InitializeComponent();
        services.Progress = message => { if (Dispatcher.CheckAccess()) StatusText.Text = message; else Dispatcher.BeginInvoke(() => StatusText.Text = message); };
        LoadSettingsToUi();
        RefreshServerList();
        InitTray();
        timer.Tick += async (_, _) => await RefreshStatsAsync();
        if (!App.DemoData) timer.Start();
        Closing += OnClosing;
        Closed += OnClosed;
        StateChanged += (_, _) => { if (WindowState == WindowState.Minimized) Hide(); };
        SourceInitialized += (_, _) => { };
        RefreshAppsList();
        if (App.DemoData) SeedDemoData();
    }

    private void SeedDemoData()
    {
        services.Apps.Apps =
        [
            new WatchedApp("BlackDesert64.exe", @"C:\Games\Pearl Abyss\Black Desert Online\bin64\BlackDesert64.exe", true,
                Enumerable.Range(1, 9).Select(i => new LearnedPrefix($"123.253.17{i}.0/24", DateTimeOffset.UtcNow.AddDays(-i), DateTimeOffset.UtcNow.AddMinutes(-i * 7))).ToArray()),
            new WatchedApp("BDO Regional Launcher Helper.exe", @"C:\Program Files (x86)\Pearl Abyss\Black Desert Online\Launcher\Regional\BDO Regional Launcher Helper.exe", true, [])
        ];
        services.KnownServers = Enumerable.Range(1, 9).Select(i => $"123.253.{170 + i}.0/24").ToList();
        SetConnectedUi(true);
        HandshakeText.Text = "Sunucu bağlantısı: sağlıklı · son el sıkışma 12 sn önce";
        LiveRoutesText.Text = "● TÜNEL     123.253.173.129:8884   Ortak servis\n● TÜNEL     123.253.173.132:8889   Calpheon 1\n● TÜNEL     123.253.173.134:8885   Ortak servis\n● TÜNEL     103.97.48.211:443      Servis\n● TÜNEL     45.223.26.30:443       Servis";
        ChannelText.Text = "Calpheon 1"; ChannelSub.Text = "123.253.173.132:8889";
        ChannelLedText.Text = "CALPHEON 1"; ChannelLedSub.Text = "123.253.173.132:8889";
        VmPing.Text = "35 ms"; VmDetails.Text = "Ort. 36 · Jit. 1 · Kayıp %0";
        GamePing.Text = "38 ms"; GameDetails.Text = "Ort. 39 · Jit. 2 · Kayıp %0";
        PingCompare.Text = "Doğrudan 48/50 ms (jit 4, kayıp %0) · Tünel 38/39 ms (jit 2, kayıp %0)";
        PingVerdict.Text = "Tünel 11 ms daha hızlı";
        Traffic.Text = "↓ 110 MB · ↑ 22 MB"; RateText.Text = "↓ 8,2 KB/sn · ↑ 1,9 KB/sn";
        GameStatus.Text = "Oyun açık · 8 ağ tünelde";
        StatusText.Text = "Örnek görünüm (demo verisi).";
        RefreshServerList(); RefreshAppsList(); DrawGraph();
        for (var i = 0; i < 35; i++) { AddSample(gameSamples, 110 + (i * 17 % 70)); AddSample(directGameSamples, 150 + (i * 23 % 90)); }
        DrawGraph();
    }

    public async Task CaptureScreenshotsAsync(string directory)
    {
        Directory.CreateDirectory(directory);
        timer.Stop();
        await Dispatcher.InvokeAsync(() => { UpdateLayout(); }, DispatcherPriority.Render);
        var states = new (string Name, int Tab, string State)[]
        {
            ("main", 0, "normal"), ("uygulamalar", 0, "normal"), ("gelismis", 1, "normal"),
            ("ayarlar", 2, "normal"), ("gunluk", 3, "normal"), ("error", 0, "error"), ("wireguard-missing", 0, "missing")
        };
        foreach (var state in states)
        {
            MainTabs.SelectedIndex = state.Tab;
            updatingToggle = true;
            TunnelToggle.IsChecked = true;
            TunnelToggle.Content = "BAĞLANTIYI KES";
            updatingToggle = false;
            WireGuardBanner.Visibility = state.State == "missing" ? Visibility.Visible : Visibility.Collapsed;
            FirstRunHint.Visibility = state.State == "missing" ? Visibility.Collapsed : Visibility.Visible;
            StatusText.Text = state.State == "error"
                ? "Hata: Sunucuya ulaşılamıyor (UDP 51820). Tünel başlatılamadı; son çalışan ayarlar korundu. Lütfen internet bağlantısını ve WireGuard uç noktasını denetleyip yeniden deneyin."
                : "Yeni bağlantı öğrenildi; sunucu rotası tünel arayüzüne eklendi ve oyun bağlantısı kısa süre içinde yenilenebilir. Durum yerel ayarlara kaydedildi.";
            await Dispatcher.InvokeAsync(() => { UpdateLayout(); DrawGraph(); UpdateLayout(); }, DispatcherPriority.Render);
            foreach (var scale in new[] { 1.0, 1.5 })
            {
                var width = Math.Max(1, (int)Math.Ceiling(ActualWidth * scale));
                var height = Math.Max(1, (int)Math.Ceiling(ActualHeight * scale));
                var bitmap = new RenderTargetBitmap(width, height, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                bitmap.Render(this);
                var path = Path.Combine(directory, $"{state.Name}-{(int)(scale * 100)}dpi.png");
                var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
                await using var stream = File.Create(path); encoder.Save(stream);
            }
        }
        MainTabs.SelectedIndex = 0; WireGuardBanner.Visibility = Visibility.Collapsed;
        StatusText.Text = "Ekran görüntüleri docs/screenshots klasörüne kaydedildi.";
        System.Windows.Application.Current.Shutdown();
    }

    public void RefreshPrerequisiteState()
    {
        var installed = !App.SimulateMissingWireGuard && File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WireGuard", "wireguard.exe"));
        WireGuardBanner.Visibility = installed ? Visibility.Collapsed : Visibility.Visible;
        FirstRunHint.Visibility = installed ? Visibility.Visible : Visibility.Collapsed;
    }

    private void InstallWireGuard_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (AppServices.DryRun) { services.Log("DRY-RUN: winget kurulum çağrısı no-op"); StatusText.Text = "Dry-run: WireGuard kurulumu atlandı."; return; }
            Process.Start(new ProcessStartInfo("winget", "install --id WireGuard.WireGuard -e") { UseShellExecute = true });
            _ = Task.Run(async () => { await Task.Delay(TimeSpan.FromSeconds(8)); Dispatcher.Invoke(RefreshPrerequisiteState); });
        }
        catch (Exception ex) { services.Log("WireGuard kurulumu başlatılamadı: " + ex); StatusText.Text = ex.Message; }
    }

    private void RecheckWireGuard_Click(object sender, RoutedEventArgs e)
    {
        RefreshPrerequisiteState();
        StatusText.Text = App.SimulateMissingWireGuard ? "Kuru çalıştırmada WireGuard eksikliği benzetiliyor." : "WireGuard durumu yeniden denetlendi.";
    }

    private void WireGuardLink_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("https://www.wireguard.com/install/") { UseShellExecute = true }); }
        catch (Exception ex) { StatusText.Text = ex.Message; services.Log("WireGuard indirme sayfası açılamadı: " + ex); }
    }

    private void SetConnectedUi(bool connected)
    {
        TunnelState.Text = connected ? "TÜNELDE" : "BAĞLI DEĞİL";
        TunnelSubText.Text = connected ? "BDO sunucuları Frankfurt üzerinden yönlendiriliyor." : "Oyunu açmadan önce BAĞLAN'a basın.";
        TunnelToggle.Content = connected ? "BAĞLANTIYI KES" : "BAĞLAN";
        TunnelToggle.FontSize = connected ? 15 : 18;
        var color = connected ? Color.FromRgb(0x5B, 0xD6, 0x9A) : Color.FromRgb(0xFF, 0x5C, 0x7A);
        StatusDot.Fill = new SolidColorBrush(color);
        if (StatusDot.Effect is System.Windows.Media.Effects.DropShadowEffect glow) glow.Color = color;
        tray.Text = connected ? "BDO Tunnel · Tünelde" : "BDO Tunnel · Bağlı değil";
    }

    private void LoadSettingsToUi()
    {
        updatingSettingsUi = true;
        ImmediateCheck.IsChecked = services.Settings.RouteNewServersImmediately;
        AutoGameCheck.IsChecked = services.Settings.AutoConnectWithGame;
        StartupCheck.IsChecked = services.Settings.StartWithWindows;
        TcpAckCheck.IsChecked = services.Settings.TcpAckOptimizationEnabled;
        PhysicalTcpAckCheck.IsChecked = services.Settings.PhysicalTcpAckOwnedValues.Count > 0;
        ProcessNamesBox.Text = string.Join(",", services.Settings.ProcessNames);
        PrefixCombo.SelectedIndex = services.Settings.LearnedPrefixLength == 32 ? 1 : 0;
        LogBox.Text = File.Exists(AppServices.LogPath) ? File.ReadAllText(AppServices.LogPath) : "";
        PhysicalAckStatus.Text = services.GetPhysicalTcpAckStatus();
        ProfileIdentity.Text = services.ProfileAddress is { } address ? $"Profil: {address}" : "Profil: eklenmedi";
        FullTunnelPanel.Visibility = services.Settings.AllowFullTunnel ? Visibility.Visible : Visibility.Collapsed;
        if (!services.Settings.AllowFullTunnel && services.Settings.FullTunnel) services.Settings.FullTunnel = false;
        FullTunnelCheck.IsChecked = services.Settings.FullTunnel;
        OptimizationState.Text = services.Settings.TcpAckOptimizationEnabled ? "Gecikme düzeltmesi açık" : "Gecikme düzeltmesi kapalı";
        updatingSettingsUi = false;
    }

    public void SetStartupNotice(string message) => StatusText.Text = message;
    private void InitTray()
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Aç / Kapat", null, async (_, _) => await ToggleFromTrayAsync());
        menu.Items.Add("Göster", null, (_, _) => { Show(); WindowState = WindowState.Normal; Activate(); });
        menu.Items.Add("Çıkış", null, async (_, _) => await ExitAppAsync());
        tray.Text = "BDO Tunnel";
        tray.Icon = LoadAppIcon();
        tray.ContextMenuStrip = menu;
        tray.Visible = true;
        tray.DoubleClick += (_, _) => { Show(); WindowState = WindowState.Normal; Activate(); };
    }
    private async void Toggle_Checked(object sender, RoutedEventArgs e)
    {
        if (updatingToggle) return;
        try
        {
            TunnelToggle.IsEnabled = false;
            StatusText.Text = "1/4 Profil denetleniyor…";
            var profile = await services.GetProfilePathAsync(CancellationToken.None);
            if (profile is null) { updatingToggle = true; TunnelToggle.IsChecked = false; updatingToggle = false; ImportProfileFromPicker(); return; }
            if (gameSamples.Any(sample => sample.HasValue)) services.Settings.LastOffAverageMs = PingStatistics.Calculate(gameSamples.ToArray()).AverageMs;
            gameSamples.Clear();
            await services.ApplyTunnelTcpAckAsync(TcpAckCheck.IsChecked == true, IsWatchedGameRunning(), CancellationToken.None);
            await services.SaveSettingsAsync(CancellationToken.None);
            StatusText.Text = "2/4 WireGuard hizmeti ve BdoTunnel arayüzü başlatılıyor…";
            await coordinator.StartAsync(CancellationToken.None);
            await services.ApplyTunnelTcpAckAsync(TcpAckCheck.IsChecked == true, IsWatchedGameRunning(), CancellationToken.None, waitForAdapter: true);
            await services.SaveSettingsAsync(CancellationToken.None);
            await services.EnsureVmRouteAsync(CancellationToken.None);
            StatusText.Text = "3/4 BDO sunucu rotaları ekleniyor…";
            pendingPrefixes.Clear();
            await SyncRoutesAsync(allowRemovals: true, liveIps: LiveGameIps());
            if (!AppServices.DryRun)
            {
                StatusText.Text = "4/4 Sunucu el sıkışması bekleniyor (en çok 10 saniye)…";
                var deadline = DateTime.UtcNow.AddSeconds(10);
                var handshake = false;
                while (DateTime.UtcNow < deadline)
                {
                    var peers = WireGuardDump.Parse(await services.GetWgDumpAsync(CancellationToken.None));
                    if (peers.Any(peer => peer.LatestHandshakeUnix > 0 && DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeSeconds(peer.LatestHandshakeUnix) <= TimeSpan.FromSeconds(10))) { handshake = true; break; }
                    await Task.Delay(500);
                }
                if (!handshake) throw new TimeoutException("Sunucuya ulaşılamıyor (UDP 51820). Rotalar geri alınıyor.");
            }
            SetConnectedUi(true);
            services.Log($"Tünel açıldı; {services.OwnedGameRoutes.Count} sunucu ağı tünelde.");
            StatusText.Text = services.Settings.TcpAckAdapterRestartPending
                ? "Tünel hazır. TCP ACK ayarı oyun çalıştığı için sonraki tünel başlangıcında uygulanacak."
                : IsWatchedGameRunning()
                    ? "Tünel hazır. Oyun zaten açıktı: açık bağlantılar koparılmadı, sunucular boşaldıkça tünele geçecek. En iyisi oyunu yeniden başlatmak."
                    : "Tünel hazır · şimdi oyunu açabilirsiniz.";
        }
        catch (Exception ex)
        {
            services.Log("Tünel başlatma hatası: " + ex);
            try { await coordinator.StopAsync(CancellationToken.None); } catch (Exception rollback) { services.Log("Tünel geri alma hatası: " + rollback); }
            StatusText.Text = ex.Message;
            updatingToggle = true; TunnelToggle.IsChecked = false; updatingToggle = false;
            SetConnectedUi(false);
        }
        finally { TunnelToggle.IsEnabled = true; }
    }
    private async void Toggle_Unchecked(object sender, RoutedEventArgs e)
    {
        if (updatingToggle) return;
        TunnelToggle.IsEnabled = false;
        try
        {
            await coordinator.StopAsync(CancellationToken.None);
            SetConnectedUi(false);
            pendingPrefixes.Clear();
            services.Log("Tünel kapatıldı.");
            StatusText.Text = "Tünel kapatıldı.";
        }
        catch (Exception ex) { StatusText.Text = ex.Message; }
        finally { TunnelToggle.IsEnabled = true; }
    }
    private async Task ToggleFromTrayAsync()
    {
        if (TunnelToggle.IsChecked == true) TunnelToggle.IsChecked = false;
        else TunnelToggle.IsChecked = true;
        await Task.Delay(50);
    }
    private void Import_Click(object sender, RoutedEventArgs e) => ImportProfileFromPicker();
    private async void PasteProfile_Click(object sender, RoutedEventArgs e)
    {
        var editor = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, FontFamily = new FontFamily("Consolas"), Background = Brushes.Black, Foreground = Brushes.White, Margin = new Thickness(8) };
        var save = new Button { Content = "Profili güvenli klasöre kaydet", HorizontalAlignment = System.Windows.HorizontalAlignment.Right, Margin = new Thickness(8) };
        var panel = new DockPanel(); DockPanel.SetDock(save, Dock.Bottom); panel.Children.Add(save); panel.Children.Add(editor);
        var dialog = new Window { Title = "WireGuard profilini yapıştırın", Content = panel, Width = 560, Height = 440, Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = (Brush)new BrushConverter().ConvertFromString("#171A22")! };
        save.Click += async (_, _) =>
        {
            try { await services.ImportProfileAsync(editor.Text, CancellationToken.None); StatusText.Text = "Profil güvenli klasöre kaydedildi."; services.Log("Profil metinden içe aktarıldı."); dialog.DialogResult = true; }
            catch (Exception ex) { MessageBox.Show(dialog, ex.Message, "Profil geçersiz", MessageBoxButton.OK, MessageBoxImage.Error); }
        };
        dialog.ShowDialog();
    }
    private async void ImportProfileFromPicker()
    {
        var picker = new OpenFileDialog { Filter = "WireGuard profili (*.conf)|*.conf|Tüm dosyalar (*.*)|*.*", Title = "WireGuard profilini seçin" };
        if (picker.ShowDialog(this) != true) return;
        try
        {
            await services.ImportProfileAsync(await File.ReadAllTextAsync(picker.FileName), CancellationToken.None);
            StatusText.Text = "Profil güvenli klasöre kaydedildi.";
            services.Log("Profil dosyadan içe aktarıldı.");
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Profil alınamadı", MessageBoxButton.OK, MessageBoxImage.Error); }
    }
    private void AddServer_Click(object sender, RoutedEventArgs e)
    {
        var item = ServerInput.Text.Trim();
        try
        {
            var normalized = ServerList.Parse(item).Single();
            if (!services.KnownServers.Contains(normalized)) services.KnownServers.Add(normalized);
            ServerInput.Clear();
            _ = PersistServersAndMaybeRouteAsync(normalized);
            RefreshServerList();
        }
        catch (Exception ex) { StatusText.Text = "IPv4/CIDR geçersiz: " + ex.Message; }
    }
    private async Task PersistServersAndMaybeRouteAsync(string prefix)
    {
        await services.SaveServersAsync(CancellationToken.None);
        if (TunnelToggle.IsChecked == true)
        {
            try { await services.AddGameRouteAsync(prefix, CancellationToken.None); } catch (Exception ex) { StatusText.Text = ex.Message; }
        }
    }
    private async void RemoveServer_Click(object sender, RoutedEventArgs e)
    {
        if (ServerListBox.SelectedItem is not string item) return;
        services.KnownServers.Remove(item);
        await services.SaveServersAsync(CancellationToken.None);
        if (TunnelToggle.IsChecked == true) await SyncRoutesAsync(allowRemovals: true, liveIps: LiveGameIps());
        RefreshServerList();
    }
    private async void ShareServers_Click(object sender, RoutedEventArgs e)
    {
        var choice = MessageBox.Show(this, "Evet: dışa aktar. Hayır: içe aktar.", "Sunucu listesini paylaş", MessageBoxButton.YesNoCancel);
        if (choice == MessageBoxResult.Cancel) return;
        if (choice == MessageBoxResult.Yes)
        {
            var save = new SaveFileDialog { Filter = "Metin dosyası (*.txt)|*.txt", FileName = "servers.txt" };
            if (save.ShowDialog(this) == true) await File.WriteAllTextAsync(save.FileName, "# Oyun sunuculari" + Environment.NewLine + string.Join(Environment.NewLine, services.KnownServers));
        }
        else
        {
            var open = new OpenFileDialog { Filter = "Metin dosyası (*.txt)|*.txt" };
            if (open.ShowDialog(this) == true)
            {
                try { services.KnownServers = ServerList.Parse(await File.ReadAllTextAsync(open.FileName)).ToList(); await services.SaveServersAsync(CancellationToken.None); RefreshServerList(); }
                catch (Exception ex) { StatusText.Text = ex.Message; }
            }
        }
    }
    private async void SaveSettings_Click(object sender, RoutedEventArgs e)
    {
        services.Settings.RouteNewServersImmediately = ImmediateCheck.IsChecked == true;
        services.Settings.FullTunnel = FullTunnelCheck.IsChecked == true;
        services.Settings.AutoConnectWithGame = AutoGameCheck.IsChecked == true;
        services.Settings.StartWithWindows = StartupCheck.IsChecked == true;
        services.Settings.LearnedPrefixLength = PrefixCombo.SelectedIndex == 1 ? 32 : 24;
        services.Settings.ProcessNames = ProcessNamesBox.Text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
        services.Settings.TcpAckOptimizationEnabled = TcpAckCheck.IsChecked == true;
        OptimizationState.Text = services.Settings.TcpAckOptimizationEnabled ? "Gecikme düzeltmesi açık" : "Gecikme düzeltmesi kapalı";
        await services.ApplyTunnelTcpAckAsync(services.Settings.TcpAckOptimizationEnabled, IsWatchedGameRunning(), CancellationToken.None);
        await services.SaveSettingsAsync(CancellationToken.None);
        await services.SaveAppsAsync(CancellationToken.None);
        StatusText.Text = services.Settings.TcpAckAdapterRestartPending
            ? "Ayarlar kaydedildi. TCP ACK arayüz yeniden başlatması sonraki tünel başlangıcında yapılacak."
            : "Ayarlar kaydedildi.";
    }

    private async void PhysicalTcpAck_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            services.ApplyPhysicalTcpAck(PhysicalTcpAckCheck.IsChecked == true);
            await services.SaveSettingsAsync(CancellationToken.None);
            PhysicalAckStatus.Text = services.GetPhysicalTcpAckStatus();
            StatusText.Text = PhysicalTcpAckCheck.IsChecked == true
                ? "Değerler eklendi. Etkinleşmeleri için Windows'u yeniden başlatın."
                : "Uygulamanın eklediği değerler geri alındı.";
        }
        catch (Exception ex) { services.Log("Fiziksel TCP ACK ayarı başarısız: " + ex); StatusText.Text = ex.Message; }
    }

    private bool IsWatchedGameRunning()
    {
        foreach (var name in services.Settings.ProcessNames)
        {
            var bare = Path.GetFileNameWithoutExtension(name);
            if (string.IsNullOrWhiteSpace(bare)) continue;
            var matches = Process.GetProcessesByName(bare);
            try { if (matches.Length > 0) return true; }
            finally { foreach (var p in matches) p.Dispose(); }
        }
        return false;
    }

    private void RefreshAppsList(IReadOnlyCollection<GameConnection>? existingConnections = null)
    {
        if (AppsPanel is null) return;
        AppsPanel.Children.Clear();
        var connections = App.DemoData
            ? null
            : existingConnections ?? watcher.GetDetailedGameConnections(services.Apps.Apps.Select(a => a.ExeName).ToArray());
        foreach (var app in services.Apps.Apps)
        {
            var bare = Path.GetFileNameWithoutExtension(app.ExeName);
            var active = App.DemoData && app.ExeName.Equals("BlackDesert64.exe", StringComparison.OrdinalIgnoreCase);
            if (!active && !string.IsNullOrWhiteSpace(bare))
            {
                var matches = Process.GetProcessesByName(bare);
                active = matches.Length > 0;
                foreach (var p in matches) p.Dispose();
            }
            var latest = app.Prefixes.Select(prefix => (DateTimeOffset?)prefix.LastSeen).Max();
            var row = new Border { Background = new SolidColorBrush(Color.FromRgb(32, 36, 47)), CornerRadius = new CornerRadius(6), Padding = new Thickness(8), Margin = new Thickness(2, 3, 2, 3) };
            var panel = new DockPanel();
            var remove = new Button { Content = "Sil", Tag = app, Margin = new Thickness(4, 0, 0, 0) };
            remove.Click += async (_, _) => { var selected = (WatchedApp)remove.Tag; services.Apps.Apps.Remove(selected); await services.SaveAppsAsync(CancellationToken.None); if (TunnelToggle.IsChecked == true) await SyncRoutesAsync(allowRemovals: true, liveIps: LiveGameIps()); RefreshAppsList(); };
            DockPanel.SetDock(remove, Dock.Right); panel.Children.Add(remove);
            var enabled = new System.Windows.Controls.CheckBox { Content = "Yönlendir", IsChecked = app.Enabled, Tag = app, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4) };
            enabled.Checked += async (_, _) => await SetAppEnabledAsync((WatchedApp)enabled.Tag, true);
            enabled.Unchecked += async (_, _) => await SetAppEnabledAsync((WatchedApp)enabled.Tag, false);
            DockPanel.SetDock(enabled, Dock.Right); panel.Children.Add(enabled);
            var liveCount = App.DemoData
                ? (app.ExeName.Equals("BlackDesert64.exe", StringComparison.OrdinalIgnoreCase) ? 6 : 0)
                : connections!.Count(c => c.ProcessName.Equals(app.ExeName, StringComparison.OrdinalIgnoreCase));
            panel.Children.Add(new TextBlock { Text = $"{app.ExeName} · {(active ? "Çalışıyor" : "Kapalı")}\n{app.Prefixes.Count} öğrenilen önek · {liveCount} canlı bağlantı\n{app.FullPath ?? "yol seçilmedi"}\nSon görülme: {(latest.HasValue ? latest.Value.ToLocalTime().ToString("g") : "—")}", TextWrapping = TextWrapping.Wrap });
            row.Child = panel; AppsPanel.Children.Add(row);
        }
        if (services.Apps.Apps.Count == 0) AppsPanel.Children.Add(new TextBlock { Text = "BlackDesert64.exe dahil izlenecek uygulama ekleyin.", Margin = new Thickness(5), Foreground = Brushes.Gray });
    }

    private async void PickRunningApp_Click(object sender, RoutedEventArgs e)
    {
        var processes = new List<(string Name, string? Path)>();
        foreach (var process in Process.GetProcesses()) using (process) try { processes.Add((process.ProcessName + ".exe", process.MainModule?.FileName)); } catch { }
        var picker = new System.Windows.Controls.ListBox();
        foreach (var process in processes)
        {
            var row = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, Margin = new Thickness(3) };
            row.Children.Add(new System.Windows.Controls.Image { Source = LoadExeIcon(process.Path), Width = 24, Height = 24, Margin = new Thickness(0, 0, 8, 0) });
            row.Children.Add(new TextBlock { Text = $"{process.Name}\n{process.Path ?? "yol okunamadı"}", VerticalAlignment = VerticalAlignment.Center });
            picker.Items.Add(new ListBoxItem { Content = row });
        }
        var add = new Button { Content = "Ekle", IsDefault = true, Margin = new Thickness(6) };
        var panel = new DockPanel(); DockPanel.SetDock(add, Dock.Bottom); panel.Children.Add(add); panel.Children.Add(picker);
        var dialog = new Window { Title = "Çalışan uygulamayı seçin", Content = panel, Owner = this, Width = 560, Height = 420, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        add.Click += (_, _) => dialog.DialogResult = true;
        if (dialog.ShowDialog() != true || picker.SelectedIndex < 0) return;
        var selected = processes[picker.SelectedIndex]; AddWatchedApp(selected.Name, selected.Path);
        await services.SaveAppsAsync(CancellationToken.None); RefreshAppsList();
    }

    private async Task SetAppEnabledAsync(WatchedApp app, bool isEnabled)
    {
        var index = services.Apps.Apps.IndexOf(app);
        if (index < 0 || app.Enabled == isEnabled) return;
        services.Apps.Apps[index] = app with { Enabled = isEnabled };
        await services.SaveAppsAsync(CancellationToken.None);
        if (TunnelToggle.IsChecked == true) await SyncRoutesAsync(allowRemovals: true, liveIps: LiveGameIps());
        RefreshAppsList();
    }

    private async void BrowseApp_Click(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog { Filter = "Windows uygulaması (*.exe)|*.exe", Title = "İzlenecek uygulamayı seçin" };
        if (picker.ShowDialog(this) != true) return;
        AddWatchedApp(Path.GetFileName(picker.FileName), picker.FileName);
        await services.SaveAppsAsync(CancellationToken.None); RefreshAppsList();
    }

    private void AddWatchedApp(string exeName, string? fullPath)
    {
        var existingIndex = services.Apps.Apps.FindIndex(app => app.ExeName.Equals(exeName, StringComparison.OrdinalIgnoreCase));
        if (existingIndex >= 0)
        {
            var existing = services.Apps.Apps[existingIndex];
            if (existing.FullPath is null && fullPath is not null) services.Apps.Apps[existingIndex] = existing with { FullPath = fullPath };
            return;
        }
        services.Apps.Apps.Add(new WatchedApp(exeName, fullPath, true, []));
        services.Settings.ProcessNames = services.Apps.Apps.Where(app => app.Enabled).Select(app => app.ExeName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static System.Drawing.Icon LoadAppIcon()
    {
        try
        {
            var info = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"));
            if (info?.Stream is { } stream) { using (stream) return new System.Drawing.Icon(stream, new System.Drawing.Size(16, 16)); }
        }
        catch { }
        return System.Drawing.SystemIcons.Application;
    }

    private static ImageSource? LoadExeIcon(string? path)
    {
        try
        {
            if (path is null || !File.Exists(path)) return null;
            using var icon = System.Drawing.Icon.ExtractAssociatedIcon(path);
            if (icon is null) return null;
            var image = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromWidthAndHeight(24, 24));
            image.Freeze();
            return image;
        }
        catch { return null; }
    }

    private async void ShareApps_Click(object sender, RoutedEventArgs e)
    {
        var choice = MessageBox.Show(this, "Evet: dışa aktar. Hayır: içe aktar.", "Uygulama sunucularını paylaş", MessageBoxButton.YesNoCancel);
        if (choice == MessageBoxResult.Cancel) return;
        if (choice == MessageBoxResult.Yes)
        {
            var save = new SaveFileDialog { Filter = "Uygulama sunucuları (*.json)|*.json", FileName = "apps.json" };
            if (save.ShowDialog(this) == true) await File.WriteAllTextAsync(save.FileName, AppsDocumentJson.Serialize(services.Apps));
            return;
        }
        var open = new OpenFileDialog { Filter = "Uygulama sunucuları (*.json)|*.json" };
        if (open.ShowDialog(this) == true)
        {
            try { services.Apps = AppsDocumentJson.Deserialize(await File.ReadAllTextAsync(open.FileName)); services.KnownServers = services.Apps.ManualPrefixes.ToList(); await services.SaveAppsAsync(CancellationToken.None); RefreshAppsList(); RefreshServerList(); }
            catch (Exception ex) { StatusText.Text = "apps.json alınamadı: " + ex.Message; }
        }
    }

    private async void FullTunnel_Checked(object sender, RoutedEventArgs e)
    {
        if (updatingSettingsUi) return;
        if (!services.Settings.AllowFullTunnel)
        {
            updatingSettingsUi = true; FullTunnelCheck.IsChecked = false; updatingSettingsUi = false;
            services.Settings.FullTunnel = false;
            StatusText.Text = "Tam tünel bu profil için etkinleştirilmemiş.";
            return;
        }
        services.Settings.FullTunnel = true; await services.SaveSettingsAsync(CancellationToken.None);
        if (TunnelToggle.IsChecked == true) await SyncRoutesAsync(allowRemovals: true, liveIps: LiveGameIps());
        StatusText.Text = "Tam tünel açık; DNS ayarları değiştirilmez.";
    }

    private async void FullTunnel_Unchecked(object sender, RoutedEventArgs e)
    {
        if (updatingSettingsUi) return;
        services.Settings.FullTunnel = false; await services.SaveSettingsAsync(CancellationToken.None);
        if (TunnelToggle.IsChecked == true) await SyncRoutesAsync(allowRemovals: true, liveIps: LiveGameIps());
    }

    /// <summary>
    /// Rotaları fark tabanlı uygular: var olan rotaya asla dokunmaz (eski sürüm hepsini silip yeniden
    /// ekliyordu ve bu, kanal/Solare geçişlerinde oyun bağlantısını koparıyordu). Canlı oyun bağlantısı
    /// olan yeni ağlar bekletilir; bağlantı kapanınca eklenir.
    /// </summary>
    private async Task SyncRoutesAsync(bool allowRemovals, IReadOnlyCollection<string> liveIps)
    {
        var desired = AppRoutes.BuildRoutes(services.Apps, services.Settings.FullTunnel);
        var (add, remove) = RoutePlanner.Diff(services.OwnedGameRoutes, desired);
        if (allowRemovals)
            foreach (var prefix in remove) await services.RemoveGameRouteAsync(prefix, CancellationToken.None);
        var safe = RoutePlanner.SafeToAdd(add, liveIps);
        foreach (var prefix in safe)
        {
            try { await services.AddGameRouteAsync(prefix, CancellationToken.None); pendingPrefixes.Remove(prefix); routeFailuresLogged.Remove(prefix); }
            catch (Exception ex) { if (routeFailuresLogged.Add(prefix)) services.Log($"Rota eklenemedi ({prefix}), tekrar denenecek: {ex.Message}"); }
        }
        foreach (var prefix in add.Except(safe))
            if (pendingPrefixes.Add(prefix)) services.Log($"Yeni sunucu ağı {prefix} bekletiliyor: açık oyun bağlantısı kapanınca tünele eklenecek.");
    }

    private IReadOnlyCollection<string> LiveGameIps() => watcher.GetDetailedGameConnections(services.Settings.ProcessNames).Select(connection => connection.Ip).ToArray();

    private async Task RefreshStatsAsync()
    {
        // Zamanlayıcı her 2 sn'de bir tetiklenir; önceki tur bitmeden yenisi başlamaz
        // (eski sürümde turlar üst üste binip apps.json'a aynı anda yazmaya çalışıyordu).
        if (refreshing) return;
        refreshing = true;
        try
        {
            var ct = CancellationToken.None;
            tickCount++;
            var uiVisible = IsVisible && WindowState != WindowState.Minimized;
            var processNames = services.Settings.ProcessNames.ToArray();
            var (connections, gameRunning) = await Task.Run(() =>
                (watcher.GetDetailedGameConnections(processNames), IsWatchedGameRunning()), ct);
            var tunnelOn = TunnelToggle.IsChecked == true;
            var liveIps = connections.Select(connection => connection.Ip).ToArray();
            var isNew = false;
            var changed = false;
            foreach (var app in services.Apps.Apps.Where(app => app.Enabled).ToArray())
            {
                var appConnections = connections.Where(connection => connection.ProcessName.Equals(app.ExeName, StringComparison.OrdinalIgnoreCase)).ToArray();
                if (appConnections.Length == 0) continue;
                var learned = ServerPrefix.FromLearnedAddresses(appConnections.Select(connection => connection.Ip), services.Settings.LearnedPrefixLength);
                var prefixes = app.Prefixes.ToDictionary(prefix => prefix.Prefix, StringComparer.Ordinal);
                var now = DateTimeOffset.UtcNow;
                foreach (var prefix in learned)
                {
                    if (prefixes.TryGetValue(prefix, out var seen)) { if (now - seen.LastSeen > TimeSpan.FromMinutes(10)) { prefixes[prefix] = seen with { LastSeen = now }; changed = true; } }
                    else { prefixes[prefix] = new LearnedPrefix(prefix, now, now); isNew = true; changed = true; }
                }
                var index = services.Apps.Apps.FindIndex(item => item.ExeName.Equals(app.ExeName, StringComparison.OrdinalIgnoreCase));
                if (index >= 0) services.Apps.Apps[index] = app with { Prefixes = prefixes.Values.OrderBy(prefix => prefix.Prefix, StringComparer.Ordinal).ToArray() };
            }
            if (changed) await services.SaveAppsAsync(ct);
            if (isNew)
            {
                services.Log("Yeni sunucu ağı öğrenildi ve kaydedildi.");
                StatusText.Text = services.Settings.RouteNewServersImmediately
                    ? "Yeni sunucu öğrenildi; bağlantısı kapanınca güvenle tünele eklenecek."
                    : "Yeni sunucu öğrenildi; bir sonraki bağlantıda tünele eklenecek.";
            }
            // Rotalar: sadece eksikleri ekle, canlı bağlantısı olan yeni ağları beklet. Silme yok.
            if (tunnelOn && (services.Settings.RouteNewServersImmediately || (gameRunning && !previousGameRunning)))
                await SyncRoutesAsync(allowRemovals: false, liveIps: liveIps);

            if (!gameRunning && previousGameRunning && AutoGameCheck.IsChecked == true && tunnelOn) TunnelToggle.IsChecked = false;
            if (gameRunning && !previousGameRunning && AutoGameCheck.IsChecked == true && !tunnelOn) TunnelToggle.IsChecked = true;
            previousGameRunning = gameRunning;

            if (uiVisible)
            {
                UpdateLiveDisplay(connections, gameRunning);
                if (tickCount % 5 == 1 || isNew) { RefreshAppsList(connections); RefreshServerList(); }
            }

            try { await services.EnsureVmRouteAsync(ct); } catch (Exception ex) { services.Log("VM rotası eklenemedi: " + ex.Message); }
            var vm = tunnelOn ? await NetworkProbe.PingAsync(VmAddress(), ct) : null;
            AddSample(vmSamples, vm);
            var persisted = services.Apps.LastGameServerIp is { } persistedIp ? new GameEndpoint(persistedIp, services.Apps.LastGameServerPort) : null;
            var target = GamePingLogic.SelectTarget(connections.Select(connection => (connection.Ip, connection.Port)), lastGameServer is { } remembered ? new GameEndpoint(remembered.Ip, remembered.Port) : persisted);
            lastGameServer = target is null ? null : (target.Ip, target.Port);
            (string Ip, int Port)? nextPingTarget = target is null ? null : (target.Ip, target.Port);
            if (nextPingTarget != pingTarget) { directGameSamples.Clear(); gameSamples.Clear(); pingTarget = nextPingTarget; }
            if (target is not null && (services.Apps.LastGameServerIp != target.Ip || services.Apps.LastGameServerPort != target.Port))
            {
                services.Apps.LastGameServerIp = target.Ip; services.Apps.LastGameServerPort = target.Port;
                await services.SaveAppsAsync(ct);
            }
            UpdateChannel(target, gameRunning);
            // Her ölçüm oyun sunucusuna gerçek bir TCP bağlantısı açar; sunucuyu yormamak için 30 sn'de bir.
            var probeDue = (DateTime.UtcNow - lastGameProbeUtc).TotalSeconds >= 30;
            string? directAddress = null;
            string? tunnelAddressForProbe = null;
            if (probeDue)
            {
                lastGameProbeUtc = DateTime.UtcNow;
                directAddress = target is null ? null : services.PhysicalAddressForEndpoint(target.Ip);
                tunnelAddressForProbe = tunnelOn ? services.TunnelAddress : null;
            }
            (double?, string?) directProbe = !probeDue ? lastDirectProbe : target is { } directTarget && directAddress is not null ? await NetworkProbe.TcpPingDetailedAsync(directTarget.Ip, directTarget.Port, ct, directAddress) : (null, directAddress is null ? "fiziksel ağ adresi bulunamadı" : "hedef yok");
            (double?, string?) tunnelProbe = !probeDue ? lastTunnelProbe : target is { } tunnelTarget && tunnelAddressForProbe is not null ? await NetworkProbe.TcpPingDetailedAsync(tunnelTarget.Ip, tunnelTarget.Port, ct, tunnelAddressForProbe) : (null, tunnelAddressForProbe is null ? "tünel kapalı" : "hedef yok");
            var directGame = directProbe.Item1;
            var game = tunnelProbe.Item1;
            if (target is not null)
            {
                if (probeDue && directGame is null) LogProbeFailure("doğrudan", target, directProbe.Item2);
                if (probeDue && game is null && tunnelOn) LogProbeFailure("tünel", target, tunnelProbe.Item2);
            }
            lastDirectProbe = directProbe; lastTunnelProbe = tunnelProbe;
            if (probeDue) { AddSample(directGameSamples, directGame); AddSample(gameSamples, game); }
            VmPing.Text = vm.HasValue ? $"{vm:0} ms" : "— ms";
            var vmStat = PingStatistics.Calculate(vmSamples.ToArray());
            VmDetails.Text = tunnelOn ? $"Ort. {vmStat.AverageMs:0} · Jit. {vmStat.JitterMs:0} · Kayıp %{vmStat.LossPercent:0}" : "Tünel kapalı";
            var shown = tunnelOn ? game : directGame;
            GamePing.Text = shown.HasValue ? $"{shown:0} ms" : "— ms";
            var directStat = PingStatistics.Calculate(directGameSamples.ToArray());
            var tunnelStat = PingStatistics.Calculate(gameSamples.ToArray());
            var mainStat = tunnelOn ? tunnelStat : directStat;
            GameDetails.Text = target is null ? "Oyun sunucusu bekleniyor" : $"Ort. {mainStat.AverageMs:0} · Jit. {mainStat.JitterMs:0} · Kayıp %{mainStat.LossPercent:0}";
            var directReason = directProbe.Item2 ?? "ölçülemedi";
            var tunnelReason = tunnelProbe.Item2 ?? (tunnelOn ? "ölçülemedi" : "tünel kapalı");
            PingCompare.Text = target is null ? "" : $"Doğrudan {FormatPing(directStat, directReason)} · Tünel {FormatPing(tunnelStat, tunnelReason)}";
            PingVerdict.Text = target is null ? "Oyun sunucusu henüz görülmedi" : GamePingLogic.Verdict(directStat, tunnelStat);
            GameStatus.Text = $"Oyun {(gameRunning ? "açık" : "kapalı")} · {services.OwnedGameRoutes.Count} ağ tünelde{(pendingPrefixes.Count > 0 ? $" · {pendingPrefixes.Count} bekliyor" : "")}";
            if (uiVisible) DrawGraph();

            if (tunnelOn && uiVisible)
            {
                var dump = await services.GetWgDumpAsync(ct);
                var peers = WireGuardDump.Parse(dump);
                var rx = peers.Sum(p => p.ReceiveBytes); var tx = peers.Sum(p => p.TransmitBytes);
                var seconds = Math.Max(1, (DateTime.UtcNow - lastStats).TotalSeconds);
                Traffic.Text = $"↓ {FormatBytes(rx)} · ↑ {FormatBytes(tx)}";
                var rxRate = Math.Max(0, rx - lastRx) / seconds; var txRate = Math.Max(0, tx - lastTx) / seconds;
                RateText.Text = $"↓ {FormatBytes((long)rxRate)}/sn · ↑ {FormatBytes((long)txRate)}/sn";
                lastRx = rx; lastTx = tx;
                var recentHandshake = peers.Select(p => p.LatestHandshakeUnix).DefaultIfEmpty(0).Max();
                var age = recentHandshake > 0 ? DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeSeconds(recentHandshake) : TimeSpan.MaxValue;
                HandshakeText.Text = recentHandshake <= 0 ? "Sunucu bağlantısı: bekleniyor"
                    : age > TimeSpan.FromMinutes(3) ? "Sunucu bağlantısı: YANIT YOK (" + FormatAge(age) + ")"
                    : "Sunucu bağlantısı: sağlıklı · son el sıkışma " + FormatAge(age);
            }
            else
            {
                Traffic.Text = "↓ 0 · ↑ 0"; RateText.Text = "Tünel kapalı";
                HandshakeText.Text = "Sunucu bağlantısı: —";
                services.Settings.LastOffAverageMs = directStat.AverageMs;
            }
            lastStats = DateTime.UtcNow;
            if (MainTabs.SelectedIndex == 3 && services.LogVersion != shownLogVersion) { shownLogVersion = services.LogVersion; LogBox.Text = services.LastLog; LogBox.ScrollToEnd(); }
        }
        catch (Exception ex) { StatusText.Text = ex.Message; services.Log("Durum güncellemesi hatası: " + ex.Message); }
        finally { refreshing = false; }
    }

    private string VmAddress()
    {
        var address = services.TunnelAddress;
        var pieces = address?.Split('.');
        return pieces is { Length: 4 } ? $"{pieces[0]}.{pieces[1]}.{pieces[2]}.1" : "10.66.66.1";
    }

    private void UpdateChannel(GameEndpoint? target, bool gameRunning)
    {
        if (!gameRunning) { ChannelText.Text = "—"; ChannelSub.Text = "Oyun açık değil"; ChannelLedText.Text = "OYUN KAPALI"; ChannelLedSub.Text = "--- . --- . --- . ---"; return; }
        if (target is null) { ChannelText.Text = "Bağlanıyor…"; ChannelSub.Text = "Kanal sunucusu bekleniyor"; ChannelLedText.Text = "BAĞLANIYOR"; ChannelLedSub.Text = "kanal bekleniyor"; return; }
        var name = BdoServers.ChannelName(target.Ip, target.Port);
        ChannelText.Text = name ?? "Bilinmeyen kanal";
        ChannelSub.Text = $"{target.Ip}:{target.Port}";
        ChannelLedText.Text = (name ?? "BİLİNMEYEN").ToUpper(new System.Globalization.CultureInfo("tr-TR"));
        ChannelLedSub.Text = $"{target.Ip}:{target.Port}";
    }

    private void UpdateLiveDisplay(IReadOnlyList<GameConnection> connections, bool gameRunning)
    {
        if (!gameRunning) { LiveRoutesText.Text = "OYUN KAPALI"; return; }
        if (connections.Count == 0) { LiveRoutesText.Text = "BAĞLANTI BEKLENİYOR…\n(kanal geçişinde birkaç saniye\n boş kalması normaldir)"; return; }
        var tunnelAddress = services.TunnelAddress ?? "";
        var lines = connections.OrderBy(connection => connection.Ip, StringComparer.Ordinal).ThenBy(connection => connection.Port).Select(connection =>
        {
            var inTunnel = ConnectionPath.IsTunnel(connection.LocalIp, tunnelAddress);
            var name = BdoServers.ChannelName(connection.Ip, connection.Port) ?? "Servis";
            var state = inTunnel ? "● TÜNEL" : "○ DOĞRUDAN";
            return $"{state,-11} {(connection.Ip + ":" + connection.Port),-22} {name}";
        });
        LiveRoutesText.Text = string.Join(Environment.NewLine, lines);
    }

    private static string SafeProcessName(Process process) { try { return process.ProcessName; } catch { return ""; } }
    private void LogProbeFailure(string path, GameEndpoint target, string? reason)
    {
        var key = $"{path}|{target.Ip}:{target.Port}";
        if (loggedProbeFailures.Add(key)) services.Log($"İlk {path} oyun ping hatası {target.Ip}:{target.Port}: {reason ?? "bilinmeyen hata"}");
    }
    private static string FormatAge(TimeSpan age) => age.TotalDays >= 1 ? $"{(int)age.TotalDays} g {age.Hours} sa" : age.TotalHours >= 1 ? $"{age.Hours} sa {age.Minutes} dk" : age.TotalMinutes >= 1 ? $"{age.Minutes} dk {age.Seconds} sn" : $"{Math.Max(0, age.Seconds)} sn önce";
    private static void AddSample(Queue<double?> samples, double? value) { samples.Enqueue(value); while (samples.Count > 60) samples.Dequeue(); }
    private static string FormatPing(PingSummary summary, string failureReason) => summary.CurrentMs is null
        ? $"— ({failureReason})/{summary.AverageMs:0} ms (jit {summary.JitterMs:0}, kayıp %{summary.LossPercent:0})"
        : $"{summary.CurrentMs:0}/{summary.AverageMs:0} ms (jit {summary.JitterMs:0}, kayıp %{summary.LossPercent:0})";
    private static bool PrefixContains(string prefix, string address)
    {
        if (!ServerPrefix.TryNormalize(prefix, out var normalized) || !IPAddress.TryParse(address, out var ip)) return false;
        var parts = normalized.Split('/');
        var network = IPAddress.Parse(parts[0]).GetAddressBytes(); var candidate = ip.GetAddressBytes(); var bits = int.Parse(parts[1]);
        for (var i = 0; i < 4; i++) { var n = Math.Min(8, bits); var mask = n == 0 ? 0 : 0xff << (8 - n); if ((network[i] & mask) != (candidate[i] & mask)) return false; bits -= n; }
        return true;
    }
    private static string FormatBytes(long bytes) => bytes >= 1024 * 1024 ? $"{bytes / 1024d / 1024:0.0} MB" : bytes >= 1024 ? $"{bytes / 1024d:0.0} KB" : $"{bytes} B";
    private void RefreshServerList()
    {
        ServerListBox.ItemsSource = null;
        ServerListBox.ItemsSource = new ObservableCollection<string>(services.KnownServers);
        ServerCount.Text = $"Kendi eklediğiniz ağlar · {services.KnownServers.Count}  (yerleşik BDO ağları her zaman eklidir)";
        var routes = AppRoutes.BuildUnion(services.Apps);
        var owned = services.OwnedGameRoutes.ToHashSet(StringComparer.Ordinal);
        var tunnelOn = TunnelToggle.IsChecked == true;
        var lines = routes.Select(prefix =>
        {
            var label = BdoServers.LabelFor(prefix) ?? (services.KnownServers.Contains(prefix) ? "Elle eklendi" : "Öğrenildi");
            var state = !tunnelOn ? "○ HAZIR " : owned.Contains(prefix) ? "● TÜNEL " : pendingPrefixes.Contains(prefix) ? "◐ SIRADA" : "○ HAZIR ";
            return $"{state}  {prefix,-18} {label}";
        });
        ServerDisplay.Text = string.Join(Environment.NewLine, lines);
        ServerCountLed.Text = $"{routes.Count} AĞ";
    }
    private void DrawGraph()
    {
        PingGraph.Children.Clear();
        var tunnel = gameSamples.ToArray(); var direct = directGameSamples.ToArray();
        var max = Math.Max(1, tunnel.Concat(direct).Where(x => x.HasValue).Select(x => x!.Value).DefaultIfEmpty(1).Max() * 1.15);
        if (PingGraph.ActualWidth < 10 || PingGraph.ActualHeight < 10) return;
        DrawSeries(tunnel, Color.FromRgb(79, 140, 255)); DrawSeries(direct, Color.FromRgb(67, 204, 161));
        void DrawSeries(double?[] series, Color color)
        {
            if (series.Length < 2) return;
            var points = new Polyline { Stroke = new SolidColorBrush(color), StrokeThickness = 2 };
            for (var i = 0; i < series.Length; i++) if (series[i] is { } value) points.Points.Add(new Point(i * PingGraph.ActualWidth / (series.Length - 1), PingGraph.ActualHeight * (1 - value / max)));
            PingGraph.Children.Add(points);
        }
    }
    /// <summary>
    /// Tepsiden çıkış. Eski sürüm tünel kapatma işini arayüz iş parçacığında senkron bekliyordu
    /// (GetAwaiter().GetResult()); işlem aynı iş parçacığına döndüğü için uygulama donuyordu.
    /// Artık temizlik arka planda, zaman sınırıyla yapılır; arayüz hiç kilitlenmez.
    /// </summary>
    private async Task ExitAppAsync()
    {
        if (exiting) return;
        exiting = true;
        timer.Stop();
        tray.Visible = false;
        try { StatusText.Text = "Tünel kapatılıyor, çıkılıyor…"; } catch { }
        try { await Task.Run(CleanupCoreAsync).WaitAsync(TimeSpan.FromSeconds(20)); }
        catch (Exception ex) { services.Log("Çıkış temizliği tamamlanamadı: " + ex.Message); }
        System.Windows.Application.Current.Shutdown();
    }

    private async Task CleanupCoreAsync()
    {
        services.CleanupOwnedRoutes();
        await services.UninstallAsync("BdoTunnel", CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>Windows oturumu kapanırken çağrılır; arka planda ve zaman sınırıyla temizler.</summary>
    public void CleanupForExit()
    {
        if (exiting) return;
        exiting = true;
        try { Task.Run(CleanupCoreAsync).Wait(TimeSpan.FromSeconds(15)); } catch { }
    }
    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!exiting) { e.Cancel = true; Hide(); }
    }
    private void OnClosed(object? sender, EventArgs e)
    {
        timer.Stop(); tray.Dispose();
    }
}
