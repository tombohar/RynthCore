// ============================================================================
//  RynthCore.Engine - ImGui/Panels/Classic/ClassicMonstersTab.cs
//  The Classic look's Monsters tab (2026-12-11 rebuild). The layout is the old
//  VTank-style one, as OpenAC MossTank lays it out: one wide list of monster
//  rules, a row each, with a tick column per debuff and spell shape at its
//  left (F B G I Y V, A R S, WC FC Cp DC Cs) and Name, P, Dmg type, Ex. Vuln,
//  Weapon, Offhand and PetDmg after them; under it a name box with Add and
//  Add Sel. Only the layout was taken (MossTank's markup is GPL: nothing of it
//  was copied); every control is RynthAi's own, in the Classic look's Rynth
//  colours, sent the Damage panel's way (DamageCommands, MonsterSimpleView):
//
//    a tick       flips that debuff / shape on the row's rule (FlipToggle:
//                 the last spell shape never goes off, Bolt comes back)
//    Name         selects the row (for Remove); its tooltip: what RynthAi
//                 has learned about the monster
//    P, Dmg type, Ex. Vuln, Weapon, Offhand, PetDmg   a click picks a value
//    Add          a name rule for the typed name (AddRule)
//    Add Sel      the monster selected in game gets a rule of its own
//    Remove       drops the selected rule after asking
//    More         the Damage panel (Bolt / Blast / Wall, kite, attack power,
//                 match expressions, learned damage)
//
//  MossTank's move up / down columns are left out: RynthAi's monster rules
//  have no order to change (the longest matching name wins). AC's render
//  thread only.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text;
using ImGuiNET;
using RynthCore.Engine.UI;
using RynthCore.Engine.UI.Data;
using RynthCore.Engine.UI.Panels;
using static RynthCore.Engine.ImGuiBackend.Panels.Classic.ClassicKit;

namespace RynthCore.Engine.ImGuiBackend.Panels.Classic;

internal sealed class ClassicMonstersTab : IClassicTab
{
    public string Name => "Monsters";

    private const float RowH = 17, HeadH = 15, BottomH = 24, CheckW = 14;

    // The tick columns, in the layout's order: header letters, rule field, tooltip.
    private static readonly (string Head, string Field, string Tip)[] Checks =
    {
        ("F", "Fester", "Fester (Decrepitude's Grasp / Fester Other)"),
        ("B", "Broadside", "Broadside (Missile Weapons Ineptitude)"),
        ("G", "GravityWell", "Gravity Well (Vulnerability Other)"),
        ("I", "Imperil", "Imperil (Gossamer Flesh / Imperil Other)"),
        ("Y", "Yield", "Yield (Magic Yield Other)"),
        ("V", "Vuln", "Vulnerability (element-matched)"),
        ("A", "UseArc", "Arc spells"),
        ("R", "UseRing", "Ring spells"),
        ("S", "UseStreak", "Streak spells"),
        ("WC", "WeakeningCurse", "Weakening Curse (Void): the monster does less damage"),
        ("FC", "FesteringCurse", "Festering Curse (Void): the monster is healed less"),
        ("Cp", "Corruption", "Corruption (Void): Nether damage over about 30 seconds"),
        ("DC", "DestructiveCurse", "Destructive Curse (Void): Nether damage over about 30 seconds"),
        ("Cs", "Corrosion", "Corrosion (Void): Nether damage over about 15 seconds"),
    };
    private static readonly string[] CheckIds = Array.ConvertAll(Checks, static c => "##ck_" + c.Field);
    private static readonly string[] Priorities = BuildPriorities();
    private static readonly string[] PetShown = Array.ConvertAll(DamageCommands.PetDamageTypes, static t => t == "PAuto" ? "Auto" : t);

    private MonsterSimpleView.RuleKey _sel = MonsterSimpleView.DefaultKey;
    // The selected rule, found again when the rules or the selection change.
    private MonsterRulesSnapshot? _selIn;
    private MonsterSimpleView.RuleKey _selFound;
    private MonstersPanel.Rule? _selRule;
    private long _pendingSince;   // when a rule was asked for and selected before the rules came back with it
    private int _first;
    private float _grab;
    private readonly byte[] _name = new byte[96];

