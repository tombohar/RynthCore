// ============================================================================
//  RynthCore.Engine - ImGui/Panels/DamageFace.Simple.cs
//  The Monsters panel's two views, switched at the left of the top bar and saved
//  per PC. Full is the table in DamageFace.Full.cs (and what the panel opens in
//  until the player switches). Simple is the monster rules only, nothing learned
//  and no monsters without a rule, to the design (2026-12-05): a top bar (search,
//  Add target, Add by name), a header and the Default rule that stay put, the
//  other rules in list order, the selected rule's editor and a colour key. Gold =
//  differs from Default, dim = the same as Default. Rules are full copies, so a value only matches Default's
//  or does not. What it shows is decided in UI/Data/MonsterSimpleView.cs.
//  Its strings and callbacks are built when the rules, the view, the search or
//  the selection change; a frame with nothing changed draws from them and
//  allocates nothing.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using ImGuiNET;
using RynthCore.Engine.UI.Data;
using static RynthCore.Engine.UI.Data.MonsterColumns;
using static RynthCore.Engine.UI.Data.MonsterFullView;
using Rule = RynthCore.Engine.UI.Panels.MonstersPanel.Rule;

namespace RynthCore.Engine.ImGuiBackend.Panels;

internal sealed partial class DamageFace
{
    private static bool _simple = MonsterSimpleView.IsSimple(RynthCore.Engine.UI.PanelColumnStore.Get(MonsterSimpleView.ViewKey, 0f));

    private static readonly uint SelectedFill = C(0xFF1A2E42), AddTargetLine = C(0xFF1F8F88), OwnLine = C(0xFF6B5A2A),
        EditorFill = C(0xFF0D1924), RemoveLine = C(0xFF7A3A3A), IdleCross = C(0xFF7F92A6);

    private const float SimpleDefaultH = 32, SimpleRowH = 30, SimpleGap = 10, ControlH = 26, ToggleH = 24;

    private MonsterSimpleView.RuleKey _selected = MonsterSimpleView.DefaultKey;
    /// <summary>When a rule was asked for and selected before the rules came back with it.</summary>
    private long _pendingSince;
    private bool _scrollToSelected;
    private readonly byte[] _ruleSearch = new byte[64];
    private string _ruleSearchText = string.Empty;
    private float _editorWant = 170;

    // The list's strings, Default's and the rule count (RefreshListed).
    private readonly List<SimpleRow> _listed = new();
    private readonly List<string> _monsterNames = new();
    private readonly MonsterSimpleView.GroupTags _tags = new();   // each rule name's "name contains"
    private (long Rules, long View, string Search) _listedFor = (-2, -2, "");
    private Rule _simpleDef = MonsterRuleLogic.NewDefault();
    private uint _simpleDefWeapon;
    private SimpleRow _defaultCells = new();
    private string _ruleCount = "";
    /// <summary>The rules inherit from one another (MonsterInherit).</summary>
    private bool _simpleInherits;

    // The selected rule's editor (BuildEditor), the column widths for the room they were worked
    // out in, and the Add target tooltip for the rules and target it names.
    private EditorText? _editor;
    private float[] _simpleW = Array.Empty<float>();
    private readonly float[] _simpleX = new float[7];   // each column's x in the panel
    private float _simpleWRoom = -1;
    private (long Rules, string Target) _targetTipFor = (-2, "");
    private string _targetTip = "";

    /// <summary>One rule's cells as listed; the row's tooltip once first pointed at.</summary>
    private sealed class SimpleRow
    {
        public MonsterSimpleView.Listed Item;
        public string Weapon = "", Damage = "", Priority = "";
        public string[] Debuffs = Array.Empty<string>();
        /// <summary>How many debuffs, for a column too narrow for their words.</summary>
        public string DebuffCount = "0";
        /// <summary>Each cell's colour, and where the rules inherit each debuff word's.</summary>
        public Tone WeaponTone, DamageTone, PriorityTone, DebuffTone;
        public Tone[]? DebuffTones;
        public ShapeText Spells = null!;
        public string? Tip;
    }

    /// <summary>How a field is shown: its colour, whether its arrow can be pressed (or, for a
    /// toggle, a right-click lets it go), what the arrow says (SafeImGui.Escape; "" = "Use
    /// Default's value"), and where the rules inherit the words after its label.</summary>
    private readonly record struct Look(Tone Tone, bool CanReset, string ResetTip = "", string Said = "");

    /// <summary>A group of toggles' label, and where the rules inherit what is said of it.</summary>
    private readonly record struct Heading(string Title, string Said = "", Tone Tone = Tone.Inherited);

    /// <summary>The rule an editor is built for. Found: the rule in the list that is shown; Own: it
    /// is the one being edited, else the rule covering a monster that has none.</summary>
    private readonly record struct Subject(List<Rule> Rules, string Monster, Rule Found, bool Own, bool IsDefault, bool Inherits)
    {
        public MonsterInherit.Origin Of(string field) => MonsterInherit.Of(Rules, Monster, Found, Own, field);

        /// <summary><paramref name="differs"/> and <paramref name="canReset"/>: what colours the field
        /// and arms its arrow where the rules don't inherit.</summary>
        public Look Look(string field, bool differs, bool canReset)
        {
            if (IsDefault) return new(Tone.Plain, false);
            if (!Inherits) return new(differs ? Tone.Own : Tone.Inherited, canReset);
            MonsterInherit.Origin origin = Of(field);
            return new(ToneOf(origin), origin.Set,
                SafeImGui.Escape(origin.Set ? "Use " + origin.From.Name + "'s value" : "Inherited from " + origin.From.Name),
                "· " + Said(origin));
        }

        public Heading Head(string what, bool differs, (string Field, string Label, string Tip)[] defs)
        {
            if (!Inherits) return new(Titled(what, IsDefault, differs));
            var origins = new MonsterInherit.Origin[defs.Length];
            for (int i = 0; i < defs.Length; i++) origins[i] = Of(defs[i].Field);
            var (said, tone) = Said(origins);
            return new(what, "· " + said, tone);
        }
    }

    /// <summary>A toggle in the editor as it stands; its tooltip is SafeImGui.Escape'd.</summary>
    private readonly record struct Toggle(string Field, string Label, bool On, Look Look, string Tip);

    /// <summary>What the editor draws for one rule.</summary>
    private sealed class EditorText
    {
        public (long Rules, long View, MonsterSimpleView.RuleTarget Target) For;
        public Rule Rule = null!;
        public bool IsDefault;
        /// <summary>The rules inherit, and this is not the DEFAULT line.</summary>
        public bool Inherits;
        /// <summary>UsedTip: Used, SafeImGui.Escape'd.</summary>
        public string Title = "", Used = "", UsedTip = "", PrioKey = "";
        public string Weapon = "", Damage = "", DefaultDamage = "";
        public Look WeaponLook, DamageLook, PriorityLook, ExVulnLook, CustomLook;
        public Heading DebuffHead, VoidHead, ShapeHead;
        public Toggle[] Debuffs = Array.Empty<Toggle>(), VoidDebuffs = Array.Empty<Toggle>(), Shapes = Array.Empty<Toggle>();
        public string ExVuln = "None", DefaultExVuln = "None";
        public string Custom = "", DefaultCustom = "", Expression = "";
        public string Note = "";
        /// <summary>The settings only Monster Detail's editor has (DamageFace.Hosted.cs).</summary>
        public Choice[] Choices = Array.Empty<Choice>();
        public Action<int> SetPriority = null!;
    }

    private static readonly string[] DebuffIds = ToggleIds(DamageCommands.DebuffDefs),
        VoidDebuffIds = ToggleIds(DamageCommands.VoidDebuffDefs), ShapeIds = ToggleIds(DamageCommands.ShapeDefs);

    private static string[] ToggleIds((string Field, string Label, string Tip)[] defs) =>
        Array.ConvertAll(defs, static d => "##t_" + d.Field);

    // The editor's two typed fields: what each box was last filled with, and for which rule. A box
    // is filled again when the rule or its saved value changes, never while it is being typed in.
    private readonly byte[] _editCustom = new byte[256], _editExpr = new byte[512];
    private (MonsterSimpleView.RuleTarget Target, string Value)? _customIn, _exprIn;
    private bool _customTyping, _exprTyping;

    // The Add by name popup's boxes.
    private readonly byte[] _newRuleName = new byte[128], _newRuleExpr = new byte[512];

    // Remove-rule confirmation, and the Add by name popup.
    private MonsterSimpleView.Removal? _removal;   // asked or sent; null once the question only reports
    private string _ruleRemoveTitle = "", _ruleRemoveText = "";
    private bool _ruleRemoveOpen, _addOpen;
    private Vector2 _addPos;

    // =====================================================================
    //  The switch
    // =====================================================================

    private const float SwitchH = 26;

    /// <summary>A half of the switch: its label in bold (so switching does not move anything) and
    /// 14 px on each side.</summary>
    private static float HalfWidth(string label)
    {
        ImGuiNET.ImGui.PushFont(ImGuiFonts.Get(UiFont.UiBold14));
        float w = ImGuiNET.ImGui.CalcTextSize(label).X + 28;
        ImGuiNET.ImGui.PopFont();
        return w;
    }

