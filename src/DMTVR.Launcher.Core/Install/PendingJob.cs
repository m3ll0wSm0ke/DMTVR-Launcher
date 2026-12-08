using System.Text.Json;

namespace DMTVR.Launcher.Core.Install;

/// <summary>
/// An install or update that was started but not finished (cancelled, connection lost, launcher closed). Saved in the
/// launcher's own folder so the next start offers "Resume download" and carries on from the work already on disk.
/// </summary>
public sealed record PendingJob(string Kind, string Version, string Channel, string InstallDirectory)
{
    public const string Install = "install", Update = "update";
}

public sealed class PendingJobStore(string file)
{
    public PendingJob? Load()
    {
        try
        {
            if (!File.Exists(file)) return null;
            var j = JsonSerializer.Deserialize<PendingJob>(File.ReadAllText(file));
            return j is { Kind: PendingJob.Install or PendingJob.Update } && Versioning.SemVersion.TryParse(j.Version, out _)
                   && !string.IsNullOrWhiteSpace(j.InstallDirectory) && Path.IsPathFullyQualified(j.InstallDirectory)
                   && PathGuard.IsUsableInstallDirectory(j.InstallDirectory, out _) ? j : null;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }

    public void Save(PendingJob job)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(job));
        File.Move(file + ".tmp", file, overwrite: true);
    }

    public void Clear() { if (File.Exists(file)) File.Delete(file); }
}
