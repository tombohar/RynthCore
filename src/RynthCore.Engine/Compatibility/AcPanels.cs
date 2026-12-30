// ============================================================================
//  RynthCore.Engine - Compatibility/AcPanels.cs
//
//  AC's own panels (the pack, the character, the spellbook, fellowship,
//  allegiance, the map, the options...), opened and closed the way AC does it
//  (Tom 2026-10-22: with the retail toolbar hidden, tiny buttons for them).
//  Plugin API v90 GetAcPanels / AcPanelAction, and /rc panels.
//
//  AC shows and hides a panel with a notice, CM_UI::SendNotice_SetPanelVisibility
//  (panel id, visible) (0x0047A4A0, cdecl; gmVitaeUI opens the vitae panel with
//  (0xF, 1)). The containers that answer it hold their panels in a table at
//  +0x5FC, the count at +0x604 (their notice handler's +4 and +0xC):
//    gmFloatyPanelUI     0x1000004F  {element, id}: the pack, character...
//    gmFloatyEnvPanelUI  0x1000004E  {element, id, keep}: vendor, trade, salvage...
//    0x10000054                      {element, id, keep}: spellcasting
//    gmPanelUI 0x10000008 and gmEnvPanelUI 0x10000033, the docked versions, alike.
//  (Read from the test client, 2026-10-22.) A panel is open when its element
//  and its container both show (+0xA4 bit 1). A table entry is the panel
//  itself (gmInventoryUI) or a frame around it: it is named after the first
//  class AC names inside. The containers are found in the UI manager's element
//  registry, as RetailToolbarHooks finds the toolbar, and checked by class
//  before each use.
//
//  Opening and closing is queued and done on AC's game thread after its tick.
//
//  Replacing a panel (2026-11-07, Tom: AC's Character window "still popping up
//  here and there" when RynthDreamWeave's Character panel opens in its place):
//  the notice is hooked, and a panel a plugin claims ("/rc panels replace <id>
//  <command>") never opens: the open notice is dropped before AC draws
//  anything and the plugin's command runs on the next game tick instead
//  (AC's toolbar button and key both send it). A command no plugin takes
//  (the plugin unloaded) drops the claim and opens AC's panel after all.
//
//  The pack showing under another panel (2026-11-22: the inventory's 3D
//  figure drawn over AC's Vitae panel, now and then):
//  closing a panel that was opened over another one (vitae over the pack)
//  from outside a UI message - RynthCore's bar or /rc panels on the game
//  tick - makes AC's container handler re-enter itself and end with its
//  window hidden, no current panel, and the pack still shown inside; the
//  next panel AC opens there shows on top of the pack, the paper doll over
//  both. Each container's current and previous panel (+0x608, +0x60C) are
//  noted before a close notice and AC's result is repaired after it
//  (PanelSwapPolicy, which has the addresses and the whole account).
//
//  AC's loot window (2026-11-28, the Rynth loot window's "Hide AC's loot
//  window"): ReadLootWindow finds gmExternalContainerUI among the containers'
//  panels and reads whether it shows and its box (UIElement::GetSurfaceBox).
//  Read only: hiding or closing it would close the container on the server.
// ============================================================================

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Runtime.InteropServices;
using RynthCore.Engine.Hooking;
using RynthCore.Engine.Plugins;

namespace RynthCore.Engine.Compatibility;

internal static unsafe class AcPanels
{
    // CM_UI::SendNotice_SetPanelVisibility: the notice list (0x0047A810), its 0x4DD1F8 handlers, each told (id, visible).
    private static readonly byte?[] NoticePattern =
        [0xE8, null, null, null, null, 0x8B, 0x10, 0x68, 0xF8, 0xD1, 0x4D, 0x00, 0x8B, 0xC8, 0xFF, 0x52, 0x10, 0x85, 0xC0, 0x74, 0x3A, 0x57, 0x8B, 0x78, 0x04];

    // The containers: class and table stride.
    private static readonly (int Type, int Stride)[] Hosts =
        [(0x1000004F, 8), (0x10000008, 8), (0x1000004E, 12), (0x10000033, 12), (0x10000054, 12)];