    private static float SwitchWidth() => HalfWidth("Simple") + HalfWidth("Full");

    /// <summary>"Simple | Full" at <paramref name="x"/>; returns the x after it.</summary>
    private float ViewSwitch(float x, float y)
    {
        float sw = HalfWidth("Simple"), fw = HalfWidth("Full");
        if (ViewHalf("##v_simple", "Simple", _simple, new Vector2(x, y), sw, ImDrawFlags.RoundCornersLeft)) SetView(true);
        ImGuiNET.ImGui.SetItemTooltip("The monster rules only: weapon, damage, priority and debuffs.");
        if (ViewHalf("##v_full", "Full", !_simple, new Vector2(x + sw, y), fw, ImDrawFlags.RoundCornersRight)) SetView(false);
        ImGuiNET.ImGui.SetItemTooltip("Every monster met, with what was learned about it.");
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        dl.AddRect(new Vector2(x, y), new Vector2(x + sw + fw, y + SwitchH), FieldLine, 4);
        dl.AddLine(new Vector2(x + sw, y), new Vector2(x + sw, y + SwitchH), FieldLine);
        return x + sw + fw;
    }

    private static bool ViewHalf(string id, string label, bool active, Vector2 at, float w, ImDrawFlags corners)
    {
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        ImGuiNET.ImGui.SetCursorScreenPos(at);
        bool clicked = ImGuiNET.ImGui.InvisibleButton(id, new Vector2(w, SwitchH));
        uint fill = active ? TargetFill : SwitchFill;
        dl.AddRectFilled(at, at + new Vector2(w, SwitchH), !active && ImGuiNET.ImGui.IsItemHovered() ? Lighten(fill) : fill, 4, corners);
        ImFontPtr font = ImGuiFonts.Get(active ? UiFont.UiBold14 : UiFont.Ui14);
        ImGuiNET.ImGui.PushFont(font);
        float tw = ImGuiNET.ImGui.CalcTextSize(label).X;
        dl.AddText(new Vector2(at.X + (w - tw) * 0.5f, at.Y + (SwitchH - font.FontSize) * 0.5f), active ? NamedText : SoftText, label);
        ImGuiNET.ImGui.PopFont();
        return clicked;
    }

    private void SetView(bool simple)
    {
        if (_simple == simple) return;
        _simple = simple;
        _holdOrder = false;
        RynthCore.Engine.UI.PanelColumnStore.Set(MonsterSimpleView.ViewKey, MonsterSimpleView.Saved(simple));
    }

    // =====================================================================
    //  The Simple view
    // =====================================================================

    private void SimpleView(Vector2 origin, Vector2 size)
    {
        ImGuiNET.ImGui.PushFont(ImGuiFonts.Get(UiFont.Ui14));
        SimpleBody(origin, size);
        ImGuiNET.ImGui.PopFont();
    }

    private void SimpleBody(Vector2 origin, Vector2 size)
    {
        float left = origin.X, right = origin.X + size.X, footY = origin.Y + size.Y - FootH;

        SimpleTopBar(left, origin.Y + (BarH - SwitchH) * 0.5f, right);
        float y = origin.Y + BarH;
        ImGuiNET.ImGui.GetWindowDrawList().AddLine(new Vector2(left, y - 1), new Vector2(right, y - 1), BarLine);

        if (_rules == null || _rules.Parsed.Rules.Count == 0)
        {
            ImGuiNET.ImGui.GetWindowDrawList().AddText(new Vector2(left + Pad, y + 8), MutedText,
                _view != null && !_view.Bound ? "Waiting for RynthAi plugin…" : "Monster rules not loaded yet.");
            return;
        }
        RefreshListed();

        // The columns leave room for the list's scrollbar, so the header lines up with the rows.
        float columns = size.X - 2 * Pad - (_simpleX.Length - 1) * SimpleGap - ImGuiNET.ImGui.GetStyle().ScrollbarSize;
        if (columns != _simpleWRoom)
        {
            _simpleWRoom = columns;
            _simpleW = MonsterSimpleView.Widths(columns, SimpleGap);
            MonsterSimpleView.Positions(_simpleW, Pad, SimpleGap, _simpleX);
            // A row's tooltip says what its columns have no room for.
            foreach (SimpleRow row in _listed) row.Tip = null;
        }

        SimpleHeader(left, y, size.X);
        y += HeadH;
        SimpleDefaultRow(left, y, size.X);
        y += SimpleDefaultH;

        // The editor takes what it needs, up to the list's own least height, and scrolls past that.
        float listH = MonsterSimpleView.ListHeight(footY - y, _editorWant, SimpleRowH);

        ImGuiNET.ImGui.SetCursorScreenPos(new Vector2(left, y));
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.ChildBg, 0);
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
        ImGuiNET.ImGui.BeginChild("##dmg_srules", new Vector2(size.X, listH));
        SimpleList();
        ImGuiNET.ImGui.EndChild();
        ImGuiNET.ImGui.PopStyleColor();
        y += listH;

