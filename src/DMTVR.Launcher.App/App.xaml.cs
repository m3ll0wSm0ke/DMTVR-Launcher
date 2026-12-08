using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DMTVR.Launcher.App.Services;
using DMTVR.Launcher.App.ViewModels;
using DMTVR.Launcher.App.Views;
using DMTVR.Launcher.Core.Config;
using DMTVR.Launcher.Core.Diagnostics;

namespace DMTVR.Launcher.App;

public partial class App : Application
{
    FileLog? m_Log;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Proton / Wine (Steam Deck): WPF's GPU path can leave the window black there; software rendering always draws.
        if (Core.Setup.SetupLocations.IsWine() || Environment.GetEnvironmentVariable("DMTVR_SOFTWARE_RENDER") == "1")
            System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        var paths = AppPaths.FromEnvironment();
        paths.EnsureCreated();
        m_Log = new FileLog(paths.Logs);
        m_Log.Info($"Launcher starting ({string.Join(' ', e.Args)}){(Core.Setup.SetupLocations.IsWine() ? " under Wine/Proton, software rendering" : "")}");
        DispatcherUnhandledException += (_, ex) =>
        {
            m_Log.Error("Unhandled UI error.", ex.Exception);
            MessageBox.Show($"Something went wrong: {ex.Exception.Message}\n\nDetails are in the launcher logs.", "D.M.TVR Launcher", MessageBoxButton.OK, MessageBoxImage.Error);
            ex.Handled = true;
        };

        var setup = new Core.Setup.LauncherSetup(Core.Setup.SetupLocations.ForCurrentUser(), new WindowsSetupSystem(), m_Log);
        // --uninstall: from Windows' installed apps list.
        if (e.Args.Contains("--uninstall"))
        {
            var answer = MessageBox.Show("Uninstall the D.M.TVR Launcher?\n\nThe game, your saves and the launcher's settings are not removed.",
                                         "D.M.TVR Launcher", MessageBoxButton.OKCancel, MessageBoxImage.Question);
            if (answer == MessageBoxResult.OK) setup.Uninstall();
            Shutdown();
            return;
        }

        LauncherConfig config;
        using (var s = typeof(App).Assembly.GetManifestResourceStream("launcher.config.json")
                       ?? throw new InvalidOperationException("launcher.config.json is missing from the build."))
            config = LauncherConfig.Load(s);

        var store = new SettingsStore(paths.SettingsFile, m_Log);
        var vm = new MainViewModel(config, store.Load(), store, paths, m_Log, new WindowsShell());
#if DEBUG
        if (Environment.GetEnvironmentVariable("DMTVR_DEV_GITHUB_TOKEN") is { Length: > 0 } devToken) vm.DevUseToken(devToken);
#endif
        var http = Core.Releases.GitHubReleaseClient.CreateHttpClient(vm.LauncherVersion);
        // Self-update: a newer launcher from the launcher's own public releases, checked against the signed launcher manifest.
        var selfDownloads = Core.Releases.GitHubReleaseClient.CreateHttpClient(vm.LauncherVersion);
        selfDownloads.Timeout = Timeout.InfiniteTimeSpan;
        int from = Array.IndexOf(e.Args, "--updated-from");
        vm.AttachSelfUpdate(new Core.SelfUpdate.LauncherUpdater(http, new Core.Install.FileDownloader(selfDownloads), config.ManifestKeys, m_Log, paths.Root),
                            Environment.ProcessPath, from >= 0 && from + 1 < e.Args.Length ? e.Args[from + 1] : null);
        vm.AttachReleases(new Core.Releases.ReleaseService(new Core.Releases.GitHubReleaseClient(http), Path.Combine(paths.Root, "cache"), m_Log),
                          new TokenStore(paths.Root, m_Log), http);
        // Big downloads: no overall timeout (a 1 GB pack can take a while); FileDownloader's stall timeout catches dead links.
        var downloads = Core.Releases.GitHubReleaseClient.CreateHttpClient(vm.LauncherVersion);
        downloads.Timeout = Timeout.InfiniteTimeSpan;
        var gameDownloader = new Core.Install.FileDownloader(downloads) { MaxBytesPerSecond = () => vm.DownloadLimitBytesPerSecond };
        vm.AttachInstaller(new Core.Install.GameInstaller(gameDownloader, m_Log, config.ManifestKeys, config.GameId),
                           new Core.Install.ReleasePackageLoader(http, config.ManifestKeys, config.GameId),
                           new Core.Install.PendingJobStore(Path.Combine(paths.Root, "pending-job.json")));
        // The offer to install isn't shown in review screenshots / debug runs from the build folder.
        bool reviewRun = e.Args.Contains("--screenshot") || e.Args.Any(a => a.StartsWith("--demo-"));
        vm.AttachSetup(setup, reviewRun && !e.Args.Contains("--show-install-offer") ? null : Environment.ProcessPath);
        var window = new MainWindow(vm);
        MainWindow = window;