    // Remove asks first: the rule it is about and what removing it drops, until answered.
    private const string AskId = "##cmo_ask";
    private MonsterSimpleView.Removal? _removal;   // asked or sent; null once the question only reports
    private string _askTitle = "", _askText = "";
    private bool _askOpen;

    // The texts the tab draws, made when what they say changes: nothing is put together per frame.
    private const string NoTargetTip = "Select a monster in game to make a rule for it.",
        NoRemoveTip = "Default can't be removed.";
    private static readonly List<MonstersPanel.Rule> NoRules = new();
    private MonsterRulesSnapshot? _textsFor;
    private string _countText = "waiting for RynthAi", _targetText = "No target", _addTip = NoTargetTip;
    private bool _canAdd;
    private string[] _priText = Array.Empty<string>(), _nameTips = Array.Empty<string>();
    private MonstersPanel.Rule? _noteFor;
    private string _removeTip = NoRemoveTip;

    // Weapon and off-hand picker items, rebuilt when the rules snapshot or the damage view changes.
    private MonsterRulesSnapshot? _itemsFor;
    private DamageView? _choicesFor;
    private string[] _weaponNames = Array.Empty<string>();
    private int[] _weaponIds = Array.Empty<int>();
    private string[] _offNames = Array.Empty<string>();
    private int[] _offIds = Array.Empty<int>();
    private readonly Dictionary<int, string> _weaponById = new();
    private int _defaultWeapon;   // the DEFAULT line's, wherever it is kept

    public void Shown()
    {
        UiSources.MonsterRules.Subscribe();
        UiSources.MonsterRules.RequestRefresh();
        UiSources.Damage.Subscribe();
        UiSources.Damage.RequestRefresh();
    }

    public void Hidden()
    {
        UiSources.MonsterRules.Unsubscribe();
        UiSources.Damage.Unsubscribe();
    }

