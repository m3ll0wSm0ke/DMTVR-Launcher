using System.Diagnostics;
using System.Text;
using DMTVR.Launcher.Core.Config;

namespace DMTVR.Launcher.Core.Game;

/// <summary>Starts the game and tells whether it is running. No shell, no scripts: the verified exe only.</summary>
public static class GameLauncher
{
    /// <summary>The arguments the game's own "Play DMTVR" shortcuts use, plus the player's extra ones.</summary>
    public static IReadOnlyList<string> BuildArguments(DisplayMode mode, string installDirectory, string extraArguments)
    {
        var args = new List<string>();
        if (mode == DisplayMode.FlatScreen) args.Add("-flat");
        args.Add("-logFile");
        args.Add(Path.Combine(installDirectory, "Logs", "Player.log"));
        args.AddRange(Tokenize(extraArguments));
        return args;
    }

    /// <summary>Splits a command line into arguments; double quotes group words ("a b" -> one argument).</summary>
    public static List<string> Tokenize(string? commandLine)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(commandLine)) return result;
        var current = new StringBuilder();
        bool quoted = false, any = false;
        foreach (var c in commandLine)
        {
            if (char.IsControl(c)) throw new ArgumentException("Launch arguments cannot contain control characters.");
            if (c == '"') { quoted = !quoted; any = true; continue; }
            if (char.IsWhiteSpace(c) && !quoted)
            {
                if (any) { result.Add(current.ToString()); current.Clear(); any = false; }
                continue;
            }
            current.Append(c); any = true;
        }
        if (quoted) throw new ArgumentException("Launch arguments have an unclosed quote.");
        if (any) result.Add(current.ToString());
        return result;
    }

    public static Process Start(string executablePath, string installDirectory, IReadOnlyList<string> arguments)
    {
        if (!File.Exists(executablePath)) throw new FileNotFoundException("The game executable is missing.", executablePath);
        Directory.CreateDirectory(Path.Combine(installDirectory, "Logs"));
        var psi = new ProcessStartInfo(executablePath)
        {
            UseShellExecute = false,
            WorkingDirectory = installDirectory,
        };
        foreach (var a in arguments) psi.ArgumentList.Add(a);
        return Process.Start(psi) ?? throw new InvalidOperationException("Windows did not start the game.");
    }

    /// <summary>True when a process is running from exactly this executable (any copy elsewhere is ignored).</summary>
    public static bool IsRunning(string? executablePath)
    {
        if (string.IsNullOrEmpty(executablePath)) return false;
        var full = Path.GetFullPath(executablePath);
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(full)))
        {
            using (p)
            {
                try
                {
                    var path = p.MainModule?.FileName;
                    if (path is not null && string.Equals(Path.GetFullPath(path), full, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                    // Process exited or belongs to another user: not ours.
                }
            }
        }
        return false;
    }
}
