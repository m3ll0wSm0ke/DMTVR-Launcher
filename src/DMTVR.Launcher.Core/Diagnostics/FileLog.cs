namespace DMTVR.Launcher.Core.Diagnostics;

public interface ILog
{
    void Info(string message);
    void Warn(string message);
    void Error(string message, Exception? e = null);
}

/// <summary>Plain-text daily log files in the launcher's logs folder; keeps the newest 14.</summary>
public sealed class FileLog : ILog
{
    readonly string m_Folder;
    readonly object m_Lock = new();
    public string Folder => m_Folder;

    public FileLog(string folder)
    {
        m_Folder = folder;
        Directory.CreateDirectory(folder);
        Prune(14);
    }

    public string CurrentFile => Path.Combine(m_Folder, $"launcher-{DateTime.Now:yyyy-MM-dd}.log");

    public void Info(string message) => Write("INFO ", message);
    public void Warn(string message) => Write("WARN ", message);
    public void Error(string message, Exception? e = null) => Write("ERROR", e is null ? message : $"{message}\n{e}");

    void Write(string level, string message)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {level} {message}{Environment.NewLine}";
        lock (m_Lock)
        {
            try { File.AppendAllText(CurrentFile, line); }
            catch (IOException) { /* logging must never take the launcher down */ }
            catch (UnauthorizedAccessException) { }
        }
    }

    void Prune(int keep)
    {
        try
        {
            foreach (var f in new DirectoryInfo(m_Folder).GetFiles("launcher-*.log")
                         .OrderByDescending(f => f.Name).Skip(keep))
                f.Delete();
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

/// <summary>Collects log lines in memory (tests).</summary>
public sealed class MemoryLog : ILog
{
    public List<string> Lines { get; } = new();
    public void Info(string message) => Lines.Add("INFO " + message);
    public void Warn(string message) => Lines.Add("WARN " + message);
    public void Error(string message, Exception? e = null) => Lines.Add("ERROR " + message);
}
