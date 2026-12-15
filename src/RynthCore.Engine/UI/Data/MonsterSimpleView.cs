// ============================================================================
//  RynthCore.Engine - UI/Data/MonsterSimpleView.cs
//  The Monsters panel's Simple view, decided without drawing: which rules it
//  lists and their tags, what differs from Default, how an edit finds a listed
//  rule again, the column widths, and the saved choice between Simple and Full.
//  The Simple view is the rules only: nothing learned, no monsters without one.
//  RuleTarget is how every rule editor (the Simple view's, Monster Detail's, the
//  Classic tab's) names the rule it shows and changes.
//  Compiled into tools\MonsterPanelTests.
// ============================================================================

using System;
using System.Collections.Generic;
using Rule = RynthCore.Engine.UI.Panels.MonstersPanel.Rule;

namespace RynthCore.Engine.UI.Data;

internal static class MonsterSimpleView
{
    // ── The view choice ──────────────────────────────────────────────────

    /// <summary>Saved per PC beside the column widths (PanelColumnStore). Nothing saved = Full.</summary>
    public const string ViewKey = "Damage2.simple";

    public static bool IsSimple(float saved) => saved == 1f;

    public static float Saved(bool simple) => simple ? 1f : 0f;

    // ── Finding a listed rule ────────────────────────────────────────────

    /// <summary>Which rule: its name, its match expression, and which of the like-named it is (a
    /// list can hold two rules of one name). How an edit finds the rule again in a list read
    /// afresh.</summary>
    public readonly record struct RuleKey(string Name, string Expression, int Nth);

    public static readonly RuleKey DefaultKey = new("Default", "", 0);

    public static bool IsDefaultKey(RuleKey key) => key.Name.Equals("Default", StringComparison.OrdinalIgnoreCase);

    private static bool Matches(Rule r, string name, string expression) =>
        r.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && (r.MatchExpression ?? "").Equals(expression, StringComparison.Ordinal);

    public static RuleKey KeyOf(IReadOnlyList<Rule> rules, Rule rule)
    {
        if (MonsterRuleLogic.IsDefault(rule)) return DefaultKey;
        string expression = rule.MatchExpression ?? "";
        int nth = 0;
        foreach (Rule r in rules)
        {
            if (ReferenceEquals(r, rule)) break;
            if (Matches(r, rule.Name, expression)) nth++;
        }
        return new(rule.Name, expression, nth);
    }

    /// <summary>The key the rule <paramref name="key"/> names will have once its match expression is
    /// <paramref name="expression"/>; <paramref name="key"/> itself when the rule is gone.</summary>
    public static RuleKey Retyped(IReadOnlyList<Rule> rules, RuleKey key, string expression) => Rekeyed(rules, key, null, expression);

    /// <summary>The same once its name is <paramref name="name"/>.</summary>
    public static RuleKey Renamed(IReadOnlyList<Rule> rules, RuleKey key, string name) => Rekeyed(rules, key, name, null);

    private static RuleKey Rekeyed(IReadOnlyList<Rule> rules, RuleKey key, string? name, string? expression)
    {
        Rule? rule = Find(rules, key);
        if (rule == null || MonsterRuleLogic.IsDefault(rule)) return key;
        name ??= rule.Name;
        expression ??= rule.MatchExpression ?? "";
        int nth = 0;
        foreach (Rule r in rules)
        {
            if (ReferenceEquals(r, rule)) break;
            if (!MonsterRuleLogic.IsDefault(r) && Matches(r, name, expression)) nth++;
        }
        return new(name, expression, nth);
    }

    /// <summary>The rule <paramref name="key"/> names, null when it is gone. The Default key gives the
    /// DEFAULT line, null when the list has none.</summary>
    public static Rule? Find(IReadOnlyList<Rule> rules, RuleKey key)
    {
        int nth = 0;
        foreach (Rule r in rules)
        {
            if (IsDefaultKey(key)) { if (MonsterRuleLogic.IsDefault(r)) return r; continue; }
            if (MonsterRuleLogic.IsDefault(r) || !Matches(r, key.Name, key.Expression)) continue;
            if (nth++ == key.Nth) return r;
        }
        return null;
    }

