// ============================================================================
//  RynthCore.Engine - UI/Data/WeaponSpecialsText.cs
//  The item tooltip's lines the appraisal's numbers don't say in words: salvage's
//  material, and a weapon's imbues and slayer. From RynthCore PR 6.
//  Pure: no AC memory, so tools\SpellBarTests compiles it.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace RynthCore.Engine.UI.Data;

internal static class WeaponSpecialsText
{
    /// <summary>ItemType melee weapon | missile weapon | caster.</summary>
    public const uint WeaponTypeMask = 0x1 | 0x100 | 0x8000;

    // ImbuedEffectType bits, in the order the appraisal lists them; Keys find the strength's line.
    private static readonly (int Bit, string Name, string Keys)[] Imbues =
    {
        (0x0001, "Critical Strike", "Critical Strike"), (0x0002, "Crippling Blow", "Crippling Blow"),
        (0x0004, "Armor Rending", "Armor Rending"), (0x0008, "Slash Rending", "Slash"),
        (0x0010, "Pierce Rending", "Pierc"), (0x0020, "Bludgeon Rending", "Bludg"),
        (0x0040, "Acid Rending", "Acid"), (0x0080, "Cold Rending", "Cold|Frost"),
        (0x0100, "Lightning Rending", "Electric|Lightning"), (0x0200, "Fire Rending", "Fire"),
        (0x4000, "Nether Rending", "Nether"), (0x0400, "Melee Defense imbue", ""),
        (0x0800, "Missile Defense imbue", ""), (0x1000, "Magic Defense imbue", ""),
        (0x2000, "Spellbook (Hematited)", ""),
    };

    // "- Fire Rending: +176% Dmg", "- Armor Rending: 12.5% Ignored", "- Crippling Blow: 2.5x Crit Dmg".
    private static readonly Regex DetailLine = new(
        @"^\s*-\s*(?<name>[A-Za-z' ]+?)\s*:\s*(?<value>[+-]?[\d.,]+\s?[%x])",
        RegexOptions.Multiline | RegexOptions.CultureInvariant);

    /// <summary>"Material: Steel", or null when there is none or the item's name already says it.</summary>
    public static string? MaterialLine(string material, string itemName) =>
        material.Length == 0 || itemName.Contains(material, StringComparison.OrdinalIgnoreCase) ? null : "Material: " + material;

    /// <summary>
    /// "Imbues: Armor Rending 16%, Slash Rending +161%", or null. The strengths come from the item's
    /// long description where the server lists them there; without it the names stand alone.
    /// </summary>
    public static string? ImbueLine(int mask, string longDesc)
    {
        if (mask == 0) return null;
        var parts = new List<string>(2);
        foreach (var (bit, name, keys) in Imbues)
        {
            if ((mask & bit) == 0) continue;
            string strength = keys.Length > 0 ? Strength(longDesc, keys) : string.Empty;
            parts.Add(strength.Length > 0 ? name + " " + strength : name);
        }
        return parts.Count > 0 ? "Imbues: " + string.Join(", ", parts) : null;
    }

    /// <summary>"Slayer: Undead", with "(1.5x damage)" when the server sends the bonus.</summary>
    public static string SlayerLine(string creature, double bonus) =>
        bonus > 1 ? $"Slayer: {creature} ({bonus.ToString("0.##", CultureInfo.InvariantCulture)}x damage)" : "Slayer: " + creature;

    private static string Strength(string desc, string keys)
    {
        if (desc.Length == 0) return string.Empty;
        // An elemental key ("Fire") also names damage lines: only its Rending line counts.
        bool rending = keys is not ("Critical Strike" or "Crippling Blow" or "Armor Rending");
        foreach (Match m in DetailLine.Matches(desc))
        {
            string name = m.Groups["name"].Value;
            if (!Array.Exists(keys.Split('|'), k => name.Contains(k, StringComparison.OrdinalIgnoreCase))) continue;
            if (rending && !name.Contains("Rending", StringComparison.OrdinalIgnoreCase)) continue;
            return m.Groups["value"].Value.Replace(" ", "");
        }
        return string.Empty;
    }
}
