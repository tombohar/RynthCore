// ============================================================================
//  RynthCore.Engine - Compatibility/AcSpellFavorites.cs
//
//  The player's AC spell favourites: the eight tabs of AC's spell bar, read
//  from the client's own lists (PlayerModule, CPlayerSystem + 0x34, the same
//  object AcShortcuts reads the shortcut slots from; layout in
//  UI/Data/SpellBarModel.cs). They are what the login PlayerDescription sent
//  and what AC's spell bar shows and edits, so a spell added, moved or removed
//  on AC's bar shows here at the next read.
//
//  Read on AC's game thread after its tick (GameTickHooks, beside
//  AcShortcuts.ReadTick), 4 times a second, and only while something wants
//  them (the Rynth spell bar is open, or /rc spellbar asked): nothing is read
//  for a player who doesn't use it. Memory reads only, each one checked
//  (ClientObjectHooks.IsReadableSpan); a list is walked at most 128 nodes and
//  never round a loop (SpellBarModel.ReadList). The result is an immutable
//  snapshot any thread reads.
// ============================================================================

using System;
using System.Runtime.InteropServices;
using RynthCore.Engine.UI.Data;

namespace RynthCore.Engine.Compatibility;

internal static class AcSpellFavorites
{
    private const int PlayerModuleOffset = 0x34, FirstListOffset = 0x08, ListSize = 0x10;
    private const int ListHeadOffset = 0x04, ListCountOffset = 0x0C;
    private const int NodeSpellOffset = 0x00, NodeNextOffset = 0x04, NodeSize = 0x0C;

    private static volatile uint[][]? _tabs;
    private static volatile int _version;
    private static long _nextReadMs, _wantedUntilMs;

    /// <summary>The eight tabs as last read (null: nothing read yet, or out of the world). Any thread.</summary>
    public static uint[][]? Tabs => _tabs;

    /// <summary>Goes up whenever the tabs read differently. Any thread.</summary>
    public static int Version => _version;

    /// <summary>Keep reading for the next 2 s (the Rynth spell bar calls this while it draws). Any thread.</summary>
    public static void Want() => _wantedUntilMs = Environment.TickCount64 + 2000;

    /// <summary>Game thread, after AC's tick: the lists again, 4 times a second, while wanted.</summary>
    public static void ReadTick()
    {
        long now = Environment.TickCount64;
        if (now < _nextReadMs || now >= _wantedUntilMs) return;
        _nextReadMs = now + 250;
        ReadNow();
    }

    /// <summary>Reads the lists now (AC's main thread only; anywhere else it does nothing). True when read.</summary>
    public static bool ReadNow()
    {
        if (!MainThreadGuard.IsOnMainThread()) return false;
        if (!LoginLifecycleHooks.HasObservedLoginComplete) { Publish(null); return false; }
        uint[][]? read;
        using (MemoryProbe.BeginWalk())
            read = Read();
        if (read == null) return false;
        Publish(read);
        return true;
    }

    private static void Publish(uint[][]? read)
    {
        if (SpellBarModel.Same(_tabs, read)) return;
        _tabs = read;
        _version++;
    }

    private static uint[][]? Read()
    {
        IntPtr ps = CharacterManagementHooks.PlayerSystemOnMainThread();
        if (ps == IntPtr.Zero) return null;
        IntPtr module = ps + PlayerModuleOffset;
        int span = FirstListOffset + SpellBarModel.TabCount * ListSize;
        if (!ClientObjectHooks.IsReadableSpan(module, span)) return null;
        var tabs = new uint[SpellBarModel.TabCount][];
        for (int t = 0; t < SpellBarModel.TabCount; t++)
        {
            IntPtr list = module + FirstListOffset + t * ListSize;
            uint head = unchecked((uint)Marshal.ReadInt32(list, ListHeadOffset));
            int count = Marshal.ReadInt32(list, ListCountOffset);
            tabs[t] = SpellBarModel.ReadList(head, count, ReadNode);
        }
        return tabs;
    }

    private static SpellBarModel.Node ReadNode(uint address)
    {
        var p = new IntPtr(unchecked((int)address));
        if (!ClientObjectHooks.IsReadableSpan(p, NodeSize)) return new SpellBarModel.Node(false, 0, 0);
        return new SpellBarModel.Node(true, unchecked((uint)Marshal.ReadInt32(p, NodeSpellOffset)),
            unchecked((uint)Marshal.ReadInt32(p, NodeNextOffset)));
    }

    /// <summary>Logout / relog: nothing of the old character shown.</summary>
    public static void Reset()
    {
        _tabs = null;
        _version++;
        _nextReadMs = 0;
    }
}
