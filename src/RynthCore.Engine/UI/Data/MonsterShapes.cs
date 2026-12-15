// ============================================================================
//  RynthCore.Engine - UI/Data/MonsterShapes.cs
//  The spell shapes of a monster rule as the Monsters panel's Spells column
//  shows them: the words in their fixed order, and what RynthAi casts with them
//  (its CombatManager: PickBaseShape, then the ring, wall and blast overrides).
//  Pure, so tools\MonsterPanelTests compiles it as is.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Globalization;
using Rule = RynthCore.Engine.UI.Panels.MonstersPanel.Rule;

namespace RynthCore.Engine.UI.Data;

/// <summary>RynthAi's settings that decide when a shape takes over: a range (yards, 0 = never)
/// and how many monsters it takes.</summary>
internal readonly record struct ShapeRanges(int Ring, int MinRing, int Wall, int MinWall, int Blast, int MinBlast);

internal static class MonsterShapes
{
    /// <summary>The shapes in the order shown: the base shapes as RynthAi ranks them, then the two
    /// that only take over where enough monsters stand.</summary>
    public static readonly string[] Fields = { "UseArc", "UseStreak", "UseBlast", "UseBolt", "UseRing", "UseWall" };
    public static readonly string[] Words = { "Arc", "Streak", "Blast", "Bolt", "Ring", "Wall" };

    /// <summary>The cell of a rule with no shape on.</summary>
    public const string None = "No spells";

    /// <summary>The shapes the rule has on, in the order shown.</summary>
    public static List<(string Word, string Field)> Chips(Rule r)
    {
        var chips = new List<(string, string)>(Fields.Length);
        for (int i = 0; i < Fields.Length; i++)
            if (r.GetToggle(Fields[i])) chips.Add((Words[i], Fields[i]));
        return chips;
    }

    /// <summary>What RynthAi casts at a monster given the shapes of <paramref name="r"/>: the shape
    /// cast by default, then each one that takes over, the one that wins first.
    /// <paramref name="ranges"/> null: RynthAi's settings are not read yet.</summary>
    public static List<string> Casts(Rule r, ShapeRanges? ranges)
    {
        var lines = new List<string>(4);
        if (!(r.UseArc || r.UseStreak || r.UseBlast || r.UseBolt || r.UseRing || r.UseWall))
        {
            lines.Add("No shape is on: no attack spell is cast.");
            return lines;
        }
        // With a Blast Range, a blast waits for its monsters like a ring does, and is not the default.
        bool blastWaits = r.UseBlast && ranges is { Blast: > 0 };
        int bases = (r.UseArc ? 1 : 0) + (r.UseStreak ? 1 : 0) + (r.UseBlast && !blastWaits ? 1 : 0) + (r.UseBolt ? 1 : 0);
        lines.Add("Casts " + (r.UseArc ? "Arc" : r.UseStreak ? "Streak" : r.UseBlast && !blastWaits ? "Blast" : "Bolt") + " by default"
            + (bases > 1 ? " (the first one on of Arc, Streak, Blast, Bolt)." : "."));
        bool ringCan = false;
        if (r.UseRing)
        {
            if (ranges is not { } s) lines.Add("Ring takes over when enough monsters are near.");
            else if (s.Ring <= 0) lines.Add("Ring Range is 0: rings are never cast.");
            else
            {
                ringCan = true;
                lines.Add("Ring instead when " + AtLeast(s.MinRing) + " within " + Yards(s.Ring) + ".");
            }
        }
        if (r.UseWall)
        {
            if (ranges is not { } s) lines.Add("Wall takes over when enough monsters stand in its path.");
            else if (s.Wall <= 0) lines.Add("Wall Range is 0: walls are never cast.");
            else lines.Add("Wall instead when " + AtLeast(s.MinWall) + " in its path to the target within " + Yards(s.Wall)
                + (ringCan ? " (a ring that is due comes first)." : "."));
        }
        if (blastWaits && ranges is { } b)
            lines.Add("Blast instead when " + AtLeast(b.MinBlast) + " in its fan within " + Yards(b.Blast) + ".");
        return lines;
    }

    private static string AtLeast(int count) =>
        count <= 1 ? "a monster is" : count.ToString(CultureInfo.InvariantCulture) + " or more monsters are";

    private static string Yards(int range) => range.ToString(CultureInfo.InvariantCulture) + " yd";

    /// <summary>The Spells cell's tooltip. <paramref name="given"/>: the shapes the monster is given.
    /// <paramref name="decided"/>: RynthAi's own word on this monster's shapes while it is being
    /// asked, which stands in for the general rules. <paramref name="colours"/>: the line on where
    /// the values come from ("" = none). <paramref name="click"/>: what a click on the cell does.</summary>
    public static string Tip(Rule given, ShapeRanges? ranges, DecisionLine? decided, string colours, string click)
    {
        var chips = Chips(given);
        var lines = new List<string>(8)
        {
            "Spell shapes: " + (chips.Count == 0 ? "none" : string.Join(", ", chips.ConvertAll(static c => c.Word))),
        };
        if (decided != null)
        {
            lines.Add("RynthAi now: " + (decided.Value == "none" ? "no attack spell" : decided.Value));
            foreach (string part in decided.Why.Split("; ", StringSplitOptions.RemoveEmptyEntries)) lines.Add("  " + part);
        }
        else lines.AddRange(Casts(given, ranges));
        if (colours.Length > 0) lines.Add(colours);
        lines.Add(click);
        return string.Join("\n", lines);
    }
}
