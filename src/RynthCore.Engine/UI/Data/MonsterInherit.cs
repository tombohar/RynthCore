// ============================================================================
//  RynthCore.Engine - UI/Data/MonsterInherit.cs
//  RynthAi's inheritance between monster rules, as far as the panel needs it:
//  which fields a rule sets itself (its "Set" list), which rule gives a monster
//  each field, and how an edit marks a field or lets it go again. An older RynthAi
//  sends no lists: every rule sets everything, and what the panel shows and sends
//  is unchanged.
//  Pure, so tools\MonsterPanelTests compiles it as is.
// ============================================================================

using System;
using System.Collections.Generic;
using Rule = RynthCore.Engine.UI.Panels.MonstersPanel.Rule;

namespace RynthCore.Engine.UI.Data;

internal static class MonsterInherit
{
    /// <summary>The version of a list (on its DEFAULT row) whose rules say which fields they set.</summary>
    private const int SlimSchema = 2;

    private sealed record Field(string Name, Func<Rule, Rule, bool> Same, Action<Rule, Rule> Copy);

    private static Field Flag(string name) =>
        new(name, (a, b) => a.GetToggle(name) == b.GetToggle(name), (from, to) => to.SetToggle(name, from.GetToggle(name)));

    private static Field Number(string name, Func<Rule, int> get, Action<Rule, int> set) =>
        new(name, (a, b) => get(a) == get(b), (from, to) => set(to, get(from)));

    private static Field Text(string name, Func<Rule, string?> get, Action<Rule, string?> set) =>
        new(name, (a, b) => string.Equals(get(a) ?? "", get(b) ?? "", StringComparison.OrdinalIgnoreCase), (from, to) => set(to, get(from)));

    // Every field a rule resolves on its own, under the name its "Set" list uses: all but its name,
    // category, match expression and picks.
    private static readonly Field[] All =
    {
        Number("Priority", r => r.Priority, (r, v) => r.Priority = v),
        Text("DamageType", r => r.DamageType, (r, v) => r.DamageType = v ?? "Auto"),
        Text("PreferredDamage", r => r.PreferredDamage, (r, v) => r.PreferredDamage = v ?? "Auto"),
        // The weapon, with what it is called.
        new("WeaponId",
            (a, b) => a.WeaponId == b.WeaponId,
            (from, to) =>
            {
                to.WeaponId = from.WeaponId;
                to.WeaponName = from.WeaponName; to.WeaponElement = from.WeaponElement; to.WeaponNameId = from.WeaponNameId;
            }),
        Flag("Fester"), Flag("Broadside"), Flag("GravityWell"), Flag("Imperil"), Flag("Yield"), Flag("Vuln"),
        Flag("Corrosion"), Flag("Corruption"), Flag("DestructiveCurse"), Flag("WeakeningCurse"), Flag("FesteringCurse"),
        Flag("UseArc"), Flag("UseRing"), Flag("UseStreak"), Flag("UseBolt"), Flag("UseBlast"), Flag("UseWall"),
        Text("ExVuln", r => r.ExVuln, (r, v) => r.ExVuln = v ?? "None"),
        Number("OffhandId", r => r.OffhandId, (r, v) => r.OffhandId = v),
        Number("PreferredAmmoItemId", r => r.PreferredAmmoItemId, (r, v) => r.PreferredAmmoItemId = v),
        Text("PetDamage", r => r.PetDamage, (r, v) => r.PetDamage = v ?? "PAuto"),
        Text("CustomDebuffs", r => r.CustomDebuffs, (r, v) => r.CustomDebuffs = v ?? ""),
        Text("AttackPower", r => r.AttackPower, (r, v) => r.AttackPower = v ?? "Default"),
        Text("Kite", r => r.Kite, (r, v) => r.Kite = v ?? "Default"),
    };

    /// <summary>The names a "Set" list can hold.</summary>
    public static IEnumerable<string> FieldNames
    {
        get { foreach (Field f in All) yield return f.Name; }
    }

