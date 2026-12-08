using System.Diagnostics;
using DMTVR.Launcher.Core.Config;
using Microsoft.Win32;

namespace DMTVR.Launcher.App.Services;

/// <summary>Things that touch Windows directly (dialogs, Explorer, the browser), behind an interface for tests.</summary>
public interface IShell
{
    string? PickFolder(string title, string? initialDirectory);
    string? PickSaveFile(string title, string defaultName, string filter);
    void OpenUrl(string url);
    void OpenFolder(string path);
    /// <summary>Puts text on the clipboard; false if the clipboard is busy or unavailable.</summary>
    bool CopyText(string text);
}

public sealed class WindowsShell : IShell
{
    public string? PickFolder(string title, string? initialDirectory)
    {
        var dlg = new OpenFolderDialog { Title = title, Multiselect = false };
        if (!string.IsNullOrEmpty(initialDirectory) && Directory.Exists(initialDirectory)) dlg.InitialDirectory = initialDirectory;
        return dlg.ShowDialog() == true ? dlg.FolderName : null;
    }

    public string? PickSaveFile(string title, string defaultName, string filter)
    {
        var dlg = new SaveFileDialog { Title = title, FileName = defaultName, Filter = filter, AddExtension = true, OverwritePrompt = true };
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    }

    /// <summary>Opens only https links (all of which come from the launcher's own configuration).</summary>
    public void OpenUrl(string url)
    {
        if (!LauncherConfig.IsHttpsUrl(url)) return;
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
    }

    public void OpenFolder(string path)
    {
        if (!Directory.Exists(path)) return;
        var psi = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
        psi.ArgumentList.Add(path);
        Process.Start(psi)?.Dispose();
    }

    public bool CopyText(string text)
    {
        // The clipboard can be held by another program for a moment: try a few times.
        for (var i = 0; i < 5; i++)
        {
            try { System.Windows.Clipboard.SetText(text); return true; }
            catch (System.Runtime.InteropServices.ExternalException) { Thread.Sleep(40); }
        }
        return false;
    }
}
