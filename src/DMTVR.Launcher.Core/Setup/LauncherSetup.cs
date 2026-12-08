using DMTVR.Launcher.Core.Diagnostics;

namespace DMTVR.Launcher.Core.Setup;

/// <summary>The Windows parts of installing the launcher (shortcuts, the Apps &amp; features entry), behind an interface for tests.</summary>
public interface ISetupSystem
{
    void CreateShortcut(string linkPath, string targetExe, string description);
    void DeleteFile(string path);
    void WriteUninstallEntry(UninstallEntry entry);
    void RemoveUninstallEntry(string key);
    /// <summary>Deletes the files after this process has exited (a running exe can't delete itself).</summary>
    void DeleteAfterExit(IReadOnlyList<string> files, string folderIfEmpty);
}

public sealed record UninstallEntry(string Key, string DisplayName, string DisplayVersion, string Publisher, string InstallLocation,
                                   string DisplayIcon, string UninstallString, string? HelpLink, long EstimatedSizeKb);

/// <summary>Where the launcher puts itself and its shortcuts. Everything is per user: no administrator rights needed.</summary>
public sealed record SetupLocations(string InstallDirectory, string StartMenuFolder, string DesktopFolder)
{
    public const string ExeName = "DMTVR Launcher.exe";
    public const string ShortcutName = "D.M.TVR Launcher.lnk";
    public const string UninstallKey = "DMTVR-Launcher";

    public string InstalledExe => Path.Combine(InstallDirectory, ExeName);
    public string StartMenuShortcut => Path.Combine(StartMenuFolder, ShortcutName);
    public string DesktopShortcut => Path.Combine(DesktopFolder, ShortcutName);

    /// <summary>True under Wine / Proton (Linux, Steam Deck): ntdll.dll there exports wine_get_version.</summary>
    public static bool IsWine()
    {
        try
        {
            return System.Runtime.InteropServices.NativeLibrary.TryLoad("ntdll.dll", out var h)
                   && System.Runtime.InteropServices.NativeLibrary.TryGetExport(h, "wine_get_version", out _);
        }
        catch (Exception) { return false; }
    }

    public static SetupLocations ForCurrentUser() => new(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "D.M.TVR Launcher"),
        Environment.GetFolderPath(Environment.SpecialFolder.Programs),
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
}

/// <summary>
/// Installs the launcher for the current user (copy into %LOCALAPPDATA%\Programs, Start menu + optional Desktop shortcut,
/// an entry in Windows' installed apps list) and uninstalls it again. The game, its saves and the launcher's settings
/// folder are never touched by either.
/// </summary>
public sealed class LauncherSetup(SetupLocations where, ISetupSystem system, ILog log)
{
    public SetupLocations Where => where;

    public bool IsRunningInstalled(string? exe) =>
        exe is not null && string.Equals(Path.GetFullPath(exe), Path.GetFullPath(where.InstalledExe), StringComparison.OrdinalIgnoreCase);

    public bool IsInstalled => File.Exists(where.InstalledExe);

    /// <summary>Copies the running exe into place (temp file + rename, so a half copy never counts) and registers it.</summary>
    public string Install(string currentExe, string version, string publisher, string? helpLink, bool desktopShortcut)
    {
        if (IsRunningInstalled(currentExe)) throw new InvalidOperationException("The launcher is already running from its install folder.");
        Directory.CreateDirectory(where.InstallDirectory);
        var tmp = where.InstalledExe + ".installing";
        File.Copy(currentExe, tmp, overwrite: true);
        if (new FileInfo(tmp).Length != new FileInfo(currentExe).Length) throw new IOException("The copy of the launcher came out the wrong size.");
        File.Move(tmp, where.InstalledExe, overwrite: true);

        system.CreateShortcut(where.StartMenuShortcut, where.InstalledExe, "D.M.TVR Launcher");
        if (desktopShortcut) system.CreateShortcut(where.DesktopShortcut, where.InstalledExe, "D.M.TVR Launcher");
        system.WriteUninstallEntry(new UninstallEntry(SetupLocations.UninstallKey, "D.M.TVR Launcher", version, publisher, where.InstallDirectory,
            where.InstalledExe, $"\"{where.InstalledExe}\" --uninstall", helpLink, Math.Max(1, new FileInfo(where.InstalledExe).Length / 1024)));
        log.Info($"Launcher {version} installed to {where.InstallDirectory} (desktop shortcut: {desktopShortcut}).");
        return where.InstalledExe;
    }

    /// <summary>Removes the shortcuts and the installed-apps entry now, and the launcher's own files once it has closed.</summary>
    public void Uninstall()
    {
        system.DeleteFile(where.StartMenuShortcut);
        system.DeleteFile(where.DesktopShortcut);
        system.RemoveUninstallEntry(SetupLocations.UninstallKey);
        // Only the launcher's own files, by name: never a recursive delete.
        var exe = where.InstalledExe;
        system.DeleteAfterExit(new[] { exe, exe + ".old", exe + ".new", exe + ".installing" }, where.InstallDirectory);
        log.Info("Launcher uninstalled (game files, saves and launcher settings were left in place).");
    }
}