    /// <summary>What a panel says when the rule it asked about is no longer as it was.</summary>
    public const string ListChanged = "The rule list changed since you asked, so nothing was removed.";

    /// <summary>
    /// The removal of a listed rule, from the question to its answer. RynthAi's list can change in
    /// between, and a key then leads to another rule of the name; so the rule and the number like
    /// it are kept as they stood, and the rule is taken out only while the list still has both.
    /// </summary>
    public sealed class Removal
    {
        private const int Waiting = 0, Done = 1, NotDone = 2;
        private readonly Rule _asked;
        private readonly int _alike;
        // Set where the removal runs (RynthAi's thread), read by the panel that asked.
        private volatile int _answer = Waiting;

        private Removal(RuleKey key, Rule asked, int alike) { Key = key; _asked = asked; _alike = alike; }

        public RuleKey Key { get; }
        /// <summary>The rule has been taken out.</summary>
        public bool Removed => _answer == Done;
        /// <summary>The list no longer had the rule as it was asked about: nothing was removed.</summary>
        public bool Refused => _answer == NotDone;

        /// <summary>The question about the rule <paramref name="key"/> names; null when there is no
        /// such rule, or it is the DEFAULT line.</summary>
        public static Removal? Of(IReadOnlyList<Rule> rules, RuleKey key)
        {
            if (IsDefaultKey(key) || Find(rules, key) is not { } rule) return null;
            Rule asked = rule.Clone();
            if (asked.Set != null) asked.Set = new List<string>(asked.Set);
            return new Removal(key, asked, Alike(rules, key));
        }

        /// <summary>Takes the rule asked about out of <paramref name="rules"/>, but for the picks it
        /// holds (MonsterInherit.Drop). False, and <see cref="Refused"/>, when they no longer have
        /// it as it was.</summary>
        public bool From(List<Rule> rules)
        {
            Rule? rule = Find(rules, Key);
            if (rule == null || Alike(rules, Key) != _alike || !MonsterInherit.SameOwn(rule, _asked))
            {
                _answer = NotDone;
                return false;
            }
            MonsterInherit.Drop(rules, rules.IndexOf(rule));
            _answer = Done;
            return true;
        }

        private static int Alike(IReadOnlyList<Rule> rules, RuleKey key)
        {
            int alike = 0;
            foreach (Rule r in rules)
                if (!MonsterRuleLogic.IsDefault(r) && Matches(r, key.Name, key.Expression)) alike++;
            return alike;
        }
    }

    /// <summary>The key of the rule "Add target" selects: the monster's own exact-name rule, which it
    /// may already have, else the one about to be made.</summary>
    public static RuleKey TargetKey(IReadOnlyList<Rule> rules, string target)
    {
        int own = MonsterRuleLogic.OwnAt(rules, target);
        return own >= 0 ? KeyOf(rules, rules[own]) : new(target, "", 0);
    }

    /// <summary>The key of the rule Add by name ends on (MonsterRuleLogic.AddNameRule): the one
    /// already there, else the one about to be made, where it will be. Null for a name that adds
    /// nothing. <paramref name="rules"/> is not changed.</summary>
    public static RuleKey? AddKey(IReadOnlyList<Rule> rules, string name, string expression)
    {
        var after = new List<Rule>(rules);
        Rule? rule = MonsterRuleLogic.AddNameRule(after, name, expression, out _);
        return rule == null ? null : KeyOf(after, rule);
    }

    // ── What an editor works on ──────────────────────────────────────────

