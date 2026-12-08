using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DMTVR.Launcher.Core.Config;
using DMTVR.Launcher.Core.Diagnostics;
using DMTVR.Launcher.Core.Install;
using DMTVR.Launcher.Core.State;

namespace DMTVR.Launcher.App.ViewModels;

/// <summary>Download settings (auto-download, speed limit) and the diagnostics export.</summary>
public sealed partial class MainViewModel
{
    [ObservableProperty] bool isExportingDiagnostics;

    public bool AutoDownload
    {
        get => m_Settings.AutoDownloadUpdates;
        set
        {
            if (m_Settings.AutoDownloadUpdates == value) return;
            m_Settings.AutoDownloadUpdates = value;
            Save();
            OnPropertyChanged();
            m_Log.Info($"Auto-download updates: {value}");
            if (value) MaybeAutoUpdate();
        }
    }

    /// <summary>Read by the downloader on every chunk, so a change applies to a download already running.</summary>
    public long DownloadLimitBytesPerSecond => m_Settings.DownloadLimitMBps * 1_000_000L;

    public string DownloadLimitText => m_Settings.DownloadLimitMBps == 0 ? "No limit" : $"{m_Settings.DownloadLimitMBps} MB/s";

    [RelayCommand] void FasterDownloads() => StepDownloadLimit(+1);
    [RelayCommand] void SlowerDownloads() => StepDownloadLimit(-1);

    void StepDownloadLimit(int step)
    {
        // Order shown: 1, 2, 5, ... 100, then "No limit" as the fastest.
        var order = LauncherSettings.DownloadLimits.Where(v => v > 0).Append(0).ToList();
        int i = order.IndexOf(m_Settings.DownloadLimitMBps);
        int next = Math.Clamp(i + step, 0, order.Count - 1);
        if (next == i) return;
        m_Settings.DownloadLimitMBps = order[next];
        Save();
        OnPropertyChanged(nameof(DownloadLimitText));
        m_Log.Info($"Download limit: {DownloadLimitText}");
    }

    /// <summary>Starts (or resumes) an update by itself when the player turned that on and nothing else is going on.</summary>
    void MaybeAutoUpdate()
    {
        if (!m_Settings.AutoDownloadUpdates || IsInstalling || m_GameRunning) return;
        if (ResumableJob is { Kind: PendingJob.Update }) { m_Log.Info("Auto-download: resuming the paused update."); _ = ResumeAsync(); }
        else if (UpdateAvailable) { m_Log.Info("Auto-download: starting the update."); _ = StartUpdateAsync(); }
        else if (HandBuildUpdate) { m_Log.Info("Auto-download: updating the hand-added build."); _ = VerifyAndRepairAsync(repair: true); }
    }

    [RelayCommand]
    async Task ExportDiagnostics()
    {
        if (IsExportingDiagnostics) return;
        var file = m_Shell.PickSaveFile("Save launcher diagnostics", $"DMTVR-Launcher-diagnostics-{DateTime.Now:yyyyMMdd-HHmm}.zip", "Zip file (*.zip)|*.zip");
        if (file is null) return;
        IsExportingDiagnostics = true;
        try
        {
            var facts = new Dictionary<string, string>
            {
                ["Launcher version"] = LauncherVersion,
                ["Channel"] = Channel + (m_Config.Channels[Channel].RequiresSignIn ? (IsSignedIn ? " (signed in)" : " (not signed in)") : ""),
                ["Install status"] = m_Install.Status + (m_Install.Record is { } r ? $" {r.Version} ({r.Channel}, installed {r.InstalledUtc:yyyy-MM-dd})" : ""),
                ["Install folder"] = m_Install.Directory ?? "none",
                ["Free space"] = FreeSpaceText,
                ["Game running"] = m_GameRunning ? "yes" : "no",
                ["Latest release seen"] = Latest is { } l ? $"{l.Version} ({m_LastCheck!.Source}, checked {m_LastCheck.CheckedUtc:yyyy-MM-dd HH:mm} UTC)" : "none",
                ["Paused job"] = m_PendingJob is { } j ? $"{j.Kind} {j.Version}" : "none",
                ["Previous version kept"] = RollbackVersion ?? "none",
                ["Download limit"] = DownloadLimitText,
                ["Auto-download"] = m_Settings.AutoDownloadUpdates.ToString(),
            };
            var report = await DiagnosticReport.BuildAsync(facts, m_Http, CancellationToken.None);
            int n = await Task.Run(() => DiagnosticReport.Export(file, report, m_Paths.Root, m_Paths.Logs));
            m_Log.Info($"Diagnostics exported ({n} files) to {file}");
            Say($"Diagnostics saved ({n} files). Nothing was sent anywhere; share the zip only if you want to.", StatusTone.Good);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            m_Log.Error("Diagnostics export failed.", e);
            Say("Couldn't save the diagnostics: " + e.Message, StatusTone.Error);
        }
        finally
        {
            IsExportingDiagnostics = false;
            Refresh();
        }
    }
}