    private const int TableOffset = 0x5FC, CountOffset = 0x604, RegionFlagsOffset = 0xA4, VisibleBit = 0x2;
    // The container's notice handler +0x10 / +0x14: the panel it shows, and the one to bring back when that closes.
    private const int CurrentOffset = 0x608, PreviousOffset = 0x60C;
    private const int MgrElements = 0x14, MgrElementCount = 0x1C, MaxRegistered = 200_000, MaxPanels = 64;
    private const int ChildCountOffset = 0x120, ChildHeadOffset = 0x124;

    private static IntPtr _notice;
    private static bool _initialized;
    private static string _status = "Not initialized.";
    public static string Status => _status;
    public static bool CanToggle => _notice != IntPtr.Zero;

    public static void Initialize()
    {
        if (_initialized) return;
        _initialized = true;
        if (!AcClientModule.TryReadTextSection(out AcClientTextSection text)) { _status = "acclient.exe not available."; return; }
        var r = HookResolver.Resolve(text, "AcPanels.SendNotice_SetPanelVisibility", NoticePattern, 0);
        _notice = r.Success && r.Source == HookResolver.ResolveSource.PatternScan ? r.Address : IntPtr.Zero;
        _status = CanToggle ? "ready." : "the panel notice wasn't found.";
        RynthLog.Compat("AcPanels: " + _status);
        if (CanToggle) HookNotice();
        // Read-only: where AC's loot window is on screen (the loot window's "Hide AC's loot window").
        var box = HookResolver.Resolve(text, "AcPanels.UIElement::GetSurfaceBox", GetSurfaceBoxPattern, 0);
        _getSurfaceBox = box.Success && box.Source == HookResolver.ResolveSource.PatternScan ? box.Address : IntPtr.Zero;
    }

    // ── Replacing a panel (a plugin's window opens instead) ─────────────────

    private static readonly ConcurrentDictionary<uint, string> Replacements = new();
    private static readonly ConcurrentQueue<(uint Id, string Command)> Pressed = new();
    private static IntPtr _noticeOriginal;
    private static bool _hooked, _bypass;
    private static int _noticeLogged, _claimedLogged;

    /// <summary>Whether AC's open notice can be held back (the hook is in).</summary>
    public static bool CanReplace => _hooked;

    private static unsafe void HookNotice()
    {
        try
        {
            delegate* unmanaged[Cdecl]<uint, int, byte> detour = &NoticeDetour;
            MinHook.Hook(_notice, (IntPtr)detour, out _noticeOriginal);
            _hooked = true;
            RynthLog.Compat($"AcPanels: hooked SendNotice_SetPanelVisibility @ 0x{_notice.ToInt32():X8} (panels can be replaced).");
        }
        catch (Exception ex)
        {
            _noticeOriginal = IntPtr.Zero;
            RynthLog.Compat($"AcPanels: the notice hook failed - {ex.Message}; panels open as AC's.");
        }
    }

