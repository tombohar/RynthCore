// ============================================================================
//  RynthCore.Engine - UI/Data/MetaRuleDraft.cs
//  The Classic look's Meta Rule window (2026-12-11), without ImGui so
//  Tools/MetaEditTests can check it: the rule being written, built from a
//  rule of the meta or new, and turned back into the rule Apply sends.
//
//  One condition and one action, each picked from a list with its value typed
//  under it (RynthAi's own conditions, actions and value formats). A rule whose condition
//  is All / Any / Not, or whose action is a DoAll, keeps its parts untouched:
//  this window shows them, the Meta panel edits them. Switching a plain
//  condition to All / Any / Not makes the old one its first part (Not: its
//  only part), as the Meta panel's "+ Add" does; switching back drops them.
//  Apply sends RynthAi's own add_rule / update_rule.
//
//  N and N2 (2026-12-11): a condition's counts and distances as numbers with
//  - and + (ConditionNumbers). RynthAi keeps them in the condition's value
//  ("count,distance", "name,count"): the number boxes edit those parts of it
//  and the text box the rest (an item name, a monster name, a spell id). A
//  value that doesn't read that way stays one typed value.
//
//  The window's layout and these behaviours are modelled on OpenAC MossTank's
//  meta rule editor (VTank style); the code is RynthSuite's own.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Globalization;

namespace RynthCore.Engine.UI.Data;

/// <summary>
/// Where a condition keeps its numbers in its value: <see cref="Parts"/> comma-separated parts, the
/// text part (-1: none), N's part and N2's part (-1: none), with their labels. A text part is
/// the first, so a comma in it (a regex) is read from the right.
/// </summary>
internal sealed record ConditionNumbers(int Parts, int TextPart, string TextLabel, int NPart, string NLabel, int N2Part, string N2Label, bool Decimal = false)
{
    /// <summary>The numbers of RynthAi condition <paramref name="condition"/>, or null when it has none.</summary>
    public static ConditionNumbers? For(int condition) => condition switch
    {
        5 => One("Slots"),
        6 or 21 => One("Seconds"),
        10 or 11 => new(2, 0, "Item name", 1, "Count", -1, ""),
        12 => new(3, 0, "Monster name (regex)", 2, "Count", 1, "Distance"),
        13 => new(2, -1, "", 0, "Count", 1, "Distance"),
        15 or 25 => One("Distance"),
        22 or 23 => new(2, 0, "Spell id", 1, "Seconds", -1, ""),
        24 => One("Burden %"),
        29 => One("Health"),
        30 => One("Health %"),
        31 => One("Mana"),
        32 => One("Mana %"),
        33 => One("Stamina"),
        34 => One("Vitae %"),
        MetaRuleEdit.NoKillsWithinMinutes => new(1, -1, "", 0, "Minutes", -1, "", Decimal: true),
        _ => null,
    };

    private static ConditionNumbers One(string label) => new(1, -1, "", 0, label, -1, "");

    public bool HasText => TextPart >= 0;
    public bool HasN2 => N2Part >= 0;

    /// <summary>The value's parts, or false when it doesn't read as this condition's numbers.</summary>
    public bool TrySplit(string value, out string[] parts)
    {
        parts = new string[Parts];
        for (int i = 0; i < Parts; i++) parts[i] = string.Empty;
        string v = value.Trim();
        if (v.Length == 0) return true;
        string[] cut;
        if (HasText)
        {
            // The text first, the numbers after its last commas.
            cut = new string[Parts];
            string rest = v;
            for (int i = Parts - 1; i > 0; i--)
            {
                int comma = rest.LastIndexOf(',');
                if (comma < 0) return false;
                cut[i] = rest[(comma + 1)..];
                rest = rest[..comma];
            }
            cut[0] = rest;
        }
        else
        {
            cut = v.Split(',');
            if (cut.Length != Parts) return false;
        }
        for (int i = 0; i < Parts; i++)
        {
            string part = cut[i].Trim();
            if (i != TextPart && part.Length > 0 && !TryNumber(part, out _)) return false;
            parts[i] = part;
        }
        return true;
    }

    /// <summary>The value from its parts (nothing at all when every part is empty).</summary>
    public string Join(string[] parts)
    {
        foreach (string part in parts) if (part.Trim().Length > 0) return string.Join(",", Array.ConvertAll(parts, x => x.Trim()));
        return string.Empty;
    }