    /// <summary>The rule an editor shows and changes: a listed one by its key (Default's among them),
    /// or a monster's by its name, which shows the rule it follows (MonsterRuleLogic.Applying) until a
    /// change gives it one of its own (EnsureOwnRule).</summary>
    public readonly record struct RuleTarget(RuleKey Key, bool ByMonster)
    {
        public static RuleTarget Listed(RuleKey key) => new(key, false);

        /// <summary>What a change to a monster's row changes: the rule its cells show when that is
        /// its own (<paramref name="shown"/>, MonsterRuleLogic.Applying), by its key, so that it is
        /// that rule and no other of the name; else the monster's by name, which gets it one.</summary>
        public static RuleTarget OfRow(IReadOnlyList<Rule> rules, string name, MonsterRuleLogic.AppliedRule? shown) =>
            shown is { Origin: MonsterRuleLogic.RuleOrigin.Own } own ? Listed(KeyOf(rules, own.Rule)) : OfMonster(name);

        public static RuleTarget OfMonster(string name) =>
            name.Equals("Default", StringComparison.OrdinalIgnoreCase) ? Listed(DefaultKey) : new(new RuleKey(name, "", 0), true);

        /// <summary>What a listed rule's page edits: the monster's, when the rule is the one its name
        /// leads to (the first of exactly that name); else that rule and no other.</summary>
        public static RuleTarget PageOf(IReadOnlyList<Rule> rules, RuleKey key) =>
            !IsDefaultKey(key) && !string.IsNullOrWhiteSpace(key.Name) && Find(rules, key) != null && TargetKey(rules, key.Name).Equals(key)
                ? OfMonster(key.Name) : Listed(key);

        public bool IsDefault => IsDefaultKey(Key);

        /// <summary>The rule shown; null when a listed rule is gone.</summary>
        public Rule? Shown(IReadOnlyList<Rule> rules) =>
            IsDefault ? MonsterRuleLogic.DefaultOf(rules)
            : ByMonster ? MonsterRuleLogic.Edits(rules, Key.Name).Rule
            : Find(rules, Key);

        /// <summary>The rule shown when it is the target's own: the listed rule, or the monster's rule
        /// of exactly its name. Null for Default, and for a monster without one.</summary>
        public Rule? Own(IReadOnlyList<Rule> rules)
        {
            if (IsDefault) return null;
            if (!ByMonster) return Find(rules, Key);
            int own = MonsterRuleLogic.OwnAt(rules, Key.Name);
            return own >= 0 ? rules[own] : null;
        }

        /// <summary>The rule a change is made in, in a list read afresh: a monster without a rule of its
        /// own, and a list without a DEFAULT line, get one first. Null when a listed rule is gone.</summary>
        public Rule? Edited(List<Rule> rules) =>
            IsDefault || ByMonster ? MonsterRuleLogic.EnsureOwnRule(rules, Key.Name) : Find(rules, Key);
    }

    // ── The list ─────────────────────────────────────────────────────────

    /// <summary>A listed rule. NameContains: it is acting as a group rule, not as one met monster's.
    /// IfTag: its match expression, shortened ("" without one).</summary>
    public readonly record struct Listed(Rule Rule, RuleKey Key, bool NameContains, string IfTag);

    private const int IfLength = 24;

    /// <summary>Every rule but Default, in list order, those whose name contains
    /// <paramref name="search"/>. <paramref name="tags"/> knows the monsters the panel does.</summary>
    public static List<Listed> List(IReadOnlyList<Rule> rules, GroupTags tags, string search)
    {
        var listed = new List<Listed>(rules.Count);
        foreach (Rule r in rules)
        {
            if (MonsterRuleLogic.IsDefault(r)) continue;
            if (search.Length > 0 && r.Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0) continue;
            listed.Add(new(r, KeyOf(rules, r), !MonsterInherit.IsPickRule(r) && tags.IsGroup(r.Name), IfText(r.MatchExpression)));
        }
        return listed;
    }

    /// <summary>
    /// Whether a rule of this name is acting as a group rule: anything but the exact name of one
    /// known monster that no other known monster's name contains. (A rule with no name, an
    /// expression alone, is not tagged: it names nothing.)
    /// </summary>
    public static bool IsGroup(string ruleName, IReadOnlyCollection<string> monsters)
    {
        if (string.IsNullOrWhiteSpace(ruleName)) return false;
        bool exact = false;
        int others = 0;
        foreach (string m in monsters)
        {
            if (m.Equals(ruleName, StringComparison.OrdinalIgnoreCase)) exact = true;
            else if (m.IndexOf(ruleName, StringComparison.OrdinalIgnoreCase) >= 0) others++;
        }
        return !exact || others > 0;
    }

