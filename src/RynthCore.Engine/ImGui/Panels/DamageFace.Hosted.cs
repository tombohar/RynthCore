// ============================================================================
//  RynthCore.Engine - ImGui/Panels/DamageFace.Hosted.cs
//  The Simple view's editor on its own, for Monster Detail's Rule section:
//  the same fields, colours and changes, without the list round it or its title
//  line. That page adds the settings the Simple view leaves to it: attack power,
//  kite and prefer, and for a rule alone its off hand and pet. Monster Detail
//  keeps a face of this class for it, which never builds the table.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Numerics;
using ImGuiNET;
using RynthCore.Engine.UI.Data;
using static RynthCore.Engine.UI.Data.MonsterColumns;
using Rule = RynthCore.Engine.UI.Panels.MonstersPanel.Rule;

namespace RynthCore.Engine.ImGuiBackend.Panels;

internal sealed partial class DamageFace
{
    private bool _hosted;
    /// <summary>The editor's rule is a monster's by name (RuleTarget.ByMonster); never in the Simple
    /// view, which edits listed rules.</summary>
    private bool _byMonster;
    private bool _ruleAlone;

    /// <summary>Makes this face Monster Detail's editor of <paramref name="target"/>.
    /// <paramref name="ruleAlone"/>: the page of a rule no monster's page stands for, which has its
    /// off hand and pet. <paramref name="pending"/>: the rule is about to be what the target says
    /// (a rename just sent), so it is waited for.</summary>
    internal void Host(MonsterSimpleView.RuleTarget target, bool ruleAlone, bool pending = false)
    {
        _hosted = true;
        _selected = target.Key;
        _byMonster = target.ByMonster;
        _ruleAlone = ruleAlone;
        _pendingSince = pending ? Environment.TickCount64 : 0;
        _editor = null;
    }

    internal MonsterSimpleView.RuleTarget HostedTarget => new(_selected, _byMonster);

    /// <summary>The editor's listed rule is not in <paramref name="rules"/>, and is not one just
    /// asked for.</summary>
    internal bool HostedRuleGone(IReadOnlyList<Rule> rules) =>
        !_byMonster && !MonsterSimpleView.IsDefaultKey(_selected) && Environment.TickCount64 - _pendingSince >= 3000
        && MonsterSimpleView.Find(rules, _selected) == null;

    /// <summary>Draws the editor in the current window, from the cursor down.</summary>
    internal void HostedEditor()
    {
        TakeSnapshots();
        if (_rules == null || _rules.Parsed.Rules.Count == 0) return;
        RefreshListed();
        ImGuiNET.ImGui.PushFont(ImGuiFonts.Get(UiFont.Ui14));
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
        Vector2 at = ImGuiNET.ImGui.GetCursorScreenPos();
        // As high as it turned out last frame.
        ImGuiNET.ImGui.GetWindowDrawList().AddRectFilled(at, at + new Vector2(ImGuiNET.ImGui.GetContentRegionAvail().X, _editorWant), EditorFill);
        SimpleEditor();
        PickerPopup();
        ImGuiNET.ImGui.PopStyleVar();
        ImGuiNET.ImGui.PopFont();
    }

    // ── The settings only this page has ──────────────────────────────────

    /// <summary>A value of a few words, built when the rule changes: what is shown, the rule field
    /// it is, the word that leaves it to Default, its tooltip (SafeImGui.Escape) and what a pick
    /// does.</summary>
    private sealed record Choice(string Id, string ResetId, string Label, string Shown, string Field, Look Look, string Unset,
        string[] Words, string Tip, Action<string> Pick);

    private static readonly string[] PetWords = { "Auto", "Slash", "Pierce", "Bludgeon", "Fire", "Cold", "Lightning", "Acid", "Nether" };

    private static string PetWord(string? kept) =>
        string.IsNullOrEmpty(kept) || kept.Equals("PAuto", StringComparison.OrdinalIgnoreCase) ? "Auto" : kept;

    private static string OffhandWord(int id) =>
        id >= 0 && id < DamageCommands.OffhandModeNames.Length ? DamageCommands.OffhandModeNames[id] : "Item " + unchecked((uint)id);

    private static Choice Words(in Subject of, string field, string id, string label, string shown, string defaults, string unset,
        string[] words, string tip, Action<string> pick)
    {
        bool chosen = !shown.Equals(unset, StringComparison.OrdinalIgnoreCase);
        return new("##s" + id, "##s" + id + "_def", label, shown, field,
            of.Look(field, chosen && !shown.Equals(defaults, StringComparison.OrdinalIgnoreCase), chosen),
            unset, words, SafeImGui.Escape(tip), pick);
    }

