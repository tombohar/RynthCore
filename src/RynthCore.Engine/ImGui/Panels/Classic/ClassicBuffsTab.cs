// ============================================================================
//  RynthCore.Engine - ImGui/Panels/Classic/ClassicBuffsTab.cs
//  The Classic look's Buffs tab (2026-12-11 rebuild). The layout is the old
//  VTank-style one, as OpenAC MossTank lays it out: lists side by side, each
//  with its buttons under it. Only the layout was taken (MossTank's markup is
//  GPL: nothing of it was copied); every control is RynthAi's own, in the
//  Rynth colours:
//
//    top     Buffing on/off, the buff profile (RynthAi's Spells window builds
//            them; the Spells plate opens it)
//    left    one list, three views picked on its title row:
//              On you now: every spell on you with its icon and time left,
//                soonest first, harmful ones on top in red; Rebuff all / Cancel
//              Extra Buff Spells (2026-12-12): buff families RynthAi casts on
//                top of the buff list (its ExtraBuffSpellIds)
//              Blacklisted Families (2026-12-12): buff families RynthAi never
//                casts (its BlacklistedBuffFamilies)
//            The two MossTank lists sit in one place rather than side by side:
//            the window is 588 px wide by default. Add... turns the list into a
//            picker (a search box over every buff family in the client's spell
//            table); a row click selects, Remove takes the selected one off.
//    right   the protections and banes RynthAi lets you skip (its
//            DisabledBuffs, the Settings panel's Buffing ticks): unticked is
//            skipped; "Left out" lists in chat what RynthAi leaves out
//
//  The On you now list is the engine's player enchantment snapshot
//  (EnchantmentHooks.CopyPlayerStatMods: refreshed by the main thread every
//  250 ms, read here four times a second); names, icons and buff families come
//  from the client's spell table (PortalSpellTable), the icons drawn by
//  RetailSprites. AC's render thread only.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;
using ImGuiNET;
using RynthCore.Engine.Compatibility;
using RynthCore.Engine.ImGuiBackend.Hud;
using RynthCore.Engine.UI;
using RynthCore.Engine.UI.Data;
using static RynthCore.Engine.ImGuiBackend.Panels.Classic.ClassicKit;

namespace RynthCore.Engine.ImGuiBackend.Panels.Classic;

internal sealed class ClassicBuffsTab : IClassicTab
{
    public string Name => "Buffs";

    private const int MaxEnch = 256;
    private int VisibleRows = 12;   // the rows that fit the window (ClassicKit.ListRows), set each frame
    private const double NoEnd = 1e12;

    private sealed class Line
    {
        public uint SpellId;
        public string Name = "";
        public double Expiry;
        public bool Harmful;
        public string Left = "";
        public uint LeftColor;
    }

    private readonly uint[] _ids = new uint[MaxEnch], _types = new uint[MaxEnch], _keys = new uint[MaxEnch], _cats = new uint[MaxEnch];
    private readonly double[] _exp = new double[MaxEnch];
    private readonly float[] _vals = new float[MaxEnch];
    private readonly List<Line> _lines = new();
    private readonly Dictionary<uint, Line> _byId = new();
    private long _nextRead, _nextText;
    private bool _valid;
    private int _first, _soon;
    private float _grab;
    private string _soonest = "";

    private const float RowH = 17, SkipRowH = 15, TitleH = 17, SkipW = 224, Gap = 8, ButtonH = 20;

    private readonly ClassicSettings _settings = new();

    // ── The left list's views ──
    private enum View { OnYou, Extra, Black }
    private static readonly string[] ViewLabels = { "On you now", "Extra Buff Spells", "Blacklisted Families" };
    private View _view;

    /// <summary>One row of Extra Buff Spells or Blacklisted Families: the stored id, its family, name and icon.</summary>
    private readonly struct ListRow
    {
        public readonly int Stored;
        public readonly uint Family, Icon;
        public readonly string Name;
        public ListRow(int stored, uint family, string name, uint icon) { Stored = stored; Family = family; Name = name; Icon = icon; }
    }

