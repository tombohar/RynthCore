// ============================================================================
//  RynthCore.Engine - UI/Data/MonsterFullView.cs
//  What the Monsters panel's Full table says in its cells, and where the colour
//  of a value comes from. Pure, so tools\MonsterPanelTests compiles it as is.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Rule = RynthCore.Engine.UI.Panels.MonstersPanel.Rule;

namespace RynthCore.Engine.UI.Data;

internal static class MonsterFullView
{
    /// <summary>A value's colour: the DEFAULT line's own (plain), set on this monster, from a name
    /// rule, or following Default (or automatic).</summary>
    public enum Tone { Plain, Own, Named, Inherited }

    public static Tone ToneOf(MonsterRuleLogic.RuleOrigin origin) => origin switch
    {
        MonsterRuleLogic.RuleOrigin.Own => Tone.Own,
        MonsterRuleLogic.RuleOrigin.NameRule => Tone.Named,
        _ => Tone.Inherited,
    };

    /// <summary>The colour of a field where the rules inherit: set on the rule looked at, from a
    /// name rule, or from Default.</summary>
    public static Tone ToneOf(MonsterInherit.Origin field) =>
        field.Set ? Tone.Own : MonsterRuleLogic.IsDefault(field.From) ? Tone.Inherited : Tone.Named;

    /// <summary>A field's origin in words: "set here", or "from" the rule that gives it.</summary>
    public static string Said(MonsterInherit.Origin field) => field.Set ? "set here" : "from " + field.From.Name;

    /// <summary>
    /// Several fields shown as one: how many of them are set here; else the one rule they all come
    /// from, or "inherited" when it is more than one. Gold when any is set here, else teal when
    /// any comes from a name rule.
    /// </summary>
    public static (string Said, Tone Tone) Said(IReadOnlyList<MonsterInherit.Origin> fields)
    {
        int set = 0;
        bool named = false, one = true;
        Rule? from = null;
        foreach (MonsterInherit.Origin f in fields)
        {
            if (f.Set)
            {
                set++;
                continue;
            }
            if (!MonsterRuleLogic.IsDefault(f.From)) named = true;
            if (from == null) from = f.From;
            else if (!ReferenceEquals(from, f.From)) one = false;
        }
        if (set > 0) return (set.ToString(CultureInfo.InvariantCulture) + " set here", Tone.Own);
        return (from != null && one ? "from " + from.Name : "inherited", named ? Tone.Named : Tone.Inherited);
    }

    public static Tone ToneOf(MonsterRuleLogic.WeaponFrom from) => from switch
    {
        MonsterRuleLogic.WeaponFrom.Pick or MonsterRuleLogic.WeaponFrom.OwnRule => Tone.Own,
        MonsterRuleLogic.WeaponFrom.NameRule => Tone.Named,
        _ => Tone.Inherited,
    };

    /// <summary>
    /// The Element cell's tooltip (2026-12-08): where the value comes from (<paramref name="given"/>,
    /// the rule that gives the Damage type), what it does, and what a pick changes: the monster's own
    /// rule, made as a copy of the rule it follows when it has none (<paramref name="hasOwn"/> false).
    /// </summary>
    public static string ElementTip(MonsterRuleLogic.AppliedRule given, bool isDefault, bool hasOwn)
    {
        const string Help = "The element to fight with (a rule's Damage type): the listed weapon of it, and its spells.\n"
            + "Auto = the element the monster is weakest to. A weapon picked for the monster still comes first.";
        if (isDefault)
            return "Default element: for every monster no other rule sets one for.\n" + Help;
        return MonsterRuleLogic.OriginText(given) + "\n" + Help
            + (hasOwn ? "" : "\nA pick gives this monster a rule of its own, a copy of the one it follows.");
    }

    /// <summary>A number nothing is known of.</summary>
    public const string Unknown = "–";

    /// <summary>The Weapon cell when nothing sets one: "Auto", with the learned best when there is one.</summary>
    public static string AutoWeapon(string learnedBest) => learnedBest.Length > 0 ? "Auto · " + learnedBest : "Auto";

    /// <summary>The HP cell: "1,850"; "~1,850" for an estimate not set by hand.</summary>
    public static string HpText(int hp, bool manual, bool estimate) =>
        hp <= 0 ? Unknown : (estimate && !manual ? "~" : "") + hp.ToString("N0", CultureInfo.InvariantCulture);

    public static string HpTip(int hp, bool manual, bool estimate)
    {
        string from = manual ? "Max HP set by you."
            : hp <= 0 ? "Max HP not known yet."
            : estimate ? "Estimated: tier 0's HP plus this tier's scaling. The first fight at this tier\nreads the real number from the game and replaces it."
            : "Max HP as learned.";
        return from + "\nClick to set it" + (manual ? ", or to use the learned one." : ".");
    }

