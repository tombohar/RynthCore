// ============================================================================
//  RynthCore.Engine - ImGui/Panels/DamageFace.Shapes.cs
//  The Monsters panel's spell shapes: what the Spells column shows of a monster
//  (word chips coloured by where each comes from, and the tooltip on what
//  RynthAi casts with them) and the popup of the six toggles. The words and the
//  casting rules are UI/Data/MonsterShapes.cs.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Numerics;
using ImGuiNET;
using RynthCore.Engine.UI.Data;
using static RynthCore.Engine.UI.Data.MonsterColumns;
using static RynthCore.Engine.UI.Data.MonsterFullView;
using Rule = RynthCore.Engine.UI.Panels.MonstersPanel.Rule;

namespace RynthCore.Engine.ImGuiBackend.Panels;

internal sealed partial class DamageFace
{
    private const string ShapeColourKey = "Gold: set on this monster's rule. Teal: from a name rule. Dim: from Default.";
    private const string ShapeClickFull = "Click to change them.", ShapeClickSimple = "Click to edit the rule below.";

    /// <summary>A cell of spell shapes: the words and their colours, and the tooltip once first
    /// pointed at.</summary>
    private sealed class ShapeText
    {
        /// <summary>The shapes the cell speaks of.</summary>
        public readonly Rule Given;
        public readonly string[] Words;
        /// <summary>Where the rules inherit, each word's colour (else null: all are <see cref="Tone"/>).</summary>
        public readonly Tone[]? Tones;
        public readonly Tone Tone;
        /// <summary>The words in one string, to sort by.</summary>
        public readonly string Sort;
        /// <summary>The tooltip's line on where the values come from ("" = none).</summary>
        public readonly string Colours;
        /// <summary>The tooltip (SafeImGui.Escape'd), and what it was made from.</summary>
        public string? Tip;
        public RynthAiSettings? TipSettings;
        public DecisionLine? TipDecided;

        /// <summary><paramref name="origins"/>: where each shape comes from, in MonsterShapes.Fields'
        /// order; null where the whole cell is one colour, <paramref name="whole"/>.</summary>
        public ShapeText(Rule given, MonsterInherit.Origin[]? origins, Tone whole, string colours)
        {
            var chips = MonsterShapes.Chips(given);
            Given = given;
            Words = chips.ConvertAll(static c => c.Word).ToArray();
            Sort = string.Join(" ", Words);
            Tone = origins == null ? whole : Said(origins).Tone;
            if (origins != null) Tones = chips.ConvertAll(c => ToneOf(origins[Array.IndexOf(MonsterShapes.Fields, c.Field)])).ToArray();
            Colours = colours;
        }
    }

    // RynthAi's shape ranges, read from its settings; made again when those change.
    private RynthAiSettings? _rangesOf;
    private ShapeRanges? _ranges;

    private ShapeRanges? Ranges()
    {
        RynthAiSettings? s = UiSources.Settings.Current?.Value;
        if (!ReferenceEquals(s, _rangesOf))
        {
            _rangesOf = s;
            _ranges = s == null ? null
                : new ShapeRanges(s.RingRange, s.MinRingTargets, s.WallRange, s.MinWallTargets, s.BlastRange, s.MinBlastTargets);
        }
        return _ranges;
    }

    /// <summary>Where the rules inherit, each shape's origin for the monster
    /// <paramref name="from"/> was made for, in MonsterShapes.Fields' order.</summary>
    private static MonsterInherit.Origin[] ShapeOrigins(MonsterInherit.Chain from, MonsterRuleLogic.AppliedRule a)
    {
        var origins = new MonsterInherit.Origin[MonsterShapes.Fields.Length];
        for (int i = 0; i < origins.Length; i++)
            origins[i] = from.Of(a.Rule, a.Origin == MonsterRuleLogic.RuleOrigin.Own, MonsterShapes.Fields[i]);
        return origins;
    }