    private readonly List<ListRow> _rows = new();
    private List<int>? _rowsFor;          // the settings list _rows was built from (lists are replaced, never edited)
    private bool _rowsReady;              // built with the spell table loaded
    private int _sel = -1, _listFirst;
    private float _listGrab;

    // The Add... picker: a search box over every buff family not in the list yet.
    private bool _picking;
    private readonly byte[] _search = new byte[48];
    private readonly byte[] _searchSeen = new byte[48];
    private string _searchText = "";
    private readonly List<BuffFamily> _pick = new();
    private List<int>? _pickFor;
    private bool _pickDirty = true;
    private int _pickCount = -1, _pickFirst;
    private float _pickGrab;

    // The two columns of skippable buffs: (RynthAi's buff name, short label), protections then banes.
    private static readonly (string Buff, string Label)[][] Skippable =
    {
        Array.ConvertAll(SettingsSchema.ProtToggles, t => (t.Buff, t.Label.Replace(" Protection", ""))),
        Array.ConvertAll(SettingsSchema.BaneToggles, t => (t.Buff, t.Label.Replace(" Bane", ""))),
    };
    private static readonly string[] SkipHeads = { "Protections", "Banes" };

    public void Shown()
    {
        PortalSpellTable.EnsureLoadQueued();
        _nextRead = _nextText = 0;
        _settings.Subscribe();
    }

    public void Hidden() => _settings.Unsubscribe();

    public float Draw(ClassicContext ctx, Vector2 o, float w)
    {
        Refresh();
        _settings.Sync();
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        RynthAiSnapshot raw = ctx.Raw;
        float y = o.Y;
        float skipW = Px(SkipW), leftW = w - skipW - Px(Gap);

        // ── Top: Buffing, the profile ──
        {
            float rowH = Px(22), labelW = Px(46), gemW = Px(80);
            bool on = raw.BuffingEnabled;
            if (Gem("##cb_on", "Buffing", new Vector2(o.X, y + (rowH - Px(18)) * 0.5f), gemW, on))
                RynthAiCommands.SetSubsystemEnabled(1, !on);
            SafeImGui.SetItemTooltip(on ? "Buffing on. Click to turn it off." : "Buffing off. Click to turn it on.");
            TextMid(dl, o.X + gemW + Px(3), y, rowH, "Profile", Text);
            var ddPos = new Vector2(o.X + gemW + labelW + Px(6), y + (rowH - Px(19)) * 0.5f);
            float ddW = leftW - gemW - labelW - Px(6) - Px(52);
            string[] profiles = raw.BuffProfiles;
            if (Dropdown("##cb_profile", ctx.View?.BuffText ?? "Built-in", ddPos, ddW, ctx.Popup.IsOpen) && profiles.Length > 0)
                ctx.Popup.Open(ddPos + new Vector2(0, Px(19)), ddW, profiles, raw.SelectedBuffIdx, i => RynthAiCommands.SelectProfile(4, i));
            SafeImGui.SetItemTooltip(profiles.Length > 0 ? "The buff profile buffing uses" : "Buff profiles need RynthAi 0.5.31 or newer");
            if (Plate("##cb_spells", "Spells", new Vector2(o.X + leftW - Px(46), y + (rowH - Px(17)) * 0.5f)))
                RynthAiCommands.ApplyRemoteCommand("spells", "toggle");
            SafeImGui.SetItemTooltip("RynthAi Spells: browse the spell list and build buff profiles.");
        }
        float top0 = y;
        y += Px(22 + 4);

        // ── Left: one list, three views ──
        float bottom = DrawLeft(dl, new Vector2(o.X, y), leftW);

        // ── Right: the buffs RynthAi lets you skip ──
        {
            float x = o.X + leftW + Px(Gap), ty = top0, sh = Px(SkipRowH);
            TextMid(dl, x + Px(3), ty, Px(TitleH), "Buffs to cast", Text);
            if (Plate("##cb_leftout", "Left out", new Vector2(x + skipW - Px(46), ty)))
                RynthAiCommands.ApplyRemoteCommand("sendchat", "/ra buff skipped");
            SafeImGui.SetItemTooltip("List in chat the buffs RynthAi leaves out because this character can't use them (/ra buff skipped).");
            float top = ty + Px(TitleH + 3);
            int rows = Math.Max(Skippable[0].Length, Skippable[1].Length);
            float listH = sh * (rows + 1), colW = skipW / 2;
            dl.AddRectFilled(new Vector2(x, top), new Vector2(x + skipW, top + listH), ListBg);
            RynthAiSettings? s = _settings.Data;
            for (int c = 0; c < 2; c++)
            {
                float cx = x + c * colW;
                TextMid(dl, cx + Px(5), top, sh, SkipHeads[c], Dim, 10);
                for (int r = 0; r < Skippable[c].Length; r++)
                {
                    (string buff, string label) = Skippable[c][r];
                    var p = new Vector2(cx, top + (r + 1) * sh);
                    if (s == null)
                    {
                        GemPicture(dl, new Vector2(p.X + Px(3), p.Y + (sh - Px(13)) * 0.5f), false);
                        TextClip(dl, p.X + Px(21), p.Y, sh, p.X + colW, label, Faint);
                        continue;
                    }
                    bool on = SettingsSchema.BuffOn(s, buff);
                    if (Gem("##cb_skip" + c + "_" + r, label, p, colW - Px(2), on, SkipRowH))
                        _settings.Edit(d => SettingsSchema.SetBuffOn(d, buff, !on));
                    if (ImGuiNET.ImGui.IsItemHovered())
                        SafeImGui.SetItemTooltip(buff + (on ? ": cast in the buff cycle. Click to skip it." : ": skipped, never cast or waited on. Click to cast it again."));
                }
            }
            if (s == null) TextRight(dl, x + skipW - Px(5), top, sh, "waiting for RynthAi", Faint, 10);
            bottom = Math.Max(bottom, top + listH);
        }
        return bottom - o.Y;
    }

