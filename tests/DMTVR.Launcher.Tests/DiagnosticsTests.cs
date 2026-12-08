using System.IO.Compression;
using DMTVR.Launcher.Core.Config;
using DMTVR.Launcher.Core.Diagnostics;

namespace DMTVR.Launcher.Tests;

public class DiagnosticsTests
{
    [Fact]
    public async Task Bundle_has_logs_settings_and_report_but_never_the_sign_in_token_or_cache()
    {
        using var dir = new TempDir();
        var root = Path.Combine(dir.Path, "Launcher");
        var logs = Path.Combine(root, "logs");
        Directory.CreateDirectory(logs);
        Directory.CreateDirectory(Path.Combine(root, "cache"));
        File.WriteAllText(Path.Combine(root, "settings.json"), "{}");
        File.WriteAllText(Path.Combine(root, "github-signin.bin"), "SECRET-TOKEN");
        File.WriteAllText(Path.Combine(root, "cache", "releases-playtest.json"), "private release list");
        File.WriteAllText(Path.Combine(logs, "launcher-2026-12-08.log"), "older");
        // Today's log is still open for writing by the launcher.
        using var open = new FileStream(Path.Combine(logs, "launcher-2026-12-09.log"), FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
        open.Write("today"u8);
        open.Flush();

        var report = await DiagnosticReport.BuildAsync(new Dictionary<string, string> { ["Launcher version"] = "1.0.0" }, null, default);
        Assert.Contains("Launcher version: 1.0.0", report);
        var zipPath = Path.Combine(dir.Path, "diag.zip");
        Assert.Equal(4, DiagnosticReport.Export(zipPath, report, root, logs));

        using var zip = ZipFile.OpenRead(zipPath);
        var names = zip.Entries.Select(e => e.FullName).Order().ToArray();
        Assert.Equal(new[] { "logs/launcher-2026-12-08.log", "logs/launcher-2026-12-09.log", "report.txt", "settings.json" }, names);
        foreach (var e in zip.Entries)
        {
            using var r = new StreamReader(e.Open());
            var text = r.ReadToEnd();
            Assert.DoesNotContain("SECRET-TOKEN", text);
            Assert.DoesNotContain("private release list", text);
        }
    }

    [Fact]
    public void Download_limit_outside_the_offered_values_is_reset()
    {
        var s = new LauncherSettings { DownloadLimitMBps = 7 };
        Assert.Contains(s.Sanitize(), f => f.Contains("download limit"));
        Assert.Equal(0, s.DownloadLimitMBps);
        var ok = new LauncherSettings { DownloadLimitMBps = 25, AutoDownloadUpdates = true };
        Assert.Empty(ok.Sanitize());
    }
}
