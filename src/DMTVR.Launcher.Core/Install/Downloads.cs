using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;

namespace DMTVR.Launcher.Core.Install;

/// <summary>Where one file is fetched from. Private-repo assets use the API URL with a token.</summary>
public sealed record DownloadSource(Uri Url, string? Token, bool OctetStream);

/// <summary>A download or install check failed in a way that retrying the same bytes will not fix.</summary>
public sealed class IntegrityException(string message) : Exception(message);

/// <summary>
/// Downloads one file to disk: resumes a partial ".part" file with an HTTP Range request, retries network
/// failures, and only renames the file into place once its size and SHA-256 match what the signed manifest says.
/// </summary>
public sealed class FileDownloader
{
    readonly HttpClient m_Http;
    readonly Func<TimeSpan, CancellationToken, Task> m_Delay;
    public int MaxAttempts { get; init; } = 4;
    public TimeSpan StallTimeout { get; init; } = TimeSpan.FromSeconds(30);
    /// <summary>Speed limit in bytes per second (read on every chunk, so it can change mid-download); 0 or less = none.</summary>
    public Func<long>? MaxBytesPerSecond { get; init; }

    public FileDownloader(HttpClient http, Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        m_Http = http;
        m_Delay = delay ?? Task.Delay;
    }

    /// <param name="onBytes">Called with each chunk's byte count (positive), and with a negative count when bytes are discarded.</param>
    public async Task DownloadAsync(DownloadSource source, string destination, long expectedSize, string expectedSha256,
                                    Action<long> onBytes, CancellationToken ct)
    {
        if (source.Url.Scheme != Uri.UriSchemeHttps) throw new IntegrityException("Downloads must use HTTPS.");
        if (File.Exists(destination) && new FileInfo(destination).Length == expectedSize && await Sha256Async(destination, ct) == expectedSha256)
        {
            onBytes(expectedSize);   // already downloaded and verified earlier
            return;
        }

        var part = destination + ".part";
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destination))!);
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                await FetchAsync(source, part, expectedSize, onBytes, ct).ConfigureAwait(false);
                break;
            }
            catch (Exception e) when (attempt < MaxAttempts && !ct.IsCancellationRequested && e is HttpRequestException or IOException or TimeoutException)
            {
                await m_Delay(TimeSpan.FromSeconds(Math.Min(30, 2 * attempt * attempt)), ct).ConfigureAwait(false);
            }
        }

        var length = new FileInfo(part).Length;
        if (length != expectedSize)
        {
            File.Delete(part); onBytes(-length);
            throw new IntegrityException($"{Path.GetFileName(destination)} has the wrong size ({length} instead of {expectedSize} bytes).");
        }
        if (await Sha256Async(part, ct) != expectedSha256)
        {
            File.Delete(part); onBytes(-length);
            throw new IntegrityException($"{Path.GetFileName(destination)} failed its checksum: it was damaged or changed.");
        }
        File.Move(part, destination, overwrite: true);
    }

    async Task FetchAsync(DownloadSource source, string part, long expectedSize, Action<long> onBytes, CancellationToken ct)
    {
        long have = File.Exists(part) ? new FileInfo(part).Length : 0;
        if (have > expectedSize) { File.Delete(part); onBytes(-have); have = 0; }
        if (have == expectedSize && have > 0) return;

        using var req = new HttpRequestMessage(HttpMethod.Get, source.Url);
        if (source.OctetStream) req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/octet-stream"));
        if (source.Token is not null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", source.Token);
        if (have > 0) req.Headers.Range = new RangeHeaderValue(have, null);

        using var res = await m_Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (res.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
        {
            File.Delete(part); onBytes(-have);
            throw new IOException("The server refused to resume; starting this file again.");
        }
        if (res.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new IntegrityException($"The download was refused ({(int)res.StatusCode}). The release may have been removed, or sign-in expired.");
        res.EnsureSuccessStatusCode();

        FileMode mode;
        if (res.StatusCode == HttpStatusCode.PartialContent && res.Content.Headers.ContentRange?.From == have) mode = FileMode.Append;
        else { if (have > 0) onBytes(-have); mode = FileMode.Create; }   // server sent the whole file: start over

        await using var file = new FileStream(part, mode, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true);
        await using var body = await res.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var buffer = new byte[1 << 18];
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        long sinceClock = 0, limitSeen = 0;
        while (true)
        {
            stall.CancelAfter(StallTimeout);
            int n;
            try { n = await body.ReadAsync(buffer, stall.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new TimeoutException("The download stalled."); }
            if (n == 0) break;
            await file.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
            onBytes(n);
            // Speed limit: wait until the bytes so far fit the allowed rate.
            long limit = MaxBytesPerSecond?.Invoke() ?? 0;
            if (limit != limitSeen) { limitSeen = limit; clock.Restart(); sinceClock = 0; }
            sinceClock += n;
            if (limit > 0)
            {
                var due = TimeSpan.FromSeconds((double)sinceClock / limit) - clock.Elapsed;
                if (due > TimeSpan.Zero) await m_Delay(due, ct).ConfigureAwait(false);
            }
            if (file.Length > expectedSize) throw new IntegrityException("The server sent more data than expected.");
        }
    }

    public static async Task<string> Sha256Async(string path, CancellationToken ct)
    {
        await using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, useAsync: true);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(f, ct).ConfigureAwait(false));
    }
}

public enum InstallStage { Preparing, Downloading, Extracting, Verifying, Finishing, Done }

/// <summary>A snapshot for the UI: real bytes, real speed, real time left.</summary>
public sealed record InstallProgress(InstallStage Stage, long BytesDone, long BytesTotal, double BytesPerSecond, TimeSpan? Remaining, string Detail)
{
    public double Fraction => BytesTotal <= 0 ? 0 : Math.Clamp((double)BytesDone / BytesTotal, 0, 1);
}

/// <summary>Turns a stream of byte counts into speed (smoothed) and time-left estimates.</summary>
public sealed class TransferMeter
{
    readonly Func<DateTimeOffset> m_Now;
    DateTimeOffset m_WindowStart;
    long m_WindowBytes;
    public long Done { get; private set; }
    public long Total { get; }
    public double BytesPerSecond { get; private set; }

    public TransferMeter(long total, Func<DateTimeOffset>? now = null)
    {
        Total = total;
        m_Now = now ?? (() => DateTimeOffset.UtcNow);
        m_WindowStart = m_Now();
    }

    /// <summary>Counts bytes that were already on disk (resumed work) without touching the speed estimate.</summary>
    public void Skip(long bytes) => Done = Math.Clamp(Done + bytes, 0, Total);

    public void Add(long bytes)
    {
        Done = Math.Max(0, Done + bytes);
        if (bytes > 0) m_WindowBytes += bytes;
        var now = m_Now();
        var span = (now - m_WindowStart).TotalSeconds;
        if (span >= 1)
        {
            var sample = m_WindowBytes / span;
            BytesPerSecond = BytesPerSecond <= 0 ? sample : BytesPerSecond * 0.7 + sample * 0.3;
            m_WindowStart = now;
            m_WindowBytes = 0;
        }
    }

    public TimeSpan? Remaining => BytesPerSecond > 1 ? TimeSpan.FromSeconds(Math.Max(0, Total - Done) / BytesPerSecond) : null;
}
