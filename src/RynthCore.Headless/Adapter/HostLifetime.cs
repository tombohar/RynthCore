// ============================================================================
//  RynthCore.Headless - Adapter/HostLifetime.cs
//  What lets a client start rynth-host without managing it (docs/MATTEKAR_PLAN.md):
//
//  - HostInstance: one host per Windows session. "rynth-host --ensure" exits at once
//    when one is already running, so a client can run it at every start and five
//    clients still share one host.
//  - IdleExit: the host stops by itself a while after its last client left (or after
//    starting with no client at all).
//  - HostPlugins: with no --plugin arguments the host runs the plugins installed beside
//    it (plugins\<Name>\RynthCore.Plugin.<Name>.dll): RynthNav and RynthAi for every
//    client, the rest for clients that ask.
//
//  Nothing here names a client or a game server.
// ============================================================================

namespace RynthCore.Headless.Adapter;

/// <summary>One rynth-host per Windows session, marked by a named mutex that lives as long as the host.</summary>
public static class HostInstance
{
    public const string MutexName = @"Local\RynthCore.RynthHost";
    /// <summary>Set by "--ensure" when a host is already running: that host starts its idle wait over.</summary>
    public const string WakeName = @"Local\RynthCore.RynthHost.Wake";
    /// <summary>Set by "--stop" (Setup, before it replaces or removes the host's files): the host stops as with Ctrl+C.</summary>
    public const string StopName = @"Local\RynthCore.RynthHost.Stop";

    public enum StopResult { NotRunning, Stopped, StillRunning }

    /// <summary>
    /// The mark for this host, or null when another host already holds it. Keep the mutex until the host stops:
    /// Windows removes the mark when its last handle closes, also when the host dies.
    /// </summary>
    public static Mutex? TryClaim(string name = MutexName)
    {
        var mark = new Mutex(initiallyOwned: false, name, out bool createdNew);
        if (createdNew) return mark;
        mark.Dispose();
        return null;
    }

    /// <summary>The running host's wake-up signal (it creates it); <see cref="WaitHandle.WaitOne(int)"/> with 0 polls it.</summary>
    public static EventWaitHandle WakeSignal(string name = WakeName) => Signal(EventResetMode.AutoReset, name);

    /// <summary>The running host's stop signal (it creates it).</summary>
    public static EventWaitHandle StopSignal(string name = StopName) => Signal(EventResetMode.ManualReset, name);

    /// <summary>
    /// .NET has named events on Windows only: making one stopped rynth-host at its start on Linux. There a host has signals
    /// nobody can set: "--ensure" still finds it (the mutex works), but doesn't wake it, and "--stop" can't stop it (Ctrl+C does).
    /// </summary>
    private static EventWaitHandle Signal(EventResetMode mode, string name) =>
        OperatingSystem.IsWindows() ? new(false, mode, name) : new(false, mode);

    /// <summary>
    /// Asks the running host to stop and waits up to <paramref name="timeoutMs"/> for it to let go of the session
    /// (its mutex gone). A host that holds the mutex but listens for no stop (an older build) is StillRunning.
    /// </summary>
    public static StopResult Stop(int timeoutMs = 10_000, string mutexName = MutexName, string stopName = StopName)
    {
        if (!Running(mutexName)) return StopResult.NotRunning;
        if (!OperatingSystem.IsWindows()) return StopResult.StillRunning;
        if (EventWaitHandle.TryOpenExisting(stopName, out EventWaitHandle? signal))
            using (signal) signal.Set();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < timeoutMs)
        {
            if (!Running(mutexName)) return StopResult.Stopped;
            Thread.Sleep(100);
        }
        return Running(mutexName) ? StopResult.StillRunning : StopResult.Stopped;
    }

    /// <summary>Whether a host holds the session's mark.</summary>
    public static bool Running(string mutexName = MutexName)
    {
        if (!Mutex.TryOpenExisting(mutexName, out Mutex? mark)) return false;
        mark.Dispose();
        return true;
    }

    /// <summary>Tells the running host a client is coming, so it doesn't stop for idleness meanwhile. False if none listens.</summary>
    public static bool Wake(string name = WakeName)
    {
        if (!OperatingSystem.IsWindows() || !EventWaitHandle.TryOpenExisting(name, out EventWaitHandle? signal)) return false;
        using (signal) return signal.Set();
    }
}

/// <summary>
/// When an idle host stops: <see cref="AfterLastMs"/> after the last client left, or
/// <see cref="WithNoneMs"/> after starting if no client ever came. 0 = never. Pure.
/// </summary>
public sealed class IdleExit
{
    public long AfterLastMs { get; }
    public long WithNoneMs { get; }
    private long _quietSince;
    private bool _hadClient;

    public IdleExit(long afterLastMs, long withNoneMs, long startMs)
    {
        AfterLastMs = Math.Max(0, afterLastMs);
        WithNoneMs = Math.Max(0, withNoneMs);
        _quietSince = startMs;
    }

    /// <summary>From minutes: the wait after the last client, and twice that with none at all.</summary>
    public static IdleExit Minutes(int minutes, long startMs) =>
        new(minutes * 60_000L, minutes * 120_000L, startMs);

    /// <summary>A client is on its way (--ensure woke the host): the wait starts over, as if one had just left.</summary>
    public void Poke(long nowMs)
    {
        _quietSince = nowMs;
        _hadClient = true;
    }

    /// <summary>Called on every pass with the clients connected now; true once the host should stop.</summary>
    public bool Due(long nowMs, int clients)
    {
        if (clients > 0)
        {
            _hadClient = true;
            _quietSince = nowMs;
            return false;
        }
        long limit = _hadClient ? AfterLastMs : WithNoneMs;
        return limit > 0 && nowMs - _quietSince >= limit;
    }
}

/// <summary>The plugins installed beside rynth-host, for a start with no --plugin arguments.</summary>
public static class HostPlugins
{
    /// <summary>The plugins every client gets, in load order; the others found are optional.</summary>
    public static readonly string[] EveryClient = { "RynthNav", "RynthAi" };

    public sealed record Found(string Folder, List<string> Plugins, List<string> Optional);

    /// <summary>
    /// The plugins folder beside the host (<paramref name="hostDir"/>\plugins, else the one beside its folder, as
    /// the test package has it) and what is in it, or null when there is none or it holds none of
    /// <see cref="EveryClient"/>.
    /// </summary>
    public static Found? Beside(string hostDir)
    {
        string full = Path.GetFullPath(hostDir);
        string? parent = Path.GetDirectoryName(full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        foreach (string? root in new[] { full, parent })
        {
            if (root == null) continue;
            string folder = Path.Combine(root, "plugins");
            if (!Directory.Exists(folder)) continue;

            var everyone = new List<string>();
            var optional = new List<string>();
            foreach (string name in EveryClient)
                if (Dll(folder, name) is { } path) everyone.Add(path);
            foreach (string dir in Directory.EnumerateDirectories(folder).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
            {
                string name = Path.GetFileName(dir);
                if (EveryClient.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
                if (Dll(folder, name) is { } path) optional.Add(path);
            }
            if (everyone.Count > 0) return new Found(folder, everyone, optional);
        }
        return null;
    }

    private static string? Dll(string folder, string name)
    {
        string path = Path.Combine(folder, name, $"RynthCore.Plugin.{name}.dll");
        return File.Exists(path) ? path : null;
    }
}