    public float Draw(ClassicContext ctx, Vector2 o, float w)
    {
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        MonsterRulesSnapshot? snap = UiSources.MonsterRules.Current?.Value;
        MonstersPanel.Payload? data = snap?.Parsed;
        List<MonstersPanel.Rule> rules = data?.Rules ?? NoRules;
        DamageView? damage = UiSources.Damage.Current?.Value;
        if (snap != null && (!ReferenceEquals(snap, _itemsFor) || !ReferenceEquals(damage, _choicesFor))) BuildWeapons(snap, damage);
        if (!ReferenceEquals(snap, _textsFor)) BuildTexts(snap);
        MonstersPanel.Rule? sel = Selected(snap, rules, out _);
        if (!ReferenceEquals(sel, _noteFor)) BuildSelected(sel);
        float y = o.Y;

        // Columns: the ticks, then Name, P, Dmg type, Ex. Vuln, Weapon, Offhand, PetDmg (Name, Weapon and Offhand share what's left).
        float listW = w - Px(16), cw = Px(CheckW);
        float textX = o.X + Px(2) + Checks.Length * cw + Px(4);
        float cP = Px(22), cDmg = Px(54), cEx = Px(54), cPet = Px(46);
        float flex = Math.Max(Px(120), o.X + listW - textX - cP - cDmg - cEx - cPet);
        float cName = MathF.Floor(flex * 0.40f), cWeap = MathF.Floor(flex * 0.30f), cOff = flex - cName - cWeap;
        float xName = textX, xP = xName + cName, xDmg = xP + cP, xEx = xDmg + cDmg, xWeap = xEx + cEx, xOff = xWeap + cWeap, xPet = xOff + cOff;

        // Header.
        float hh = Px(HeadH);
        for (int c = 0; c < Checks.Length; c++)
        {
            float cx = o.X + Px(2) + c * cw;
            float tw = Measure(Checks[c].Head, 9).X;
            TextMid(dl, cx + (cw - tw) * 0.5f, y, hh, Checks[c].Head, Dim, 9);
            ImGuiNET.ImGui.SetCursorScreenPos(new Vector2(cx, y));
            ImGuiNET.ImGui.InvisibleButton("##hd" + c, new Vector2(cw, hh));
            SafeImGui.SetItemTooltip(Checks[c].Tip);
        }
        TextMid(dl, xName + Px(2), y, hh, "Name", Dim, 10);
        TextMid(dl, xP, y, hh, "P", Dim, 10);
        TextMid(dl, xDmg, y, hh, "Dmg type", Dim, 10);
        TextMid(dl, xEx, y, hh, "Ex. Vuln", Dim, 10);
        TextMid(dl, xWeap, y, hh, "Weapon", Dim, 10);
        TextMid(dl, xOff, y, hh, "Offhand", Dim, 10);
        TextMid(dl, xPet, y, hh, "PetDmg", Dim, 10);
        y += hh;

        // The list.
        float rh = Px(RowH);
        int visible = ListRows(y, Px(BottomH) + Px(4), rh);
        float listH = rh * visible;
        var listMin = new Vector2(o.X, y);
        dl.AddRectFilled(listMin, listMin + new Vector2(listW, listH), ListBg);
        _first = Wheel(listMin, listMin + new Vector2(w, listH), _first, rules.Count, visible);
        _first = Math.Clamp(_first, 0, Math.Max(0, rules.Count - visible));
        for (int row = 0; row < visible && _first + row < rules.Count; row++)
        {
            int i = _first + row;
            MonstersPanel.Rule r = rules[i];
            var p = new Vector2(o.X, y + row * rh);
            bool isSel = ReferenceEquals(r, sel), isDefault = MonsterRuleLogic.IsDefault(r);
            if (isSel) RowSelected(dl, p, p + new Vector2(listW, rh));
            else if ((i & 1) == 1) dl.AddRectFilled(p, p + new Vector2(listW, rh), Bg(WithAlpha(AltRow, 0x60)));
            ImGuiNET.ImGui.PushID(i);
            MonsterSimpleView.RuleKey key = MonsterSimpleView.KeyOf(rules, r);

            for (int c = 0; c < Checks.Length; c++)
            {
                var cp = new Vector2(o.X + Px(2) + c * cw, p.Y);
                ImGuiNET.ImGui.SetCursorScreenPos(cp);
                if (ImGuiNET.ImGui.InvisibleButton(CheckIds[c], new Vector2(cw, rh)))
                    Flip(MonsterSimpleView.RuleTarget.Listed(key), Checks[c].Field);
                bool hot = ImGuiNET.ImGui.IsItemHovered();
                if (hot) dl.AddRectFilled(cp, cp + new Vector2(cw, rh), Hover);
                if (hot) SafeImGui.SetItemTooltip(Checks[c].Tip + (r.GetToggle(Checks[c].Field) ? ": on" : ": off"));
                Tick(dl, cp, cw, rh, r.GetToggle(Checks[c].Field), c >= 9);
            }

            // Name: selects the row.
            ImGuiNET.ImGui.SetCursorScreenPos(new Vector2(xName, p.Y));
            if (ImGuiNET.ImGui.InvisibleButton("##name", new Vector2(cName, rh))) Select(key);
            if (ImGuiNET.ImGui.IsItemHovered() && !isSel) dl.AddRectFilled(new Vector2(xName, p.Y), new Vector2(xName + cName, p.Y + rh), Hover);
            SafeImGui.SetItemTooltipEscaped(_nameTips[i]);
            TextClip(dl, xName + Px(2), p.Y, rh, xP - Px(4), MonsterSimpleView.ShownName(r), isDefault ? Gold : White, 10, bold: isDefault);

            var target = MonsterSimpleView.RuleTarget.Listed(key);
            if (Cell("##pri", _priText[i], xP, p.Y, cP, rh, Text))
                PickPriority(ctx, target, new Vector2(xP, p.Y + rh), r.Priority);
            SafeImGui.SetItemTooltip("Priority: higher priority monsters are attacked first. Click to change.");
            if (Cell("##dmg", r.DamageType, xDmg, p.Y, cDmg, rh, Amber))
                PickDamage(ctx, target, new Vector2(xDmg, p.Y + rh), Math.Max(0, Array.IndexOf(DamageCommands.DamageTypes, r.DamageType)));
            SafeImGui.SetItemTooltip("The damage type to use. Auto: picked from what the monster is weakest to.");
            string ex = string.IsNullOrEmpty(r.ExVuln) ? "None" : r.ExVuln;
            if (Cell("##ex", ex, xEx, p.Y, cEx, rh, ex == "None" ? Faint : Text))
                PickExVuln(ctx, target, new Vector2(xEx, p.Y + rh), Math.Max(0, Array.IndexOf(DamageCommands.ExVulnTypes, ex)));
            SafeImGui.SetItemTooltip("An extra vulnerability to cast besides the element-matched one.");
            int weapon = isDefault ? _defaultWeapon : r.WeaponId;
            string weaponText = weapon != 0 ? WeaponName(weapon) : isDefault ? "Auto (per monster)" : "Default's";
            if (Cell("##wpn", weaponText, xWeap, p.Y, cWeap, rh, weapon == 0 ? Faint : Text))
                PickWeapon(ctx, target, new Vector2(xWeap, p.Y + rh), Math.Max(cWeap, Px(160)), Array.IndexOf(_weaponIds, weapon));
            if (ImGuiNET.ImGui.IsItemHovered())   // the texts are put together only while hovered
                SafeImGui.SetItemTooltipEscaped(SafeImGui.Escape("Weapon: " + weaponText + "\nThe weapon or caster RynthAi fights this monster with. Click to change."));
            string off = OffhandName(r.OffhandId, isDefault);
            bool offAuto = r.OffhandId == 0 || (isDefault && r.OffhandId == 1);
            if (Cell("##off", off, xOff, p.Y, cOff, rh, offAuto ? Faint : Text))
                PickOffhand(ctx, target, new Vector2(xOff, p.Y + rh), Math.Max(cOff, Px(160)), isDefault, r.OffhandId);
            if (ImGuiNET.ImGui.IsItemHovered())
                SafeImGui.SetItemTooltipEscaped(SafeImGui.Escape("Off hand: " + off
                    + (isDefault ? "" : "\nDefault: as the Default rule has it.") + "\nClick to change."));
            int pet = Math.Max(0, Array.IndexOf(DamageCommands.PetDamageTypes, r.PetDamage));
            if (Cell("##pet", PetShown[pet], xPet, p.Y, Math.Min(cPet, o.X + listW - xPet), rh, pet == 0 ? Faint : Text))
                PickPet(ctx, target, new Vector2(xPet, p.Y + rh), pet);
            SafeImGui.SetItemTooltip("The damage type your pets use on this monster. Click to change.");
            ImGuiNET.ImGui.PopID();
        }
        if (rules.Count == 0)
            TextMid(dl, o.X + Px(6), y, rh, data == null ? "Waiting for RynthAi…" : "No rules.", Dim, 10);
        _first = Scrollbar("##cmo_sb", new Vector2(o.X + listW, y), listH, rules.Count, visible, _first, ref _grab);
        y += listH + Px(4);

        // Name box, Add, Add Sel, Remove ... target, More.
        {
            float h = Px(BottomH), bh = Px(19), by = y + (h - bh) * 0.5f;
            float boxW = MathF.Floor(listW * 0.36f), bw = Px(52);
            bool done = TextField("##cmo_name", _name, new Vector2(o.X, by), boxW, bh, "monster name", out _);
            string typed = Typed();
            bool enter = done && (ImGuiNET.ImGui.IsKeyDown(ImGuiKey.Enter) || ImGuiNET.ImGui.IsKeyDown(ImGuiKey.KeypadEnter));
            float bx = o.X + boxW + Px(6);
            if ((Button("##cmo_addname", "Add", new Vector2(bx, by), bw, ButtonColor.Blue, data != null && typed.Length > 0, 19) || enter)
                && data != null && typed.Length > 0)
                AddName(rules, typed);
            SafeImGui.SetItemTooltip("Add a rule for every monster whose name contains the typed text");
            bx += bw + Px(4);
            if (Button("##cmo_add", "Add Sel", new Vector2(bx, by), bw + Px(4), ButtonColor.Blue, _canAdd, 19))
                AddTarget(rules, data?.CurrentTargetName ?? string.Empty);
            SafeImGui.SetItemTooltipEscaped(_addTip);
            bx += bw + Px(8);
            bool canRemove = sel != null && !MonsterRuleLogic.IsDefault(sel);
            if (Button("##cmo_remove", "Remove", new Vector2(bx, by), bw + Px(8), ButtonColor.Red, canRemove, 19) && sel != null)
                AskRemove(rules, sel);
            SafeImGui.SetItemTooltipEscaped(_removeTip);
            bx += bw + Px(14);
            var plate = new Vector2(o.X + w - Px(46), y + (h - Px(17)) * 0.5f);
            if (Plate("##cmo_damage", "More", plate))
                PanelRouter.ToggleMonsters();
            SafeImGui.SetItemTooltip("The Damage panel: Bolt / Blast / Wall, kite, attack power, match expressions, learned damage");
            string target = data?.CurrentTargetName ?? string.Empty;
            TextClip(dl, bx, y, h, plate.X - Px(6), _targetText, target.Length > 0 ? Gold : Faint, 10);
            y += h;
        }
        RemoveQuestion();
        return y - o.Y;
    }