    /// <summary>
    /// <see cref="IsGroup"/> for each rule name, searched for once and kept until the monsters
    /// known change: with the names of rules and monsters as they were, nothing is searched again.
    /// </summary>
    public sealed class GroupTags
    {
        private readonly HashSet<string> _monsters = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, bool> _group = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>How many rule names have been searched for, in all.</summary>
        public int Searches { get; private set; }

        /// <summary>The monsters known now, in any order. Other names than before drop what was kept.</summary>
        public void Know(IReadOnlyList<string> monsters)
        {
            if (_monsters.SetEquals(monsters)) return;
            _monsters.Clear();
            _monsters.UnionWith(monsters);
            _group.Clear();
        }

        public bool IsGroup(string ruleName)
        {
            if (_group.TryGetValue(ruleName, out bool group)) return group;
            Searches++;
            group = MonsterSimpleView.IsGroup(ruleName, _monsters);
            _group.Add(ruleName, group);
            return group;
        }
    }

    public static string IfText(string? expression)
    {
        string e = (expression ?? "").Trim();
        if (e.Length == 0) return "";
        return "if: " + (e.Length <= IfLength ? e : e.Substring(0, IfLength - 1) + "…");
    }

    public static string ShownName(Rule r) => string.IsNullOrWhiteSpace(r.Name) ? "(any monster)" : r.Name;

    /// <summary>The line under the editor's title: which monsters the rule is used for.</summary>
    public static string UsedFor(Rule r, bool nameContains)
    {
        if (MonsterRuleLogic.IsDefault(r)) return "Used for every monster no other rule covers";
        if (MonsterInherit.IsPickRule(r)) return "Only holds what was picked for " + r.Name + " in the Full view, until something is set here";
        string used = string.IsNullOrWhiteSpace(r.Name) ? "Used for any monster"
            : nameContains ? "Used for every monster with “" + r.Name + "” in its name"
            : "Used for " + r.Name;
        return string.IsNullOrWhiteSpace(r.MatchExpression) ? used : used + ", while " + r.MatchExpression.Trim() + " is true";
    }

    // ── Against Default ──────────────────────────────────────────────────

    /// <summary>Which of a rule's settings differ from Default's. Rules are full copies, so "differs"
    /// is all there is to say: nothing follows Default by itself yet.</summary>
    public readonly record struct Differences(bool Weapon, bool Damage, bool Priority, bool Debuffs, bool Shapes);

    /// <summary><paramref name="defaultWeapon"/> is the DEFAULT line's weapon
    /// (MonsterRuleLogic.DefaultWeapon). A rule with no weapon uses it, so it does not differ.</summary>
    public static Differences FromDefault(Rule r, Rule def, uint defaultWeapon)
    {
        if (MonsterRuleLogic.IsDefault(r)) return default;
        bool debuffs = ExVulnDiffers(r, def) || CustomDiffers(r, def)
            || AnyDiffers(r, def, DamageCommands.DebuffDefs) || AnyDiffers(r, def, DamageCommands.VoidDebuffDefs);
        return new(
            Weapon: r.WeaponId != 0 && unchecked((uint)r.WeaponId) != defaultWeapon,
            Damage: !SameText(r.DamageType, def.DamageType, "Auto"),
            Priority: r.Priority != def.Priority,
            Debuffs: debuffs,
            Shapes: AnyDiffers(r, def, DamageCommands.ShapeDefs));
    }

    public static bool ExVulnDiffers(Rule r, Rule def) => !MonsterRuleLogic.IsDefault(r) && !SameText(r.ExVuln, def.ExVuln, "None");

    public static bool CustomDiffers(Rule r, Rule def) => !MonsterRuleLogic.IsDefault(r) && !SameText(r.CustomDebuffs, def.CustomDebuffs, "");

    public static bool ToggleDiffers(Rule r, Rule def, string field) =>
        !MonsterRuleLogic.IsDefault(r) && r.GetToggle(field) != def.GetToggle(field);

    private static bool AnyDiffers(Rule r, Rule def, (string Field, string Label, string Tip)[] defs)
    {
        foreach (var d in defs)
            if (r.GetToggle(d.Field) != def.GetToggle(d.Field)) return true;
        return false;
    }