    // ── The left list ───────────────────────────────────────────────────

    /// <summary>The view tabs, then the open view's list and buttons. Returns the bottom (screen y).</summary>
    private float DrawLeft(ImDrawListPtr dl, Vector2 o, float leftW)
    {
        float th = Px(TitleH), x = o.X;
        for (int i = 0; i < ViewLabels.Length; i++)
        {
            float tw = TabWidth(ViewLabels[i]);
            if (Tab("##cb_view" + i, ViewLabels[i], new Vector2(x, o.Y), tw, th, _view == (View)i) && _view != (View)i)
            {
                _view = (View)i;
                _picking = false;
                _sel = -1;
                _listFirst = 0;
            }
            SafeImGui.SetItemTooltip(i switch
            {
                0 => "The spells on you now, with the time each has left.",
                1 => "Extra Buff Spells: buffs RynthAi casts on top of the buff list or profile, each at the best level you know.",
                _ => "Blacklisted Buff Families: buffs RynthAi never casts or waits on, whatever the buff list or profile says.",
            });
            x += tw;
        }
        float rightRoom = o.X + leftW - x - Px(8);
        float top = o.Y + th + Px(2);
        return _view == View.OnYou ? DrawOnYou(dl, o, top, leftW, rightRoom) : DrawFamilies(dl, o, top, leftW, rightRoom, _view == View.Black);
    }