        // --screenshot <file.png> [--settings]: renders the real window to a PNG and exits (used for review shots).
        int shot = Array.IndexOf(e.Args, "--screenshot");
        if (shot >= 0 && shot + 1 < e.Args.Length)
        {
            var file = e.Args[shot + 1];
            bool settings = e.Args.Contains("--settings");
            window.ContentRendered += async (_, _) =>
            {
                if (settings) vm.OpenSettingsCommand.Execute(null);
                await Task.Delay(600);
                if (e.Args.Contains("--settings-bottom") && window.FindName("SettingsScroll") is System.Windows.Controls.ScrollViewer sv) sv.ScrollToEnd();
                for (int i = 0; i < 100 && vm.IsChecking; i++) await Task.Delay(100);
                await Task.Delay(300);
                Snapshot(window, file);
                Shutdown();
            };
        }
#if DEBUG
        // --demo-install <folder> <shot-prefix>: drives a real install through the UI and screenshots each stage.
        int demo = Array.IndexOf(e.Args, "--demo-install");
        if (demo >= 0 && demo + 2 < e.Args.Length)
        {
            var dir = e.Args[demo + 1];
            var prefix = e.Args[demo + 2];
            window.ContentRendered += async (_, _) =>
            {
                for (int i = 0; i < 150 && (vm.IsChecking || vm.PrimaryLabel != "INSTALL GAME"); i++) await Task.Delay(100);
                Snapshot(window, prefix + "_1_ready.png");
                await vm.DevOpenInstallAsync();
                vm.DevSetInstallTarget(dir);
                await Task.Delay(400);
                Snapshot(window, prefix + "_2_panel.png");
                var install = vm.StartInstallCommand.ExecuteAsync(null);
                for (int i = 0; i < 6000 && vm.ProgressFraction < 0.4 && !install.IsCompleted; i++) await Task.Delay(50);
                await Task.Delay(300);
                Snapshot(window, prefix + "_3_progress.png");
                await install;
                await Task.Delay(500);
                Snapshot(window, prefix + "_4_done.png");
                Shutdown();
            };
        }
        // --demo-update <shot-prefix>: drives a real update through the UI and screenshots each stage.
        int demoUp = Array.IndexOf(e.Args, "--demo-update");
        if (demoUp >= 0 && demoUp + 1 < e.Args.Length)
        {
            var prefix = e.Args[demoUp + 1];
            window.ContentRendered += async (_, _) =>
            {
                for (int i = 0; i < 150 && (vm.IsChecking || vm.DevPrimaryAction != "DownloadUpdate"); i++) await Task.Delay(100);
                await Task.Delay(300);
                Snapshot(window, prefix + "_1_available.png");
                vm.PrimaryCommand.Execute(null);
                for (int i = 0; i < 6000 && !vm.IsInstalling; i++) await Task.Delay(20);
                for (int i = 0; i < 6000 && vm.IsInstalling && vm.ProgressFraction < 0.3; i++) await Task.Delay(50);
                await Task.Delay(200);
                Snapshot(window, prefix + "_2_progress.png");
                for (int i = 0; i < 6000 && vm.IsInstalling; i++) await Task.Delay(100);
                await Task.Delay(500);
                Snapshot(window, prefix + "_3_done.png");
                Shutdown();
            };
        }
        // --demo-pad <shot-prefix>: drives the window with scripted pad presses (the same code path as a real pad).
        int demoPad = Array.IndexOf(e.Args, "--demo-pad");
        if (demoPad >= 0 && demoPad + 1 < e.Args.Length)
        {
            var prefix = e.Args[demoPad + 1];
            (ushort, short, short, short)? state = null;
            window.Pad.FakePad = () => state;
            async Task Press(ushort b) { state = (b, 0, 0, 0); await Task.Delay(80); state = (0, 0, 0, 0); await Task.Delay(250); }
            window.ContentRendered += async (_, _) =>
            {
                for (int i = 0; i < 100 && vm.IsChecking; i++) await Task.Delay(100);
                state = (0, 0, 0, 0);
                await Task.Delay(300);
                await Press(0x0002);                         // D-pad down: the ring appears on PLAY
                Snapshot(window, prefix + "_1_ring_on_play.png");
                await Press(0x0008);                         // right: the VR / flat switch
                await Press(0x0008);
                Snapshot(window, prefix + "_2_right.png");
                await Press(0x0010);                         // Start: Settings opens, focus inside it
                await Task.Delay(500);
                await Press(0x0002); await Press(0x0002); await Press(0x0002);
                Snapshot(window, prefix + "_3_settings_nav.png");
                state = (0, 0, 0, short.MinValue); await Task.Delay(500);   // fully pushed: -32768 crashed 1.0.2 on the Deck state = (0, 0, 0, 0);   // right stick: scroll
                await Task.Delay(200);
                Snapshot(window, prefix + "_4_scrolled.png");
                await Press(0x2000);                         // B: back to the main screen
                await Task.Delay(400);
                Snapshot(window, prefix + "_5_back.png");
                Shutdown();
            };
        }

