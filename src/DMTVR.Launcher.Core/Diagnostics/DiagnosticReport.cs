using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;

namespace DMTVR.Launcher.Core.Diagnostics;

/// <summary>
/// A diagnostics bundle the player saves themselves (to attach to a bug report if they choose). Nothing is sent
/// anywhere. It holds the launcher's logs, its settings, a version/system report and a quick network check.
/// The GitHub sign-in token, the release cache and the game's own files are never included.
/// </summary>
public static class DiagnosticReport
{
    /// <summary>Files from the launcher folder that may go into the bundle (anything else, like the sign-in token, stays out).</summary>
    static readonly string[] Included = { "settings.json", "pending-job.json" };

    public static async Task<string> BuildAsync(IReadOnlyDictionary<string, string> facts, HttpClient? http, CancellationToken ct)
    {
        var sb = new StringBuilder();
        sb.AppendLine("D.M.TVR Launcher diagnostics");
        sb.AppendLine($"Created: {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}");
        sb.AppendLine($"Windows: {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})");
        sb.AppendLine($".NET: {RuntimeInformation.FrameworkDescription}");
        foreach (var (k, v) in facts) sb.AppendLine($"{k}: {v}");

        sb.AppendLine();
        sb.AppendLine("Network check (HTTPS, no sign-in):");
        if (http is null) sb.AppendLine("  skipped");
        else
            foreach (var url in new[] { "https://api.github.com/rate_limit", "https://github.com/" })
                sb.AppendLine("  " + await ProbeAsync(http, url, ct).ConfigureAwait(false));
        return sb.ToString();
    }

    static async Task<string> ProbeAsync(HttpClient http, string url, CancellationToken ct)
    {
        var watch = Stopwatch.StartNew();
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(10));
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            using var res = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
            var extra = res.Headers.TryGetValues("x-ratelimit-remaining", out var left) ? $", API requests left this hour: {left.First()}" : "";
            return $"{url} -> {(int)res.StatusCode} in {watch.ElapsedMilliseconds} ms{extra}";
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return $"{url} -> failed after {watch.ElapsedMilliseconds} ms: {e.Message}";
        }
    }

    /// <summary>Writes the bundle: report.txt, the launcher's logs and its settings. Returns the number of files.</summary>
    public static int Export(string zipPath, string report, string launcherRoot, string logsDir)
    {
        var tmp = zipPath + ".tmp";
        if (File.Exists(tmp)) File.Delete(tmp);
        int count = 0;
        using (var zip = ZipFile.Open(tmp, ZipArchiveMode.Create))
        {
            using (var w = new StreamWriter(zip.CreateEntry("report.txt").Open())) w.Write(report);
            count++;
            foreach (var name in Included)
            {
                var f = Path.Combine(launcherRoot, name);
                if (File.Exists(f)) { AddShared(zip, f, name); count++; }
            }
            if (Directory.Exists(logsDir))
                foreach (var log in Directory.GetFiles(logsDir, "*.log").OrderBy(f => f))
                { AddShared(zip, log, "logs/" + Path.GetFileName(log)); count++; }
        }
        File.Move(tmp, zipPath, overwrite: true);
        return count;
    }

    /// <summary>Copies a file that may still be open for writing (today's log).</summary>
    static void AddShared(ZipArchive zip, string file, string entryName)
    {
        using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var output = zip.CreateEntry(entryName, CompressionLevel.Optimal).Open();
        input.CopyTo(output);
    }
}