    public static bool TryNumber(string text, out double value) =>
        double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);

    /// <summary><paramref name="text"/> one step on (- or +), never under 0: whole numbers stay whole.</summary>
    public string Step(string text, int delta)
    {
        double v = TryNumber(text, out double d) ? d : 0;
        v = Math.Max(0, v + delta);
        return Decimal ? v.ToString("0.##", CultureInfo.InvariantCulture) : Math.Round(v).ToString(CultureInfo.InvariantCulture);
    }
}

internal sealed class MetaRuleDraft
{
    public const int Always = 1;

    /// <summary>The rule this draft edits (a copy), or null for a new rule.</summary>
    public MetaRuleDto? Original { get; }
    /// <summary>Where <see cref="Original"/> was in the meta's rules when the draft was made (-1: new).</summary>
    public int Index { get; set; }

    public string State { get; set; }
    public int Condition { get; private set; }
    public string ConditionData { get; set; }
    public int Action { get; private set; }
    public string ActionData { get; set; }
    public List<MetaRuleDto> Children { get; } = new();
    public List<MetaRuleDto> ActionChildren { get; } = new();

    private MetaRuleDraft(MetaRuleDto? original, int index, MetaRuleDto from)
    {
        Original = original;
        Index = index;
        State = from.State;
        Condition = from.Condition;
        ConditionData = from.ConditionData;
        Action = from.Action;
        ActionData = from.ActionData;
        foreach (MetaRuleDto c in from.Children) Children.Add(c.Clone());
        foreach (MetaRuleDto a in from.ActionChildren) ActionChildren.Add(a.Clone());
    }

    /// <summary>A draft of rule <paramref name="index"/>.</summary>
    public static MetaRuleDraft Of(MetaRuleDto rule, int index) => new(rule.Clone(), index, rule);

    /// <summary>A new rule in <paramref name="state"/>: Always, no action (it does nothing until an action is picked).</summary>
    public static MetaRuleDraft New(string state) =>
        new(null, -1, new MetaRuleDto { State = string.IsNullOrWhiteSpace(state) ? "Default" : state, Condition = Always, Action = MetaRuleEdit.NoAction });

    public bool IsNew => Original == null;

    public static bool IsComposite(int condition) => condition is MetaRuleEdit.All or MetaRuleEdit.Any or MetaRuleEdit.Not;

    public bool ConditionComposite => IsComposite(Condition);

    /// <summary>This condition's numbers (N and N2), or null: none, or a value that doesn't read as them.</summary>
    public ConditionNumbers? Numbers =>
        !ConditionComposite && ConditionNumbers.For(Condition) is { } n && n.TrySplit(ConditionData, out _) ? n : null;

    /// <summary>What the condition's text box shows: the text part when it has numbers, else the whole value.</summary>
    public string ConditionText
    {
        get
        {
            if (Numbers is not { } n) return ConditionData;
            n.TrySplit(ConditionData, out string[] parts);
            return n.HasText ? parts[n.TextPart] : string.Empty;
        }
        set
        {
            if (Numbers is not { } n) { ConditionData = value; return; }
            if (!n.HasText) return;
            n.TrySplit(ConditionData, out string[] parts);
            parts[n.TextPart] = value;   // the first part: a comma in it is fine (the numbers are read from the right)
            ConditionData = n.Join(parts);
        }
    }

    /// <summary>N (<paramref name="second"/>: N2) as typed, or "" when the condition has none.</summary>
    public string NumberText(bool second)
    {
        if (Numbers is not { } n) return string.Empty;
        int at = second ? n.N2Part : n.NPart;
        if (at < 0) return string.Empty;
        n.TrySplit(ConditionData, out string[] parts);
        return parts[at];
    }

    /// <summary>Sets N (or N2) from what was typed: a number, or nothing; anything else is left out.</summary>
    public void SetNumber(bool second, string text)
    {
        if (Numbers is not { } n) return;
        int at = second ? n.N2Part : n.NPart;
        if (at < 0) return;
        string t = text.Trim();
        if (t.Length > 0 && !ConditionNumbers.TryNumber(t, out _)) return;
        n.TrySplit(ConditionData, out string[] parts);
        if (parts[at] == t) return;
        parts[at] = t;
        ConditionData = n.Join(parts);
    }

