// ============================================================================
//  RynthCore.Engine - ImGui/Panels/DamageFace.Full.cs
//  The Monsters panel's Full view, to the design (2026-12-05): a top bar (view
//  switch, search, weapon filter, Nearby first, Prefer; the counts, Add by name
//  and a "..." menu with Reset stats and, where the server plugin reports
//  difficulty tiers, the tier shown), a header and a Default line that stay put,
//  one 28 px row per monster that scroll under them, and a colour key. Columns (UI/Data/MonsterColumns.cs): Monster | Rule | Prio
//  | HP | Weak to | Weapon | Element | Offhand | Pet | Prefer | Kills | Sec/kill |
//  Debuffs | Spells. Monster takes the width the others leave; dragging an edge in the
//  header trades width between the two columns beside it; a click on a header sorts.
//  Every value is plain text coloured by where it comes from: gold = set on this
//  monster, teal = from a name rule, dim = follows Default or automatic. A box
//  appears only on the cell under the pointer; a click opens its picker or
//  editor. Prio shows - / + and its number box under the pointer. A name opens
//  Monster Detail; its tooltip carries the evades, resists and hits taken the
//  plugin sends and the damage learned by spell tier. Right-click a row, or the
//  "..." at its right end, for its menu: details, its own rule or back to the
//  one it follows, remove.
//  A frame with nothing changed and nothing pointed at draws from strings built
//  once per snapshot (DamageFace.cs) and allocates nothing.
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
    // ── The design's colours ─────────────────────────────────────────────
    private static readonly uint FullText = C(0xFFE6E6E6), InheritedText = C(0xFF93A5B7), MutedText = C(0xFF9FB0C0),
        NamedText = C(0xFF5FE3D6), HeadFill = C(0xFF121C26), HeadLine = C(0xFF264059), FieldFill = C(0xFF16222E),
        FieldLine = C(0xFF2E4A66), DefaultFill = C(0xFF0F1D2B), ZebraFill = C(0xFF0C1620), TargetFill = C(0xFF0F3A3C),
        TargetLine = C(0xFF2F7F86), TargetChipFill = C(0xFF0A2526), NearbyFill = C(0xFF0E2419), NearbyChipFill = C(0xFF123322),
        NearbyText = C(0xFF6FE39A), NamedChipFill = C(0xFF12343A), OwnChipFill = C(0xFF3A2F12), ChipFill = C(0xFF1B2C3D),
        ChipText = C(0xFFD5DFE9), SoftText = C(0xFFB4C3D2), BarLine = C(0xFF1A2A3A), SwitchFill = C(0xFF0C1722),
        NearbyOnLine = C(0xFF2A8F55), NearbyDot = C(0xFF33CC66), NearbyOffDot = C(0xFF4D4D4D);

    private static uint ToneColour(Tone tone) => tone switch
    {
        Tone.Own => Gold,
        Tone.Named => NamedText,
        Tone.Inherited => InheritedText,
        _ => FullText,
    };

    // ── Layout ───────────────────────────────────────────────────────────
    // The columns' widths are the player's (dragged in the header, saved per PC), else the
    // design's. Where each is drawn, and the table's width, are worked out for the room every
    // frame, into these arrays.
    private static readonly float[] ColW = MonsterColumns.Widths(RynthCore.Engine.UI.PanelColumnStore.Get);
    private static readonly float[] ColX = new float[Count], ColD = new float[Count];
    private static float TableW;
    // Where the cells end on screen: the gutter at the table's right edge, or at that of what
    // shows of it, is the "..."'s.
    private static float CellsLeft, CellsRight;

    private const float HeadH = 26, FootH = 28;
    private static float FullRowH => MathF.Max(28, ImGuiFonts.Get(UiFont.Ui14).FontSize + 14);
    private static float DefaultRowH => FullRowH + 2;

    private static readonly string[] HeadText = Array.ConvertAll(Headers, static h => h.ToUpperInvariant()),
        ShortText = Array.ConvertAll(ShortHeaders, static h => h.ToUpperInvariant()),
        SortTips = Array.ConvertAll(Headers, static h => "Sort by " + h),
        SortIds = ColumnIds("##sort"), DragIds = ColumnIds("##dcol");
    // A drag may set every column's width (MonsterColumns.Drag), so its end saves them all.
    // (Monster's is saved too and never read: Widths keeps it at its minimum.)
    private static readonly string[] WidthKeys = WidthStoreKeys();
    private static readonly Action<float> CommitWidths = static _ => RynthCore.Engine.UI.PanelColumnStore.Set(WidthKeys, ColW);

    private static string[] WidthStoreKeys()
    {
        var keys = new string[Count];
        for (int i = 0; i < Count; i++) keys[i] = StoreKey(i);
        return keys;
    }

    private static string[] ColumnIds(string prefix)
    {
        var ids = new string[Count];
        for (int i = 0; i < Count; i++) ids[i] = prefix + i.ToString(CultureInfo.InvariantCulture);
        return ids;
    }

    // =====================================================================
    //  The top bar
    // =====================================================================

    private const float BarH = 46, BarItemH = 26, BarGap = 10, BarLineGap = 6;
    private const string SearchHint = PhosphorIcons.MagnifyingGlass + " Search monsters",
        AddLabel = PhosphorIcons.Plus + " Add by name", NearbyLabel = "Nearby first";
    private const string PreferHelp = "The kind of damage to fight with, for a character who uses more than one kind.\n"
        + "Auto = the kind of the first weapon in the Items list.\n"
        + "Melee / Missile / War Magic / Void Magic = only weapons of that kind are wielded;\n"
        + "with none listed (or usable) it falls back to Auto.\n"
        + "A monster with its own Prefer setting keeps it; a weapon you set for it still wins.";
    private const string RulesHelp = "Rules by name: a rule covers every monster whose name contains it, met or not.\n"
        + "When several do, the longest name wins (so a monster's own settings beat the rest);\n"
        + "of equally long ones, the one higher in the list.\nClick to manage them in the Simple view.";

    // The bar's strings, built once per rebuild (BuildBarText).
    private string _barMonsters = "", _barRules = "", _barTier = "", _barTierTip = "", _barPrefer = "", _barFilterTip = "";
    private bool _barTierAway;
    private int _barPreferIndex;

    private void BuildBarText()
    {
        DamageView view = _view!;
        int all = 0;
        foreach (DamageRow r in view.Rows)
            if (!r.IsDefault) all++;
        int shown = _shown.Count - (_shown.Count > 0 && _shown[0].IsDefault ? 1 : 0);
        _barMonsters = MonstersText(shown, all) + " · ";
        int rules = 0;
        if (_rules != null)
            foreach (Rule r in _rules.Parsed.Rules)
                if (!MonsterRuleLogic.IsDefault(r)) rules++;
        _barRules = RulesText(rules);

        string current = _rules?.DefaultRule()?.PreferredDamage ?? "Auto";
        _barPreferIndex = Math.Max(0, Array.FindIndex(DamageCommands.PreferredDamages, v => v.Equals(current, StringComparison.OrdinalIgnoreCase)));
        _barPrefer = "Prefer: " + DamageCommands.PreferredDamages[_barPreferIndex] + " " + PhosphorIcons.CaretDown;

        int learned = view.LearnedWeapons.Count;
        _barFilterTip = "Show only the monsters with numbers learned for one weapon.\n"
            + learned.ToString(CultureInfo.InvariantCulture) + (learned == 1 ? " weapon has" : " weapons have") + " learned numbers.";

        DifficultyTierView tier = view.Tier;
        _barTier = tier.Show ? TierName(tier.View) + " · " : "";
        _barTierAway = tier.Show && tier.View != tier.Current;
        _barTierTip = !tier.Show ? "" : SafeImGui.Escape("This server scales its monsters by difficulty tier: the same monsters, with "
            + tier.Percent.ToString("0.#", CultureInfo.InvariantCulture) + "% more health per tier.\n"
            + "HP, kills, seconds per kill and hit rate here are this tier's; damage per cast,\n"
            + "weaknesses and your settings are the same at every tier.\n"
            + (_barTierAway ? "You are in " + TierName(tier.Current) + ". Pick the tier shown in the \"...\" menu."
                : "Showing the tier where you are. The \"...\" menu picks another."));
    }

    /// <summary>The bar across the top of the panel; wraps onto more lines when the panel is narrow.
    /// Returns its height.</summary>
    private float TopBar(Vector2 origin, float width)
    {
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        float left = origin.X + Pad, right = origin.X + width - Pad;
        float x = left, y = origin.Y + (BarH - BarItemH) * 0.5f;

        Vector2 Next(float w)
        {
            if (x + w > right && x > left)
            {
                x = left;
                y += BarItemH + BarLineGap;
            }
            var at = new Vector2(x, y);
            x += w + BarGap;
            return at;
        }

        bool bound = _view is { Bound: true };
        float switchW = SwitchWidth(), filterW = LabelWidth(_filterLabel), nearbyW = LabelWidth(NearbyLabel) + 13,
            preferW = bound ? LabelWidth(_barPrefer) : 0, addW = LabelWidth(AddLabel);
        const float moreW = 28;
        float countW = bound
            ? ImGuiNET.ImGui.CalcTextSize(_barTier).X + ImGuiNET.ImGui.CalcTextSize(_barMonsters).X + ImGuiNET.ImGui.CalcTextSize(_barRules).X
            : ImGuiNET.ImGui.CalcTextSize(_status).X;
        float rightW = countW + BarGap + addW + BarGap + moreW;
        // The search box gives way first.
        float searchW = Math.Clamp(right - left - switchW - filterW - nearbyW - preferW - rightW - 5 * BarGap, 120, 200);

        Vector2 at = Next(switchW);
        ViewSwitch(at.X, at.Y);

        at = Next(searchW);
        if (HintInput("##dmg_search", _search, at.X, at.Y, searchW, SearchHint, ImGuiInputTextFlags.None, BarItemH))
        {
            string typed = Utf8(_search).Trim();
            if (typed != _searchText) { _searchText = typed; Rebuild(); }
        }
        ImGuiNET.ImGui.SetItemTooltip("By monster name or wcid.");

        at = Next(filterW);
        if (Button("##filter", _filterLabel, at, new Vector2(filterW, BarItemH), FullText, FieldFill, FieldLine) && _view != null)
            OpenFilterPicker(at + new Vector2(0, BarItemH + 2));
        if (bound) SafeImGui.SetItemTooltip(_barFilterTip);

        NearbyToggle(Next(nearbyW), nearbyW);

        if (bound)
        {
            at = Next(preferW);
            if (Button("##prefer", _barPrefer, at, new Vector2(preferW, BarItemH), FullText, FieldFill, FieldLine))
                OpenDefaultPreferPicker(at + new Vector2(0, BarItemH + 2));
            SafeImGui.SetItemTooltip(PreferHelp);
        }

        // The right group keeps together, at the right end of this line or the next one.
        if (x + rightW > right && x > left)
        {
            x = left;
            y += BarItemH + BarLineGap;
        }
        bool counts = rightW <= right - x;
        float rx = right - (counts ? rightW : addW + BarGap + moreW);
        if (counts) BarCounts(rx, y, bound);
        float ax = right - moreW - BarGap - addW;
        if (Button("##dmg_addname_btn", AddLabel, new Vector2(ax, y), new Vector2(addW, BarItemH), FullText, FieldFill, FieldLine))
            OpenAddByName(new Vector2(ax + addW - AddPopupW, y + BarItemH + 2));
        ImGuiNET.ImGui.SetItemTooltip("A new rule by name: it covers every monster whose name contains it.");
        var more = new Vector2(right - moreW, y);
        if (Button("##dmg_more", string.Empty, more, new Vector2(moreW, BarItemH), SoftText, FieldFill, FieldLine))
            OpenMoreMenu(new Vector2(right - 240, y + BarItemH + 2));
        SafeImGui.SetItemTooltip(_barTier.Length > 0 ? "Reset stats, the difficulty tier shown" : "Reset stats");
        PhosphorIcons.DrawCentered(dl, ImGuiFonts.Get(UiFont.Ui14), PhosphorIcons.DotsThree, more, new Vector2(moreW, BarItemH), SoftText);

        float height = y - origin.Y + BarItemH + (BarH - BarItemH) * 0.5f;
        dl.AddLine(new Vector2(origin.X, origin.Y + height - 1), new Vector2(origin.X + width, origin.Y + height - 1), BarLine);
        return height;
    }

    private static float LabelWidth(string label) => ImGuiNET.ImGui.CalcTextSize(label).X + 20;

    /// <summary>"793 monsters · 13 rules" (the tier before it where there are tiers); the rules part
    /// goes to the Simple view. Until RynthAi answers: what is being waited for.</summary>
    private void BarCounts(float x, float y, bool bound)
    {
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        float ty = TextY(y, BarItemH);
        if (!bound)
        {
            dl.AddText(new Vector2(x, ty), MutedText, _status);
            return;
        }
        if (_barTier.Length > 0)
        {
            float tw = ImGuiNET.ImGui.CalcTextSize(_barTier).X;
            dl.AddText(new Vector2(x, ty), _barTierAway ? Gold : MutedText, _barTier);
            ImGuiNET.ImGui.SetCursorScreenPos(new Vector2(x, y));
            ImGuiNET.ImGui.InvisibleButton("##tierinfo", new Vector2(Math.Max(1, tw), BarItemH));
            SafeImGui.SetItemTooltipEscaped(_barTierTip);
            x += tw;
        }
        dl.AddText(new Vector2(x, ty), MutedText, _barMonsters);
        x += ImGuiNET.ImGui.CalcTextSize(_barMonsters).X;
        float rw = ImGuiNET.ImGui.CalcTextSize(_barRules).X;
        ImGuiNET.ImGui.SetCursorScreenPos(new Vector2(x, y));
        if (ImGuiNET.ImGui.InvisibleButton("##torules", new Vector2(Math.Max(1, rw), BarItemH))) SetView(true);
        bool hot = ImGuiNET.ImGui.IsItemHovered();
        if (hot) ImGuiNET.ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        SafeImGui.SetItemTooltip(RulesHelp);
        dl.AddText(new Vector2(x, ty), hot ? NamedText : MutedText, _barRules);
        if (hot) dl.AddLine(new Vector2(x, ty + ImGuiNET.ImGui.GetFontSize()), new Vector2(x + rw, ty + ImGuiNET.ImGui.GetFontSize()), NamedText);
    }

    /// <summary>Keeps the monster being fought and the ones on this landblock at the top.</summary>
    private void NearbyToggle(Vector2 at, float w)
    {
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        if (Button("##nearby", string.Empty, at, new Vector2(w, BarItemH), FullText,
                _nearbyFirst ? NearbyChipFill : FieldFill, _nearbyFirst ? NearbyOnLine : FieldLine))
        {
            _nearbyFirst = !_nearbyFirst;
            SortShown();
        }
        ImGuiNET.ImGui.SetItemTooltip("Keep the monster you're fighting (teal) and the ones on this landblock (green) at the top.");
        dl.AddCircleFilled(at + new Vector2(13.5f, BarItemH * 0.5f), 3.5f, _nearbyFirst ? NearbyDot : NearbyOffDot);
        dl.AddText(new Vector2(at.X + 23, TextY(at.Y, BarItemH)), _nearbyFirst ? NearbyText : FullText, NearbyLabel);
    }

    // The pickers the bar opens, each in a method of its own so a frame makes no callbacks.

    private void OpenFilterPicker(Vector2 at)
    {
        _pickItems.Clear();
        _pickItems.Add((0, "All weapons"));
        _pickItems.AddRange(_view!.LearnedWeapons);
        OpenPicker(at, _filterWid, FilterPicked);
    }

    private void FilterPicked(uint id)
    {
        string name = id == 0 ? "All weapons" : "Weapon " + id;
        if (_view != null)
            foreach (var w in _view.LearnedWeapons)
                if (w.Id == id) name = w.Name;
        SetFilter(id, name);
        Rebuild();
    }

    // The Default rule's PreferredDamage: the kind of damage RynthAi fights with when the character
    // uses more than one. A monster's own rule can differ; one left on Auto follows this.
    private void OpenDefaultPreferPicker(Vector2 at)
    {
        _pickItems.Clear();
        for (int i = 0; i < DamageCommands.PreferredDamages.Length; i++)
            _pickItems.Add(((uint)i, DamageCommands.PreferredDamages[i]));
        OpenPicker(at, (uint)_barPreferIndex, static id => DamageCommands.EditRule("Default",
            r => r.PreferredDamage = DamageCommands.PreferredDamages[Math.Min((int)id, DamageCommands.PreferredDamages.Length - 1)]));
    }

    // The "..." menu's entries that are not a tier.
    private const uint FollowTier = uint.MaxValue, ResetStatsEntry = uint.MaxValue - 1, NoEntry = uint.MaxValue - 2;

    private static string TierName(int tier) => tier <= 0 ? "Tier 0 (unscaled)" : "Tier " + tier.ToString(CultureInfo.InvariantCulture);

    /// <summary>Reset stats, and where the server plugin reports difficulty tiers, which tier's
    /// numbers to show (RynthAi keeps each tier's apart).</summary>
    private void OpenMoreMenu(Vector2 at)
    {
        _pickItems.Clear();
        _pickItems.Add((ResetStatsEntry, "Reset stats…"));
        uint selected = NoEntry;
        if (_view?.Tier is { Show: true } t)
        {
            _pickItems.Add((FollowTier, "Show where I am: " + TierName(t.Current)));
            foreach (int tier in t.Tiers)
                _pickItems.Add(((uint)tier, "Show " + (tier <= 0 ? TierName(0)
                    : TierName(tier) + " (+" + (tier * t.Percent).ToString("0", CultureInfo.InvariantCulture) + "%)")));
            selected = t.Following ? FollowTier : (uint)t.View;
        }
        OpenPicker(at, selected, MoreChosen);
    }

    private void MoreChosen(uint id)
    {
        if (id == ResetStatsEntry) _resetOpen = true;   // asks first
        else DamageCommands.SetViewTier(id == FollowTier ? -1 : (int)id);
    }

    // =====================================================================
    //  The table
    // =====================================================================

    private const ImGuiHoveredFlags TableHover = ImGuiHoveredFlags.ChildWindows | ImGuiHoveredFlags.AllowWhenBlockedByActiveItem;

    // The wheel turned over the pinned header and Default lines, in notches (X sideways): the rows
    // take it on the next frame.
    private Vector2 _headWheel;

    /// <summary>
    /// The table: the header and the Default line stay put, the monster rows scroll under them.
    /// The rows are a child that scrolls both ways; the two lines above it are another, drawn
    /// afterwards so they follow its sideways scroll in the same frame. True = pointer over it.
    /// </summary>
    private bool TableArea(Vector2 at, Vector2 size)
    {
        DamageRow? def = _shown.Count > 0 && _shown[0].IsDefault ? _shown[0] : null;   // SortShown keeps it first
        float headH = HeadH + (def != null ? DefaultRowH : 0);

        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.ChildBg, 0);
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, Vector2.Zero);

        ImGuiNET.ImGui.SetCursorScreenPos(at + new Vector2(0, headH));
        ImGuiNET.ImGui.BeginChild("##dmg_table", Vector2.Max(size - new Vector2(0, headH), new Vector2(50, 20)), ImGuiChildFlags.None,
            ImGuiWindowFlags.HorizontalScrollbar);
        bool over = ImGuiNET.ImGui.IsWindowHovered(TableHover);
        if (_headWheel != Vector2.Zero)
        {
            ScrollByWheel(_headWheel);
            _headWheel = Vector2.Zero;
        }
        float scrollX = ImGuiNET.ImGui.GetScrollX();
        float barW = ImGuiNET.ImGui.GetScrollMaxY() > 0 ? ImGuiNET.ImGui.GetStyle().ScrollbarSize : 0;
        TableW = Layout(ColW, size.X - barW, ColX, ColD);
        CellsLeft = at.X;
        CellsRight = at.X + MathF.Max(50, size.X - barW) - Gutter + Gap * 0.5f;
        _inTable = true;
        MonsterRows(barW);
        _inTable = false;
        ImGuiNET.ImGui.EndChild();

        ImGuiNET.ImGui.SetCursorScreenPos(at);
        ImGuiNET.ImGui.BeginChild("##dmg_head", new Vector2(Math.Max(50, size.X - barW), headH), ImGuiChildFlags.None,
            ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
        bool onHead = ImGuiNET.ImGui.IsWindowHovered(TableHover);
        over |= onHead;
        // A window of its own, so the wheel over it would not reach the rows. Under an open popup
        // of the table nothing scrolls.
        if (onHead && !_tablePopupOpen) _headWheel = WheelNotches();
        ImGuiNET.ImGui.SetScrollX(0);   // its sideways position is the rows', set below
        ImGuiNET.ImGui.SetCursorScreenPos(at - new Vector2(scrollX, 0));
        _inTable = true;
        HeaderRow();
        if (def != null) DefaultRow(def);
        _inTable = false;
        ImGuiNET.ImGui.EndChild();

        ImGuiNET.ImGui.PopStyleVar();
        ImGuiNET.ImGui.PopStyleColor();
        return over;
    }

    /// <summary>This frame's wheel as ImGui scrolls by it: Shift turns it sideways, and with Ctrl it
    /// is not a scroll.</summary>
    private static Vector2 WheelNotches()
    {
        ImGuiIOPtr io = ImGuiNET.ImGui.GetIO();
        if (io.KeyCtrl) return Vector2.Zero;
        return io.KeyShift ? new Vector2(io.MouseWheel, 0) : new Vector2(io.MouseWheelH, io.MouseWheel);
    }

    /// <summary>Scrolls the current window by wheel notches, in ImGui's own steps.</summary>
    private static void ScrollByWheel(Vector2 notches)
    {
        Vector2 size = ImGuiNET.ImGui.GetWindowSize();
        float font = ImGuiNET.ImGui.GetFontSize();
        if (notches.X != 0)
            ImGuiNET.ImGui.SetScrollX(ImGuiNET.ImGui.GetScrollX() - notches.X * MathF.Truncate(Math.Min(2 * font, size.X * 0.67f)));
        if (notches.Y != 0)
            ImGuiNET.ImGui.SetScrollY(ImGuiNET.ImGui.GetScrollY() - notches.Y * MathF.Truncate(Math.Min(5 * font, size.Y * 0.67f)));
    }

    private void HeaderRow()
    {
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        Vector2 p = ImGuiNET.ImGui.GetCursorScreenPos();
        dl.AddRectFilled(p, p + new Vector2(TableW, HeadH), HeadFill);
        ImFontPtr bold = ImGuiFonts.Get(UiFont.UiBold11);
        ImGuiNET.ImGui.PushFont(bold);
        float ty = p.Y + (HeadH - bold.FontSize) * 0.5f;
        PushCellClip(p.Y, HeadH);
        for (int c = 0; c < Count; c++)
        {
            float x = p.X + ColX[c], w = ColD[c];
            ImGuiNET.ImGui.SetCursorScreenPos(new Vector2(x, p.Y));
            ImGuiNET.ImGui.SetNextItemAllowOverlap();   // the next column's drag edge lies on its end
            if (ImGuiNET.ImGui.InvisibleButton(SortIds[c], new Vector2(Math.Max(1, w), HeadH)))
            {
                if (_sortCol == c) _sortDesc = !_sortDesc;
                else { _sortCol = c; _sortDesc = c is ColKills or ColHp or ColPrio; }   // numbers: biggest first
                SortShown();
            }
            if (ImGuiNET.ImGui.IsItemHovered()) ImGuiNET.ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            SafeImGui.SetItemTooltip(SortTips[c]);
            // A word the table's edge would cut is set in what shows of its column.
            float left = MathF.Max(x, CellsLeft), right = MathF.Min(x + w, CellsRight - Gap * 0.5f);
            string label = HeaderWord(c, right - left);
            if (label.Length == 0) continue;
            float tw = ImGuiNET.ImGui.CalcTextSize(label).X;
            float lx = RightAligned(c) && right >= x + w ? right - tw : left;
            uint colour = _sortCol == c ? NamedText : MutedText;
            dl.AddText(new Vector2(lx, ty), colour, label);
            if (_sortCol == c)   // the arrow goes on the free side of the word, into the gap if need be
                PhosphorIcons.DrawCentered(dl, bold, _sortDesc ? PhosphorIcons.CaretDown : PhosphorIcons.CaretUp,
                    new Vector2(RightAligned(c) ? lx - 11 : lx + tw + 1, p.Y), new Vector2(10, HeadH), colour);
        }
        ImGuiNET.ImGui.PopFont();
        // Drag an edge to trade width between the columns either side of it (MonsterColumns.Drag).
        // Each edge always shows as a thin line, teal and thicker under the pointer, with a wider
        // handle than the line.
        for (int c = ColMonster + 1; c < Count; c++)
        {
            float moved = 0;
            if (FaceKit.ColumnDivider(DragIds[c], p.X + ColX[c] - Gap * 0.5f, p.Y, HeadH, ref moved, float.MinValue, CommitWidths,
                    grab: Gap + 2))
                MonsterColumns.Drag(ColW, ColD, c, moved);
        }
        ImGuiNET.ImGui.PopClipRect();
        ImGuiNET.ImGui.SetCursorScreenPos(p);
        ImGuiNET.ImGui.Dummy(new Vector2(TableW, HeadH));
    }

    /// <summary>The header's word for a column <paramref name="room"/> wide: whole, else its short
    /// form, else that cut with "…"; "" where not even that says anything.</summary>
    private string HeaderWord(int column, float room)
    {
        if (ImGuiNET.ImGui.CalcTextSize(HeadText[column]).X <= room) return HeadText[column];
        if (ImGuiNET.ImGui.CalcTextSize(ShortText[column]).X <= room) return ShortText[column];
        return room >= 20 ? Fit(ShortText[column], room) : "";
    }

    /// <summary>Keeps what follows, drawn and pointed at, off the gutter; for a line at
    /// <paramref name="y"/>. Pop with PopClipRect.</summary>
    private static void PushCellClip(float y, float h) =>
        ImGuiNET.ImGui.PushClipRect(new Vector2(CellsLeft, y), new Vector2(MathF.Max(CellsLeft, CellsRight), y + h), true);

    private void MonsterRows(float barW)
    {
        Vector2 clipMin = ImGuiNET.ImGui.GetWindowPos();
        Vector2 clipMax = clipMin + ImGuiNET.ImGui.GetWindowSize();
        float seenRight = clipMax.X - barW;
        int index = 0;
        foreach (DamageRow r in _shown)
        {
            if (r.IsDefault) continue;   // drawn above, where it stays
            MonsterRow(r, index++, clipMin.Y, clipMax.Y, seenRight);
        }

        if (index == 0 && _view != null && _view.Bound)
        {
            bool filtering = _filterWid != 0 || _searchText.Length > 0;
            bool anyData = _view.Rows.Exists(static r => !r.IsDefault);
            ImGuiNET.ImGui.Dummy(new Vector2(0, 6));
            SafeImGui.TextColored(RynthTheme.VecOf(InheritedText), anyData && filtering
                ? "   No monsters match the current filter."
                : "   No monsters yet: fight some and they show up here.");
            ImGuiNET.ImGui.Dummy(new Vector2(TableW, 0));   // the header can still be scrolled sideways
        }
    }

    // ── The cells' pieces ────────────────────────────────────────────────

    private static float TextY(float rowY, float h) => rowY + (h - ImGuiNET.ImGui.GetFontSize()) * 0.5f;

    private static void CellText(Vector2 row, float h, int col, string text, uint colour) =>
        ImGuiNET.ImGui.GetWindowDrawList().AddText(new Vector2(row.X + ColX[col], TextY(row.Y, h)), colour, text);

    private static void RightText(Vector2 row, float h, int col, string text, uint colour) =>
        ImGuiNET.ImGui.GetWindowDrawList().AddText(
            new Vector2(row.X + ColX[col] + ColD[col] - ImGuiNET.ImGui.CalcTextSize(text).X, TextY(row.Y, h)), colour, text);

    /// <summary>The whole of a cell as one item (half the gap to each side with it); true = clicked.</summary>
    private static bool CellItem(string id, Vector2 row, float h, int col)
    {
        ImGuiNET.ImGui.SetCursorScreenPos(new Vector2(row.X + ColX[col] - Gap * 0.5f, row.Y));
        return ImGuiNET.ImGui.InvisibleButton(id, new Vector2(ColD[col] + Gap, h));
    }

    private const float BoxH = 22;

    /// <summary>The entry box on the cell under the pointer; <paramref name="caret"/> marks a list.</summary>
    private static void HotBox(Vector2 row, float h, int col, bool caret)
    {
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        var min = new Vector2(row.X + ColX[col] - Gap * 0.5f, row.Y + (h - BoxH) * 0.5f);
        var max = new Vector2(row.X + ColX[col] + ColD[col] + Gap * 0.5f, min.Y + BoxH);
        dl.AddRectFilled(min, max, FieldFill, 4);
        dl.AddRect(min, max, FieldLine, 4);
        if (caret)
            PhosphorIcons.DrawCentered(dl, ImGuiFonts.Get(UiFont.Ui11), PhosphorIcons.CaretDown,
                new Vector2(max.X - 12, min.Y), new Vector2(10, BoxH), MutedText);
    }

    /// <summary>A value picked from a list: its text, boxed with a caret under the pointer. True = clicked.</summary>
    private bool PickCell(string id, string text, uint colour, Vector2 row, float h, int col)
    {
        bool clicked = CellItem(id, row, h, col);
        bool hot = ImGuiNET.ImGui.IsItemHovered();
        if (hot) HotBox(row, h, col, caret: true);
        CellText(row, h, col, Fit(text, hot ? ColD[col] - 10 : ColD[col]), colour);
        return clicked;
    }

    private static Vector2 Below(Vector2 row, float h, int col) => new(row.X + ColX[col] - Gap * 0.5f, row.Y + h - 2);

    private const float ChipH = 18;

    private static float ChipWidth(string text) => ImGuiNET.ImGui.CalcTextSize(text).X + 12;

    private static void Chip(Vector2 at, float width, string text, uint fg, uint bg)
    {
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        dl.AddRectFilled(at, at + new Vector2(width, ChipH), bg, 3);
        dl.AddText(at + new Vector2(6, (ChipH - ImGuiNET.ImGui.GetFontSize()) * 0.5f), fg, text);
    }

    // =====================================================================
    //  The Default line
    // =====================================================================

    private void DefaultRow(DamageRow r)
    {
        float h = DefaultRowH;
        Vector2 p = ImGuiNET.ImGui.GetCursorScreenPos();
        RowText t = _text[r];
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        dl.AddRectFilled(p, p + new Vector2(TableW, h), DefaultFill);
        dl.AddLine(new Vector2(p.X, p.Y + h - 1), new Vector2(p.X + TableW, p.Y + h - 1), HeadLine);
        ImGuiNET.ImGui.PushID("default");
        PushCellClip(p.Y, h);

        if (NameLink("##dname", "Default", new Vector2(p.X + ColX[ColMonster], p.Y), ColD[ColMonster], h, FullText,
                ImGuiFonts.Get(UiFont.UiBold14)))
            DamageDetailFace.Show(0, "Default");
        ImGuiNET.ImGui.SetItemTooltip("Default spell settings (debuffs, shapes): every monster set to Default uses them.");
        CellText(p, h, ColRule, Fit("every other", ColD[ColRule]), InheritedText);
        PrioCell("default", "Default", t, p, h);
        RightText(p, h, ColHp, Unknown, InheritedText);
        CellText(p, h, ColWeak, Unknown, InheritedText);

        if (PickCell("##dw", t.Weapon, FullText, p, h, ColWeapon)) OpenDefaultWeaponPicker(r, Below(p, h, ColWeapon));
        ImGuiNET.ImGui.SetItemTooltip("Default weapon: used by every monster that has no weapon of its own.");
        ElementCell("Default", true, t, p, h);
        if (PickCell("##doff", t.Offhand, FullText, p, h, ColOffhand)) OpenDefaultOffhandPicker(Below(p, h, ColOffhand));
        ImGuiNET.ImGui.SetItemTooltip("Default offhand: used by every monster without its own.\n" +
            "Auto = a listed shield (dual wield only with Prefer dual wield on); Shield; Dual wield (needs the skill);\n" +
            "None = leave the off hand alone; or a specific item. Thrown weapons get a shield too.");
        if (PickCell("##dpet", t.Pet, FullText, p, h, ColPet)) OpenDefaultPetPicker(Below(p, h, ColPet));
        ImGuiNET.ImGui.SetItemTooltip("Default pet element: used by every monster without its own.\nAuto = an essence of the element the monster takes most damage from.");
        PreferCell("Default", true, t, p, h);

        RightText(p, h, ColKills, Unknown, InheritedText);
        RightText(p, h, ColSec, Unknown, InheritedText);
        DebuffCell("Default", t, p, h);
        ShapeCell("Default", 0, t, p, h);

        ImGuiNET.ImGui.PopClipRect();
        ImGuiNET.ImGui.PopID();
        ImGuiNET.ImGui.SetCursorScreenPos(p);
        ImGuiNET.ImGui.Dummy(new Vector2(TableW, h));
    }

    // The Default line's pickers. Its off hand is the Default monster rule's OffhandId (1-4 a mode,
    // else an item id; 0 = Auto) and its pet the rule's PetDamage ("PAuto" or an element).
    private static readonly (uint Id, string Name)[] OffhandModeChoices =
        { (1, "Auto"), (2, "Shield"), (3, "Dual wield"), (4, "None") };

    private void OpenDefaultWeaponPicker(DamageRow r, Vector2 at)
    {
        _pickItems.Clear();
        _pickItems.Add((0, "Auto (per monster)"));
        _pickItems.AddRange(_view!.MainHandChoices);
        OpenPicker(at, DefaultWeaponId(r), PickDefaultWeapon);
    }

    private void OpenDefaultOffhandPicker(Vector2 at)
    {
        int offId = _rules?.DefaultRule()?.OffhandId ?? 0;
        _pickItems.Clear();
        _pickItems.AddRange(OffhandModeChoices);
        _pickItems.AddRange(_view!.OffHandChoices);
        OpenPicker(at, offId == 0 ? 1u : unchecked((uint)offId),
            static id => DamageCommands.EditRule("Default", r => r.OffhandId = unchecked((int)id)));
    }

    private void OpenDefaultPetPicker(Vector2 at)
    {
        string pet = _rules?.DefaultRule()?.PetDamage ?? "PAuto";
        string[] elements = MonsterRuleLogic.PetElements;
        int petIdx = Array.FindIndex(elements, e => e.Equals(pet, StringComparison.OrdinalIgnoreCase));
        _pickItems.Clear();
        _pickItems.Add((0, "Auto"));
        for (int i = 0; i < elements.Length; i++) _pickItems.Add(((uint)(i + 1), elements[i]));
        OpenPicker(at, (uint)(petIdx + 1), static i =>
        {
            string[] all = MonsterRuleLogic.PetElements;
            DamageCommands.EditRule("Default", r => r.PetDamage = i == 0 || i > all.Length ? "PAuto" : all[i - 1]);
        });
    }

    /// <summary>The Default line's cell texts: its weapon, off hand, pet, priority, prefer and debuffs.</summary>
    private void BuildDefaultText(RowText t)
    {
        t.Weapon = _defaultWeapon != 0 ? WeaponLabel(_defaultWeapon, null) : "Auto (per monster)";
        Rule? def = _rules?.DefaultRule();
        int offId = def?.OffhandId ?? 0;
        t.Offhand = offId is 0 or 1 ? "Auto"
            : offId is >= 2 and <= 4 ? OffhandModeChoices[offId - 1].Name
            : WeaponName(unchecked((uint)offId));
        string pet = def?.PetDamage ?? "PAuto";
        int petIdx = Array.FindIndex(MonsterRuleLogic.PetElements, e => e.Equals(pet, StringComparison.OrdinalIgnoreCase));
        t.Pet = petIdx >= 0 ? MonsterRuleLogic.PetElements[petIdx] : "Auto";
        if (_rules != null && _rules.Parsed.Rules.Count > 0)
        {
            t.Prio = def!.Priority;
            t.PrioText = def.Priority.ToString(CultureInfo.InvariantCulture);
        }
        t.PrioTone = Tone.Plain;
        t.PrioTip = "Default's priority: for every monster no other rule covers; a rule you add starts with it.\n"
            + MonsterRuleLogic.PriorityHelp;
        BuildElement("Default", t, isDefault: true);
        BuildDebuffs("Default", t, isDefault: true);
        BuildShapes("Default", t, isDefault: true);
        BuildPrefer("Default", t, isDefault: true);
    }

    // =====================================================================
    //  A monster's row
    // =====================================================================

    private void MonsterRow(DamageRow r, int index, float clipTop, float clipBottom, float seenRight)
    {
        float h = FullRowH;
        RowText t = _text[r];
        float useH = WeaponUseHeight(r, t);   // the weapons-used drawer under the row, when open
        Vector2 p = ImGuiNET.ImGui.GetCursorScreenPos();
        if (p.Y + h + useH < clipTop || p.Y > clipBottom)
        {
            ImGuiNET.ImGui.Dummy(new Vector2(TableW, h + useH));   // off screen: keep the layout, skip the drawing
            return;
        }
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        var end = p + new Vector2(TableW, h);
        uint fill = r.Targeted ? TargetFill : r.Nearby ? NearbyFill : (index & 1) == 0 ? ZebraFill : 0;
        if (fill != 0) dl.AddRectFilled(p, end, fill);
        if (r.Targeted) dl.AddRect(p, end, TargetLine);
        ImGuiNET.ImGui.PushID(r.Key);

        bool onRow = ImGuiNET.ImGui.IsWindowHovered(TableHover) && ImGuiNET.ImGui.IsMouseHoveringRect(p, end);
        // The "..." in the gutter at the row's right end, or at the right edge of what shows of it:
        // the whole of the gutter opens the row's menu. The cells stop short of it.
        var more = new Vector2(MathF.Min(end.X, seenRight) - MoreW - 4, p.Y + (h - BoxH) * 0.5f);
        bool moreHot = false;
        if (onRow)
        {
            ImGuiNET.ImGui.SetCursorScreenPos(new Vector2(CellsRight, p.Y));
            if (ImGuiNET.ImGui.InvisibleButton("##more", new Vector2(Gutter - Gap * 0.5f, h)))
                OpenRowMenu(r, t, new Vector2(more.X + MoreW - MenuW, more.Y + BoxH));
            moreHot = ImGuiNET.ImGui.IsItemHovered();
            ImGuiNET.ImGui.SetItemTooltip("Details, its rule, remove (or right-click the row).");
        }

        PushCellClip(p.Y, h);
        NameCell(r, t, p, h);
        RuleCell(t, p, h);
        PrioCell(r.Key, r.Name, t, p, h);
        HpCell(r, t, p, h);
        WeakCell(r, t, p, h);

        if (PickCell("##w", t.Weapon, ToneColour(t.WeaponTone), p, h, ColWeapon)) OpenRowWeaponPicker(r, Below(p, h, ColWeapon));
        if (ImGuiNET.ImGui.IsItemHovered()) SafeImGui.SetItemTooltipEscaped(t.WeaponTip ??= SafeImGui.Escape(WeaponTipFor(r, t)));
        ElementCell(r.Name, false, t, p, h);
        if (PickCell("##o", t.Offhand, ToneColour(t.OffhandTone), p, h, ColOffhand)) OpenOffhandPicker(r, Below(p, h, ColOffhand));
        SafeImGui.SetItemTooltipEscaped(t.OffhandTip);
        if (PickCell("##p", t.Pet, ToneColour(t.PetTone), p, h, ColPet)) OpenRowPetPicker(r, Below(p, h, ColPet));
        if (ImGuiNET.ImGui.IsItemHovered()) SafeImGui.SetItemTooltipEscaped(t.PetTip ??= SafeImGui.Escape(PetTipFor(r, t)));
        PreferCell(r.Name, false, t, p, h);

        RightText(p, h, ColKills, t.Kills, FullText);
        RightText(p, h, ColSec, t.Sec, r.SecKill > 0 ? FullText : InheritedText);
        CellItem("##sec", p, h, ColSec);
        if (ImGuiNET.ImGui.IsItemHovered()) SafeImGui.SetItemTooltipEscaped(t.SecTip ??= SafeImGui.Escape(SecTipFor(r)));
        DebuffCell(r.Name, t, p, h);
        ShapeCell(r.Name, r.Wcid, t, p, h);
        ImGuiNET.ImGui.PopClipRect();

        if (onRow)
        {
            dl.AddRectFilled(more, more + new Vector2(MoreW, BoxH), moreHot ? Lighten(FieldFill) : FieldFill, 4);
            dl.AddRect(more, more + new Vector2(MoreW, BoxH), FieldLine, 4);
            PhosphorIcons.DrawCentered(dl, ImGuiFonts.Get(UiFont.Ui14), PhosphorIcons.DotsThree, more, new Vector2(MoreW, BoxH), FullText);
            if (ImGuiNET.ImGui.IsMouseReleased(ImGuiMouseButton.Right)) OpenRowMenu(r, t, ImGuiNET.ImGui.GetMousePos());
        }

        DrawWeaponUse(t, p, p.Y + h, useH);

        ImGuiNET.ImGui.PopID();
        ImGuiNET.ImGui.SetCursorScreenPos(p);
        ImGuiNET.ImGui.Dummy(new Vector2(TableW, h + useH));
    }

    /// <summary>The name, a link to Monster Detail, with "target" or "nearby" after it where the
    /// column has room for both (the row's colour says it too).</summary>
    private void NameCell(DamageRow r, RowText t, Vector2 p, float h)
    {
        string? chip = r.Targeted ? "target" : r.Nearby ? "nearby" : null;
        ImFontPtr small = ImGuiFonts.Get(UiFont.Ui11), font = ImGuiFonts.Get(r.Targeted ? UiFont.UiBold14 : UiFont.Ui14);
        float chipW = 0;
        if (chip != null)
        {
            ImGuiNET.ImGui.PushFont(small);
            chipW = ChipWidth(chip);
            ImGuiNET.ImGui.PopFont();
        }
        // The weapons-used caret takes the cell's first CaretW; the name follows it.
        WeaponUseCaret(r, new Vector2(p.X + ColX[ColMonster], p.Y + (h - WeaponUseCaretH) * 0.5f));
        float x = p.X + ColX[ColMonster] + WeaponUseCaretW, room = ColD[ColMonster] - WeaponUseCaretW - (chip != null ? chipW + 8 : 0);
        ImGuiNET.ImGui.PushFont(font);
        if (chip != null && ImGuiNET.ImGui.CalcTextSize(t.NameShown).X > room)
        {
            chip = null;
            room = ColD[ColMonster] - WeaponUseCaretW;
        }
        float nameW = Math.Min(room, ImGuiNET.ImGui.CalcTextSize(Fit(t.NameShown, room)).X);
        ImGuiNET.ImGui.PopFont();
        if (NameLink("##name", t.NameShown, new Vector2(x, p.Y), room, h, t.Custom ? Gold : FullText, font))
            DamageDetailFace.Show(r.Wcid, r.Name);
        if (ImGuiNET.ImGui.IsItemHovered()) SafeImGui.SetItemTooltipEscaped(t.NameTip ??= SafeImGui.Escape(NameTipFor(r)));
        if (chip == null) return;
        ImGuiNET.ImGui.PushFont(small);
        Chip(new Vector2(x + nameW + 8, p.Y + (h - ChipH) * 0.5f), chipW, chip,
            r.Targeted ? NamedText : NearbyText, r.Targeted ? TargetChipFill : NearbyChipFill);
        ImGuiNET.ImGui.PopFont();
    }

    private static string NameTipFor(DamageRow r)
    {
        var inv = CultureInfo.InvariantCulture;
        const string DetailTip = "Details: weaknesses, accuracy, damage, summons, damage taken and spell settings (wcid ";
        string wcid = r.Wcid.ToString(inv);
        // Monsters of one name with several weenies (retail has five Rampagers) are one row.
        string details = r.Wcids.Length > 1
            ? r.Wcids.Length.ToString(inv) + " kinds of " + r.Name + ": wcids " + string.Join(", ", r.Wcids) + ".\n"
                + "Kills and fights are added up; a weapon, offhand, pet or HP set here applies to all of them.\n"
                + DetailTip + wcid + ", the one with the most kills)."
            : r.Name + "\n" + DetailTip + wcid + ").";
        var tiers = new string[r.Tiers.Count];
        for (int i = 0; i < tiers.Length; i++)
        {
            DamageTierStat s = r.Tiers[i];
            tiers[i] = TierLine(DamageSource.FormatTier(s.Tier), s.Elem, s.Kills, s.Crit, s.CritN, s.NonCrit, s.NonCritN,
                CastsPerKill.Text(s.Casts, s.Kills));
        }
        return MonsterFullView.NameTip(details, r.Stats?.Line() ?? "", r.Stats?.Tip() ?? "", tiers);
    }

    /// <summary>The rule the row's other cells read: a tag for its own or a name rule, else "Default".</summary>
    private void RuleCell(RowText t, Vector2 p, float h)
    {
        ImGuiNET.ImGui.SetNextItemAllowOverlap();   // the priority's - / + come over its end
        CellItem("##rule", p, h, ColRule);
        SafeImGui.SetItemTooltipEscaped(t.RuleTip);
        float mark = t.RuleIf ? RuleIfW : 0;
        float end;
        if (t.RuleTone is not (Tone.Own or Tone.Named))
        {
            string word = Fit(t.RuleName, ColD[ColRule] - mark);
            CellText(p, h, ColRule, word, InheritedText);
            end = ImGuiNET.ImGui.CalcTextSize(word).X;
        }
        else
        {
            ImGuiNET.ImGui.PushFont(ImGuiFonts.Get(UiFont.Ui11));
            string shown = Fit(t.RuleName, ColD[ColRule] - 12 - mark);
            end = ChipWidth(shown);
            Chip(new Vector2(p.X + ColX[ColRule], p.Y + (h - ChipH) * 0.5f), end, shown,
                ToneColour(t.RuleTone), t.RuleTone == Tone.Own ? OwnChipFill : NamedChipFill);
            ImGuiNET.ImGui.PopFont();
        }
        if (!t.RuleIf) return;
        ImGuiNET.ImGui.PushFont(ImGuiFonts.Get(UiFont.Ui11));
        ImGuiNET.ImGui.GetWindowDrawList().AddText(
            new Vector2(p.X + ColX[ColRule] + end + 5, p.Y + (h - ImGuiNET.ImGui.GetFontSize()) * 0.5f), MutedText, "if");
        ImGuiNET.ImGui.PopFont();
    }

    // The room the Rule column's "if" mark takes after the rule's name.
    private const float RuleIfW = 16;

    // ── Priority ─────────────────────────────────────────────────────────

    private const float StepperW = 76;
    // The row whose - / + show ("default" for the Default line); "" for none.
    private string _prioHot = "";

    /// <summary>
    /// Priority: a number against the column's right edge. Under the pointer, and while its box is
    /// typed in, - / + and the box come up over it (and over the end of the Rule column).
    /// </summary>
    private void PrioCell(string key, string ruleName, RowText t, Vector2 p, float h)
    {
        if (t.Prio == int.MinValue)
        {
            RightText(p, h, ColPrio, Unknown, InheritedText);
            return;
        }
        float right = p.X + ColX[ColPrio] + ColD[ColPrio] + Gap * 0.5f;
        bool shown = _prioHot == key;
        float left = shown ? right - StepperW : p.X + ColX[ColPrio] - Gap * 0.5f;
        bool pointed = ImGuiNET.ImGui.IsWindowHovered(TableHover)
            && ImGuiNET.ImGui.IsMouseHoveringRect(new Vector2(left, p.Y), new Vector2(right, p.Y + h));
        bool typing = _prio.TryGetValue(key, out PrioEdit? box) && box.Active;
        if (!pointed && !typing)
        {
            if (shown) _prioHot = "";
            RightText(p, h, ColPrio, t.PrioText, ToneColour(t.PrioTone));
            return;
        }
        _prioHot = key;
        var at = new Vector2(right - StepperW, p.Y + (h - BoxH) * 0.5f);
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        dl.AddRectFilled(at - new Vector2(2, 1), at + new Vector2(StepperW + 2, BoxH + 1), DefaultFill, 4);
        PrioStepper(key, t.Prio, ToneColour(t.PrioTone), t.PrioTip, at.X, at.Y, StepperW, t.SetPrio ??= PrioritySetterFor(ruleName), BoxH);
    }

    private Action<int> PrioritySetterFor(string name) =>
        value => DamageCommands.Edit(RowTarget(name), r => r.Priority = value, "Priority");

    // ── HP, Weak to ──────────────────────────────────────────────────────

    private void HpCell(DamageRow r, RowText t, Vector2 p, float h)
    {
        if (CellItem("##hpcell", p, h, ColHp)) OpenHpEditor(r, Below(p, h, ColHp));
        bool hot = ImGuiNET.ImGui.IsItemHovered();
        if (hot)
        {
            HotBox(p, h, ColHp, caret: false);
            SafeImGui.SetItemTooltipEscaped(t.HpTip ??= SafeImGui.Escape(MonsterFullView.HpTip(r.Hp, r.HpManual, r.HpEst)));
        }
        RightText(p, h, ColHp, t.Hp, ToneColour(t.HpTone));
    }

    private void WeakCell(DamageRow r, RowText t, Vector2 p, float h)
    {
        if (t.WeakTop.Length == 0)
        {
            CellText(p, h, ColWeak, Unknown, InheritedText);
            return;
        }
        CellText(p, h, ColWeak, Fit(t.WeakTop, ColD[ColWeak]), FullText);
        CellItem("##weak", p, h, ColWeak);
        if (ImGuiNET.ImGui.IsItemHovered()) SafeImGui.SetItemTooltipEscaped(t.WeakTip ??= SafeImGui.Escape(WeakTipFor(r)));
    }

    private static string WeakTipFor(DamageRow r) => MonsterFullView.WeakTip(r.Weak, r.WeakSrc, r.WeakSamples);

    private static string SecTipFor(DamageRow r) =>
        (r.SecKill > 0 ? r.SecKill.ToString("0.0", CultureInfo.InvariantCulture) + " s from engaging to the kill (average of timed kills)."
            : "No timed kills yet.")
        + (r.HitRate >= 0 ? "\nHits: " + (r.HitRate * 100).ToString("0", CultureInfo.InvariantCulture) + "% of attacks and casts landed." : "");

    // ── A monster's pickers ──────────────────────────────────────────────

    /// <summary>
    /// A monster's Weapon picker. On a row a name rule covers (the monster has no rule of its own,
    /// 2026-12-08) it asks first: this monster only (its pick, by wcid, as before) or the rule's weapon
    /// (MonsterRule.WeaponId: every monster the rule covers; this row's own pick goes, so the rule's
    /// applies here too). The Simple view sets a rule's weapon the same way.
    /// </summary>
    private void OpenRowWeaponPicker(DamageRow r, Vector2 at)
    {
        uint wcid = r.Wcid, picked = r.AssignedWid;
        if (_rules != null && Applying(r.Name) is { Origin: MonsterRuleLogic.RuleOrigin.NameRule } covered)
        {
            Rule cover = covered.Rule;
            MonsterSimpleView.RuleTarget rule = MonsterSimpleView.RuleTarget.Listed(MonsterSimpleView.KeyOf(_rules.Parsed.Rules, cover));
            uint ruleWid = unchecked((uint)cover.WeaponId);
            _pickItems.Clear();
            _pickItems.Add((1, "This monster only"));
            _pickItems.Add((2, "Rule '" + Trunc(cover.Name, 18) + "' (all matches)"));
            OpenPicker(at, 0, scope =>
            {
                if (scope == 1) OpenMonsterWeaponPicker(wcid, picked, at);
                else if (scope == 2) OpenCoverWeaponPicker(rule, ruleWid, wcid, picked, at);
            });
            return;
        }
        OpenMonsterWeaponPicker(wcid, picked, at);
    }

    /// <summary>The weapon picked for one monster (the Damage tab's pick, by wcid).</summary>
    private void OpenMonsterWeaponPicker(uint wcid, uint selected, Vector2 at)
    {
        _pickItems.Clear();
        _pickItems.Add((0, "Auto"));
        _pickItems.AddRange(_view!.MainHandChoices);
        OpenPicker(at, selected, id => DamageCommands.SetWeapon(wcid, id));
    }

    /// <summary>The weapon of the name rule covering a monster, for every monster it covers; the
    /// monster's own pick (<paramref name="picked"/>) is dropped so the rule's applies to it too.</summary>
    private void OpenCoverWeaponPicker(MonsterSimpleView.RuleTarget rule, uint selected, uint wcid, uint picked, Vector2 at)
    {
        _pickItems.Clear();
        _pickItems.Add((0, "Default's weapon"));
        _pickItems.AddRange(_view!.MainHandChoices);
        OpenPicker(at, selected, id =>
        {
            DamageCommands.SetRuleWeapon(rule, id);
            if (picked != 0) DamageCommands.SetWeapon(wcid, 0);
        });
    }

    /// <summary>The Element cell (2026-12-08): the Damage type the monster's rules give it, coloured by
    /// where that comes from; a click picks it.</summary>
    private void ElementCell(string name, bool isDefault, RowText t, Vector2 p, float h)
    {
        if (PickCell("##elem", t.Element, isDefault ? FullText : ToneColour(t.ElementTone), p, h, ColElement))
            OpenElementPicker(name, isDefault, t.Element, Below(p, h, ColElement));
        SafeImGui.SetItemTooltipEscaped(t.ElementTip);
    }

    /// <summary>
    /// The Element picker: the Damage type goes in the rule the row's cells show when it is the
    /// monster's own (or the DEFAULT line), else in a rule of its own, made as a copy of the rule it
    /// follows (MonsterRuleLogic.EnsureOwnRule), so its other settings stay. Picking what a monster
    /// without a rule of its own already has makes no rule.
    /// </summary>
    private void OpenElementPicker(string name, bool isDefault, string shown, Vector2 at)
    {
        if (_rules == null || _rules.Parsed.Rules.Count == 0) return;
        string[] choices = DamageCommands.DamageTypes;
        _pickItems.Clear();
        for (int i = 0; i < choices.Length; i++) _pickItems.Add(((uint)i, choices[i]));
        int cur = Math.Max(0, Array.FindIndex(choices, v => v.Equals(shown, StringComparison.OrdinalIgnoreCase)));
        bool hasOwn = isDefault || Applying(name)?.Origin == MonsterRuleLogic.RuleOrigin.Own;
        MonsterSimpleView.RuleTarget target = RowTarget(name);
        OpenPicker(at, (uint)cur, id =>
        {
            string pick = choices[Math.Min((int)id, choices.Length - 1)];
            if (!hasOwn && pick.Equals(shown, StringComparison.OrdinalIgnoreCase)) return;
            DamageCommands.Edit(target, r => r.DamageType = pick, "DamageType");
        });
    }

    private void OpenRowPetPicker(DamageRow r, Vector2 at)
    {
        List<(string Key, string Name)> pets = _view!.PetChoices;
        _pickItems.Clear();
        uint sel = 0;
        for (int i = 0; i < pets.Count; i++)
        {
            _pickItems.Add(((uint)i, pets[i].Name));
            if (pets[i].Key == r.Pet) sel = (uint)i;
        }
        uint wcid = r.Wcid;
        OpenPicker(at, sel, i =>
        {
            if (i < pets.Count) DamageCommands.SetPet(wcid, pets[(int)i].Key);
        });
    }

    /// <summary>The Prefer cell: Auto, Melee, Missile, War Magic or Void Magic for a monster's rule (or the Default line's).</summary>
    private void PreferCell(string name, bool isDefault, RowText t, Vector2 p, float h)
    {
        if (PickCell("##pref", t.Prefer, ToneColour(t.PreferTone), p, h, ColPrefer)) OpenPreferPicker(name, isDefault, Below(p, h, ColPrefer));
        SafeImGui.SetItemTooltipEscaped(t.PreferTip);
    }

    private void OpenPreferPicker(string name, bool isDefault, Vector2 at)
    {
        string[] choices = DamageCommands.PreferredDamages;
        _pickItems.Clear();
        for (int i = 0; i < choices.Length; i++) _pickItems.Add(((uint)i, choices[i]));
        // The picker marks what the monster's own rule or the name rule covering it sets; a
        // value that only comes from the Default line is "Auto" for the monster.
        MonsterRuleLogic.AppliedRule? applied = Applying(name);
        bool hasOwn = isDefault || applied?.Origin == MonsterRuleLogic.RuleOrigin.Own;
        MonsterRuleLogic.AppliedRule? given = applied is { } shown ? Giving(name, shown, "PreferredDamage") : null;
        string setting = given is { } a && (isDefault || a.Origin != MonsterRuleLogic.RuleOrigin.Default) ? a.Rule.PreferredDamage : "Auto";
        int cur = Math.Max(0, Array.FindIndex(choices, v => v.Equals(setting, StringComparison.OrdinalIgnoreCase)));
        MonsterSimpleView.RuleTarget target = RowTarget(name);
        OpenPicker(at, (uint)cur, id =>
        {
            string pick = choices[Math.Min((int)id, choices.Length - 1)];
            // Auto on a monster with no rule of its own, and no name rule setting a kind, is
            // already what it does: don't make one.
            if (!hasOwn && pick == "Auto" && !MonsterRuleLogic.IsPreferSet(setting)) return;
            DamageCommands.Edit(target, r => r.PreferredDamage = pick, "PreferredDamage");
        });
    }

    // ── Debuffs ──────────────────────────────────────────────────────────

    /// <summary>The applying rule's debuffs as word tags, as many as fit; a click opens the debuff popup.</summary>
    private void DebuffCell(string name, RowText t, Vector2 p, float h)
    {
        bool clicked = CellItem("##debuffs", p, h, ColDebuffs);
        bool hot = ImGuiNET.ImGui.IsItemHovered();
        if (hot)
        {
            HotBox(p, h, ColDebuffs, caret: true);
            SafeImGui.SetItemTooltipEscaped(t.DebuffTip);
        }
        if (t.Applied is not { } applied)
        {
            CellText(p, h, ColDebuffs, Unknown, InheritedText);
            return;
        }
        if (clicked) OpenDebuffs(name, MonsterInherit.Effective(_rules!.Parsed.Rules, name, applied.Rule), Below(p, h, ColDebuffs));
        float room = ColD[ColDebuffs] - (hot ? 10 : 0);
        if (t.Debuffs.Length == 0)
        {
            CellText(p, h, ColDebuffs, Fit("No debuffs", room), ToneColour(t.DebuffTone));
            return;
        }
        WordTags(t.Debuffs, new Vector2(p.X + ColX[ColDebuffs], p.Y + (h - ChipH) * 0.5f), room, t.DebuffTone, t.DebuffTones);
    }

    private static uint ChipColour(Tone tone) => tone == Tone.Plain ? ChipText : ToneColour(tone);

    private static uint ChipBack(Tone tone) => tone == Tone.Own ? OwnChipFill : tone == Tone.Named ? NamedChipFill : ChipFill;

    /// <summary>Words (debuffs, spell shapes) as tags, as many as fit: all in <paramref name="tone"/>,
    /// or each in its own of <paramref name="tones"/>.</summary>
    private static void WordTags(string[] words, Vector2 at, float room, Tone tone, Tone[]? tones = null)
    {
        ImGuiNET.ImGui.PushFont(ImGuiFonts.Get(UiFont.Ui11));
        Span<float> widths = stackalloc float[words.Length];
        for (int i = 0; i < words.Length; i++) widths[i] = ChipWidth(words[i]);
        int fit = ChipsThatFit(widths, 4, ImGuiNET.ImGui.CalcTextSize("…").X, room);
        for (int i = 0; i < fit; i++)
        {
            Tone of = tones == null ? tone : tones[i];
            Chip(at, widths[i], words[i], ChipColour(of), ChipBack(of));
            at.X += widths[i] + 4;
        }
        if (fit < words.Length)
            ImGuiNET.ImGui.GetWindowDrawList().AddText(at + new Vector2(0, (ChipH - ImGuiNET.ImGui.GetFontSize()) * 0.5f), ChipColour(tone), "…");
        ImGuiNET.ImGui.PopFont();
    }

    private void OpenDebuffs(string name, Rule shown, Vector2 at)
    {
        _debuffFor = name;
        _debuffPos = at;
        WriteUtf8(_customBuf, shown.CustomDebuffs ?? "");
        _debuffShown = null;
        _debuffTyping = false;
        _debuffOpen = true;
    }

    // =====================================================================
    //  The row menu, and the HP editor
    // =====================================================================

    private const float MoreW = 24, MenuW = 220;

    // Whose menu, and what it offers: worked out when it opens, since rows are rebuilt under it.
    private uint _menuWcid;
    private string _menuName = "", _menuRule = "", _menuRuleTip = "", _menuDrops = "";
    private bool _menuHasOwn, _menuOpen;
    private Vector2 _menuPos;

    private void OpenRowMenu(DamageRow r, RowText t, Vector2 at)
    {
        _menuWcid = r.Wcid;
        _menuName = r.Name;
        _menuHasOwn = t.Custom || r.AssignedWid != 0;
        if (_menuHasOwn)
        {
            _menuDrops = ResetText(r, t);
            _menuRule = "Back to " + (_rules == null ? "Default"
                : MonsterRuleLogic.BackTo(MonsterRuleLogic.WithoutOwn(_rules.Parsed.Rules, r.Name)));
            _menuRuleTip = _menuDrops + "\nClick to do it (asks first).";
        }
        else
        {
            _menuRule = "Give its own rule";
            _menuRuleTip = FollowingTip(r.Name);
        }
        _menuPos = at;
        _menuOpen = true;
    }

    private void RowMenu()
    {
        if (_menuOpen)
        {
            _menuOpen = false;
            Vector2 display = ImGuiNET.ImGui.GetIO().DisplaySize;
            ImGuiNET.ImGui.SetNextWindowPos(new Vector2(Math.Clamp(_menuPos.X, 0, Math.Max(0, display.X - MenuW)),
                Math.Clamp(_menuPos.Y, 0, Math.Max(0, display.Y - 3 * MenuItemH - 8))));
            ImGuiNET.ImGui.OpenPopup("##dmg_row");
        }
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.PopupBg, PickerBg);
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Border, Teal);
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(0, 1));       // between the items
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.PopupRounding, 4f);                   // these two: the window's, at its Begin
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(2, 2));
        ImGuiNET.ImGui.SetNextWindowSize(new Vector2(MenuW, 0));
        bool open = ImGuiNET.ImGui.BeginPopup("##dmg_row");
        ImGuiNET.ImGui.PopStyleVar(2);
        ImGuiNET.ImGui.PopStyleColor(2);
        if (open)
        {
            _tablePopupOpen = true;
            ImGuiNET.ImGui.PushFont(ImGuiFonts.Get(UiFont.Ui14));
            if (MenuItem("##m_details", "Details", "Weaknesses, accuracy, damage, summons, damage taken and spell settings."))
                DamageDetailFace.Show(_menuWcid, _menuName);
            if (MenuItem("##m_rule", _menuRule, _menuRuleTip)) MenuRule();
            if (MenuItem("##m_remove", "Remove monster", "Delete it from this list (asks first)."))
            {
                _removeWcid = _menuWcid;
                _removeName = _menuName;
                _removeOpen = true;
            }
            ImGuiNET.ImGui.PopFont();
            ImGuiNET.ImGui.EndPopup();
        }
        ImGuiNET.ImGui.PopStyleVar();
    }

    private void MenuRule()
    {
        if (!_menuHasOwn)
        {
            DamageCommands.MakeOwnRule(_menuName);
            return;
        }
        _dropWcid = _menuWcid;
        _dropName = _menuName;
        _dropText = _menuDrops;
        _dropPick = true;
        _dropOpen = true;
    }

    private const float MenuItemH = 26;

    private bool MenuItem(string id, string label, string tip)
    {
        Vector2 p = ImGuiNET.ImGui.GetCursorScreenPos();
        float w = ImGuiNET.ImGui.GetContentRegionAvail().X;
        bool clicked = ImGuiNET.ImGui.InvisibleButton(id, new Vector2(w, MenuItemH));
        bool hot = ImGuiNET.ImGui.IsItemHovered();
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        if (hot) dl.AddRectFilled(p, p + new Vector2(w, MenuItemH), FieldFill, 3);
        dl.AddText(new Vector2(p.X + 8, TextY(p.Y, MenuItemH)), FullText, Fit(label, w - 16));
        if (hot) SafeImGui.SetItemTooltip(tip);
        if (clicked) ImGuiNET.ImGui.CloseCurrentPopup();
        return clicked;
    }

    // The HP editor: whose, and what is typed.
    private uint _hpWcid;
    private string _hpTitle = "", _hpNote = "";
    private bool _hpManual, _hpOpen;
    private Vector2 _hpPos;
    private readonly byte[] _hpBuf = new byte[16];

    private void OpenHpEditor(DamageRow r, Vector2 at)
    {
        _hpWcid = r.Wcid;
        _hpTitle = "Max HP · " + r.Name;
        _hpManual = r.HpManual;
        _hpNote = r.HpManual ? "Set by you. Use learned goes back to what the game says."
            : r.HpEst ? "An estimate: tier 0's HP plus this tier's scaling."
            : r.Hp > 0 ? "As learned. A number you set is kept instead."
            : "Not known yet.";
        WriteUtf8(_hpBuf, r.Hp > 0 ? r.Hp.ToString(CultureInfo.InvariantCulture) : "");
        _hpPos = at;
        _hpOpen = true;
    }

    private void HpEditor()
    {
        const float width = 240;
        if (_hpOpen)
        {
            _hpOpen = false;
            Vector2 display = ImGuiNET.ImGui.GetIO().DisplaySize;
            ImGuiNET.ImGui.SetNextWindowPos(new Vector2(Math.Clamp(_hpPos.X, 0, Math.Max(0, display.X - width)),
                Math.Clamp(_hpPos.Y, 0, Math.Max(0, display.Y - 130))));
            ImGuiNET.ImGui.OpenPopup("##dmg_hp");
        }
        if (!BeginAskPopup("##dmg_hp", width)) return;
        _tablePopupOpen = true;
        float w = ImGuiNET.ImGui.GetContentRegionAvail().X;
        ImGuiNET.ImGui.PushTextWrapPos(0);
        SafeImGui.TextColored(RynthTheme.VecOf(RynthTheme.Text), _hpTitle);
        ImGuiNET.ImGui.PopTextWrapPos();
        if (ImGuiNET.ImGui.IsWindowAppearing()) ImGuiNET.ImGui.SetKeyboardFocusHere();
        ImGuiNET.ImGui.SetNextItemWidth(w);
        bool enter = ImGuiNET.ImGui.InputText("##hp", _hpBuf, (uint)_hpBuf.Length,
            ImGuiInputTextFlags.CharsDecimal | ImGuiInputTextFlags.EnterReturnsTrue | ImGuiInputTextFlags.AutoSelectAll);
        ImGuiNET.ImGui.PushTextWrapPos(0);
        SafeImGui.TextColored(RynthTheme.VecOf(RynthTheme.MuteAlt), _hpNote);
        ImGuiNET.ImGui.PopTextWrapPos();
        ImGuiNET.ImGui.Dummy(new Vector2(0, 2));
        Vector2 p = ImGuiNET.ImGui.GetCursorScreenPos();
        if (Button("##hp_learned", "Use learned", new Vector2(p.X, p.Y), new Vector2(92, 24), White, EntryBg, EntryBorder, enabled: _hpManual))
        {
            DamageCommands.SetHp(_hpWcid, 0);
            ImGuiNET.ImGui.CloseCurrentPopup();
        }
        if (Button("##hp_set", "Set", new Vector2(p.X + w - 64, p.Y), new Vector2(64, 24), Teal, EntryBg, Teal) | enter)
            SetTypedHp();
        ImGuiNET.ImGui.SetCursorScreenPos(new Vector2(p.X, p.Y + 24));
        ImGuiNET.ImGui.Dummy(new Vector2(0, 0));
        ImGuiNET.ImGui.EndPopup();
    }

    /// <summary>An empty box goes back to the learned HP; a number above 0 is kept for the monster;
    /// anything else leaves the editor open.</summary>
    private void SetTypedHp()
    {
        string typed = Utf8(_hpBuf).Trim();
        if (typed.Length == 0) DamageCommands.SetHp(_hpWcid, 0);
        else if (int.TryParse(typed, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) && v > 0)
            DamageCommands.SetHp(_hpWcid, v);
        else return;
        ImGuiNET.ImGui.CloseCurrentPopup();
    }

    // =====================================================================
    //  The footer
    // =====================================================================

    private const string FootHint = "Click a cell to change it · click a name for details";

    private static void FullFooter(float left, float y, float right) =>
        KeyFooter(left, y, right, "", "set on this monster", "from a name rule", "follows Default", FootHint);

    /// <summary>The line under either view: <paramref name="lead"/>, what the three value colours mean
    /// (an empty word leaves its colour out) and, where there is room, a hint at the right.</summary>
    private static void KeyFooter(float left, float y, float right, string lead, string own, string named, string inherited, string hint)
    {
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        dl.AddRectFilled(new Vector2(left, y), new Vector2(right, y + FootH), HeadFill);
        dl.AddLine(new Vector2(left, y), new Vector2(right, y), HeadLine);
        float x = left + Pad;
        if (lead.Length > 0)
        {
            dl.AddText(new Vector2(x, TextY(y, FootH)), MutedText, lead);
            x += ImGuiNET.ImGui.CalcTextSize(lead).X + 16;
        }
        KeyWord(ref x, y, own, Gold);
        KeyWord(ref x, y, named, NamedText);
        KeyWord(ref x, y, inherited, InheritedText);
        // The panel's resize grip is in the body's bottom right corner.
        float hx = right - Pad - ImGuiPanelHost.BodyGripReserve - ImGuiNET.ImGui.CalcTextSize(hint).X;
        if (hx > x) dl.AddText(new Vector2(hx, TextY(y, FootH)), MutedText, hint);
    }

    private static void KeyWord(ref float x, float y, string word, uint colour)
    {
        if (word.Length == 0) return;
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        dl.AddRectFilled(new Vector2(x, y + FootH * 0.5f - 4), new Vector2(x + 8, y + FootH * 0.5f + 4), colour, 2);
        dl.AddText(new Vector2(x + 14, TextY(y, FootH)), MutedText, word);
        x += 14 + ImGuiNET.ImGui.CalcTextSize(word).X + 16;
    }
}