        ImGuiNET.ImGui.SetCursorScreenPos(new Vector2(left, y));
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.ChildBg, EditorFill);
        ImGuiNET.ImGui.BeginChild("##dmg_sedit", new Vector2(size.X, Math.Max(1, footY - y)));
        SimpleEditor();
        ImGuiNET.ImGui.EndChild();
        ImGuiNET.ImGui.PopStyleVar();
        ImGuiNET.ImGui.PopStyleColor();
        ImGuiNET.ImGui.GetWindowDrawList().AddLine(new Vector2(left, y), new Vector2(right, y), HeadLine);

        SimpleFooter(left, footY, right);
    }

    /// <summary>Builds the list's strings when the rules, the view or the search changed.</summary>
    private void RefreshListed()
    {
        var key = (_seenRulesVersion, _seenVersion, _ruleSearchText);
        if (key == _listedFor) return;
        _listedFor = key;
        _fit.Clear();
        _monsterNames.Clear();
        if (_view != null)
            foreach (DamageRow r in _view.Rows)
                if (!r.IsDefault) _monsterNames.Add(r.Name);
        _tags.Know(_monsterNames);
        List<Rule> rules = _rules!.Parsed.Rules;
        _simpleDef = _rules.DefaultRule();
        _simpleDefWeapon = DefaultWeaponId(null);
        _simpleInherits = MonsterInherit.Inherits(rules);
        _defaultCells = BuildCells(_simpleDef, default);
        _listed.Clear();
        foreach (MonsterSimpleView.Listed item in MonsterSimpleView.List(rules, _tags, _ruleSearchText))
        {
            SimpleRow row = BuildCells(item.Rule, MonsterSimpleView.FromDefault(item.Rule, _simpleDef, _simpleDefWeapon));
            row.Item = item;
            _listed.Add(row);
        }
        int count = 0;
        foreach (Rule r in rules)
            if (!MonsterRuleLogic.IsDefault(r)) count++;
        _ruleCount = count == 1 ? "1 rule" : count.ToString(CultureInfo.InvariantCulture) + " rules";
    }

    private SimpleRow BuildCells(Rule r, MonsterSimpleView.Differences differs)
    {
        (uint weapon, _) = MonsterSimpleView.Weapon(r, _simpleDefWeapon);
        var words = MonsterSimpleView.Debuffs(r);
        MonsterInherit.Chain? from = _simpleInherits && !MonsterRuleLogic.IsDefault(r)
            ? MonsterInherit.For(_rules!.Parsed.Rules, r.Name) : null;
        var row = new SimpleRow
        {
            Weapon = weapon == 0 ? "Auto" : WeaponLabel(weapon, null),
            Damage = string.IsNullOrEmpty(r.DamageType) ? "Auto" : r.DamageType,
            Priority = r.Priority.ToString(CultureInfo.InvariantCulture),
            Debuffs = words.ConvertAll(static w => w.Word).ToArray(),
            DebuffCount = words.Count.ToString(CultureInfo.InvariantCulture),
            Spells = ListedShapes(r, differs.Shapes, from),
        };
        if (from == null)
        {
            static Tone Differing(bool d) => d ? Tone.Own : Tone.Inherited;
            row.WeaponTone = Differing(differs.Weapon);
            row.DamageTone = Differing(differs.Damage);
            row.PriorityTone = Differing(differs.Priority);
            row.DebuffTone = Differing(differs.Debuffs);
            return row;
        }
        MonsterInherit.Origin Of(string field) => from.Of(r, own: true, field);
        row.WeaponTone = ToneOf(Of("WeaponId"));
        row.DamageTone = ToneOf(Of("DamageType"));
        row.PriorityTone = ToneOf(Of("Priority"));
        var origins = new MonsterInherit.Origin[MonsterSimpleView.DebuffFields.Length];
        for (int i = 0; i < origins.Length; i++) origins[i] = Of(MonsterSimpleView.DebuffFields[i]);
        row.DebuffTone = Said(origins).Tone;
        row.DebuffTones = words.ConvertAll(w => ToneOf(origins[Array.IndexOf(MonsterSimpleView.DebuffFields, w.Field)])).ToArray();
        // A rule that only holds picks lists the weapon picked: its monster is fought with that one.
        if (MonsterInherit.IsPickRule(r) && r.WeaponPick is { } pick && pick != 0)
        {
            row.Weapon = WeaponLabel(unchecked((uint)pick),
                _view?.Rows.Find(m => !m.IsDefault && m.Name.Equals(r.Name, StringComparison.OrdinalIgnoreCase)));
            row.WeaponTone = Tone.Own;
        }
        return row;
    }

    // ── Top bar ──────────────────────────────────────────────────────────

    private const string AddTargetLabel = PhosphorIcons.Plus + " Add target", RuleSearchHint = PhosphorIcons.MagnifyingGlass + " Search rules";

    private void SimpleTopBar(float left, float y, float right)
    {
        float x = ViewSwitch(left + Pad, y) + BarGap;

        float nameW = LabelWidth(AddLabel);
        ImGuiNET.ImGui.PushFont(ImGuiFonts.Get(UiFont.UiBold14));
        float targetW = LabelWidth(AddTargetLabel);
        ImGuiNET.ImGui.PopFont();
        float ax = right - Pad - nameW, tx = ax - BarGap - targetW;
        float searchW = Math.Clamp(tx - BarGap - x, 60, 200);
        if (HintInput("##dmg_rsearch", _ruleSearch, x, y, searchW, RuleSearchHint, ImGuiInputTextFlags.None, SwitchH))
            _ruleSearchText = Utf8(_ruleSearch).Trim();

        if (Button("##dmg_addname_btn", AddLabel, new Vector2(ax, y), new Vector2(nameW, SwitchH), FullText, FieldFill, FieldLine))
            OpenAddByName(new Vector2(ax + nameW - AddPopupW, y + SwitchH + 2));
        ImGuiNET.ImGui.SetItemTooltip("A new rule by name: it covers every monster whose name contains it.");

        string target = _rules?.Parsed.CurrentTargetName ?? "";
        bool can = target.Length > 0 && !target.Equals("Default", StringComparison.OrdinalIgnoreCase) && _rules is { Parsed.Rules.Count: > 0 };
        ImGuiNET.ImGui.PushFont(ImGuiFonts.Get(UiFont.UiBold14));
        if (Button("##dmg_addtarget", AddTargetLabel, new Vector2(tx, y), new Vector2(targetW, SwitchH), NamedText, TargetFill, AddTargetLine,
                enabled: can))
            AddTarget(target);
        ImGuiNET.ImGui.PopFont();
        if (ImGuiNET.ImGui.IsItemHovered())
            SafeImGui.SetItemTooltipEscaped(!can ? "Select a monster in game to make a rule for it." : TargetTip(target));
    }

    /// <summary>What "Add target" will do for <paramref name="target"/> (SafeImGui.Escape'd), made
    /// when the target or the rules change.</summary>
    private string TargetTip(string target)
    {
        var key = (_seenRulesVersion, target);
        if (key == _targetTipFor) return _targetTip;
        _targetTipFor = key;
        List<Rule> rules = _rules!.Parsed.Rules;
        if (MonsterSimpleView.Find(rules, MonsterSimpleView.TargetKey(rules, target)) is { } has)
            return _targetTip = SafeImGui.Escape(target + (MonsterInherit.IsPickRule(has)
                ? " has a rule that only holds what was picked for it: select it." : " has its own rule: select it."));
        MonsterRuleLogic.AppliedRule applied = MonsterRuleLogic.Applying(rules, target);
        string follows = MonsterRuleLogic.BackTo(applied);
        return _targetTip = SafeImGui.Escape("Make a rule for " + target + (MonsterInherit.Inherits(rules)
            ? ": it follows " + follows + " until something is changed on it." : ", a copy of " + follows + ".")
            + (applied.Instead.Length > 0 ? "\n" + applied.Instead : ""));
    }

    /// <summary>Selects the target's own rule, making it first when it has none (the same copy a
    /// first change in the Full view makes).</summary>
    private void AddTarget(string target)
    {
        List<Rule> rules = _rules!.Parsed.Rules;
        MonsterSimpleView.RuleKey key = MonsterSimpleView.TargetKey(rules, target);
        if (MonsterSimpleView.Find(rules, key) == null) DamageCommands.EditRule(target, static _ => { });
        Select(key);
    }

    /// <summary>Selects a rule that is, or is about to be, in the list, and brings it into view.</summary>
    private void Select(MonsterSimpleView.RuleKey key)
    {
        _selected = key;
        _pendingSince = Environment.TickCount64;
        _scrollToSelected = true;
        Array.Clear(_ruleSearch);   // a search must not hide it
        _ruleSearchText = string.Empty;
    }

    private const float AddPopupW = 300;

    private void OpenAddByName(Vector2 at)
    {
        _addPos = at;
        _addOpen = true;
    }

    // ── Header, Default, the list ────────────────────────────────────────

    private static readonly string[] SimpleHeaders = { "MONSTER", "WEAPON", "DAMAGE", "PRIORITY", "DEBUFFS", "SPELLS" };
    private const string DebuffCountHeader = "DEB";

    private void SimpleHeader(float left, float y, float width)
    {
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        dl.AddRectFilled(new Vector2(left, y), new Vector2(left + width, y + HeadH), HeadFill);
        ImFontPtr bold = ImGuiFonts.Get(UiFont.UiBold11);
        for (int i = 0; i < SimpleHeaders.Length; i++)
        {
            if (_simpleW[i] <= 0) continue;
            dl.AddText(bold, bold.FontSize, new Vector2(left + _simpleX[i], y + (HeadH - bold.FontSize) * 0.5f), MutedText,
                i == MonsterSimpleView.SimpleDebuffs && MonsterSimpleView.CountsDebuffs(_simpleW) ? DebuffCountHeader : SimpleHeaders[i]);
        }
    }

    private void SimpleDefaultRow(float left, float y, float width)
    {
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        var p = new Vector2(left, y);
        var end = p + new Vector2(width, SimpleDefaultH);
        ImGuiNET.ImGui.SetCursorScreenPos(p);
        if (ImGuiNET.ImGui.InvisibleButton("##sdefault", new Vector2(width, SimpleDefaultH))) _selected = MonsterSimpleView.DefaultKey;
        bool hot = ImGuiNET.ImGui.IsItemHovered();
        if (hot)
        {
            if (OverSpells(left)) SafeImGui.SetItemTooltipEscaped(ShapeTip(0, _defaultCells.Spells, ShapeClickSimple));
            else ImGuiNET.ImGui.SetItemTooltip("The rule for every monster no other rule covers. Click to edit it below.");
        }
        bool selected = MonsterSimpleView.IsDefaultKey(_selected);
        dl.AddRectFilled(p, end, selected ? SelectedFill : DefaultFill);
        if (hot) dl.AddRectFilled(p, end, RowBg);
        dl.AddLine(new Vector2(left, end.Y - 1), new Vector2(end.X, end.Y - 1), HeadLine);
        if (selected) dl.AddRect(p, end, TargetLine);

        float ty = TextY(y, SimpleDefaultH);
        ImFontPtr bold = ImGuiFonts.Get(UiFont.UiBold14), small = ImGuiFonts.Get(UiFont.Ui11);
        float x = left + _simpleX[0];
        ImGuiNET.ImGui.PushFont(bold);
        float nameW = ImGuiNET.ImGui.CalcTextSize("Default").X;
        dl.AddText(new Vector2(x, ty), FullText, "Default");
        ImGuiNET.ImGui.PopFont();
        x += nameW + 8;
        float noteW = left + _simpleX[0] + _simpleW[MonsterSimpleView.SimpleName] - MonsterSimpleView.NameClear - x;
        if (noteW > 30)
        {
            ImGuiNET.ImGui.PushFont(small);
            // On the same baseline as the bold name.
            dl.AddText(new Vector2(x, ty + MathF.Round((bold.FontSize - small.FontSize) * 0.8f)), MutedText,
                Fit("every monster without a rule", noteW));
            ImGuiNET.ImGui.PopFont();
        }
        SimpleCells(_defaultCells, left, y, SimpleDefaultH, plain: true);
    }

    private void SimpleList()
    {
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        Vector2 clipMin = ImGuiNET.ImGui.GetWindowPos();
        Vector2 clipMax = clipMin + ImGuiNET.ImGui.GetWindowSize();
        float width = ImGuiNET.ImGui.GetContentRegionAvail().X;
        if (_listed.Count == 0)
        {
            ImGuiNET.ImGui.Dummy(new Vector2(0, 8));
            SafeImGui.TextColored(RynthTheme.VecOf(InheritedText), _ruleSearchText.Length > 0
                ? "   No rule matches the search." : "   No rules but Default yet: Add target, or Add by name.");
            return;
        }
        for (int i = 0; i < _listed.Count; i++)
        {
            SimpleRow row = _listed[i];
            MonsterSimpleView.Listed item = row.Item;
            Vector2 p = ImGuiNET.ImGui.GetCursorScreenPos();
            bool selected = item.Key.Equals(_selected);
            if (selected && _scrollToSelected) { ImGuiNET.ImGui.SetScrollHereY(); _scrollToSelected = false; }
            if (p.Y + SimpleRowH < clipMin.Y || p.Y > clipMax.Y)
            {
                ImGuiNET.ImGui.Dummy(new Vector2(width, SimpleRowH));
                continue;
            }
            ImGuiNET.ImGui.PushID(i);
            var end = p + new Vector2(width, SimpleRowH);

            ImGuiNET.ImGui.SetNextItemAllowOverlap();   // the remove button sits on it
            if (ImGuiNET.ImGui.InvisibleButton("##srow", new Vector2(width, SimpleRowH))) _selected = item.Key;
            bool hot = ImGuiNET.ImGui.IsItemHovered();
            if (selected) dl.AddRectFilled(p, end, SelectedFill);
            else if ((i & 1) == 1) dl.AddRectFilled(p, end, ZebraFill);
            if (hot)
            {
                dl.AddRectFilled(p, end, RowBg);
                if (OverSpells(p.X)) SafeImGui.SetItemTooltipEscaped(ShapeTip(0, row.Spells, ShapeClickSimple));
                else SafeImGui.SetItemTooltipEscaped(row.Tip ??= SafeImGui.Escape(RowTip(row)));
            }
            if (selected) dl.AddRect(p, end, TargetLine);

            NameAndTags(item, p, selected);
            SimpleCells(row, p.X, p.Y, SimpleRowH, plain: false);

            var cross = new Vector2(p.X + _simpleX[MonsterSimpleView.SimpleRemove], p.Y + (SimpleRowH - 22) * 0.5f);
            ImGuiNET.ImGui.SetCursorScreenPos(cross);
            if (ImGuiNET.ImGui.InvisibleButton("##sdel", new Vector2(24, 22))) AskRemove(item.Key, item.Rule);
            bool onCross = ImGuiNET.ImGui.IsItemHovered();
            PhosphorIcons.DrawCentered(dl, ImGuiFonts.Get(UiFont.Ui11), PhosphorIcons.X, cross, new Vector2(24, 22),
                selected || onCross ? DeleteRed : IdleCross);
            SafeImGui.SetItemTooltip("Remove this rule (asks first).");

            ImGuiNET.ImGui.PopID();
            ImGuiNET.ImGui.SetCursorScreenPos(p);
            ImGuiNET.ImGui.Dummy(new Vector2(width, SimpleRowH));
        }
    }

    /// <summary>The pointer is over the Spells cell of the row starting at <paramref name="rowX"/>:
    /// the row's tooltip there is that cell's.</summary>
    private bool OverSpells(float rowX)
    {
        if (_simpleW[MonsterSimpleView.SimpleSpells] <= 0) return false;
        float x = ImGuiNET.ImGui.GetMousePos().X - rowX - _simpleX[MonsterSimpleView.SimpleSpells];
        return x >= -SimpleGap * 0.5f && x < _simpleW[MonsterSimpleView.SimpleSpells] + SimpleGap * 0.5f;
    }

    private string RowTip(SimpleRow row)
    {
        MonsterSimpleView.Listed item = row.Item;
        string cut = _simpleW[MonsterSimpleView.SimpleSpells] > 0 ? ""
            : "\nDebuffs: " + (row.Debuffs.Length > 0 ? string.Join(", ", row.Debuffs) : "none")
                + "\nSpell shapes: " + (row.Spells.Words.Length > 0 ? string.Join(", ", row.Spells.Words) : "none");
        return MonsterSimpleView.UsedFor(item.Rule, item.NameContains) + PickNote(item.Rule, "\n") + cut + "\nClick to edit it below.";
    }

    private const string ContainsTag = "name contains";
    private const string PicksTag = "picks only";

    private void NameAndTags(MonsterSimpleView.Listed item, Vector2 p, bool selected)
    {
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        float x = p.X + _simpleX[0], room = _simpleW[MonsterSimpleView.SimpleName] - MonsterSimpleView.NameClear;
        ImGuiNET.ImGui.PushFont(ImGuiFonts.Get(UiFont.Ui11));
        // A rule that only holds picks is marked so; it names no other monster.
        string kind = MonsterInherit.IsPickRule(item.Rule) ? PicksTag : ContainsTag;
        float kindAll = item.NameContains || ReferenceEquals(kind, PicksTag) ? ChipWidth(kind) : 0;
        float conditionAll = item.IfTag.Length > 0 ? ChipWidth(item.IfTag) : 0;
        ImGuiNET.ImGui.PopFont();

        string name = MonsterSimpleView.ShownName(item.Rule);
        ImGuiNET.ImGui.PushFont(ImGuiFonts.Get(selected ? UiFont.UiBold14 : UiFont.Ui14));
        var (nameW, kindW, conditionW) = MonsterSimpleView.NameParts(room, ImGuiNET.ImGui.CalcTextSize(name).X + 1, kindAll, conditionAll);
        dl.AddText(new Vector2(x, TextY(p.Y, SimpleRowH)), FullText, Fit(name, nameW));
        ImGuiNET.ImGui.PopFont();
        x += nameW + MonsterSimpleView.TagGap;

        ImGuiNET.ImGui.PushFont(ImGuiFonts.Get(UiFont.Ui11));
        var at = new Vector2(x, p.Y + (SimpleRowH - ChipH) * 0.5f);
        if (kindW > 0)
        {
            if (ReferenceEquals(kind, PicksTag)) Chip(at, kindW, kind, ChipText, ChipFill);
            else Chip(at, kindW, kind, NamedText, NamedChipFill);
            at.X += kindW + MonsterSimpleView.TagGap;
        }
        if (conditionW > 0) Chip(at, conditionW, Fit(item.IfTag, conditionW - 12), ChipText, ChipFill);
        ImGuiNET.ImGui.PopFont();
    }

    /// <summary>Weapon, Damage, Priority, Debuffs and Spells of the row at <paramref name="x"/>.
    /// <paramref name="plain"/>: the Default row, whose values are the ones compared against.</summary>
    private void SimpleCells(SimpleRow t, float x, float y, float h, bool plain)
    {
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        float ty = TextY(y, h);
        uint Colour(Tone tone) => plain ? FullText : ToneColour(tone);

        dl.AddText(new Vector2(x + _simpleX[MonsterSimpleView.SimpleWeapon], ty), Colour(t.WeaponTone),
            Fit(t.Weapon, _simpleW[MonsterSimpleView.SimpleWeapon]));
        dl.AddText(new Vector2(x + _simpleX[MonsterSimpleView.SimpleDamage], ty), Colour(t.DamageTone),
            Fit(t.Damage, _simpleW[MonsterSimpleView.SimpleDamage]));
        dl.AddText(new Vector2(x + _simpleX[MonsterSimpleView.SimplePriority], ty), Colour(t.PriorityTone), t.Priority);

        float dx = x + _simpleX[MonsterSimpleView.SimpleDebuffs], dw = _simpleW[MonsterSimpleView.SimpleDebuffs];
        ImGuiNET.ImGui.PushFont(ImGuiFonts.Get(UiFont.Ui11));
        if (MonsterSimpleView.CountsDebuffs(_simpleW))
            dl.AddText(new Vector2(dx, TextY(y, h)), Colour(t.DebuffTone), t.DebuffCount);
        else if (t.Debuffs.Length == 0)
            dl.AddText(new Vector2(dx, TextY(y, h)), Colour(t.DebuffTone), Fit("No debuffs", dw));
        else
            WordTags(t.Debuffs, new Vector2(dx, y + (h - ChipH) * 0.5f), dw,
                plain ? Tone.Plain : t.DebuffTone, plain ? null : t.DebuffTones);
        float sx = x + _simpleX[MonsterSimpleView.SimpleSpells], sw = _simpleW[MonsterSimpleView.SimpleSpells];
        if (sw <= 0) { }   // no room for the column (MonsterSimpleView.Widths)
        else if (t.Spells.Words.Length == 0)
            dl.AddText(new Vector2(sx, TextY(y, h)), Colour(t.Spells.Tone), Fit(MonsterShapes.None, sw));
        else
            WordTags(t.Spells.Words, new Vector2(sx, y + (h - ChipH) * 0.5f), sw,
                plain ? Tone.Plain : t.Spells.Tone, plain ? null : t.Spells.Tones);
        ImGuiNET.ImGui.PopFont();
    }

    /// <summary>For one monster's rule: a weapon picked for that monster in the Full view comes
    /// before the rule's, so say so.</summary>
    private string PickNote(Rule r, string before)
    {
        if (_view == null || string.IsNullOrWhiteSpace(r.Name) || MonsterRuleLogic.IsDefault(r)) return "";
        DamageRow? row = _view.Rows.Find(m => !m.IsDefault && m.Name.Equals(r.Name, StringComparison.OrdinalIgnoreCase));
        return row == null || row.AssignedWid == 0 ? ""
            : before + "The weapon picked for it in the Full view (" + WeaponLabel(row.AssignedWid, row) + ") comes before the rule's.";
    }

    // ── The editor ───────────────────────────────────────────────────────

    /// <summary>The editor's fields in equal columns: each takes one or more, and goes to the next
    /// line when the line is full. A line is as high as its highest field.</summary>
    private struct Grid
    {
        public const float ColGap = 20, LineGap = 12;
        public float Left, ColumnW, Y, LineH;
        public int Columns, Used;

        public Vector2 Place(int span, out float width)
        {
            span = Math.Min(span, Columns);
            if (Used + span > Columns) { Y += LineH + LineGap; LineH = 0; Used = 0; }
            var at = new Vector2(Left + Used * (ColumnW + ColGap), Y);
            width = span * ColumnW + (span - 1) * ColGap;
            Used += span;
            return at;
        }

        public void Took(float height) => LineH = Math.Max(LineH, height);
    }

    internal const float EditorPadX = 14;
    private const float EditorPadTop = 12, EditorPadBottom = 14, ResetW = 26, LabelGap = 5;

    private void SimpleEditor()
    {
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        Vector2 origin = ImGuiNET.ImGui.GetCursorScreenPos();
        var start = origin + new Vector2(EditorPadX, EditorPadTop);
        float width = ImGuiNET.ImGui.GetContentRegionAvail().X - 2 * EditorPadX;

        var now = (_seenRulesVersion, _seenVersion, new MonsterSimpleView.RuleTarget(_selected, _byMonster));
        if (_editor == null || _editor.For != now)
        {
            Rule? found = _byMonster ? now.Item3.Shown(_rules!.Parsed.Rules) : MonsterSimpleView.Find(_rules!.Parsed.Rules, _selected);
            if (found == null && !MonsterSimpleView.IsDefaultKey(_selected))
            {
                // Asked for a moment ago: wait, so that no click lands on another rule meanwhile.
                if (Environment.TickCount64 - _pendingSince < 3000)
                {
                    dl.AddText(start, MutedText, "Saving the rule…");
                    return;
                }
                _selected = MonsterSimpleView.DefaultKey;
                now = (_seenRulesVersion, _seenVersion, new MonsterSimpleView.RuleTarget(_selected, false));
            }
            _editor = BuildEditor(found ?? _simpleDef, now);
        }
        EditorText ed = _editor;
        ImGuiNET.ImGui.PushID(ed.For.Target.Key.GetHashCode());
        if (!_hosted) EditorTitle(ed, start, width);   // Monster Detail has its own

        int columns = width >= 540 ? 3 : 2;
        var grid = new Grid
        {
            Left = start.X, Y = _hosted ? start.Y : start.Y + ControlH + Grid.LineGap, Columns = columns,
            ColumnW = MathF.Floor((width - (columns - 1) * Grid.ColGap) / columns),
        };
        EditorWeapon(ref grid, ed);
        EditorDamage(ref grid, ed);
        EditorPriority(ref grid, ed);
        // The spell shapes stand beside the debuffs where one column holds them on a line. Where it
        // doesn't, they get two, and the extra vulnerability and your own debuffs fill the gaps.
        if (MonsterSimpleView.ToggleSpacing(Words(ed.Shapes), ed.Shapes.Length, grid.ColumnW).OneLine)
        {
            EditorToggles(ref grid, ed, 2, ed.DebuffHead, DebuffIds, ed.Debuffs);
            EditorToggles(ref grid, ed, 1, ed.ShapeHead, ShapeIds, ed.Shapes);
            EditorToggles(ref grid, ed, 2, ed.VoidHead, VoidDebuffIds, ed.VoidDebuffs);
            EditorExVuln(ref grid, ed);
            EditorCustom(ref grid, ed);
        }
        else if (columns == 2)
        {
            EditorExVuln(ref grid, ed);   // beside Priority
            EditorToggles(ref grid, ed, 2, ed.DebuffHead, DebuffIds, ed.Debuffs);
            EditorToggles(ref grid, ed, 2, ed.ShapeHead, ShapeIds, ed.Shapes);
            EditorToggles(ref grid, ed, 2, ed.VoidHead, VoidDebuffIds, ed.VoidDebuffs);
            EditorCustom(ref grid, ed);
        }
        else
        {
            EditorToggles(ref grid, ed, 2, ed.DebuffHead, DebuffIds, ed.Debuffs);
            EditorExVuln(ref grid, ed);   // beside the debuffs
            EditorToggles(ref grid, ed, 2, ed.ShapeHead, ShapeIds, ed.Shapes);
            EditorCustom(ref grid, ed);   // beside the shapes
            EditorToggles(ref grid, ed, 2, ed.VoidHead, VoidDebuffIds, ed.VoidDebuffs);
        }
        foreach (Choice choice in ed.Choices) EditorChoice(ref grid, ed, choice);
        if (!ed.IsDefault) EditorExpression(ref grid, ed);
        float endY = grid.Y + grid.LineH;

        if (ed.Note.Length > 0)
        {
            ImGuiNET.ImGui.SetCursorScreenPos(new Vector2(start.X, endY + Grid.LineGap));
            ImGuiNET.ImGui.PushTextWrapPos(ImGuiNET.ImGui.GetCursorPosX() + width);
            SafeImGui.TextColored(RynthTheme.VecOf(MutedText), ed.Note);
            ImGuiNET.ImGui.PopTextWrapPos();
            endY = ImGuiNET.ImGui.GetCursorScreenPos().Y;
        }
        _editorWant = endY - origin.Y + EditorPadBottom;
        ImGuiNET.ImGui.SetCursorScreenPos(new Vector2(origin.X, endY));
        ImGuiNET.ImGui.Dummy(new Vector2(1, EditorPadBottom));
        ImGuiNET.ImGui.PopID();
    }

    /// <summary>The rule's name, what it is used for, Details and Remove rule.</summary>
    private void EditorTitle(EditorText ed, Vector2 start, float width)
    {
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        const string removeLabel = "Remove rule", detailsLabel = "Details";
        float removeW = ed.IsDefault ? 0 : LabelWidth(removeLabel), detailsW = LabelWidth(detailsLabel);
        float rx = start.X + width - removeW, dx = rx - detailsW - (ed.IsDefault ? 0 : BarGap);
        float room = dx - BarGap - start.X;

        float ty = TextY(start.Y, ControlH);
        ImGuiNET.ImGui.PushFont(ImGuiFonts.Get(UiFont.UiBold14));
        float titleW = Math.Min(ImGuiNET.ImGui.CalcTextSize(ed.Title).X + 1, room * 0.6f);
        dl.AddText(new Vector2(start.X, ty), FullText, Fit(ed.Title, titleW));
        ImGuiNET.ImGui.PopFont();
        float usedX = start.X + titleW + BarGap, usedW = room - titleW - BarGap;
        if (usedW > 30)
        {
            dl.AddText(new Vector2(usedX, ty), MutedText, Fit(ed.Used, usedW));
            ImGuiNET.ImGui.SetCursorScreenPos(new Vector2(usedX, start.Y));
            ImGuiNET.ImGui.InvisibleButton("##used", new Vector2(usedW, ControlH));
            SafeImGui.SetItemTooltipEscaped(ed.UsedTip);
        }

        if (Button("##sdetails", detailsLabel, new Vector2(dx, start.Y), new Vector2(detailsW, ControlH), FullText, FieldFill, FieldLine))
            OpenDetails(ed);
        SafeImGui.SetItemTooltip(ed.IsDefault ? "Default's settings in Monster Detail."
            : "Monster Detail for this rule: what was learned about the monster of this name, or the rule's own page (rename, off hand, pet);\nits attack power, kite and prefer are there.");
        if (!ed.IsDefault && Button("##sremove", removeLabel, new Vector2(rx, start.Y), new Vector2(removeW, ControlH), DeleteRed, 0, RemoveLine))
            AskRemove(ed.For.Target.Key, ed.Rule);
    }

    /// <summary>A rule's Monster Detail: the monster's full page when one of that name was met,
    /// else the rule alone.</summary>
    private void OpenDetails(EditorText ed)
    {
        if (ed.IsDefault)
        {
            DamageDetailFace.Show(0, "Default");
            return;
        }
        string name = ed.Rule.Name;
        DamageRow? met = _view?.Rows.Find(r => !r.IsDefault && r.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        DamageDetailFace.Show(met?.Wcid ?? 0, name, MonsterSimpleView.RuleTarget.PageOf(_rules!.Parsed.Rules, ed.For.Target.Key));
    }

    /// <summary>The editor's strings and callbacks for rule <paramref name="r"/>.</summary>
    private EditorText BuildEditor(Rule r, (long Rules, long View, MonsterSimpleView.RuleTarget Target) now)
    {
        bool isDefault = now.Target.IsDefault;
        Rule def = _simpleDef;
        List<Rule> rules = _rules!.Parsed.Rules;
        bool inherits = !isDefault && MonsterInherit.Inherits(rules);
        bool own = !now.Target.ByMonster || HasOwnRule(r, now.Target);
        string monster = now.Target.ByMonster ? now.Target.Key.Name : r.Name;
        var of = new Subject(rules, monster, r, own, isDefault, inherits);
        // A monster without a rule of its own is shown what it is given.
        if (inherits && !own) r = MonsterInherit.Effective(rules, monster, r);
        MonsterSimpleView.Differences differs = MonsterSimpleView.FromDefault(r, def, _simpleDefWeapon);
        bool exVulnDiffers = MonsterSimpleView.ExVulnDiffers(r, def), customDiffers = MonsterSimpleView.CustomDiffers(r, def);
        string defName = _simpleDefWeapon == 0 ? "Auto" : WeaponLabel(_simpleDefWeapon, null);
        string weapon = isDefault || r.WeaponId == 0 ? defName : WeaponLabel(unchecked((uint)r.WeaponId), null);
        string damage = string.IsNullOrEmpty(r.DamageType) ? "Auto" : r.DamageType;

        string exVuln = Named(r.ExVuln, "None"), defExVuln = Named(def.ExVuln, "None");
        string used = MonsterSimpleView.UsedFor(r, !isDefault && _tags.IsGroup(r.Name));

        return new EditorText
        {
            For = now,
            Rule = r,
            IsDefault = isDefault,
            Inherits = inherits,
            Title = isDefault ? "Default" : MonsterSimpleView.ShownName(r),
            Used = used,
            UsedTip = SafeImGui.Escape(used),
            PrioKey = "simple:" + now.Target,
            Weapon = weapon,
            Damage = damage,
            DefaultDamage = string.IsNullOrEmpty(def.DamageType) ? "Auto" : def.DamageType,
            WeaponLook = of.Look("WeaponId", differs.Weapon, r.WeaponId != 0),
            DamageLook = of.Look("DamageType", differs.Damage, differs.Damage),
            PriorityLook = of.Look("Priority", differs.Priority, false),
            ExVulnLook = of.Look("ExVuln", exVulnDiffers, exVulnDiffers),
            CustomLook = of.Look("CustomDebuffs", customDiffers, customDiffers),
            DebuffHead = of.Head("Debuffs", differs.Debuffs, DamageCommands.DebuffDefs),
            VoidHead = inherits ? of.Head("Void Magic debuffs", false, DamageCommands.VoidDebuffDefs) : new Heading("Void Magic debuffs"),
            ShapeHead = of.Head("Spell shapes", differs.Shapes, DamageCommands.ShapeDefs),
            Debuffs = Toggles(DamageCommands.DebuffDefs, r, def, of),
            VoidDebuffs = Toggles(DamageCommands.VoidDebuffDefs, r, def, of),
            Shapes = Toggles(DamageCommands.ShapeDefs, r, def, of),
            ExVuln = exVuln,
            DefaultExVuln = defExVuln,
            Custom = r.CustomDebuffs ?? "",
            DefaultCustom = def.CustomDebuffs ?? "",
            // A monster still following another rule starts its own without that one's expression.
            Expression = own ? r.MatchExpression ?? "" : "",
            // What stands in front of the rule's weapon, and on Monster Detail what the shapes cast.
            Note = _hosted ? HostedNote(r) : PickNote(r, ""),
            Choices = _hosted ? HostedChoices(r, def, now.Target, of) : Array.Empty<Choice>(),
            SetPriority = PrioritySetter(now.Target),
        };
    }

    private static string Named(string? value, string unset) => string.IsNullOrWhiteSpace(value) ? unset : value;

    private static Toggle[] Toggles((string Field, string Label, string Tip)[] defs, Rule r, Rule def, in Subject of)
    {
        var toggles = new Toggle[defs.Length];
        for (int i = 0; i < defs.Length; i++)
        {
            var (field, label, tip) = defs[i];
            bool on = r.GetToggle(field);
            bool differs = !of.IsDefault && MonsterSimpleView.ToggleDiffers(r, def, field);
            string said = differs ? " (differs from Default)." : ".";
            if (of.Inherits)
            {
                MonsterInherit.Origin origin = of.Of(field);
                said = origin.Set ? ", set here.\nRight-click: use " + origin.From.Name + "'s value." : ", from " + origin.From.Name + ".";
            }
            toggles[i] = new Toggle(field, label, on, of.Look(field, differs, false), SafeImGui.Escape(tip + (on ? "\nOn" : "\nOff") + said));
        }
        return toggles;
    }

    private static string Titled(string what, bool isDefault, bool differs) =>
        isDefault ? what : what + (differs ? " · differs from Default" : " · same as Default");

    /// <summary>A field's label; returns where its control goes.</summary>
    private Vector2 Labelled(Vector2 at, float width, string label, string said = "", Tone tone = Tone.Inherited)
    {
        ImFontPtr small = ImGuiFonts.Get(UiFont.Ui11);
        ImGuiNET.ImGui.PushFont(small);
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        // What is said of where the value comes from follows the label, in the value's colour.
        float saidW = said.Length > 0 ? ImGuiNET.ImGui.CalcTextSize(said).X + 4 : 0;
        string shown = Fit(label, Math.Max(width * 0.5f, width - saidW));
        dl.AddText(at, MutedText, shown);
        if (saidW > 0)
        {
            float x = ImGuiNET.ImGui.CalcTextSize(shown).X + 4;
            dl.AddText(at + new Vector2(x, 0), ToneColour(tone), Fit(said, Math.Max(1, width - x)));
        }
        ImGuiNET.ImGui.PopFont();
        return new Vector2(at.X, at.Y + small.FontSize + LabelGap);
    }

    private static float FieldHeight(float control) => ImGuiFonts.Get(UiFont.Ui11).FontSize + LabelGap + control;

    /// <summary>A value picked from a list, its caret at the right, in <paramref name="tone"/>: gold
    /// and teal with an edge of their colour. True = clicked.</summary>
    private bool Select(string id, string text, Vector2 at, float width, Tone tone)
    {
        uint edge = tone == Tone.Own ? OwnLine : tone == Tone.Named ? AddTargetLine : FieldLine;
        bool clicked = Button(id, string.Empty, at, new Vector2(width, ControlH), FullText, FieldFill, edge);
        uint colour = ToneColour(tone);
        ImGuiNET.ImGui.GetWindowDrawList().AddText(new Vector2(at.X + 10, TextY(at.Y, ControlH)), colour, Fit(text, width - 32));
        PhosphorIcons.DrawCentered(ImGuiNET.ImGui.GetWindowDrawList(), ImGuiFonts.Get(UiFont.Ui11), PhosphorIcons.CaretDown,
            new Vector2(at.X + width - 19, at.Y), new Vector2(10, ControlH), colour);
        return clicked;
    }

    // The edits a click asks for are made in methods of their own: a lambda in a drawing method
    // would cost an allocation on every frame, clicked or not.

    private void OpenWeaponPicker(MonsterSimpleView.RuleTarget target, uint selected, Vector2 at)
    {
        _pickItems.Clear();
        _pickItems.Add((0, target.IsDefault ? "Auto" : "Default's weapon"));
        _pickItems.AddRange(_view!.MainHandChoices);
        OpenPicker(at, selected, id => DamageCommands.SetRuleWeapon(target, id));
    }

    /// <summary>A picker of words. Picking the one shown changes nothing, as it would give a monster
    /// without a rule of its own one; with <paramref name="pin"/>, for a field that is only
    /// inherited, it sets that value here.</summary>
    private void OpenWordPicker(string[] words, string current, Vector2 at, Action<string> picked, bool pin)
    {
        _pickItems.Clear();
        for (int i = 0; i < words.Length; i++) _pickItems.Add(((uint)i, words[i]));
        int sel = Math.Max(0, Array.FindIndex(words, w => w.Equals(current, StringComparison.OrdinalIgnoreCase)));
        OpenPicker(at, (uint)sel, i =>
        {
            string word = words[Math.Min((int)i, words.Length - 1)];
            if (pin || !word.Equals(current, StringComparison.OrdinalIgnoreCase)) picked(word);
        });
    }

    private void OpenDamagePicker(MonsterSimpleView.RuleTarget target, string current, Vector2 at, bool pin) =>
        OpenWordPicker(DamageCommands.DamageTypes, current, at, type => SetDamage(target, type), pin);

    private static void SetDamage(MonsterSimpleView.RuleTarget target, string type) =>
        DamageCommands.Edit(target, rule => rule.DamageType = type, "DamageType");

    private static Action<int> PrioritySetter(MonsterSimpleView.RuleTarget target) =>
        value => DamageCommands.Edit(target, rule => rule.Priority = value, "Priority");

    private static void Flip(MonsterSimpleView.RuleTarget target, string field) =>
        DamageCommands.Edit(target, rule => DamageCommands.FlipToggle(rule, field));

    private static void ClearWeapon(MonsterSimpleView.RuleTarget target) =>
        DamageCommands.Edit(target, static rule => rule.WeaponId = 0);

    private void EditorWeapon(ref Grid grid, EditorText ed)
    {
        Vector2 at = grid.Place(1, out float width);
        grid.Took(FieldHeight(ControlH));
        Vector2 pos = Labelled(at, width, "Weapon", ed.WeaponLook.Said, ed.WeaponLook.Tone);
        float pickW = ed.IsDefault ? width : width - ResetW - 6;
        if (Select("##sweapon", ed.Weapon, pos, pickW, ed.WeaponLook.Tone) && _view != null)
            OpenWeaponPicker(ed.For.Target, ed.IsDefault ? _simpleDefWeapon : unchecked((uint)ed.Rule.WeaponId),
                pos + new Vector2(0, ControlH));
        SafeImGui.SetItemTooltip(ed.IsDefault ? "The weapon for every monster with none of its own."
            : ed.Rule.WeaponId == 0 ? "None of its own: Default's weapon is used." : "The weapon RynthAi fights this rule's monsters with.");
        if (ed.IsDefault) return;
        if (!UseDefault("##sweapon_def", pos + new Vector2(pickW + 6, 0), ed.WeaponLook)) return;
        if (ed.Inherits) DamageCommands.Inherit(ed.For.Target, "WeaponId");
        else ClearWeapon(ed.For.Target);
    }

    private void EditorDamage(ref Grid grid, EditorText ed)
    {
        Vector2 at = grid.Place(1, out float width);
        grid.Took(FieldHeight(ControlH));
        Vector2 pos = Labelled(at, width, "Damage", ed.DamageLook.Said, ed.DamageLook.Tone);
        float pickW = ed.IsDefault ? width : width - ResetW - 6;
        if (Select("##sdamage", ed.Damage, pos, pickW, ed.DamageLook.Tone))
            OpenDamagePicker(ed.For.Target, ed.Damage, pos + new Vector2(0, ControlH), ed.Inherits && !ed.DamageLook.CanReset);
        SafeImGui.SetItemTooltip("Auto: picked from what the monster is weakest to.");
        if (ed.IsDefault) return;
        if (!UseDefault("##sdamage_def", pos + new Vector2(pickW + 6, 0), ed.DamageLook)) return;
        if (ed.Inherits) DamageCommands.Inherit(ed.For.Target, "DamageType");
        else SetDamage(ed.For.Target, ed.DefaultDamage);
    }

    /// <summary>The circular arrow beside a field (take Default's value, or where the rules inherit
    /// stop setting it); true when clicked.</summary>
    private static bool UseDefault(string id, Vector2 pos, in Look look)
    {
        var size = new Vector2(ResetW, ControlH);
        bool clicked = Button(id, string.Empty, pos, size, SoftText, FieldFill, FieldLine, enabled: look.CanReset);
        PhosphorIcons.DrawCentered(ImGuiNET.ImGui.GetWindowDrawList(), ImGuiFonts.Get(UiFont.Ui11), PhosphorIcons.ArrowCounterClockwise,
            pos, size, look.CanReset ? SoftText : IdleCross);
        if (string.IsNullOrEmpty(look.ResetTip)) ImGuiNET.ImGui.SetItemTooltip("Use Default's value");
        else SafeImGui.SetItemTooltipEscaped(look.ResetTip);
        return clicked;
    }

    private void EditorPriority(ref Grid grid, EditorText ed)
    {
        const float w = 2 * ControlH + 52;
        Vector2 at = grid.Place(1, out float width);
        grid.Took(FieldHeight(ControlH));
        // With where it comes from to say, the label is the one word.
        Vector2 pos = Labelled(at, width, ed.Inherits ? "Priority" : "Priority (higher is attacked first)",
            ed.PriorityLook.Said, ed.PriorityLook.Tone);
        ImGuiNET.ImGui.PushID("sprio");
        PrioStepper(ed.PrioKey, ed.Rule.Priority, ToneColour(ed.PriorityLook.Tone),
            MonsterRuleLogic.PriorityHelp, pos.X, pos.Y, w, ed.SetPriority, ControlH, large: true);
        ImGuiNET.ImGui.PopID();
        if (ed.Inherits && UseDefault("##sprio_def", pos + new Vector2(w + 6, 0), ed.PriorityLook))
            DamageCommands.Inherit(ed.For.Target, "Priority");
    }

    private static float Words(Toggle[] toggles)
    {
        float words = 0;
        foreach (Toggle t in toggles) words += ImGuiNET.ImGui.CalcTextSize(t.Label).X;
        return words;
    }

    private void EditorToggles(ref Grid grid, EditorText ed, int span, in Heading head, string[] ids, Toggle[] toggles)
    {
        Vector2 at = grid.Place(span, out float width);
        Vector2 pos = Labelled(at, width, head.Title, head.Said, head.Tone);
        float x = pos.X, y = pos.Y;
        var (pad, gap, _) = MonsterSimpleView.ToggleSpacing(Words(toggles), toggles.Length, width);
        for (int i = 0; i < toggles.Length; i++)
        {
            Toggle t = toggles[i];
            float bw = ImGuiNET.ImGui.CalcTextSize(t.Label).X + pad;
            if (x + bw > pos.X + width && x > pos.X) { x = pos.X; y += ToggleH + 6; }
            var (text, fill, edge) = ToggleColours(t.On, t.Look.Tone, ed.Inherits);
            if (Button(ids[i], t.Label, new Vector2(x, y), new Vector2(bw, ToggleH), text, fill, edge))
                Flip(ed.For.Target, t.Field);
            SafeImGui.SetItemTooltipEscaped(t.Tip);
            if (ed.Inherits && t.Look.CanReset && ImGuiNET.ImGui.IsItemClicked(ImGuiMouseButton.Right))
                DamageCommands.Inherit(ed.For.Target, t.Field);
            x += bw + gap;
        }
        grid.Took(y + ToggleH - at.Y);
    }

    /// <summary>A toggle's text, fill and edge. On is filled. The colour is gold for a value set
    /// here (where the rules don't inherit, one differing from Default); where they inherit, teal
    /// for a name rule's and plain for Default's.</summary>
    private static (uint Text, uint Fill, uint Edge) ToggleColours(bool on, Tone tone, bool inherits)
    {
        if (tone == Tone.Own) return (Gold, on ? OwnChipFill : SwitchFill, OwnLine);
        if (!inherits || tone == Tone.Named)
            return (on ? NamedText : SoftText, on ? NamedChipFill : SwitchFill, on || inherits ? AddTargetLine : FieldLine);
        return (on ? FullText : InheritedText, on ? ChipFill : SwitchFill, on ? InheritedText : FieldLine);
    }

    private void EditorExVuln(ref Grid grid, EditorText ed)
    {
        Vector2 at = grid.Place(1, out float width);
        grid.Took(FieldHeight(ControlH));
        Vector2 pos = Labelled(at, width, "Extra vulnerability", ed.ExVulnLook.Said, ed.ExVulnLook.Tone);
        float pickW = ed.IsDefault ? width : width - ResetW - 6;
        if (Select("##sexvuln", ed.ExVuln, pos, pickW, ed.ExVulnLook.Tone))
            OpenExVulnPicker(ed.For.Target, ed.ExVuln, pos + new Vector2(0, ControlH), ed.Inherits && !ed.ExVulnLook.CanReset);
        SafeImGui.SetItemTooltip(ExVulnTip);
        if (ed.IsDefault) return;
        if (!UseDefault("##sexvuln_def", pos + new Vector2(pickW + 6, 0), ed.ExVulnLook)) return;
        if (ed.Inherits) DamageCommands.Inherit(ed.For.Target, "ExVuln");
        else SetExVuln(ed.For.Target, ed.DefaultExVuln);
    }

    private void OpenExVulnPicker(MonsterSimpleView.RuleTarget target, string current, Vector2 at, bool pin) =>
        OpenWordPicker(DamageCommands.ExVulnTypes, current, at, type => SetExVuln(target, type), pin);

    private static void SetExVuln(MonsterSimpleView.RuleTarget target, string type) =>
        DamageCommands.Edit(target, rule => rule.ExVuln = type, "ExVuln");

    private void EditorCustom(ref Grid grid, EditorText ed)
    {
        Vector2 at = grid.Place(1, out float width);
        grid.Took(FieldHeight(ControlH));
        Vector2 pos = Labelled(at, width, "Your own debuffs", ed.CustomLook.Said, ed.CustomLook.Tone);
        float boxW = ed.IsDefault ? width : width - ResetW - 6;
        if (Typed("##scustom", _editCustom, ref _customIn, ref _customTyping, ed.For.Target, ed.Custom, pos, boxW, "Spell names, comma separated",
                ToneColour(ed.CustomLook.Tone)) is { } typed)
            SetCustom(ed.For.Target, typed.Trim(',').Trim());
        ImGuiNET.ImGui.SetItemTooltip("Debuffs of your own, comma separated. A spell's base name casts the best tier you know\n"
            + "(e.g. Corrosion Vulnerability Other); a full name casts that spell. Enter to save.");
        if (ed.IsDefault) return;
        if (!UseDefault("##scustom_def", pos + new Vector2(boxW + 6, 0), ed.CustomLook)) return;
        if (ed.Inherits) DamageCommands.Inherit(ed.For.Target, "CustomDebuffs");
        else SetCustom(ed.For.Target, ed.DefaultCustom);
    }

    private static void SetCustom(MonsterSimpleView.RuleTarget target, string debuffs) =>
        DamageCommands.Edit(target, rule => rule.CustomDebuffs = debuffs);

    /// <summary>The rule's match expression. Default covers every monster left over, so it has none.</summary>
    private void EditorExpression(ref Grid grid, EditorText ed)
    {
        Vector2 at = grid.Place(2, out float width);
        grid.Took(FieldHeight(ControlH));
        Vector2 pos = Labelled(at, width, "Only when");
        if (Typed("##sexpr", _editExpr, ref _exprIn, ref _exprTyping, ed.For.Target, ed.Expression, pos, width,
                "Always (by name only)", FullText) is { } typed)
            SetExpression(ed.For.Target, typed);
        ImGuiNET.ImGui.SetItemTooltip("Only when this is true as well (empty = by name only). It narrows which monsters the rule covers;\n"
            + "it never stops attacks by itself (Priority 0 does). Enter to save.\n"
            + "Variables: name, range, typeid, maxhp, metastate, true, false\n"
            + "Examples: range>5, maxhp>1000, name==\"Olthoi Larvae\" (quote a name with spaces)");
    }

    /// <summary>Saves the expression and keeps a listed rule selected: its key changes with it.</summary>
    private void SetExpression(MonsterSimpleView.RuleTarget target, string expression)
    {
        if (_rules == null) return;
        MonsterSimpleView.RuleKey after = MonsterSimpleView.Retyped(_rules.Parsed.Rules, target.Key, expression);
        DamageCommands.Edit(target, rule => rule.MatchExpression = expression);
        if (target.ByMonster || !_selected.Equals(target.Key)) return;
        _selected = after;
        _pendingSince = Environment.TickCount64;
    }

    /// <summary>A typed field of the editor holding <paramref name="saved"/>; returns the new text once,
    /// when it is entered or the box is left with it changed.</summary>
    private static string? Typed(string id, byte[] buffer, ref (MonsterSimpleView.RuleTarget Target, string Value)? filled, ref bool typing,
        MonsterSimpleView.RuleTarget target, string saved, Vector2 at, float width, string hint, uint colour)
    {
        if (filled is not { } f || !f.Target.Equals(target) || (!typing && f.Value != saved))
        {
            WriteUtf8(buffer, saved);
            filled = (target, saved);
        }
        bool enter = HintInput(id, buffer, at.X, at.Y, width, hint, height: ControlH, colour: colour);
        typing = ImGuiNET.ImGui.IsItemActive();
        if (!enter && !ImGuiNET.ImGui.IsItemDeactivatedAfterEdit()) return null;
        string typed = Utf8(buffer).Trim();
        return typed == saved ? null : typed;
    }

    // ── Footer ───────────────────────────────────────────────────────────

    private const string SimpleHint = "Full view shows every monster met and what was learned";

    private void SimpleFooter(float left, float y, float right)
    {
        if (_simpleInherits) KeyFooter(left, y, right, _ruleCount, "set here", "from a name rule", "from Default", SimpleHint);
        else KeyFooter(left, y, right, _ruleCount, "differs from Default", "", "same as Default", SimpleHint);
    }

    // ── Popups ───────────────────────────────────────────────────────────

    private void AskRemove(MonsterSimpleView.RuleKey key, Rule r)
    {
        _removal = MonsterSimpleView.Removal.Of(_rules!.Parsed.Rules, key);
        if (_removal == null) return;
        _ruleRemoveTitle = "Remove rule " + MonsterSimpleView.ShownName(r) + "?";
        _ruleRemoveText = MonsterSimpleView.RemoveText(_rules!.Parsed.Rules, r, _monsterNames);
        _ruleRemoveOpen = true;
    }

    private void SimplePopups()
    {
        if (_removal is { Refused: true })
        {
            _removal = null;
            _ruleRemoveTitle = "Nothing removed";
            _ruleRemoveText = MonsterSimpleView.ListChanged;
            _ruleRemoveOpen = true;
        }
        if (_ruleRemoveOpen)
        {
            _ruleRemoveOpen = false;
            Vector2 wp = ImGuiNET.ImGui.GetWindowPos(), ws = ImGuiNET.ImGui.GetWindowSize();
            ImGuiNET.ImGui.SetNextWindowPos(new Vector2(wp.X + Math.Max(4, (ws.X - 360) / 2), wp.Y + Math.Max(8, (ws.Y - 180) / 3)));
            ImGuiNET.ImGui.OpenPopup("##dmg_srm");
        }
        if (BeginAskPopup("##dmg_srm", 360))
        {
            ImGuiNET.ImGui.PushTextWrapPos(0);
            SafeImGui.TextColored(RynthTheme.VecOf(RynthTheme.Text), _ruleRemoveTitle);
            ImGuiNET.ImGui.Dummy(new Vector2(0, 4));
            SafeImGui.TextColored(RynthTheme.VecOf(RynthTheme.Text), _ruleRemoveText);
            ImGuiNET.ImGui.PopTextWrapPos();
            ImGuiNET.ImGui.Dummy(new Vector2(0, 6));
            float w = ImGuiNET.ImGui.GetContentRegionAvail().X;
            Vector2 p = ImGuiNET.ImGui.GetCursorScreenPos();
            if (_removal == null)
            {
                if (Button("##srm_ok", "Close", new Vector2(p.X + w - 80, p.Y), new Vector2(80, 24), White, EntryBg, EntryBorder))
                    ImGuiNET.ImGui.CloseCurrentPopup();
            }
            else
            {
                if (Button("##srm_no", "Cancel", new Vector2(p.X + w - 176, p.Y), new Vector2(80, 24), White, EntryBg, EntryBorder))
                    ImGuiNET.ImGui.CloseCurrentPopup();
                if (Button("##srm_yes", PhosphorIcons.Trash + " Remove", new Vector2(p.X + w - 88, p.Y), new Vector2(88, 24), White, ClearBg, ResetBorder))
                {
                    DamageCommands.RemoveListed(_removal);
                    if (_selected.Equals(_removal.Key)) _selected = MonsterSimpleView.DefaultKey;
                    ImGuiNET.ImGui.CloseCurrentPopup();
                }
            }
            ImGuiNET.ImGui.SetCursorScreenPos(new Vector2(p.X, p.Y + 24));
            ImGuiNET.ImGui.Dummy(new Vector2(0, 0));
            ImGuiNET.ImGui.EndPopup();
        }

        if (_addOpen)
        {
            _addOpen = false;
            ImGuiNET.ImGui.SetNextWindowPos(new Vector2(Math.Max(0, _addPos.X), _addPos.Y));
            ImGuiNET.ImGui.OpenPopup("##dmg_addname");
        }
        if (BeginAskPopup("##dmg_addname", AddPopupW))
        {
            if (ImGuiNET.ImGui.IsWindowAppearing()) { Array.Clear(_newRuleName); Array.Clear(_newRuleExpr); }
            float w = ImGuiNET.ImGui.GetContentRegionAvail().X;
            Vector2 p = ImGuiNET.ImGui.GetCursorScreenPos();
            if (ImGuiNET.ImGui.IsWindowAppearing()) ImGuiNET.ImGui.SetKeyboardFocusHere();
            bool enter = HintInput("##addname", _newRuleName, p.X, p.Y, w, "Name part, e.g. Olthoi…");
            ImGuiNET.ImGui.SetItemTooltip("Every monster whose name contains this.");
            enter |= HintInput("##addexpr", _newRuleExpr, p.X, p.Y + 26, w, "Match expression (optional)…");
            ImGuiNET.ImGui.SetItemTooltip("Only when this is true as well.\nVariables: name, range, typeid, maxhp, metastate");
            if (Button("##addtarget", PhosphorIcons.Crosshair + " Target", new Vector2(p.X, p.Y + 54), new Vector2(80, 24), White, EntryBg, EntryBorder))
                FillTargetName();
            ImGuiNET.ImGui.SetItemTooltip("Fill in the monster you have selected");
            bool add = Button("##addgo", PhosphorIcons.Plus + " Add rule", new Vector2(p.X + w - 92, p.Y + 54), new Vector2(92, 24), Teal, EntryBg, Teal);
            if (add | enter)
            {
                string name = Utf8(_newRuleName).Trim();
                if (name.Length > 0 && !name.Equals("Default", StringComparison.OrdinalIgnoreCase) && _rules != null)
                {
                    AddByName(name, Utf8(_newRuleExpr).Trim());
                    ImGuiNET.ImGui.CloseCurrentPopup();
                }
            }
            ImGuiNET.ImGui.SetCursorScreenPos(new Vector2(p.X, p.Y + 78));
            ImGuiNET.ImGui.Dummy(new Vector2(0, 0));
            ImGuiNET.ImGui.EndPopup();
        }
    }

    private void FillTargetName()
    {
        string target = _rules?.Parsed.CurrentTargetName ?? "";
        if (target.Length > 0) WriteUtf8(_newRuleName, target);
    }

    /// <summary>Adds the rule by name (DamageCommands.AddRule), then selects the rule it found or
    /// added in the Simple view.</summary>
    private void AddByName(string name, string expression)
    {
        if (MonsterSimpleView.AddKey(_rules!.Parsed.Rules, name, expression) is not { } key) return;
        DamageCommands.AddRule(name, expression);
        Select(key);
    }

    private static bool BeginAskPopup(string id, float width)
    {
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.PopupBg, PickerBg);
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Border, Teal);
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.PopupRounding, 6f);
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(14, 12));
        ImGuiNET.ImGui.SetNextWindowSize(new Vector2(width, 0));
        bool open = ImGuiNET.ImGui.BeginPopup(id);
        ImGuiNET.ImGui.PopStyleVar(2);
        ImGuiNET.ImGui.PopStyleColor(2);
        return open;
    }
}