    /// <summary>N (or N2) one step down (-1) or up (+1).</summary>
    public void StepNumber(bool second, int delta)
    {
        if (Numbers is not { } n) return;
        int at = second ? n.N2Part : n.NPart;
        if (at < 0) return;
        n.TrySplit(ConditionData, out string[] parts);
        parts[at] = n.Step(parts[at], delta);
        ConditionData = n.Join(parts);
    }
    public bool ActionComposite => Action == MetaRuleEdit.DoAll;

    /// <summary>Picks the condition. Plain to All / Any / Not: the old condition becomes the first part.
    /// Between All and Any the parts stay; to Not, several parts go under one All. Back to plain: the parts go.</summary>
    public void SetCondition(int kind)
    {
        if (kind == Condition) return;
        bool wasComposite = ConditionComposite;
        if (IsComposite(kind))
        {
            if (!wasComposite)
            {
                Children.Clear();
                Children.Add(new MetaRuleDto { State = State, Condition = Condition, ConditionData = ConditionData.Trim() });
                ConditionData = string.Empty;
            }
            else if (kind == MetaRuleEdit.Not && Children.Count > 1)
            {
                var all = new MetaRuleDto { State = State, Condition = MetaRuleEdit.All };
                all.Children.AddRange(Children);
                Children.Clear();
                Children.Add(all);
            }
        }
        else if (wasComposite)
        {
            Children.Clear();
            ConditionData = string.Empty;
        }
        else
        {
            // Plain to plain: the text and N / N2 carry over (MossTank keeps them as you switch).
            ConditionNumbers? from = Numbers;
            string text = ConditionText;
            string nText = NumberText(false), n2Text = NumberText(true);
            Condition = kind;
            if (ConditionNumbers.For(kind) is { } to)
            {
                var parts = new string[to.Parts];
                for (int i = 0; i < parts.Length; i++) parts[i] = string.Empty;
                if (to.HasText) parts[to.TextPart] = text.Trim();
                if (from != null)
                {
                    parts[to.NPart] = nText;
                    if (to.HasN2) parts[to.N2Part] = n2Text;
                }
                ConditionData = to.Join(parts);
            }
            else
                ConditionData = from != null ? text : ConditionData;
            if (!MetaRuleEdit.ConditionTakesData(kind)) ConditionData = string.Empty;
            return;
        }
        Condition = kind;
    }

    /// <summary>Picks the action. Plain to All: the old action becomes the first step. Back to plain: the steps go.</summary>
    public void SetAction(int kind)
    {
        if (kind == Action) return;
        if (kind == MetaRuleEdit.DoAll)
        {
            ActionChildren.Clear();
            ActionChildren.Add(new MetaRuleDto { State = State, Action = Action, ActionData = ActionData.Trim() });
            ActionData = string.Empty;
        }
        else if (ActionComposite)
        {
            ActionChildren.Clear();
            ActionData = string.Empty;
        }
        Action = kind;
    }

    /// <summary>Why the state can't be used, or null. A blank one is Default.</summary>
    public string? StateProblem()
    {
        string s = State.Trim();
        if (s.Length > MetaStateName.MaxLength) return $"A state name is at most {MetaStateName.MaxLength} characters.";
        foreach (char c in s)
        {
            if (c is '{' or '}') return "A state name can't contain { or }.";
            if (char.IsControl(c)) return "A state name can't contain tabs or line breaks.";
        }
        return null;
    }

    /// <summary>The rule Apply sends: the original's name, on/off and the rest kept; what the draft changes set.</summary>
    public MetaRuleDto Build()
    {
        MetaRuleDto r = Original?.Clone() ?? new MetaRuleDto();
        string state = State.Trim();
        r.State = state.Length == 0 ? "Default" : state;
        r.Condition = Condition;
        r.ConditionData = ConditionComposite || !MetaRuleEdit.ConditionTakesData(Condition) ? string.Empty : ConditionData.Trim();
        r.Children.Clear();
        if (ConditionComposite) foreach (MetaRuleDto c in Children) r.Children.Add(c.Clone());
        r.Action = Action;
        r.ActionData = ActionComposite || !MetaRuleEdit.ActionTakesData(Action) ? string.Empty : ActionData.Trim();
        r.ActionChildren.Clear();
        if (ActionComposite) foreach (MetaRuleDto a in ActionChildren) r.ActionChildren.Add(a.Clone());
        return r;
    }

    /// <summary>True when Apply would change something (a new rule always would).</summary>
    public bool Changed => Original == null || !MetaRuleEdit.SameContent(Build(), Original);
}
