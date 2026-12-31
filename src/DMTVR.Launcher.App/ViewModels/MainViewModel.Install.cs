using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DMTVR.Launcher.Core.Game;
using DMTVR.Launcher.Core.Install;
using DMTVR.Launcher.Core.Releases;
using DMTVR.Launcher.Core.State;

namespace DMTVR.Launcher.App.ViewModels;

/// <summary>Install, update, resume and rollback: the install panel and real download / unpack progress.</summary>
public sealed partial class MainViewModel
{
    InstallPackage? m_Package;
    CancellationTokenSource? m_InstallCts;
    GameInstaller? m_Installer;
    ReleasePackageLoader? m_Loader;
    PendingJobStore? m_Jobs;
    PendingJob? m_PendingJob;
    string? m_RollbackKey;
    string m_BusyLabel = "WORKING";
    DispatcherTimer? m_RollbackConfirmTimer;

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

    [ObservableProperty] string? rollbackVersion;
    [ObservableProperty] bool rollbackArmed;
    [ObservableProperty] bool canPlayAnyway;
    [ObservableProperty] string playAnywayText = "";

    ReleaseInfo? Latest => m_LastCheck?.Latest;

    /// <summary>No game in place and the newest release on the channel can be installed by the launcher.</summary>
    bool CanInstallLatest => Latest is { HasWindowsBuild: true } && m_Installer is not null && !IsInstalling;

    /// <summary>A launcher-installed game, and a newer installable release on its channel.</summary>
    bool UpdateAvailable => m_Install.Status == InstallStatus.Installed && m_Install.Version is { } mine
                            && Latest is { HasWindowsBuild: true } l && l.Version > mine && m_Installer is not null && !IsInstalling;

    /// <summary>A build the player located by hand, and an installable release to bring it to (owner 2026-12-09).</summary>
    bool HandBuildUpdate => m_Install.Status == InstallStatus.Unmanaged && Latest is { HasWindowsBuild: true }
                            && m_Installer is not null && !IsInstalling;

    /// <summary>The paused install or update, if it is still for the newest release (otherwise starting fresh is right).</summary>
    PendingJob? ResumableJob
    {
        get
        {
            if (m_PendingJob is not { } j || j.Channel != Channel || Latest is not { } l || j.Version != l.Version.ToString() || m_Installer is null || IsInstalling) return null;
            return j.Kind == PendingJob.Install
                ? (m_Install.Status == InstallStatus.NotInstalled && GameInstaller.HasSavedWork(j.InstallDirectory, j.Version) ? j : null)
                : (UpdateAvailable && SamePath(j.InstallDirectory, GameDirectory) ? j : null);
        }
    }

    static bool SamePath(string a, string? b) =>
        b is not null && string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    public void AttachInstaller(GameInstaller installer, ReleasePackageLoader loader, PendingJobStore jobs)
    {
        m_Installer = installer; m_Loader = loader; m_Jobs = jobs;
        m_PendingJob = jobs.Load();
        m_RollbackConfirmTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        m_RollbackConfirmTimer.Tick += (_, _) => { m_RollbackConfirmTimer.Stop(); RollbackArmed = false; };

        // Finish an update or rollback that a crash or power cut interrupted, before anything looks at the files.
        foreach (var dir in new[] { m_Settings.InstallDirectory, m_Settings.PlaytestDirectory })
        {
            if (dir is null || !Directory.Exists(dir)) continue;
            try
            {
                if (installer.Recover(dir) is { } finished)
                    Say($"Finished an interrupted {finished.Split(' ')[0]} (the launcher was closed part-way).", StatusTone.Good);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                m_Log.Error("Could not finish an interrupted update.", e);
                Say("An interrupted update couldn't be finished yet: " + e.Message, StatusTone.Error);
            }
        }
        Refresh();
    }

    /// <summary>Status line for a paused job, shown when nothing more urgent is.</summary>
    (string text, StatusTone tone)? JobStatus() => ResumableJob is { } j
        ? (j.Kind == PendingJob.Install
            ? $"The download of D.M.TVR {j.Version} is paused. Resume to carry on where it stopped."
            : $"The update to {j.Version} is paused. Resume to carry on where it stopped.", StatusTone.Warn)
        : null;

