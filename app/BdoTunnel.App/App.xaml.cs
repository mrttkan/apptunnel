using BdoTunnel.Core;
using System.Windows;

namespace BdoTunnel.App;

public partial class App : System.Windows.Application
{
    private static AppServices? services;
    public static AppServices Services => services ?? throw new InvalidOperationException("Uygulama hizmetleri başlatılmadı.");
    public static bool IsDryRun { get; private set; }
    public static bool SimulateMissingWireGuard { get; private set; }
    public static bool DemoData { get; private set; }
    public static string? ScreenshotDirectory { get; private set; }
    public static string? StartupNotice { get; private set; }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        if (base.MainWindow is BdoTunnel.App.MainWindow window) window.CleanupForExit();
        base.OnSessionEnding(e);
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DemoData = e.Args.Contains("--demo-data", StringComparer.OrdinalIgnoreCase);
        IsDryRun = e.Args.Contains("--dry-run", StringComparer.OrdinalIgnoreCase) || DemoData || Environment.GetEnvironmentVariable("BDOTUNNEL_DRYRUN") == "1";
        SimulateMissingWireGuard = IsDryRun && e.Args.Contains("--dry-run-missing-wireguard", StringComparer.OrdinalIgnoreCase);
        var screenshotIndex = Array.FindIndex(e.Args, arg => arg.Equals("--screenshot", StringComparison.OrdinalIgnoreCase));
        if (screenshotIndex >= 0 && screenshotIndex + 1 < e.Args.Length) ScreenshotDirectory = e.Args[screenshotIndex + 1];
        var fakeProfile = IsDryRun && e.Args.Contains("--dry-run-fake-profile", StringComparer.OrdinalIgnoreCase);
        services = new AppServices(IsDryRun);
        RegisterExceptionHandlers();
        try
        {
            await Services.InitializeAsync(CancellationToken.None);
            if (!File.Exists(AppServices.ProfilePath))
            {
                var candidateName = ProfileDiscovery.SelectCandidate(Directory.EnumerateFiles(AppContext.BaseDirectory).Select(Path.GetFileName).Where(name => name is not null).Select(name => name!));
                if (candidateName is not null)
                {
                    await Services.ImportProfileAsync(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, candidateName)), CancellationToken.None);
                    StartupNotice = $"Profil {candidateName} içe aktarıldı; güvenli klasöre kaydedildi.";
                    Services.Log("Yanındaki tek profil güvenli klasöre içe aktarıldı: " + candidateName);
                }
            }
            if (fakeProfile && !File.Exists(AppServices.ProfilePath))
                await Services.ImportProfileAsync("[Interface]\nPrivateKey = dry-run-placeholder\nAddress = 10.66.66.2/32\n\n[Peer]\nPublicKey = dry-run-placeholder\nAllowedIPs = 0.0.0.0/0\nEndpoint = 92.5.137.228:51820\n", CancellationToken.None);
        }
        catch (Exception ex) { Services.Log("Başlatma hatası:" + Environment.NewLine + ex); }
        var window = new MainWindow();
        MainWindow = window;
        window.Show();
        window.RefreshPrerequisiteState();
        if (StartupNotice is not null) window.SetStartupNotice(StartupNotice);
        if (ScreenshotDirectory is { } directory) await window.CaptureScreenshotsAsync(directory);
    }

    private void RegisterExceptionHandlers()
    {
        DispatcherUnhandledException += (_, e) => { ReportException("UI", e.Exception); e.Handled = true; };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => ReportException("Uygulama alanı", e.ExceptionObject as Exception ?? new Exception(e.ExceptionObject?.ToString()));
        TaskScheduler.UnobservedTaskException += (_, e) => { ReportException("Gözetimsiz görev", e.Exception); e.SetObserved(); };
    }

    private static void ReportException(string source, Exception exception)
    {
        try { Services.Log($"İşlenmeyen hata ({source}):{Environment.NewLine}{exception}"); } catch { }
        if (Current?.Dispatcher is { } dispatcher && !dispatcher.HasShutdownStarted)
            dispatcher.BeginInvoke(() => MessageBox.Show($"Beklenmeyen bir hata oluştu. Ayrıntılar günlük dosyasına yazıldı.\n\n{exception.Message}", "BDO Tunnel hatası", MessageBoxButton.OK, MessageBoxImage.Error));
    }
}