    /// <summary>The spell shapes the monster is given, and where they come from.</summary>
    private void BuildShapes(string name, RowText t, bool isDefault)
    {
        if (t.Applied is not { } a) return;
        List<Rule> rules = _rules!.Parsed.Rules;
        bool inherits = !isDefault && MonsterInherit.Inherits(rules);
        MonsterInherit.Chain? from = inherits ? t.From ??= MonsterInherit.For(rules, name) : null;
        Rule given = from == null ? a.Rule : from.Effective(a.Rule);
        t.Spells = new ShapeText(given, from == null ? null : ShapeOrigins(from, a), isDefault ? Tone.Plain : ToneOf(a.Origin),
            isDefault ? "" : inherits ? ShapeColourKey : MonsterRuleLogic.OriginText(a));
    }

    /// <summary>A listed rule's shapes for the Simple view. Where the rules don't inherit, they are
    /// gold when they <paramref name="differ"/> from Default's.</summary>
    private static ShapeText ListedShapes(Rule r, bool differ, MonsterInherit.Chain? from)
    {
        bool isDefault = MonsterRuleLogic.IsDefault(r);
        if (isDefault || from == null)
            return new ShapeText(r, null, differ ? Tone.Own : Tone.Inherited, isDefault ? "" : "Gold: differs from Default.");
        return new ShapeText(from.Effective(r), ShapeOrigins(from, new MonsterRuleLogic.AppliedRule(r, MonsterRuleLogic.RuleOrigin.Own)),
            Tone.Inherited, "Gold: set on this rule. Teal: from a name rule. Dim: from Default.");
    }

    /// <summary>RynthAi's decided shapes for the monster <paramref name="wcid"/> while Monster
    /// Detail is asking about it. An answer kept from an earlier asking may be of other rules, so
    /// none is used then; nothing is asked from here.</summary>
    private static DecisionLine? Decided(uint wcid)
    {
        if (wcid == 0 || !UiSources.MonsterDecision.HasSubscribers || MonsterDecisionSource.Selected?.Wcid != wcid) return null;
        MonsterDecision? d = UiSources.MonsterDecision.Current?.Value;
        return d != null && d.Wcid == wcid ? d.Shapes : null;
    }

    /// <summary>The Spells cell's tooltip (SafeImGui.Escape'd), made when first pointed at and again
    /// when RynthAi's ranges or its word on the monster change.</summary>
    private string ShapeTip(uint wcid, ShapeText t, string click)
    {
        ShapeRanges? ranges = Ranges();
        DecisionLine? decided = Decided(wcid);
        if (t.Tip == null || !ReferenceEquals(t.TipSettings, _rangesOf) || !ReferenceEquals(t.TipDecided, decided))
        {
            t.TipSettings = _rangesOf;
            t.TipDecided = decided;
            t.Tip = SafeImGui.Escape(MonsterShapes.Tip(t.Given, ranges, decided, t.Colours, click));
        }
        return t.Tip;
    }

    /// <summary>The shapes the monster is given as word tags, as many as fit; a click opens the
    /// popup of the six toggles.</summary>
    private void ShapeCell(string name, uint wcid, RowText t, Vector2 p, float h)
    {
        bool clicked = CellItem("##spells", p, h, ColSpells);
        bool hot = ImGuiNET.ImGui.IsItemHovered();
        if (hot)
        {
            HotBox(p, h, ColSpells, caret: true);
            if (t.Spells != null) SafeImGui.SetItemTooltipEscaped(ShapeTip(wcid, t.Spells, ShapeClickFull));
        }
        if (t.Spells is not { } spells)
        {
            CellText(p, h, ColSpells, Unknown, InheritedText);
            return;
        }
        if (clicked) OpenShapes(name, Below(p, h, ColSpells));
        float room = ColD[ColSpells] - (hot ? 10 : 0);
        if (spells.Words.Length == 0)
        {
            CellText(p, h, ColSpells, Fit(MonsterShapes.None, room), ToneColour(spells.Tone));
            return;
        }
        WordTags(spells.Words, new Vector2(p.X + ColX[ColSpells], p.Y + (h - ChipH) * 0.5f), room, spells.Tone, spells.Tones);
    }