    /// <summary>A tick cell: a lit light when on, a dark socket when off (the Void ones a shade apart).</summary>
    private static void Tick(ImDrawListPtr dl, Vector2 p, float w, float h, bool on, bool voidCol)
    {
        var c = p + new Vector2(w * 0.5f, h * 0.5f);
        float r = Px(4.5f);
        if (on)
        {
            uint col = voidCol ? RynthTheme.Highlight : Accent;
            dl.AddCircleFilled(c, r + Px(1), WithAlpha(col, 0x40), 12);
            dl.AddCircleFilled(c, r, col, 12);
        }
        else
        {
            dl.AddCircleFilled(c, r, RynthTheme.Inset, 12);
            dl.AddCircle(c, r, WithAlpha(RynthTheme.Border, 0xA0), 12, Math.Max(1f, Px(1)));
        }
    }

    /// <summary>A clickable text cell; true when clicked.</summary>
    private static bool Cell(string id, string text, float x, float y, float w, float h, uint color)
    {
        if (w <= Px(4)) return false;
        ImGuiNET.ImGui.SetCursorScreenPos(new Vector2(x, y));
        bool clicked = ImGuiNET.ImGui.InvisibleButton(id, new Vector2(w, h));
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        if (ImGuiNET.ImGui.IsItemHovered()) dl.AddRectFilled(new Vector2(x, y), new Vector2(x + w, y + h), Hover);
        TextClip(dl, x + Px(2), y, h, x + w - Px(3), text, color, 10);
        return clicked;
    }