    private float DrawOnYou(ImDrawListPtr dl, Vector2 o, float top, float leftW, float rightRoom)
    {
        float rh = Px(RowH);
        int harmful = 0;
        foreach (Line l in _lines) if (l.Harmful) harmful++;
        string right = !_valid ? "not in game" : _lines.Count == 0 ? "none"
            : $"{_lines.Count - harmful} buffs" + (harmful > 0 ? $" · {harmful} harmful" : "") + (_soon > 0 ? $" · {_soon} ending soon" : "");
        if (Measure(right, 10).X <= rightRoom) TextRight(dl, o.X + leftW, o.Y, Px(TitleH), right, Dim, 10);
        float listW = leftW - Px(16);
        VisibleRows = ListRows(top, Px(6 + ButtonH), rh);
        float listH = rh * VisibleRows;
        var listMin = new Vector2(o.X, top);
        dl.AddRectFilled(listMin, listMin + new Vector2(listW, listH), ListBg);
        _first = Wheel(listMin, listMin + new Vector2(leftW, listH), _first, _lines.Count, VisibleRows);
        for (int r = 0; r < VisibleRows && _first + r < _lines.Count; r++)
        {
            Line l = _lines[_first + r];
            var p = new Vector2(o.X, top + r * rh);
            if (((_first + r) & 1) == 1) dl.AddRectFilled(p, p + new Vector2(listW, rh), Bg(AltRow));
            SpellIcon(dl, p, rh, l.SpellId, l.Harmful ? Down : GoldDim);
            float tw = Px(60);
            TextClip(dl, p.X + Px(23), p.Y, rh, p.X + listW - tw, l.Name, l.Harmful ? Down : White, 10);
            TextRight(dl, p.X + listW - Px(4), p.Y, rh, l.Left, l.LeftColor, 10);
        }
        if (_lines.Count == 0)
            TextMid(dl, o.X + Px(6), top, rh, _valid ? "No spells on you." : "Log in to see your buffs.", Dim, 10);
        _first = Scrollbar("##cb_sb", new Vector2(o.X + listW, top), listH, _lines.Count, VisibleRows, _first, ref _grab);

        float by = top + listH + Px(6), bw = Math.Min(Px(120), (leftW - Px(6)) * 0.55f);
        if (Button("##cb_rebuff", "Rebuff all", new Vector2(o.X, by), bw, ButtonColor.Blue, h: ButtonH))
            RynthAiCommands.ForceRebuff();
        SafeImGui.SetItemTooltip("Force rebuff: recast every buff in the profile now.");
        if (Button("##cb_cancel", "Cancel", new Vector2(o.X + bw + Px(6), by), Math.Min(Px(96), leftW - bw - Px(6)), ButtonColor.Red, h: ButtonH))
            RynthAiCommands.CancelForceRebuff();
        SafeImGui.SetItemTooltip("Cancel a force rebuff");
        return by + Px(ButtonH);
    }