    // ── The popup ────────────────────────────────────────────────────────

    private const float ShapePopupW = 300;
    private string _shapeFor = "";
    private bool _shapeOpen;
    private Vector2 _shapePos;
    private ShapeShown? _shapeShown;

    private static readonly string[] ShapeBoxIds = BoxIds();

    private static string[] BoxIds()
    {
        var ids = new string[MonsterShapes.Fields.Length];
        for (int i = 0; i < ids.Length; i++) ids[i] = MonsterShapes.Words[i] + "##sh_" + MonsterShapes.Fields[i];
        return ids;
    }

    /// <summary>What the popup shows of one monster, built when the rules or the view change.
    /// The arrays are in MonsterShapes.Fields' order.</summary>
    private sealed class ShapeShown
    {
        public (long Rules, long View, string Name) For;
        public MonsterRuleLogic.AppliedRule? Applied;
        /// <summary>What a change in the popup changes (RowTarget).</summary>
        public MonsterSimpleView.RuleTarget Target;
        /// <summary>The shapes the monster is given.</summary>
        public Rule? Rule;
        public bool Inherits;
        public string Title = "", Says = "";
        public bool SaysGold;
        public readonly Tone[] Tones = new Tone[MonsterShapes.Fields.Length];
        public readonly bool[] Release = new bool[MonsterShapes.Fields.Length];
        public readonly string[] Tips = new string[MonsterShapes.Fields.Length];
        /// <summary>What RynthAi casts with them, and the settings that was said from.</summary>
        public string? Casts;
        public RynthAiSettings? CastsOf;
    }

    private void OpenShapes(string name, Vector2 at)
    {
        _shapeFor = name;
        _shapePos = at;
        _shapeShown = null;
        _shapeOpen = true;
    }

    private ShapeShown ShapesOf(string name)
    {
        var now = (_seenRulesVersion, _seenVersion, name);
        if (_shapeShown != null && _shapeShown.For == now) return _shapeShown;
        var shown = new ShapeShown { For = now, Applied = Applying(name), Title = "Spell shapes · " + name };
        _shapeShown = shown;
        if (shown.Applied is not { } applied) return shown;
        List<Rule> rules = _rules!.Parsed.Rules;
        bool isDefault = name.Equals("Default", StringComparison.OrdinalIgnoreCase);
        bool own = applied.Origin == MonsterRuleLogic.RuleOrigin.Own;
        bool named = applied.Origin == MonsterRuleLogic.RuleOrigin.NameRule;
        shown.Target = RowTarget(name);
        shown.Rule = isDefault ? applied.Rule : MonsterInherit.Effective(rules, name, applied.Rule);
        shown.Inherits = !isDefault && MonsterInherit.Inherits(rules);
        shown.SaysGold = own || isDefault;
        shown.Says = isDefault ? "Every monster set to Default uses these."
            : shown.Inherits
                ? own ? "Gold: set on this monster's own rule. The rest is inherited; right-click a gold one to inherit it again."
                    : "Inherited" + (named ? " from rule \"" + applied.Rule.Name + "\" and Default" : " from Default")
                        + ": a change here sets it on this monster's own rule."
            : own ? "This monster's own spell shapes."
            : named ? "From rule \"" + applied.Rule.Name + "\": a change here gives this monster its own rule, a copy of that one."
            : "Following Default: a change here gives it its own.";
        MonsterInherit.Origin[]? origins = shown.Inherits ? ShapeOrigins(MonsterInherit.For(rules, name), applied) : null;
        for (int i = 0; i < MonsterShapes.Fields.Length; i++)
        {
            string tip = Array.Find(DamageCommands.ShapeDefs, d => d.Field == MonsterShapes.Fields[i]).Tip;
            if (origins != null)
            {
                MonsterInherit.Origin o = origins[i];
                shown.Tones[i] = ToneOf(o);
                shown.Release[i] = o.Set;
                tip += o.Set ? "\nSet here. Right-click: use " + o.From.Name + "'s value." : "\nInherited from " + o.From.Name + ".";
            }
            shown.Tips[i] = SafeImGui.Escape(tip);
        }
        return shown;
    }

