// ============================================================================
//  RynthCore.Engine - Compatibility/GroundContentsRelease.cs
//
//  An item the server puts into one of the player's packs straight out of an open corpse or
//  chest is taken off that container's contents list in the client, as AC's own pickup does.
//
//  Why (2026-12-01, a DreamWeave hunt): loot sent straight into a side pack by the raw 0x19
//  PutItemInContainer move landed on the server, and the client listed it in the pack, but it
//  deleted the item about 25 s after the corpse closed. The server kept it, so the side packs
//  filled up out of sight: the player could put nothing into them, every pickup aimed at them
//  was refused, and the loot only came back with a relog. On the local test server: the item
//  was listed right after the pickup and gone 25.3 s after the corpse closed.
//
//  How the client gets there (acclient.exe):
//    * A viewed container keeps its contents in ACCWeenieObject+0x50: an object with two IDLists,
//      items at +0x0C and containers at +0x24 (built by ACCObjectMaint::ViewObjectContents
//      @0x005596B0 from the server's ViewContents).
//    * When the ground container closes, ClientUISystem::SetGroundContainer @0x005652B0 calls
//      0x0058D7D0 on the old container, which hands every id still in those lists to
//      CObjectMaint's destroy queue (0x00509A40: now + 25 s). No ownership check.
//    * The server's InventoryPutObjInContainer (game event 0x0022) runs 0x0058E9E0 on the item:
//      it takes the item off its OLD container's list (0x0058DBA0 on the container named by the
//      item's container field) and adds it to the new one's. ACE sends a property update that
//      sets the item's container field to the new pack just before that event, so the old
//      container it finds is the pack, and the corpse keeps listing the item.
//    * AC's own pickup takes the item off the ground container's list itself before it sends the
//      move (its UI moves the icon at once), so it never hit this. The raw packet skips that.
//
//  What this does: the engine notes the foreign containers being viewed (a corpse, a chest:
//  ViewObjectContents / StopViewingObjectContents), and after AC's own handler for a 0x0022 that
//  puts an item into the player's main pack or one of its packs, takes that item off any of their
//  lists that still holds it, with AC's own 0x0058DBA0 (which also tells the UI). Main thread only.
//  An item no list still holds (every pickup AC sends itself) is left alone.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace RynthCore.Engine.Compatibility;

internal static class GroundContentsRelease
{
    // ACCWeenieObject::RemoveFromContents-like: thiscall (ecx = container weenie, [esp+4] = item
    // weenie), ret 4. Takes the item's id off the container's viewed contents (items or
    // containers list, by the item's kind) and notifies the UI. A no-op when the container has
    // no viewed contents. Unique in acclient.exe (first 24 bytes, checked 2026-12-01).
    private const int RemoveFromContentsVa = 0x0058DBA0;
    private static readonly byte?[] RemoveFromContentsPattern =
    [
        0x8B, 0x44, 0x24, 0x04, 0x85, 0xC0, 0x57, 0x8B, 0xF9, 0x74, 0x48, 0x8B,
        0x57, 0x50, 0x85, 0xD2, 0x74, 0x41, 0x53, 0xF7, 0x80, 0x00, 0x01, 0x00
    ];

