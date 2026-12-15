// ============================================================================
//  RynthCore.Engine - ImGui/Panels/DamageFace.cs
//  ImGui face of the Damage panel (UI/Panels/MonsterDamagePanel.cs): RynthAi's
//  learned per-monster combat data and the monster rules; the dashboard's
//  Monsters button opens it. (The basic Monsters panel was retired
//  2026-10-01; its rule editing moved here and into Monster Detail.)
//  Two views, switched at the top: DamageFace.Full.cs draws the Full one's table,
//  DamageFace.Simple.cs the Simple one (the rules only). This file holds what they
//  share: the data, each row's strings, the popups and the widgets.
//
//  Data: UiSources.Damage and UiSources.MonsterRules (hub); every change goes
//  through DamageCommands on the pump thread. Rows are drawn only while on
//  screen; their display strings are built once per snapshot.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text;
using ImGuiNET;
using RynthCore.Engine.UI.Data;
using static RynthCore.Engine.UI.Data.MonsterColumns;
using static RynthCore.Engine.UI.Data.MonsterFullView;
using Rule = RynthCore.Engine.UI.Panels.MonstersPanel.Rule;

namespace RynthCore.Engine.ImGuiBackend.Panels;

internal sealed partial class DamageFace : IImGuiPanel
{
    public const string Title = "Damage";
    /// <summary>
    /// What the player sees: "Monsters", the dashboard's button for it (2026-12-04, report
    /// R-20261201-172835-d875: one name for one panel). The key stays "Damage": saved layouts, text
    /// sizes, hotkeys (panel:Damage) and /rc ui use it.
    /// </summary>
    public const string DisplayTitle = "Monsters";

    public static void Register()
    {
        ImGuiPanelHost.Register(Title,
            // 1280x600 shows the whole Full table. 1060x460 was the default before it.
            new PanelSpec(new Vector2(1280, 600), new Vector2(480, 200), EdgeToEdge: true, GripInBody: true,
                FormerDefaultSize: new Vector2(1060, 460)),
            () => new DamageFace());
        ImGuiPanelHost.SetDisplayTitle(Title, DisplayTitle);
    }

    // ── Palette (MonsterDamagePanel's, a little brighter) ───────────────
    private static readonly uint Gold = C(0xFFFFD16A), HeaderBg = C(0xFF121C26), PanelBg = C(0xF0081018),
        RowBg = C(0x40203040), PickerBg = C(0xFF0A141E), SearchBg = C(0xFF16222E), DeleteRed = C(0xFFFF8A8A),
        ResetBorder = C(0xFFFF8A8A), ClearBg = C(0xFF6E1E1E);
    private static uint Teal => RynthTheme.Accent;
    private static uint Dim => RynthTheme.MuteAlt;
    private static uint White => RynthTheme.Text;
    private static uint PickSel => RynthTheme.Selected;
    private static uint EntryBg => RynthTheme.Button;
    private static uint EntryBorder => RynthTheme.Border;
    private static uint TargetBg => RynthTheme.WithAlpha(RynthTheme.Accent, 0x50);
    private static uint C(uint argb) => RynthTheme.Argb(argb);

    // ── Snapshot + per-row display strings ───────────────────────────────
    private sealed class RowText
    {
        /// <summary>The name as shown: "Rampager (2 kinds)" for a row of several wcids.</summary>
        public string NameShown = "";
        // The tooltips below are kept as SafeImGui.Escape returns them: asking for one on every
        // frame then makes no new string, whatever '%' is in it.
        /// <summary>The monster has a rule of its own.</summary>
        public bool Custom;
        public string Kills = "", Hp = Unknown, Weapon = "", Offhand = "", Pet = "", WeakTop = "", Sec = Unknown;
        public string Prefer = "Auto";
        /// <summary>The Element cell (2026-12-08): the Damage type the monster's rules give it
        /// (MonsterRuleLogic.Element), and its tooltip.</summary>
        public string Element = Unknown, ElementTip = "Monster rules not loaded yet.";
        /// <summary>The Rule cell: which rule applies (MonsterRuleLogic.RuleCell) and its tooltip.</summary>
        public string RuleName = Unknown, RuleTip = "Monster rules not loaded yet.";
        /// <summary>A rule's condition decides which rule applies: the Rule cell marks it.</summary>
        public bool RuleIf;
        /// <summary>The debuffs the monster is given, as words, and where the rules inherit the
        /// colour of each (else null: all are <see cref="DebuffTone"/>).</summary>
        public string[] Debuffs = Array.Empty<string>();
        public Tone[]? DebuffTones;
        /// <summary>The rules that can give the monster a field, found once for the row's cells.</summary>
        public MonsterInherit.Chain? From;
        /// <summary>The Spells cell; null while the rules aren't loaded.</summary>
        public ShapeText? Spells;
        /// <summary>The rule the Weapon cell's value comes from.</summary>
        public MonsterRuleLogic.AppliedRule? WeaponRule;
        public string DebuffTip = "", OffhandTip = "", PreferTip = DefaultPreferTip;
        /// <summary>Where each value comes from, which is its colour.</summary>
        public Tone RuleTone = Tone.Inherited, PrioTone = Tone.Inherited, HpTone = Tone.Inherited, WeaponTone = Tone.Inherited,
            OffhandTone = Tone.Inherited, PetTone = Tone.Inherited, PreferTone = Tone.Inherited, DebuffTone = Tone.Inherited,
            ElementTone = Tone.Inherited;
        /// <summary>Priority shown (int.MinValue = rules not loaded), as text, and the tip.</summary>
        public int Prio = int.MinValue;
        public string PrioText = "", PrioTip = "";
        /// <summary>The rule that applies: the monster's own, else the name rule covering it, else
        /// Default (the DEFAULT row: itself). Null while the rules aren't loaded.</summary>
        public MonsterRuleLogic.AppliedRule? Applied;
        // Built when first pointed at, and kept until the rows are rebuilt, which new rules or a
        // new view do. Drops is what the row menu's "Back to" drops (naming the other monsters a
        // rule covers searches every row against every rule).
        public string? NameTip, HpTip, WeakTip, SecTip, WeaponTip, PetTip, Drops;
        /// <summary>The priority stepper's change, made the first time it shows.</summary>
        public Action<int>? SetPrio;
        /// <summary>The weapons-used drawer's lines (DamageFace.WeaponsUsed.cs) and its note ("Loading…", "+2 more…").</summary>
        public WeaponUseLine[] WeaponUses = Array.Empty<WeaponUseLine>();
        public string WeaponUseNote = "";
    }

    private DamageView? _view;
    private long _seenVersion = -1, _seenRulesVersion = -1;
    private MonsterRulesSnapshot? _rules;
    private readonly List<DamageRow> _shown = new();
    private readonly Dictionary<DamageRow, RowText> _text = new();
    // What RynthAi's rows say of the rule covering each monster, by name; empty with an older plugin.
    private readonly Dictionary<string, MonsterRuleLogic.SentRule> _sentRules = new(StringComparer.OrdinalIgnoreCase);
    private string _status = "Binding to RynthAi…";

    // The DEFAULT line's weapon, and how a monster's Auto weapon tooltip names it ("" = none):
    // worked out once per rebuild.
    private uint _defaultWeapon;
    private string _defaultWeaponNote = "";

    // Filters.
    private uint _filterWid;
    private string _filterLabel = "Weapon: All " + PhosphorIcons.CaretDown;
    private readonly byte[] _search = new byte[64];
    private string _searchText = string.Empty;

    // Sorting (click a header): column, direction. Default is by name. Nearby first puts the
    // targeted monster, then the ones on this landblock, above the rest (each in sort order).
    private int _sortCol = ColMonster;
    private bool _sortDesc;
    private static bool _nearbyFirst = true;

    // The rows stay where they are while the pointer is over the table, or a popup opened from it
    // is up: new numbers must not move a row from under the click. _holdOrder is last frame's
    // answer; _orderStale means rows were kept in place and want sorting once the hold ends.
    private bool _holdOrder, _orderStale;
    // New rules or a new view arrived since the Full table's rows were built. They are built only
    // while it shows: the Simple view reads none of them.
    private bool _fullStale;
    private bool _inTable, _pickFromTable, _tablePopupOpen;

    // Debuffs popup: whose rule, where, and the typed-in debuffs being edited.
    private string _debuffFor = "";
    private bool _debuffOpen;
    private Vector2 _debuffPos;
    private readonly byte[] _customBuf = new byte[256];
    private DebuffShown? _debuffShown;
    private bool _debuffTyping;

