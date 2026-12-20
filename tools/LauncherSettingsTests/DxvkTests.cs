#pragma warning disable CA1416   // Windows-only ACL calls in one scenario; this test only runs on Windows
using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;
using RynthCore.App;

namespace LauncherSettingsTests;

/// <summary>
/// The launcher's pinned, hash-verified DXVK toggle (src\RynthCore.App\DxvkPackageService.cs).
/// Offline: archives are tiny synthetic tar.gz files built here, "GitHub" is a fake HTTP handler,
/// nothing is downloaded and no game folder other than a temp one is touched.
/// </summary>
internal static partial class Program
{
    private const string PinUrl = "https://github.com/doitsujin/dxvk/releases/download/v3.1.1/dxvk-3.1.1.tar.gz";

    private static readonly byte[] FakeDll = MakeBytes(4096, 7);
    private static readonly byte[] UserDll = MakeBytes(3000, 99);

    private static byte[] MakeBytes(int n, int seed)
    {
        var b = new byte[n];
        new Random(seed).NextBytes(b);
        b[0] = (byte)'M'; b[1] = (byte)'Z';
        return b;
    }

    private static string Sha(byte[] b) => Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();

    /// <summary>A .tar.gz with the given entries (name, data, type).</summary>
    private static byte[] BuildTarGz(params (string Name, byte[] Data, TarEntryType Type)[] entries)
    {
        var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true))
        using (var tw = new TarWriter(gz, TarEntryFormat.Pax, leaveOpen: true))
        {
            foreach (var (name, data, type) in entries)
            {
                var te = new PaxTarEntry(type, name);
                if (type == TarEntryType.RegularFile)
                    te.DataStream = new MemoryStream(data);
                if (type == TarEntryType.SymbolicLink)
                    te.LinkName = "elsewhere.dll";
                tw.WriteEntry(te);
            }
        }
        return ms.ToArray();
    }

    private static (string, byte[], TarEntryType) F(string name, byte[]? data = null) =>
        (name, data ?? Array.Empty<byte>(), TarEntryType.RegularFile);

    /// <summary>What the real release looks like, in miniature.</summary>
    private static byte[] GoodArchive() => BuildTarGz(
        F("dxvk-3.1.1/README.md", new byte[] { 1, 2, 3 }),
        F("dxvk-3.1.1/x64/d3d9.dll", MakeBytes(500, 1)),
        F("dxvk-3.1.1/x32/d3d11.dll", MakeBytes(500, 2)),
        F("dxvk-3.1.1/x32/d3d9.dll", FakeDll),
        F("dxvk-3.1.1/x32/dxgi.dll", MakeBytes(500, 3)));

    private static DxvkPin PinFor(byte[] archive, string url = PinUrl) =>
        new("3.1.1", "dxvk-3.1.1.tar.gz", url, archive.Length, Sha(archive));

    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _reply;
        public List<string> Requests { get; } = new();
        public FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> reply) { _reply = reply; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (Requests) Requests.Add(request.RequestUri!.ToString());
            return Task.FromResult(_reply(request));
        }
    }

    private static HttpResponseMessage Ok(byte[] body) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };

    private static HttpResponseMessage Redirect(string to) =>
        new(HttpStatusCode.Found) { Headers = { Location = new Uri(to) } };

    private static string CacheDir => Path.Combine(_dir, "cache");
    private static string GameDir => Path.Combine(_dir, "game");
    private static string AcClient => Path.Combine(GameDir, "acclient.exe");

    private static DxvkFetchResult Fetch(DxvkPackageService svc) => svc.FetchAsync().GetAwaiter().GetResult();

    /// <summary>A fake game folder with an acclient.exe in it.</summary>
    private static void NewGameDir()
    {
        Directory.CreateDirectory(GameDir);
        File.WriteAllBytes(AcClient, new byte[] { 1, 2, 3 });
    }

    private static string[] Listing(string dir) =>
        Directory.GetFileSystemEntries(dir).Select(Path.GetFileName).OfType<string>().OrderBy(n => n, StringComparer.Ordinal).ToArray();

    private static bool SameBytes(string path, byte[] expected) => File.Exists(path) && File.ReadAllBytes(path).SequenceEqual(expected);

    /// <summary>A service whose cache already holds the good archive's d3d9.dll (fetched through the fake handler).</summary>
    private static DxvkPackageService CachedService(out FakeHandler handler)
    {
        byte[] archive = GoodArchive();
        handler = new FakeHandler(_ => Ok(archive));
        var svc = new DxvkPackageService(CacheDir, PinFor(archive), handler);
        DxvkFetchResult r = Fetch(svc);
        Check(r.Success, "setup: fetch of the good archive worked: " + r.Message);
        return svc;
    }

    private static string[] TempStageDirs() =>
        Directory.GetDirectories(Path.GetTempPath(), "rynthcore-dxvk-*").Select(p => p).ToArray();

    private static void RunDxvkScenarios(string root)
    {
        Scenario("dxvk: the pin and the defaults", root, () =>
        {
            DxvkPin p = DxvkPackageService.Pinned;
            Check(p.Version == "3.1.1" && p.ArchiveName == "dxvk-3.1.1.tar.gz", "pinned to DXVK 3.1.1");
            Check(p.Url == PinUrl, "pinned URL is the doitsujin/dxvk v3.1.1 release asset on github.com");
            Check(p.Size == 18041512, "pinned size 18041512");
            Check(p.Sha256 == "40565b4a724aadc4433fa4e010b4b23916d9b1f1baeee64e17186db94f54e608", "pinned SHA-256");
            Check(DxvkPackageService.MaxArchiveBytes == 40L * 1024 * 1024, "download cap is 40 MB");
            Check(!new AppSettings().EnableDxvk, "EnableDxvk is off by default");

            var s = new AppSettings { EnableDxvk = true };
            AppSettingsStore.Save(s);
            Check(AppSettingsStore.Load().EnableDxvk, "EnableDxvk round-trips through appsettings.json");
            File.WriteAllText(Main_, """{ "AcClientPath": "C:\\x\\acclient.exe" }""");
            Check(!AppSettingsStore.Load().EnableDxvk, "a settings file without the key loads as off");
        });

        Scenario("launch targets: Show all is remembered", root, () =>
        {
            Check(!new AppSettings().LaunchTargetsShowAll, "LaunchTargetsShowAll is off by default (the short box)");
            AppSettingsStore.Save(new AppSettings { LaunchTargetsShowAll = true });
            Check(AppSettingsStore.Load().LaunchTargetsShowAll, "LaunchTargetsShowAll round-trips through appsettings.json");
            File.WriteAllText(Main_, """{ "AcClientPath": "C:\\x\\acclient.exe" }""");
            Check(!AppSettingsStore.Load().LaunchTargetsShowAll, "a settings file without the key loads as the short box");
        });

        Scenario("dxvk fetch: a good archive is accepted", root, () =>
        {
            byte[] archive = GoodArchive();
            var handler = new FakeHandler(_ => Ok(archive));
            var svc = new DxvkPackageService(CacheDir, PinFor(archive), handler);
            var before = TempStageDirs();
            DxvkFetchResult r = Fetch(svc);
            Check(r.Success, "fetch succeeded: " + r.Message);
            Check(handler.Requests.SequenceEqual(new[] { PinUrl }), "exactly one request, to the pinned URL");
            Check(svc.IsCacheValid, "cache verifies");
            Check(SameBytes(svc.CachedDllPath, FakeDll), "cached d3d9.dll is the x32 one");
            Check(Listing(CacheDir).SequenceEqual(new[] { "d3d9.dll", "manifest.json" }), "cache holds only d3d9.dll + manifest.json: " + string.Join(",", Listing(CacheDir)));
            using JsonDocument m = JsonDocument.Parse(File.ReadAllText(svc.ManifestPath));
            Check(m.RootElement.GetProperty("DllSha256").GetString() == Sha(FakeDll), "manifest records the extracted DLL's SHA-256");
            Check(m.RootElement.GetProperty("ArchiveSha256").GetString() == Sha(archive), "manifest records the archive SHA-256");
            Check(TempStageDirs().Length == before.Length, "no staging folder left in %TEMP%");

            DxvkFetchResult again = Fetch(svc);
            Check(again.Success && handler.Requests.Count == 1, "a verified cache is not downloaded again");
        });

        Scenario("dxvk fetch: GitHub's own CDN redirect is followed, others are not", root, () =>
        {
            byte[] archive = GoodArchive();
            var cdn = new FakeHandler(r => r.RequestUri!.Host == "github.com"
                ? Redirect("https://release-assets.githubusercontent.com/x/dxvk-3.1.1.tar.gz?sig=1")
                : Ok(archive));
            var svc = new DxvkPackageService(Path.Combine(_dir, "c1"), PinFor(archive), cdn);
            Check(Fetch(svc).Success && cdn.Requests.Count == 2, "github.com -> release-assets.githubusercontent.com works");

            foreach (string evil in new[]
                     {
                         "https://evil.example.com/dxvk.tar.gz",
                         "https://githubusercontent.com.evil.example/dxvk.tar.gz",
                         "https://evilgithub.com/dxvk.tar.gz",
                         "http://objects.githubusercontent.com/dxvk.tar.gz",
                         "https://objects.githubusercontent.com:8443/dxvk.tar.gz",
                     })
            {
                var h = new FakeHandler(r => r.RequestUri!.Host == "github.com" ? Redirect(evil) : Ok(archive));
                var s2 = new DxvkPackageService(Path.Combine(_dir, "c2"), PinFor(archive), h);
                DxvkFetchResult r = Fetch(s2);
                Check(!r.Success && h.Requests.Count == 1, "redirect to " + evil + " is refused without a request: " + r.Message);
                Check(!Directory.Exists(Path.Combine(_dir, "c2")) || Listing(Path.Combine(_dir, "c2")).Length == 0, "nothing cached after " + evil);
            }

            var loop = new FakeHandler(_ => Redirect("https://github.com/again"));
            DxvkFetchResult lr = Fetch(new DxvkPackageService(Path.Combine(_dir, "c3"), PinFor(archive), loop));
            Check(!lr.Success && loop.Requests.Count <= 7, "a redirect loop gives up: " + lr.Message);

            foreach (string bad in new[] { "http://github.com/x.tar.gz", "https://evil.example.com/x.tar.gz", "https://objects.githubusercontent.com/x.tar.gz" })
            {
                var h = new FakeHandler(_ => Ok(archive));
                DxvkFetchResult pr = Fetch(new DxvkPackageService(Path.Combine(_dir, "c4"), PinFor(archive, bad), h));
                Check(!pr.Success && h.Requests.Count == 0, "pinned URL " + bad + " is refused before any request");
            }
        });

        Scenario("dxvk fetch: wrong SHA-256 rejected, nothing installed", root, () =>
        {
            byte[] real = GoodArchive();
            // A different but perfectly valid archive of the same length: only the hash can catch it.
            byte[] other = BuildTarGz(F("dxvk-3.1.1/x32/d3d9.dll", MakeBytes(4096, 55)));
            byte[] served = other.Length == real.Length ? other : PadToLength(other, real.Length);
            var pin = new DxvkPin("3.1.1", "dxvk-3.1.1.tar.gz", PinUrl, served.Length, Sha(real));
            var before = TempStageDirs();
            var svc = new DxvkPackageService(CacheDir, pin, new FakeHandler(_ => Ok(served)));
            DxvkFetchResult r = Fetch(svc);
            Check(!r.Success && r.Message.Contains("SHA-256 mismatch") && r.Message.Contains("Nothing was installed"), "rejected with a clear message: " + r.Message);
            Check(!Directory.Exists(CacheDir) || Listing(CacheDir).Length == 0, "cache is empty");
            Check(!svc.IsCacheValid, "cache not valid");
            Check(TempStageDirs().Length == before.Length, "partial download deleted");
        });

        Scenario("dxvk fetch: wrong size rejected", root, () =>
        {
            byte[] archive = GoodArchive();
            var pin = new DxvkPin("3.1.1", "dxvk-3.1.1.tar.gz", PinUrl, archive.Length + 1, Sha(archive));
            var svc = new DxvkPackageService(CacheDir, pin, new FakeHandler(_ => Ok(archive)));
            DxvkFetchResult r = Fetch(svc);
            Check(!r.Success && r.Message.Contains("bytes"), "size mismatch rejected: " + r.Message);
            Check(!svc.IsCacheValid && (!Directory.Exists(CacheDir) || Listing(CacheDir).Length == 0), "nothing cached");
        });

        Scenario("dxvk fetch: oversize rejected", root, () =>
        {
            byte[] archive = GoodArchive();

            // The server claims 50 MB: refused before the body is read.
            bool bodyRead = false;
            var claim = new FakeHandler(_ =>
            {
                var content = new StreamContent(new ThrowingStream(() => bodyRead = true));
                content.Headers.ContentLength = 50L * 1024 * 1024;
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
            });
            var svc = new DxvkPackageService(CacheDir, PinFor(archive), claim);
            DxvkFetchResult r = Fetch(svc);
            Check(!r.Success && r.Message.Contains("limit") && !bodyRead, "a 50 MB Content-Length is refused unread: " + r.Message);

            // No Content-Length (chunked) and more than 40 MB: cut off at the cap.
            var chunked = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new ZeroStream(41L * 1024 * 1024)) });
            var before = TempStageDirs();
            DxvkFetchResult r2 = Fetch(new DxvkPackageService(Path.Combine(_dir, "c2"), PinFor(archive), chunked));
            Check(!r2.Success && r2.Message.Contains("larger than"), "a 41 MB stream is cut off at the 40 MB cap: " + r2.Message);
            Check(TempStageDirs().Length == before.Length, "the partial file is deleted");

            // A smaller cap on the instance (what the 40 MB constant does in the launcher).
            var small = new DxvkPackageService(Path.Combine(_dir, "c3"), PinFor(archive), new FakeHandler(_ => Ok(archive)), maxArchiveBytes: archive.Length - 1);
            Check(!Fetch(small).Success, "an archive over the configured cap is rejected");

            Check(!Directory.Exists(CacheDir) && !Directory.Exists(Path.Combine(_dir, "c2")), "nothing was cached");
        });

        Scenario("dxvk fetch: path traversal entry rejects the archive", root, () =>
        {
            foreach (string name in new[]
                     {
                         "dxvk-3.1.1/../../evil.dll", "../evil.dll", "/abs/evil.dll", "dxvk-3.1.1\\..\\evil.dll",
                         "C:/evil.dll", "dxvk-3.1.1/x32/../x32/d3d9.dll", "dxvk-3.1.1/a:b",
                     })
            {
                byte[] archive = BuildTarGz(F("dxvk-3.1.1/x32/d3d9.dll", FakeDll), F(name, new byte[] { 9 }));
                var svc = new DxvkPackageService(CacheDir, PinFor(archive), new FakeHandler(_ => Ok(archive)));
                DxvkFetchResult r = Fetch(svc);
                Check(!r.Success && r.Message.Contains("REJECTED"), $"entry \"{name}\" rejected: {r.Message}");
                Check(!svc.IsCacheValid && (!Directory.Exists(CacheDir) || Listing(CacheDir).Length == 0), $"nothing cached for \"{name}\"");
            }
            Check(!File.Exists(Path.Combine(_dir, "evil.dll")) && !File.Exists(Path.Combine(Path.GetDirectoryName(_dir)!, "evil.dll")), "no file escaped");
            foreach (string ok in new[] { "dxvk-3.1.1/x32/d3d9.dll", "./dxvk-3.1.1/README.md", "dxvk-3.1.1/", "pax_global_header", "dxvk-3.1.1/a..b/c" })
                Check(Throws(() => DxvkPackageService.CheckEntryName(ok)) == "", $"normal name \"{ok}\" passes");
        });

        Scenario("dxvk fetch: a bad archive layout is rejected", root, () =>
        {
            string Try(byte[] archive)
            {
                var svc = new DxvkPackageService(CacheDir, PinFor(archive), new FakeHandler(_ => Ok(archive)));
                DxvkFetchResult r = Fetch(svc);
                Check(!r.Success && !svc.IsCacheValid && (!Directory.Exists(CacheDir) || Listing(CacheDir).Length == 0), "nothing cached: " + r.Message);
                return r.Message;
            }

            Check(Try(BuildTarGz(F("dxvk-3.1.1/x64/d3d9.dll", FakeDll), F("dxvk-3.1.1/x32/d3d11.dll", FakeDll))).Contains("does not contain x32/d3d9.dll"),
                "x32/d3d9.dll missing (only x64/d3d9.dll and x32/d3d11.dll)");
            Check(Try(BuildTarGz(F("dxvk-3.1.1/README.md", new byte[] { 1 }))).Contains("does not contain"), "no DLLs at all");
            Check(Try(BuildTarGz(("dxvk-3.1.1/x32/d3d9.dll", Array.Empty<byte>(), TarEntryType.SymbolicLink))).Contains("not a regular file"), "x32/d3d9.dll as a symlink");
            Check(Try(BuildTarGz(F("dxvk-3.1.1/x32/d3d9.dll", FakeDll), F("other/x32/d3d9.dll", FakeDll))).Contains("more than one"), "two x32/d3d9.dll");
            Check(Try(BuildTarGz(F("dxvk-3.1.1/x32/d3d9.dll", Array.Empty<byte>()))).Contains("empty"), "empty d3d9.dll");
            Check(Try(MakeBytes(2000, 5)).Contains("could not be read"), "not a gzip at all (but the right hash)");
            Check(Try(BuildTarGz(F("dxvk-3.1.1/x32/d3d9.dll", FakeDll))[..40]).Contains("could not be read"), "truncated archive");
        });

        Scenario("dxvk fetch: never silent, never at apply", root, () =>
        {
            NewGameDir();
            byte[] archive = GoodArchive();
            var handler = new FakeHandler(_ => Ok(archive));
            var svc = new DxvkPackageService(CacheDir, PinFor(archive), handler);
            var log = new List<string>();
            DxvkApplyStatus st = svc.ApplyToClient(AcClient, enable: true, log.Add);
            Check(st == DxvkApplyStatus.CacheInvalid, "enable with an empty cache applies nothing");
            Check(handler.Requests.Count == 0, "and downloads nothing");
            Check(log.Any(l => l.Contains("Fetch")), "tells the user to press Fetch: " + string.Join(" | ", log));
            Check(Listing(GameDir).SequenceEqual(new[] { "acclient.exe" }), "game folder untouched");
            Check(svc.ApplyToClient(AcClient, enable: false) == DxvkApplyStatus.AlreadyOff && handler.Requests.Count == 0, "disable downloads nothing either");
        });

        Scenario("dxvk apply: places the DLL and the marker", root, () =>
        {
            DxvkPackageService svc = CachedService(out _);
            NewGameDir();
            var log = new List<string>();
            Check(svc.ApplyToClient(AcClient, true, log.Add) == DxvkApplyStatus.Installed, "installed: " + string.Join(" | ", log));
            string dll = Path.Combine(GameDir, "d3d9.dll");
            Check(SameBytes(dll, FakeDll), "d3d9.dll is the cached DLL");
            using JsonDocument m = JsonDocument.Parse(File.ReadAllText(Path.Combine(GameDir, DxvkPackageService.MarkerFileName)));
            Check(m.RootElement.GetProperty("DllSha256").GetString() == Sha(FakeDll), "marker holds the hash of what was written");
            Check(Listing(GameDir).SequenceEqual(new[] { "acclient.exe", "d3d9.dll", DxvkPackageService.MarkerFileName }),
                "nothing else was written (no dxvk.conf, no temp files): " + string.Join(",", Listing(GameDir)));
            Check(svc.ApplyToClient(AcClient, true) == DxvkApplyStatus.AlreadyCurrent, "second enable is a no-op");
            Check(svc.ApplyToClient(Path.Combine(_dir, "nope", "acclient.exe"), true) == DxvkApplyStatus.Skipped, "missing client path is skipped");
        });

        Scenario("dxvk apply: remove deletes only our copy", root, () =>
        {
            DxvkPackageService svc = CachedService(out _);
            NewGameDir();
            svc.ApplyToClient(AcClient, true);
            File.SetAttributes(Path.Combine(GameDir, "d3d9.dll"), FileAttributes.ReadOnly);
            Check(svc.ApplyToClient(AcClient, false) == DxvkApplyStatus.Removed, "our (even read-only) copy is removed");
            Check(Listing(GameDir).SequenceEqual(new[] { "acclient.exe" }), "dll and marker gone: " + string.Join(",", Listing(GameDir)));
            Check(svc.ApplyToClient(AcClient, false) == DxvkApplyStatus.AlreadyOff, "disable again: already off");

            // A d3d9.dll Rynth never placed is not ours, even if it looks like DXVK.
            byte[] lookalike = System.Text.Encoding.ASCII.GetBytes("MZ DXVK d3d9 lookalike");
            File.WriteAllBytes(Path.Combine(GameDir, "d3d9.dll"), lookalike);
            Check(svc.ApplyToClient(AcClient, false) == DxvkApplyStatus.AlreadyOff && SameBytes(Path.Combine(GameDir, "d3d9.dll"), lookalike),
                "no marker: a foreign d3d9.dll is never deleted");

            // A marker whose hash no longer matches the file: the file was swapped, leave it.
            File.WriteAllText(Path.Combine(GameDir, DxvkPackageService.MarkerFileName), """{"Version":"3.1.1","DllSha256":"00ff"}""");
            Check(svc.ApplyToClient(AcClient, false) == DxvkApplyStatus.Refused && SameBytes(Path.Combine(GameDir, "d3d9.dll"), lookalike),
                "stale marker + different file: left untouched");
            Check(!File.Exists(Path.Combine(GameDir, DxvkPackageService.MarkerFileName)), "the stale marker is dropped");

            // The marker alone (file already gone) is just cleaned up.
            File.Delete(Path.Combine(GameDir, "d3d9.dll"));
            File.WriteAllText(Path.Combine(GameDir, DxvkPackageService.MarkerFileName), """{"Version":"3.1.1","DllSha256":"00ff"}""");
            Check(svc.ApplyToClient(AcClient, false) == DxvkApplyStatus.Removed && Listing(GameDir).SequenceEqual(new[] { "acclient.exe" }), "orphan marker cleaned up");
        });

        Scenario("dxvk apply: a d3d9.dll the user had is parked and restored", root, () =>
        {
            DxvkPackageService svc = CachedService(out _);
            NewGameDir();
            string dll = Path.Combine(GameDir, "d3d9.dll");
            string parked = dll + DxvkPackageService.PreexistingSuffix;
            File.WriteAllBytes(dll, UserDll);
            File.SetAttributes(dll, FileAttributes.ReadOnly);

            var log = new List<string>();
            Check(svc.ApplyToClient(AcClient, true, log.Add) == DxvkApplyStatus.Installed, "installed over a read-only user DLL: " + string.Join(" | ", log));
            Check(SameBytes(parked, UserDll), "the user's DLL is parked as d3d9.dll.rynthcore-preexisting, byte for byte");
            Check(SameBytes(dll, FakeDll), "ours is in place");
            Check(svc.ApplyToClient(AcClient, true) == DxvkApplyStatus.AlreadyCurrent && SameBytes(parked, UserDll), "re-enable keeps the park");

            Check(svc.ApplyToClient(AcClient, false) == DxvkApplyStatus.Removed, "disable");
            Check(SameBytes(dll, UserDll) && !File.Exists(parked), "the user's DLL is back");
            Check(Listing(GameDir).SequenceEqual(new[] { "acclient.exe", "d3d9.dll" }), "marker gone: " + string.Join(",", Listing(GameDir)));

            // Park slot already occupied by something else and a foreign d3d9.dll in the way: refuse, change nothing.
            File.SetAttributes(dll, FileAttributes.Normal);
            File.WriteAllBytes(parked, MakeBytes(100, 3));
            Check(svc.ApplyToClient(AcClient, true) == DxvkApplyStatus.Refused, "park slot taken: refused");
            Check(SameBytes(dll, UserDll) && SameBytes(parked, MakeBytes(100, 3)) && !File.Exists(Path.Combine(GameDir, DxvkPackageService.MarkerFileName)),
                "both files and no marker left as they were");

            // Ours is in place, then the user swaps in their own DLL: disable must not touch it.
            File.Delete(parked);
            svc.ApplyToClient(AcClient, true);
            File.WriteAllBytes(dll, MakeBytes(777, 8));
            Check(svc.ApplyToClient(AcClient, false) == DxvkApplyStatus.Refused && SameBytes(dll, MakeBytes(777, 8)) && SameBytes(parked, UserDll),
                "a DLL swapped in after ours is left alone, the parked original stays parked");
        });

        Scenario("dxvk apply: a tampered cache copy is refused", root, () =>
        {
            DxvkPackageService svc = CachedService(out _);
            NewGameDir();
            byte[] tampered = (byte[])FakeDll.Clone();
            tampered[100] ^= 0xFF;
            File.WriteAllBytes(svc.CachedDllPath, tampered);
            Check(!svc.IsCacheValid, "same-size modified cache copy fails verification");
            var log = new List<string>();
            Check(svc.ApplyToClient(AcClient, true, log.Add) == DxvkApplyStatus.CacheInvalid, "enable refused");
            Check(Listing(GameDir).SequenceEqual(new[] { "acclient.exe" }), "nothing copied into the game folder");
            Check(log.Any(l => l.Contains("SHA-256")), "says why: " + string.Join(" | ", log));
            Check(svc.DescribeCache().State == DxvkCacheState.Invalid, "the launcher status shows the cache as not usable");

            File.WriteAllBytes(svc.CachedDllPath, tampered.Concat(new byte[] { 1 }).ToArray());
            Check(!svc.IsCacheValid, "a different-size copy fails too");
            File.Delete(svc.CachedDllPath);
            Check(svc.ApplyToClient(AcClient, true) == DxvkApplyStatus.CacheInvalid, "a missing cache copy is refused");

            // Manifest says another version / is gone: refused.
            DxvkPackageService svc2 = CachedService(out _);
            File.Delete(svc2.ManifestPath);
            Check(svc2.ApplyToClient(AcClient, true) == DxvkApplyStatus.CacheInvalid && svc2.DescribeCache().State == DxvkCacheState.Invalid, "no manifest: refused");
            File.WriteAllText(svc2.ManifestPath, JsonSerializer.Serialize(new { Version = "1.0.0", DllSha256 = Sha(FakeDll), DllSize = FakeDll.Length }));
            Check(!svc2.IsCacheValid, "a manifest from another DXVK version is not accepted");

            // A tampered cache never removes or replaces a copy that is already placed.
            DxvkPackageService good = CachedServiceFresh(out _);
            string dll = Path.Combine(GameDir, "d3d9.dll");
            Check(good.ApplyToClient(AcClient, true) == DxvkApplyStatus.Installed, "re-install from a fresh good cache");
            File.WriteAllBytes(good.CachedDllPath, tampered);
            Check(good.ApplyToClient(AcClient, true) == DxvkApplyStatus.CacheInvalid && SameBytes(dll, FakeDll), "placed copy untouched while the cache is bad");
        });

        Scenario("dxvk apply: locked, read-only and unwritable", root, () =>
        {
            DxvkPackageService svc = CachedService(out _);
            NewGameDir();
            string dll = Path.Combine(GameDir, "d3d9.dll");
            string marker = Path.Combine(GameDir, DxvkPackageService.MarkerFileName);

            // A running client holds the DLL: disable skips with a message and loses nothing.
            svc.ApplyToClient(AcClient, true);
            var log = new List<string>();
            using (new FileStream(dll, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Check(svc.ApplyToClient(AcClient, false, log.Add) == DxvkApplyStatus.Blocked, "disable while the DLL is mapped: Blocked, no crash");
                Check(SameBytes(dll, FakeDll) && File.Exists(marker), "DLL and marker still there");
                Check(log.Any(l => l.Contains("in use")), "message names the cause: " + string.Join(" | ", log));
            }
            Check(svc.ApplyToClient(AcClient, false) == DxvkApplyStatus.Removed, "next launch (unlocked) removes it");

            // A foreign DLL that is locked exclusively: enable does not park, replace or leave a marker.
            File.WriteAllBytes(dll, UserDll);
            using (new FileStream(dll, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Check(svc.ApplyToClient(AcClient, true) == DxvkApplyStatus.Blocked, "enable over a locked foreign DLL: Blocked");
            }
            Check(SameBytes(dll, UserDll) && Listing(GameDir).SequenceEqual(new[] { "acclient.exe", "d3d9.dll" }),
                "foreign DLL intact, no marker/park/temp left: " + string.Join(",", Listing(GameDir)));
            File.Delete(dll);

            // Updating our own copy while it is held open: rolled back cleanly.
            svc.ApplyToClient(AcClient, true);
            File.WriteAllText(marker, """{"Version":"3.1.0","DllSha256":"%OLD%"}""".Replace("%OLD%", Sha(FakeDll)));   // pretend an older marker
            using (new FileStream(dll, FileMode.Open, FileAccess.Read, FileShare.Read))
                Check(svc.ApplyToClient(AcClient, true) is DxvkApplyStatus.AlreadyCurrent or DxvkApplyStatus.Blocked, "enable while our DLL is held does not crash");
            File.Delete(marker); File.Delete(dll);

            // Game folder that cannot be written to.
            try
            {
                var dirInfo = new DirectoryInfo(GameDir);
                SecurityIdentifier me = WindowsIdentity.GetCurrent().User!;
                var deny = new FileSystemAccessRule(me, FileSystemRights.CreateFiles | FileSystemRights.AppendData | FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles,
                    InheritanceFlags.None, PropagationFlags.None, AccessControlType.Deny);
                DirectorySecurity sec = dirInfo.GetAccessControl();
                sec.AddAccessRule(deny);
                dirInfo.SetAccessControl(sec);
                try
                {
                    var l2 = new List<string>();
                    DxvkApplyStatus st = svc.ApplyToClient(AcClient, true, l2.Add);
                    Check(st == DxvkApplyStatus.Blocked, "unwritable folder: Blocked, no crash (" + st + ")");
                    Check(l2.Any(l => l.Contains("not writable")), "says the folder is not writable: " + string.Join(" | ", l2));
                }
                finally
                {
                    sec = dirInfo.GetAccessControl();
                    sec.RemoveAccessRule(deny);
                    dirInfo.SetAccessControl(sec);
                }
                Check(Listing(GameDir).SequenceEqual(new[] { "acclient.exe" }), "nothing written to the unwritable folder: " + string.Join(",", Listing(GameDir)));
            }
            catch (Exception ex) when (ex is PlatformNotSupportedException or UnauthorizedAccessException or InvalidOperationException)
            {
                Console.WriteLine("   (skipped the unwritable-folder check: " + ex.GetType().Name + ")");
            }
        });

        Scenario("dxvk apply: concurrent launches in one process", root, () =>
        {
            DxvkPackageService svc = CachedService(out _);
            NewGameDir();
            string dll = Path.Combine(GameDir, "d3d9.dll");
            File.WriteAllBytes(dll, UserDll);

            const int N = 16;
            var results = new DxvkApplyStatus[N];
            var errors = new List<string>();
            using var barrier = new Barrier(N);
            var threads = Enumerable.Range(0, N).Select(i => new Thread(() =>
            {
                try { barrier.SignalAndWait(); results[i] = svc.ApplyToClient(AcClient, true); }
                catch (Exception ex) { lock (errors) errors.Add(ex.Message); }
            })).ToList();
            threads.ForEach(t => t.Start());
            threads.ForEach(t => t.Join());

            Check(errors.Count == 0, "no thread threw: " + string.Join("; ", errors));
            Check(results.Count(r => r == DxvkApplyStatus.Installed) == 1 && results.Count(r => r == DxvkApplyStatus.AlreadyCurrent) == N - 1,
                "exactly one launch installed, the rest saw it done: " + string.Join(",", results));
            Check(SameBytes(dll, FakeDll) && SameBytes(dll + DxvkPackageService.PreexistingSuffix, UserDll), "ours in place, the user's DLL parked once, intact");
            Check(Listing(GameDir).Length == 4, "no stray files: " + string.Join(",", Listing(GameDir)));

            // Enables and disables fighting over the same folder end in a whole state, never a half one.
            var mixed = new DxvkApplyStatus[N];
            using var barrier2 = new Barrier(N);
            var threads2 = Enumerable.Range(0, N).Select(i => new Thread(() =>
            {
                try { barrier2.SignalAndWait(); mixed[i] = svc.ApplyToClient(AcClient, i % 2 == 0); }
                catch (Exception ex) { lock (errors) errors.Add(ex.Message); }
            })).ToList();
            threads2.ForEach(t => t.Start());
            threads2.ForEach(t => t.Join());
            Check(errors.Count == 0 && mixed.All(r => r is not (DxvkApplyStatus.Failed or DxvkApplyStatus.Blocked or DxvkApplyStatus.Skipped)), "no failures: " + string.Join(",", mixed));
            bool on = SameBytes(dll, FakeDll) && SameBytes(dll + DxvkPackageService.PreexistingSuffix, UserDll) && File.Exists(Path.Combine(GameDir, DxvkPackageService.MarkerFileName));
            bool off = SameBytes(dll, UserDll) && !File.Exists(dll + DxvkPackageService.PreexistingSuffix) && !File.Exists(Path.Combine(GameDir, DxvkPackageService.MarkerFileName));
            Check(on ^ off, "final state is either fully on or fully off: " + string.Join(",", Listing(GameDir)));
        });

        Scenario("dxvk apply: concurrent launches across processes", root, () =>
        {
            DxvkPackageService svc = CachedService(out _);
            NewGameDir();
            string dll = Path.Combine(GameDir, "d3d9.dll");
            File.WriteAllBytes(dll, UserDll);
            string? exe = Environment.ProcessPath;
            string? dllPath = System.Reflection.Assembly.GetEntryAssembly()?.Location;
            if (exe == null || dllPath == null)
            {
                Console.WriteLine("   (skipped: cannot find this program to start copies of it)");
                return;
            }
            bool viaDotnet = Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase);

            const int N = 6;
            Process Start(string mode)
            {
                var psi = new ProcessStartInfo(exe)
                {
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
                if (viaDotnet) psi.ArgumentList.Add(dllPath);
                foreach (string a in new[] { "--dxvk-child", CacheDir, AcClient, mode }) psi.ArgumentList.Add(a);
                return Process.Start(psi)!;
            }

            var procs = Enumerable.Range(0, N).Select(_ => Start("enable")).ToList();
            var outputs = procs.Select(p => { string o = p.StandardOutput.ReadToEnd().Trim(); p.WaitForExit(); return (p.ExitCode, o); }).ToList();
            Check(outputs.All(o => o.ExitCode == 0), "every process exited cleanly: " + string.Join(",", outputs.Select(o => o.o)));
            Check(outputs.Count(o => o.o == "Installed") == 1 && outputs.Count(o => o.o == "AlreadyCurrent") == N - 1,
                "exactly one process installed: " + string.Join(",", outputs.Select(o => o.o)));
            Check(SameBytes(dll, FakeDll) && SameBytes(dll + DxvkPackageService.PreexistingSuffix, UserDll), "ours in place, the user's DLL parked once");

            var procs2 = Enumerable.Range(0, N).Select(_ => Start("disable")).ToList();
            var outputs2 = procs2.Select(p => { string o = p.StandardOutput.ReadToEnd().Trim(); p.WaitForExit(); return (p.ExitCode, o); }).ToList();
            Check(outputs2.All(o => o.ExitCode == 0) && outputs2.Count(o => o.o == "Removed") == 1, "exactly one process removed: " + string.Join(",", outputs2.Select(o => o.o)));
            Check(SameBytes(dll, UserDll) && Listing(GameDir).SequenceEqual(new[] { "acclient.exe", "d3d9.dll" }), "the user's DLL is back, nothing else left");
        });
    }

    /// <summary>The child half of the cross-process test: apply once and print the status.</summary>
    private static int DxvkChild(string cacheDir, string acClient, string mode)
    {
        var svc = new DxvkPackageService(cacheDir, new DxvkPin("3.1.1", "dxvk-3.1.1.tar.gz", PinUrl, 0, ""));
        Console.WriteLine(svc.ApplyToClient(acClient, mode == "enable"));
        return 0;
    }

    /// <summary>A fresh cache (the previous one was damaged on purpose).</summary>
    private static DxvkPackageService CachedServiceFresh(out FakeHandler handler)
    {
        if (Directory.Exists(CacheDir)) Directory.Delete(CacheDir, recursive: true);
        return CachedService(out handler);
    }

    private static byte[] PadToLength(byte[] data, int length)
    {
        // A gzip stream tolerates trailing garbage, so pad (or the archive is longer than wanted: rebuild bigger).
        if (data.Length > length)
            return BuildTarGz(F("dxvk-3.1.1/x32/d3d9.dll", MakeBytes(4096, 55)))[..Math.Min(length, data.Length)];
        var padded = new byte[length];
        Array.Copy(data, padded, data.Length);
        return padded;
    }

    /// <summary>Throws if the body is ever read.</summary>
    private sealed class ThrowingStream : Stream
    {
        private readonly Action _touched;
        public ThrowingStream(Action touched) { _touched = touched; }
        public override int Read(byte[] buffer, int offset, int count) { _touched(); throw new IOException("body must not be read"); }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>A non-seekable stream of <c>length</c> zero bytes (no Content-Length, like a chunked response).</summary>
    private sealed class ZeroStream : Stream
    {
        private long _left;
        public ZeroStream(long length) { _left = length; }
        public override int Read(byte[] buffer, int offset, int count)
        {
            int n = (int)Math.Min(count, _left);
            Array.Clear(buffer, offset, n);
            _left -= n;
            return n;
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
    }
}