    private void ShapePopup()
    {
        if (_shapeOpen)
        {
            _shapeOpen = false;
            Vector2 display = ImGuiNET.ImGui.GetIO().DisplaySize;
            ImGuiNET.ImGui.SetNextWindowPos(new Vector2(Math.Clamp(_shapePos.X, 0, Math.Max(0, display.X - ShapePopupW)), _shapePos.Y));
            ImGuiNET.ImGui.OpenPopup("##dmg_shapes");
        }
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.PopupBg, PickerBg);
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Border, Teal);
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.PopupRounding, 5f);
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(10, 8));
        ImGuiNET.ImGui.SetNextWindowSize(new Vector2(ShapePopupW, 0));
        bool open = ImGuiNET.ImGui.BeginPopup("##dmg_shapes");
        ImGuiNET.ImGui.PopStyleVar(2);
        ImGuiNET.ImGui.PopStyleColor(2);
        if (!open) return;
        _tablePopupOpen = true;

        ShapeShown given = ShapesOf(_shapeFor);
        ImGuiNET.ImGui.PushFont(ImGuiFonts.Get(UiFont.UiBold11));
        SafeImGui.TextColored(RynthTheme.VecOf(RynthTheme.Accent), given.Title);
        ImGuiNET.ImGui.PopFont();
        if (given.Applied is not { } applied || given.Rule == null)
        {
            ImGuiNET.ImGui.TextColored(RynthTheme.VecOf(RynthTheme.MuteAlt), "Monster rules not loaded yet.");
            ImGuiNET.ImGui.EndPopup();
            return;
        }
        ImGuiNET.ImGui.PushTextWrapPos(0);
        SafeImGui.TextColored(given.SaysGold ? RynthTheme.Vec(0xFFFFD16A) : RynthTheme.VecOf(RynthTheme.MuteAlt), given.Says);
        if (applied.Instead.Length > 0) SafeImGui.TextColored(RynthTheme.VecOf(RynthTheme.MuteAlt), applied.Instead);
        ImGuiNET.ImGui.PopTextWrapPos();

        // Two to a line, in the cell's order.
        for (int i = 0; i < MonsterShapes.Fields.Length; i++)
        {
            if (i % 2 == 1) ImGuiNET.ImGui.SameLine(140);
            ShapeBox(given, i);
        }

        Ranges();
        if (given.Casts == null || !ReferenceEquals(given.CastsOf, _rangesOf)) SayCasts(given);
        ImGuiNET.ImGui.Dummy(new Vector2(0, 2));
        ImGuiNET.ImGui.PushTextWrapPos(0);
        SafeImGui.TextColored(RynthTheme.Vec(0xFF8FA3B5), given.Casts!);
        ImGuiNET.ImGui.PopTextWrapPos();
        ImGuiNET.ImGui.EndPopup();
    }

    // In a method of its own: a lambda in a drawing method would cost an allocation every frame.
    private void SayCasts(ShapeShown shown)
    {
        shown.Casts = string.Join("\n", MonsterShapes.Casts(shown.Rule!, _ranges));
        shown.CastsOf = _rangesOf;
    }

    private static void ShapeBox(ShapeShown shown, int i)
    {
        string field = MonsterShapes.Fields[i];
        bool on = shown.Rule!.GetToggle(field);
        if (shown.Inherits) ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, ToneColour(shown.Tones[i]));
        // As in the editor: turning the last shape off turns Bolt on.
        if (ImGuiNET.ImGui.Checkbox(ShapeBoxIds[i], ref on)) Flip(shown.Target, field);
        if (shown.Inherits) ImGuiNET.ImGui.PopStyleColor();
        SafeImGui.SetItemTooltipEscaped(shown.Tips[i]);
        if (shown.Release[i] && ImGuiNET.ImGui.IsItemClicked(ImGuiMouseButton.Right))
            DamageCommands.Inherit(shown.Target, field);
    }
}
