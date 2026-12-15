// ============================================================================
//  RynthCore.Engine - UI/Data/MonsterRuleLogic.cs
//  What the Monsters panel knows about the monster rules without asking RynthAi:
//  which rule covers a monster, in the order RynthAi's combat picks it, what a
//  monster's cells show from it, and what an edit starts from. Pure, so
//  tools\MonsterPanelTests compiles it as is.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Text.Json;
using Rule = RynthCore.Engine.UI.Panels.MonstersPanel.Rule;

namespace RynthCore.Engine.UI.Data;

internal static class MonsterRuleLogic
{
    /// <summary>The DEFAULT line: the rule every monster without another one uses.</summary>
    public static bool IsDefault(Rule r) => r.Name.Equals("Default", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A new rule named <paramref name="name"/> with Default's settings. Weapon, off hand, pet,
    /// attack power, kite and preferred damage are left on "follow Default" (0 / 0 / PAuto /
    /// Default / Default / Auto) rather than copied, so a later change on the DEFAULT line still
    /// reaches it. A rule's own weapon comes before the DEFAULT line's in RynthAi
    /// (CombatManager.ComputePlan) unless it is 0.
    /// </summary>
    public static Rule CopyOfDefault(Rule s, string name) => new()
    {
        Name = name, Category = s.Category,
        MatchExpression = "",   // an exact-name rule matches by name, not by a (possibly false) expression
        Priority = s.Priority, DamageType = s.DamageType, WeaponId = 0, OffhandId = 0,
        ExVuln = s.ExVuln, PetDamage = "PAuto", AttackPower = "Default", Kite = "Default", PreferredDamage = "Auto",
        Fester = s.Fester, Broadside = s.Broadside, GravityWell = s.GravityWell,
        Imperil = s.Imperil, Yield = s.Yield, Vuln = s.Vuln,
        Corrosion = s.Corrosion, Corruption = s.Corruption, DestructiveCurse = s.DestructiveCurse,
        WeakeningCurse = s.WeakeningCurse, FesteringCurse = s.FesteringCurse,
        UseArc = s.UseArc, UseBolt = s.UseBolt, UseRing = s.UseRing, UseStreak = s.UseStreak, UseBlast = s.UseBlast, UseWall = s.UseWall,
        CustomDebuffs = s.CustomDebuffs,
    };

    /// <summary>A new rule named <paramref name="name"/> with everything a name rule sets, its
    /// weapon and its other own choices included (all but the match expression).</summary>
    public static Rule CopyOfNameRule(Rule from, string name)
    {
        Rule r = CopyOfDefault(from, name);
        r.WeaponId = from.WeaponId; r.OffhandId = from.OffhandId; r.PetDamage = from.PetDamage;
        r.PreferredAmmoItemId = from.PreferredAmmoItemId;
        r.AttackPower = from.AttackPower; r.Kite = from.Kite; r.PreferredDamage = from.PreferredDamage;
        return r;
    }

    /// <summary>
    /// The rule an edit of <paramref name="name"/> changes: its exact-name rule in
    /// <paramref name="rules"/> ("Default": the DEFAULT line, made if missing). Without one it is
    /// made, a copy of the name rule that covers it (<see cref="CoveringRule"/>), else of Default,
    /// so the first change keeps what applied to the monster. Where the rules inherit
    /// (MonsterInherit), the new one sets nothing: it only shows those values until something is
    /// changed on it. It goes right after Default: ahead of the name rules, for a RynthAi that
    /// takes the first match.
    /// </summary>
    public static Rule EnsureOwnRule(List<Rule> rules, string name)
    {
        int defIdx = rules.FindIndex(IsDefault);
        if (name.Equals("Default", StringComparison.OrdinalIgnoreCase))
        {
            if (defIdx >= 0) return rules[defIdx];
            Rule created = NewDefault();
            rules.Add(created);
            return created;
        }
        int own = OwnAt(rules, name);
        if (own >= 0) return rules[own];
        Rule? from = CoveringRule(rules, name);
        Rule clone = from != null ? CopyOfNameRule(from, name)
            : CopyOfDefault(defIdx >= 0 ? rules[defIdx] : NewDefault(), name);
        if (MonsterInherit.Inherits(rules)) MonsterInherit.StartInheriting(rules, name, clone, from);
        rules.Insert(defIdx >= 0 ? defIdx + 1 : 0, clone);
        return clone;
    }

    /// <summary>Whether "Add target" has anything to do for <paramref name="target"/>: it has no
    /// rule of exactly its name but ones that only hold picks.</summary>
    public static bool CanAddTarget(IReadOnlyList<Rule> rules, string target)
    {
        if (target.Length == 0 || target.Equals("Default", StringComparison.OrdinalIgnoreCase)) return false;
        int own = OwnAt(rules, target);
        return own < 0 || MonsterInherit.IsPickRule(rules[own]);
    }

    /// <summary>What the Classic tab's "Add target" says it will do, where it can
    /// (<see cref="CanAddTarget"/>).</summary>
    public static string AddTargetTip(IReadOnlyList<Rule> rules, string target) => OwnAt(rules, target) >= 0
        ? "Have " + target + "'s rule, which only holds what was picked for it, cover it."
        : "Make a rule for " + target + " (a copy of the name rule that covers it, else of Default).";

    /// <summary>Where the rule an edit of the monster <paramref name="name"/> changes is, among the
    /// rules of exactly that name: the first without a match expression, else the first with one,
    /// else one that only holds picks. -1: none.</summary>
    public static int OwnAt(IReadOnlyList<Rule> rules, string name)
    {
        int conditional = -1, picks = -1;
        for (int i = 0; i < rules.Count; i++)
        {
            Rule r = rules[i];
            if (IsDefault(r) || !r.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
            if (MonsterInherit.IsPickRule(r)) { if (picks < 0) picks = i; }
            else if (!HasExpression(r)) return i;
            else if (conditional < 0) conditional = i;
        }
        return conditional >= 0 ? conditional : picks;
    }

    /// <summary>
    /// Add by name (the Name rules): the rule of <paramref name="name"/> with
    /// <paramref name="expression"/> ("" = none) as its match expression, names compared without
    /// case and expressions trimmed. When there is one, nothing changes, but one that only holds
    /// picks is made to cover (MonsterInherit.Cover). Else one is added, a copy of Default (one that sets nothing yet, where the
    /// rules inherit), whatever other rules of the name there are. It goes at the end of the list,
    /// except that one with an expression goes ahead of a rule of the name without one: RynthAi
    /// keeps the higher of two equal names, so behind it the new rule would never be used.
    /// Null, and nothing added, for a blank name or "Default".
    /// </summary>
    public static Rule? AddNameRule(List<Rule> rules, string name, string expression, out bool added)
    {
        added = false;
        name = name.Trim();
        expression = expression.Trim();
        if (name.Length == 0 || name.Equals("Default", StringComparison.OrdinalIgnoreCase)) return null;
        int ahead = -1;   // the first rule of the name without an expression
        int picks = -1;   // the one asked for, when it only holds picks
        for (int i = 0; i < rules.Count; i++)
        {
            Rule r = rules[i];
            if (IsDefault(r) || !r.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
            string has = (r.MatchExpression ?? "").Trim();
            if (has.Equals(expression, StringComparison.Ordinal))
            {
                if (!MonsterInherit.IsPickRule(r)) return r;
                if (picks < 0) picks = i;
            }
            if (ahead < 0 && has.Length == 0) ahead = i;
        }
        if (picks >= 0)
        {
            // Changed in a copy: the caller may be trying this on a list of rules it shares.
            Rule covering = rules[picks].Clone();
            covering.Set = new List<string>();
            MonsterInherit.Cover(covering);
            rules[picks] = covering;
            added = true;
            return covering;
        }
        Rule made = CopyOfDefault(DefaultOf(rules), name);
        made.MatchExpression = expression;
        if (MonsterInherit.Inherits(rules)) MonsterInherit.StartInheriting(rules, name, made, null);
        if (expression.Length > 0 && ahead >= 0) rules.Insert(ahead, made);
        else rules.Add(made);
        added = true;
        return made;
    }

    /// <summary>The DEFAULT line of a rule list that has none.</summary>
    public static Rule NewDefault() => new() { Name = "Default", UseBolt = true };

    /// <summary>The DEFAULT line in <paramref name="rules"/>, or a plain one.</summary>
    public static Rule DefaultOf(IReadOnlyList<Rule> rules)
    {
        foreach (Rule r in rules)
            if (IsDefault(r)) return r;
        return NewDefault();
    }

    // ── What applies to a monster ────────────────────────────────────────

    /// <summary>Whether a rule is the monster's own (its exact name), a name rule covering it, or
    /// the DEFAULT line.</summary>
    public enum RuleOrigin { Own, NameRule, Default }

    /// <summary>A rule and what it is to the monster asked about. Instead: the tooltip lines saying
    /// what takes its place when a match expression holds (or, for a rule that has one itself, what
    /// applies while it does not), "" when nothing can. Conditional: RynthAi's row says a condition
    /// decides which rule applies, which the Rule column marks.</summary>
    public readonly record struct AppliedRule(Rule Rule, RuleOrigin Origin, string Instead = "", bool Conditional = false);

    /// <summary>The rule shown for a monster named <paramref name="monsterName"/>, and the one a
    /// first change copies: the covering rule (<see cref="CoveringRule"/>, which is its own when
    /// there is one), else the DEFAULT line. "Default" gives the DEFAULT line.</summary>
    public static AppliedRule Applying(IReadOnlyList<Rule> rules, string monsterName)
    {
        if (monsterName.Equals("Default", StringComparison.OrdinalIgnoreCase)) return new(DefaultOf(rules), RuleOrigin.Default);
        Rule? cover = CoveringRule(rules, monsterName);
        string instead = InsteadText(NamesOf(Conditionals(rules, monsterName, cover)));
        if (cover == null) return new(DefaultOf(rules), RuleOrigin.Default, instead);
        return new(cover, cover.Name.Equals(monsterName, StringComparison.OrdinalIgnoreCase) ? RuleOrigin.Own : RuleOrigin.NameRule, instead);
    }

    private static bool HasExpression(Rule r) => !string.IsNullOrWhiteSpace(r.MatchExpression);

    /// <summary>What an editor of the monster <paramref name="name"/> shows: the rule that applies to
    /// it, but where it has rules of its own, the one an edit changes (<see cref="OwnAt"/>).</summary>
    public static AppliedRule Edits(IReadOnlyList<Rule> rules, string name)
    {
        AppliedRule applied = Applying(rules, name);
        if (applied.Origin != RuleOrigin.Own) return applied;
        Rule own = rules[OwnAt(rules, name)];
        return ReferenceEquals(own, applied.Rule) ? applied
            : new(own, RuleOrigin.Own, InsteadText(NamesOf(Conditionals(rules, name, own))));
    }

    /// <summary>Whether a rule other than Default names a monster: its name is in the monster's
    /// (case ignored). One that only holds picks names none.</summary>
    public static bool Names(Rule r, string monsterName) =>
        !IsDefault(r) && !MonsterInherit.IsPickRule(r) && !string.IsNullOrWhiteSpace(r.Name)
        && monsterName.IndexOf(r.Name, StringComparison.OrdinalIgnoreCase) >= 0;

    /// <summary>
    /// The rules with a match expression that name the monster and come before
    /// <paramref name="shown"/> (null = the DEFAULT line) in combat's order, best first: RynthAi
    /// takes one of them instead while its expression is true.
    /// </summary>
    public static List<Rule> Conditionals(IReadOnlyList<Rule> rules, string monsterName, Rule? shown)
    {
        int shownAt = -1;
        for (int i = 0; shown != null && i < rules.Count; i++)
            if (ReferenceEquals(rules[i], shown)) { shownAt = i; break; }
        var found = new List<Rule>();
        for (int i = 0; i < rules.Count; i++)
        {
            Rule r = rules[i];
            if (ReferenceEquals(r, shown) || !HasExpression(r) || !Names(r, monsterName)) continue;
            if (shown != null && !(r.Name.Length > shown.Name.Length || (r.Name.Length == shown.Name.Length && i < shownAt))) continue;
            int at = found.Count;
            while (at > 0 && found[at - 1].Name.Length < r.Name.Length) at--;   // longest first, else list order
            found.Insert(at, r);
        }
        return found;
    }

    private static string[] NamesOf(List<Rule> rules)
    {
        var names = new string[rules.Count];
        for (int i = 0; i < names.Length; i++) names[i] = rules[i].Name;
        return names;
    }

    /// <summary>"Rule X applies instead while its condition is true." for the rules called
    /// <paramref name="labels"/>; "" for none. <paramref name="instead"/> is the word for it.</summary>
    private static string InsteadText(IReadOnlyList<string> labels, string instead = "instead")
    {
        if (labels.Count == 0) return "";
        var names = new string[labels.Count];
        // RynthAi names a rule with a condition and no name "if <expression>": quoted, to read as one name.
        for (int i = 0; i < names.Length; i++)
            names[i] = labels[i].StartsWith("if ", StringComparison.Ordinal) ? "\"" + labels[i] + "\"" : labels[i];
        return names.Length == 1
            ? "Rule " + names[0] + " applies " + instead + " while its condition is true."
            : "Rules " + string.Join(", ", names) + " apply " + instead + " while their conditions are true.";
    }

    // ── What RynthAi sends with a row ────────────────────────────────────

    /// <summary>A damage row's "rule", "ruleFrom" and "instead": the rule RynthAi says covers a
    /// monster of that name (it judges no match expression for a row), whose it is ("own", "name",
    /// "default"), and the rules with a condition that take its place while true.</summary>
    public sealed record SentRule(string Label, string From, string[] Instead)
    {
        /// <summary>Null when the row says nothing of its rule (an older RynthAi).</summary>
        public static SentRule? Read(JsonElement row)
        {
            if (!row.TryGetProperty("rule", out JsonElement rule) || rule.ValueKind != JsonValueKind.String) return null;
            string from = row.TryGetProperty("ruleFrom", out JsonElement f) && f.ValueKind == JsonValueKind.String ? f.GetString()! : "";
            var instead = new List<string>();
            if (row.TryGetProperty("instead", out JsonElement list) && list.ValueKind == JsonValueKind.Array)
                foreach (JsonElement e in list.EnumerateArray())
                    if (e.ValueKind == JsonValueKind.String && e.GetString() is { Length: > 0 } label) instead.Add(label);
            return new SentRule(rule.GetString()!, from, instead.ToArray());
        }
    }

    /// <summary>
    /// <see cref="Applying(IReadOnlyList{Rule}, string)"/> as RynthAi's row has it, when it sends
    /// one. A monster whose own rule has a condition is the exception: the row names what applies
    /// while the condition is false, but the monster's cells keep showing its own rule, which is
    /// the one their edits change, and say what applies otherwise. Rows and rules are read apart,
    /// so right after an edit they can disagree: whatever the rule list does not bear out is
    /// worked out here instead, until the next rows.
    /// </summary>
    public static AppliedRule Applying(IReadOnlyList<Rule> rules, string monsterName, SentRule? sent)
    {
        AppliedRule worked = Applying(rules, monsterName);
        if (sent == null || monsterName.Equals("Default", StringComparison.OrdinalIgnoreCase)) return worked;
        Rule? own = Named(rules, monsterName, conditional: false);
        string instead = InsteadText(sent.Instead);
        bool conditional = sent.Instead.Length > 0;
        if (sent.From == "own") return own == null ? worked : new(own, RuleOrigin.Own, instead, conditional);
        // Any other answer says the monster has no own rule without a condition.
        if (own != null) return worked;
        AppliedRule answer;
        if (sent.From == "default" && sent.Label.Equals("Default", StringComparison.OrdinalIgnoreCase))
            answer = new(DefaultOf(rules), RuleOrigin.Default, instead, conditional);
        else if (sent.From == "name" && !sent.Label.Equals(monsterName, StringComparison.OrdinalIgnoreCase)
            && Named(rules, sent.Label, conditional: false) is { } named && Names(named, monsterName))
            answer = new(named, RuleOrigin.NameRule, instead, conditional);
        else return worked;
        Rule? mine = Named(rules, monsterName, conditional: true);
        if (mine == null) return answer;
        if (!Array.Exists(sent.Instead, l => l.Equals(monsterName, StringComparison.OrdinalIgnoreCase))) return worked;
        string[] others = Array.FindAll(sent.Instead, l => !l.Equals(monsterName, StringComparison.OrdinalIgnoreCase));
        string otherwise = "While its match expression is false, " + BackTo(answer) + " applies.";
        if (others.Length > 0) otherwise += "\n" + InsteadText(others, "instead of that");
        return new(mine, RuleOrigin.Own, otherwise, true);
    }

    /// <summary>The first rule other than Default called <paramref name="name"/> that has a match
    /// expression, or has none. Not one that only holds picks.</summary>
    private static Rule? Named(IReadOnlyList<Rule> rules, string name, bool conditional)
    {
        foreach (Rule r in rules)
            if (!IsDefault(r) && !MonsterInherit.IsPickRule(r) && r.Name.Equals(name, StringComparison.OrdinalIgnoreCase)
                && HasExpression(r) == conditional) return r;
        return null;
    }

    /// <summary>What a monster would fight with without a rule of its own: where dropping that
    /// rule leads.</summary>
    public static AppliedRule WithoutOwn(IReadOnlyList<Rule> rules, string monsterName)
    {
        var others = new List<Rule>(rules.Count);
        foreach (Rule r in rules)
            if (IsDefault(r) || !r.Name.Equals(monsterName, StringComparison.OrdinalIgnoreCase)) others.Add(r);
        return Applying(others, monsterName);
    }

    /// <summary>What a rule a monster falls back to is called: "Default", or "rule X".</summary>
    public static string BackTo(AppliedRule a) => a.Origin == RuleOrigin.NameRule ? "rule " + a.Rule.Name : "Default";

    /// <summary>The other monsters of <paramref name="monsters"/> that fight with
    /// <paramref name="monsterName"/>'s own rule too, being also named by it.</summary>
    public static List<string> AlsoCovered(IReadOnlyList<Rule> rules, string monsterName, IEnumerable<string> monsters)
    {
        var others = new List<string>();
        AppliedRule mine = Applying(rules, monsterName);
        if (mine.Origin != RuleOrigin.Own) return others;
        foreach (string other in monsters)
        {
            if (other.Equals(monsterName, StringComparison.OrdinalIgnoreCase)) continue;
            Rule? shown = CoveringRule(rules, other);
            // A rule with a match expression is never another's cover, but still takes it while true.
            if (ReferenceEquals(shown, mine.Rule) || (HasExpression(mine.Rule) && Conditionals(rules, other, shown).Contains(mine.Rule)))
                others.Add(other);
        }
        return others;
    }

    /// <summary>
    /// What resetting a monster drops, in words: its own rule when it has one, the weapon picked for
    /// it when that goes too (<paramref name="pickedWeapon"/>, "" = none: the D button drops it),
    /// what it follows then, and what stays, a weapon picked for it that does
    /// (<paramref name="keptWeapon"/>) among it. <paramref name="monsters"/>: the monsters listed,
    /// to name the others the dropped rule covers.
    /// </summary>
    public static string ResetText(IReadOnlyList<Rule> rules, string monsterName, string pickedWeapon, IEnumerable<string> monsters,
        string keptWeapon = "")
    {
        // A reset takes the monster's rule an edit changes (OwnAt); there can be more of its name.
        int takes = OwnAt(rules, monsterName), first = -1, named = 0;
        for (int i = 0; i < rules.Count; i++)
        {
            if (IsDefault(rules[i]) || MonsterInherit.IsPickRule(rules[i])
                || !rules[i].Name.Equals(monsterName, StringComparison.OrdinalIgnoreCase)) continue;
            if (first < 0) first = i;
            named++;
        }
        bool own = Applying(rules, monsterName).Origin == RuleOrigin.Own;
        var parts = new List<string>(2);
        if (own) parts.Add((named <= 1 ? "its own rule"
                : takes == first ? "the first of its " + named + " own rules"
                : "its own rule without a match expression, one of " + named)
            + " (priority, damage, extra vuln, weapon, off hand mode, pet, power, kite, prefer, match expression, debuffs and spell shapes)");
        if (pickedWeapon.Length > 0) parts.Add("the weapon picked for it (" + pickedWeapon + ")");
        if (parts.Count == 0) return "Nothing of its own to drop.";
        AppliedRule after;
        if (own && named > 1)
        {
            var left = new List<Rule>(rules);
            left.RemoveAt(takes);
            after = Applying(left, monsterName);
        }
        else after = WithoutOwn(rules, monsterName);
        string follows = after.Origin != RuleOrigin.Own ? BackTo(after)
            : "its next own rule" + (HasExpression(after.Rule) ? " (while its match expression is true)" : "");
        string text = "Drops " + string.Join(" and ", parts) + ".\nIt then follows " + follows + "."
            + (after.Instead.Length > 0 ? "\n" + after.Instead : "")
            + "\nKept: " + (keptWeapon.Length > 0 ? "the weapon picked for it (" + keptWeapon + "), " : "")
            + "an off hand or pet picked for it, its HP and what has been learned.";
        List<string> others = AlsoCovered(rules, monsterName, monsters);
        if (others.Count > 0)
            text += "\nThat rule also covers " + NameList(others) + ": they change too.";
        return text;
    }

    /// <summary>"a, b, c and 2 more": at most three names.</summary>
    public static string NameList(List<string> names) =>
        string.Join(", ", names.GetRange(0, Math.Min(3, names.Count))) + (names.Count > 3 ? " and " + (names.Count - 3) + " more" : "");

    /// <summary>The tooltip line saying where a shown value comes from.</summary>
    public static string OriginText(AppliedRule a)
    {
        string from = a.Origin switch
        {
            RuleOrigin.Own => "From this monster's own rule" + (HasExpression(a.Rule) ? " (it applies only while its match expression is true)" : "") + ".",
            RuleOrigin.NameRule => "From rule \"" + a.Rule.Name + "\".",
            _ => "From Default.",
        };
        return a.Instead.Length > 0 ? from + "\n" + a.Instead : from;
    }

    /// <summary>How RynthAi's targeting uses Priority (CombatManager.HandleCombatTrigger), as every
    /// priority tooltip says it.</summary>
    public const string PriorityHelp =
        "Of the monsters inside Monster Range only those of the highest priority are picked from; lower ones wait\n" +
        "(with none inside it: the highest of those in sight). Between equals the Targeting setting decides.\n" +
        "Target Lock on: the target is kept until it dies or leaves Monster Range, even when a higher priority\n" +
        "shows up (with Targeting \"Closest\", a top-priority one right on you can take over from a farther one).\n" +
        "Target Lock off: a higher priority in range takes over at once.\n" +
        "A monster you pick yourself (/ra targetlock, or Fight the monster I select) comes first.\n" +
        "0 = never attacked or tracked, even when it attacks you (only /ra targetlock overrides); 1 = normal.";

    /// <summary>Whether a rule's PreferredDamage names a kind of damage (anything but Auto).</summary>
    public static bool IsPreferSet(string? preferred) =>
        !string.IsNullOrEmpty(preferred) && !preferred.Equals("Auto", StringComparison.OrdinalIgnoreCase);

    /// <summary>The preferred damage the rules give a monster, as CombatManager.PreferredDamageFor
    /// reads them: the applying rule's, else (Auto) the DEFAULT line's, else "Auto".</summary>
    public static (string Value, AppliedRule From) Preferred(AppliedRule applied, Rule def)
    {
        if (IsPreferSet(applied.Rule.PreferredDamage)) return (applied.Rule.PreferredDamage, applied);
        return (IsPreferSet(def.PreferredDamage) ? def.PreferredDamage : "Auto", new AppliedRule(def, RuleOrigin.Default, applied.Instead));
    }

    /// <summary>Whether a rule's Damage type names an element (anything but Auto or blank).</summary>
    public static bool IsElementSet(string? damageType) =>
        !string.IsNullOrWhiteSpace(damageType) && !damageType.Trim().Equals("Auto", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The element the rules give a monster: the Damage type of <paramref name="given"/>, the rule
    /// that gives the field (<see cref="Giving"/>), as CombatManager.NamedElementOf reads the rule
    /// combat applies; "Auto" (the monster's weakness picks) when it names none. Unlike Preferred
    /// damage, a rule's Auto is its own value: the DEFAULT line's element is not read in its place.
    /// </summary>
    public static string Element(AppliedRule given) => IsElementSet(given.Rule.DamageType) ? given.Rule.DamageType.Trim() : "Auto";

    /// <summary>A rule's OffhandId meaning "no off hand".</summary>
    public const int OffhandNone = 4;

    private static bool IsOffhandMode(int offhandId) => offhandId is >= 1 and <= OffhandNone;

    /// <summary>
    /// The off hand the rules give a monster, as CombatManager.OffhandChoiceFor reads them: 0 or 1
    /// = Auto, 2 = shield, 3 = dual wield, 4 = none, anything else an item. The mode is the
    /// applying rule's, else the DEFAULT line's; an item is the applying rule's, or the DEFAULT
    /// line's when the rule is unset; None takes no item. An item picked for the monster itself
    /// comes on top of this and is not part of the rules.
    /// </summary>
    public static (int Value, AppliedRule From) Offhand(AppliedRule applied, Rule def)
    {
        int own = applied.Rule.OffhandId, dflt = def.OffhandId;
        var fromDefault = new AppliedRule(def, RuleOrigin.Default, applied.Instead);
        bool ruleMode = IsOffhandMode(own);
        int mode = ruleMode ? own : IsOffhandMode(dflt) ? dflt : 0;
        AppliedRule modeFrom = ruleMode ? applied : fromDefault;
        if (mode == OffhandNone) return (mode, modeFrom);
        if (own != 0 && !ruleMode) return (own, applied);
        if (own == 0 && dflt != 0 && !IsOffhandMode(dflt)) return (dflt, fromDefault);
        return (mode, modeFrom);
    }

    /// <summary>What a monster's Weapon cell shows: the weapon picked for it, its own rule's, the
    /// covering name rule's, or none of these (Auto; Id 0).</summary>
    public enum WeaponFrom { Pick, OwnRule, NameRule, Auto }

    public readonly record struct WeaponShown(WeaponFrom From, uint Id);

    /// <summary>
    /// The weapon fixed for a monster, in RynthAi's order (CombatManager.ComputePlan): the one
    /// picked for it, else the weapon of the rule that applies unless that is the DEFAULT line
    /// (whose weapons stand behind every monster's and are shown on its own row).
    /// </summary>
    public static WeaponShown Weapon(uint picked, AppliedRule? applied)
    {
        if (picked != 0) return new(WeaponFrom.Pick, picked);
        if (applied is { Origin: not RuleOrigin.Default } a && a.Rule.WeaponId != 0)
            return new(a.Origin == RuleOrigin.Own ? WeaponFrom.OwnRule : WeaponFrom.NameRule, unchecked((uint)a.Rule.WeaponId));
        return new(WeaponFrom.Auto, 0);
    }

    /// <summary>
    /// Where <paramref name="field"/> of the monster <paramref name="monsterName"/> comes from,
    /// <paramref name="applied"/> being the rule that applies to it: that rule, or where the rules
    /// inherit the one that gives the field (MonsterInherit.Source), as a rule of the monster's own,
    /// a name rule or the DEFAULT line. Its cells read their values from it.
    /// </summary>
    public static AppliedRule Giving(IReadOnlyList<Rule> rules, string monsterName, AppliedRule applied, string field)
    {
        Rule source = MonsterInherit.Source(rules, monsterName, applied.Rule, field);
        if (ReferenceEquals(source, applied.Rule)) return applied;
        RuleOrigin origin = IsDefault(source) ? RuleOrigin.Default
            : source.Name.Equals(monsterName, StringComparison.OrdinalIgnoreCase) ? RuleOrigin.Own : RuleOrigin.NameRule;
        return new(source, origin, applied.Instead, applied.Conditional);
    }

    /// <summary>The DEFAULT line's weapon, as RynthAi tries them: the one kept with the learned data
    /// (the Full view's DEFAULT cell sets it), else the Default rule's. 0 = none.</summary>
    public static uint DefaultWeapon(uint kept, Rule def) => kept != 0 ? kept : unchecked((uint)def.WeaponId);

    /// <summary>Takes the DEFAULT rule's own weapon away once the default weapon has been picked,
    /// so that Auto means none; the pick is kept apart from it (WeaponPick, or an older RynthAi's
    /// learned data). False when there was none.</summary>
    public static bool ClearDefaultWeapon(IReadOnlyList<Rule> rules)
    {
        Rule def = DefaultOf(rules);
        if (def.WeaponId == 0) return false;
        def.WeaponId = 0;
        return true;
    }

    /// <summary>The Rule column's word for a monster: its own rule, the covering name rule's name,
    /// or Default.</summary>
    public static string RuleCell(AppliedRule a) => a.Origin switch
    {
        RuleOrigin.Own => "own rule",
        RuleOrigin.NameRule => a.Rule.Name,
        _ => "Default",
    };

    /// <summary>The elements a summon can deal, in the order the pickers list them.</summary>
    public static readonly string[] PetElements = { "Fire", "Cold", "Lightning", "Acid", "Nether", "Slash", "Pierce", "Bludgeon" };

    /// <summary>A rule's element as RynthAi's PetChoice reads it; "" for Auto, unset or unknown.</summary>
    public static string PetElement(string? stored)
    {
        string t = (stored ?? "").Trim();
        if (t.Equals("Electric", StringComparison.OrdinalIgnoreCase)) return "Lightning";
        foreach (string e in PetElements)
            if (e.Equals(t, StringComparison.OrdinalIgnoreCase)) return e;
        return "";
    }

    /// <summary>The element the rules give a monster's summon ("" = none: Auto), the rule that
    /// gives it, and whether it is that rule's Damage type, its Pet damage being Auto.</summary>
    public readonly record struct PetShown(string Element, AppliedRule From, bool FromDamageType);

    /// <summary>
    /// Read as RynthAi's PetManager does: the covering rule's Pet damage, else that rule's Damage
    /// type, else the DEFAULT line's Pet damage. A Damage type only DEFAULT gives summons nothing.
    /// (The Summons settings' Pet element, when set, comes before the DEFAULT line's; a per-monster
    /// pick comes before all of these.) <paramref name="petFrom"/> and <paramref name="typeFrom"/>
    /// give the two fields (<see cref="Giving"/>): the same rule unless the rules inherit.
    /// </summary>
    public static PetShown Pet(AppliedRule petFrom, AppliedRule typeFrom, Rule def)
    {
        if (petFrom.Origin != RuleOrigin.Default)
        {
            string own = PetElement(petFrom.Rule.PetDamage);
            if (own.Length > 0) return new(own, petFrom, false);
        }
        if (typeFrom.Origin != RuleOrigin.Default)
        {
            string type = PetElement(typeFrom.Rule.DamageType);
            if (type.Length > 0) return new(type, typeFrom, true);
        }
        return new(PetElement(def.PetDamage), new AppliedRule(def, RuleOrigin.Default, petFrom.Instead), false);
    }

    /// <summary>The Pet cell's tooltip line on where a value from <see cref="Pet"/> comes from.</summary>
    public static string PetOriginText(PetShown pet)
    {
        if (pet.Element.Length == 0)
            return "No rule names an element." + (pet.From.Instead.Length > 0 ? "\n" + pet.From.Instead : "");
        string from = pet.FromDamageType
            ? "The Damage type of " + (pet.From.Origin == RuleOrigin.Own ? "this monster's own rule" : "rule \"" + pet.From.Rule.Name + "\"") + "."
                + (pet.From.Instead.Length > 0 ? "\n" + pet.From.Instead : "")
            : OriginText(pet.From);
        return pet.From.Origin == RuleOrigin.Default ? from + "\nThe Summons settings' Pet element, when set, comes first." : from;
    }

    /// <summary>
    /// The rule other than Default that covers a monster named <paramref name="monsterName"/>:
    /// among the rules whose name the monster's name contains (case ignored), the monster's exact
    /// name wins, then the longest rule name, then the one higher in the list (RynthAi's order).
    /// Null when only Default does. The engine can't judge a match expression, so a name rule with
    /// one is never taken as the cover (<see cref="Conditionals"/> names it). The monster's
    /// exact-name rule is its own with or without one: it is the rule its edits change.
    /// </summary>
    public static Rule? CoveringRule(IReadOnlyList<Rule> rules, string monsterName)
    {
        Rule? best = null;
        foreach (Rule r in rules)
        {
            if (!Names(r, monsterName)) continue;
            if (HasExpression(r) && r.Name.Length != monsterName.Length) continue;
            // A rule name found in the monster's name and as long as it is that name, so the longest
            // is the exact one when there is one. Only a longer name replaces an earlier rule.
            if (best == null || r.Name.Length > best.Name.Length) best = r;
        }
        return best;
    }
}
