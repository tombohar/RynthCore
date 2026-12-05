using System.Collections.Generic;

namespace RynthCore.Engine.Compatibility;

/// <summary>
/// The rules <see cref="EquipmentTracker"/> applies to its record (item -> EquipMask), apart from the
/// hooks and the file so they can be tested offline (tools/EquipmentTrackerTests).
///
/// An item leaves the record when the server takes it off (a contain or drop message) and also when
/// it goes away while on: the server deletes it (0xF747 ObjectDelete) or takes it out of the
/// inventory (0x0024 InventoryRemoveObject), as with an arrow stack shot to nothing. Those had no
/// rule, so every used-up stack stayed "in the ammo slot" for the rest of the session; after 38 h of
/// archery the record had more entries than a plugin reads, the stack really on was cut off, and
/// crafting and combat took turns taking the arrows off and putting them back
/// (R-20261203-043816-51ab). Whatever message a server sends for that, the next wield settles it:
/// an equip slot holds one item, so a wield drops anything else the record has in its slots.
/// </summary>
internal static class WieldedRecord
{
    /// <summary>
    /// A WieldObject: <paramref name="item"/> is on at <paramref name="location"/> (0 = not on). Any
    /// other item recorded in one of those slots is gone. Returns the items dropped that way, or null.
    /// </summary>
    public static List<uint>? Wield(Dictionary<uint, uint> record, uint item, uint location)
    {
        if (location == 0) { record.Remove(item); return null; }
        List<uint>? displaced = null;
        foreach (var kv in record)
            if (kv.Key != item && (kv.Value & location) != 0)
                (displaced ??= new List<uint>()).Add(kv.Key);
        if (displaced != null)
            foreach (uint id in displaced) record.Remove(id);
        record[item] = location;
        return displaced;
    }

    /// <summary>The item left (contained, dropped, deleted, removed from the inventory). True when it was on.</summary>
    public static bool Gone(Dictionary<uint, uint> record, uint item) => record.Remove(item);
}
