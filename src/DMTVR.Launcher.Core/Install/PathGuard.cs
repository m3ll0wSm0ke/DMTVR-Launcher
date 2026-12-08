namespace DMTVR.Launcher.Core.Install;

/// <summary>
/// Path checks used for everything that comes from a manifest, an archive or a settings file:
/// relative paths may never leave the folder they are resolved against.
/// </summary>
public static class PathGuard
{
    static readonly char[] Invalid = Path.GetInvalidFileNameChars().Where(c => c != '/' && c != '\\').ToArray();

    /// <summary>True for a plain relative path like "DMTVR_Data/Managed/x.dll" (either slash).</summary>
    public static bool IsSafeRelativePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > 400) return false;
        if (path.Contains(':')) return false;                       // drive letters, NTFS alternate streams
        if (path[0] is '/' or '\\') return false;                   // rooted / UNC
        if (Path.IsPathRooted(path)) return false;
        foreach (var segment in path.Split('/', '\\'))
        {
            if (segment.Length == 0) return false;                  // "a//b", trailing slash
            if (segment is "." or "..") return false;
            if (segment.EndsWith(' ') || segment.EndsWith('.')) return false; // Windows trims these: aliasing tricks
            if (segment.IndexOfAny(Invalid) >= 0) return false;
            if (IsReservedDeviceName(segment)) return false;
        }
        return true;
    }

    static bool IsReservedDeviceName(string segment)
    {
        var name = segment.Split('.')[0].ToUpperInvariant();
        return name is "CON" or "PRN" or "AUX" or "NUL"
            || (name.Length == 4 && (name.StartsWith("COM") || name.StartsWith("LPT")) && char.IsDigit(name[3]));
    }

    /// <summary>Resolves a relative path under root, or throws if it would land anywhere else.</summary>
    public static string ResolveUnder(string root, string relativePath)
    {
        if (!IsSafeRelativePath(relativePath))
            throw new InvalidDataException($"Unsafe relative path: '{relativePath}'.");
        var fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(fullRoot, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        if (!full.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Path escapes the install folder: '{relativePath}'.");
        return full;
    }

    /// <summary>True for an absolute local folder path we are willing to install into.</summary>
    public static bool IsUsableInstallDirectory(string? path, out string reason)
    {
        reason = "";
        if (string.IsNullOrWhiteSpace(path)) { reason = "No folder chosen."; return false; }
        if (path.Length > 200) { reason = "That folder path is too long."; return false; }
        if (!Path.IsPathFullyQualified(path)) { reason = "Choose a full folder path (like E:\\Games\\D.M.TVR)."; return false; }
        if (path.StartsWith(@"\\", StringComparison.Ordinal)) { reason = "Network folders are not supported."; return false; }
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full) ?? "";
        if (string.Equals(full.TrimEnd('\\'), root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
        { reason = "Choose a folder, not the whole drive."; return false; }
        foreach (var sys in new[] { Environment.SpecialFolder.Windows, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 })
        {
            var s = Environment.GetFolderPath(sys);
            if (s.Length > 0 && full.StartsWith(s, StringComparison.OrdinalIgnoreCase))
            { reason = "Windows and Program Files need administrator rights; choose another folder."; return false; }
        }
        return true;
    }
}
