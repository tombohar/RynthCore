// ============================================================================
//  RynthCore.Engine - Compatibility/RetailIndicatorsHooks.cs
//
//  "Hide retail indicators" (2026-11-28): hides AC's small floating indicator
//  strip (top left by default, about 150 x 25). Same shape as the toolbar,
//  vitals and spell bar hides: find the element, then EndSceneHook calls
//  TickHide every frame, which calls the base UIElement::SetVisible on it.
//
//  What the strip is (Ghidra symbols + disassembly of the 4,841,472-byte
//  client): gmFloatyIndicatorsUI (element class 0x10000052, 0x640 bytes,
//  registered by 0x004D3E20) around gmIndicatorsUI (0x1000000A, 0x5FC bytes,
//  0x004C0780). Its buttons, each a UIElement_Button subclass that sets its
//  own look (vtable +0x9C, the button state) from notices:
//    gmUIElement_LinkStatusIndicator  the link to the server: every 4 s
//        LinkStatusHolder::GetConnectionStatus, states 0x11..0x14 for <= 5,
//        <= 20, <= 40 and worse (or no link; the third one blinks).
//    gmUIElement_EffectsIndicator x3   enchantments on you: the attribute
//        0x1000000C picks the list (1 multiplicative, 2 additive, 0 both),
//        lit (state 1) while it has any, else 0xD.
//    gmUIElement_VitaeIndicator       lit while you have vitae (< 100%).
//    gmUIElement_MiniGameIndicator    lit between BeginGame and EndGame (chess).
//    element 0x100000FA               gmIndicatorsUI::ListenToElementMessage
//        (0x004C0710; the floaty's 0x004D3BF0 alike): a click sends notice
//        0x4DD1E2 (1), gmGamePlayUI::RecvNotice_EndCharacterSession: log out.
//  (gmUIElement_PortalStormIndicator and _BurdenIndicator are the same kind;
//  which buttons a strip shows is AC's layout.) Every button is fed by its own
//  notices and the link button by global message 3 (UseTime), all of which
//  reach a hidden element: hiding changes nothing they track.
//
//  The floaty window is hidden with the base UIElement::SetVisible (its own
//  override also saves the window's open state to the player's options, which
//  must not change), never the strip inside it; a docked strip only when no
//  floaty window holds it and it isn't a panel container's panel
//  (IndicatorsHidePolicy). Found by class in the UI manager's element registry
//  (no hooks), every 2 s until found, then every 20 s; each frame checks the
//  element is still readable and still has its vtable.
//
//  The setting: retail_ui.txt beside the toolbar, vitals and spell bar
//  ("HideRetailIndicators=1"), off by default, followed from other clients
//  every 2 s. What this process hid is kept in its environment across hot
//  reloads (as the toolbar's), so a new generation with the option off shows
//  it again.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;

namespace RynthCore.Engine.Compatibility;

internal static unsafe class RetailIndicatorsHooks
{
    private const int UIElementSetVisibleFallbackVa = 0x00462390;

    // UIElement::SetVisible(bool): the pattern the toolbar, vitals, chat and radar resolve.
    private static readonly byte?[] UIElementSetVisiblePattern =
    [
        0x51, 0x53, 0x56, 0x57,
        0x8B, 0x3D, null, null, null, null,   // mov edi, ds:[imm32]
        0x8B, 0xF1,
        0xE8, null, null, null, null,         // call rel32
        0x8B, 0x9E, 0xA4, 0x00, 0x00, 0x00,
        0x88, 0x44, 0x24, 0x0F
    ];

    private const int RegionFlagsOffset = 0xA4, RegionVisibleBit = 0x2, ParentOffset = 0xAC;
    private const int MgrElements = 0x14, MgrElementCount = 0x1C, MaxRegistered = 200_000;
    private const int MaxElements = 4;

    private struct Held
    {
        public IntPtr Instance;
        public IntPtr Vtable;
        public int Type;
        public bool HiddenByUs;
    }

    // AC's main thread only (EndScene).
    private static readonly Held[] Elements = new Held[MaxElements];
    private static IntPtr _setVisible;
    private static bool _ready;
    private static volatile bool _logoffInProgress;
    private static string _status = "Not initialized.";
    private static long _nextSearchMs;
    private static int _searchLogs, _hideLogs;

    // ── The setting ───────────────────────────────────────────────────────────

    private static readonly object SettingSync = new();
    private static volatile bool _hide;
    private static bool _settingLoaded;
    private static DateTime _settingWriteUtc;
    private static long _nextSettingCheckMs;

    private static string SettingPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RynthCore", "retail_ui.txt");
    private const string HideKey = "HideRetailIndicators";