    /// <summary>Extra Buff Spells (<paramref name="black"/> false) or Blacklisted Families: the list, or the Add... picker.</summary>
    private float DrawFamilies(ImDrawListPtr dl, Vector2 o, float top, float leftW, float rightRoom, bool black)
    {
        float rh = Px(RowH), listW = leftW - Px(16);
        RynthAiSettings? s = _settings.Data;
        List<int>? stored = s == null ? null : black ? s.BlacklistedBuffFamilies : s.ExtraBuffSpellIds;
        bool editable = stored != null;
        if (!editable) _picking = false;
        BuildRows(stored, black);

        string right = s == null ? "waiting for RynthAi" : !editable ? "needs a newer RynthAi"
            : _picking ? (PortalSpellTable.Ready ? $"{_pick.Count} to pick from" : "reading spells")
            : _rows.Count == 1 ? "1 family" : $"{_rows.Count} families";
        if (Measure(right, 10).X <= rightRoom) TextRight(dl, o.X + leftW, o.Y, Px(TitleH), right, editable ? Dim : Faint, 10);

        float by;
        if (_picking)
        {
            // Search box on top, the families under it.
            float fh = Px(18);
            TextField("##cb_search", _search, new Vector2(o.X, top), listW, fh, "Search buff families", out _);
            UpdateSearch();
            BuildPick(stored!, black);
            float lt = top + fh + Px(3);
            int rows = ListRows(lt, Px(6 + ButtonH), rh);
            float listH = rh * rows;
            var listMin = new Vector2(o.X, lt);
            dl.AddRectFilled(listMin, listMin + new Vector2(listW, listH), ListBg);
            _pickFirst = Wheel(listMin, listMin + new Vector2(leftW, listH), _pickFirst, _pick.Count, rows);
            for (int r = 0; r < rows && _pickFirst + r < _pick.Count; r++)
            {
                int i = _pickFirst + r;
                BuffFamily f = _pick[i];
                var p = new Vector2(o.X, lt + r * rh);
                ImGuiNET.ImGui.SetCursorScreenPos(p);
                bool clicked = ImGuiNET.ImGui.InvisibleButton("##cb_pick" + i, new Vector2(listW, rh));
                bool hot = ImGuiNET.ImGui.IsItemHovered();
                if (hot) dl.AddRectFilled(p, p + new Vector2(listW, rh), Hover);
                else if ((i & 1) == 1) dl.AddRectFilled(p, p + new Vector2(listW, rh), Bg(AltRow));
                SpellIcon(dl, p, rh, f.SpellId, GoldDim);
                TextClip(dl, p.X + Px(23), p.Y, rh, p.X + listW - Px(4), f.Name, White, 10);
                if (hot) SafeImGui.SetItemTooltip(black ? "Click to blacklist it: RynthAi never casts it." : "Click to add it: RynthAi casts it at the best level you know.");
                if (clicked) Add(f, black);
            }
            if (_pick.Count == 0)
                TextMid(dl, o.X + Px(6), lt, rh, !PortalSpellTable.Ready ? "Reading the client's spell table..." : _searchText.Length > 0 ? "No buff family matches." : "Every buff family is in the list.", Dim, 10);
            _pickFirst = Scrollbar("##cb_picksb", new Vector2(o.X + listW, lt), listH, _pick.Count, rows, _pickFirst, ref _pickGrab);

            by = lt + listH + Px(6);
            if (Button("##cb_done", "Done", new Vector2(o.X, by), Math.Min(Px(96), leftW), ButtonColor.Blue, h: ButtonH))
                _picking = false;
            SafeImGui.SetItemTooltip("Close the picker: back to the list.");
            return by + Px(ButtonH);
        }

        int visible = ListRows(top, Px(6 + ButtonH), rh);
        float h = rh * visible;
        var min = new Vector2(o.X, top);
        dl.AddRectFilled(min, min + new Vector2(listW, h), ListBg);
        if (_sel >= _rows.Count) _sel = -1;
        _listFirst = Wheel(min, min + new Vector2(leftW, h), _listFirst, _rows.Count, visible);
        for (int r = 0; r < visible && _listFirst + r < _rows.Count; r++)
        {
            int i = _listFirst + r;
            ListRow row = _rows[i];
            var p = new Vector2(o.X, top + r * rh);
            ImGuiNET.ImGui.SetCursorScreenPos(p);
            if (ImGuiNET.ImGui.InvisibleButton("##cb_row" + i, new Vector2(listW, rh))) _sel = _sel == i ? -1 : i;
            bool hot = ImGuiNET.ImGui.IsItemHovered();
            if (i == _sel) RowSelected(dl, p, p + new Vector2(listW, rh));
            else if (hot) dl.AddRectFilled(p, p + new Vector2(listW, rh), Hover);
            else if ((i & 1) == 1) dl.AddRectFilled(p, p + new Vector2(listW, rh), Bg(AltRow));
            SpellIcon(dl, p, rh, black ? 0 : (uint)row.Stored, black ? Down : GoldDim, row.Icon);
            TextClip(dl, p.X + Px(23), p.Y, rh, p.X + listW - Px(4), row.Name, i == _sel ? Gold : White, 10);
            if (hot) SafeImGui.SetItemTooltip("Click to select it; Remove takes it off the list.");
        }
        if (_rows.Count == 0)
        {
            string hint = s == null ? "Waiting for RynthAi's settings."
                : !editable ? "This list needs a newer RynthAi (2026-12-12)."
                : black ? "Nothing blacklisted. Add... picks a buff RynthAi never casts."
                : "No extra spells. Add... picks a buff to cast on top of the list.";
            TextClip(dl, o.X + Px(6), top, rh, o.X + listW - Px(4), hint, Dim, 10);
        }
        _listFirst = Scrollbar("##cb_listsb", new Vector2(o.X + listW, top), h, _rows.Count, visible, _listFirst, ref _listGrab);

        by = top + h + Px(6);
        float bw = Math.Min(Px(96), (leftW - Px(6)) * 0.5f);
        if (Button("##cb_add", "Add...", new Vector2(o.X, by), bw, ButtonColor.Blue, editable, ButtonH))
        {
            _picking = true;
            _pickDirty = true;
            _pickFirst = 0;
            PortalSpellTable.EnsureLoadQueued();
        }
        SafeImGui.SetItemTooltip(!editable ? "Needs a newer RynthAi (2026-12-12)."
            : black ? "Pick a buff family to blacklist." : "Pick a buff family to cast on top of the buff list.");
        bool canRemove = editable && _sel >= 0 && _sel < _rows.Count;
        if (Button("##cb_remove", "Remove", new Vector2(o.X + bw + Px(6), by), bw, ButtonColor.Red, canRemove, ButtonH) && canRemove)
        {
            Remove(_rows[_sel].Stored, black);
            _sel = -1;
        }
        SafeImGui.SetItemTooltip(canRemove ? "Take the selected one off the list." : "Select a row first.");
        return by + Px(ButtonH);
    }