    private string Typed()
    {
        int len = Array.IndexOf(_name, (byte)0);
        return Encoding.UTF8.GetString(_name, 0, len < 0 ? _name.Length : len).Trim();
    }

    private void AddName(List<MonstersPanel.Rule> rules, string name)
    {
        MonsterSimpleView.RuleKey? key = MonsterSimpleView.AddKey(rules, name, string.Empty);
        DamageCommands.AddRule(name, string.Empty);
        if (key is { } k) { Select(k); _pendingSince = Environment.TickCount64; }
        Array.Clear(_name);
    }

    // Default's own 0 means Auto (it has nothing to follow), as the Damage panel shows it.
    private string OffhandName(int id, bool isDefault) =>
        isDefault && id == 0 ? DamageCommands.OffhandModeNames[1]
        : id >= 0 && id < DamageCommands.OffhandModeNames.Length ? DamageCommands.OffhandModeNames[id]
        : _weaponById.TryGetValue(id, out string? n) ? n : "Item " + unchecked((uint)id).ToString(CultureInfo.InvariantCulture);

    private static string[] BuildPriorities()
    {
        var p = new string[21];
        for (int i = 0; i < p.Length; i++) p[i] = i.ToString(CultureInfo.InvariantCulture);
        return p;
    }

    // The changes a click asks for are made in methods of their own: a lambda in a drawing method
    // would cost an allocation on every frame, clicked or not.

