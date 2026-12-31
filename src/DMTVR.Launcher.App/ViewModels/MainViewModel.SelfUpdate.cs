using System.Diagnostics;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DMTVR.Launcher.Core.Install;
using DMTVR.Launcher.Core.Releases;
using DMTVR.Launcher.Core.SelfUpdate;
using DMTVR.Launcher.Core.Versioning;

namespace DMTVR.Launcher.App.ViewModels;

/// <summary>The launcher keeping itself up to date from its own public GitHub releases.</summary>
public sealed partial class MainViewModel
{
    LauncherUpdater? m_LauncherUpdater;
    LauncherUpdate? m_LauncherUpdate;
    string? m_LauncherExe;
    bool m_LauncherCantReplace;

    [ObservableProperty] bool launcherUpdateAvailable;
    [ObservableProperty] string launcherUpdateText = "";
    [ObservableProperty] bool isUpdatingLauncher;

    public void AttachSelfUpdate(LauncherUpdater updater, string? currentExe, string? updatedFrom)
    {
        m_LauncherUpdater = updater;
        m_LauncherExe = currentExe;
        if (currentExe is not null) LauncherUpdater.CleanUp(currentExe);
        if (updatedFrom is not null && SemVersion.TryParse(updatedFrom, out _))
        {
            m_SelfUpdateTried = true;
            m_Log.Info($"Launcher updated from {updatedFrom} to {LauncherVersion}.");
            Say($"The launcher was updated from {updatedFrom} to {LauncherVersion}.", StatusTone.Good);
        }
    }

    /// <summary>Looks for a newer launcher (cached like game checks, so it stays far below GitHub's limits).</summary>
    async Task CheckLauncherAsync(bool force)
    {
        if (m_LauncherUpdater is null || m_Releases is null || IsUpdatingLauncher) return;
        try
        {
            var check = await m_Releases.CheckAsync("launcher", m_Config.LauncherRepository, includePreReleases: false, token: null, force, CancellationToken.None);
            var current = SemVersion.Parse(LauncherVersion);
            m_LauncherUpdate = await m_LauncherUpdater.FindAsync(check.Latest, current, CancellationToken.None);
        }
        catch (Exception e) when (e is IntegrityException or InvalidDataException or HttpRequestException or TaskCanceledException or IOException)
        {
            m_Log.Warn("Launcher update check: " + e.Message);
            m_LauncherUpdate = null;
        }
        LauncherUpdateAvailable = m_LauncherUpdate is not null;
        LauncherUpdateText = m_LauncherUpdate is { } u
            ? (m_LauncherCantReplace ? $"Download launcher {u.Manifest.Version}" : $"Launcher {u.Manifest.Version} available · Update")
            : "";
        // By itself (owner 2026-12-31), once per start and never right after an update, so a failed one can't go round in circles
        if (LauncherUpdateAvailable && !m_SelfUpdateTried && m_Settings.AutoDownloadUpdates && !m_LauncherCantReplace && m_LauncherExe is not null && !IsInstalling && !m_GameRunning)
        {
            m_SelfUpdateTried = true;
            _ = UpdateLauncher();
        }
    }

    bool m_SelfUpdateTried;

    [RelayCommand]
    async Task UpdateLauncher()
    {
        if (m_LauncherUpdate is not { } update || m_LauncherUpdater is null || IsUpdatingLauncher) return;
        if (m_LauncherCantReplace || m_LauncherExe is null)
        {
            if (update.Release.WebUrl is { } url) m_Shell.OpenUrl(url);
            return;
        }
        if (IsInstalling) { Say("Finish or pause the current download first, then update the launcher.", StatusTone.Warn); Refresh(); return; }
        IsUpdatingLauncher = true;
        LauncherUpdateText = $"Downloading launcher {update.Manifest.Version}...";
        try
        {
            var file = await m_LauncherUpdater.DownloadAsync(update,
                f => Application.Current?.Dispatcher.BeginInvoke(() => LauncherUpdateText = $"Downloading launcher {update.Manifest.Version}... {f:P0}"),
                CancellationToken.None);
            try { LauncherUpdater.Apply(m_LauncherExe, file); }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException)
            {
                // e.g. the launcher sits in a folder Windows protects: never ask for admin, just point to the download.
                m_Log.Warn("Launcher can't replace itself here: " + e.Message);
                m_LauncherCantReplace = true;
                Say("The launcher can't update itself in this folder. Use the link at the bottom to download the new one.", StatusTone.Warn);
                return;
            }
            m_Log.Info($"Starting launcher {update.Manifest.Version}.");
            try
            {
                Process.Start(new ProcessStartInfo(m_LauncherExe) { UseShellExecute = false, ArgumentList = { "--updated-from", LauncherVersion } })?.Dispose();
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                LauncherUpdater.Revert(m_LauncherExe);
                m_Log.Error("The new launcher didn't start; the previous one was put back.", e);
                Say("The new launcher didn't start, so the previous one was put back.", StatusTone.Error);
                return;
            }
            Application.Current?.Shutdown();
        }
        catch (Exception e) when (e is IntegrityException or IOException or HttpRequestException or TimeoutException or UnauthorizedAccessException)
        {
            m_Log.Error("Launcher update failed.", e);
            Say("Launcher update stopped: " + e.Message, StatusTone.Error);
        }
        finally
        {
            IsUpdatingLauncher = false;
            if (m_LauncherUpdate is { } u2)
                LauncherUpdateText = m_LauncherCantReplace ? $"Download launcher {u2.Manifest.Version}" : $"Launcher {u2.Manifest.Version} available · Update";
            Refresh();
        }
    }
}