    /// <summary>A spell's icon in a row's left 15 px square (or <paramref name="icon"/> when given); an outline when there's none.</summary>
    private static void SpellIcon(ImDrawListPtr dl, Vector2 rowPos, float rh, uint spellId, uint outline, uint icon = 0)
    {
        float size = Px(15);
        var ip = new Vector2(rowPos.X + Px(3), rowPos.Y + (rh - size) * 0.5f);
        if ((icon != 0 || PortalSpellTable.TryGetIcon(spellId, out icon)) && RetailSprites.TryGet(icon, out IntPtr tex))
            dl.AddImage(tex, ip, ip + new Vector2(size, size));
        else
            dl.AddRect(ip, ip + new Vector2(size, size), outline);
    }

    // ── The lists' data ─────────────────────────────────────────────────

    /// <summary>The rows for the stored list (rebuilt when RynthAi's list is replaced, or once the spell table loads).</summary>
    private void BuildRows(List<int>? stored, bool black)
    {
        bool ready = PortalSpellTable.Ready;
        if (ReferenceEquals(stored, _rowsFor) && ready == _rowsReady && _rows.Count == (stored?.Count ?? 0)) return;
        _rowsFor = stored;
        _rowsReady = ready;
        _rows.Clear();
        if (stored == null) return;
        foreach (int v in stored)
        {
            if (v <= 0) continue;
            if (black)
            {
                uint fam = (uint)v;
                _rows.Add(PortalSpellTable.TryGetBuffFamily(fam, out BuffFamily f)
                    ? new ListRow(v, fam, f.Name, f.Icon)
                    : new ListRow(v, fam, ready ? $"Family {fam} (not in the spell table)" : $"Family {fam}", 0));
            }
            else
            {
                uint id = (uint)v, fam = PortalSpellTable.BuffFamilyOf(id);
                string name = PortalSpellTable.TryGetBuffFamily(fam, out BuffFamily f) ? f.Name
                    : PortalSpellTable.TryGetName(id, out string n) ? PortalSpellTable.StripLevel(n)
                    : ready ? $"Spell {id} (not in the spell table)" : $"Spell {id}";
                _rows.Add(new ListRow(v, fam, name, 0));
            }
        }
        _pickDirty = true;
    }

    /// <summary>Re-reads the search box when its text changed.</summary>
    private void UpdateSearch()
    {
        if (_search.AsSpan().SequenceEqual(_searchSeen)) return;
        _search.CopyTo(_searchSeen, 0);
        int len = Array.IndexOf(_search, (byte)0);
        if (len < 0) len = _search.Length;
        _searchText = Encoding.UTF8.GetString(_search, 0, len).Trim();
        _pickDirty = true;
        _pickFirst = 0;
    }

    /// <summary>The picker's rows: every buff family matching the search and not in the list yet.</summary>
    private void BuildPick(List<int> stored, bool black)
    {
        var all = PortalSpellTable.BuffFamilies;
        if (!_pickDirty && ReferenceEquals(stored, _pickFor) && all.Count == _pickCount) return;
        _pickDirty = false;
        _pickFor = stored;
        _pickCount = all.Count;
        _pick.Clear();
        foreach (BuffFamily f in all)
        {
            if (_searchText.Length > 0 && f.Name.IndexOf(_searchText, StringComparison.OrdinalIgnoreCase) < 0) continue;
            if (InList(f, black)) continue;
            _pick.Add(f);
        }
        if (_pickFirst > Math.Max(0, _pick.Count - 1)) _pickFirst = 0;
    }

