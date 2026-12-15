// ============================================================================
//  RynthCore.Engine - UI/Data/DamageCommands.Rules.cs
//  The Damage and Monsters panels' changes to the monster rules: each reads
//  RynthAi's list afresh, changes it and writes it back, on the pump thread.
//  Reaching RynthAi is left to the other half (DamageData.cs: Run,
//  FetchRulesJson, WriteRulesJson, SetDefaultWeapon), so that
//  tools\MonsterPanelTests compiles this file as is, with those four faked.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Text.Json;
using RynthCore.Engine.UI.Panels;

namespace RynthCore.Engine.UI.Data;

internal static partial class DamageCommands
{
    /// <summary>
    /// Changes the rule <paramref name="target"/> names on the plugin's latest rules (read fresh
    /// here, so a change can't clobber one made elsewhere); nothing when a listed rule is gone.
    /// Every change to a rule's settings goes through here. The rule then sets what changed, and
    /// <paramref name="sets"/>, the field a value was chosen for (MonsterInherit.Apply).
    /// </summary>
    public static void Edit(MonsterSimpleView.RuleTarget target, Action<MonstersPanel.Rule> edit, string? sets = null) => Run("edit rule", () =>
    {
        MonstersPanel.Payload? rules = FreshRules();
        if (rules == null) return;
        MonstersPanel.Rule? rule = target.Edited(rules.Rules);
        if (rule == null) return;
        MonsterInherit.Apply(rule, edit, sets);
        PushRules(rules.Rules);
    }, rules: true);

    /// <summary>Has the rule <paramref name="target"/> names stop setting <paramref name="field"/>,
    /// which it then inherits again. Nothing for a monster without a rule of its own.</summary>
    public static void Inherit(MonsterSimpleView.RuleTarget target, string field) => Run("inherit field", () =>
    {
        MonstersPanel.Payload? rules = FreshRules();
        MonstersPanel.Rule? rule = rules == null ? null : target.Own(rules.Rules);
        if (rule == null) return;
        MonsterInherit.Release(rule, field);
        PushRules(rules!.Rules);
    }, rules: true);

    /// <summary>
    /// <see cref="Edit"/> for a monster by name: one without a rule of its own gets one first
    /// (MonsterRuleLogic.EnsureOwnRule). "Default" changes Default itself.
    /// </summary>
    public static void EditRule(string name, Action<MonstersPanel.Rule> edit, string? sets = null) =>
        Edit(MonsterSimpleView.RuleTarget.OfMonster(name), edit, sets);

    /// <summary>Gives the monster <paramref name="name"/> a rule of its own that covers it, with
    /// nothing else changed; one that only held its picks is made to cover.</summary>
    public static void MakeOwnRule(string name) => EditRule(name, MonsterInherit.Cover);

    /// <summary>A rule's weapon (0 = none of its own). Default's goes in as its pick, which an older
    /// RynthAi keeps with the learned data, where it looks first: the DEFAULT line's own weapon is
    /// then cleared so that Auto means none.</summary>
    public static void SetRuleWeapon(MonsterSimpleView.RuleTarget target, uint weaponId)
    {
        if (!target.IsDefault)
        {
            Edit(target, rule => rule.WeaponId = unchecked((int)weaponId), "WeaponId");
            return;
        }
        SetDefaultWeapon(weaponId);
        Run("default rule weapon", () =>
        {
            MonstersPanel.Payload? rules = FreshRules();
            if (rules == null) return;
            if (MonsterRuleLogic.ClearDefaultWeapon(rules.Rules)) PushRules(rules.Rules);
        }, rules: true);
    }

    /// <summary>Makes <paramref name="name"/> follow Default again: drops its exact-name rule, but
    /// for the picks it holds (MonsterInherit.Drop).</summary>
    public static void ResetRule(string name) => Run("reset rule", () =>
    {
        MonstersPanel.Payload? rules = FreshRules();
        if (rules == null) return;
        int i = MonsterRuleLogic.OwnAt(rules.Rules, name);
        if (i < 0 || MonsterInherit.IsPickRule(rules.Rules[i])) return;
        MonsterInherit.Drop(rules.Rules, i);
        PushRules(rules.Rules);
    }, rules: true);

    /// <summary>Removes the listed rule <paramref name="asked"/> is about, if RynthAi's list still
    /// has it as it was asked about; <paramref name="asked"/> says afterwards which it was.</summary>
    public static void RemoveListed(MonsterSimpleView.Removal asked) => Run("remove rule", () =>
    {
        MonstersPanel.Payload? rules = FreshRules();
        if (rules != null && asked.From(rules.Rules)) PushRules(rules.Rules);
    }, rules: true);

    private static MonstersPanel.Payload? FreshRules()
    {
        string? json = FetchRulesJson();
        if (string.IsNullOrEmpty(json)) return null;
        MonstersPanel.Payload? p;
        try { p = JsonSerializer.Deserialize(json, MonstersPanelJsonContext.Default.Payload); }
        catch { return null; }
        // Never write back an empty or unloaded array: it would wipe the rules (Default included).
        if (p?.Rules == null || p.Rules.Count == 0) return null;
        MonsterInherit.SpellOutPicks(p.Rules);
        return p;
    }

    /// <summary>
    /// Adds a name rule (the Damage panel's Name rules): it covers every monster whose name
    /// contains <paramref name="name"/>, and the expression too when one is given. A rule of that
    /// name and expression already there is left as it is; no other rule of the name is changed
    /// (MonsterRuleLogic.AddNameRule). Which rule wins goes by the length of the names, then the
    /// order of the list (MonsterRuleLogic.CoveringRule).
    /// </summary>
    public static void AddRule(string name, string expression) => Run("add rule", () =>
    {
        MonstersPanel.Payload? rules = FreshRules();
        if (rules == null) return;
        MonsterRuleLogic.AddNameRule(rules.Rules, name, expression, out bool added);
        if (added) PushRules(rules.Rules);
    }, rules: true);

    private static void PushRules(List<MonstersPanel.Rule> rules)
    {
        if (rules.Count == 0) return;   // never wipe the plugin's rules
        MonsterInherit.SpellOutPicks(rules);   // an edit can have given a rule another's name
        WriteRulesJson(JsonSerializer.Serialize(new MonstersPanel.Payload { Rules = rules }, MonstersPanelJsonContext.Default.Payload));
    }
}
