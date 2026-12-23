// ============================================================================
//  RynthCore.Engine - Compatibility/ContainerModel.cs
//  What the house storage open on the ground holds (a house's storage chest, a
//  vault: InventoryModel.OpenChestId; not a dungeon chest or a corpse): the
//  data of the Chest window, the Inventory window's second
//  copy (InventoryFace in its chest mode). Read on InventoryModel's main-thread
//  tick, right after the Inventory's own capture, with the same item reads
//  (InventoryModel.MakeItem), and published as an InventoryView so the copy draws
//  it as it draws your packs: PlayerId is the container, Packs[0] its main
//  contents (IsMain), then its own packs (a vault holds packs like a character).
//  Published immutable: the main thread writes, any thread reads.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;

namespace RynthCore.Engine.Compatibility;

internal static class ContainerModel
{
    private static InventoryView? _current;
    private static readonly Dictionary<uint, InventoryItem> _items = new(256);
    private static readonly uint[] _ids = new uint[512];

    /// <summary>The open house storage (PlayerId is the container), or null when none is open.</summary>
    public static InventoryView? Current => Volatile.Read(ref _current);

    /// <summary>Main thread (InventoryModel's tick): reads the open house storage and its packs.</summary>
    internal static void Capture(uint player)
    {
        uint id = player == 0 ? 0 : InventoryModel.OpenChestId(player);
        if (id == 0)
        {
            if (_current != null)
            {
                _items.Clear();
                Volatile.Write(ref _current, null);
            }
            return;
        }

        string name = ClientObjectHooks.TryGetObjectName(id, out string n) && n.Length > 0 ? n : "Chest";
        var seen = new HashSet<uint>();
        List<InventoryItem> main = Read(id, seen);
        var packs = new List<InventoryPack> { Pack(id, name, main, CapacityOf(id), isMain: true) };
        foreach (InventoryItem it in main)
            if (it.IsPack) packs.Add(Pack(it.Id, it.Name, Read(it.Id, seen), it.ItemsCapacity, isMain: false));
        int count = 0;
        foreach (InventoryPack p in packs) count += p.Items.Length;

        var view = new InventoryView
        {
            PlayerId = id, PlayerName = name, Packs = packs.ToArray(), ItemCount = count,
            ItemCountText = count.ToString(CultureInfo.InvariantCulture),
        };
        if (_items.Count > seen.Count)
        {
            var gone = new List<uint>();
            foreach (uint k in _items.Keys) if (!seen.Contains(k)) gone.Add(k);
            foreach (uint k in gone) _items.Remove(k);
        }
        Volatile.Write(ref _current, view);
    }

    /// <summary>Main thread: the open house storage or one of its packs (items go in and out there).</summary>
    internal static bool InOpenChest(uint container, uint player)
    {
        uint chest = InventoryModel.OpenChestId(player);
        if (chest == 0 || container == 0) return false;
        return container == chest
            || (ClientObjectHooks.TryReadItemFields(container, out ClientObjectHooks.ItemPwdFields f) && f.Container == chest);
    }

    /// <summary>The items whose container is <paramref name="container"/> (not what it wields), as the Inventory makes them.</summary>
    private static List<InventoryItem> Read(uint container, HashSet<uint> seen)
    {
        int count = ClientObjectHooks.CollectOwnedIdsFromSnapshot(container, _ids);
        var list = new List<InventoryItem>(count);
        for (int i = 0; i < count; i++)
        {
            uint id = _ids[i];
            if (!ClientObjectHooks.TryReadItemFields(id, out ClientObjectHooks.ItemPwdFields f) || f.Container != container) continue;
            if (!seen.Add(id)) continue;
            _items.TryGetValue(id, out InventoryItem? old);
            InventoryItem it = InventoryModel.MakeItem(id, f, old);
            _items[id] = it;
            list.Add(it);
        }
        return list;
    }

    private static int CapacityOf(uint id) =>
        ClientObjectHooks.TryReadItemFields(id, out ClientObjectHooks.ItemPwdFields f) && f.ItemsCapacity > 0 ? f.ItemsCapacity : 0;

    private static InventoryPack Pack(uint id, string name, List<InventoryItem> items, int capacity, bool isMain)
    {
        int used = 0;
        foreach (InventoryItem it in items) if (!it.RequiresPackSlot) used++;
        string u = used.ToString(CultureInfo.InvariantCulture);
        return new InventoryPack
        {
            Id = id, Name = name, Capacity = capacity, IsMain = isMain, Items = items.ToArray(), Used = used,
            FillText = capacity > 0 ? u + "/" + capacity.ToString(CultureInfo.InvariantCulture) : u,
        };
    }
}