    private bool InList(BuffFamily f, bool black)
    {
        foreach (ListRow r in _rows)
            if (black ? r.Family == f.Family : r.Family == f.Family || r.Stored == (int)f.SpellId) return true;
        return false;
    }

    private void Add(BuffFamily f, bool black)
    {
        int value = black ? (int)f.Family : (int)f.SpellId;
        _settings.Edit(d =>
        {
            List<int>? old = black ? d.BlacklistedBuffFamilies : d.ExtraBuffSpellIds;
            if (old == null) return;   // an older RynthAi: not sent
            var next = new List<int>(old);   // replaced, never edited: the snapshot shares the old list
            if (next.Contains(value)) return;
            next.Add(value);
            if (black) d.BlacklistedBuffFamilies = next;
            else d.ExtraBuffSpellIds = next;
        });
        _pickDirty = true;
    }

    private void Remove(int value, bool black)
    {
        _settings.Edit(d =>
        {
            List<int>? old = black ? d.BlacklistedBuffFamilies : d.ExtraBuffSpellIds;
            if (old == null) return;
            var next = new List<int>(old);
            next.RemoveAll(v => v == value);
            if (black) d.BlacklistedBuffFamilies = next;
            else d.ExtraBuffSpellIds = next;
        });
    }

    // ── On you now: data ────────────────────────────────────────────────

    private void Refresh()
    {
        long now = Environment.TickCount64;
        if (now >= _nextRead)
        {
            _nextRead = now + 250;
            int n = EnchantmentHooks.CopyPlayerStatMods(_ids, _exp, _types, _keys, _vals, _cats);
            _valid = n >= 0;
            Rebuild(Math.Max(0, n));
            _nextText = 0;
        }
        if (now >= _nextText)
        {
            _nextText = now + 1000;
            Texts();
        }
    }

    /// <summary>The lines for this read: one per spell (the strongest copy's expiry), cooldowns and unnamed left out.</summary>
    private void Rebuild(int n)
    {
        _byId.Clear();
        _lines.Clear();
        for (int i = 0; i < n; i++)
        {
            uint id = _ids[i];
            if (id == 0 || id >= 0x8000) continue;   // 0x8000+: cooldowns, not spells
            if (!PortalSpellTable.TryGetName(id, out string name) || name.Length == 0) continue;
            if (_byId.TryGetValue(id, out Line? have))
            {
                if (_exp[i] > have.Expiry) have.Expiry = _exp[i];
                continue;
            }
            var line = new Line { SpellId = id, Name = name, Expiry = _exp[i], Harmful = PortalSpellTable.TryGetById(id, out _) };
            _byId[id] = line;
            _lines.Add(line);
        }
        // Harmful first, then the soonest to end; spells with no end last.
        _lines.Sort((a, b) =>
        {
            if (a.Harmful != b.Harmful) return a.Harmful ? -1 : 1;
            int c = a.Expiry.CompareTo(b.Expiry);
            return c != 0 ? c : string.CompareOrdinal(a.Name, b.Name);
        });
    }

    private void Texts()
    {
        double serverNow = TimeSyncHooks.GetCurrentServerTime();
        _soon = 0;
        _soonest = "";
        foreach (Line l in _lines)
        {
            if (l.Expiry >= NoEnd) { l.Left = "no end"; l.LeftColor = Faint; continue; }
            if (serverNow <= 0) { l.Left = ""; l.LeftColor = Faint; continue; }
            double left = l.Expiry - serverNow;
            long s = (long)Math.Max(0, left);
            l.Left = left <= 0 ? "ending" : s >= 3600 ? $"{s / 3600}h {s % 3600 / 60:00}m" : s >= 60 ? $"{s / 60}m {s % 60:00}s" : $"{s}s";
            l.LeftColor = l.Harmful ? Down : left < 60 ? Down : left < 600 ? Amber : Green;
            if (!l.Harmful && left < 600) _soon++;
            if (!l.Harmful && _soonest.Length == 0) _soonest = l.Name + " in " + l.Left;
        }
    }
}