    void RefreshInstallExtras()
    {
        // Rollback: worked out when the installed version changes, not every poll (it checks signatures and files).
        var key = m_Install.Status == InstallStatus.Installed && !IsInstalling ? $"{m_Install.Directory}|{m_Install.Record!.Version}|{m_Install.Record.InstalledUtc:O}" : null;
        if (key != m_RollbackKey)
        {
            m_RollbackKey = key;
            RollbackVersion = key is null || m_Installer is null ? null : m_Installer.RollbackVersion(m_Install.Directory!);
        }
        CanPlayAnyway = !m_GameRunning && !IsInstalling && m_Install.Status is InstallStatus.Installed or InstallStatus.Unmanaged
                        && m_Action is PrimaryAction.DownloadUpdate or PrimaryAction.ResumeDownload or PrimaryAction.Repair;
        CanVerify = m_Installer is not null && !IsInstalling && !m_GameRunning && m_Install.Status != InstallStatus.NotInstalled;
        PlayAnywayText = !CanPlayAnyway ? "" : m_Install.Record is { } rec ? $"Play v{rec.Version} without updating" : "Play this build without updating";
    }

    // ---- fresh install ------------------------------------------------------------------------
    async Task OpenInstallAsync()
    {
        var release = Latest;
        if (release is null || m_Loader is null) return;
        IsInstallPanelOpen = true;
        IsLoadingPackage = true;
        InstallProblem = "";
        CanStartInstall = false;
        InstallTitle = $"Install D.M.TVR {release.Version}" + (release.IsPreRelease ? "  ·  Playtest" : "");
        InstallTarget = GameDirectory is { } d && !Directory.Exists(d) ? d : DefaultGameDirectory;
        try
        {
            m_Package = await LoadLatestAsync(release);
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

    async Task<InstallPackage> LoadLatestAsync(ReleaseInfo release)
    {
        var repo = m_Config.Channels[Channel];
        string? token = repo.RequiresSignIn ? await ValidTokenAsync() : null;
        return await m_Loader!.LoadAsync(release, Channel, token, CancellationToken.None);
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

    static string Size(long bytes) => bytes >= 1e9 ? $"{bytes / 1e9:0.00} GB" : $"{Math.Max(bytes / 1e6, bytes > 0 ? 1 : 0):0} MB";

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
        if (m_Package is not { } package || !CanStartInstall) return;
        IsInstallPanelOpen = false;
        var job = new PendingJob(PendingJob.Install, package.Manifest.Version, Channel, Path.GetFullPath(InstallTarget));
        await RunJobAsync(job, () => Task.FromResult(package));
    }

    // ---- update / resume ----------------------------------------------------------------------
    async Task StartUpdateAsync()
    {
        if (Latest is not { } release || GameDirectory is not { } dir) return;
        var job = new PendingJob(PendingJob.Update, release.Version.ToString(), Channel, Path.GetFullPath(dir));
        await RunJobAsync(job, () => LoadLatestAsync(release));
    }

    async Task ResumeAsync()
    {
        if (ResumableJob is not { } job || Latest is not { } release) return;
        await RunJobAsync(job, () => LoadLatestAsync(release));
    }

    /// <summary>Runs an install or update with real progress. Saved first, so closing the launcher only pauses it.</summary>
    async Task RunJobAsync(PendingJob job, Func<Task<InstallPackage>> load)
    {
        if (m_Installer is null || m_Jobs is null || IsInstalling) return;
        bool update = job.Kind == PendingJob.Update;
        IsInstalling = true;
        m_BusyLabel = update ? "UPDATING" : "INSTALLING";
        Say(null);
        ProgressFraction = 0;
        ProgressStageText = update ? "Checking the update" : "Checking the release";
        ProgressBytesText = ProgressSpeedText = "";
        m_InstallCts = new CancellationTokenSource();
        var progress = new Progress<InstallProgress>(ShowProgress);
        m_Jobs.Save(job);
        m_PendingJob = job;
        Refresh();
        try
        {
            var package = await load();
            if (update)
            {
                var plan = await m_Installer.UpdateAsync(package, job.InstallDirectory, progress, m_InstallCts.Token,
                    isGameRunning: () => m_Install.ExecutablePath is { } exe && GameLauncher.IsAnyRunning(exe, m_Install.Directory));
                Say($"Updated to {package.Manifest.Version}. Downloaded {Size(plan.DownloadSize)} of {Size(package.Manifest.DownloadSize)}; every changed file was checked.", StatusTone.Good);
            }
            else
            {
                await m_Installer.InstallAsync(package, job.InstallDirectory, progress, m_InstallCts.Token);
                m_Settings.SetDirectoryFor(job.Channel, job.InstallDirectory);
                Save();
                Say($"D.M.TVR {package.Manifest.Version} is installed. Every file was checked.", StatusTone.Good);
            }
            m_Jobs.Clear();
            m_PendingJob = null;
        }
        catch (OperationCanceledException)
        {
            Say("Paused. What's downloaded is kept: Resume carries on where it stopped, even after closing the launcher.", StatusTone.Neutral);
        }
        catch (Exception e) when (e is IntegrityException or InvalidDataException or IOException or HttpRequestException or UnauthorizedAccessException or TimeoutException)
        {
            m_Log.Error(update ? "Update failed." : "Install failed.", e);
            Say((update ? "Update stopped: " : "Install stopped: ") + e.Message, StatusTone.Error);
        }
        finally
        {
            IsInstalling = false;
            m_InstallCts.Dispose();
            m_InstallCts = null;
            m_RollbackKey = "";   // re-check what can be rolled back
            Refresh();
        }
    }

    [RelayCommand]
    void CancelInstall() => m_InstallCts?.Cancel();

    [RelayCommand]
    void PlayAnyway()
    {
        if (!CanPlayAnyway) return;
        Play();
        Refresh();
    }

    // ---- rollback -----------------------------------------------------------------------------
    [RelayCommand]
    void RollbackGame()
    {
        if (m_Installer is null || RollbackVersion is null || m_Install.Directory is not { } dir || IsInstalling) return;
        if (!RollbackArmed) { RollbackArmed = true; m_RollbackConfirmTimer?.Start(); return; }
        m_RollbackConfirmTimer?.Stop();
        RollbackArmed = false;
        try
        {
            var v = m_Installer.Rollback(dir, () => m_Install.ExecutablePath is { } exe && GameLauncher.IsAnyRunning(exe, m_Install.Directory));
            Say($"Back on version {v}. Your saves weren't touched.", StatusTone.Good);
        }
        catch (Exception e) when (e is IntegrityException or IOException or UnauthorizedAccessException)
        {
            m_Log.Error("Rollback failed.", e);
            Say("Couldn't roll back: " + e.Message, StatusTone.Error);
        }
        m_RollbackKey = "";
        Refresh();
    }

    void ShowProgress(InstallProgress p)
    {
        ProgressFraction = p.Fraction;
        ProgressStageText = p.Stage switch
        {
            InstallStage.Downloading or InstallStage.Extracting or InstallStage.Finishing => p.Detail,
            InstallStage.Verifying => p.Detail.Length > 0 ? p.Detail : "Checking every file",
            InstallStage.Done => m_BusyLabel switch { "UPDATING" => "Updated", "REPAIRING" => "Repaired", _ => "Installed" },
            _ => "Preparing",
        };
        ProgressBytesText = p.BytesTotal > 0 ? $"{Size(p.BytesDone)} of {Size(p.BytesTotal)}  ·  {p.Fraction:P0}" : "";
        ProgressSpeedText = p.BytesPerSecond > 1 && p.Stage is InstallStage.Downloading or InstallStage.Verifying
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
    public string DevPrimaryAction => m_Action.ToString();
#endif

    static string Eta(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours} h {t.Minutes} min" : t.TotalMinutes >= 1 ? $"{(int)t.TotalMinutes} min" : $"{t.Seconds} s";
}
