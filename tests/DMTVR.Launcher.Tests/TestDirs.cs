namespace DMTVR.Launcher.Tests;

/// <summary>Temporary folders under the test output (on the project drive, not C:\Temp); deleted on dispose.</summary>
public sealed class TempDir : IDisposable
{
    public string Path { get; }
    public TempDir()
    {
        Path = System.IO.Path.Combine(AppContext.BaseDirectory, "testtmp", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }
    public string File(string relative, string content = "x")
    {
        var full = System.IO.Path.Combine(Path, relative);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        System.IO.File.WriteAllText(full, content);
        return full;
    }
    public void Dispose() { try { Directory.Delete(Path, true); } catch (IOException) { } }
}