    /// <summary>
    /// Claims AC's panel <paramref name="id"/>: AC asked to open it, <paramref name="command"/> runs instead
    /// (null or empty drops the claim). True when it changed. Any thread.
    /// </summary>
    public static bool Replace(uint id, string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) return Replacements.TryRemove(id, out _);
        command = command.Trim();
        if (Replacements.TryGetValue(id, out string? now) && now == command) return false;
        Replacements[id] = command;
        return true;
    }

    public static IReadOnlyDictionary<uint, string> Replaced => Replacements;

    /// <summary>AC's own show/hide of a panel: an open of a claimed one is held back (AC's main thread).</summary>
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static unsafe byte NoticeDetour(uint id, int visible)
    {
        try
        {
            // visible is a bool in the low byte: AC leaves junk above it (0x3001 / 0x3000, read 2026-11-07).
            bool open = (visible & 0xFF) != 0;
            bool claimed = Replacements.TryGetValue(id, out string? command);
            // Every notice for a claimed panel (to see AC's button and key reach it), a few of the rest: the
            // loot window alone sends two a second.
            if (claimed ? Interlocked.Increment(ref _claimedLogged) <= 200 : Interlocked.Increment(ref _noticeLogged) <= 10)
                RynthLog.Compat($"AcPanels: notice panel {id} {(open ? "open" : "close")}{(_bypass ? " (ours)" : claimed && open ? " - held back, runs " + command : "")}.");
            if (open && claimed && !_bypass)
            {
                if (Pressed.Count < 8) Pressed.Enqueue((id, command!));
                return 1;
            }
        }
        catch { /* never in AC's way */ }
        if ((visible & 0xFF) != 0)
            return ((delegate* unmanaged[Cdecl]<uint, int, byte>)_noticeOriginal)(id, visible);

        // A close: note the containers AC should bring a previous panel back in, repair after (see the header).
        Span<CloseWatch> watch = stackalloc CloseWatch[Hosts.Length];
        int watching = 0;
        try { watching = WatchClose(id, watch); }
        catch { watching = 0; }
        byte result = ((delegate* unmanaged[Cdecl]<uint, int, byte>)_noticeOriginal)(id, visible);
        if (watching > 0)
        {
            try { RepairClose(id, watch[..watching]); }
            catch { /* never in AC's way */ }
        }
        return result;
    }

    /// <summary>A container whose current panel is closing and which has a previous panel to bring back.</summary>
    private readonly record struct CloseWatch(IntPtr Host, IntPtr Previous, uint PreviousId);

    private static int _repairsLogged;

    /// <summary>Before AC handles the close of panel <paramref name="id"/>: the containers to check after it.</summary>
    private static int WatchClose(uint id, Span<CloseWatch> into)
    {
        using var probe = MemoryProbe.BeginWalk();
        bool any = false;
        for (int h = 0; h < Hosts.Length; h++) any |= Valid(h);
        if (!any) Find();
        int n = 0;
        for (int h = 0; h < Hosts.Length && n < into.Length; h++)
        {
            if (!Valid(h)) continue;
            IntPtr host = _found[h];
            if (!ClientObjectHooks.IsReadableSpan(host, PreviousOffset + 4)) continue;
            IntPtr closing = EntryOf(host, Hosts[h].Stride, id);
            if (closing == IntPtr.Zero) continue;
            nint prev = PanelSwapPolicy.PreviousToWatch(open: false, closing, Marshal.ReadIntPtr(host, CurrentOffset),
                Marshal.ReadIntPtr(host, PreviousOffset));
            if (prev == 0) continue;
            uint prevId = IdOf(host, Hosts[h].Stride, prev);
            if (prevId == 0) continue;
            into[n++] = new CloseWatch(host, prev, prevId);
        }
        return n;
    }

    /// <summary>After AC handled the close of panel <paramref name="id"/>: a previous panel left shown in a hidden container is opened properly.</summary>
    private static void RepairClose(uint id, ReadOnlySpan<CloseWatch> watched)
    {
        foreach (CloseWatch w in watched)
        {
            if (!ClientObjectHooks.IsReadableSpan(w.Host, PreviousOffset + 4)) continue;
            IntPtr current = Marshal.ReadIntPtr(w.Host, CurrentOffset);
            bool shows = ClientObjectHooks.IsReadableSpan(w.Previous, RegionFlagsOffset + 4) && Shows(w.Previous);
            if (!PanelSwapPolicy.ShouldReopen(w.Previous, current, shows, Replacements.ContainsKey(w.PreviousId))) continue;
            int k = Interlocked.Increment(ref _repairsLogged);
            if (k <= 50 || k % 100 == 0)
                RynthLog.Compat($"AcPanels: closing panel {id} left panel {w.PreviousId} shown in a hidden window with no current panel " +
                                $"(AC's handler re-entered itself); opened panel {w.PreviousId} again so the window shows only it (#{k}).");
            Send(w.PreviousId, open: true);
        }
    }

    /// <summary>The table entry (panel element) with notice id <paramref name="id"/>, or zero.</summary>
    private static IntPtr EntryOf(IntPtr host, int stride, uint id)
    {
        if (!TryTable(host, stride, out IntPtr table, out int n)) return IntPtr.Zero;
        for (int i = 0; i < n; i++)
            if (unchecked((uint)Marshal.ReadInt32(table, i * stride + 4)) == id) return Marshal.ReadIntPtr(table, i * stride);
        return IntPtr.Zero;
    }

    /// <summary>The notice id of table entry <paramref name="panel"/>, or 0.</summary>
    private static uint IdOf(IntPtr host, int stride, IntPtr panel)
    {
        if (panel == IntPtr.Zero || !TryTable(host, stride, out IntPtr table, out int n)) return 0;
        for (int i = 0; i < n; i++)
            if (Marshal.ReadIntPtr(table, i * stride) == panel)
            {
                uint id = unchecked((uint)Marshal.ReadInt32(table, i * stride + 4));
                return id is > 0 and <= 0xFFFF ? id : 0;
            }
        return 0;
    }

    private static bool TryTable(IntPtr host, int stride, out IntPtr table, out int n)
    {
        table = IntPtr.Zero;
        n = 0;
        if (!ClientObjectHooks.IsReadableSpan(host, CountOffset + 4)) return false;
        n = Marshal.ReadInt32(host, CountOffset);
        table = Marshal.ReadIntPtr(host, TableOffset);
        return n > 0 && n <= MaxPanels && ClientObjectHooks.IsReadableSpan(table, n * stride);
    }

    /// <summary>Game thread: the claimed panels AC asked to open run their plugin's command.</summary>
    private static void RunPressed()
    {
        while (Pressed.TryDequeue(out var p)) RunClaim(p.Id, p.Command);
    }

    /// <summary>Game thread: a claimed panel's command in place of opening it.</summary>
    private static void RunClaim(uint id, string command)
    {
        bool taken = false;
        try { taken = PluginManager.DispatchChatBarEnter(command); }
        catch (Exception ex) { RynthLog.Compat($"AcPanels: '{command}' threw {ex.GetType().Name}: {ex.Message}"); }
        if (taken) return;
        // No plugin took it (unloaded): AC's own panel after all, and no more claim.
        Replacements.TryRemove(id, out _);
        RynthLog.Compat($"AcPanels: no plugin took '{command}' - panel {id} is AC's again.");
        Send(id, open: true);
    }

    private static unsafe void Send(uint id, bool open)
    {
        // Saved, not cleared: a repair sends from inside a notice that may itself be ours.
        bool was = _bypass;
        _bypass = true;
        try { ((delegate* unmanaged[Cdecl]<uint, int, byte>)_notice)(id, open ? 1 : 0); }
        finally { _bypass = was; }
        _cachedMs = long.MinValue / 2;
    }

    /// <summary>One of AC's panels: its id (the notice's), the class AC gives it, open or not.</summary>
    public readonly record struct Panel(uint Id, string Class, bool Open);

    // The classes AC's own GetUIElementType functions return (Ghidra symbols, read from the client).
    private static readonly Dictionary<int, string> ClassNames = new()
    {
        [0x1000000D] = "gmExternalContainerUI", [0x10000011] = "gmSalvageUI", [0x10000012] = "gmSecureTradeUI",
        [0x10000015] = "gmSpellcastingUI", [0x10000017] = "gmVendorUI", [0x10000018] = "gmAbuseUI", [0x10000019] = "gmBookUI",
        [0x1000001A] = "gmCharacterInfoUI", [0x1000001B] = "gmEffectsUI", [0x1000001D] = "gmLinkStatusUI",
        [0x1000001E] = "gmMiniGameUI", [0x1000001F] = "gmUrgentAssistanceUI", [0x10000020] = "gmVitaeUI",
        [0x10000021] = "gm3DItemsUI", [0x10000022] = "gmBackpackUI", [0x10000023] = "gmInventoryUI",
        [0x10000024] = "gmPaperDollUI", [0x10000026] = "gmMapUI", [0x10000028] = "gmConfigUI",
        [0x10000029] = "gmGameplayOptionsUI", [0x1000002A] = "gmAttributeUI", [0x1000002B] = "gmSkillUI",
        [0x1000002C] = "gmAllegianceUI", [0x1000002D] = "gmFellowshipUI", [0x1000002E] = "gmSpellbookUI",
        [0x10000041] = "gmMainChatUI", [0x10000045] = "gmFriendsUI", [0x10000047] = "gmSquelchUI", [0x1000004A] = "gmBarberUI",
    };

    private static readonly IntPtr[] _found = new IntPtr[Hosts.Length];
    private static long _nextFindMs;
    private static bool _searchLogged;

    /// <summary>
    /// The panels AC holds now. <paramref name="names"/>: each panel's class names (only /rc panels asks:
    /// naming a frame looks inside it, a bounded walk); without, only ids and open (what the corner
    /// buttons need, read several times a second). AC's main thread (the render or the game tick).
    /// </summary>
    public static List<Panel> List(bool names = false)
    {
        var list = new List<Panel>();
        using var probe = MemoryProbe.BeginWalk();
        bool any = false;
        for (int h = 0; h < Hosts.Length; h++) any |= Valid(h);
        if (!any) Find();
        for (int h = 0; h < Hosts.Length; h++)
            if (Valid(h)) Read(_found[h], Hosts[h].Stride, names, list);
        return list;
    }

    private static bool Valid(int h) => _found[h] != IntPtr.Zero && RetailToolbarHooks.TypeOf(_found[h]) == Hosts[h].Type;

    private static void Find()
    {
        long now = Environment.TickCount64;
        if (now < _nextFindMs) return;
        _nextFindMs = now + 10000;   // a scan of every UI element: rarely (the containers live as long as the UI)
        IntPtr mgr = UiElementHooks.Manager;
        if (mgr == IntPtr.Zero || !ClientObjectHooks.IsReadableSpan(mgr, MgrElementCount + 4)) return;
        int count = Marshal.ReadInt32(mgr, MgrElementCount);
        IntPtr arr = Marshal.ReadIntPtr(mgr, MgrElements);
        if (count <= 0 || count > MaxRegistered || !ClientObjectHooks.IsReadableSpan(arr, count * IntPtr.Size)) return;
        for (int i = 0; i < count; i++)
        {
            IntPtr e = Marshal.ReadIntPtr(arr, i * IntPtr.Size);
            if (e == IntPtr.Zero) continue;
            int t = RetailToolbarHooks.TypeOf(e);
            for (int h = 0; h < Hosts.Length; h++)
                if (t == Hosts[h].Type && !Valid(h)) _found[h] = e;
        }
        if (!_searchLogged)
        {
            _searchLogged = true;
            int n = 0;
            for (int h = 0; h < Hosts.Length; h++) if (Valid(h)) n++;
            RynthLog.Compat($"AcPanels: {n} panel container(s) among {count} UI elements.");
        }
    }

    private static bool Shows(IntPtr e) =>
        ClientObjectHooks.IsReadableSpan(e, RegionFlagsOffset + 4) && (Marshal.ReadInt32(e, RegionFlagsOffset) & VisibleBit) != 0;

    private static void Read(IntPtr host, int stride, bool names, List<Panel> into)
    {
        if (!ClientObjectHooks.IsReadableSpan(host, CountOffset + 4)) return;
        int n = Marshal.ReadInt32(host, CountOffset);
        IntPtr table = Marshal.ReadIntPtr(host, TableOffset);
        if (n <= 0 || n > MaxPanels || !ClientObjectHooks.IsReadableSpan(table, n * stride)) return;
        bool hostShows = Shows(host);
        for (int i = 0; i < n; i++)
        {
            IntPtr e = Marshal.ReadIntPtr(table, i * stride);
            uint id = unchecked((uint)Marshal.ReadInt32(table, i * stride + 4));
            if (e == IntPtr.Zero || id == 0 || id > 0xFFFF || !ClientObjectHooks.IsReadableSpan(e, ChildHeadOffset + 4)) continue;
            into.Add(new Panel(id, names ? NameOf(e, 0) : string.Empty, hostShows && Shows(e)));
        }
    }

    /// <summary>The element's class as AC names it, else the named classes inside it ("gmAllegianceUI+gmFellowshipUI").</summary>
    private static string NameOf(IntPtr e, int depth)
    {
        int t = RetailToolbarHooks.TypeOf(e);
        if (ClassNames.TryGetValue(t, out string? name)) return name;
        var inside = new List<string>();
        int budget = 2000;   // a frame around a list of hundreds (a contracts page, a chest) must not cost much
        Collect(e, 0, inside, ref budget);
        return inside.Count > 0 ? string.Join("+", inside) : $"0x{t:X8}";
    }

    private static void Collect(IntPtr e, int depth, List<string> into, ref int budget)
    {
        if (depth > 3 || into.Count >= 4 || --budget <= 0 || !ClientObjectHooks.IsReadableSpan(e, ChildHeadOffset + 4) || Marshal.ReadInt32(e, ChildCountOffset) <= 0) return;
        IntPtr head = Marshal.ReadIntPtr(e, ChildHeadOffset);
        IntPtr node = head == IntPtr.Zero ? IntPtr.Zero : head - 8;
        for (int k = 0; node != IntPtr.Zero && k < 64; k++)
        {
            if (!ClientObjectHooks.IsReadableSpan(node, 0x14)) break;
            IntPtr child = Marshal.ReadIntPtr(node, 0x10);
            if (child != IntPtr.Zero)
            {
                if (ClassNames.TryGetValue(RetailToolbarHooks.TypeOf(child), out string? n)) { if (!into.Contains(n)) into.Add(n); }
                else Collect(child, depth + 1, into, ref budget);
                if (budget <= 0) return;
            }
            IntPtr next = Marshal.ReadIntPtr(node, 8);
            node = next == IntPtr.Zero ? IntPtr.Zero : next - 8;
        }
    }

    private static List<Panel> _cached = new();
    private static long _cachedMs = long.MinValue / 2;

    /// <summary>1 open, 0 closed, -1 not one of AC's panels. AC's main thread; read at most 5 times a second.</summary>
    public static int State(uint id)
    {
        long now = Environment.TickCount64;
        if (now - _cachedMs > 200)
        {
            _cached = List();
            _cachedMs = now;
        }
        foreach (Panel p in _cached)
            if (p.Id == id) return p.Open ? 1 : 0;
        return -1;
    }

    // ── AC's loot window, read only (the Rynth loot window covers it) ────────
    //
    // gmExternalContainerUI (0x1000000D) is AC's loot window: an entry in one of the panel containers
    // above (the floaty env container, or the docked one), itself or inside a frame. This only READS
    // it: where it is and whether it shows. Nothing here hides, closes or moves it, and no notice is
    // sent: its SetVisible override (0x004CCB40) uses the container it holds when it is hidden, and a
    // use of a container you are viewing closes it on the server (LootWindowCloseProbe's finding), so
    // the Rynth loot window draws over it instead (LootWindowModel).

    private const int ExternalContainerType = 0x1000000D;
    private static readonly byte?[] GetSurfaceBoxPattern =
    [
        // UIElement::GetSurfaceBox(Box2D*): 'test byte ptr [ecx+0x556], 1' (RadarHooks resolves the same).
        0xF6, 0x81, 0x56, 0x05, 0x00, 0x00, 0x01,
        0x74, 0x11, 0x56, 0x8B, 0x74, 0x24, 0x08, 0x56,
        0xE8, null, null, null, null,
        0x8B, 0xC6, 0x5E, 0xC2, 0x04, 0x00
    ];
    private static IntPtr _getSurfaceBox;

    // Where AC's loot window was found: container slot, the table entry, and the gmExternalContainerUI
    // (the entry itself, or a child of it).
    private static int _lootHost = -1;
    private static IntPtr _lootEntry, _lootInner;
    private static long _nextLootFindMs;
    private static bool _lootFoundLogged, _lootMissLogged;

    /// <summary>AC's loot window: not found, found but not showing, or showing at a box.</summary>
    public enum LootWindowSeen : byte { NotFound, Hidden, Shown }

    /// <summary>The box can be read (UIElement::GetSurfaceBox resolved).</summary>
    public static bool CanReadBoxes => _getSurfaceBox != IntPtr.Zero;

    /// <summary>
    /// Whether AC's own loot window shows, and where (client pixels, x1/y1 exclusive): the panel container
    /// it shows in when it is that container's current panel (its frame and title with it), else its own
    /// box. Read only. AC's main thread.
    /// </summary>
    public static LootWindowSeen ReadLootWindow(out int x0, out int y0, out int x1, out int y1)
    {
        x0 = y0 = x1 = y1 = 0;
        if (!UiFlowHooks.InWorldOrUnknown || UiFlowHooks.ClientCleanupStarted) return LootWindowSeen.NotFound;
        using var probe = MemoryProbe.BeginWalk();
        if (!LootCacheValid())
        {
            long now = Environment.TickCount64;
            if (now < _nextLootFindMs) return LootWindowSeen.NotFound;
            _nextLootFindMs = now + 3000;   // a bounded walk of the containers' tables: rarely
            if (!FindLootWindow()) return LootWindowSeen.NotFound;
        }
        IntPtr host = _found[_lootHost];
        if (!Shows(host) || !Shows(_lootEntry) || !Shows(_lootInner)) return LootWindowSeen.Hidden;
        if (_getSurfaceBox == IntPtr.Zero) return LootWindowSeen.Shown;
        IntPtr boxOf = ClientObjectHooks.IsReadableSpan(host, CurrentOffset + 4) && Marshal.ReadIntPtr(host, CurrentOffset) == _lootEntry
            ? host : _lootEntry;
        int* box = stackalloc int[4];
        box[0] = box[1] = box[2] = box[3] = 0;
        try { ((delegate* unmanaged[Thiscall]<IntPtr, int*, int*>)_getSurfaceBox)(boxOf, box); }
        catch { return LootWindowSeen.Shown; }
        x0 = box[0]; y0 = box[1]; x1 = box[2]; y1 = box[3];
        return LootWindowSeen.Shown;
    }

    /// <summary>AC's loot window element (gmExternalContainerUI), or zero while it isn't found. AC's main thread.</summary>
    internal static IntPtr LootWindowElement()
    {
        if (!UiFlowHooks.InWorldOrUnknown || UiFlowHooks.ClientCleanupStarted) return IntPtr.Zero;
        using var probe = MemoryProbe.BeginWalk();
        if (!LootCacheValid())
        {
            long now = Environment.TickCount64;
            if (now < _nextLootFindMs) return IntPtr.Zero;
            _nextLootFindMs = now + 3000;
            if (!FindLootWindow()) return IntPtr.Zero;
        }
        return _lootInner;
    }

    private static bool LootCacheValid()
    {
        if (_lootHost < 0 || _lootEntry == IntPtr.Zero || _lootInner == IntPtr.Zero || !Valid(_lootHost)) return false;
        if (RetailToolbarHooks.TypeOf(_lootInner) != ExternalContainerType) return false;
        // Still one of that container's entries.
        if (!TryTable(_found[_lootHost], Hosts[_lootHost].Stride, out IntPtr table, out int n)) return false;
        for (int i = 0; i < n; i++)
            if (Marshal.ReadIntPtr(table, i * Hosts[_lootHost].Stride) == _lootEntry) return true;
        return false;
    }

    private static bool FindLootWindow()
    {
        _lootHost = -1;
        _lootEntry = _lootInner = IntPtr.Zero;
        bool any = false;
        for (int h = 0; h < Hosts.Length; h++) any |= Valid(h);
        if (!any) Find();
        for (int h = 0; h < Hosts.Length; h++)
        {
            if (!Valid(h) || !TryTable(_found[h], Hosts[h].Stride, out IntPtr table, out int n)) continue;
            for (int i = 0; i < n; i++)
            {
                IntPtr e = Marshal.ReadIntPtr(table, i * Hosts[h].Stride);
                if (e == IntPtr.Zero || !ClientObjectHooks.IsReadableSpan(e, ChildHeadOffset + 4)) continue;
                int budget = 2000;
                IntPtr inner = RetailToolbarHooks.TypeOf(e) == ExternalContainerType ? e : FindInside(e, 0, ref budget);
                if (inner == IntPtr.Zero) continue;
                _lootHost = h;
                _lootEntry = e;
                _lootInner = inner;
                if (!_lootFoundLogged)
                {
                    _lootFoundLogged = true;
                    uint id = unchecked((uint)Marshal.ReadInt32(table, i * Hosts[h].Stride + 4));
                    RynthLog.Compat($"AcPanels: AC's loot window is panel {id} in container 0x{Hosts[h].Type:X8} " +
                                    $"({(inner == e ? "the entry itself" : "inside a frame")}); box readable={CanReadBoxes}.");
                }
                return true;
            }
        }
        if (!_lootMissLogged)
        {
            _lootMissLogged = true;
            RynthLog.Compat("AcPanels: AC's loot window (gmExternalContainerUI) is in no panel container yet.");
        }
        return false;
    }

    /// <summary>A gmExternalContainerUI among <paramref name="e"/>'s children (bounded, like <see cref="Collect"/>), or zero.</summary>
    private static IntPtr FindInside(IntPtr e, int depth, ref int budget)
    {
        if (depth > 3 || --budget <= 0 || !ClientObjectHooks.IsReadableSpan(e, ChildHeadOffset + 4) || Marshal.ReadInt32(e, ChildCountOffset) <= 0)
            return IntPtr.Zero;
        IntPtr head = Marshal.ReadIntPtr(e, ChildHeadOffset);
        IntPtr node = head == IntPtr.Zero ? IntPtr.Zero : head - 8;
        for (int k = 0; node != IntPtr.Zero && k < 64; k++)
        {
            if (!ClientObjectHooks.IsReadableSpan(node, 0x14)) break;
            IntPtr child = Marshal.ReadIntPtr(node, 0x10);
            if (child != IntPtr.Zero)
            {
                if (RetailToolbarHooks.TypeOf(child) == ExternalContainerType) return child;
                IntPtr deeper = FindInside(child, depth + 1, ref budget);
                if (deeper != IntPtr.Zero) return deeper;
                if (budget <= 0) return IntPtr.Zero;
            }
            IntPtr next = Marshal.ReadIntPtr(node, 8);
            node = next == IntPtr.Zero ? IntPtr.Zero : next - 8;
        }
        return IntPtr.Zero;
    }

    // ── Opening and closing (queued, game thread) ────────────────────────────

    /// <summary>What to do with a panel: open it, close it, or the other of what it is now.</summary>
    public enum Op { Toggle = 0, Open = 1, Close = 2 }

    private readonly record struct Request(uint Id, Op Op, long QueuedMs);

    private static readonly ConcurrentQueue<Request> Requests = new();

    /// <summary>Queues a panel to open, close or toggle (by its id, <see cref="List"/>). Any thread.</summary>
    public static bool Enqueue(uint id, Op op)
    {
        if (!CanToggle || id == 0 || id > 0xFFFF || Requests.Count >= 8) return false;
        Requests.Enqueue(new Request(id, op, Environment.TickCount64));
        return true;
    }

    /// <summary>Game thread, after AC's tick.</summary>
    public static void Drain()
    {
        if (!Pressed.IsEmpty) RunPressed();
        if (Requests.IsEmpty) return;
        long now = Environment.TickCount64;
        // Not held between worlds: a panel opens and closes in portal space as with AC's own keys
        // (held, a click there or just after landing was dropped; Tom 2026-10-23).
        while (Requests.TryDequeue(out Request r))
        {
            if (now - r.QueuedMs > 3000) continue;
            try
            {
                bool open = r.Op == Op.Open;
                if (r.Op == Op.Toggle)
                {
                    List<Panel> all = List();
                    int at = all.FindIndex(x => x.Id == r.Id);
                    if (at < 0) { RynthLog.Compat($"AcPanels: no panel {r.Id}."); continue; }
                    open = !all[at].Open;
                }
                // RynthCore's own buttons and keys for a claimed panel (the corner strip's Character button)
                // do what AC's do: the plugin's window, never AC's (Tom 2026-11-07: AC's "flashes when clicked").
                if (open && Replacements.TryGetValue(r.Id, out string? command))
                {
                    RynthLog.Compat($"AcPanels: panel {r.Id} asked open by RynthCore - runs {command}.");
                    RunClaim(r.Id, command);
                    continue;
                }
                Send(r.Id, open);
            }
            catch (Exception ex)
            {
                RynthLog.Compat($"AcPanels: panel {r.Id} threw {ex.GetType().Name}: {ex.Message}");
            }
        }
    }

    public static void Reset()
    {
        while (Requests.TryDequeue(out _)) { }
        while (Pressed.TryDequeue(out _)) { }
        Array.Clear(_found);
        _lootHost = -1;
        _lootEntry = _lootInner = IntPtr.Zero;
    }
}