    /// <summary>What the debuff popup shows of one monster, built when the rules or the view
    /// change. Fields are in MonsterSimpleView.DebuffFields' order.</summary>
    private sealed class DebuffShown
    {
        public (long Rules, long View, string Name) For;
        public MonsterRuleLogic.AppliedRule? Applied;
        /// <summary>What a change in the popup changes (RowTarget).</summary>
        public MonsterSimpleView.RuleTarget Target;
        /// <summary>The debuffs the monster is given.</summary>
        public Rule? Rule;
        /// <summary>The rules inherit, and this is not the DEFAULT line.</summary>
        public bool Inherits;
        public string Says = "";
        /// <summary>The title and the way back from the monster's own rule; the tooltip is
        /// SafeImGui.Escape'd.</summary>
        public string Title = "", Back = "", BackTip = "";
        /// <summary>Each field's colour, whether a right-click lets it go, and its tooltip
        /// (SafeImGui.Escape).</summary>
        public Tone[] Tones = Array.Empty<Tone>();
        public bool[] Release = Array.Empty<bool>();
        public string[] Tips = Array.Empty<string>();
    }

    private const string ExVulnTip = "A vulnerability of another element, on top of Vuln (which follows the attack's element).";

    private DebuffShown DebuffsOf(string name)
    {
        var now = (_seenRulesVersion, _seenVersion, name);
        if (_debuffShown != null && _debuffShown.For == now) return _debuffShown;
        var shown = new DebuffShown { For = now, Applied = Applying(name), Title = "Debuffs · " + name };
        _debuffShown = shown;
        if (shown.Applied is not { } applied) return shown;
        List<Rule> rules = _rules!.Parsed.Rules;
        bool isDefault = name.Equals("Default", StringComparison.OrdinalIgnoreCase);
        bool own = applied.Origin == MonsterRuleLogic.RuleOrigin.Own;
        shown.Target = RowTarget(name);
        shown.Rule = isDefault ? applied.Rule : MonsterInherit.Effective(rules, name, applied.Rule);
        shown.Inherits = !isDefault && MonsterInherit.Inherits(rules);
        MonsterSimpleView.DebuffPopupText texts = MonsterSimpleView.DebuffPopup(rules, name, own);
        shown.Title = texts.Title;
        shown.Back = texts.Back;
        shown.BackTip = SafeImGui.Escape(texts.BackTip);
        bool named = applied.Origin == MonsterRuleLogic.RuleOrigin.NameRule;
        shown.Says = isDefault ? "Every monster set to Default uses these."
            : shown.Inherits
                ? own ? "Gold: set on this monster's own rule. The rest is inherited; right-click a gold one to inherit it again."
                    : "Inherited" + (named ? " from rule \"" + applied.Rule.Name + "\" and Default" : " from Default")
                        + ": a change here sets it on this monster's own rule."
            : own ? "This monster's own debuffs."
            : named ? "From rule \"" + applied.Rule.Name + "\": a change here gives this monster its own rule, a copy of that one."
            : "Following Default: a change here gives it its own.";
        int count = MonsterSimpleView.DebuffFields.Length;
        shown.Tones = new Tone[count];
        shown.Release = new bool[count];
        shown.Tips = new string[count];
        MonsterInherit.Origin[]? origins = shown.Inherits ? DebuffOrigins(MonsterInherit.For(rules, name), applied) : null;
        for (int i = 0; i < count; i++)
        {
            string tip = DebuffTipOf(i);
            if (origins != null)
            {
                MonsterInherit.Origin o = origins[i];
                shown.Tones[i] = ToneOf(o);
                shown.Release[i] = o.Set;
                tip += o.Set ? "\nSet here. Right-click: use " + o.From.Name + "'s value." : "\nInherited from " + o.From.Name + ".";
            }
            shown.Tips[i] = SafeImGui.Escape(tip);
        }
        if (!_debuffTyping) WriteUtf8(_customBuf, shown.Rule.CustomDebuffs ?? "");
        return shown;
    }

    private static string DebuffTipOf(int field)
    {
        int ticked = DamageCommands.DebuffDefs.Length, voids = DamageCommands.VoidDebuffDefs.Length;
        return field < ticked ? DamageCommands.DebuffDefs[field].Tip
            : field < ticked + voids ? DamageCommands.VoidDebuffDefs[field - ticked].Tip
            : field == ticked + voids ? ExVulnTip
            : "Debuffs of your own.";
    }

    /// <summary>After the item of debuff field <paramref name="i"/>: its tooltip, and a right-click
    /// that lets a field set here be inherited again.</summary>
    private static void DebuffItem(DebuffShown shown, int i)
    {
        SafeImGui.SetItemTooltipEscaped(shown.Tips[i]);
        if (shown.Release[i] && ImGuiNET.ImGui.IsItemClicked(ImGuiMouseButton.Right))
            DamageCommands.Inherit(shown.Target, MonsterSimpleView.DebuffFields[i]);
    }

    /// <summary>The popup's check boxes, in MonsterSimpleView.DebuffFields' order: the ticked
    /// debuffs, then the Void ones.</summary>
    private static readonly string[] DebuffBoxIds = BuildDebuffBoxIds();

    private static string[] BuildDebuffBoxIds()
    {
        var ids = new List<string>();
        foreach (var (field, label, _) in DamageCommands.DebuffDefs) ids.Add(label + "##db_" + field);
        foreach (var (field, label, _) in DamageCommands.VoidDebuffDefs) ids.Add(label + "##db_" + field);
        return ids.ToArray();
    }