    /// <summary>The rules inherit from one another (RynthAi sends "Set" lists, or says its list is
    /// of a version that has them).</summary>
    public static bool Inherits(IReadOnlyList<Rule> rules)
    {
        foreach (Rule r in rules)
            if (r.Set != null || (MonsterRuleLogic.IsDefault(r) && r.RulesSchema >= SlimSchema)) return true;
        return false;
    }

    /// <summary>The rule sets <paramref name="field"/> itself.</summary>
    public static bool Sets(Rule r, string field)
    {
        if (r.Set == null) return true;
        foreach (string name in r.Set)
            if (name.Equals(field, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>The player set this field on the rule, whatever the value. A rule that sets one is
    /// not there only for its picks.</summary>
    public static void Mark(Rule r, string field)
    {
        if (!Sets(r, field)) r.Set!.Add(field);
        r.PicksOnly = false;
    }

    /// <summary>
    /// Makes <paramref name="edit"/> to <paramref name="rule"/> and has the rule set every field the
    /// edit changed, and <paramref name="sets"/> (the field the player chose a value for, which may
    /// be the one already shown).
    /// </summary>
    public static void Apply(Rule rule, Action<Rule> edit, string? sets = null)
    {
        if (rule.Set == null)
        {
            edit(rule);
            return;
        }
        Rule before = rule.Clone();
        edit(rule);
        foreach (Field f in All)
            if (!f.Same(before, rule)) Mark(rule, f.Name);
        if (sets != null) Mark(rule, sets);
    }

    /// <summary>
    /// The rules that can give the monster <paramref name="monsterName"/> a field. Finding them
    /// takes a pass over the whole list, so whoever asks for several fields makes this once. It
    /// holds for the list as it is when made.
    /// </summary>
    public static Chain For(IReadOnlyList<Rule> rules, string monsterName) => new(rules, monsterName);

    /// <summary>The rules naming one monster that have no match expression (which can't be judged
    /// here), the most specific first: the longer name, then the higher in the list.</summary>
    public sealed class Chain
    {
        private readonly IReadOnlyList<Rule> _rules;
        private readonly List<(Rule Rule, int At)> _named = new();
        private Rule? _default, _placed;
        private int _place;

        internal Chain(IReadOnlyList<Rule> rules, string monsterName)
        {
            _rules = rules;
            Monster = monsterName;
            for (int i = 0; i < rules.Count; i++)
            {
                Rule r = rules[i];
                if (!MonsterRuleLogic.Names(r, monsterName) || !string.IsNullOrWhiteSpace(r.MatchExpression)) continue;
                int at = _named.Count;
                while (at > 0 && _named[at - 1].Rule.Name.Length < r.Name.Length) at--;
                _named.Insert(at, (r, i));
            }
        }

        public string Monster { get; }

        private Rule Default => _default ??= MonsterRuleLogic.DefaultOf(_rules);

        /// <summary>
        /// The rule that gives the monster <paramref name="field"/>, <paramref name="applied"/>
        /// being the rule that applies to it: that one when it sets the field, else the most
        /// specific other rule naming the monster that does, else the DEFAULT line.
        /// </summary>
        public Rule Source(Rule applied, string field)
        {
            if (MonsterRuleLogic.IsDefault(applied) || Sets(applied, field)) return applied;
            foreach (var (r, _) in _named)
                if (!ReferenceEquals(r, applied) && Sets(r, field)) return r;
            return Default;
        }

        /// <summary>
        /// The rule <paramref name="field"/> comes from when <paramref name="rule"/> does not set
        /// it: the most specific of the rules naming a monster of its name that rank below it and
        /// set the field (an earlier rule of the same name ranks above; a rule with a match
        /// expression is not counted), else the DEFAULT line.
        /// </summary>
        public Rule Parent(Rule rule, string field)
        {
            if (MonsterRuleLogic.IsDefault(rule)) return rule;
            if (!rule.Name.Equals(Monster, StringComparison.OrdinalIgnoreCase)) return For(_rules, rule.Name).Parent(rule, field);
            int own = PlaceOf(rule);
            foreach (var (r, at) in _named)
            {
                if (ReferenceEquals(r, rule) || (at < own && r.Name.Equals(rule.Name, StringComparison.OrdinalIgnoreCase))) continue;
                if (Sets(r, field)) return r;
            }
            return Default;
        }

        /// <summary>Where the rule is in the list; past its end for one that is not in it.</summary>
        private int PlaceOf(Rule rule)
        {
            if (ReferenceEquals(rule, _placed)) return _place;
            _placed = rule;
            _place = int.MaxValue;
            for (int i = 0; i < _rules.Count; i++)
                if (ReferenceEquals(_rules[i], rule))
                {
                    _place = i;
                    break;
                }
            return _place;
        }

        /// <summary><see cref="MonsterInherit.Of"/> for this monster.</summary>
        public Origin Of(Rule shown, bool own, string field) =>
            own ? new(Sets(shown, field), Parent(shown, field)) : new(false, Source(shown, field));

        /// <summary><see cref="MonsterInherit.Effective"/> for this monster.</summary>
        public Rule Effective(Rule applied)
        {
            if (applied.Set == null || MonsterRuleLogic.IsDefault(applied)) return applied;
            Rule given = applied.Clone();
            Take(applied, given);
            return given;
        }

        internal void Take(Rule applied, Rule into)
        {
            foreach (Field f in All)
            {
                Rule source = Source(applied, f.Name);
                if (!MonsterRuleLogic.IsDefault(source)) f.Copy(source, into);
            }
        }
    }

    /// <summary><see cref="Chain.Source"/>, for one field.</summary>
    public static Rule Source(IReadOnlyList<Rule> rules, string monsterName, Rule applied, string field) =>
        MonsterRuleLogic.IsDefault(applied) || Sets(applied, field) ? applied : For(rules, monsterName).Source(applied, field);

    /// <summary>
    /// The rule stops setting <paramref name="field"/> and inherits it again. A rule without a
    /// list sets every field, so it gets a list of all the others.
    /// </summary>
    public static void Release(Rule r, string field)
    {
        r.Set ??= new List<string>(FieldNames);
        r.Set.RemoveAll(n => n.Equals(field, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The rule holds a weapon, off hand or pet picked in the Full view.</summary>
    public static bool HasPick(Rule r) =>
        (r.WeaponPick ?? 0) != 0 || (r.OffhandPick ?? 0) != 0 || !string.IsNullOrEmpty(r.PetPick);

    /// <summary>A rule that is there only to hold picks: marked so (Rule.PicksOnly), setting
    /// nothing and holding one. It covers no monster until it sets a field.</summary>
    public static bool IsPickRule(Rule r) => r.PicksOnly && r.Set is { Count: 0 } && HasPick(r) && !MonsterRuleLogic.IsDefault(r);

    /// <summary>Has a rule that only holds picks cover its monster with nothing else changed: it
    /// takes the priority it shows. Any other rule is left alone.</summary>
    public static void Cover(Rule r)
    {
        if (IsPickRule(r)) Mark(r, "Priority");
    }

    /// <summary>
    /// RynthAi reads a pick field left out as that of its stored rule of the same name and match
    /// expression, in list order. Of two such rules, one removed or moved would pass its picks to
    /// the other: so both say what they hold, 0 or "" for nothing. Run on a list as read, before
    /// a change, and on the list sent.
    /// </summary>
    public static void SpellOutPicks(IReadOnlyList<Rule> rules)
    {
        if (!Inherits(rules)) return;
        for (int i = 0; i < rules.Count; i++)
            for (int j = i + 1; j < rules.Count; j++)
            {
                Rule a = rules[i], b = rules[j];
                if (MonsterRuleLogic.IsDefault(a) || !a.Name.Equals(b.Name, StringComparison.OrdinalIgnoreCase)
                    || !(a.MatchExpression ?? "").Equals(b.MatchExpression ?? "", StringComparison.OrdinalIgnoreCase)) continue;
                SayPicks(a);
                SayPicks(b);
            }
    }

    private static void SayPicks(Rule r)
    {
        r.WeaponPick ??= 0;
        r.OffhandPick ??= 0;
        r.PetPick ??= "";
    }

    /// <summary>
    /// The two rules say the same of their own: name, category, match expression, which fields they
    /// set and what those hold, and the picks. What a rule only inherits is not compared, nor are
    /// the weapon names RynthAi fills in.
    /// </summary>
    public static bool SameOwn(Rule a, Rule b)
    {
        if (!a.Name.Equals(b.Name, StringComparison.OrdinalIgnoreCase) || a.PicksOnly != b.PicksOnly
            || !(a.Category ?? "").Equals(b.Category ?? "", StringComparison.Ordinal)
            || !(a.MatchExpression ?? "").Equals(b.MatchExpression ?? "", StringComparison.Ordinal)) return false;
        foreach (Field f in All)
            if (Sets(a, f.Name) != Sets(b, f.Name) || (Sets(a, f.Name) && !f.Same(a, b))) return false;
        return (a.WeaponPick ?? 0) == (b.WeaponPick ?? 0) && (a.OffhandPick ?? 0) == (b.OffhandPick ?? 0)
            && (a.PetPick ?? "").Equals(b.PetPick ?? "", StringComparison.Ordinal);
    }

    /// <summary>
    /// Takes the rule at <paramref name="at"/> out of the list. One that covers monsters and holds
    /// picks stays for the picks, setting nothing; one with a match expression, which no pick
    /// counts on, goes whole, as does one that only held picks.
    /// </summary>
    public static void Drop(List<Rule> rules, int at)
    {
        Rule r = rules[at];
        if (HasPick(r) && !IsPickRule(r) && string.IsNullOrWhiteSpace(r.MatchExpression))
        {
            r.Set = new List<string>();
            r.PicksOnly = true;
        }
        else rules.RemoveAt(at);
    }

    /// <summary><see cref="Chain.Parent"/>, for one field.</summary>
    public static Rule Parent(IReadOnlyList<Rule> rules, Rule rule, string field) =>
        MonsterRuleLogic.IsDefault(rule) ? rule : For(rules, rule.Name).Parent(rule, field);

    /// <summary>A field of the rule being looked at. Set: the rule sets it, and From is where it
    /// would come from otherwise. Not set: From is the rule that gives it.</summary>
    public readonly record struct Origin(bool Set, Rule From);

    /// <summary>
    /// <paramref name="field"/> of <paramref name="shown"/>. <paramref name="own"/>: it is the
    /// rule being edited; else it is what covers the monster <paramref name="monsterName"/>, which
    /// has no rule of its own, and nothing is set on that monster yet.
    /// </summary>
    public static Origin Of(IReadOnlyList<Rule> rules, string monsterName, Rule shown, bool own, string field)
    {
        if (!own) return new(false, Source(rules, monsterName, shown, field));
        return new(Sets(shown, field), Parent(rules, shown, field));
    }

    /// <summary>
    /// What a monster covered by <paramref name="applied"/> is given: that rule itself when it sets
    /// every field, else a copy of it with each field from the rule that gives it
    /// (<see cref="Source"/>). A field only DEFAULT sets stays as RynthAi wrote it there: the value,
    /// or the one that means "as DEFAULT".
    /// </summary>
    public static Rule Effective(IReadOnlyList<Rule> rules, string monsterName, Rule applied) =>
        applied.Set == null || MonsterRuleLogic.IsDefault(applied) ? applied : For(rules, monsterName).Effective(applied);

    /// <summary>
    /// Turns <paramref name="made"/>, a new rule for <paramref name="monsterName"/> taken from
    /// <paramref name="from"/> (the rule that covered it; null = Default alone), into one that sets
    /// nothing yet. It holds what the monster is given now, so a first change starts from that.
    /// </summary>
    public static void StartInheriting(IReadOnlyList<Rule> rules, string monsterName, Rule made, Rule? from)
    {
        if (from != null) For(rules, monsterName).Take(from, made);
        made.Set = new List<string>();
    }
}
