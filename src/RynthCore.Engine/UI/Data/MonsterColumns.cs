// ============================================================================
//  RynthCore.Engine - UI/Data/MonsterColumns.cs
//  The columns of the Monsters panel's Full table: their order, headers, widths
//  and where each one is drawn. Monster takes the width the others leave; the
//  others have the design's widths, or the player's (dragged in the header and
//  saved under "Damage3.<key>", PanelColumnStore): an edge trades width between
//  the two columns either side of it (Drag). In a panel too narrow for
//  that, some columns give way (ShrinkOrder); one narrower still scrolls
//  sideways. Right of the last column is a gutter for a row's "...".
//  Compiled into tools\MonsterPanelTests.
// ============================================================================

using System;

namespace RynthCore.Engine.UI.Data;

internal static class MonsterColumns
{
    public const int ColMonster = 0, ColRule = 1, ColPrio = 2, ColHp = 3, ColWeak = 4, ColWeapon = 5, ColElement = 6, ColOffhand = 7,
        ColPet = 8, ColPrefer = 9, ColKills = 10, ColSec = 11, ColDebuffs = 12, ColSpells = 13;
    public const int Count = 14;

    /// <summary>Between two columns, and left of the first.</summary>
    public const float Gap = 8, Pad = 12;
    /// <summary>Right of the last column, and kept at the right edge of what shows of a table that
    /// scrolls: where a row's "..." comes up, over no value.</summary>
    public const float Gutter = 34;
    /// <summary>The narrowest a column can be dragged.</summary>
    public const float MinWidth = 24;

    public static readonly string[] Headers =
        { "Monster", "Rule", "Prio", "HP", "Weak to", "Weapon", "Element", "Offhand", "Pet", "Prefer", "Kills", "Sec/kill", "Debuffs", "Spells" };

    /// <summary>Headers for a column too narrow for the whole word.</summary>
    public static readonly string[] ShortHeaders =
        { "Name", "Rule", "Pri", "HP", "Weak", "Weap", "Elem", "Off", "Pet", "Pref", "Kill", "Sec", "Debuff", "Spell" };

    /// <summary>Monster's is the width it has before any column gives way. The whole table fits a
    /// 1280 panel, 1266 as before (the Element column, 2026-12-08, took its room from Rule, Weapon,
    /// Offhand, Debuffs and Spells).</summary>
    public static readonly float[] DefaultWidths = { 136, 80, 50, 58, 68, 144, 58, 80, 58, 64, 48, 58, 122, 92 };

    /// <summary>The columns that give way in a narrow table, the first first, each down to its width
    /// in <see cref="ShrunkWidths"/> before the next gives anything. With all of them down to that,
    /// the table still fits a 1060 panel (1032, as before the Element column).</summary>
    public static readonly int[] ShrinkOrder = { ColRule, ColMonster, ColWeapon, ColOffhand, ColPet, ColElement, ColPrefer, ColSpells, ColDebuffs };

    /// <summary>The narrowest a column gives way to (0: it never does).</summary>
    public static readonly float[] ShrunkWidths = { 120, 60, 0, 0, 0, 92, 44, 56, 44, 48, 0, 0, 80, 56 };

    /// <summary>Widths are saved by name, not by position, so a saved layout still fits when a column
    /// is put in front of another.</summary>
    public static readonly string[] Keys =
        { "monster", "rule", "prio", "hp", "weak", "weapon", "element", "offhand", "pet", "prefer", "kills", "sec", "debuffs", "spells" };

    private const string Prefix = "Damage3.";

    public static string StoreKey(int column) => Prefix + Keys[column];

    /// <summary>Numbers are set against the column's right edge.</summary>
    public static bool RightAligned(int column) => column is ColPrio or ColHp or ColKills or ColSec;

    /// <summary>Every column's width: the saved one under its key, else its default. Monster's is not
    /// the player's to set: it is always its minimum here. <paramref name="saved"/> is
    /// PanelColumnStore.Get (key, fallback).</summary>
    public static float[] Widths(Func<string, float, float> saved)
    {
        var w = (float[])DefaultWidths.Clone();
        for (int i = ColMonster + 1; i < w.Length; i++) w[i] = Math.Max(MinWidth, saved(StoreKey(i), w[i]));
        return w;
    }

    /// <summary>
    /// A drag of the header edge left of column <paramref name="right"/> by <paramref name="dx"/>
    /// pixels (positive: to the right), as the player sees it: the column left of the edge and the
    /// one right of it trade width, and nothing else moves. The edge right of Monster widens or
    /// narrows the next column, which Monster makes up for, as it takes what the others leave.
    /// Every other column first keeps the width it is drawn at (<paramref name="drawn"/>, from
    /// <see cref="Layout"/>), so a column that gave way in a narrow panel doesn't spring back. A
    /// column never goes below <see cref="MinWidth"/>; the move stops there. Returns whether a
    /// width changed.
    /// </summary>
    public static bool Drag(float[] widths, float[] drawn, int right, float dx)
    {
        if (right <= ColMonster || right >= Count || dx == 0) return false;
        for (int i = ColMonster + 1; i < Count; i++) widths[i] = drawn[i];
        int left = right - 1;
        if (left == ColMonster)
        {
            widths[right] = MathF.Max(MinWidth, drawn[right] - dx);
            return widths[right] != drawn[right];
        }
        dx = MathF.Max(dx, MinWidth - drawn[left]);    // the left column no narrower than that
        dx = MathF.Min(dx, drawn[right] - MinWidth);   // nor the right one
        if (dx == 0) return false;
        widths[left] = drawn[left] + dx;
        widths[right] = drawn[right] - dx;
        return true;
    }

    /// <summary>
    /// Where each column is drawn in <paramref name="room"/> pixels: <paramref name="x"/> its left
    /// edge from the table's, <paramref name="drawn"/> its width. Monster gets what the others leave,
    /// at least <paramref name="widths"/>[0]; where that is too little, the columns of
    /// <see cref="ShrinkOrder"/> give way in turn. Returns the table's width, the gutter included:
    /// <paramref name="room"/>, or more when the columns do not fit in it.
    /// </summary>
    public static float Layout(float[] widths, float room, float[] x, float[] drawn)
    {
        float others = Pad + Gutter + (Count - 1) * Gap;
        for (int i = ColMonster + 1; i < Count; i++) others += widths[i];
        for (int i = 0; i < Count; i++) drawn[i] = widths[i];
        float spare = room - others - widths[ColMonster];
        if (spare >= 0) drawn[ColMonster] = MathF.Max(widths[ColMonster], MathF.Floor(room - others));
        else
        {
            float wanted = MathF.Ceiling(-spare);
            foreach (int i in ShrinkOrder)
            {
                // A column the player made narrower than that stays as it is.
                float gives = MathF.Min(wanted, MathF.Max(0, drawn[i] - ShrunkWidths[i]));
                drawn[i] -= gives;
                wanted -= gives;
                if (wanted <= 0) break;
            }
        }
        float at = Pad;
        for (int i = 0; i < Count; i++)
        {
            x[i] = at;
            at += drawn[i] + Gap;
        }
        return at - Gap + Gutter;
    }
}
