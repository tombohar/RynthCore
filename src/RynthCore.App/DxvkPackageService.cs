//  RynthCore.App - DxvkPackageService.cs
//
//  Opt-in DXVK (Vulkan D3D9) for the AC client, PINNED and hash-verified.
//  Based on Silentkelpie's launcher DXVK toggle (RynthCore PR #6); reworked so that:
//
//   * Only ONE DXVK build can ever be installed: the constant <see cref="Pinned"/> (version, URL,
//     size and SHA-256 of the release archive). There is no "latest" lookup.
//   * Nothing is downloaded unless the user asks (Fetch button, or ticking Enable with no cached
//     copy). Never at launch, never at install time.
//   * The archive's size and SHA-256 are checked BEFORE anything is extracted. Only
//     x32/d3d9.dll is extracted (by name, to a fixed path - entry names never become file paths);
//     any archive entry with a traversal-style name rejects the whole archive.
//   * The extracted DLL's own SHA-256 goes into a manifest next to the cache and is re-checked
//     before every apply, so a tampered cache copy is never copied into a game folder.
//   * The launcher removes only a d3d9.dll it placed itself (marker file holding the hash it
//     wrote); a d3d9.dll the user had is parked (".rynthcore-preexisting") and restored.
//   * The apply is serialised per game folder (in-process lock + named mutex), tolerates locked /
//     read-only files and a non-writable folder, and never throws.
//
//  Cache: <RynthCore>\Runtime\dxvk\ (d3d9.dll + manifest.json). Nothing here is bundled with the
//  installer. See docs/DXVK_TEXTURE_SMOKE.md.
using System;
using System.Collections.Concurrent;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace RynthCore.App;

/// <summary>The one DXVK release the launcher is allowed to install.</summary>
internal sealed record DxvkPin(string Version, string ArchiveName, string Url, long Size, string Sha256);

internal enum DxvkApplyStatus
{
    /// <summary>Nothing to do (no client path, or another launch held the folder too long).</summary>
    Skipped,
    /// <summary>Enable: the game folder already holds our copy of the cached DLL.</summary>
    AlreadyCurrent,
    /// <summary>Enable: our DLL was placed (a foreign d3d9.dll, if any, was parked).</summary>
    Installed,
    /// <summary>Disable: our DLL was removed (the parked original, if any, is back).</summary>
    Removed,
    /// <summary>Disable: nothing of ours is in the game folder.</summary>
    AlreadyOff,
    /// <summary>Enable: the cached DLL is missing or failed verification, so nothing was applied.</summary>
    CacheInvalid,
    /// <summary>A file was locked / read-only, or the folder is not writable. Nothing was lost.</summary>
    Blocked,
    /// <summary>A d3d9.dll that is not ours is in the way and cannot be parked safely; left alone.</summary>
    Refused,
    /// <summary>Unexpected error (logged).</summary>
    Failed,
}

internal sealed record DxvkFetchResult(bool Success, string Message);

internal enum DxvkCacheState { Missing, Valid, Invalid }

/// <summary>Thrown for an archive or download the policy rejects (clear, user-facing message).</summary>
internal sealed class DxvkRejectedException : Exception
{
    public DxvkRejectedException(string message) : base(message) { }
}

internal sealed class DxvkPackageService
{
    public const string DllFileName = "d3d9.dll";
    /// <summary>Written beside acclient.exe: JSON with the SHA-256 of the d3d9.dll we placed.</summary>
    public const string MarkerFileName = "d3d9.dll.rynthcore-dxvk.json";
    /// <summary>A d3d9.dll the user already had is renamed to d3d9.dll + this while ours is in use.</summary>
    public const string PreexistingSuffix = ".rynthcore-preexisting";
    public const string ManifestFileName = "manifest.json";

    /// <summary>Anything bigger than this is rejected, whatever the server claims.</summary>
    public const long MaxArchiveBytes = 40L * 1024 * 1024;
    /// <summary>A gzip bomb guard: the most the tar stream may expand to while we scan it.</summary>
    public const long MaxExpandedBytes = 512L * 1024 * 1024;
    public const long MaxDllBytes = 40L * 1024 * 1024;