    private static void PickPriority(ClassicContext ctx, MonsterSimpleView.RuleTarget target, Vector2 at, int current) =>
        ctx.Popup.Open(at, Px(44), Priorities, Math.Clamp(current, 0, Priorities.Length - 1),
            k => DamageCommands.Edit(target, r => r.Priority = k, "Priority"));

    private static void PickDamage(ClassicContext ctx, MonsterSimpleView.RuleTarget target, Vector2 at, int current) =>
        ctx.Popup.Open(at, Px(90), DamageCommands.DamageTypes, current,
            k => DamageCommands.Edit(target, r => r.DamageType = DamageCommands.DamageTypes[k], "DamageType"));

    private static void PickExVuln(ClassicContext ctx, MonsterSimpleView.RuleTarget target, Vector2 at, int current) =>
        ctx.Popup.Open(at, Px(90), DamageCommands.ExVulnTypes, current,
            k => DamageCommands.Edit(target, r => r.ExVuln = DamageCommands.ExVulnTypes[k], "ExVuln"));

    private static void PickPet(ClassicContext ctx, MonsterSimpleView.RuleTarget target, Vector2 at, int current) =>
        ctx.Popup.Open(at, Px(90), PetShown, current,
            k => DamageCommands.Edit(target, r => r.PetDamage = DamageCommands.PetDamageTypes[k], "PetDamage"));

    private void PickWeapon(ClassicContext ctx, MonsterSimpleView.RuleTarget target, Vector2 at, float width, int current)
    {
        int[] ids = _weaponIds;
        ctx.Popup.Open(at, width, _weaponNames, current, k => DamageCommands.SetRuleWeapon(target, unchecked((uint)ids[k])));
    }

    /// <summary>The off-hand picker: the modes, then the off-hand items. Default's leaves out "Default" (it has nothing to follow).</summary>
    private void PickOffhand(ClassicContext ctx, MonsterSimpleView.RuleTarget target, Vector2 at, float width, bool isDefault, int current)
    {
        int[] ids = isDefault ? _offIds[1..] : _offIds;
        string[] names = isDefault ? _offNames[1..] : _offNames;
        int shown = Array.IndexOf(ids, isDefault && current == 0 ? 1 : current);
        ctx.Popup.Open(at, width, names, shown, k => DamageCommands.Edit(target, r => r.OffhandId = ids[k], "OffhandId"));
    }

    private static void Flip(MonsterSimpleView.RuleTarget target, string field) =>
        DamageCommands.Edit(target, r => DamageCommands.FlipToggle(r, field));

    private void BuildTexts(MonsterRulesSnapshot? snap)
    {
        _textsFor = snap;
        MonstersPanel.Payload? data = snap?.Parsed;
        List<MonstersPanel.Rule> rules = data?.Rules ?? NoRules;
        _countText = data == null ? "waiting for RynthAi" : rules.Count + " rules · Default catches the rest";
        _priText = new string[rules.Count];
        _nameTips = new string[rules.Count];
        for (int i = 0; i < rules.Count; i++)
        {
            _priText[i] = rules[i].Priority.ToString(CultureInfo.InvariantCulture);
            string learned = data != null ? Learned(data, rules[i].Name) : "";
            _nameTips[i] = SafeImGui.Escape(MonsterSimpleView.ShownName(rules[i])
                + (string.IsNullOrWhiteSpace(rules[i].MatchExpression) ? "" : "\nIf: " + rules[i].MatchExpression)
                + (learned.Length > 0 ? "\nLearned: " + learned : "") + "\nClick to select (for Remove).");
        }
        string target = data?.CurrentTargetName ?? string.Empty;
        _canAdd = snap != null && MonsterRuleLogic.CanAddTarget(rules, target);
        _targetText = target.Length > 0 ? "Target: " + target : "No target";
        _addTip = target.Length == 0 ? NoTargetTip
            : SafeImGui.Escape(_canAdd ? MonsterRuleLogic.AddTargetTip(rules, target)
                : target + " already has a rule.");
    }