    private Choice[] HostedChoices(Rule r, Rule def, MonsterSimpleView.RuleTarget target, in Subject of)
    {
        bool isDefault = target.IsDefault;
        var choices = new List<Choice>(5)
        {
            Words(of, "AttackPower", "power", "Attack power", Named(r.AttackPower, "Default"), Named(def.AttackPower, "Default"), "Default",
                DamageCommands.AttackPowerModes,
                (isDefault
                    ? "Melee/missile attack power for every monster without its own. Default = the Power settings (Melee Combat).\n"
                    : "Melee/missile attack power against the monsters it covers. Default = the DEFAULT line's.\n")
                + "High = 100%. Reckless = 80% (needs Recklessness trained, else 100%).\n"
                + "Variable = a new random power each attack, between Variable Min and Max (Settings).\n"
                + "Reckless + Variable = random, kept inside the Recklessness band (20-80%).",
                word => DamageCommands.Edit(target, rule => rule.AttackPower = word, "AttackPower")),
            // Pull-away kite: tag then run until the mob is clear of its spawn pack.
            Words(of, "Kite", "kite", "Kite", Named(r.Kite, "Default"), Named(def.Kite, "Default"), "Default", DamageCommands.KiteModes,
                (isDefault
                    ? "Pull-away for every monster without its own. Default = Off (fight in place).\n"
                    : "Pull-away for the monsters it covers. Default = the DEFAULT line's.\n")
                + "Off = kill where it stands. PullAway = tag, run until it has been dragged\n"
                + "Kite Pull Distance metres from its lock spot (Settings > Combat), then kill.",
                word => DamageCommands.Edit(target, rule => rule.Kite = word, "Kite")),
        };
        // The DEFAULT line's own choice is the Prefer chip in the Monsters panel's top bar.
        if (!isDefault)
            choices.Add(Words(of, "PreferredDamage", "prefer", "Prefer", Named(r.PreferredDamage, "Auto"), Named(def.PreferredDamage, "Auto"),
                "Auto", DamageCommands.PreferredDamages,
                "The kind of damage to fight this monster with, for a character who uses more than one kind.\n"
                + "Auto = the Prefer chip's choice in the Monsters panel's top bar.\n"
                + "Melee / Missile / War Magic / Void Magic = only weapons of that kind are wielded; with none\n"
                + "listed it falls back to Auto. A weapon you set for the monster in the Monsters panel still wins.",
                word => DamageCommands.Edit(target, rule => rule.PreferredDamage = word, "PreferredDamage")));
        if (!isDefault && _ruleAlone)
        {
            choices.Add(Words(of, "OffhandId", "offhand", "Off hand", OffhandWord(r.OffhandId), OffhandWord(def.OffhandId), "Default",
                DamageCommands.OffhandModeNames,
                "Off hand against the monsters it covers. Default = the DEFAULT line's.\n"
                + "Auto = a listed shield; Shield; Dual wield (needs the skill); None = leave the off hand alone.",
                word => DamageCommands.Edit(target, rule => rule.OffhandId = Array.IndexOf(DamageCommands.OffhandModeNames, word), "OffhandId")));
            choices.Add(Words(of, "PetDamage", "pet", "Pet", PetWord(r.PetDamage), PetWord(def.PetDamage), "Auto", PetWords,
                "Summon element against the monsters it covers. Auto = its Damage type, else the DEFAULT line's.",
                word => DamageCommands.Edit(target, rule => rule.PetDamage = word == "Auto" ? "PAuto" : word, "PetDamage")));
        }
        return choices.ToArray();
    }

    private void EditorChoice(ref Grid grid, EditorText ed, Choice choice)
    {
        Vector2 at = grid.Place(1, out float width);
        grid.Took(FieldHeight(ControlH));
        Vector2 pos = Labelled(at, width, choice.Label, choice.Look.Said, choice.Look.Tone);
        float pickW = ed.IsDefault ? width : width - ResetW - 6;
        if (Select(choice.Id, choice.Shown, pos, pickW, choice.Look.Tone))
            OpenWordPicker(choice.Words, choice.Shown, pos + new Vector2(0, ControlH), choice.Pick, ed.Inherits && !choice.Look.CanReset);
        SafeImGui.SetItemTooltipEscaped(choice.Tip);
        if (ed.IsDefault) return;
        if (!UseDefault(choice.ResetId, pos + new Vector2(pickW + 6, 0), choice.Look)) return;
        if (ed.Inherits) DamageCommands.Inherit(ed.For.Target, choice.Field);
        else choice.Pick(choice.Unset);
    }

    private static bool HasOwnRule(Rule shown, MonsterSimpleView.RuleTarget target) =>
        !MonsterRuleLogic.IsDefault(shown) && shown.Name.Equals(target.Key.Name, StringComparison.OrdinalIgnoreCase);

    private string HostedNote(Rule r)
    {
        string pick = PickNote(r, "");
        string casts = DamageCommands.BaseShapeName(r);
        if (casts.Length == 0) return pick;
        casts = "With these shapes it casts " + casts
            + (r.UseRing ? ", or Ring when at least Min Ring Targets monsters are within Ring Range (Settings)." : ".");
        return pick.Length == 0 ? casts : pick + "\n" + casts;
    }
}