    /// <summary>DXVK 3.1.1, the only version this launcher installs. Size / hash are from GitHub's release API.</summary>
    public static readonly DxvkPin Pinned = new(
        Version: "3.1.1",
        ArchiveName: "dxvk-3.1.1.tar.gz",
        Url: "https://github.com/doitsujin/dxvk/releases/download/v3.1.1/dxvk-3.1.1.tar.gz",
        Size: 18041512,
        Sha256: "40565b4a724aadc4433fa4e010b4b23916d9b1f1baeee64e17186db94f54e608");

    /// <summary>Hosts a download may touch: github.com and GitHub's own release-asset CDNs. HTTPS only.</summary>
    private static readonly string[] AllowedHosts =
    {
        "github.com",
        "objects.githubusercontent.com",
        "release-assets.githubusercontent.com",
        "github-releases.githubusercontent.com",
    };

    private const int MaxRedirects = 5;
    private static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan LockWait = TimeSpan.FromSeconds(15);

    private static DxvkPackageService? _default;

    /// <summary>The launcher's service: pinned release, cache under &lt;CoreDir&gt;\Runtime\dxvk.</summary>
    public static DxvkPackageService Default => _default ??= new DxvkPackageService(
        Path.Combine(RynthCore.Install.RynthInstallPaths.CoreDir, "Runtime", "dxvk"), Pinned);

    private static readonly ConcurrentDictionary<string, object> ProcessLocks = new(StringComparer.OrdinalIgnoreCase);
    private static readonly SemaphoreSlim FetchGate = new(1, 1);

    private readonly DxvkPin _pin;
    private readonly HttpClient _http;
    private readonly long _maxArchiveBytes;

    /// <param name="handler">Tests pass a fake handler; null = a real one that does NOT follow redirects by itself.</param>
    public DxvkPackageService(string cacheDirectory, DxvkPin pin, HttpMessageHandler? handler = null,
        long maxArchiveBytes = MaxArchiveBytes)
    {
        CacheDirectory = cacheDirectory;
        _pin = pin;
        _maxArchiveBytes = maxArchiveBytes;
        _http = new HttpClient(handler ?? new SocketsHttpHandler { AllowAutoRedirect = false }, disposeHandler: handler == null)
        {
            Timeout = DownloadTimeout,
        };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("RynthCore-Launcher-DxvkFetch/2.0");
    }

    public DxvkPin Pin => _pin;
    public string CacheDirectory { get; }
    public string CachedDllPath => Path.Combine(CacheDirectory, DllFileName);
    public string ManifestPath => Path.Combine(CacheDirectory, ManifestFileName);

    // ------------------------------------------------------------------ cache

    private sealed class CacheManifest
    {
        public string Version { get; set; } = "";
        public string ArchiveSha256 { get; set; } = "";
        public long ArchiveSize { get; set; }
        public string DllSha256 { get; set; } = "";
        public long DllSize { get; set; }
        public string FetchedUtc { get; set; } = "";
    }

    /// <summary>
    /// True when the cache holds the pinned version's d3d9.dll and the file still matches the hash
    /// recorded when it was fetched. <paramref name="reason"/> says why not.
    /// </summary>
    public bool TryGetVerifiedCache(out string dllPath, out string dllSha256, out string reason)
    {
        dllPath = CachedDllPath;
        dllSha256 = "";
        reason = "";
        try
        {
            if (!File.Exists(ManifestPath)) { reason = "no manifest"; return false; }
            CacheManifest? m = JsonSerializer.Deserialize<CacheManifest>(File.ReadAllText(ManifestPath));
            if (m == null || string.IsNullOrWhiteSpace(m.DllSha256)) { reason = "manifest unreadable"; return false; }
            if (!string.Equals(m.Version, _pin.Version, StringComparison.Ordinal))
            { reason = $"cache is DXVK {m.Version}, this launcher installs {_pin.Version}"; return false; }
            if (!File.Exists(dllPath)) { reason = "cached d3d9.dll is missing"; return false; }
            if (new FileInfo(dllPath).Length != m.DllSize) { reason = "cached d3d9.dll changed size"; return false; }
            string actual = Sha256OfFile(dllPath);
            if (!HashEquals(actual, m.DllSha256)) { reason = "cached d3d9.dll does not match its recorded SHA-256 (modified)"; return false; }
            dllSha256 = actual;
            return true;
        }
        catch (Exception ex)
        {
            reason = $"cache check failed ({ex.GetType().Name}: {ex.Message})";
            return false;
        }
    }

