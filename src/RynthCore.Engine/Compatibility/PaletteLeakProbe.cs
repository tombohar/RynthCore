using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using RynthCore.Engine.Hooking;

namespace RynthCore.Engine.Compatibility;

/// <summary>
/// DIAGNOSTIC (PC only, 2026-11-14): which client code path makes the palettes that are never freed.
///
/// Drakkon's client grew about 45 MB an hour. A read-only look at the process found 58,355 live
/// Palette objects (an 8 KB colour array each) against 112 on an idle client, and 51,808 of them had a
/// reference count of 1 with no pointer to them anywhere: made, then dropped, never released. Retail
/// releases an object's palettes in CPartArray::DestroyPals, so some path skips that.
///
/// This probe changes nothing AC does. It hooks:
///   - Palette::Palette(int)                    (thiscall) every palette made, from any path
///   - Palette::`scalar deleting destructor'    (thiscall) every palette freed
/// For each palette made it records the first acclient frames of the call stack (the "site"); the
/// destructor ticks that site's freed count. Every 10 minutes (and 2 minutes after it starts) it logs
/// the sites with the most palettes still alive and writes the full table to Logs\palprobe-&lt;pid&gt;.txt.
/// A site whose live count only climbs is the leak.
///
/// Off unless Logs\palprobe.on exists and names this pid on a line (or says "all").
/// </summary>
internal static unsafe class PaletteLeakProbe
{
    private const int PaletteCtorVa = 0x0053EE60;   // Palette::Palette(int)
    private const int PaletteDtorVa = 0x0053F0D0;   // Palette::`scalar deleting destructor'(uint)
    // Cut + verified unique with tools/pe_pattern.py GEN (prefixes 8 and 9 bytes long; extended here).
    private static readonly byte?[] CtorPattern = [0xA1, 0x6C, 0x67, 0x84, 0x00, 0x56, 0x50, 0x8B, 0xF1, 0xE8, null, null, null, null, 0x8B, 0x44, 0x24, 0x08];
    private static readonly byte?[] DtorPattern = [0x56, 0x8B, 0xF1, 0x8B, 0x46, 0x40, 0x85, 0xC0, 0xC7, 0x06, 0x08, 0xAA, 0x7C, 0x00];