    // A rule belongs to one snapshot, so another rule object is all there is to watch for.
    private void BuildSelected(MonstersPanel.Rule? sel)
    {
        _noteFor = sel;
        _removeTip = sel != null && !MonsterRuleLogic.IsDefault(sel) ? SafeImGui.Escape("Remove " + sel.Name + "'s rule (asks first).") : NoRemoveTip;
    }

    /// <summary>The selected rule. One that is gone gives way to Default, unless it was only just
    /// asked for (<paramref name="pending"/>: the rules have not come back with it yet).</summary>
    private MonstersPanel.Rule? Selected(MonsterRulesSnapshot? snap, List<MonstersPanel.Rule> rules, out bool pending)
    {
        pending = false;
        if (!ReferenceEquals(snap, _selIn) || !_sel.Equals(_selFound))
        {
            _selIn = snap;
            _selFound = _sel;
            _selRule = MonsterSimpleView.Find(rules, _sel);
        }
        if (_selRule != null || rules.Count == 0) return _selRule;
        pending = !MonsterSimpleView.IsDefaultKey(_sel) && Environment.TickCount64 - _pendingSince < 3000;
        if (pending) return null;
        _sel = _selFound = MonsterSimpleView.KeyOf(rules, rules[0]);
        return _selRule = rules[0];
    }

    private void Select(MonsterSimpleView.RuleKey key)
    {
        _sel = key;
        _pendingSince = 0;
    }

    private void AddTarget(List<MonstersPanel.Rule> rules, string target)
    {
        DamageCommands.MakeOwnRule(target);   // a copy of what covers it, or its picks-only rule made to cover
        Select(MonsterSimpleView.TargetKey(rules, target));
        _pendingSince = Environment.TickCount64;
    }

    private void AskRemove(List<MonstersPanel.Rule> rules, MonstersPanel.Rule rule)
    {
        var monsters = new List<string>();
        if (UiSources.Damage.Current?.Value is { } view)
            foreach (DamageRow r in view.Rows)
                if (!r.IsDefault) monsters.Add(r.Name);
        _removal = MonsterSimpleView.Removal.Of(rules, _sel);
        if (_removal == null) return;
        _askTitle = "Remove " + MonsterSimpleView.ShownName(rule) + "'s rule?";
        _askText = MonsterSimpleView.RemoveText(rules, rule, monsters);
        _askOpen = true;
    }

