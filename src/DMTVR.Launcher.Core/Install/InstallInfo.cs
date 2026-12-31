using System.Text.Json;
using DMTVR.Launcher.Core.Config;
using DMTVR.Launcher.Core.Versioning;

namespace DMTVR.Launcher.Core.Install;

public enum InstallStatus
{
    /// <summary>No D.M.TVR in the folder (or no folder chosen).</summary>
    NotInstalled,
    /// <summary>Installed by the launcher: version and channel are known.</summary>
    Installed,
    /// <summary>A D.M.TVR build the player unzipped themselves: playable, version unknown until verified.</summary>
    Unmanaged,
    /// <summary>The launcher's install record is there but the game executable is missing.</summary>
    Damaged,
}

/// <summary>The launcher's record of what it installed (.dmtvr-install.json in the install folder).</summary>
public sealed record InstallRecord(string Version, string Channel, DateTimeOffset InstalledUtc, string Executable)
{
    public const string FileName = ".dmtvr-install.json";
}

public sealed record InstallState(InstallStatus Status, string? Directory, InstallRecord? Record, string? ExecutablePath, string Detail)
{
    public SemVersion? Version => Record is not null && SemVersion.TryParse(Record.Version, out var v) ? v : null;
}

/// <summary>Looks at an install folder and says what is in it. Reads only; never changes anything.</summary>
public static class InstallDetector
{
    public static InstallState Inspect(string? directory, LauncherConfig config)
    {
        if (string.IsNullOrWhiteSpace(directory) || !System.IO.Directory.Exists(directory))
            return new InstallState(InstallStatus.NotInstalled, directory, null, null, "No game folder yet.");

        var recordFile = Path.Combine(directory, InstallRecord.FileName);
        InstallRecord? record = null;
        string? recordProblem = null;
        if (File.Exists(recordFile))
        {
            try
            {
                record = JsonSerializer.Deserialize<InstallRecord>(File.ReadAllText(recordFile));
                if (record is null || !PathGuard.IsSafeRelativePath(record.Executable) || !SemVersion.TryParse(record.Version, out _))
                { recordProblem = "install record is invalid"; record = null; }
            }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
            { recordProblem = "install record is unreadable"; record = null; }
        }

        var exeRelative = record?.Executable ?? config.GameExecutable;
        var exe = PathGuard.ResolveUnder(directory, exeRelative);
        var data = PathGuard.ResolveUnder(directory, config.GameDataFolder);
        // The Unreal builds (2.0 on) have no Unity data folder: Headset/DMTVR.exe and Flat/DMTVRFlat.exe, each with its own files.
        bool unreal = Game.GameLauncher.IsUnreal(directory);
        if (record is null && unreal) exe = PathGuard.ResolveUnder(directory, Game.GameLauncher.HeadsetExe);
        bool hasGame = File.Exists(exe) && (unreal || System.IO.Directory.Exists(data));

        if (record is not null)
            return hasGame
                ? new InstallState(InstallStatus.Installed, directory, record, exe, $"Version {record.Version} ({record.Channel}).")
                : new InstallState(InstallStatus.Damaged, directory, record, exe, "Game files are missing from the install folder.");

        if (recordProblem is not null)
            return new InstallState(InstallStatus.Damaged, directory, null, hasGame ? exe : null, $"The {recordProblem}.");

        return hasGame
            ? new InstallState(InstallStatus.Unmanaged, directory, null, exe, "D.M.TVR build found; version not verified yet.")
            : new InstallState(InstallStatus.NotInstalled, directory, null, null, "This folder does not contain D.M.TVR.");
    }
}