    private static void DebuffBox(DebuffShown shown, int i, string field)
    {
        bool on = shown.Rule!.GetToggle(field);
        if (shown.Inherits) ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, ToneColour(shown.Tones[i]));
        if (ImGuiNET.ImGui.Checkbox(DebuffBoxIds[i], ref on)) SetDebuff(shown.Target, field, on);
        if (shown.Inherits) ImGuiNET.ImGui.PopStyleColor();
        DebuffItem(shown, i);
    }

    // In methods of their own: a lambda in a drawing method would cost an allocation every frame.
    private static void SetDebuff(MonsterSimpleView.RuleTarget target, string field, bool on) =>
        DamageCommands.Edit(target, rule => rule.SetToggle(field, on));

    private static void SetDebuffExVuln(MonsterSimpleView.RuleTarget target, string pick) =>
        DamageCommands.Edit(target, rule => rule.ExVuln = pick, "ExVuln");

    private static void SetDebuffCustom(MonsterSimpleView.RuleTarget target, string typed) =>
        DamageCommands.Edit(target, rule => rule.CustomDebuffs = typed);

    // Remove-monster confirmation.
    private uint _removeWcid;
    private string _removeName = "";
    private bool _removeOpen;

    // A reset asked about first (the D button, or the debuff popup's "Back to"): which monster and
    // what it will drop. _dropPick: the weapon picked for it goes too (the D button).
    private uint _dropWcid;
    private string _dropName = "", _dropText = "";
    private bool _dropOpen, _dropPick;

    // Priority boxes, per row key ("default" for the DEFAULT line).
    private sealed class PrioEdit
    {
        public readonly byte[] Buffer = new byte[8];
        public int Shown = int.MinValue;
        public bool Active;
        /// <summary>The box's tooltip and the text it was made from, kept so that holding the
        /// pointer on it allocates nothing.</summary>
        public string? TipFrom;
        public string Tip = "";
    }
    private readonly Dictionary<string, PrioEdit> _prio = new();

    // The one picker popup (weapon filter, per-row weapon/offhand/pet, extra vuln).
    private readonly List<(uint Id, string Name)> _pickItems = new();
    private uint _pickSel;
    private Action<uint>? _pickAction;
    private Vector2 _pickPos;
    private bool _pickOpen, _resetOpen;

    // Ellipsized text cache (per text, width and font: one text is shown in places of different
    // widths and weights).
    private readonly Dictionary<(string Text, int Width, nint Font), string> _fit = new();

    public void OnShown()
    {
        UiSources.Damage.Subscribe();
        UiSources.MonsterRules.Subscribe();
        UiSources.Settings.Subscribe();   // the ranges the Spells column speaks of
        UiSources.Damage.SetWeaponUseRows(_weaponUseOpen);   // the rows still open from before
        UiSources.Damage.RequestRefresh();
        UiSources.MonsterRules.RequestRefresh();
        UiSources.Settings.RequestRefresh();
    }

    public void OnHidden()
    {
        _holdOrder = false;
        UiSources.Damage.Unsubscribe();
        UiSources.MonsterRules.Unsubscribe();
        UiSources.Settings.Unsubscribe();
        UiSources.Damage.SetWeaponUseRows(Array.Empty<string>());   // nothing to send while closed
    }

    // =====================================================================
    //  Frame
    // =====================================================================

    public void Draw()
    {
        TakeSnapshots();

        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        Vector2 origin = ImGuiNET.ImGui.GetCursorScreenPos();
        Vector2 size = ImGuiNET.ImGui.GetContentRegionAvail();
        dl.AddRectFilled(origin, origin + size, PanelBg, 4);

        ImGuiNET.ImGui.PushFont(ImGuiFonts.Get(UiFont.Ui11));
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(6, 4));

        bool overTable = false;
        if (_simple) SimpleView(origin, size);
        else overTable = FullView(origin, size);

        _tablePopupOpen = false;
        Popups();
        _holdOrder = !_simple && (overTable || _tablePopupOpen);
        ImGuiNET.ImGui.PopStyleVar();
        ImGuiNET.ImGui.PopFont();
    }

    /// <summary>The top bar, the table and its colour key; true = the pointer is over the table.</summary>
    private bool FullView(Vector2 origin, Vector2 size)
    {
        ImGuiNET.ImGui.PushFont(ImGuiFonts.Get(UiFont.Ui14));
        float tableY = origin.Y + TopBar(origin, size.X);
        float footY = origin.Y + size.Y - FootH;
        bool over = TableArea(new Vector2(origin.X, tableY), new Vector2(size.X, MathF.Max(0, footY - tableY)));
        FullFooter(origin.X, footY, origin.X + size.X);
        ImGuiNET.ImGui.PopFont();
        return over;
    }

    private void TakeSnapshots()
    {
        bool dirty = false;
        var rules = UiSources.MonsterRules.Current;
        if (rules != null && rules.Version != _seenRulesVersion)
        {
            _seenRulesVersion = rules.Version;
            _rules = rules.Value;
            dirty = true;   // the Offhand cells show the monsters' own rules
        }
        var snap = UiSources.Damage.Current;
        if (snap != null && snap.Version != _seenVersion)
        {
            _seenVersion = snap.Version;
            _view = snap.Value;
            dirty = true;
        }
        _fullStale |= dirty;
        if (_simple || _hosted) return;   // built when the player switches to Full; Monster Detail's editor has no table
        if (_fullStale) Rebuild(keepOrder: _holdOrder);
        else if (_orderStale && !_holdOrder) SortShown();
    }

    /// <summary>The Full view's filtered row list, status line and every row's display strings. Once per snapshot/filter change.
    /// <paramref name="keepOrder"/>: rows already shown keep their places (HeldOrder); a change the
    /// player asks for (filter, search) sorts at once.</summary>
    private void Rebuild(bool keepOrder = false)
    {
        _fullStale = false;
        DamageRow[] before = keepOrder ? _shown.ToArray() : Array.Empty<DamageRow>();
        _shown.Clear();
        _text.Clear();
        _sentRules.Clear();
        _fit.Clear();
        if (_view == null) { _status = "Binding to RynthAi…"; return; }
        if (!_view.Bound) { _status = "Waiting for RynthAi plugin…"; return; }

        foreach (DamageRow r in _view.Rows)
            if (r.Rule != null) _sentRules[r.Name] = r.Rule;   // by name: every row of a name says the same
        _defaultWeapon = DefaultWeaponId(null);
        _defaultWeaponNote = _defaultWeapon == 0 ? ""
            : "DEFAULT's weapon (" + WeaponLabel(_defaultWeapon, null) + ") is used here when it can be.";
        if (_filterWid != 0 && !_view.LearnedWeapons.Exists(w => w.Id == _filterWid)) SetFilter(0, "All weapons");
        foreach (DamageRow r in _view.Rows)
        {
            if (!r.IsDefault)
            {
                if (_filterWid != 0 && r.Wid != _filterWid) continue;
                if (_searchText.Length > 0
                    && r.Name.IndexOf(_searchText, StringComparison.OrdinalIgnoreCase) < 0
                    && !r.Wcid.ToString(CultureInfo.InvariantCulture).Contains(_searchText, StringComparison.Ordinal)
                    && !Array.Exists(r.Wcids, w => w.ToString(CultureInfo.InvariantCulture).Contains(_searchText, StringComparison.Ordinal)))
                    continue;
            }
            _shown.Add(r);
            _text[r] = BuildText(r);
        }
        SortShown();
        if (before.Length > 0)
        {
            HeldOrder.Keep(_shown, before, r => r.Key, r => r.Name);
            _orderStale = true;
        }
        _status = "";
        BuildBarText();
    }

    private void SortShown()
    {
        _orderStale = false;
        int col = _sortCol;
        Comparison<DamageRow> cmp = col switch
        {
            ColRule => (a, b) => string.Compare(_text[a].RuleName, _text[b].RuleName, StringComparison.OrdinalIgnoreCase),
            ColPrio => (a, b) => _text[a].Prio.CompareTo(_text[b].Prio),
            ColHp => (a, b) => a.Hp.CompareTo(b.Hp),
            ColWeak => (a, b) => string.Compare(_text[a].WeakTop, _text[b].WeakTop, StringComparison.OrdinalIgnoreCase),
            ColWeapon => (a, b) => string.Compare(_text[a].Weapon, _text[b].Weapon, StringComparison.OrdinalIgnoreCase),
            ColElement => (a, b) => string.Compare(_text[a].Element, _text[b].Element, StringComparison.OrdinalIgnoreCase),
            ColOffhand => (a, b) => string.Compare(_text[a].Offhand, _text[b].Offhand, StringComparison.OrdinalIgnoreCase),
            ColPet => (a, b) => string.Compare(_text[a].Pet, _text[b].Pet, StringComparison.OrdinalIgnoreCase),
            ColPrefer => (a, b) => string.Compare(_text[a].Prefer, _text[b].Prefer, StringComparison.OrdinalIgnoreCase),
            ColSpells => (a, b) => string.Compare(_text[a].Spells?.Sort, _text[b].Spells?.Sort, StringComparison.OrdinalIgnoreCase),
            ColKills => (a, b) => a.Kills.CompareTo(b.Kills),
            ColSec => (a, b) => (a.SecKill > 0 ? a.SecKill : double.MaxValue).CompareTo(b.SecKill > 0 ? b.SecKill : double.MaxValue),
            _ => (a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase),
        };
        bool desc = _sortDesc, nearbyFirst = _nearbyFirst;
        static int Rank(DamageRow r) => r.Targeted ? 0 : r.Nearby ? 1 : 2;
        _shown.Sort((a, b) =>
        {
            if (a.IsDefault != b.IsDefault) return a.IsDefault ? -1 : 1;   // Default stays on top
            if (nearbyFirst && Rank(a) != Rank(b)) return Rank(a).CompareTo(Rank(b));
            int c = cmp(a, b);
            if (desc) c = -c;
            return c != 0 ? c : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
        });
    }

    private RowText BuildText(DamageRow r)
    {
        var inv = CultureInfo.InvariantCulture;
        // The rule the row's cells read, looked up once.
        var t = new RowText { Applied = Applying(r.IsDefault ? "Default" : r.Name) };
        if (r.IsDefault)
        {
            BuildDefaultText(t);
            return t;
        }
        t.Custom = _rules?.HasCustomRule(r.Name) ?? false;
        // Monsters of one name with several weenies are one row.
        t.NameShown = r.Wcids.Length > 1 ? r.Name + " (" + r.Wcids.Length.ToString(inv) + " kinds)" : r.Name;
        BuildPrio(r.Name, t);
        BuildRule(t);
        t.Hp = HpText(r.Hp, r.HpManual, r.HpEst);
        t.HpTone = r.HpManual ? Tone.Own : r.Hp <= 0 || r.HpEst ? Tone.Inherited : Tone.Plain;
        int comma = r.Weak.IndexOf(',');
        string firstWeak = comma > 0 ? r.Weak.Substring(0, comma) : r.Weak;   // "Bludgeon 1.0"
        int sp = firstWeak.IndexOf(' ');
        t.WeakTop = sp > 0 ? firstWeak.Substring(0, sp) : firstWeak;
        BuildWeapon(r, t);
        BuildElement(r.Name, t, isDefault: false);
        BuildOffhand(r, t);
        BuildPet(r, t);
        BuildPrefer(r.Name, t, isDefault: false);
        t.Kills = r.Kills.ToString("N0", inv);
        t.Sec = r.SecKill > 0 ? r.SecKill.ToString("0.0", inv) : Unknown;
        BuildDebuffs(r.Name, t, isDefault: false);
        BuildShapes(r.Name, t, isDefault: false);
        if (_view != null) BuildWeaponUse(r, _view, t);
        return t;
    }

    /// <summary>Which rule applies to <paramref name="name"/> ("Default": the DEFAULT line), as
    /// RynthAi's row says when it does (MonsterRuleLogic.Applying); null while the rules aren't
    /// loaded.</summary>
    private MonsterRuleLogic.AppliedRule? Applying(string name) =>
        _rules == null || _rules.Parsed.Rules.Count == 0 ? null
            : MonsterRuleLogic.Applying(_rules.Parsed.Rules, name, _sentRules.GetValueOrDefault(name));

    /// <summary>What a change to the monster <paramref name="name"/>'s row changes
    /// (RuleTarget.OfRow); asked by the click that changes.</summary>
    private MonsterSimpleView.RuleTarget RowTarget(string name) =>
        MonsterSimpleView.RuleTarget.OfRow(_rules!.Parsed.Rules, name, Applying(name));

    /// <summary>Where <paramref name="field"/> of the monster <paramref name="name"/> comes from
    /// (MonsterRuleLogic.Giving).</summary>
    private MonsterRuleLogic.AppliedRule Giving(string name, MonsterRuleLogic.AppliedRule applied, string field) =>
        MonsterRuleLogic.Giving(_rules!.Parsed.Rules, name, applied, field);

    /// <summary>Where the rules inherit, each debuff field's origin for the monster
    /// <paramref name="from"/> was made for, in MonsterSimpleView.DebuffFields' order.</summary>
    private static MonsterInherit.Origin[] DebuffOrigins(MonsterInherit.Chain from, MonsterRuleLogic.AppliedRule a)
    {
        var origins = new MonsterInherit.Origin[MonsterSimpleView.DebuffFields.Length];
        for (int i = 0; i < origins.Length; i++)
            origins[i] = from.Of(a.Rule, a.Origin == MonsterRuleLogic.RuleOrigin.Own, MonsterSimpleView.DebuffFields[i]);
        return origins;
    }

    /// <summary>The debuffs the monster is given, and where they come from.</summary>
    private void BuildDebuffs(string name, RowText t, bool isDefault)
    {
        if (t.Applied is not { } a) return;
        List<Rule> rules = _rules!.Parsed.Rules;
        bool inherits = !isDefault && MonsterInherit.Inherits(rules);
        MonsterInherit.Chain? from = inherits ? t.From ??= MonsterInherit.For(rules, name) : null;
        Rule given = from == null ? a.Rule : from.Effective(a.Rule);
        var words = MonsterSimpleView.Debuffs(given);
        t.Debuffs = words.ConvertAll(static w => w.Word).ToArray();
        t.DebuffTone = isDefault ? Tone.Plain : ToneOf(a.Origin);
        if (from != null)
        {
            MonsterInherit.Origin[] origins = DebuffOrigins(from, a);
            t.DebuffTone = Said(origins).Tone;
            t.DebuffTones = words.ConvertAll(w => ToneOf(origins[Array.IndexOf(MonsterSimpleView.DebuffFields, w.Field)])).ToArray();
        }
        string list = DebuffList(given);
        t.DebuffTip = SafeImGui.Escape((list.Length > 0 ? list : "No debuffs.")
            + (isDefault ? "" : inherits ? "\nGold: set on this monster's rule. Teal: from a name rule. Dim: from Default."
                : "\n" + MonsterRuleLogic.OriginText(a))
            + "\nClick to change them.");
    }

    /// <summary>The Offhand cell: the item picked for this monster, else what the applying rule or
    /// Default gives.</summary>
    private void BuildOffhand(DamageRow r, RowText t)
    {
        int value = 0;
        Tone tone = Tone.Inherited;
        string from = "";
        if (t.Applied is { } applied)
        {
            var (v, source) = MonsterRuleLogic.Offhand(Giving(r.Name, applied, "OffhandId"), _rules!.DefaultRule());
            value = v;
            tone = ToneOf(source.Origin);
            from = MonsterRuleLogic.OriginText(source);
        }
        if (r.AssignedOff != 0 && value != MonsterRuleLogic.OffhandNone)
        {
            t.Offhand = r.AssignedOffName.Length > 0 ? r.AssignedOffName : "Offhand " + r.AssignedOff;
            tone = Tone.Own;
            from = "Picked for this monster.";
        }
        else
        {
            t.Offhand = value == 0 ? "Auto"
                : value is >= 1 and <= MonsterRuleLogic.OffhandNone ? DamageCommands.OffhandModeNames[value]
                : WeaponName(unchecked((uint)value));
            if (r.AssignedOff != 0) from += "\nThe item picked for this monster is not used while the off hand is None.";
        }
        t.OffhandTone = tone;
        t.OffhandTip = SafeImGui.Escape((from.Length > 0 ? from + "\n" : "")
            + "Off hand against this monster. Auto = the DEFAULT line's.\n"
            + "Shield; Dual wield (needs the skill); None = leave the off hand alone; or a listed item.");
    }

    private const string DefaultPreferTip =
        "Default preferred damage: the kind of damage used against every monster without its own.\n"
        + "Auto = the kind of the first weapon in the Items list. Same as the Prefer chip above.";

    /// <summary>The Rule cell: the rule the row's other cells read.</summary>
    private static void BuildRule(RowText t)
    {
        if (t.Applied is not { } applied) return;
        t.RuleName = MonsterRuleLogic.RuleCell(applied);
        t.RuleTip = SafeImGui.Escape(MonsterRuleLogic.OriginText(applied));
        t.RuleTone = ToneOf(applied.Origin);
        t.RuleIf = applied.Conditional;
    }

    private const string WeaponHelp = "Click to pick a weapon for this monster. Auto = its rule's weapon, else DEFAULT's, else one for "
        + "its rule's Damage type or what it's weakest to, else the learned best.";

    /// <summary>The Weapon cell: the weapon picked for the monster, else its own or covering rule's,
    /// else "Auto" with the learned best.</summary>
    private void BuildWeapon(DamageRow r, RowText t)
    {
        t.WeaponRule = t.Applied is { } applied ? Giving(r.Name, applied, "WeaponId") : null;
        MonsterRuleLogic.WeaponShown shown = MonsterRuleLogic.Weapon(r.AssignedWid, t.WeaponRule);
        t.WeaponTone = ToneOf(shown.From);
        t.Weapon = shown.From switch
        {
            MonsterRuleLogic.WeaponFrom.Pick => r.AssignedWeapon.Length > 0 ? r.AssignedWeapon : "Weapon " + shown.Id,
            MonsterRuleLogic.WeaponFrom.Auto => AutoWeapon(r.BestWid != 0 ? r.BestWeapon : ""),
            _ => WeaponLabel(shown.Id, null),
        };
    }

    /// <summary>The Weapon cell's tooltip: where what it shows comes from.</summary>
    private string WeaponTipFor(DamageRow r, RowText t)
    {
        string from = MonsterRuleLogic.Weapon(r.AssignedWid, t.WeaponRule).From switch
        {
            MonsterRuleLogic.WeaponFrom.Pick => "Picked for this monster.",
            MonsterRuleLogic.WeaponFrom.OwnRule => "The weapon of this monster's own rule.",
            MonsterRuleLogic.WeaponFrom.NameRule => "The weapon of rule \"" + t.WeaponRule!.Value.Rule.Name + "\".",
            _ => _defaultWeaponNote,
        };
        if (t.Applied is { Instead.Length: > 0 } a) from += (from.Length > 0 ? "\n" : "") + a.Instead;
        if (t.Applied is { Origin: MonsterRuleLogic.RuleOrigin.NameRule } covered)
            from += (from.Length > 0 ? "\n" : "") + "Rule \"" + covered.Rule.Name
                + "\" covers it: a click picks for this monster only, or the rule's weapon (every monster it covers).";
        return (from.Length > 0 ? from + "\n" : "") + WeaponHelp;
    }

    /// <summary>The Element cell: the Damage type of the rule that gives it, coloured by where that
    /// rule is (the monster's own, a name rule, Default); the DEFAULT line's own (plain) there.</summary>
    private void BuildElement(string name, RowText t, bool isDefault)
    {
        if (t.Applied is not { } applied) return;
        MonsterRuleLogic.AppliedRule given = isDefault ? applied : Giving(name, applied, "DamageType");
        t.Element = MonsterRuleLogic.Element(given);
        t.ElementTone = isDefault ? Tone.Plain : ToneOf(given.Origin);
        t.ElementTip = SafeImGui.Escape(MonsterFullView.ElementTip(given, isDefault, applied.Origin == MonsterRuleLogic.RuleOrigin.Own));
    }

    /// <summary>The DEFAULT line's weapon (MonsterRuleLogic.DefaultWeapon); <paramref name="row"/> is
    /// its row when the caller has it.</summary>
    private uint DefaultWeaponId(DamageRow? row)
    {
        row ??= _view?.Rows.Find(static r => r.IsDefault);
        uint kept = row?.AssignedWid ?? 0;
        return _rules == null || _rules.Parsed.Rules.Count == 0 ? kept : MonsterRuleLogic.DefaultWeapon(kept, _rules.DefaultRule());
    }

    /// <summary>A weapon's name from the carried list or the rules' item list; <paramref name="row"/>
    /// supplies the name RynthAi sent with a row's own weapon.</summary>
    private string WeaponLabel(uint id, DamageRow? row)
    {
        if (row != null && row.AssignedWid == id && row.AssignedWeapon.Length > 0) return row.AssignedWeapon;
        if (_view != null)
            foreach (var c in _view.WeaponChoices)
                if (c.Id == id) return c.Name;
        if (_rules != null)
            foreach (var item in _rules.Parsed.Items)
                if (unchecked((uint)item.Id) == id) return item.Name;
        return "unlisted weapon";
    }

    private static void PickDefaultWeapon(uint id) =>
        DamageCommands.SetRuleWeapon(MonsterSimpleView.RuleTarget.Listed(MonsterSimpleView.DefaultKey), id);

    private const string PetHelp = "Summon for this monster. Auto = an essence of the element it takes most damage from (Weak to), "
        + "or the Summons settings' Pet element when set; or pick an element or a specific essence.";

    /// <summary>The Pet cell: the monster's own pick, else the element its rules give.</summary>
    private void BuildPet(DamageRow r, RowText t)
    {
        if (r.Pet.Length > 0)
        {
            t.Pet = r.PetLabel;
            t.PetTone = Tone.Own;
            return;
        }
        t.Pet = "Auto";
        if (t.Applied is not { } applied) return;
        MonsterRuleLogic.PetShown pet = RulePet(r.Name, applied);
        if (pet.Element.Length == 0) return;
        t.Pet = pet.Element;
        t.PetTone = ToneOf(pet.From.Origin);
    }

    private MonsterRuleLogic.PetShown RulePet(string name, MonsterRuleLogic.AppliedRule applied) =>
        MonsterRuleLogic.Pet(Giving(name, applied, "PetDamage"), Giving(name, applied, "DamageType"), _rules!.DefaultRule());

    /// <summary>The Pet cell's tooltip: where what it shows comes from.</summary>
    private string PetTipFor(DamageRow r, RowText t)
    {
        if (r.Pet.Length > 0) return "Picked for this monster.\n" + PetHelp;
        if (t.Applied is not { } applied) return PetHelp;
        return MonsterRuleLogic.PetOriginText(RulePet(r.Name, applied)) + "\n" + PetHelp;
    }

    /// <summary>The Prefer cell: what the applying rule gives, else the DEFAULT line's.</summary>
    private void BuildPrefer(string name, RowText t, bool isDefault)
    {
        const string Help = "The kind of damage to fight this monster with (Melee, Missile, War Magic, Void Magic).\n"
            + "Auto = the DEFAULT line's. A weapon picked in the Weapon column still wins.";
        t.Prefer = "Auto";
        t.PreferTone = isDefault ? Tone.Plain : Tone.Inherited;
        t.PreferTip = isDefault ? DefaultPreferTip : Help;
        if (t.Applied is not { } applied) return;
        var (value, from) = MonsterRuleLogic.Preferred(Giving(name, applied, "PreferredDamage"), _rules!.DefaultRule());
        t.Prefer = value;
        if (isDefault) return;
        if (MonsterRuleLogic.IsPreferSet(value)) t.PreferTone = ToneOf(from.Origin);
        t.PreferTip = SafeImGui.Escape(MonsterRuleLogic.OriginText(from) + "\n" + Help);
    }

    private void SetFilter(uint wid, string name)
    {
        _filterWid = wid;
        _filterLabel = "Weapon: " + Trunc(name, 22) + " " + PhosphorIcons.CaretDown;
    }

    /// <summary>An edit box, <paramref name="height"/> high, with a grey hint while empty; true when
    /// Enter was pressed in it (with <paramref name="flags"/> None: when its text changed).</summary>
    private static bool HintInput(string id, byte[] buffer, float x, float y, float width, string hint,
        ImGuiInputTextFlags flags = ImGuiInputTextFlags.EnterReturnsTrue, float height = 22, uint colour = 0)
    {
        ImGuiNET.ImGui.SetCursorScreenPos(new Vector2(x, y));
        ImGuiNET.ImGui.SetNextItemWidth(width);
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.FrameBg, FieldFill);
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Border, FieldLine);
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, colour == 0 ? FullText : colour);
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 1f);
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 4f);
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(8, (height - ImGuiNET.ImGui.GetFontSize()) * 0.5f));
        bool enter = ImGuiNET.ImGui.InputText(id, buffer, (uint)buffer.Length, flags);
        bool active = ImGuiNET.ImGui.IsItemActive();
        ImGuiNET.ImGui.PopStyleVar(3);
        ImGuiNET.ImGui.PopStyleColor(3);
        if (buffer[0] == 0 && !active)
            ImGuiNET.ImGui.GetWindowDrawList().AddText(new Vector2(x + 8, y + (height - ImGuiNET.ImGui.GetFontSize()) * 0.5f), InheritedText, hint);
        return enter;
    }

    // A monster's Offhand picker: Auto, the modes, then the listed items. Modes go in the monster's
    // own rule (made if needed) and drop the item picked here; Auto drops both, so the DEFAULT line
    // applies; an item is kept per monster (wcid), and lifts a None in its rule (None ignores items).
    // "Its rule" is the one that gives it: clearing or lifting a name rule's off hand gives the
    // monster its own rule (MonsterRuleLogic.EnsureOwnRule).
    private static readonly (uint Id, string Name)[] RowOffhandModes =
        { (0, "Auto"), (2, "Shield"), (3, "Dual wield"), (4, "None") };

    private void OpenOffhandPicker(DamageRow r, Vector2 at)
    {
        // The monster's own rule or the name rule covering it; the DEFAULT line is "Auto" here.
        MonsterRuleLogic.AppliedRule? given = Applying(r.Name) is { } applied ? Giving(r.Name, applied, "OffhandId") : null;
        int ruleOff = given is { Origin: not MonsterRuleLogic.RuleOrigin.Default } g ? g.Rule.OffhandId : 0;
        uint sel = r.AssignedOff != 0 ? r.AssignedOff : ruleOff is 0 or 1 ? 0u : unchecked((uint)ruleOff);
        _pickItems.Clear();
        _pickItems.AddRange(RowOffhandModes);
        _pickItems.AddRange(_view!.OffHandChoices);
        uint wcid = r.Wcid, item = r.AssignedOff;
        MonsterSimpleView.RuleTarget target = RowTarget(r.Name);
        OpenPicker(at, sel, id =>
        {
            if (id is >= 2 and <= 4)
            {
                DamageCommands.Edit(target, rule => rule.OffhandId = (int)id, "OffhandId");
                if (item != 0) DamageCommands.SetOffhand(wcid, 0);
            }
            else if (id == 0)
            {
                if (item != 0) DamageCommands.SetOffhand(wcid, 0);
                if (ruleOff != 0) DamageCommands.Edit(target, rule => rule.OffhandId = 0, "OffhandId");
            }
            else
            {
                DamageCommands.SetOffhand(wcid, id);
                if (ruleOff == MonsterRuleLogic.OffhandNone) DamageCommands.Edit(target, rule => rule.OffhandId = 0);
            }
        });
    }

    private string WeaponName(uint id)
    {
        if (_view != null)
            foreach (var c in _view.WeaponChoices)
                if (c.Id == id) return c.Name;
        return "Offhand " + id;
    }

    /// <summary>The row menu's "Give its own rule" tooltip.</summary>
    private string FollowingTip(string name)
    {
        string follows = "Default", instead = "";
        if (Applying(name) is { } a) { follows = MonsterRuleLogic.BackTo(a); instead = a.Instead.Length > 0 ? "\n" + a.Instead : ""; }
        string made = _rules != null && MonsterInherit.Inherits(_rules.Parsed.Rules)
            ? "\nClick to give this monster its own rule: it follows " + follows + " until something is changed on it."
            : "\nClick to give this monster its own rule, a copy of that one.";
        return "Follows " + follows + " (nothing of its own: spells, weapon)." + instead + made;
    }

    /// <summary>What the row menu's "Back to" drops (MonsterRuleLogic.ResetText), built once for the
    /// row's text <paramref name="t"/>.</summary>
    private string ResetText(DamageRow r, RowText t) => t.Drops ??= BuildResetText(r);

    private string BuildResetText(DamageRow r)
    {
        var monsters = new List<string>();
        if (_view != null)
            foreach (DamageRow other in _view.Rows)
                if (!other.IsDefault) monsters.Add(other.Name);
        return _rules == null ? "Monster rules not loaded yet." : MonsterRuleLogic.ResetText(_rules.Parsed.Rules, r.Name, DamageCommands.PickedWeapon(r), monsters);
    }

    private static string DebuffList(Rule v)
    {
        var parts = new List<string>();
        foreach (var (field, label, _) in DamageCommands.DebuffDefs) if (v.GetToggle(field)) parts.Add(label);
        foreach (var (field, _, tip) in DamageCommands.VoidDebuffDefs) if (v.GetToggle(field)) parts.Add(tip[..tip.IndexOf(':')]);
        if (!string.IsNullOrEmpty(v.ExVuln) && !v.ExVuln.Equals("None", StringComparison.OrdinalIgnoreCase)) parts.Add("Extra Vuln: " + v.ExVuln);
        if (!string.IsNullOrWhiteSpace(v.CustomDebuffs)) parts.Add("Yours: " + v.CustomDebuffs);
        return string.Join("\n", parts);
    }

    private void DebuffPopup()
    {
        if (_debuffOpen)
        {
            _debuffOpen = false;
            Vector2 display = ImGuiNET.ImGui.GetIO().DisplaySize;
            ImGuiNET.ImGui.SetNextWindowPos(new Vector2(Math.Clamp(_debuffPos.X, 0, Math.Max(0, display.X - 300)), _debuffPos.Y));
            ImGuiNET.ImGui.OpenPopup("##dmg_debuffs");
        }
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.PopupBg, PickerBg);
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Border, Teal);
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.PopupRounding, 5f);
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(10, 8));
        ImGuiNET.ImGui.SetNextWindowSize(new Vector2(300, 0));
        bool open = ImGuiNET.ImGui.BeginPopup("##dmg_debuffs");
        ImGuiNET.ImGui.PopStyleVar(2);
        ImGuiNET.ImGui.PopStyleColor(2);
        if (!open) return;
        _tablePopupOpen = true;

        string name = _debuffFor;
        DebuffShown given = DebuffsOf(name);
        Rule? view = given.Rule;
        bool custom = given.Applied?.Origin == MonsterRuleLogic.RuleOrigin.Own;
        bool isDefault = name.Equals("Default", StringComparison.OrdinalIgnoreCase);
        ImGuiNET.ImGui.PushFont(ImGuiFonts.Get(UiFont.UiBold11));
        SafeImGui.TextColored(RynthTheme.VecOf(RynthTheme.Accent), given.Title);
        ImGuiNET.ImGui.PopFont();
        if (given.Applied is not { } shown || view == null)
        {
            ImGuiNET.ImGui.TextColored(RynthTheme.VecOf(RynthTheme.MuteAlt), "Monster rules not loaded yet.");
            ImGuiNET.ImGui.EndPopup();
            return;
        }
        ImGuiNET.ImGui.PushTextWrapPos(0);
        SafeImGui.TextColored((custom || isDefault ? RynthTheme.Vec(0xFFFFD16A) : RynthTheme.VecOf(RynthTheme.MuteAlt)), given.Says);
        if (shown.Instead.Length > 0) SafeImGui.TextColored(RynthTheme.VecOf(RynthTheme.MuteAlt), shown.Instead);
        ImGuiNET.ImGui.PopTextWrapPos();

        for (int i = 0; i < DamageCommands.DebuffDefs.Length; i++)
            DebuffBox(given, i, DamageCommands.DebuffDefs[i].Field);

        // The Void debuffs, two to a row.
        ImGuiNET.ImGui.TextColored(RynthTheme.VecOf(RynthTheme.MuteAlt), "Void Magic");
        for (int i = 0; i < DamageCommands.VoidDebuffDefs.Length; i++)
        {
            if (i % 2 == 1) ImGuiNET.ImGui.SameLine(140);
            DebuffBox(given, DamageCommands.DebuffDefs.Length + i, DamageCommands.VoidDebuffDefs[i].Field);
        }

        int exAt = DamageCommands.DebuffDefs.Length + DamageCommands.VoidDebuffDefs.Length;
        ImGuiNET.ImGui.TextColored(given.Inherits ? RynthTheme.VecOf(ToneColour(given.Tones[exAt]))
            : RynthTheme.VecOf(RynthTheme.MuteAlt), "Extra Vuln");
        ImGuiNET.ImGui.SameLine();
        string ex = string.IsNullOrEmpty(view.ExVuln) ? "None" : view.ExVuln;
        ImGuiNET.ImGui.SetNextItemWidth(ImGuiNET.ImGui.CalcTextSize("Lightning").X + 40);
        if (ImGuiNET.ImGui.BeginCombo("##db_exvuln", ex))
        {
            foreach (string v in DamageCommands.ExVulnTypes)
                if (ImGuiNET.ImGui.Selectable(v, v == ex)) SetDebuffExVuln(given.Target, v);
            ImGuiNET.ImGui.EndCombo();
        }
        DebuffItem(given, exAt);

        ImGuiNET.ImGui.Dummy(new Vector2(0, 2));
        ImGuiNET.ImGui.TextColored(given.Inherits ? RynthTheme.VecOf(ToneColour(given.Tones[exAt + 1]))
            : RynthTheme.VecOf(RynthTheme.MuteAlt), "Your own (comma separated):");
        ImGuiNET.ImGui.SetNextItemWidth(-1);
        bool enter = ImGuiNET.ImGui.InputText("##db_custom", _customBuf, (uint)_customBuf.Length, ImGuiInputTextFlags.EnterReturnsTrue);
        _debuffTyping = ImGuiNET.ImGui.IsItemActive();
        if (enter || ImGuiNET.ImGui.IsItemDeactivatedAfterEdit())
            SetDebuffCustom(given.Target, Utf8(_customBuf).Trim().Trim(',').Trim());
        if (given.Inherits) DebuffItem(given, exAt + 1);
        ImGuiNET.ImGui.PushTextWrapPos(0);
        ImGuiNET.ImGui.TextColored(RynthTheme.Vec(0xFF8FA3B5),
            "A spell's base name casts the best tier you know (e.g. Corrosion Vulnerability Other); a full name casts that spell. Enter to save.");
        ImGuiNET.ImGui.PopTextWrapPos();

        if (custom)
        {
            ImGuiNET.ImGui.Dummy(new Vector2(0, 2));
            if (ImGuiNET.ImGui.SmallButton(given.Back))
            {
                AskBackTo(name);
                ImGuiNET.ImGui.CloseCurrentPopup();
            }
            SafeImGui.SetItemTooltipEscaped(given.BackTip);
        }
        ImGuiNET.ImGui.EndPopup();
    }

    /// <summary>"Back to …": asks in the reset popup before the monster's own rule is dropped;
    /// a weapon picked for it stays.</summary>
    private void AskBackTo(string name)
    {
        _dropName = name;
        _dropText = DamageCommands.RuleDropText(_rules!.Parsed.Rules, name, _view);
        _dropPick = false;
        _dropOpen = true;
    }

    /// <summary>Text that opens something: hand cursor and underline on hover.</summary>
    private bool NameLink(string id, string text, Vector2 pos, float width, float height, uint color, ImFontPtr font)
    {
        ImGuiNET.ImGui.SetCursorScreenPos(pos);
        bool clicked = ImGuiNET.ImGui.InvisibleButton(id, new Vector2(Math.Max(1, width), height));
        bool hot = ImGuiNET.ImGui.IsItemHovered();
        if (hot) ImGuiNET.ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        ImGuiNET.ImGui.PushFont(font);
        string shown = Fit(text, width);
        float ty = pos.Y + (height - font.FontSize) * 0.5f;
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        dl.AddText(new Vector2(pos.X, ty), hot ? NamedText : color, shown);
        if (hot)
        {
            float w = ImGuiNET.ImGui.CalcTextSize(shown).X;
            dl.AddLine(new Vector2(pos.X, ty + font.FontSize), new Vector2(pos.X + w, ty + font.FontSize), NamedText);
        }
        ImGuiNET.ImGui.PopFont();
        return clicked;
    }

    /// <summary>
    /// A monster's Priority cell: its own rule's priority; else the name rule that covers it (as
    /// combat picks it); else Default's (like the Monster Detail page shows it). Where the rules
    /// inherit, from the rule that gives the priority.
    /// </summary>
    private void BuildPrio(string name, RowText t)
    {
        if (t.Applied is not { } applied) return;
        MonsterRuleLogic.AppliedRule given = Giving(name, applied, "Priority");
        t.Prio = given.Rule.Priority;
        t.PrioText = t.Prio.ToString(CultureInfo.InvariantCulture);
        t.PrioTone = ToneOf(given.Origin);
        if (given.Origin == MonsterRuleLogic.RuleOrigin.Own)
        {
            t.PrioTip = "This monster's own priority.\n" + MonsterRuleLogic.PriorityHelp;
            return;
        }
        bool named = given.Origin == MonsterRuleLogic.RuleOrigin.NameRule;
        string change = MonsterInherit.Inherits(_rules!.Parsed.Rules)
            ? " A change here sets it on this monster's own rule; the rest stays inherited."
            : named ? " A change here gives this monster its own rule, a copy of that one."
            : " A change here gives this monster its own rule (a copy of Default).";
        t.PrioTip = (named ? "From the name rule \"" + given.Rule.Name + "\"." : "Following Default.") + change
            + (applied.Instead.Length > 0 ? "\n" + applied.Instead : "")
            + "\n" + MonsterRuleLogic.PriorityHelp;
    }

    /// <summary>- / + and the number between them (type one, Enter to save), at <paramref name="x0"/>,
    /// <paramref name="y"/>, <paramref name="h"/> high; a change goes to <paramref name="set"/>.</summary>
    private void PrioStepper(string key, int prio, uint colour, string tip, float x0, float y, float w, Action<int> set, float h = 18,
        bool large = false)
    {
        void Set(int value, PrioEdit box)
        {
            set(value);
            box.Shown = int.MinValue;   // show the plugin's value when it comes back
        }
        if (!_prio.TryGetValue(key, out PrioEdit? e))
            _prio[key] = e = new PrioEdit();
        // large: the Simple editor's, with square buttons and the number bold between them.
        float bw = large ? h : 16;
        bool buttons = w >= 2 * bw + 22;   // a narrow column keeps just the box
        uint face = large ? FieldFill : EntryBg, edge = large ? FieldLine : EntryBorder;

        if (buttons)
        {
            if (IconButton("##pdn", PhosphorIcons.Minus, new Vector2(x0 + 1, y), new Vector2(bw, h), prio > 1 ? White : Dim, face, edge)
                && prio > 1)
                Set(prio - 1, e);
            ImGuiNET.ImGui.SetItemTooltip("Lower priority");
            if (IconButton("##pup", PhosphorIcons.Plus, new Vector2(x0 + w - bw - 1, y), new Vector2(bw, h), White, face, edge)
                && prio < MaxPriority)
                Set(prio + 1, e);
            ImGuiNET.ImGui.SetItemTooltip("Higher priority");
        }

        if (!e.Active && e.Shown != prio)
        {
            WriteUtf8(e.Buffer, prio.ToString(CultureInfo.InvariantCulture));
            e.Shown = prio;
        }
        float fx = buttons ? x0 + bw + 3 : x0 + 1;
        float fw = buttons ? w - 2 * bw - 6 : w - 2;
        ImGuiNET.ImGui.SetCursorScreenPos(new Vector2(fx, y));
        ImGuiNET.ImGui.SetNextItemWidth(Math.Max(8, fw));
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.FrameBg, large ? 0 : SearchBg);
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, colour);
        float pad = 2;
        if (large)
        {
            // A text box can't centre its text: pad it by the number's width.
            ImGuiNET.ImGui.PushFont(ImGuiFonts.Get(UiFont.UiBold14));
            int digits = 1;
            for (int n = prio; n >= 10; n /= 10) digits++;
            pad = MathF.Max(2, MathF.Floor((fw - digits * ImGuiNET.ImGui.CalcTextSize("0").X) * 0.5f));
        }
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(pad, (h - ImGuiNET.ImGui.GetFontSize()) * 0.5f));
        bool enter = ImGuiNET.ImGui.InputText("##prio", e.Buffer, (uint)e.Buffer.Length,
            ImGuiInputTextFlags.CharsDecimal | ImGuiInputTextFlags.EnterReturnsTrue);
        e.Active = ImGuiNET.ImGui.IsItemActive();
        bool commit = enter || ImGuiNET.ImGui.IsItemDeactivatedAfterEdit();
        ImGuiNET.ImGui.PopStyleVar();
        if (large) ImGuiNET.ImGui.PopFont();
        ImGuiNET.ImGui.PopStyleColor(2);
        if (ImGuiNET.ImGui.IsItemHovered())
        {
            if (!ReferenceEquals(e.TipFrom, tip)) { e.TipFrom = tip; e.Tip = tip + "\nType a number, Enter to save."; }
            SafeImGui.SetItemTooltip(e.Tip);
        }
        if (!commit) return;

        if (int.TryParse(Utf8(e.Buffer).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int typed))
        {
            typed = Math.Clamp(typed, 0, MaxPriority);
            if (typed != prio) Set(typed, e);
            else e.Shown = int.MinValue;
        }
        else e.Shown = int.MinValue;   // not a number: show the saved value again
    }

    private const int MaxPriority = 999;

    // =====================================================================
    //  Popups (the picker and the reset confirmation), in the panel window
    // =====================================================================

    private void OpenPicker(Vector2 pos, uint selected, Action<uint> onPick)
    {
        _pickPos = pos;
        _pickSel = selected;
        _pickAction = onPick;
        _pickFromTable = _inTable;
        _pickOpen = true;
    }

    private void Popups()
    {
        RowMenu();   // first: what it asks for opens below, in the same frame
        HpEditor();
        DebuffPopup();
        ShapePopup();
        SimplePopups();
        PickerPopup();
        RemoveAndResetPopups();
    }

    /// <summary>The one picker popup, opened by the click that asked for it.</summary>
    private void PickerPopup()
    {
        if (_pickOpen)
        {
            _pickOpen = false;
            Vector2 display = ImGuiNET.ImGui.GetIO().DisplaySize;
            ImGuiNET.ImGui.SetNextWindowPos(new Vector2(Math.Clamp(_pickPos.X, 0, Math.Max(0, display.X - 240)), _pickPos.Y));
            ImGuiNET.ImGui.OpenPopup("##dmg_pick");
        }
        // The rows are laid out with the spacing outside (the one pushed here is popped right after
        // Begin): a short list is sized by it, so it shows no scrollbar (2026-12-08).
        float rowGap = ImGuiNET.ImGui.GetStyle().ItemSpacing.Y;
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.PopupBg, PickerBg);
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Border, Teal);
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.PopupRounding, 4f);
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(2, 2));
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(0, 1));
        ImGuiNET.ImGui.SetNextWindowSize(new Vector2(240, Math.Min(_pickItems.Count * (22 + rowGap) - rowGap + 4, 360)));
        bool open = ImGuiNET.ImGui.BeginPopup("##dmg_pick");
        ImGuiNET.ImGui.PopStyleVar(3);
        ImGuiNET.ImGui.PopStyleColor(2);
        if (open)
        {
            _tablePopupOpen |= _pickFromTable;
            var pdl = ImGuiNET.ImGui.GetWindowDrawList();
            float iw = ImGuiNET.ImGui.GetContentRegionAvail().X;
            for (int i = 0; i < _pickItems.Count; i++)
            {
                (uint id, string name) = _pickItems[i];
                ImGuiNET.ImGui.PushID(i);
                Vector2 ip = ImGuiNET.ImGui.GetCursorScreenPos();
                bool click = ImGuiNET.ImGui.InvisibleButton("##it", new Vector2(iw, 22));
                bool hot = ImGuiNET.ImGui.IsItemHovered();
                ImGuiNET.ImGui.PopID();
                bool sel = id == _pickSel;
                pdl.AddRectFilled(ip, ip + new Vector2(iw, 22), sel ? PickSel : hot ? Lighten(EntryBg) : EntryBg);
                pdl.AddRect(ip, ip + new Vector2(iw, 22), EntryBorder);
                pdl.AddText(ip + new Vector2(6, (22 - ImGuiNET.ImGui.GetFontSize()) * 0.5f), sel ? Teal : White, name);
                if (click)
                {
                    Action<uint>? act = _pickAction;
                    ImGuiNET.ImGui.CloseCurrentPopup();
                    act?.Invoke(id);
                    break;   // the action may open the next picker (a Weapon scope, then the weapon): its list is new
                }
            }
            ImGuiNET.ImGui.EndPopup();
        }
    }

    private void RemoveAndResetPopups()
    {
        if (_removeOpen)
        {
            _removeOpen = false;
            Vector2 wp0 = ImGuiNET.ImGui.GetWindowPos(), ws0 = ImGuiNET.ImGui.GetWindowSize();
            ImGuiNET.ImGui.SetNextWindowPos(new Vector2(wp0.X + Math.Max(4, (ws0.X - 360) / 2), wp0.Y + Math.Max(8, (ws0.Y - 130) / 3)));
            ImGuiNET.ImGui.OpenPopup("##dmg_remove");
        }
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.PopupBg, PickerBg);
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Border, Teal);
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.PopupRounding, 6f);
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(14, 12));
        ImGuiNET.ImGui.SetNextWindowSize(new Vector2(360, 0));
        bool ropen = ImGuiNET.ImGui.BeginPopup("##dmg_remove");
        ImGuiNET.ImGui.PopStyleVar(2);
        ImGuiNET.ImGui.PopStyleColor(2);
        if (ropen)
        {
            _tablePopupOpen = true;
            ImGuiNET.ImGui.PushTextWrapPos(0);
            SafeImGui.TextColored(RynthTheme.VecOf(RynthTheme.Text), "Remove " + _removeName + "?");
            ImGuiNET.ImGui.Dummy(new Vector2(0, 4));
            ImGuiNET.ImGui.TextColored(RynthTheme.VecOf(RynthTheme.Text),
                "Its learned numbers and your settings for it (weapon, offhand, pet, HP) are deleted. It comes back if you meet it again.");
            ImGuiNET.ImGui.PopTextWrapPos();
            ImGuiNET.ImGui.Dummy(new Vector2(0, 6));
            float rw = ImGuiNET.ImGui.GetContentRegionAvail().X;
            Vector2 rp = ImGuiNET.ImGui.GetCursorScreenPos();
            if (Button("##remove_no", "Cancel", new Vector2(rp.X + rw - 176, rp.Y), new Vector2(80, 24), White, EntryBg, EntryBorder))
                ImGuiNET.ImGui.CloseCurrentPopup();
            if (Button("##remove_yes", PhosphorIcons.Trash + " Remove", new Vector2(rp.X + rw - 88, rp.Y), new Vector2(88, 24), White, ClearBg, ResetBorder))
            {
                DamageCommands.RemoveMonster(_removeWcid);
                ImGuiNET.ImGui.CloseCurrentPopup();
            }
            ImGuiNET.ImGui.SetCursorScreenPos(new Vector2(rp.X, rp.Y + 24));
            ImGuiNET.ImGui.Dummy(new Vector2(0, 0));
            ImGuiNET.ImGui.EndPopup();
        }

        if (_dropOpen)
        {
            _dropOpen = false;
            Vector2 wp1 = ImGuiNET.ImGui.GetWindowPos(), ws1 = ImGuiNET.ImGui.GetWindowSize();
            ImGuiNET.ImGui.SetNextWindowPos(new Vector2(wp1.X + Math.Max(4, (ws1.X - 360) / 2), wp1.Y + Math.Max(8, (ws1.Y - 180) / 3)));
            ImGuiNET.ImGui.OpenPopup("##dmg_drop");
        }
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.PopupBg, PickerBg);
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Border, Teal);
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.PopupRounding, 6f);
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(14, 12));
        ImGuiNET.ImGui.SetNextWindowSize(new Vector2(360, 0));
        bool dopen = ImGuiNET.ImGui.BeginPopup("##dmg_drop");
        ImGuiNET.ImGui.PopStyleVar(2);
        ImGuiNET.ImGui.PopStyleColor(2);
        if (dopen)
        {
            _tablePopupOpen = true;
            ImGuiNET.ImGui.PushTextWrapPos(0);
            SafeImGui.TextColored(RynthTheme.VecOf(RynthTheme.Text), "Reset " + _dropName + "?");
            ImGuiNET.ImGui.Dummy(new Vector2(0, 4));
            SafeImGui.TextColored(RynthTheme.VecOf(RynthTheme.Text), _dropText);
            ImGuiNET.ImGui.PopTextWrapPos();
            ImGuiNET.ImGui.Dummy(new Vector2(0, 6));
            float dw = ImGuiNET.ImGui.GetContentRegionAvail().X;
            Vector2 dp = ImGuiNET.ImGui.GetCursorScreenPos();
            if (Button("##drop_no", "Cancel", new Vector2(dp.X + dw - 176, dp.Y), new Vector2(80, 24), White, EntryBg, EntryBorder))
                ImGuiNET.ImGui.CloseCurrentPopup();
            if (Button("##drop_yes", "Reset", new Vector2(dp.X + dw - 88, dp.Y), new Vector2(88, 24), White, ClearBg, ResetBorder))
            {
                DamageCommands.ResetRule(_dropName);
                if (_dropPick) DamageCommands.SetWeapon(_dropWcid, 0);
                ImGuiNET.ImGui.CloseCurrentPopup();
            }
            ImGuiNET.ImGui.SetCursorScreenPos(new Vector2(dp.X, dp.Y + 24));
            ImGuiNET.ImGui.Dummy(new Vector2(0, 0));
            ImGuiNET.ImGui.EndPopup();
        }

        if (_resetOpen)
        {
            _resetOpen = false;
            Vector2 wp = ImGuiNET.ImGui.GetWindowPos(), ws = ImGuiNET.ImGui.GetWindowSize();
            ImGuiNET.ImGui.SetNextWindowPos(new Vector2(wp.X + Math.Max(4, (ws.X - 360) / 2), wp.Y + Math.Max(8, (ws.Y - 150) / 3)));
            ImGuiNET.ImGui.OpenPopup("##dmg_reset");
        }
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.PopupBg, PickerBg);
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Border, Teal);
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.PopupRounding, 6f);
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(14, 12));
        ImGuiNET.ImGui.SetNextWindowSize(new Vector2(360, 0));
        bool open = ImGuiNET.ImGui.BeginPopup("##dmg_reset");
        ImGuiNET.ImGui.PopStyleVar(2);
        ImGuiNET.ImGui.PopStyleColor(2);
        if (open)
        {
            ImGuiNET.ImGui.PushTextWrapPos(0);
            ImGuiNET.ImGui.TextColored(RynthTheme.VecOf(RynthTheme.Text), "Reset ALL learned damage statistics?");
            ImGuiNET.ImGui.Dummy(new Vector2(0, 4));
            ImGuiNET.ImGui.TextColored(RynthTheme.VecOf(RynthTheme.Text),
                "Monster names and your settings (manual HP, weapon/offhand picks, debuffs) are KEPT — only the learned damage, crit, casts-to-kill, kills and HP are cleared, and each monster's evades and resists start over. This cannot be undone.");
            ImGuiNET.ImGui.PopTextWrapPos();
            ImGuiNET.ImGui.Dummy(new Vector2(0, 6));
            float w = ImGuiNET.ImGui.GetContentRegionAvail().X;
            Vector2 p = ImGuiNET.ImGui.GetCursorScreenPos();
            if (Button("##reset_no", "Cancel", new Vector2(p.X + w - 176, p.Y), new Vector2(80, 24), White, EntryBg, EntryBorder))
                ImGuiNET.ImGui.CloseCurrentPopup();
            if (Button("##reset_yes", "Clear stats", new Vector2(p.X + w - 88, p.Y), new Vector2(88, 24), White, ClearBg, ResetBorder))
            {
                DamageCommands.ClearStats();
                ImGuiNET.ImGui.CloseCurrentPopup();
            }
            ImGuiNET.ImGui.SetCursorScreenPos(new Vector2(p.X, p.Y + 24));
            ImGuiNET.ImGui.Dummy(new Vector2(0, 0));
            ImGuiNET.ImGui.EndPopup();
        }
    }

    // =====================================================================
    //  Widgets
    // =====================================================================

    private static bool Button(string id, string label, Vector2 pos, Vector2 size, uint fg, uint bg, uint border,
        bool enabled = true, bool leftAlign = false)
    {
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        ImGuiNET.ImGui.SetCursorScreenPos(pos);
        bool clicked = ImGuiNET.ImGui.InvisibleButton(id, size) && enabled;
        bool hot = enabled && ImGuiNET.ImGui.IsItemHovered();
        if (bg != 0 || hot)
            dl.AddRectFilled(pos, pos + size, enabled && ImGuiNET.ImGui.IsItemActive() ? Darken(bg) : hot ? Lighten(bg == 0 ? EntryBg : bg) : bg, 3);
        if (border != 0) dl.AddRect(pos, pos + size, border, 3);
        Vector2 ts = ImGuiNET.ImGui.CalcTextSize(label);
        float x = leftAlign ? pos.X + 5 : pos.X + (size.X - ts.X) * 0.5f;
        dl.PushClipRect(pos, pos + size, true);
        dl.AddText(new Vector2(x, pos.Y + (size.Y - ts.Y) * 0.5f), enabled ? fg : Dim, label);
        dl.PopClipRect();
        return clicked;
    }

    /// <summary>Button's look with a Phosphor icon centred on it (Ui11: about 10 px, for the table's 18 px buttons).</summary>
    private static bool IconButton(string id, string icon, Vector2 pos, Vector2 size, uint fg, uint bg, uint border)
    {
        bool clicked = Button(id, string.Empty, pos, size, fg, bg, border);
        PhosphorIcons.DrawCentered(ImGuiNET.ImGui.GetWindowDrawList(), ImGuiFonts.Get(UiFont.Ui11), icon, pos, size, fg);
        return clicked;
    }

    private static bool FlowButton(string id, string label, uint fg, uint bg, uint border, float height, bool enabled = true)
    {
        Vector2 p = ImGuiNET.ImGui.GetCursorScreenPos();
        var size = new Vector2(ImGuiNET.ImGui.CalcTextSize(label).X + 12, height);
        bool clicked = Button(id, label, p, size, fg, bg, border, enabled);
        ImGuiNET.ImGui.SetCursorScreenPos(p);
        ImGuiNET.ImGui.Dummy(size);
        return clicked;
    }

    /// <summary><paramref name="text"/> cut to <paramref name="width"/> with "…" in the current font,
    /// cached per text, width and font.</summary>
    private unsafe string Fit(string text, float width)
    {
        var key = (text, (int)MathF.Round(width), (nint)ImGuiNET.ImGui.GetFont().NativePtr);
        if (_fit.TryGetValue(key, out string? hit)) return hit;
        string shown = text;
        if (ImGuiNET.ImGui.CalcTextSize(text).X > width)
        {
            int n = text.Length;
            while (n > 0 && ImGuiNET.ImGui.CalcTextSize(text.Substring(0, n) + "…").X > width) n--;
            shown = text.Substring(0, n) + "…";
        }
        if (_fit.Count > 4000) _fit.Clear();   // widths change while a panel is resized
        _fit[key] = shown;
        return shown;
    }

    private static string Trunc(string s, int max) =>
        string.IsNullOrEmpty(s) ? "" : s.Length <= max ? s : s.Substring(0, max - 1) + "…";

    private static string Utf8(byte[] buffer)
    {
        int len = Array.IndexOf(buffer, (byte)0);
        return Encoding.UTF8.GetString(buffer, 0, len < 0 ? buffer.Length : len);
    }

    private static void WriteUtf8(byte[] buffer, string text)
    {
        int n = Encoding.UTF8.GetBytes(text, 0, Math.Min(text.Length, buffer.Length - 1), buffer, 0);
        buffer[Math.Min(n, buffer.Length - 1)] = 0;
    }

    private static uint Lighten(uint abgr) => Scale(abgr, 1.25f, 12);
    private static uint Darken(uint abgr) => Scale(abgr, 0.8f, 0);

    private static uint Scale(uint abgr, float k, int add)
    {
        uint a = abgr & 0xFF000000;
        uint r = (uint)Math.Min(255, (int)((abgr & 0xFF) * k) + add);
        uint g = (uint)Math.Min(255, (int)(((abgr >> 8) & 0xFF) * k) + add);
        uint b = (uint)Math.Min(255, (int)(((abgr >> 16) & 0xFF) * k) + add);
        return a | (b << 16) | (g << 8) | r;
    }
}