    private static bool SameText(string? a, string? b, string unset)
    {
        string x = string.IsNullOrWhiteSpace(a) ? unset : a.Trim(), y = string.IsNullOrWhiteSpace(b) ? unset : b.Trim();
        return x.Equals(y, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A rule's debuffs as short words, each with the rule field it comes from: the ticked
    /// ones, an extra vuln, and "own" for typed-in ones. Empty = none.</summary>
    public static List<(string Word, string Field)> Debuffs(Rule r)
    {
        var words = new List<(string, string)>();
        foreach (var d in DamageCommands.DebuffDefs) if (r.GetToggle(d.Field)) words.Add((d.Label, d.Field));
        foreach (var d in DamageCommands.VoidDebuffDefs) if (r.GetToggle(d.Field)) words.Add((d.Label, d.Field));
        if (!SameText(r.ExVuln, "None", "None")) words.Add(("+" + r.ExVuln + " vuln", "ExVuln"));
        if (!string.IsNullOrWhiteSpace(r.CustomDebuffs)) words.Add(("+own", "CustomDebuffs"));
        return words;
    }

    /// <summary>Every field the Debuffs cell can show.</summary>
    public static readonly string[] DebuffFields = DebuffFieldNames();

    private static string[] DebuffFieldNames()
    {
        var names = new List<string>();
        foreach (var d in DamageCommands.DebuffDefs) names.Add(d.Field);
        foreach (var d in DamageCommands.VoidDebuffDefs) names.Add(d.Field);
        names.Add("ExVuln");
        names.Add("CustomDebuffs");
        return names.ToArray();
    }

    /// <summary>The Weapon cell: the rule's weapon, or what applies instead (the DEFAULT line's
    /// weapon, else Auto). Id 0 = Auto.</summary>
    public static (uint Id, bool Own) Weapon(Rule r, uint defaultWeapon) =>
        r.WeaponId != 0 && !MonsterRuleLogic.IsDefault(r) ? (unchecked((uint)r.WeaponId), true) : (defaultWeapon, false);

    // ── Removing ─────────────────────────────────────────────────────────

    /// <summary>What the remove confirmation says: which known monsters use the rule.</summary>
    public static string RemoveText(IReadOnlyList<Rule> rules, Rule rule, IEnumerable<string> monsters)
    {
        const string Learned = "HP and what has been learned.";
        if (MonsterInherit.IsPickRule(rule))
            return "Drops what was picked for " + rule.Name + " in the Full view (" + PickKinds(rule) + ").\nKept: " + Learned;
        var users = new List<string>();
        bool conditional = !string.IsNullOrWhiteSpace(rule.MatchExpression);
        foreach (string m in monsters)
        {
            Rule? shown = MonsterRuleLogic.CoveringRule(rules, m);
            if (ReferenceEquals(shown, rule) || (conditional && MonsterRuleLogic.Conditionals(rules, m, shown).Contains(rule))) users.Add(m);
        }
        string used = users.Count == 0 ? "No monster met so far uses it."
            : "Used by " + MonsterRuleLogic.NameList(users) + (users.Count == 1 ? ": it then follows its next rule or Default." : ": they then follow their next rule or Default.");
        string stays = MonsterInherit.HasPick(rule) && !conditional ? "\nIt stays listed, holding only what was picked for " + rule.Name + "." : "";
        return "Drops the rule and everything set in it.\n" + used + stays + "\nKept: weapons, off hands and pets picked per monster, " + Learned;
    }

    /// <summary>What "Delete rule" on a rule's own page asks, and the removal its Yes sends.</summary>
    public readonly record struct Deletion(Removal Asked, string Title, string Text);

    /// <summary>The question about the rule <paramref name="target"/>'s page works on (a page opened
    /// by name: the rule of that name an edit changes): what dropping it takes and what stays
    /// (<see cref="RemoveText"/>). Null when there is no such rule.</summary>
    public static Deletion? AskDelete(IReadOnlyList<Rule> rules, RuleTarget target, IEnumerable<string> monsters)
    {
        if (target.Own(rules) is not { } rule || Removal.Of(rules, KeyOf(rules, rule)) is not { } asked) return null;
        string title = MonsterInherit.IsPickRule(rule) ? "Drop what was picked for " + ShownName(rule) + "?"
            : "Delete the rule " + ShownName(rule) + "?";
        return new(asked, title, RemoveText(rules, rule, monsters));
    }

    /// <summary>What the debuff popup of a monster says that is made of its name: its title, and for
    /// a monster with a rule of its own the button back from it and that button's tooltip (else both
    /// ""). Made when the popup's other texts are, not as it is drawn.</summary>
    public readonly record struct DebuffPopupText(string Title, string Back, string BackTip);

    public static DebuffPopupText DebuffPopup(IReadOnlyList<Rule> rules, string name, bool own)
    {
        string title = "Debuffs · " + name;
        if (!own) return new(title, "", "");
        string back = MonsterRuleLogic.BackTo(MonsterRuleLogic.WithoutOwn(rules, name));
        return new(title, "Back to " + back + "###db_back",
            "Drop this monster's own rule (priority, damage, debuffs, spell shapes and the rest) and follow " + back + " again (asks first).");
    }

    private static string PickKinds(Rule r)
    {
        var kinds = new List<string>(3);
        if ((r.WeaponPick ?? 0) != 0) kinds.Add("weapon");
        if ((r.OffhandPick ?? 0) != 0) kinds.Add("off hand");
        if (!string.IsNullOrEmpty(r.PetPick)) kinds.Add("pet");
        return string.Join(", ", kinds);
    }

    // ── Columns ──────────────────────────────────────────────────────────

    public const int SimpleName = 0, SimpleWeapon = 1, SimpleDamage = 2, SimplePriority = 3, SimpleDebuffs = 4, SimpleSpells = 5,
        SimpleRemove = 6;

    private static readonly float[] Fixed = { 0, 176, 80, 66, 150, 100, 30 };

    /// <summary>The monster column's least width: room for a short name, its "name contains" tag
    /// and the clear space before the weapon.</summary>
    public const float NameMin = 132;

    private const float DamageMin = 56, PriorityMin = 54, WideMin = 60, SpellsMin = 52;   // the headers stay whole
    private const float NameLeast = 100;   // where even the others' least widths leave no more
    private const float DebuffCountW = 36, NameLast = 60;
    /// <summary>Room for the columns' least widths with the monster's at <see cref="NameLeast"/>;
    /// in less, columns give way.</summary>
    private const float AllColumns = NameLeast + WideMin + DamageMin + PriorityMin + WideMin + SpellsMin + 30;

    /// <summary>
    /// The Simple view's column widths in <paramref name="available"/> pixels, the gaps between
    /// all the columns taken off already. In a wide panel the monster takes what the others leave.
    /// In a narrow one Damage and Priority narrow a little, then Weapon, Debuffs and Spells give up
    /// what the monster needs to keep <see cref="NameMin"/>; narrower still, the monster gives some
    /// of that up too. Where that is not enough Spells is left out (width 0), its
    /// <paramref name="gap"/> with it, and then Debuffs only counts them (<see cref="CountsDebuffs"/>).
    /// </summary>
    public static float[] Widths(float available, float gap)
    {
        float k = Math.Clamp(available / 760f, 0.55f, 1f);
        var w = new float[Fixed.Length];
        w[SimpleDamage] = Math.Max(DamageMin, MathF.Round(Fixed[SimpleDamage] * k));
        w[SimplePriority] = Math.Max(PriorityMin, MathF.Round(Fixed[SimplePriority] * k));
        w[SimpleRemove] = Fixed[SimpleRemove];
        bool spells = available >= AllColumns;
        float room = spells ? available : available + gap;
        float left = room - NameMin - w[SimpleDamage] - w[SimplePriority] - w[SimpleRemove];
        float share = Math.Min(1f, left / (Fixed[SimpleWeapon] + Fixed[SimpleDebuffs] + (spells ? Fixed[SimpleSpells] : 0)));
        w[SimpleWeapon] = Math.Max(WideMin, MathF.Floor(Fixed[SimpleWeapon] * share));
        w[SimpleDebuffs] = Math.Max(WideMin, MathF.Floor(Fixed[SimpleDebuffs] * share));
        if (spells) w[SimpleSpells] = Math.Max(SpellsMin, MathF.Floor(Fixed[SimpleSpells] * share));
        else if (Fixed[SimpleDebuffs] * share < WideMin)
        {
            w[SimpleDebuffs] = DebuffCountW;
            w[SimpleWeapon] = Math.Clamp(MathF.Floor(left - DebuffCountW), WideMin, Fixed[SimpleWeapon]);
        }
        float used = 0;
        for (int i = 1; i < w.Length; i++) used += w[i];
        w[SimpleName] = Math.Max(spells ? NameLeast : NameLast, room - used);
        return w;
    }

    /// <summary>The Debuffs column of <paramref name="widths"/> has no room for their words: it
    /// shows how many there are.</summary>
    public static bool CountsDebuffs(float[] widths) => widths[SimpleDebuffs] < WideMin;

    /// <summary>Where each column of <paramref name="widths"/> starts, the first at
    /// <paramref name="start"/>: a <paramref name="gap"/> after each one that is shown.</summary>
    public static void Positions(float[] widths, float start, float gap, float[] x)
    {
        x[0] = start;
        for (int i = 1; i < widths.Length; i++) x[i] = x[i - 1] + (widths[i - 1] > 0 ? widths[i - 1] + gap : 0);
    }

    // ── A row's name and tags ────────────────────────────────────────────

    /// <summary>The space kept clear at the end of the monster column, besides the gap between
    /// columns.</summary>
    public const float NameClear = 8;
    public const float TagGap = 8;
    private const float NameFloor = 48, TagFloor = 40;

    /// <summary>How the monster column is shared out. <paramref name="room"/> is what may be drawn
    /// on; the other three are what the name and its two tags would take whole (0 = no such tag).
    /// The name is cut to make room for the tags, but not below a few letters; a tag that has no
    /// room even then is left out (width 0), so nothing reaches past <paramref name="room"/>. The
    /// "name contains" tag goes in whole or not at all; the condition's may be cut.</summary>
    public static (float Name, float Kind, float Condition) NameParts(float room, float name, float kind, float condition)
    {
        float floor = Math.Min(name, Math.Min(NameFloor, room));
        float free = room - floor;
        float kindW = kind > 0 && TagGap + kind <= free ? kind : 0;
        if (kindW > 0) free -= TagGap + kindW;
        bool conditionFits = condition > 0 && free - TagGap >= Math.Min(condition, TagFloor);
        float wanted = conditionFits ? TagGap + condition : 0;
        float nameW = Math.Min(name, floor + Math.Max(0, free - wanted));
        float used = nameW + (kindW > 0 ? TagGap + kindW : 0);
        float conditionW = conditionFits ? Math.Min(condition, room - used - TagGap) : 0;
        return (nameW, kindW, conditionW);
    }

    // ── The list and the editor under it ─────────────────────────────────

    private const float ListShare = 0.4f, EditorLeast = 60, EditorFloor = 40;   // the floor shows the editor's title line
    private const int ListRows = 4;

    /// <summary>How high the list is, of the <paramref name="room"/> it shares with the editor under
    /// it. The editor takes what it needs (<paramref name="editorWant"/>), but the list keeps at
    /// least two fifths of the room and four rows; the editor scrolls inside what is left.</summary>
    public static float ListHeight(float room, float editorWant, float rowH)
    {
        float least = Math.Max(room * ListShare, ListRows * rowH);
        float list = Math.Max(least, room - Math.Max(EditorLeast, editorWant));
        return MathF.Floor(Math.Max(rowH, Math.Min(list, room - EditorFloor)));
    }

    // ── Toggle rows in the editor ────────────────────────────────────────

    /// <summary>The padding inside and the gap between a row of toggle buttons whose labels are
    /// <paramref name="words"/> wide together: closed up when that is what keeps them on one line.
    /// OneLine = false: they wrap.</summary>
    public static (float Pad, float Gap, bool OneLine) ToggleSpacing(float words, int count, float width)
    {
        const float pad = 20, gap = 6, closePad = 12, closeGap = 4;
        if (words + count * pad + (count - 1) * gap <= width) return (pad, gap, true);
        if (words + count * closePad + (count - 1) * closeGap <= width) return (closePad, closeGap, true);
        return (pad, gap, false);
    }
}