    /// <summary>
    /// The "Hide retail indicators" option, for the whole PC (retail_ui.txt "HideRetailIndicators=1"). Set from
    /// Settings > Interface or /rc ui retailindicators. Any thread: a flag and the file; TickHide applies it.
    /// </summary>
    public static bool HideRetailIndicators
    {
        get { EnsureSettingLoaded(); return _hide; }
        set
        {
            EnsureSettingLoaded();
            lock (SettingSync)
            {
                if (_hide == value) return;
                _hide = value;
                SaveSetting();
            }
            RynthLog.Compat($"RetailIndicatorsHooks: Hide retail indicators -> {value} (ready={_ready}, found={CountFound()}).");
        }
    }

    public static void EnsureSettingLoaded()
    {
        if (_settingLoaded) return;
        lock (SettingSync)
        {
            if (_settingLoaded) return;
            _settingLoaded = true;
            _hide = ReadSetting(out _settingWriteUtc);
        }
    }

    private static bool ReadSetting(out DateTime writeUtc)
    {
        writeUtc = DateTime.MinValue;
        bool hide = false;
        try
        {
            string path = SettingPath;
            if (!File.Exists(path)) return false;
            writeUtc = File.GetLastWriteTimeUtc(path);
            foreach (string line in File.ReadAllLines(path))
            {
                int eq = line.IndexOf('=');
                if (eq <= 0 || !line[..eq].Trim().Equals(HideKey, StringComparison.OrdinalIgnoreCase)) continue;
                if (int.TryParse(line.AsSpan(eq + 1).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
                    hide = v != 0;
            }
        }
        catch (Exception ex)
        {
            RynthLog.Compat($"RetailIndicatorsHooks: could not read {SettingPath}: {ex.GetType().Name}: {ex.Message}");
        }
        return hide;
    }

    // The file is the PC's: another client's change applies here too (checked every 2 s, main thread).
    private static void FollowSettingFile()
    {
        long now = Environment.TickCount64;
        if (now < _nextSettingCheckMs) return;
        _nextSettingCheckMs = now + 2000;
        try
        {
            string path = SettingPath;
            DateTime w = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
            if (w == _settingWriteUtc) return;
            bool hide = ReadSetting(out DateTime read);
            lock (SettingSync)
            {
                _settingWriteUtc = read;
                if (hide == _hide) return;
                _hide = hide;
            }
            RynthLog.Compat($"RetailIndicatorsHooks: Hide retail indicators -> {hide} (changed in another client).");
        }
        catch { }
    }

    // Caller holds SettingSync. Keeps every other line of the file (the toolbar's, the vitals', the spell bar's).
    private static void SaveSetting()
    {
        try
        {
            string path = SettingPath;
            var lines = new List<string>();
            if (File.Exists(path))
            {
                foreach (string line in File.ReadAllLines(path))
                {
                    int eq = line.IndexOf('=');
                    if (eq > 0 && line[..eq].Trim().Equals(HideKey, StringComparison.OrdinalIgnoreCase)) continue;
                    if (line.Trim().Length > 0) lines.Add(line);
                }
            }
            lines.Add($"{HideKey}={(_hide ? 1 : 0)}");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllLines(path, lines);
            _settingWriteUtc = File.GetLastWriteTimeUtc(path);
        }
        catch (Exception ex)
        {
            RynthLog.Compat($"RetailIndicatorsHooks: could not save {SettingPath}: {ex.GetType().Name}: {ex.Message}");
        }
    }

    // ── What this process hid, across engine generations ─────────────────────

    private const string HiddenEnv = "RYNTHCORE_RETAIL_INDICATORS_HIDDEN";
    private static bool _earlierChecked;

    private static List<IntPtr> HiddenBefore()
    {
        var list = new List<IntPtr>();
        string? v = Environment.GetEnvironmentVariable(HiddenEnv);
        if (string.IsNullOrEmpty(v)) return list;
        foreach (string part in v.Split(',', StringSplitOptions.RemoveEmptyEntries))
            if (int.TryParse(part, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int a) && a != 0) list.Add(new IntPtr(a));
        return list;
    }

    private static void NoteHidden(IntPtr inst, bool hidden)
    {
        List<IntPtr> list = HiddenBefore();
        bool changed = hidden ? !list.Contains(inst) : list.Remove(inst);
        if (!changed) return;
        if (hidden) list.Add(inst);
        Environment.SetEnvironmentVariable(HiddenEnv, list.Count == 0 ? null
            : string.Join(",", list.ConvertAll(p => p.ToInt32().ToString("X8", CultureInfo.InvariantCulture))));
    }

    // ── Install ───────────────────────────────────────────────────────────────

    /// <summary>Resolves UIElement::SetVisible (pattern only). No hooks. Engine init.</summary>
    public static void Initialize()
    {
        EnsureSettingLoaded();
        if (_ready) return;
        if (!AcClientModule.TryReadTextSection(out AcClientTextSection text))
        {
            _status = "acclient.exe not available.";
            return;
        }
        var r = HookResolver.Resolve(text, "RetailIndicatorsHooks.UIElement::SetVisible", UIElementSetVisiblePattern, UIElementSetVisibleFallbackVa);
        if (!r.Success || r.Source != HookResolver.ResolveSource.PatternScan)
        {
            _status = $"UIElement::SetVisible not found by pattern ({r.Detail}).";
            RynthLog.Compat("RetailIndicatorsHooks: " + _status);
            return;
        }
        _setVisible = r.Address;
        _ready = true;
        _status = $"ready (SetVisible @ 0x{r.Address.ToInt32():X8}).";
        RynthLog.Compat($"RetailIndicatorsHooks: {_status} Hide retail indicators={_hide}.");
    }

    // ── Per frame (EndSceneHook, AC's main thread) ────────────────────────────

    public static void TickHide()
    {
        if (!_ready || _logoffInProgress) return;
        if (!LoginLifecycleHooks.HasObservedLoginComplete) return;
        if (!MainThreadGuard.IsOnMainThread()) return;

        FollowSettingFile();
        bool want = _hide;
        if (!_earlierChecked && string.IsNullOrEmpty(Environment.GetEnvironmentVariable(HiddenEnv))) _earlierChecked = true;
        if (!want && !AnyHiddenByUs() && _earlierChecked) return;

        long now = Environment.TickCount64;
        if (now >= _nextSearchMs)
        {
            _nextSearchMs = now + (CountFound() == 0 ? 2000 : 20000);
            try { Find(); }
            catch (Exception ex) { if (++_searchLogs <= 8) RynthLog.Compat($"RetailIndicatorsHooks: search threw {ex.GetType().Name}: {ex.Message}"); }
        }
        if (!_earlierChecked && CountFound() > 0)
        {
            _earlierChecked = true;
            List<IntPtr> before = HiddenBefore();
            for (int i = 0; i < Elements.Length; i++)
                if (Elements[i].Instance != IntPtr.Zero && before.Contains(Elements[i].Instance)) Elements[i].HiddenByUs = true;
        }

        for (int i = 0; i < Elements.Length; i++)
        {
            ref Held h = ref Elements[i];
            if (h.Instance == IntPtr.Zero) continue;
            if (!StillAlive(h))
            {
                RynthLog.Compat($"RetailIndicatorsHooks: indicator element 0x{h.Instance.ToInt32():X8} is gone (freed); dropped.");
                h = default;
                continue;
            }
            switch (IndicatorsHidePolicy.Decide(want, IsOwnVisible(h.Instance), h.HiddenByUs))
            {
                case IndicatorsStep.Hide:
                    SetVisible(h.Instance, false);
                    if (!h.HiddenByUs && ++_hideLogs <= 8)
                        RynthLog.Compat($"RetailIndicatorsHooks: hid AC's indicators (0x{h.Instance.ToInt32():X8}, class 0x{h.Type:X8}, now visible={IsOwnVisible(h.Instance)}).");
                    h.HiddenByUs = true;
                    NoteHidden(h.Instance, true);
                    break;
                case IndicatorsStep.Show:
                    SetVisible(h.Instance, true);
                    RynthLog.Compat($"RetailIndicatorsHooks: showed AC's indicators 0x{h.Instance.ToInt32():X8} again (visible={IsOwnVisible(h.Instance)}).");
                    h.HiddenByUs = false;
                    NoteHidden(h.Instance, false);
                    break;
                case IndicatorsStep.Forget:
                    h.HiddenByUs = false;
                    NoteHidden(h.Instance, false);
                    break;
            }
        }
    }

    private static void SetVisible(IntPtr inst, bool visible)
    {
        try { ((delegate* unmanaged[Thiscall]<IntPtr, int, void>)_setVisible)(inst, visible ? 1 : 0); }
        catch { /* best-effort */ }
    }

    private static bool IsOwnVisible(IntPtr e) =>
        ClientObjectHooks.IsReadableSpan(e, RegionFlagsOffset + 4) && (Marshal.ReadInt32(e, RegionFlagsOffset) & RegionVisibleBit) != 0;

    private static bool StillAlive(in Held h) =>
        h.Instance != IntPtr.Zero && ClientObjectHooks.IsReadableSpan(h.Instance, ParentOffset + 4)
        && Marshal.ReadIntPtr(h.Instance) == h.Vtable && RetailToolbarHooks.TypeOf(h.Instance) == h.Type;

    private static bool AnyHiddenByUs()
    {
        for (int i = 0; i < Elements.Length; i++)
            if (Elements[i].Instance != IntPtr.Zero && Elements[i].HiddenByUs) return true;
        return false;
    }

    private static int CountFound()
    {
        int n = 0;
        for (int i = 0; i < Elements.Length; i++)
            if (Elements[i].Instance != IntPtr.Zero) n++;
        return n;
    }

    // ── Finding the strip (memory reads only) ─────────────────────────────────

    private static void Find()
    {
        using var probe = MemoryProbe.BeginWalk();
        IntPtr mgr = UiElementHooks.Manager;
        if (mgr == IntPtr.Zero || !ClientObjectHooks.IsReadableSpan(mgr, MgrElementCount + 4)) return;
        int count = Marshal.ReadInt32(mgr, MgrElementCount);
        IntPtr arr = Marshal.ReadIntPtr(mgr, MgrElements);
        if (count <= 0 || count > MaxRegistered || !ClientObjectHooks.IsReadableSpan(arr, count * IntPtr.Size)) return;
        int before = CountFound(), seen = 0;
        for (int i = 0; i < count; i++)
        {
            IntPtr e = Marshal.ReadIntPtr(arr, i * IntPtr.Size);
            if (e == IntPtr.Zero) continue;
            int t = RetailToolbarHooks.TypeOf(e);
            if (t != IndicatorsHidePolicy.FloatyIndicatorsType && t != IndicatorsHidePolicy.IndicatorsType) continue;
            seen++;
            if (IndicatorsHidePolicy.IsTarget(t, InsideFloaty(e), TypeOfParent(e))) Adopt(e, t);
        }
        if (++_searchLogs <= 4 || CountFound() != before)
            RynthLog.Compat($"RetailIndicatorsHooks: search: {count} UI element(s), {seen} indicator element(s), {CountFound()} held.");
    }

    private static int TypeOfParent(IntPtr e)
    {
        if (!ClientObjectHooks.IsReadableSpan(e, ParentOffset + 4)) return 0;
        IntPtr p = Marshal.ReadIntPtr(e, ParentOffset);
        return p == IntPtr.Zero ? 0 : RetailToolbarHooks.TypeOf(p);
    }

    /// <summary>A floaty indicators window among the element's parents (a few levels up at most).</summary>
    private static bool InsideFloaty(IntPtr e)
    {
        IntPtr p = e;
        for (int d = 0; d < 4; d++)
        {
            if (!ClientObjectHooks.IsReadableSpan(p, ParentOffset + 4)) return false;
            p = Marshal.ReadIntPtr(p, ParentOffset);
            if (p == IntPtr.Zero) return false;
            if (RetailToolbarHooks.TypeOf(p) == IndicatorsHidePolicy.FloatyIndicatorsType) return true;
        }
        return false;
    }

    private static void Adopt(IntPtr e, int type)
    {
        int free = -1;
        for (int i = 0; i < Elements.Length; i++)
        {
            if (Elements[i].Instance == e) return;
            if (free < 0 && (Elements[i].Instance == IntPtr.Zero || !StillAlive(Elements[i]))) free = i;
        }
        if (free < 0) return;
        Elements[free] = new Held { Instance = e, Vtable = Marshal.ReadIntPtr(e), Type = type };
        RynthLog.Compat($"RetailIndicatorsHooks: indicator element 0x{e.ToInt32():X8} (class 0x{type:X8}, visible={IsOwnVisible(e)}).");
    }

    // ── Describe, logout ──────────────────────────────────────────────────────

    /// <summary>One line for /rc ui retailindicators.</summary>
    public static string Describe()
    {
        int hidden = 0;
        for (int i = 0; i < Elements.Length; i++)
            if (Elements[i].Instance != IntPtr.Zero && Elements[i].HiddenByUs) hidden++;
        string state = !_ready
            ? $"not available ({_status})"
            : CountFound() == 0
                ? "AC's indicator strip isn't found yet (it is looked for every 2 s while this is on)"
                : $"{CountFound()} indicator window(s) found, {hidden} hidden by RynthCore";
        return $"Hide retail indicators is {(HideRetailIndicators ? "ON" : "OFF")} - {state}. " +
               "Hidden with it: the link status, the three effects stars, vitae, the mini-game knight and the log-out X.";
    }

    /// <summary>A logoff was requested (LogoffOriginProbe): drop the elements now, before AC frees them.</summary>
    public static void OnLogoffRequested()
    {
        _logoffInProgress = true;
        Array.Clear(Elements);
        Environment.SetEnvironmentVariable(HiddenEnv, null);
    }

    /// <summary>The logout completed: the next login builds new ones.</summary>
    public static void ResetCachedInstance()
    {
        Array.Clear(Elements);
        _logoffInProgress = false;
        _nextSearchMs = 0;
    }
}
