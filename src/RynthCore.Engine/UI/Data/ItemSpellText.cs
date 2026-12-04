// ============================================================================
//  RynthCore.Engine - UI/Data/ItemSpellText.cs
//
//  An item's appraised spell list, split in two: the item's own spells and the
//  spells cast on it (#rynth-issues 2026-12-01 "banes on items showing up as
//  spells in quick view": a Baggy Shirt worn under armor listed Impenetrability VI
//  and seven Bane VI spells, the player's own armor buffs, as if they were the
//  shirt's). ACE puts an item's active enchantments in the appraisal's spell book
//  with the high bit set (AppraiseInfo EnchantmentMask 0x80000000); AC's client
//  keeps the ids as sent. Pure: no AC memory, so tools\SpellBarTests compiles it.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Text;

namespace RynthCore.Engine.UI.Data;

internal static class ItemSpellText
{
    /// <summary>ACE's flag on a spell-book id that is an enchantment cast on the item, not one of its spells.</summary>
    public const uint CastOnItemFlag = 0x80000000;

    /// <summary>An appraisal spell id that is an enchantment cast on the item (a buff), not the item's own spell.</summary>
    public static bool IsCastOnItem(uint id) => (id & CastOnItemFlag) != 0;

    /// <summary>The spell id without its flags (the layer can ride in the high word).</summary>
    public static uint SpellId(uint id) => id & 0xFFFF;

    /// <summary>
    /// The tooltip lines for the first <paramref name="count"/> ids: "Spells: a, b" for the item's own,
    /// "Buffs on it: c, d" for the ones cast on it. A spell id appears once per line. No line for an empty half.
    /// </summary>
    public static List<string> Lines(uint[] ids, int count, Func<uint, string> name)
    {
        var own = new List<string>();
        var cast = new List<string>();
        var seenOwn = new HashSet<uint>();
        var seenCast = new HashSet<uint>();
        int n = Math.Min(Math.Max(count, 0), ids.Length);
        for (int i = 0; i < n; i++)
        {
            uint sid = SpellId(ids[i]);
            if (sid == 0) continue;
            if (IsCastOnItem(ids[i])) { if (seenCast.Add(sid)) cast.Add(name(sid)); }
            else if (seenOwn.Add(sid)) own.Add(name(sid));
        }
        var lines = new List<string>(2);
        if (own.Count > 0) lines.Add(Join("Spells: ", own));
        if (cast.Count > 0) lines.Add(Join("Buffs on it: ", cast));
        return lines;
    }

    private static string Join(string head, List<string> names)
    {
        var sb = new StringBuilder(head);
        for (int i = 0; i < names.Count; i++)
        {
            if (i > 0) sb.Append(", ");
            sb.Append(names[i]);
        }
        return sb.ToString();
    }
}
