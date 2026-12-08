using System.Diagnostics;
using DMTVR.Launcher.Core.Setup;
using Microsoft.Win32;

namespace DMTVR.Launcher.App.Services;

/// <summary>Shortcuts via the Windows Script Host shell object; the uninstall entry under HKCU (no admin rights).</summary>
public sealed class WindowsSetupSystem : ISetupSystem
{
    const string UninstallRoot = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\";

    public void CreateShortcut(string linkPath, string targetExe, string description)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(linkPath)!);
        var type = Type.GetTypeFromProgID("WScript.Shell") ?? throw new IOException("Windows can't create shortcuts here.");
        dynamic shell = Activator.CreateInstance(type)!;
        try
        {
            dynamic link = shell.CreateShortcut(linkPath);
            link.TargetPath = targetExe;
            link.WorkingDirectory = Path.GetDirectoryName(targetExe);
            link.IconLocation = targetExe + ",0";
            link.Description = description;
            link.Save();
            System.Runtime.InteropServices.Marshal.FinalReleaseComObject(link);
        }
        finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell); }
    }

    public void DeleteFile(string path) { if (File.Exists(path)) File.Delete(path); }

    public void WriteUninstallEntry(UninstallEntry e)
    {
        using var key = Registry.CurrentUser.CreateSubKey(UninstallRoot + e.Key);
        key.SetValue("DisplayName", e.DisplayName);
        key.SetValue("DisplayVersion", e.DisplayVersion);
        key.SetValue("Publisher", e.Publisher);
        key.SetValue("InstallLocation", e.InstallLocation);
        key.SetValue("DisplayIcon", e.DisplayIcon);
        key.SetValue("UninstallString", e.UninstallString);
        if (e.HelpLink is not null) key.SetValue("URLInfoAbout", e.HelpLink);
        key.SetValue("EstimatedSize", (int)Math.Min(int.MaxValue, e.EstimatedSizeKb), RegistryValueKind.DWord);
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    public void RemoveUninstallEntry(string key) => Registry.CurrentUser.DeleteSubKeyTree(UninstallRoot + key, throwOnMissingSubKey: false);

    public void DeleteAfterExit(IReadOnlyList<string> files, string folderIfEmpty)
    {
        // A small cmd waits for this process to close, deletes the named files, then the folder only if it's empty.
        var dels = string.Join(" & ", files.Select(f => $"del /f /q \"{f}\" 2>nul"));
        var cmd = $"/d /c ping -n 3 127.0.0.1 >nul & {dels} & rmdir \"{folderIfEmpty}\" 2>nul";
        Process.Start(new ProcessStartInfo("cmd.exe", cmd) { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath() })?.Dispose();
    }
}
