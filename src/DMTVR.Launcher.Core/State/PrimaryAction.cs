using DMTVR.Launcher.Core.Install;

namespace DMTVR.Launcher.Core.State;

/// <summary>What the big button does. Each value is only offered when the launcher can really do it.</summary>
public enum PrimaryAction
{
    /// <summary>Choose a folder that already holds a D.M.TVR build.</summary>
    LocateGame,
    Install,
    ResumeDownload,
    DownloadUpdate,
    /// <summary>An update is downloaded and verified; applying it is one click.</summary>
    UpdateReady,
    Play,
    /// <summary>The game is running (button disabled).</summary>
    Playing,
    Repair,
    /// <summary>Something is in progress (download, install, verify): button disabled, progress shown.</summary>
    Busy,
}

/// <summary>Everything the button decision depends on. Capabilities switch on as milestones land.</summary>
public sealed record LauncherSnapshot(
    InstallStatus Install,
    bool GameRunning,
    bool Busy = false,
    bool UpdateAvailable = false,
    bool UpdateStaged = false,
    bool DownloadPaused = false,
    bool CanInstall = false,
    bool CanUpdate = false,
    bool CanRepair = false,
    /// <summary>A verify found damaged or missing files in a playable install.</summary>
    bool NeedsRepair = false);

public static class PrimaryActionResolver
{
    public static PrimaryAction Resolve(LauncherSnapshot s)
    {
        if (s.GameRunning) return PrimaryAction.Playing;          // never touch files while the game runs
        if (s.Busy) return PrimaryAction.Busy;
        if (s.DownloadPaused && (s.CanInstall || s.CanUpdate)) return PrimaryAction.ResumeDownload;

        switch (s.Install)
        {
            case InstallStatus.NotInstalled:
                return s.CanInstall ? PrimaryAction.Install : PrimaryAction.LocateGame;
            case InstallStatus.Damaged:
                return s.CanRepair ? PrimaryAction.Repair : PrimaryAction.LocateGame;
            default:
                if (s.CanRepair && s.NeedsRepair) return PrimaryAction.Repair;
                if (s.CanUpdate && s.UpdateStaged) return PrimaryAction.UpdateReady;
                if (s.CanUpdate && s.UpdateAvailable) return PrimaryAction.DownloadUpdate;
                return PrimaryAction.Play;
        }
    }

    public static string Label(PrimaryAction a) => a switch
    {
        PrimaryAction.LocateGame => "LOCATE GAME",
        PrimaryAction.Install => "INSTALL GAME",
        PrimaryAction.ResumeDownload => "RESUME DOWNLOAD",
        PrimaryAction.DownloadUpdate => "DOWNLOAD UPDATE",
        PrimaryAction.UpdateReady => "UPDATE READY",
        PrimaryAction.Play => "PLAY",
        PrimaryAction.Playing => "PLAYING",
        PrimaryAction.Repair => "REPAIR GAME",
        PrimaryAction.Busy => "WORKING",
        _ => a.ToString().ToUpperInvariant(),
    };
}
