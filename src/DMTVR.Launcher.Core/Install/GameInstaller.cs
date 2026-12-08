using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using DMTVR.Launcher.Core.Diagnostics;
using DMTVR.Launcher.Core.Manifest;

namespace DMTVR.Launcher.Core.Install;

/// <summary>A verified release, ready to install: its signed manifest and where each pack comes from.</summary>
public sealed record InstallPackage(GameManifest Manifest, byte[] ManifestBytes, byte[] SignatureBytes, string Channel,
                                    Func<ManifestPack, DownloadSource> SourceFor);

/// <summary>What an update has to do: which files to fetch, which to delete, and which packs hold them.</summary>
public sealed record UpdatePlan(GameManifest? From, GameManifest To, IReadOnlyList<ManifestFile> Needed,
                                IReadOnlyList<string> Removed, IReadOnlyList<ManifestPack> Packs)
{
    public long DownloadSize => Packs.Sum(p => p.Size);
    public long NeededBytes => Needed.Sum(f => f.Size);

    /// <summary>
    /// A file is kept when the installed manifest has it with the same checksum and the file on disk has the right size.
    /// With no trusted installed manifest everything is fetched again (it still lands in one verified step).
    /// </summary>
    public static UpdatePlan Create(GameManifest? from, GameManifest to, string installDir, IReadOnlyCollection<string>? alsoFetch = null)
    {
        var old = from?.Files.ToDictionary(f => f.Path, StringComparer.OrdinalIgnoreCase);
        var known = alsoFetch is null ? null : new HashSet<string>(alsoFetch, StringComparer.OrdinalIgnoreCase);
        var needed = to.Files.Where(f => known?.Contains(f.Path) == true || !(old is not null && old.TryGetValue(f.Path, out var o) && o.Sha256 == f.Sha256 && o.Size == f.Size
                                           && LocalSize(installDir, f.Path) == f.Size)).ToList();
        var toPaths = to.Files.Select(f => f.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var removed = old?.Keys.Where(p => !toPaths.Contains(p)).ToList() ?? new List<string>();
        var packNames = needed.Select(f => f.Pack).ToHashSet(StringComparer.Ordinal);
        return new UpdatePlan(from, to, needed, removed, to.Packs.Where(p => packNames.Contains(p.Name)).ToList());
    }

    static long LocalSize(string dir, string rel)
    {
        var p = PathGuard.ResolveUnder(dir, rel);
        return File.Exists(p) ? new FileInfo(p).Length : -1;
    }
}

/// <summary>
/// A file swap written to disk before any game file moves, so a crash or power cut part-way is finished on the next
/// start. Every step can run again safely: a file still in the incoming folder hasn't been placed yet; a file already
/// in the outgoing folder was already moved aside.
/// </summary>
public sealed record SwapJournal(string Kind, string Version, IReadOnlyList<string> Replace, IReadOnlyList<string> Remove)
{
    public const string Update = "update", Rollback = "rollback", Repair = "repair";
}

/// <summary>
/// Installs, updates and rolls back the game. Downloads are resumable and verified, files are only placed after every
/// one of them checked out, and nothing in the player's protected folders is ever written or deleted.
/// <para>Layout: a fresh install builds in <c>&lt;folder&gt;.dmtvr-staging</c> and is moved into place in one step.
/// Updates work inside the hidden <c>&lt;folder&gt;\.dmtvr</c> (staging, the previous version's files for rollback,
/// the swap journal), so everything stays on one drive and every move is a rename.</para>
/// </summary>
public sealed class GameInstaller
{
    readonly FileDownloader m_Downloader;
    readonly ILog m_Log;
    readonly IReadOnlyList<TrustedKey> m_Keys;
    readonly string m_GameId;
    public const long DiskMargin = 512L * 1024 * 1024;
    public const string ManifestFileName = ".dmtvr-manifest.json";
    public const string SignatureFileName = ".dmtvr-manifest.json.sig";
    static readonly string[] Metadata = { ManifestFileName, SignatureFileName, InstallRecord.FileName };

    /// <summary>Tests only: stop with an IOException after this many file moves, as a power cut would.</summary>
    internal int? CrashAfterMoves { get; set; }
    int m_Moves;

    public GameInstaller(FileDownloader downloader, ILog log, IReadOnlyList<TrustedKey>? keys = null, string gameId = "dmtvr")
    {
        m_Downloader = downloader; m_Log = log; m_Keys = keys ?? Array.Empty<TrustedKey>(); m_GameId = gameId;
    }

    static string Full(string dir) => Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    public static string StagingFor(string installDir) => Full(installDir) + ".dmtvr-staging";
    public static string WorkDir(string installDir) => Path.Combine(Full(installDir), ".dmtvr");
    static string UpdateStaging(string installDir) => Path.Combine(WorkDir(installDir), "staging");
    public static string BackupDir(string installDir) => Path.Combine(WorkDir(installDir), "previous");
    static string RollbackOut(string installDir) => Path.Combine(WorkDir(installDir), "rollback-out");
    static string JournalFile(string installDir) => Path.Combine(WorkDir(installDir), "journal.json");
    static string RepairStaging(string installDir) => Path.Combine(WorkDir(installDir), "repair");
    static string RepairOut(string installDir) => Path.Combine(WorkDir(installDir), "repair-out");

    /// <summary>True when a fresh install or an update of <paramref name="version"/> has work saved from an earlier session.</summary>
    public static bool HasSavedWork(string installDir, string version) =>
        Directory.Exists(Path.Combine(StagingFor(installDir), version)) || Directory.Exists(Path.Combine(UpdateStaging(installDir), version));

    /// <summary>Bytes needed on the install drive for a fresh install (downloads + installed files + a margin).</summary>
    public static long SpaceNeeded(GameManifest m) => m.DownloadSize + m.InstalledSize + DiskMargin;

    /// <summary>Empty string if the folder can take a fresh install, otherwise why not.</summary>
    public static string CheckTarget(string installDir, GameManifest m, Func<string, long?>? freeSpace = null)
    {
        if (!PathGuard.IsUsableInstallDirectory(installDir, out var why)) return why;
        if (Directory.Exists(installDir) && Directory.EnumerateFileSystemEntries(installDir).Any())
            return "That folder isn't empty. Choose an empty folder, or a new one (the launcher creates it).";
        var staged = DirectorySize(Path.Combine(StagingFor(installDir), m.Version));   // resumed work is already on the drive
        return SpaceProblem(installDir, SpaceNeeded(m) - staged, freeSpace);
    }

    static string SpaceProblem(string dir, long needed, Func<string, long?>? freeSpace)
    {
        var free = (freeSpace ?? FreeBytes)(dir);
        return free is { } f && f < needed ? $"Not enough space: {Gb(needed)} needed, {Gb(f)} free." : "";
    }

    static string Gb(long b) => $"{b / 1e9:0.0} GB";

    public static long? FreeBytes(string path)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(path));
            if (string.IsNullOrEmpty(root)) return null;
            var d = new DriveInfo(root);
            return d.IsReady ? d.AvailableFreeSpace : null;
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { return null; }
    }

    static long DirectorySize(string dir)
    {
        try { return Directory.Exists(dir) ? new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) : 0; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }

    // ================================================================ fresh install
    public async Task InstallAsync(InstallPackage package, string installDir, IProgress<InstallProgress>? progress, CancellationToken ct,
                                   Func<string, long?>? freeSpace = null)
    {
        var m = package.Manifest;
        installDir = Full(installDir);
        var problem = CheckTarget(installDir, m, freeSpace);
        if (problem.Length > 0) throw new IntegrityException(problem);

        var root = StagingFor(installDir);
        var stage = Path.Combine(root, m.Version);
        RemoveOtherVersions(root, m.Version);
        var gameDir = Path.Combine(stage, "game");
        m_Log.Info($"Installing {m.GameId} {m.Version} ({m.Packs.Count} packs, {m.DownloadSize / 1e6:0} MB) into {installDir}");

        await FetchAsync(package, m.Files, stage, gameDir, progress, ct).ConfigureAwait(false);
        Report(progress, InstallStage.Verifying, m.DownloadSize, "Checking every file");
        CheckPlaced(gameDir, m.Files);

        Report(progress, InstallStage.Finishing, m.DownloadSize, "Finishing up");
        WriteMetadata(gameDir, package);
        ct.ThrowIfCancellationRequested();
        if (Directory.Exists(installDir)) Directory.Delete(installDir);   // empty (checked above)
        Directory.CreateDirectory(Path.GetDirectoryName(installDir)!);
        Directory.Move(gameDir, installDir);                                // same drive: one atomic rename
        TryDelete(root);
        m_Log.Info($"Installed {m.Version} into {installDir}.");
        Report(progress, InstallStage.Done, m.DownloadSize, "Installed");
    }

    // ================================================================ update
    /// <summary>The installed game's signed manifest, or null when there is none or it doesn't verify.</summary>
    public GameManifest? ReadInstalledManifest(string installDir) => ReadVerified(Full(installDir));

    GameManifest? ReadVerified(string dir)
    {
        try
        {
            var bytes = File.ReadAllBytes(Path.Combine(dir, ManifestFileName));
            ManifestSignature.Verify(bytes, File.ReadAllBytes(Path.Combine(dir, SignatureFileName)), m_Keys);
            return GameManifest.Parse(bytes, m_GameId);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return null; }
    }

    public UpdatePlan PlanUpdate(InstallPackage package, string installDir, IReadOnlyCollection<string>? alsoFetch = null) =>
        UpdatePlan.Create(ReadInstalledManifest(installDir), package.Manifest, Full(installDir), alsoFetch);

    /// <summary>
    /// Updates an installed game in place: fetches only the packs that hold changed files, verifies them, then swaps
    /// the files in under a journal. The replaced files are kept so the update can be rolled back.
    /// </summary>
    public async Task<UpdatePlan> UpdateAsync(InstallPackage package, string installDir, IProgress<InstallProgress>? progress, CancellationToken ct,
                                              Func<bool>? isGameRunning = null, Func<string, long?>? freeSpace = null,
                                              IReadOnlyCollection<string>? alsoFetch = null)
    {
        installDir = Full(installDir);
        Recover(installDir);
        var m = package.Manifest;
        var plan = PlanUpdate(package, installDir, alsoFetch);
        var stagingRoot = UpdateStaging(installDir);
        var stage = Path.Combine(stagingRoot, m.Version);
        RemoveOtherVersions(stagingRoot, m.Version);
        var space = SpaceProblem(installDir, plan.DownloadSize + plan.NeededBytes + DiskMargin - DirectorySize(stage), freeSpace);
        if (space.Length > 0) throw new IntegrityException(space);
        HideWorkDir(installDir);
        m_Log.Info($"Updating {plan.From?.Version ?? "an unverified install"} -> {m.Version}: {plan.Needed.Count} files to fetch " +
                   $"({plan.Packs.Count} of {m.Packs.Count} packs, {plan.DownloadSize / 1e6:0} MB), {plan.Removed.Count} to remove.");

        var incoming = Path.Combine(stage, "incoming");
        await FetchAsync(package, plan.Needed, stage, incoming, progress, ct).ConfigureAwait(false);
        Report(progress, InstallStage.Verifying, plan.DownloadSize, "Checking every file");
        CheckPlaced(incoming, plan.Needed);
        WriteMetadata(incoming, package);

        ct.ThrowIfCancellationRequested();
        if (isGameRunning?.Invoke() == true)
            throw new IntegrityException("Close D.M.TVR first. The update is downloaded and finishes when you try again.");
        Report(progress, InstallStage.Finishing, plan.DownloadSize, "Applying the update");
        TryDelete(BackupDir(installDir));   // only the version just before this one is kept
        TryDelete(RollbackOut(installDir));
        RunJournal(installDir, new SwapJournal(SwapJournal.Update, m.Version,
            plan.Needed.Select(f => f.Path).Concat(Metadata).ToList(), plan.Removed));
        m_Log.Info($"Updated to {m.Version}.");
        Report(progress, InstallStage.Done, plan.DownloadSize, "Updated");
        return plan;
    }

    // ================================================================ rollback
    /// <summary>The version a rollback would return to, or null when the kept files can't restore it completely.</summary>
    public string? RollbackVersion(string installDir) => RollbackJournal(Full(installDir))?.Version;

    SwapJournal? RollbackJournal(string installDir)
    {
        var backup = BackupDir(installDir);
        if (!Directory.Exists(backup) || File.Exists(JournalFile(installDir))) return null;
        if (Metadata.Any(n => !File.Exists(Path.Combine(backup, n)))) return null;
        var previous = ReadVerified(backup);
        var current = ReadVerified(installDir);
        if (previous is null || current is null || previous.Version == current.Version) return null;

        var now = current.Files.ToDictionary(f => f.Path, StringComparer.OrdinalIgnoreCase);
        var differs = previous.Files.Where(f => !now.TryGetValue(f.Path, out var c) || c.Sha256 != f.Sha256).ToList();
        // Every file that differs must have been kept with the right size; otherwise a rollback isn't offered.
        foreach (var f in differs)
        {
            var kept = PathGuard.ResolveUnder(backup, f.Path);
            if (!File.Exists(kept) || new FileInfo(kept).Length != f.Size) return null;
        }
        var oldPaths = previous.Files.Select(f => f.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var remove = current.Files.Where(f => !oldPaths.Contains(f.Path)).Select(f => f.Path).ToList();
        return new SwapJournal(SwapJournal.Rollback, previous.Version, differs.Select(f => f.Path).Concat(Metadata).ToList(), remove);
    }

    /// <summary>Puts the previous version back from the files kept by the last update. Returns that version.</summary>
    public string Rollback(string installDir, Func<bool>? isGameRunning = null)
    {
        installDir = Full(installDir);
        Recover(installDir);
        var journal = RollbackJournal(installDir) ?? throw new IntegrityException("There is no complete previous version to go back to.");
        if (isGameRunning?.Invoke() == true) throw new IntegrityException("Close D.M.TVR first.");
        TryDelete(RollbackOut(installDir));
        m_Log.Info($"Rolling back to {journal.Version}: {journal.Replace.Count} files restored, {journal.Remove.Count} removed.");
        RunJournal(installDir, journal);
        m_Log.Info($"Rolled back to {journal.Version}.");
        return journal.Version;
    }

    // ================================================================ verify / repair
    /// <summary>
    /// Checks every file the manifest lists: present, right size, right SHA-256. Returns the ones that aren't.
    /// Reads only. Files the manifest doesn't list (saves, the player's own additions) are ignored.
    /// </summary>
    public async Task<IReadOnlyList<ManifestFile>> VerifyAsync(GameManifest m, string installDir, IProgress<InstallProgress>? progress, CancellationToken ct)
    {
        installDir = Full(installDir);
        var bad = new List<ManifestFile>();
        long total = m.InstalledSize, done = 0;
        var meter = new TransferMeter(total);
        var buffer = new byte[1 << 20];
        var lastReport = DateTime.MinValue;
        await Task.Run(() =>
        {
            for (int i = 0; i < m.Files.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var f = m.Files[i];
                var path = PathGuard.ResolveUnder(installDir, f.Path);
                if (!File.Exists(path) || new FileInfo(path).Length != f.Size) { bad.Add(f); meter.Skip(f.Size); done += f.Size; continue; }
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20))
                using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
                {
                    int n;
                    while ((n = stream.Read(buffer)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        hash.AppendData(buffer, 0, n);
                        meter.Add(n);
                        if ((DateTime.UtcNow - lastReport).TotalMilliseconds > 100)
                        {
                            lastReport = DateTime.UtcNow;
                            progress?.Report(new InstallProgress(InstallStage.Verifying, meter.Done, total, meter.BytesPerSecond, meter.Remaining,
                                $"Checking file {i + 1} of {m.Files.Count}"));
                        }
                    }
                    if (Convert.ToHexStringLower(hash.GetHashAndReset()) != f.Sha256) bad.Add(f);
                }
            }
        }, ct).ConfigureAwait(false);
        m_Log.Info($"Verified {m.Files.Count} files of {m.Version} in {installDir}: {bad.Count} damaged or missing" +
                   (bad.Count > 0 ? $" ({string.Join(", ", bad.Take(5).Select(b => b.Path))}{(bad.Count > 5 ? ", ..." : "")})." : "."));
        progress?.Report(new InstallProgress(InstallStage.Verifying, total, total, 0, null, "Checked every file"));
        return bad;
    }

    /// <summary>
    /// Writes the launcher's records for a build whose every file was just verified against <paramref name="package"/>
    /// (a build the player unzipped by hand). From then on it updates and repairs like any launcher install.
    /// </summary>
    public void Adopt(InstallPackage package, string installDir)
    {
        installDir = Full(installDir);
        WriteMetadata(installDir, package);
        m_Log.Info($"Adopted the build in {installDir} as {package.Manifest.Version}.");
    }

    /// <summary>
    /// Re-downloads just <paramref name="bad"/> (from the release of the same version), verifies them and swaps them
    /// in under a journal. Also rewrites the launcher's records, which makes a repaired hand-added build managed.
    /// The previous version kept for rollback is left alone.
    /// </summary>
    public async Task RepairAsync(InstallPackage package, string installDir, IReadOnlyList<ManifestFile> bad, IProgress<InstallProgress>? progress,
                                  CancellationToken ct, Func<bool>? isGameRunning = null, Func<string, long?>? freeSpace = null)
    {
        installDir = Full(installDir);
        Recover(installDir);
        var m = package.Manifest;
        var listed = m.Files.ToDictionary(f => f.Path, StringComparer.Ordinal);
        if (bad.Any(b => !listed.TryGetValue(b.Path, out var f) || f.Sha256 != b.Sha256))
            throw new IntegrityException("The repair list doesn't match this release.");
        var root = RepairStaging(installDir);
        var stage = Path.Combine(root, m.Version);
        RemoveOtherVersions(root, m.Version);
        var packs = bad.Select(f => f.Pack).Distinct().Sum(p => m.Packs.First(x => x.Name == p).Size);
        var space = SpaceProblem(installDir, packs + bad.Sum(f => f.Size) + DiskMargin - DirectorySize(stage), freeSpace);
        if (space.Length > 0) throw new IntegrityException(space);
        HideWorkDir(installDir);
        m_Log.Info($"Repairing {bad.Count} files of {m.Version} in {installDir} ({packs / 1e6:0} MB to download).");

        var incoming = Path.Combine(stage, "incoming");
        await FetchAsync(package, bad, stage, incoming, progress, ct).ConfigureAwait(false);
        CheckPlaced(incoming, bad);
        WriteMetadata(incoming, package);
        ct.ThrowIfCancellationRequested();
        if (isGameRunning?.Invoke() == true) throw new IntegrityException("Close D.M.TVR first. The repair is downloaded and finishes when you try again.");
        Report(progress, InstallStage.Finishing, packs, "Putting the repaired files in place");
        TryDelete(RepairOut(installDir));
        RunJournal(installDir, new SwapJournal(SwapJournal.Repair, m.Version, bad.Select(f => f.Path).Concat(Metadata).ToList(), Array.Empty<string>()));
        m_Log.Info($"Repaired {bad.Count} files.");
        Report(progress, InstallStage.Done, packs, "Repaired");
    }

    // ================================================================ journal
    /// <summary>Finishes an update or rollback that was interrupted (crash, power cut). Returns what was finished, or null.</summary>
    public string? Recover(string installDir)
    {
        installDir = Full(installDir);
        var file = JournalFile(installDir);
        if (!File.Exists(file)) return null;
        SwapJournal? j;
        try { j = JsonSerializer.Deserialize<SwapJournal>(File.ReadAllText(file)); }
        catch (JsonException) { j = null; }
        if (j is null || j.Kind is not (SwapJournal.Update or SwapJournal.Rollback or SwapJournal.Repair) || !Versioning.SemVersion.TryParse(j.Version, out _)
            || j.Replace.Concat(j.Remove).Any(p => !PathGuard.IsSafeRelativePath(p)))
        {
            m_Log.Warn("Ignoring an unreadable update journal.");
            File.Delete(file);
            return null;
        }
        m_Log.Warn($"Finishing an interrupted {j.Kind} to {j.Version}.");
        RunJournal(installDir, j);
        return $"{j.Kind} to {j.Version}";
    }

    void RunJournal(string installDir, SwapJournal j)
    {
        var (incoming, outgoing) = j.Kind switch
        {
            SwapJournal.Update => (Path.Combine(UpdateStaging(installDir), j.Version, "incoming"), BackupDir(installDir)),
            SwapJournal.Repair => (Path.Combine(RepairStaging(installDir), j.Version, "incoming"), RepairOut(installDir)),
            _ => (BackupDir(installDir), RollbackOut(installDir)),
        };
        var file = JournalFile(installDir);
        if (!File.Exists(file))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(j));
            File.Move(file + ".tmp", file, overwrite: true);
        }

        foreach (var p in j.Replace)
        {
            var inc = PathGuard.ResolveUnder(incoming, p);
            if (!File.Exists(inc)) continue;                         // placed before an interruption
            MoveAside(PathGuard.ResolveUnder(installDir, p), PathGuard.ResolveUnder(outgoing, p));
            MoveFile(inc, PathGuard.ResolveUnder(installDir, p));
        }
        foreach (var p in j.Remove)
            MoveAside(PathGuard.ResolveUnder(installDir, p), PathGuard.ResolveUnder(outgoing, p));
        RemoveEmptyFolders(installDir, j.Remove);

        if (j.Kind == SwapJournal.Update) TryDelete(UpdateStaging(installDir));
        else if (j.Kind == SwapJournal.Repair) { TryDelete(RepairStaging(installDir)); TryDelete(RepairOut(installDir)); }
        else { TryDelete(RollbackOut(installDir)); TryDelete(BackupDir(installDir)); }
        File.Delete(file);
    }

    void MoveAside(string current, string aside)
    {
        if (!File.Exists(current)) return;
        if (File.Exists(aside)) { File.Delete(current); return; }   // the original was already moved aside
        MoveFile(current, aside);
    }

    void MoveFile(string from, string to)
    {
        if (CrashAfterMoves is { } limit && m_Moves++ >= limit) throw new IOException("Simulated power cut.");
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        File.Move(from, to, overwrite: true);
    }

    static void RemoveEmptyFolders(string root, IEnumerable<string> removedFiles)
    {
        foreach (var rel in removedFiles)
        {
            var dir = Path.GetDirectoryName(PathGuard.ResolveUnder(root, rel));
            while (dir is not null && dir.Length > root.Length && Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
            {
                Directory.Delete(dir);
                dir = Path.GetDirectoryName(dir);
            }
        }
    }

    // ================================================================ shared pieces
    /// <summary>
    /// Downloads the packs that hold <paramref name="files"/> and unpacks just those files into <paramref name="outDir"/>.
    /// Resumable: finished packs are marked done, a half-downloaded pack continues with a Range request.
    /// </summary>
    async Task FetchAsync(InstallPackage package, IReadOnlyList<ManifestFile> files, string stage, string outDir,
                          IProgress<InstallProgress>? progress, CancellationToken ct)
    {
        var m = package.Manifest;
        var packsDir = Path.Combine(stage, "packs");
        var doneDir = Path.Combine(stage, "done");
        Directory.CreateDirectory(packsDir);
        Directory.CreateDirectory(doneDir);
        Directory.CreateDirectory(outDir);
        var wanted = files.Select(f => f.Path).ToHashSet(StringComparer.Ordinal);
        var packNames = files.Select(f => f.Pack).ToHashSet(StringComparer.Ordinal);
        var packs = m.Packs.Where(p => packNames.Contains(p.Name)).ToList();
        var listed = m.Files.GroupBy(f => f.Pack).ToDictionary(g => g.Key, g => (IReadOnlyList<ManifestFile>)g.ToList());

        var meter = new TransferMeter(packs.Sum(p => p.Size));
        void Say(InstallStage s, string detail) =>
            progress?.Report(new InstallProgress(s, meter.Done, meter.Total, meter.BytesPerSecond, meter.Remaining, detail));
        Say(InstallStage.Preparing, "Preparing");

        for (int i = 0; i < packs.Count; i++)
        {
            var pack = packs[i];
            var marker = Path.Combine(doneDir, pack.Name + ".done");
            if (File.Exists(marker)) { meter.Skip(pack.Size); continue; }   // finished in an earlier session

            var packFile = Path.Combine(packsDir, pack.Name);
            var label = $"Downloading package {i + 1} of {packs.Count}";
            // A half-downloaded pack carries on from where it stopped; the downloader only reports the new bytes.
            var part = packFile + ".part";
            if (!File.Exists(packFile) && File.Exists(part)) meter.Skip(Math.Min(new FileInfo(part).Length, pack.Size));
            Say(InstallStage.Downloading, label);
            await m_Downloader.DownloadAsync(package.SourceFor(pack), packFile, pack.Size, pack.Sha256,
                n => { meter.Add(n); Say(InstallStage.Downloading, label); }, ct).ConfigureAwait(false);

            Say(InstallStage.Extracting, $"Unpacking package {i + 1} of {packs.Count}");
            var inPack = listed[pack.Name];
            foreach (var f in inPack.Where(f => wanted.Contains(f.Path)))   // half-unpacked files from an interrupted attempt
            {
                var t = PathGuard.ResolveUnder(outDir, f.Path);
                if (File.Exists(t)) File.Delete(t);
            }
            await Task.Run(() => Extract(packFile, inPack, wanted, outDir, ct), ct).ConfigureAwait(false);
            File.WriteAllText(marker, pack.Sha256);
            File.Delete(packFile);   // verified + unpacked: free the space
        }
    }

    static void Report(IProgress<InstallProgress>? progress, InstallStage stage, long total, string detail) =>
        progress?.Report(new InstallProgress(stage, total, total, 0, null, detail));

    static void CheckPlaced(string dir, IEnumerable<ManifestFile> files)
    {
        foreach (var f in files)
        {
            var path = PathGuard.ResolveUnder(dir, f.Path);
            if (!File.Exists(path) || new FileInfo(path).Length != f.Size) throw new IntegrityException($"{f.Path} is missing after unpacking.");
        }
    }

    static void WriteMetadata(string dir, InstallPackage package)
    {
        var m = package.Manifest;
        Directory.CreateDirectory(dir);
        void Write(string name, byte[] bytes)
        {
            // Temp file + rename, so a power cut never leaves a half-written record behind.
            var path = Path.Combine(dir, name);
            File.WriteAllBytes(path + ".tmp", bytes);
            File.Move(path + ".tmp", path, overwrite: true);
        }
        Write(ManifestFileName, package.ManifestBytes);
        Write(SignatureFileName, package.SignatureBytes);
        // The record goes last: it is what makes the folder count as launcher-managed.
        Write(InstallRecord.FileName, JsonSerializer.SerializeToUtf8Bytes(new InstallRecord(m.Version, package.Channel, DateTimeOffset.UtcNow, m.Executable)));
    }

    static void RemoveOtherVersions(string root, string keep)
    {
        if (!Directory.Exists(root)) return;
        foreach (var d in Directory.GetDirectories(root))
            if (!string.Equals(Path.GetFileName(d), keep, StringComparison.Ordinal)) TryDelete(d);
    }

    static void HideWorkDir(string installDir)
    {
        var d = new DirectoryInfo(WorkDir(installDir));
        d.Create();
        d.Attributes |= FileAttributes.Hidden;
    }

    /// <summary>
    /// Unpacks one pack. Every entry must be a file the manifest lists in this pack; only <paramref name="wanted"/> ones
    /// are written, each checked by size and SHA-256, and every wanted one must be present.
    /// </summary>
    internal static void Extract(string packFile, IReadOnlyList<ManifestFile> listed, IReadOnlySet<string> wanted, string outDir, CancellationToken ct)
    {
        var byPath = listed.ToDictionary(f => f.Path, StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        using var zip = ZipFile.OpenRead(packFile);
        foreach (var entry in zip.Entries)
        {
            ct.ThrowIfCancellationRequested();
            if (entry.FullName.EndsWith('/')) continue;   // folder entries carry no data
            if (!byPath.TryGetValue(entry.FullName, out var f))
                throw new IntegrityException($"Package {Path.GetFileName(packFile)} contains a file the manifest doesn't list: {entry.FullName}");
            if (!seen.Add(f.Path)) throw new IntegrityException($"{f.Path} appears twice in a package.");
            if (!wanted.Contains(f.Path)) continue;
            var target = PathGuard.ResolveUnder(outDir, f.Path);   // never outside the output folder
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var input = entry.Open();
            using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[1 << 20];
            long total = 0;
            int n;
            while ((n = input.Read(buffer)) > 0)
            {
                total += n;
                if (total > f.Size) throw new IntegrityException($"{f.Path} is larger than the manifest says.");
                hash.AppendData(buffer, 0, n);
                output.Write(buffer, 0, n);
            }
            if (total != f.Size) throw new IntegrityException($"{f.Path} is smaller than the manifest says.");
            if (Convert.ToHexStringLower(hash.GetHashAndReset()) != f.Sha256) throw new IntegrityException($"{f.Path} failed its checksum.");
        }
        var missing = listed.FirstOrDefault(f => wanted.Contains(f.Path) && !seen.Contains(f.Path));
        if (missing is not null) throw new IntegrityException($"{missing.Path} is missing from {Path.GetFileName(packFile)}.");
    }

    static void TryDelete(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
