using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DMTVR.Launcher.Core.Install;

namespace DMTVR.Launcher.App.ViewModels;

/// <summary>First-time installation: the install panel and real download / unpack progress.</summary>
public sealed partial class MainViewModel
{
    InstallPackage? m_Package;
    CancellationTokenSource? m_InstallCts;
    GameInstaller? m_Installer;
    ReleasePackageLoader? m_Loader;

    [ObservableProperty] bool isInstallPanelOpen;
    [ObservableProperty] bool isLoadingPackage;
    [ObservableProperty] string installTitle = "";
    [ObservableProperty] string installTarget = "";
    [ObservableProperty] string installDownloadText = "";
    [ObservableProperty] string installDiskText = "";
    [ObservableProperty] string installFreeText = "";
    [ObservableProperty] string installProblem = "";
    [ObservableProperty] bool canStartInstall;

    [ObservableProperty] bool isInstalling;
    [ObservableProperty] double progressFraction;
    [ObservableProperty] string progressStageText = "";
    [ObservableProperty] string progressBytesText = "";
    [ObservableProperty] string progressSpeedText = "";

    /// <summary>The newest release on the channel can be installed by the launcher, and no game is in place.</summary>
    bool CanInstallLatest => m_LastCheck?.Latest is { HasWindowsBuild: true } && m_Installer is not null && !IsInstalling;

    public void AttachInstaller(GameInstaller installer, ReleasePackageLoader loader) { m_Installer = installer; m_Loader = loader; }

    async Task OpenInstallAsync()
    {
        var release = m_LastCheck?.Latest;
        if (release is null || m_Loader is null) return;
        IsInstallPanelOpen = true;
        IsLoadingPackage = true;
        InstallProblem = "";
        CanStartInstall = false;
        InstallTitle = $"Install D.M.TVR {release.Version}" + (release.IsPreRelease ? "  ·  Playtest" : "");
        InstallTarget = m_Settings.InstallDirectory is { } d && !Directory.Exists(d) ? d : m_Paths.DefaultInstallDirectory;
        try
        {
            var repo = m_Config.Channels[Channel];
            string? token = repo.RequiresSignIn ? await ValidTokenAsync() : null;
            m_Package = await m_Loader.LoadAsync(release, Channel, token, CancellationToken.None);
            UpdateInstallCheck();
        }
        catch (Exception e) when (e is IntegrityException or InvalidDataException or HttpRequestException or TaskCanceledException)
        {
            m_Log.Error("Release could not be prepared for install.", e);
            m_Package = null;
            InstallProblem = "This release can't be installed: " + e.Message;
        }
        finally { IsLoadingPackage = false; }
    }

    void UpdateInstallCheck()
    {
        if (m_Package is null) return;
        var m = m_Package.Manifest;
        InstallDownloadText = Size(m.DownloadSize);
        InstallDiskText = Size(m.InstalledSize);
        InstallFreeText = GameInstaller.FreeBytes(InstallTarget) is { } free ? Size(free) : "unknown";
        InstallProblem = GameInstaller.CheckTarget(InstallTarget, m);
        CanStartInstall = InstallProblem.Length == 0;
    }

    static string Size(long bytes) => bytes >= 1e9 ? $"{bytes / 1e9:0.00} GB" : $"{bytes / 1e6:0} MB";

    [RelayCommand]
    void ChooseInstallFolder()
    {
        var picked = m_Shell.PickFolder("Choose where to install D.M.TVR (an empty or new folder)", Path.GetDirectoryName(InstallTarget));
        if (picked is null) return;
        // Picking a non-empty parent (like E:\Games) installs into a "D.M.TVR" folder inside it.
        if (Directory.Exists(picked) && Directory.EnumerateFileSystemEntries(picked).Any()) picked = Path.Combine(picked, "D.M.TVR");
        InstallTarget = picked;
        UpdateInstallCheck();
    }

    [RelayCommand]
    void CloseInstallPanel() { if (!IsInstalling) IsInstallPanelOpen = false; }

    [RelayCommand]
    async Task StartInstall()
    {
        if (m_Package is null || m_Installer is null || !CanStartInstall) return;
        IsInstallPanelOpen = false;
        IsInstalling = true;
        Say(null);
        m_InstallCts = new CancellationTokenSource();
        var target = InstallTarget;
        var progress = new Progress<InstallProgress>(ShowProgress);
        Refresh();
        try
        {
            await m_Installer.InstallAsync(m_Package, target, progress, m_InstallCts.Token);
            m_Settings.InstallDirectory = target;
            Save();
            Say($"D.M.TVR {m_Package.Manifest.Version} is installed. Every file was checked.", StatusTone.Good);
        }
        catch (OperationCanceledException)
        {
            Say("Install cancelled. Downloaded packages are kept, so installing again carries on where it stopped.", StatusTone.Neutral);
        }
        catch (Exception e) when (e is IntegrityException or InvalidDataException or IOException or HttpRequestException or UnauthorizedAccessException or TimeoutException)
        {
            m_Log.Error("Install failed.", e);
            Say("Install failed: " + e.Message, StatusTone.Error);
        }
        finally
        {
            IsInstalling = false;
            m_InstallCts.Dispose();
            m_InstallCts = null;
            Refresh();
        }
    }

    [RelayCommand]
    void CancelInstall() => m_InstallCts?.Cancel();

    void ShowProgress(InstallProgress p)
    {
        ProgressFraction = p.Fraction;
        ProgressStageText = p.Stage switch
        {
            InstallStage.Downloading => p.Detail,
            InstallStage.Extracting => p.Detail,
            InstallStage.Verifying => "Checking every file",
            InstallStage.Finishing => "Finishing up",
            InstallStage.Done => "Installed",
            _ => "Preparing",
        };
        ProgressBytesText = $"{Size(p.BytesDone)} of {Size(p.BytesTotal)}  ·  {p.Fraction:P0}";
        ProgressSpeedText = p.BytesPerSecond > 1 && p.Stage == InstallStage.Downloading
            ? $"{p.BytesPerSecond / 1e6:0.0} MB/s" + (p.Remaining is { } r ? $"  ·  {Eta(r)} left" : "")
            : "";
        StatusText = ProgressStageText;
    }

#if DEBUG
    // ---- developer test hooks: compiled into Debug builds only, never into a Release (player) build ----
    /// <summary>Uses a token from the developer's environment for this session only (not saved).</summary>
    public void DevUseToken(string token) { m_Token = new Core.Auth.GitHubToken(token, null, null, null); IsSignedIn = true; }
    public Task DevOpenInstallAsync() => OpenInstallAsync();
    public void DevSetInstallTarget(string dir) { InstallTarget = dir; UpdateInstallCheck(); }
#endif

    static string Eta(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours} h {t.Minutes} min" : t.TotalMinutes >= 1 ? $"{(int)t.TotalMinutes} min" : $"{t.Seconds} s";
}