        // --demo-handupdate <shot-prefix>: the owner's case: an old build located by hand gets the latest from GitHub with one press.
        int demoHand = Array.IndexOf(e.Args, "--demo-handupdate");
        if (demoHand >= 0 && demoHand + 1 < e.Args.Length)
        {
            var prefix = e.Args[demoHand + 1];
            window.ContentRendered += async (_, _) =>
            {
                for (int i = 0; i < 200 && (vm.IsChecking || vm.PrimaryLabel != "DOWNLOAD UPDATE"); i++) await Task.Delay(100);
                await Task.Delay(400);
                Snapshot(window, prefix + "_1_old_build.png");
                vm.PrimaryCommand.Execute(null);
                for (int i = 0; i < 100 && !vm.IsInstalling; i++) await Task.Delay(20);
                for (int i = 0; i < 6000 && vm.IsInstalling && vm.ProgressFraction < 0.5; i++) await Task.Delay(20);
                Snapshot(window, prefix + "_2_updating.png");
                for (int i = 0; i < 12000 && vm.IsInstalling; i++) await Task.Delay(100);
                await Task.Delay(600);
                Snapshot(window, prefix + "_3_updated.png");
                Shutdown();
            };
        }

        // --demo-verify <shot-prefix>: verify a hand-added build, then repair (and adopt) it, screenshotting each stage.
        int demoVer = Array.IndexOf(e.Args, "--demo-verify");
        if (demoVer >= 0 && demoVer + 1 < e.Args.Length)
        {
            var prefix = e.Args[demoVer + 1];
            window.ContentRendered += async (_, _) =>
            {
                for (int i = 0; i < 150 && (vm.IsChecking || !vm.CanVerify); i++) await Task.Delay(100);
                await Task.Delay(300);
                Snapshot(window, prefix + "_1_handadded.png");
                vm.VerifyFilesCommand.Execute(null);
                for (int i = 0; i < 100 && !vm.IsInstalling; i++) await Task.Delay(20);
                for (int i = 0; i < 6000 && vm.IsInstalling && vm.ProgressFraction < 0.5; i++) await Task.Delay(20);
                Snapshot(window, prefix + "_2_checking.png");
                for (int i = 0; i < 6000 && vm.IsInstalling; i++) await Task.Delay(100);
                await Task.Delay(400);
                Snapshot(window, prefix + "_3_found.png");
                vm.PrimaryCommand.Execute(null);
                for (int i = 0; i < 100 && !vm.IsInstalling; i++) await Task.Delay(20);
                for (int i = 0; i < 6000 && vm.IsInstalling; i++) await Task.Delay(100);
                await Task.Delay(500);
                Snapshot(window, prefix + "_4_repaired.png");
                vm.OpenSettingsCommand.Execute(null);
                await Task.Delay(800);
                Snapshot(window, prefix + "_5_settings.png");
                Shutdown();
            };
        }
#endif
        var log = m_Log;
        window.ContentRendered += (_, _) =>
        {
            // Start-up time as the player sees it (process start to first drawn frame): for slow-start reports.
            var since = DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime;
            log.Info($"Window shown {since.TotalSeconds:0.0} s after start.");
        };
        window.Show();
    }

    static void Snapshot(Window w, string file)
    {
        // The window's own visual root (includes the adorner layer, e.g. the controller focus ring).
        var root = VisualTreeHelper.GetChildrenCount(w) > 0 && VisualTreeHelper.GetChild(w, 0) is FrameworkElement t ? t : (FrameworkElement)w.Content;
        var dpi = VisualTreeHelper.GetDpi(w);
        var bmp = new RenderTargetBitmap((int)(root.ActualWidth * dpi.DpiScaleX), (int)(root.ActualHeight * dpi.DpiScaleY),
                                         dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bmp.Render(root);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        using var f = File.Create(file);
        enc.Save(f);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        m_Log?.Info("Launcher closed.");
        base.OnExit(e);
    }
}