    private void RemoveQuestion()
    {
        if (_removal is { Refused: true })
        {
            _removal = null;
            _askTitle = "Nothing removed";
            _askText = MonsterSimpleView.ListChanged;
            _askOpen = true;
        }
        if (_askOpen)
        {
            _askOpen = false;
            ImGuiNET.ImGui.OpenPopup(AskId);
        }
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.PopupBg, RynthTheme.Argb(0xF2080808));
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Border, Gold);
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(Px(8), Px(8)));
        ImGuiNET.ImGui.SetNextWindowSize(new Vector2(Px(320), 0));
        bool open = ImGuiNET.ImGui.BeginPopup(AskId);
        ImGuiNET.ImGui.PopStyleVar();
        ImGuiNET.ImGui.PopStyleColor(2);
        if (!open) return;
        try
        {
            ImGuiNET.ImGui.PushTextWrapPos(0);
            SafeImGui.TextColored(RynthTheme.Vec(0xFFF0C850), _askTitle);
            SafeImGui.TextColored(RynthTheme.Vec(0xFFD8D8D8), _askText);
            ImGuiNET.ImGui.PopTextWrapPos();
            float w = ImGuiNET.ImGui.GetContentRegionAvail().X, bw = Px(90);
            Vector2 p = ImGuiNET.ImGui.GetCursorScreenPos() + new Vector2(0, Px(4));
            if (_removal == null)
            {
                if (Button("##cmo_ask_ok", "Close", new Vector2(p.X + w - bw, p.Y), bw, ButtonColor.Blue))
                    ImGuiNET.ImGui.CloseCurrentPopup();
            }
            else
            {
                if (Button("##cmo_ask_no", "Cancel", new Vector2(p.X + w - 2 * bw - Px(6), p.Y), bw, ButtonColor.Blue))
                    ImGuiNET.ImGui.CloseCurrentPopup();
                if (Button("##cmo_ask_yes", "Remove", new Vector2(p.X + w - bw, p.Y), bw, ButtonColor.Red))
                {
                    DamageCommands.RemoveListed(_removal);
                    Select(MonsterSimpleView.DefaultKey);
                    ImGuiNET.ImGui.CloseCurrentPopup();
                }
            }
            ImGuiNET.ImGui.SetCursorScreenPos(new Vector2(p.X, p.Y + Px(32)));
            ImGuiNET.ImGui.Dummy(new Vector2(0, 0));
        }
        finally { ImGuiNET.ImGui.EndPopup(); }
    }

    // ── Helpers ─────────────────────────────────────────────────────────

    /// <summary>The weapon picker: what the Damage panel's offers (CombatItems: no shields, the learned
    /// weapons too), and everything listed until that has arrived. A listed item's name is known for
    /// any rule that holds it. Also finds the DEFAULT line's weapon.</summary>
    private void BuildWeapons(MonsterRulesSnapshot snap, DamageView? damage)
    {
        _itemsFor = snap;
        _choicesFor = damage;
        uint kept = damage?.Rows.Find(static r => r.IsDefault)?.AssignedWid ?? 0;
        _defaultWeapon = unchecked((int)(snap.Parsed.Rules.Count == 0 ? kept : MonsterRuleLogic.DefaultWeapon(kept, snap.DefaultRule())));
        List<MonstersPanel.ItemRef> items = snap.Parsed.Items;
        _weaponById.Clear();
        foreach (MonstersPanel.ItemRef item in items) _weaponById[item.Id] = item.Name;
        List<(uint Id, string Name)>? main = damage is { MainHandChoices.Count: > 0 } ? damage.MainHandChoices : null;
        int n = main?.Count ?? items.Count;
        _weaponNames = new string[n + 1];
        _weaponIds = new int[n + 1];
        _weaponNames[0] = "None (Default's)";
        for (int i = 0; i < n; i++)
        {
            (int id, string name) = main != null ? (unchecked((int)main[i].Id), main[i].Name) : (items[i].Id, items[i].Name);
            _weaponNames[i + 1] = name;
            _weaponIds[i + 1] = id;
            _weaponById.TryAdd(id, name);
        }
        // Off hand: the modes (Default follows the Default rule), then the off-hand items.
        List<(uint Id, string Name)> offItems = damage?.OffHandChoices ?? new List<(uint, string)>();
        _offNames = new string[DamageCommands.OffhandModeNames.Length + offItems.Count];
        _offIds = new int[_offNames.Length];
        for (int i = 0; i < DamageCommands.OffhandModeNames.Length; i++) { _offNames[i] = DamageCommands.OffhandModeNames[i]; _offIds[i] = i; }
        for (int i = 0; i < offItems.Count; i++)
        {
            int at = DamageCommands.OffhandModeNames.Length + i;
            _offNames[at] = offItems[i].Name;
            _offIds[at] = unchecked((int)offItems[i].Id);
            _weaponById.TryAdd(_offIds[at], offItems[i].Name);
        }
    }

    // A weapon id the Gear list doesn't have (sold, traded, or listed on another character).
    private string WeaponName(int id) => id == 0 ? "—" : _weaponById.TryGetValue(id, out string? n) ? n : "not on the Gear list";

    private static string Learned(MonstersPanel.Payload data, string name)
    {
        if (!data.Captured.TryGetValue(name, out MonstersPanel.CapturedInfo? c) || c.Samples == 0) return "nothing learned yet";
        string weak = c.WeakestType.Length > 0 ? " · weak to " + c.WeakestType.ToLowerInvariant() : "";
        return $"HP {c.MaxHealth:N0} · armor {c.ArmorLevel}{weak}";
    }
}