    [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
    private delegate void RemoveFromContentsDelegate(IntPtr containerWeenie, IntPtr itemWeenie);

    private const int WeenieContentsOffset = 0x50;      // ACCWeenieObject: its viewed contents, or 0
    private const int ContentsItemsOffset = 0x0C;       // IDList of items
    private const int ContentsContainersOffset = 0x24;  // IDList of containers
    private const int IdListHeadOffset = 0x04;          // first node
    private const int IdListCountOffset = 0x10;         // number of ids
    private const int IdNodeNextOffset = 0x08;          // node: [+0] id, [+8] next
    private const int MaxListWalk = 4096;
    private const int MaxViewed = 16;

    private static RemoveFromContentsDelegate? _removeFromContents;
    private static bool _initTried;
    private static int _released;

    // Foreign containers (not the player, not a pack the player carries) the client is viewing
    // now: usually the one open corpse or chest. AC's main thread only.
    private static readonly List<uint> _viewed = new(MaxViewed);

    public static bool IsReady => _removeFromContents != null;
    public static int Released => _released;

    public static void Initialize()
    {
        if (_initTried) return;
        _initTried = true;
        if (!AcClientModule.TryReadTextSection(out AcClientTextSection text))
            return;
        HookResolver.ResolveResult r = HookResolver.Resolve(text, "GroundContents.RemoveFromContents",
            RemoveFromContentsPattern, RemoveFromContentsVa);
        if (r.Success)
            _removeFromContents = Marshal.GetDelegateForFunctionPointer<RemoveFromContentsDelegate>(r.Address);
        else
            RynthLog.Compat("Compat: ground contents release unavailable (RemoveFromContents unresolved); loot put straight into a side pack can vanish from the client 25 s after its container closes.");
    }

    /// <summary>The client now views <paramref name="containerId"/>'s contents (AC's main thread).</summary>
    public static void OnViewContents(uint containerId)
    {
        if (containerId == 0 || IsPlayersOwn(containerId)) return;
        if (_viewed.Contains(containerId)) return;
        if (_viewed.Count >= MaxViewed) _viewed.RemoveAt(0);
        _viewed.Add(containerId);
    }

    /// <summary>The client stopped viewing <paramref name="containerId"/> (AC's main thread).</summary>
    public static void OnStopViewing(uint containerId) => _viewed.Remove(containerId);

    /// <summary>
    /// After AC's own handler for InventoryPutObjInContainer (game event 0x0022): when
    /// <paramref name="containerId"/> is the player or a pack the player carries, takes
    /// <paramref name="itemId"/> off every viewed foreign container's contents that still lists it.
    /// </summary>
    public static void OnPutInContainer(uint itemId, uint containerId)
    {
        if (_viewed.Count == 0 || itemId == 0 || containerId == 0) return;
        if (!MainThreadGuard.IsOnMainThread()) return;
        Initialize();
        if (_removeFromContents == null) return;
        uint player = ClientHelperHooks.GetPlayerId();
        if (player == 0) return;
        if (containerId != player && !IsPackOf(containerId, player)) return;

        IntPtr itemWeenie = IntPtr.Zero;
        foreach (uint groundId in _viewed.ToArray())
        {
            if (groundId == containerId || IsPlayersOwn(groundId)) continue;
            IntPtr groundWeenie = ClientObjectHooks.GetWeenieObjectOnMainThread(groundId);
            if (groundWeenie == IntPtr.Zero || !MemoryProbe.IsAccessible(groundWeenie + WeenieContentsOffset, 4)) continue;
            IntPtr contents = Marshal.ReadIntPtr(groundWeenie + WeenieContentsOffset);
            if (contents == IntPtr.Zero) continue;
            if (!IdListHolds(contents + ContentsItemsOffset, itemId) && !IdListHolds(contents + ContentsContainersOffset, itemId))
                continue;

            if (itemWeenie == IntPtr.Zero)
                itemWeenie = ClientObjectHooks.GetWeenieObjectOnMainThread(itemId);
            if (itemWeenie == IntPtr.Zero) return;
            _removeFromContents(groundWeenie, itemWeenie);
            _released++;
            bool still = IdListHolds(contents + ContentsItemsOffset, itemId) || IdListHolds(contents + ContentsContainersOffset, itemId);
            RynthLog.Compat($"Inventory: 0x{itemId:X8} was still listed in 0x{groundId:X8}'s contents after the server put it into 0x{containerId:X8}; " +
                (still ? "taking it off that list FAILED (the client will delete it 25 s after the container closes)."
                       : "taken off that list (the client deletes what is left there 25 s after the container closes)."));
        }
    }

    /// <summary>True when <paramref name="containerId"/> is the player or a pack in the player's main pack.</summary>
    private static bool IsPlayersOwn(uint containerId)
    {
        uint player = ClientHelperHooks.GetPlayerId();
        return player != 0 && (containerId == player || IsPackOf(containerId, player));
    }

    private static bool IsPackOf(uint containerId, uint player) =>
        ClientObjectHooks.TryGetObjectOwnershipInfo(containerId, out uint parent, out _, out _) && parent == player;

    /// <summary>The client IDList at <paramref name="list"/> holds <paramref name="id"/> (AC's 0x005AEC50, read in place).</summary>
    private static bool IdListHolds(IntPtr list, uint id)
    {
        if (!MemoryProbe.IsAccessible(list, IdListCountOffset + 4)) return false;
        int count = Marshal.ReadInt32(list + IdListCountOffset);
        IntPtr node = Marshal.ReadIntPtr(list + IdListHeadOffset);
        for (int i = 0; i < count && i < MaxListWalk && node != IntPtr.Zero; i++)
        {
            if (!MemoryProbe.IsAccessible(node, IdNodeNextOffset + 4)) return false;
            if (unchecked((uint)Marshal.ReadInt32(node)) == id) return true;
            node = Marshal.ReadIntPtr(node + IdNodeNextOffset);
        }
        return false;
    }
}