    [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
    private delegate IntPtr CtorDelegate(IntPtr self, int count);
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
    private delegate IntPtr DtorDelegate(IntPtr self, int flags);

    private static CtorDelegate? _origCtor, _ctorDetour;
    private static DtorDelegate? _origDtor, _dtorDetour;
    private static IntPtr _ctorAddr, _dtorAddr;
    private static Timer? _timer;

    private sealed class Site
    {
        public string Key = "";
        public long Made, Freed;
        public long Live => Made - Freed;
        public long LiveAtLastReport;
    }

    private static readonly object Sync = new();
    private static readonly Dictionary<IntPtr, Site> Live = new();
    private static readonly Dictionary<string, Site> Sites = new();
    private static long _untrackedFreed, _made, _freed;
    private static DateTime _started;

    [DllImport("kernel32.dll")]
    private static extern void GetCurrentThreadStackLimits(out IntPtr lowLimit, out IntPtr highLimit);

    // acclient's .text (ASLR off, image at 0x400000), read from its section table at install.
    private static long _textLo, _textHi;

    public static bool IsInstalled { get; private set; }

    public static void Initialize()
    {
        if (IsInstalled || !Enabled()) return;
        if (!AcClientModule.TryReadTextSection(out AcClientTextSection text)) return;
        if (!ReadTextRange())
        {
            RynthLog.Info("[PalProbe] not installed: acclient's .text section not found.");
            return;
        }
        HookResolver.ResolveResult ctor = HookResolver.Resolve(text, "PaletteLeakProbe.PaletteCtor", CtorPattern, PaletteCtorVa);
        HookResolver.ResolveResult dtor = HookResolver.Resolve(text, "PaletteLeakProbe.PaletteDtor", DtorPattern, PaletteDtorVa);
        if (!ctor.Success || !dtor.Success)
        {
            RynthLog.Info("[PalProbe] not installed: a palette function did not resolve.");
            return;
        }
        try
        {
            _ctorAddr = ctor.Address; _dtorAddr = dtor.Address;
            _ctorDetour = CtorDetour; _dtorDetour = DtorDetour;
            _origCtor = Marshal.GetDelegateForFunctionPointer<CtorDelegate>(MinHook.HookCreate(_ctorAddr, Marshal.GetFunctionPointerForDelegate(_ctorDetour)));
            _origDtor = Marshal.GetDelegateForFunctionPointer<DtorDelegate>(MinHook.HookCreate(_dtorAddr, Marshal.GetFunctionPointerForDelegate(_dtorDetour)));
            Thread.MemoryBarrier();
            MinHook.Enable(_dtorAddr);   // freed first, so nothing made is missed being freed
            MinHook.Enable(_ctorAddr);
            IsInstalled = true;
            _started = DateTime.Now;
            _timer = new Timer(_ => Report(), null, TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(10));
            RynthLog.Info($"[PalProbe] installed: Palette ctor 0x{_ctorAddr.ToInt32():X8}, dtor 0x{_dtorAddr.ToInt32():X8}. Reports every 10 min to Logs\\palprobe-{Environment.ProcessId}.txt");
        }
        catch (Exception ex)
        {
            RynthLog.Info($"[PalProbe] install failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static bool Enabled()
    {
        try
        {
            string path = Path.Combine(LogPaths.LogDirectory, "palprobe.on");
            if (!File.Exists(path)) return false;
            string pid = Environment.ProcessId.ToString();
            foreach (string raw in File.ReadAllLines(path))
            {
                string line = raw.Trim();
                if (line.Equals("all", StringComparison.OrdinalIgnoreCase) || line == pid) return true;
            }
        }
        catch { }
        return false;
    }

    private static IntPtr CtorDetour(IntPtr self, int count)
    {
        IntPtr result = _origCtor!(self, count);
        try
        {
            string key = SiteKey();
            lock (Sync)
            {
                if (!Sites.TryGetValue(key, out Site? site)) Sites[key] = site = new Site { Key = key };
                site.Made++; _made++;
                Live[self] = site;
            }
        }
        catch { }
        return result;
    }

    private static IntPtr DtorDetour(IntPtr self, int flags)
    {
        try
        {
            lock (Sync)
            {
                _freed++;
                if (Live.Remove(self, out Site? site)) site.Freed++;
                else _untrackedFreed++;
            }
        }
        catch { }
        return _origDtor!(self, flags);
    }

    /// <summary>
    /// The first six acclient.exe return addresses on this thread's stack, as RVAs ("13E1A0>118970>...").
    /// AC is built without frame pointers and the system stack walk stops at the first AC frame, so this
    /// sweeps the raw stack above the detour for values that point into acclient's .text just after a
    /// call instruction (as LogoffOriginProbe.AppendStackSweep does). A stale value from an earlier call
    /// can appear; the first few are the real callers.
    /// </summary>
    private static string SiteKey()
    {
        int local = 0;
        long start = (long)(nint)(&local);
        GetCurrentThreadStackLimits(out IntPtr lowLimit, out IntPtr highLimit);
        long high = highLimit.ToInt64();
        if (start < lowLimit.ToInt64() || start >= high) return "(stack limits unavailable)";
        long end = Math.Min(high, start + 0x2000);
        var sb = new StringBuilder(64);
        int kept = 0;
        for (long a = (start + 3) & ~3L; a + 4 <= end && kept < 6; a += 4)
        {
            long v = *(uint*)a;
            if (v < _textLo + 8 || v >= _textHi || !LooksLikeReturnAddress((byte*)v)) continue;
            if (kept > 0) sb.Append('>');
            sb.Append((v - 0x00400000).ToString("X6"));
            kept++;
        }
        return kept == 0 ? "(no acclient frame)" : sb.ToString();
    }

    private static bool LooksLikeReturnAddress(byte* ret)
    {
        if (ret[-5] == 0xE8) return true;                                                                   // call rel32
        if (ret[-2] == 0xFF && ((ret[-1] >> 3) & 7) == 2 && (ret[-1] >> 6) == 3) return true;              // call reg
        if (ret[-3] == 0xFF && ((ret[-2] >> 3) & 7) == 2 && (ret[-2] >> 6) == 1) return true;              // call [reg+disp8]
        if (ret[-2] == 0xFF && ((ret[-1] >> 3) & 7) == 2 && (ret[-1] >> 6) == 0) return true;              // call [reg]
        if (ret[-6] == 0xFF && ((ret[-5] >> 3) & 7) == 2 && ((ret[-5] >> 6) == 2 || (ret[-5] & 0xC7) == 0x05)) return true; // call [reg+disp32] / [abs]
        return false;
    }

    private static bool ReadTextRange()
    {
        try
        {
            byte* b = (byte*)0x00400000;
            if (b[0] != (byte)'M' || b[1] != (byte)'Z') return false;
            int e = *(int*)(b + 0x3C);
            int sections = *(ushort*)(b + e + 6), optSize = *(ushort*)(b + e + 20);
            for (int i = 0; i < sections; i++)
            {
                byte* h = b + e + 24 + optSize + 40 * i;
                if (h[0] == (byte)'.' && h[1] == (byte)'t' && h[2] == (byte)'e' && h[3] == (byte)'x' && h[4] == (byte)'t')
                {
                    _textLo = 0x00400000 + *(uint*)(h + 12);
                    _textHi = _textLo + *(uint*)(h + 8);
                    return _textHi > _textLo;
                }
            }
        }
        catch { }
        return false;
    }

    private static void Report()
    {
        try
        {
            List<Site> sites;
            long made, freed, untracked, live;
            lock (Sync)
            {
                sites = Sites.Values.Select(s => new Site { Key = s.Key, Made = s.Made, Freed = s.Freed, LiveAtLastReport = s.LiveAtLastReport }).ToList();
                foreach (Site s in Sites.Values) s.LiveAtLastReport = s.Live;
                made = _made; freed = _freed; untracked = _untrackedFreed; live = Live.Count;
            }
            sites.Sort((a, b) => b.Live.CompareTo(a.Live));
            double hours = Math.Max(1e-6, (DateTime.Now - _started).TotalHours);
            var top = sites.Take(4).Select(s => $"{s.Key} live {s.Live} (+{s.Live - s.LiveAtLastReport})");
            RynthLog.Info($"[PalProbe] {hours:0.00} h: made {made}, freed {freed} (+{untracked} made before the probe), live {live}. Top live: " + string.Join(" | ", top));

            var sb = new StringBuilder();
            sb.AppendLine($"Palette leak probe, pid {Environment.ProcessId}, started {_started:yyyy-MM-dd HH:mm:ss}, now {DateTime.Now:yyyy-MM-dd HH:mm:ss} ({hours:0.00} h)");
            sb.AppendLine($"made {made}, freed {freed} ({untracked} of them made before the probe), tracked live {live}");
            sb.AppendLine("site = first six acclient frames (RVA, innermost first); live = made - freed; since = change since last report");
            sb.AppendLine($"{"live",8} {"since",7} {"made",8} {"freed",8}  site");
            foreach (Site s in sites)
                sb.AppendLine($"{s.Live,8} {s.Live - s.LiveAtLastReport,7} {s.Made,8} {s.Freed,8}  {s.Key}");
            File.WriteAllText(Path.Combine(LogPaths.LogDirectory, $"palprobe-{Environment.ProcessId}.txt"), sb.ToString());
        }
        catch (Exception ex)
        {
            try { RynthLog.Info($"[PalProbe] report failed: {ex.GetType().Name}: {ex.Message}"); } catch { }
        }
    }

    /// <summary>Engine unload: stop the timer (EngineLifecycle disables every MinHook hook).</summary>
    public static void Shutdown()
    {
        try { Report(); } catch { }
        try { _timer?.Dispose(); } catch { }
        _timer = null;
    }
}