    public bool IsCacheValid => TryGetVerifiedCache(out _, out _, out _);

    /// <summary>One line for the launcher UI.</summary>
    public (DxvkCacheState State, string Text) DescribeCache()
    {
        if (TryGetVerifiedCache(out _, out _, out string reason))
            return (DxvkCacheState.Valid, $"DXVK {_pin.Version}: downloaded, hash verified");
        if (!File.Exists(ManifestPath) && !File.Exists(CachedDllPath))
            return (DxvkCacheState.Missing, $"DXVK {_pin.Version}: not downloaded");
        return (DxvkCacheState.Invalid, $"DXVK cache not usable ({reason}) - press Fetch");
    }

    // ------------------------------------------------------------------ apply / remove

    /// <summary>
    /// Enable: put the verified cached d3d9.dll beside acclient.exe. Disable: take our copy out (and
    /// restore the d3d9.dll the user had). Never touches a d3d9.dll it did not place without parking
    /// it first; never throws; safe to call from several launches at once.
    /// </summary>
    public DxvkApplyStatus ApplyToClient(string acClientPath, bool enable, Action<string>? log = null)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(acClientPath) || !File.Exists(acClientPath))
            {
                log?.Invoke("DXVK: skipped - AC client path missing.");
                return DxvkApplyStatus.Skipped;
            }

            string gameDir = Path.GetDirectoryName(Path.GetFullPath(acClientPath)) ?? "";
            if (gameDir.Length == 0 || !Directory.Exists(gameDir))
                return DxvkApplyStatus.Skipped;

            using FolderGate? gate = FolderGate.Enter("apply|" + gameDir, LockWait);
            if (gate == null)
            {
                log?.Invoke("DXVK: skipped - another launch is changing this game folder right now; the next launch will retry.");
                return DxvkApplyStatus.Skipped;
            }

            return enable ? Enable(gameDir, log) : Disable(gameDir, log);
        }
        catch (Exception ex)
        {
            log?.Invoke($"DXVK: unexpected error ({ex.GetType().Name}): {ex.Message}");
            return DxvkApplyStatus.Failed;
        }
    }

    private sealed class Marker
    {
        public string Version { get; set; } = "";
        public string DllSha256 { get; set; } = "";
        public string PlacedUtc { get; set; } = "";
    }

    private static Marker? ReadMarker(string markerPath)
    {
        try
        {
            if (!File.Exists(markerPath)) return null;
            Marker? m = JsonSerializer.Deserialize<Marker>(File.ReadAllText(markerPath));
            return m != null && !string.IsNullOrWhiteSpace(m.DllSha256) ? m : null;
        }
        catch { return null; }
    }

    private DxvkApplyStatus Enable(string gameDir, Action<string>? log)
    {
        string dllPath = Path.Combine(gameDir, DllFileName);
        string markerPath = Path.Combine(gameDir, MarkerFileName);
        string parkedPath = dllPath + PreexistingSuffix;

        if (!TryGetVerifiedCache(out string cacheDll, out string cacheHash, out string reason))
        {
            log?.Invoke($"DXVK: NOT applied - the cached DLL is not usable ({reason}). Press \"Fetch DXVK {_pin.Version}\" in the launcher.");
            return DxvkApplyStatus.CacheInvalid;
        }

        bool parkedNow = false;
        bool markerWasOurs = false;
        try
        {
            Marker? marker = ReadMarker(markerPath);
            bool exists = File.Exists(dllPath);
            bool ours = exists && marker != null && HashEquals(Sha256OfFile(dllPath), marker.DllSha256);
            markerWasOurs = ours;

            if (ours && HashEquals(marker!.DllSha256, cacheHash))
            {
                log?.Invoke($"DXVK: {_pin.Version} already in {gameDir}.");
                return DxvkApplyStatus.AlreadyCurrent;
            }

            if (exists && !ours)
            {
                // Somebody else's d3d9.dll (or a copy we cannot vouch for): park it, never overwrite it.
                if (File.Exists(parkedPath))
                {
                    log?.Invoke($"DXVK: NOT applied - {DllFileName} in {gameDir} is not Rynth's and {Path.GetFileName(parkedPath)} already exists. " +
                                "Resolve it by hand (keep the one you want as d3d9.dll); nothing was changed.");
                    return DxvkApplyStatus.Refused;
                }
                File.Move(dllPath, parkedPath);
                parkedNow = true;
                log?.Invoke($"DXVK: parked the existing {DllFileName} as {Path.GetFileName(parkedPath)} (restored when DXVK is turned off).");
            }

            // Marker first (it only counts while the DLL's hash matches it), then the DLL itself.
            WriteTextAtomic(markerPath, JsonSerializer.Serialize(new Marker
            {
                Version = _pin.Version,
                DllSha256 = cacheHash,
                PlacedUtc = DateTime.UtcNow.ToString("o"),
            }));
            CopyVerified(cacheDll, dllPath, cacheHash);

            log?.Invoke(ours
                ? $"DXVK: updated Rynth's copy to {_pin.Version} in {gameDir}."
                : $"DXVK: installed {_pin.Version} into {gameDir}.");
            return DxvkApplyStatus.Installed;
        }
        catch (Exception ex)
        {
            // Roll back what this call changed so the folder is never left worse than before.
            if (parkedNow && !File.Exists(dllPath))
                TryMove(parkedPath, dllPath);
            if (!markerWasOurs)
                TryDelete(markerPath);

            if (IsAccessProblem(ex))
            {
                log?.Invoke(BlockedMessage(gameDir, dllPath, "install"));
                return DxvkApplyStatus.Blocked;
            }
            log?.Invoke($"DXVK: failed to install into {gameDir} ({ex.GetType().Name}): {ex.Message}");
            return DxvkApplyStatus.Failed;
        }
    }

    private DxvkApplyStatus Disable(string gameDir, Action<string>? log)
    {
        string dllPath = Path.Combine(gameDir, DllFileName);
        string markerPath = Path.Combine(gameDir, MarkerFileName);
        string parkedPath = dllPath + PreexistingSuffix;

        try
        {
            Marker? marker = ReadMarker(markerPath);
            bool parked = File.Exists(parkedPath);
            if (marker == null && !parked)
            {
                log?.Invoke("DXVK: already off for this client folder.");
                return DxvkApplyStatus.AlreadyOff;
            }

            bool exists = File.Exists(dllPath);
            bool ours = exists && marker != null && HashEquals(Sha256OfFile(dllPath), marker.DllSha256);

            if (exists && !ours)
            {
                // A d3d9.dll that is not the one we placed: hands off. Forget a marker that no longer matches.
                if (marker != null) TryDelete(markerPath);
                log?.Invoke($"DXVK: the {DllFileName} in {gameDir} is not the copy Rynth placed - left untouched" +
                            (parked ? $" ({Path.GetFileName(parkedPath)} is still parked beside it)." : "."));
                return DxvkApplyStatus.Refused;
            }

            if (ours)
            {
                ClearReadOnly(dllPath);
                File.Delete(dllPath);
            }

            if (parked && !File.Exists(dllPath))
                File.Move(parkedPath, dllPath);
            TryDelete(markerPath);

            log?.Invoke(parked
                ? $"DXVK: removed; restored the original {DllFileName} in {gameDir}."
                : $"DXVK: removed from {gameDir} (the system d3d9 will load).");
            return DxvkApplyStatus.Removed;
        }
        catch (Exception ex)
        {
            if (IsAccessProblem(ex))
            {
                log?.Invoke(BlockedMessage(gameDir, dllPath, "remove"));
                return DxvkApplyStatus.Blocked;
            }
            log?.Invoke($"DXVK: failed to remove from {gameDir} ({ex.GetType().Name}): {ex.Message}");
            return DxvkApplyStatus.Failed;
        }
    }

    private static bool IsAccessProblem(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or System.Security.SecurityException;

    private static string BlockedMessage(string gameDir, string dllPath, string verb)
    {
        string why = FolderIsWritable(gameDir)
            ? $"{DllFileName} is in use by a running client or is locked/read-only"
            : "the game folder is not writable (try running the launcher as administrator, or move the AC install out of a protected folder)";
        return $"DXVK: could not {verb} {dllPath}: {why}. Nothing was lost; close the AC clients and launch again to retry.";
    }

    private static bool FolderIsWritable(string dir)
    {
        string probe = Path.Combine(dir, ".rynthcore-write-probe-" + Guid.NewGuid().ToString("N"));
        try
        {
            File.WriteAllBytes(probe, Array.Empty<byte>());
            File.Delete(probe);
            return true;
        }
        catch { return false; }
    }

    /// <summary>Copy to a temp name beside the target, check the copy's hash, then move it into place.</summary>
    private static void CopyVerified(string source, string target, string expectedHash)
    {
        string temp = target + ".rynthcore-tmp";
        try
        {
            File.Copy(source, temp, overwrite: true);
            if (!HashEquals(Sha256OfFile(temp), expectedHash))
                throw new InvalidDataException("cached d3d9.dll changed while it was being copied");
            if (File.Exists(target))
                ClearReadOnly(target);
            File.Move(temp, target, overwrite: true);
        }
        finally
        {
            TryDelete(temp);
        }
    }

    private static void WriteTextAtomic(string path, string text)
    {
        string temp = path + ".tmp";
        try
        {
            File.WriteAllText(temp, text, new UTF8Encoding(false));
            if (File.Exists(path)) ClearReadOnly(path);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            TryDelete(temp);
        }
    }

    // ------------------------------------------------------------------ fetch (pinned)

    /// <summary>
    /// Download the PINNED archive, check size and SHA-256, extract only x32/d3d9.dll, and put it in
    /// the cache with a manifest. Returns a result (never throws for a rejection or network failure).
    /// </summary>
    public async Task<DxvkFetchResult> FetchAsync(IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        await FetchGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        string stage = Path.Combine(Path.GetTempPath(), "rynthcore-dxvk-" + Guid.NewGuid().ToString("N"));
        try
        {
            if (TryGetVerifiedCache(out _, out _, out _))
            {
                string again = $"DXVK {_pin.Version} is already downloaded and verified - nothing to do.";
                progress?.Report(again);
                return new DxvkFetchResult(true, again);
            }

            Uri first = ValidateHop(new Uri(_pin.Url, UriKind.Absolute), firstHop: true);
            Directory.CreateDirectory(stage);
            string archive = Path.Combine(stage, "dxvk-archive.tar.gz");

            progress?.Report($"Downloading DXVK {_pin.Version} ({_pin.Size / (1024.0 * 1024.0):0.0} MB) from {first.Host}...");
            using (var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                cts.CancelAfter(DownloadTimeout);
                await DownloadAsync(first, archive, cts.Token).ConfigureAwait(false);
            }

            // Verify BEFORE extracting anything.
            progress?.Report("Verifying size and SHA-256...");
            long size = new FileInfo(archive).Length;
            if (size != _pin.Size)
                throw new DxvkRejectedException($"download is {size} bytes, expected {_pin.Size}");
            string archiveHash = Sha256OfFile(archive);
            if (!HashEquals(archiveHash, _pin.Sha256))
                throw new DxvkRejectedException($"SHA-256 mismatch (got {archiveHash}, expected {_pin.Sha256})");

            progress?.Report("Extracting x32/d3d9.dll...");
            string extracted = Path.Combine(stage, "d3d9.extracted");
            ExtractDll(archive, extracted);

            string dllHash = Sha256OfFile(extracted);
            long dllSize = new FileInfo(extracted).Length;
            InstallIntoCache(extracted, dllHash, dllSize, archiveHash, size);

            string done = $"DXVK {_pin.Version} downloaded, verified and cached in {CacheDirectory}.";
            progress?.Report(done);
            return new DxvkFetchResult(true, done);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (DxvkRejectedException ex)
        {
            string msg = $"DXVK download REJECTED: {ex.Message}. Nothing was installed.";
            progress?.Report(msg);
            return new DxvkFetchResult(false, msg);
        }
        catch (Exception ex)
        {
            string msg = $"DXVK fetch failed ({ex.GetType().Name}): {ex.Message}. Nothing was installed.";
            progress?.Report(msg);
            return new DxvkFetchResult(false, msg);
        }
        finally
        {
            try { if (Directory.Exists(stage)) Directory.Delete(stage, recursive: true); } catch { /* best effort */ }
            FetchGate.Release();
        }
    }

    private static Uri ValidateHop(Uri uri, bool firstHop)
    {
        if (!uri.IsAbsoluteUri || uri.Scheme != Uri.UriSchemeHttps)
            throw new DxvkRejectedException($"{uri} is not an https address");
        if (!string.IsNullOrEmpty(uri.UserInfo))
            throw new DxvkRejectedException("address carries credentials");
        if (!uri.IsDefaultPort)
            throw new DxvkRejectedException($"{uri.Host} uses a non-standard port");
        bool allowed = false;
        foreach (string host in AllowedHosts)
            if (string.Equals(uri.Host, host, StringComparison.OrdinalIgnoreCase)) { allowed = true; break; }
        if (!allowed)
            throw new DxvkRejectedException($"{uri.Host} is not a GitHub release host");
        if (firstHop && !string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase))
            throw new DxvkRejectedException("the pinned address must be on github.com");
        return uri;
    }

    private async Task DownloadAsync(Uri start, string destination, CancellationToken ct)
    {
        Uri uri = start;
        for (int hop = 0; hop <= MaxRedirects; hop++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            using HttpResponseMessage response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);

            if (response.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther
                or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)
            {
                Uri? location = response.Headers.Location;
                if (location == null)
                    throw new DxvkRejectedException("redirect without a location");
                uri = ValidateHop(location.IsAbsoluteUri ? location : new Uri(uri, location), firstHop: false);
                continue;
            }

            if (!response.IsSuccessStatusCode)
                throw new DxvkRejectedException($"server answered {(int)response.StatusCode} {response.ReasonPhrase}");

            long? claimed = response.Content.Headers.ContentLength;
            if (claimed is long c && c > _maxArchiveBytes)
                throw new DxvkRejectedException($"download claims {c} bytes (limit {_maxArchiveBytes})");

            await using Stream body = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            try
            {
                await using FileStream file = new(destination, FileMode.Create, FileAccess.Write, FileShare.None);
                byte[] buffer = new byte[81920];
                long total = 0;
                int n;
                while ((n = await body.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    total += n;
                    if (total > _maxArchiveBytes)
                        throw new DxvkRejectedException($"download is larger than the {_maxArchiveBytes} byte limit");
                    await file.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
                }
            }
            catch
            {
                TryDelete(destination);   // never leave a partial archive behind
                throw;
            }
            return;
        }
        throw new DxvkRejectedException("too many redirects");
    }

    // ------------------------------------------------------------------ archive

    /// <summary>
    /// Reads <c>[top/]x32/d3d9.dll</c> out of a .tar.gz into <paramref name="destination"/> (a path we
    /// chose - entry names never become paths). Every entry name is checked; one that could escape a
    /// directory rejects the archive. Throws <see cref="DxvkRejectedException"/>.
    /// </summary>
    internal static void ExtractDll(string archivePath, string destination)
    {
        bool found = false;
        try
        {
            using FileStream raw = File.OpenRead(archivePath);
            using var gzip = new GZipStream(raw, CompressionMode.Decompress);
            using var limited = new LimitedReadStream(gzip, MaxExpandedBytes);
            using var tar = new TarReader(limited);
            TarEntry? entry;
            while ((entry = tar.GetNextEntry(copyData: false)) != null)
            {
                string name = entry.Name ?? "";
                CheckEntryName(name);
                if (!IsTargetName(name))
                    continue;
                if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile))
                    throw new DxvkRejectedException($"archive entry {name} is not a regular file");
                if (found)
                    throw new DxvkRejectedException("archive has more than one x32/d3d9.dll");
                if (entry.DataStream == null || entry.Length <= 0)
                    throw new DxvkRejectedException("x32/d3d9.dll in the archive is empty");
                if (entry.Length > MaxDllBytes)
                    throw new DxvkRejectedException($"x32/d3d9.dll in the archive is {entry.Length} bytes (limit {MaxDllBytes})");

                using (FileStream output = new(destination, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    byte[] buffer = new byte[81920];
                    long total = 0;
                    int n;
                    while ((n = entry.DataStream.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        total += n;
                        if (total > MaxDllBytes)
                            throw new DxvkRejectedException("x32/d3d9.dll in the archive is too large");
                        output.Write(buffer, 0, n);
                    }
                }
                found = true;
            }
        }
        catch (DxvkRejectedException)
        {
            TryDelete(destination);
            throw;
        }
        catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException or FormatException or IOException)
        {
            TryDelete(destination);
            throw new DxvkRejectedException($"archive could not be read ({ex.Message})");
        }

        if (!found)
            throw new DxvkRejectedException("archive does not contain x32/d3d9.dll");
    }

    private static bool IsTargetName(string name)
    {
        string n = name.StartsWith("./", StringComparison.Ordinal) ? name[2..] : name;
        if (n == "x32/d3d9.dll") return true;
        int slash = n.IndexOf('/');
        return slash > 0 && n.AsSpan(slash + 1).SequenceEqual("x32/d3d9.dll");
    }

    /// <summary>Rejects names that could leave the folder they are extracted into (we never extract them, but a hostile archive is refused whole).</summary>
    internal static void CheckEntryName(string name)
    {
        if (name.Length == 0)
            throw new DxvkRejectedException("archive has an entry with an empty name");
        foreach (char ch in name)
            if (ch < ' ' || ch == '\\' || ch == ':' || ch == '|' || ch == '*' || ch == '?' || ch == '"' || ch == '<' || ch == '>')
                throw new DxvkRejectedException($"archive entry name {Printable(name)} has a forbidden character");
        if (name[0] == '/')
            throw new DxvkRejectedException($"archive entry {Printable(name)} is an absolute path");
        foreach (string segment in name.Split('/'))
            if (segment == "..")
                throw new DxvkRejectedException($"archive entry {Printable(name)} escapes its folder (path traversal)");
    }

    private static string Printable(string s) => s.Length > 80 ? s[..80] + "..." : s;

    private void InstallIntoCache(string extractedDll, string dllHash, long dllSize, string archiveHash, long archiveSize)
    {
        using FolderGate? gate = FolderGate.Enter("cache|" + CacheDirectory, LockWait);
        if (gate == null)
            throw new IOException("the DXVK cache is busy (another launcher is updating it)");

        Directory.CreateDirectory(CacheDirectory);
        TryDelete(ManifestPath);   // no manifest = cache invalid until the new copy is complete
        string partial = CachedDllPath + ".partial";
        try
        {
            File.Copy(extractedDll, partial, overwrite: true);
            File.Move(partial, CachedDllPath, overwrite: true);
        }
        finally
        {
            TryDelete(partial);
        }

        if (!HashEquals(Sha256OfFile(CachedDllPath), dllHash))
            throw new InvalidDataException("cached d3d9.dll does not match what was extracted");

        WriteTextAtomic(ManifestPath, JsonSerializer.Serialize(new CacheManifest
        {
            Version = _pin.Version,
            ArchiveSha256 = archiveHash,
            ArchiveSize = archiveSize,
            DllSha256 = dllHash,
            DllSize = dllSize,
            FetchedUtc = DateTime.UtcNow.ToString("o"),
        }));
    }

    // ------------------------------------------------------------------ helpers

    internal static string Sha256OfFile(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
    }

    private static bool HashEquals(string a, string b) =>
        string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

    private static void ClearReadOnly(string path)
    {
        try
        {
            FileAttributes attrs = File.GetAttributes(path);
            if ((attrs & FileAttributes.ReadOnly) != 0)
                File.SetAttributes(path, attrs & ~FileAttributes.ReadOnly);
        }
        catch { /* the delete / move that follows reports the real problem */ }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) { ClearReadOnly(path); File.Delete(path); } } catch { /* best effort */ }
    }

    private static void TryMove(string from, string to)
    {
        try { File.Move(from, to); } catch { /* best effort rollback */ }
    }

    /// <summary>A read stream that fails once more than <c>limit</c> bytes have come through it.</summary>
    private sealed class LimitedReadStream : Stream
    {
        private readonly Stream _inner;
        private readonly long _limit;
        private long _read;

        public LimitedReadStream(Stream inner, long limit) { _inner = inner; _limit = limit; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            int n = _inner.Read(buffer, offset, count);
            Count(n);
            return n;
        }

        public override int Read(Span<byte> buffer)
        {
            int n = _inner.Read(buffer);
            Count(n);
            return n;
        }

        private void Count(int n)
        {
            _read += n;
            if (_read > _limit)
                throw new DxvkRejectedException($"archive expands beyond {_limit} bytes");
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { if (disposing) _inner.Dispose(); base.Dispose(disposing); }
    }

    /// <summary>
    /// Serialises work on one folder: an in-process lock (threads of this launcher) plus a named
    /// mutex (other launcher processes). The mutex is best effort - if it cannot be created (e.g. a
    /// differently-elevated launcher owns it) the in-process lock still applies.
    /// </summary>
    private sealed class FolderGate : IDisposable
    {
        private readonly object _processLock;
        private Mutex? _mutex;
        private bool _ownsMutex;

        private FolderGate(object processLock) { _processLock = processLock; }

        public static FolderGate? Enter(string key, TimeSpan wait)
        {
            string normalized = key.TrimEnd('\\', '/').ToLowerInvariant();
            object processLock = ProcessLocks.GetOrAdd(normalized, _ => new object());
            if (!Monitor.TryEnter(processLock, wait))
                return null;

            var gate = new FolderGate(processLock);
            try
            {
                string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)))[..24];
                gate._mutex = new Mutex(false, @"Global\RynthCore.Dxvk." + hash);
                try { gate._ownsMutex = gate._mutex.WaitOne(wait); }
                catch (AbandonedMutexException) { gate._ownsMutex = true; }   // a launcher died holding it; we own it now
                if (!gate._ownsMutex)
                {
                    gate.Dispose();
                    return null;
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException)
            {
                gate._mutex?.Dispose();
                gate._mutex = null;   // in-process lock only
            }
            return gate;
        }

        public void Dispose()
        {
            if (_mutex != null)
            {
                try { if (_ownsMutex) _mutex.ReleaseMutex(); } catch { /* not owned */ }
                _mutex.Dispose();
                _mutex = null;
                _ownsMutex = false;
            }
            if (Monitor.IsEntered(_processLock))
                Monitor.Exit(_processLock);
        }
    }
}
