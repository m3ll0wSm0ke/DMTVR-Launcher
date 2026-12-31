using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DMTVR.Launcher.Core.Game;
using DMTVR.Launcher.Core.Install;
using DMTVR.Launcher.Core.Manifest;

namespace DMTVR.Launcher.App.ViewModels;

/// <summary>Verify every file, repair only what's damaged, and adopt a build the player unzipped by hand.</summary>
public sealed partial class MainViewModel
{
    IReadOnlyList<ManifestFile>? m_BadFiles;
    string? m_BadFilesFor;

    [ObservableProperty] bool canVerify;

    string? InstallKey => m_Install.Directory is { } d ? $"{d}|{m_Install.Record?.Version}|{m_Install.Record?.InstalledUtc:O}" : null;

    /// <summary>The last verify of this exact install found damaged or missing files.</summary>
    bool NeedsRepair => m_BadFiles is { Count: > 0 } && m_BadFilesFor == InstallKey;

    bool CanRepairNow => m_Installer is not null && !IsInstalling && Latest is not null
                         && (NeedsRepair || m_Install.Status == InstallStatus.Damaged);

    [RelayCommand]
    void VerifyFiles() { if (CanVerify) _ = VerifyAndRepairAsync(repair: false); }

    async Task VerifyAndRepairAsync(bool repair)
    {
        if (m_Installer is null || m_Install.Directory is not { } dir || IsInstalling) return;
        IsInstalling = true;
        m_BusyLabel = repair ? "REPAIRING" : "CHECKING";
        Say(null);
        ProgressFraction = 0;
        ProgressStageText = "Checking every file";
        ProgressBytesText = ProgressSpeedText = "";
        m_InstallCts = new CancellationTokenSource();
        var ct = m_InstallCts.Token;
        var progress = new Progress<InstallProgress>(ShowProgress);
        bool Running() => m_Install.ExecutablePath is { } exe && GameLauncher.IsAnyRunning(exe, m_Install.Directory);
        Refresh();
        try
        {
            InstallPackage? package = null;
            var manifest = m_Installer.ReadInstalledManifest(dir);
            bool adopting = manifest is null;
            if (manifest is null)
            {
                // A hand-added build (or one whose records were lost): check it against the newest release.
                if (Latest is not { HasWindowsBuild: true } latest) throw new IntegrityException("There's no release to check this build against yet.");
                package = await LoadLatestAsync(latest);
                manifest = package.Manifest;
            }

            var bad = await m_Installer.VerifyAsync(manifest, dir, progress, ct);
            if (bad.Count == 0)
            {
                m_BadFiles = null;
                if (adopting)
                {
                    m_Installer.Adopt(package!, dir);
                    Say($"Every file matches v{manifest.Version}. The launcher now manages this build, so updates and repairs work for it.", StatusTone.Good);
                }
                else Say($"All {manifest.Files.Count} files are intact.", StatusTone.Good);
                return;
            }

            m_BadFiles = bad;
            m_BadFilesFor = InstallKey;
            if (!repair)
            {
                Say(adopting
                    ? $"{bad.Count} of {manifest.Files.Count} files differ from v{manifest.Version}. Repair replaces just those with the release's files."
                    : $"{bad.Count} {(bad.Count == 1 ? "file is" : "files are")} damaged or missing. Repair downloads just {(bad.Count == 1 ? "that one" : "those")}.",
                    StatusTone.Warn);
                return;
            }

            m_BusyLabel = "REPAIRING";
            if (m_LastCheck?.Find(manifest.SemVer) is { } release)
            {
                package ??= await LoadLatestAsync(release);
                await m_Installer.RepairAsync(package, dir, bad, progress, ct, Running);
                Say(adopting
                    ? $"Updated this build to v{manifest.Version}: {bad.Count} {(bad.Count == 1 ? "file" : "files")} replaced. The launcher keeps it up to date from now on."
                    : $"Repaired {bad.Count} {(bad.Count == 1 ? "file" : "files")}. Every file checks out now.", StatusTone.Good);
            }
            else if (Latest is { HasWindowsBuild: true } latest && latest.Version > manifest.SemVer)
            {
                package = await LoadLatestAsync(latest);
                await m_Installer.UpdateAsync(package, dir, progress, ct, Running, alsoFetch: bad.Select(b => b.Path).ToList());
                Say($"v{manifest.Version} is no longer on GitHub, so the damaged files were fixed by updating to {latest.Version}.", StatusTone.Good);
            }
            else throw new IntegrityException($"v{manifest.Version} is no longer on GitHub, so it can't be repaired from there.");
            m_BadFiles = null;
        }
        catch (OperationCanceledException)
        {
            Say(repair ? "Repair paused. Run it again to carry on." : "File check cancelled.", StatusTone.Neutral);
        }
        catch (Exception e) when (e is IntegrityException or InvalidDataException or IOException or HttpRequestException or UnauthorizedAccessException or TimeoutException)
        {
            m_Log.Error(repair ? "Repair failed." : "Verify failed.", e);
            Say((repair ? "Repair stopped: " : "File check stopped: ") + e.Message, StatusTone.Error);
        }
        finally
        {
            IsInstalling = false;
            m_InstallCts.Dispose();
            m_InstallCts = null;
            m_RollbackKey = "";
            Refresh();
        }
    }
}