    /// <summary>
    /// What a learned weakness rests on, to follow its source: " (42 counted kills or hits)", or
    /// " (8 hits of the elements tried)" after an element trial; "" when RynthAi sends no count
    /// (anything but a ranking this character learned). <paramref name="samples"/> is "weakN".
    /// </summary>
    public static string WeakSamples(string source, int samples)
    {
        if (samples <= 0) return "";
        return " (" + (source.StartsWith("learned by trying", StringComparison.Ordinal)
            ? Counted(samples, "hit", "hits") + " of the elements tried"
            : Counted(samples, "counted kill or hit", "counted kills or hits")) + ")";
    }

    /// <summary>"weakN" of a row or a monster's page: 0 where it is left out or isn't a whole number.</summary>
    public static int SamplesSent(JsonElement e) =>
        e.TryGetProperty("weakN", out JsonElement n) && n.ValueKind == JsonValueKind.Number && n.TryGetInt32(out int samples)
            ? samples : 0;

    /// <summary>The Weak to cell's tooltip: the ranking, where it came from and what it rests on.</summary>
    public static string WeakTip(string weak, string source, int samples) =>
        weak + "\nDamage taken: 1.0 = full, 0.5 = half. From " + source + WeakSamples(source, samples)
        + ".\nAuto spells, weapons and summons use the first element this character has.";

    private static string Counted(int n, string one, string many) =>
        n.ToString(CultureInfo.InvariantCulture) + " " + (n == 1 ? one : many);

    /// <summary>The top bar's monster count: "793 monsters", or "12 of 793 monsters" when a filter or a
    /// search hides some.</summary>
    public static string MonstersText(int shown, int all) =>
        shown == all ? Counted(all, "monster", "monsters")
            : shown.ToString(CultureInfo.InvariantCulture) + " of " + Counted(all, "monster", "monsters");

    /// <summary>The top bar's rule count: every rule but Default.</summary>
    public static string RulesText(int rules) => Counted(rules, "rule", "rules");

    /// <summary>
    /// How many of a row's chips, <paramref name="widths"/> wide with <paramref name="gap"/> between,
    /// are drawn in <paramref name="room"/>: all of them when they fit, else as many as leave room
    /// for the mark that says there are more (<paramref name="more"/> wide).
    /// </summary>
    public static int ChipsThatFit(ReadOnlySpan<float> widths, float gap, float more, float room)
    {
        float all = 0;
        for (int i = 0; i < widths.Length; i++) all += widths[i] + (i > 0 ? gap : 0);
        if (all <= room) return widths.Length;
        float used = 0;
        int n = 0;
        while (n < widths.Length && used + widths[n] + gap + more <= room) used += widths[n++] + gap;
        return n;
    }

    /// <summary>One spell tier's learned damage, as the name's tooltip lists it. <paramref name="tier"/>
    /// is DamageSource.FormatTier's ("R6", "7", or a dash for none, which is left out).</summary>
    public static string TierLine(string tier, string element, int kills, double crit, int critN, double nonCrit, int nonCritN,
        string castsPerKill)
    {
        var inv = CultureInfo.InvariantCulture;
        string what = tier.Length == 0 || tier == "—" ? element : tier + " " + element;
        return (what.Length > 0 ? what : Unknown) + ": kills " + kills.ToString(inv)
            + ", crit " + (critN > 0 ? crit.ToString("0", inv) : Unknown)
            + ", non-crit " + (nonCritN > 0 ? nonCrit.ToString("0", inv) : Unknown)
            + ", casts per kill " + castsPerKill;
    }

    /// <summary>
    /// A monster's name tooltip: <paramref name="details"/> (what a click opens), then the evades,
    /// resists and hits taken the plugin sent (<paramref name="statsLine"/>, one part to a line, and
    /// <paramref name="statsTip"/> in full), then the damage learned by spell tier.
    /// </summary>
    public static string NameTip(string details, string statsLine, string statsTip, IReadOnlyList<string> tiers)
    {
        var tip = new StringBuilder(details);
        if (statsLine.Length > 0) tip.Append("\n\n").Append(statsLine.Replace("  ·  ", "\n"));
        if (statsTip.Length > 0) tip.Append("\n\n").Append(statsTip);
        if (tiers.Count > 0)
        {
            tip.Append("\n\nDamage per cast by spell tier:");
            foreach (string line in tiers) tip.Append('\n').Append(line);
        }
        return tip.ToString();
    }
}
