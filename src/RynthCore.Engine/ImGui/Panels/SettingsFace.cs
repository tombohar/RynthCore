// ============================================================================
//  RynthCore.Engine - ImGui/Panels/SettingsFace.cs
//  ImGui face of RynthAi's Advanced Settings (docs/IMGUI_PARITY_PLAN.md §2.4).
//
//  Draws SettingsSchema (UI/Data/SettingsData.cs), the same list the Avalonia
//  face builds from, with that face's look: 150 px tab sidebar, "Advanced
//  Settings > Tab" header, then the tab's rows (SettingsRows.cs draws and
//  edits them; right-click a row to pin it to the dashboard's My settings
//  drawer). Rows that show or hide other rows need nothing special:
//  visibility is re-evaluated every frame.
//
//  The search box at the top of the sidebar (UI/Data/SettingsSearch.cs,
//  2026-12-05): while it holds a word, the content lists the matching settings
//  of every tab under "Tab > Section" headings that open their tab, and each
//  one can be changed right there, as on its tab. A tab click or Esc ends it;
//  /rc settings <words> opens Settings searching for them.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text;
using ImGuiNET;
using RynthCore.Engine.UI.Data;

namespace RynthCore.Engine.ImGuiBackend.Panels;

internal sealed class SettingsFace : IImGuiPanel
{
    public const string Title = "Settings";

    public static void Register() => ImGuiPanelHost.Register(Title,
        new PanelSpec(new Vector2(400, 500), new Vector2(320, 240), EdgeToEdge: true),
        () => new SettingsFace());

    // ── Palette (SettingsPanel's, ARGB) ─────────────────────────────────
    private static readonly uint ToggleOn = C(0xFF33FF33), ToggleOff = C(0xFF334455);
    private static uint Teal => RynthTheme.Accent;
    private static uint Amber => RynthTheme.Highlight;
    private static uint Mute => RynthTheme.TextMuted;
    private static uint TextDim => RynthTheme.Text;
    private static uint ShellBg => RynthTheme.Background;
    private static uint PanelBg => RynthTheme.Field;
    private static uint BtnFill => RynthTheme.Button;
    private static uint BtnBord => RynthTheme.Border;
    private static uint TabActive => RynthTheme.Selected;
    private static uint C(uint argb) => RynthTheme.Argb(argb);

    private static readonly string[] Headers = BuildHeaders();

    private int _tab;
    // The rows (SettingsRows.cs: the edited copy, typed values, the hotkeys editor).
    private readonly SettingsRows _rows = new();

    // A tab asked for from outside (/rc hotkeys), taken on the next draw.
    private static volatile string? _requestedTab;

    /// <summary>Shows tab <paramref name="name"/> (a SettingsSchema tab name) the next time Settings draws. Any thread.</summary>
    public static void RequestTab(string name) => _requestedTab = name;

    // The search: what is typed, and what it found (worked out again only when the text changes).
    private const int SearchMax = 64;
    private const string SearchHeader = "Advanced Settings > Search";
    private string _query = string.Empty;
    private string _foundFor = string.Empty;
    private bool _searching;
    private List<SettingsHitGroup> _found = new();
    private List<int> _foundTabs = new();
    // Tabs whose rows read a feed of their own (see Content), among the matches.
    private bool _foundLoot, _foundRules, _foundNav;
    // The content scrolls to the top when the search changes, and to a section opened from a heading.
    private bool _scrollTop;
    private SettingRow? _scrollTo;
    private static volatile string? _requestedSearch;

    /// <summary>Shows the search with <paramref name="text"/> typed in, the next time Settings draws (/rc settings &lt;words&gt;). Any thread.</summary>
    public static void RequestSearch(string text) => _requestedSearch = text;

    public void OnShown()
    {
        UiSources.Settings.Subscribe();
        UiSources.Settings.RequestRefresh();
    }

    public void OnHidden()
    {
        UiSources.Settings.Unsubscribe();
        SetDashboardFeed(false);
        SetMonsterRulesFeed(false);
        SetRynthNavFeed(false);
        _rows.LeaveHotkeys();
    }

    private const string LootingTab = "Looting";
    private bool _dashboardFeed;

    /// <summary>Subscribes (once) to RynthAi's dashboard snapshot, or lets it go.</summary>
    private void SetDashboardFeed(bool on)
    {
        if (on == _dashboardFeed) return;
        _dashboardFeed = on;
        if (on) { UiSources.RynthAi.Subscribe(); UiSources.RynthAi.RequestRefresh(); }
        else UiSources.RynthAi.Unsubscribe();
    }

    private const string SpellCombatTab = "Spell Combat";
    private bool _rulesFeed;

    /// <summary>
    /// Spell Combat's Attack Spell Shapes rows read RynthAi's monster rules (UI/Data/DefaultSpellShapes.cs):
    /// subscribes (once) while that tab shows, even with the Damage panel closed.
    /// </summary>
    private void SetMonsterRulesFeed(bool on)
    {
        if (on == _rulesFeed) return;
        _rulesFeed = on;
        if (on) { UiSources.MonsterRules.Subscribe(); UiSources.MonsterRules.RequestRefresh(); }
        else UiSources.MonsterRules.Unsubscribe();
    }

    private const string NavigationTab = "Navigation";
    private bool _navFeed;

    /// <summary>
    /// Navigation's Navmesh View rows read RynthNav's status (UI/Data/NavmeshView.cs): subscribes (once)
    /// while that tab shows, even with the RynthNav window closed.
    /// </summary>
    private void SetRynthNavFeed(bool on)
    {
        if (on == _navFeed) return;
        _navFeed = on;
        if (on) { UiSources.RynthNav.Subscribe(); UiSources.RynthNav.RequestRefresh(); }
        else UiSources.RynthNav.Unsubscribe();
    }

    public void Draw()
    {
        // Take a newer fetch unless a value is being typed in.
        _rows.Sync();

        if (_requestedTab is { } wanted)
        {
            _requestedTab = null;
            // FindTab also takes the names from before the 2026-11-11 regroup (Misc = General).
            SettingsTab? found = SettingsSchema.FindTab(wanted);
            int idx = found == null ? -1 : Array.IndexOf(SettingsSchema.Tabs, found);
            if (idx >= 0) { _tab = idx; _query = string.Empty; }
        }
        if (_requestedSearch is { } search)
        {
            _requestedSearch = null;
            _query = search.Length > SearchMax ? search[..SearchMax] : search;
        }
        Refind();

        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        Vector2 origin = ImGuiNET.ImGui.GetCursorScreenPos();
        Vector2 size = ImGuiNET.ImGui.GetContentRegionAvail();
        dl.AddRectFilled(origin, origin + size, ShellBg, 4);

        ImGuiNET.ImGui.PushFont(ImGuiFonts.Get(UiFont.Ui11));
        Sidebar(size.Y);
        Refind();   // what was just typed shows on this frame
        ImGuiNET.ImGui.SetCursorScreenPos(origin + new Vector2(150, 0));
        Content(new Vector2(size.X - 150, size.Y));
        ImGuiNET.ImGui.PopFont();

        dl.AddRect(origin, origin + size, BtnBord, 4);
    }

    // ── Sidebar: one button per tab ────────────────────────────────────────

    private void Sidebar(float height)
    {
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.ChildBg, PanelBg);
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(2, 2));
        ImGuiNET.ImGui.BeginChild("##settings_tabs", new Vector2(150, height), ImGuiChildFlags.AlwaysUseWindowPadding);
        ImGuiNET.ImGui.PopStyleVar();
        ImGuiNET.ImGui.PopStyleColor();

        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        float w = ImGuiNET.ImGui.GetContentRegionAvail().X;
        SearchBox(w);
        SettingsTab[] tabs = SettingsSchema.Tabs;
        for (int i = 0; i < tabs.Length; i++)
        {
            string tabName = tabs[i].Name;
            // A group's heading above its first tab (RynthCore · this PC, RynthAi · saved in the profile, Support).
            if (tabs[i].Group is { } group)
            {
                ImGuiNET.ImGui.Dummy(new Vector2(0, i == 0 ? 2 : 8));
                Vector2 gp = ImGuiNET.ImGui.GetCursorScreenPos();
                dl.AddText(new Vector2(gp.X + 4, gp.Y), Mute, group);
                ImGuiNET.ImGui.Dummy(new Vector2(0, ImGuiNET.ImGui.GetFontSize() + 1));
            }
            ImGuiNET.ImGui.Dummy(new Vector2(0, 1));
            Vector2 p = ImGuiNET.ImGui.GetCursorScreenPos();
            ImGuiNET.ImGui.PushID(i);
            if (ImGuiNET.ImGui.InvisibleButton("##tab", new Vector2(w, 26))) { _tab = i; _query = string.Empty; }
            bool hot = ImGuiNET.ImGui.IsItemHovered();
            ImGuiNET.ImGui.PopID();
            bool sel = i == _tab && !_searching;
            dl.AddRectFilled(p, p + new Vector2(w, 26), sel ? TabActive : hot ? Lighten(BtnFill) : BtnFill);
            dl.AddRect(p, p + new Vector2(w, 26), BtnBord);
            float ty = p.Y + (26 - ImGuiNET.ImGui.GetFontSize()) * 0.5f;
            dl.AddText(new Vector2(p.X + 8, ty), sel ? Teal : Mute, TabLabel(tabName));
        }
        ReportButton(w);
        ImGuiNET.ImGui.EndChild();
    }

    // At the sidebar's foot (below the tabs when they fill it): opens Report a problem.
    private static void ReportButton(float w)
    {
        if (!ImGuiPanelHost.HasFace(ReportFace.Title)) return;
        const float h = 26;
        float bottom = ImGuiNET.ImGui.GetWindowHeight() - ImGuiNET.ImGui.GetStyle().WindowPadding.Y - h;
        ImGuiNET.ImGui.Dummy(new Vector2(0, 6));
        if (ImGuiNET.ImGui.GetCursorPosY() < bottom) ImGuiNET.ImGui.SetCursorPosY(bottom);
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        Vector2 p = ImGuiNET.ImGui.GetCursorScreenPos();
        if (ImGuiNET.ImGui.InvisibleButton("##report", new Vector2(w, h)))
            Report.ProblemReport.OpenPanel();
        bool hot = ImGuiNET.ImGui.IsItemHovered();
        ImGuiNET.ImGui.SetItemTooltip("Tell the staff what went wrong (also /rc report).");
        dl.AddRectFilled(p, p + new Vector2(w, h), hot ? Lighten(BtnFill) : BtnFill);
        dl.AddRect(p, p + new Vector2(w, h), BtnBord);
        dl.AddText(new Vector2(p.X + 8, p.Y + (h - ImGuiNET.ImGui.GetFontSize()) * 0.5f), hot ? Amber : Mute,
            PhosphorIcons.Warning + "  Report a problem");
    }

    // ── Content: header + the tab's rows ───────────────────────────────────

    private void Content(Vector2 size)
    {
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.ChildBg, 0);
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(8, 6));
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(4, 0));
        ImGuiNET.ImGui.BeginChild("##settings_content", size, ImGuiChildFlags.AlwaysUseWindowPadding);
        ImGuiNET.ImGui.PopStyleVar();
        ImGuiNET.ImGui.PopStyleColor();

        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        float w = ImGuiNET.ImGui.GetContentRegionAvail().X;

        if (_scrollTop) { ImGuiNET.ImGui.SetScrollY(0); _scrollTop = false; }
        ImGuiNET.ImGui.PushFont(ImGuiFonts.Get(UiFont.UiBold11));
        if (_tab >= SettingsSchema.Tabs.Length) _tab = 0;
        SafeImGui.TextColored(RynthTheme.VecOf(RynthTheme.Accent), _searching ? SearchHeader : Headers[_tab]);
        ImGuiNET.ImGui.PopFont();
        ImGuiNET.ImGui.Dummy(new Vector2(0, 4));
        Vector2 lp = ImGuiNET.ImGui.GetCursorScreenPos();
        dl.AddLine(lp, lp + new Vector2(w, 0), BtnBord);
        ImGuiNET.ImGui.Dummy(new Vector2(0, 6));

        if (_searching)
        {
            // Matches from those tabs read the same feeds as on their tab; the hotkeys editor isn't drawn here.
            _rows.LeaveHotkeys();
            SetDashboardFeed(_foundLoot);
            SetMonsterRulesFeed(_foundRules);
            SetRynthNavFeed(_foundNav);
            DrawFound(w);
        }
        else
        {
            SettingRow[] rows = SettingsSchema.Tabs[_tab].Rows;
            if (SettingsSchema.Tabs[_tab].Name != HotkeysSettingsUi.TabName) _rows.LeaveHotkeys();
            // Looting's Loot Profile row lists RynthAi's loot profiles from the dashboard snapshot: keep it
            // polled while that tab shows, even with the dashboard closed.
            SetDashboardFeed(SettingsSchema.Tabs[_tab].Name == LootingTab);
            SetMonsterRulesFeed(SettingsSchema.Tabs[_tab].Name == SpellCombatTab);
            SetRynthNavFeed(SettingsSchema.Tabs[_tab].Name == NavigationTab);
            for (int i = 0; i < rows.Length; i++)
            {
                SettingRow row = rows[i];
                if (!row.IsVisible(_rows.Data)) continue;
                // Opened from a search heading: that section at the top.
                if (_scrollTo != null && ReferenceEquals(row, _scrollTo)) { ImGuiNET.ImGui.SetScrollHereY(0f); _scrollTo = null; }
                ImGuiNET.ImGui.PushID(i);
                _rows.DrawRow(row, w);
                ImGuiNET.ImGui.PopID();
            }
            _scrollTo = null;
        }

        ImGuiNET.ImGui.PopStyleVar();
        ImGuiNET.ImGui.EndChild();
    }

    // ── Search ──────────────────────────────────────────────────────────

    /// <summary>Works the matches out again when the typed text changed (a keystroke, Esc, a tab click, a request).</summary>
    private void Refind()
    {
        if (string.Equals(_query, _foundFor, StringComparison.Ordinal)) return;
        _foundFor = _query;
        _searching = SettingsSearch.Words(_query).Count > 0;
        _found = SettingsSearch.Find(_query, SettingsSchema.Tabs);
        _foundTabs = SettingsSearch.MatchingTabs(_query, SettingsSchema.Tabs);
        _foundLoot = _foundRules = _foundNav = false;
        foreach (SettingsHitGroup g in _found)
        {
            string name = SettingsSchema.Tabs[g.Tab].Name;
            _foundLoot |= name == LootingTab;
            _foundRules |= name == SpellCombatTab;
            _foundNav |= name == NavigationTab;
        }
        _scrollTop = true;
    }

    // At the top of the sidebar, above the tabs.
    private void SearchBox(float w)
    {
        ImGuiNET.ImGui.Dummy(new Vector2(0, 2));
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.FrameBg, ShellBg);
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Border, _searching ? Teal : BtnBord);
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 1f);
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(6, 5));
        ImGuiNET.ImGui.SetNextItemWidth(w);
        ImGuiNET.ImGui.InputTextWithHint("##settings_search", PhosphorIcons.MagnifyingGlass + "  Search settings", ref _query,
            SearchMax, ImGuiInputTextFlags.EscapeClearsAll);
        ImGuiNET.ImGui.PopStyleVar(2);
        ImGuiNET.ImGui.PopStyleColor(2);
        SafeImGui.SetItemTooltip("Type a word to find a setting on any tab: vendor, corpse, buffs...\nEsc or a tab clears it.");
        ImGuiNET.ImGui.Dummy(new Vector2(0, 2));
    }

    /// <summary>The matches: a count, the tabs whose name matched, then each tab and section's settings, drawn as on their tab.</summary>
    private void DrawFound(float w)
    {
        var data = _rows.Data;
        int shown = 0, hidden = 0;
        foreach (SettingsHitGroup g in _found)
            foreach (SettingsHit h in g.Hits)
                if (h.Row.IsVisible(data)) shown++; else hidden++;

        string q = _query.Trim();
        string count;
        if (shown > 0)
            count = $"{shown} {(shown == 1 ? "setting matches" : "settings match")} \"{q}\""
                + (hidden > 0 ? $", and {hidden} more {(hidden == 1 ? "is" : "are")} hidden by a switch that's off" : "") + ".";
        else if (hidden > 0)
            count = $"Only hidden settings match \"{q}\": a switch above them is off. Open their tab to see them.";
        else if (_foundTabs.Count > 0)
            count = $"No setting has \"{q}\" in its name. Open the tab:";
        else
            count = $"No setting matches \"{q}\". Try another word, or press Esc to see the tabs again.";
        MutedText(count, w);
        if (_foundTabs.Count > 0 && TabChips(w)) return;

        bool helpLine = false;
        int n = 0;
        foreach (SettingsHitGroup g in _found)
        {
            bool any = false;
            foreach (SettingsHit h in g.Hits)
                if (h.Row.IsVisible(data)) { any = true; break; }
            if (!any) continue;
            if (g.HelpOnly && !helpLine)
            {
                helpLine = true;
                ImGuiNET.ImGui.Dummy(new Vector2(0, 8));
                MutedText("Also mentioned in their help text:", w);
            }
            SettingsTab tab = SettingsSchema.Tabs[g.Tab];
            string title = g.Section == null ? tab.Name : tab.Name + "  >  " + g.Section.Label.Trim();
            ImGuiNET.ImGui.PushID(n++);
            bool open = SettingsRows.SectionLink(title, w, g.Section?.Scope, g.Section?.ScopeTip, "Open the " + tab.Name + " tab.");
            if (!open)
                foreach (SettingsHit h in g.Hits)
                {
                    if (!h.Row.IsVisible(data)) continue;
                    ImGuiNET.ImGui.PushID(h.Index);
                    if (h.Row.Kind == SettingKind.Hotkeys)
                        MutedText("Your hotkeys are listed on the Hotkeys tab: click the heading above to open it.", w);
                    else
                        _rows.DrawRow(h.Row, w);
                    ImGuiNET.ImGui.PopID();
                }
            ImGuiNET.ImGui.PopID();
            if (open) { OpenTab(g.Tab, g.Section); return; }
        }
    }

    /// <summary>The tabs whose name matched, as buttons in a row; true when one was clicked (its tab opens).</summary>
    private bool TabChips(float w)
    {
        ImGuiNET.ImGui.Dummy(new Vector2(0, 4));
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        float used = 0;
        for (int k = 0; k < _foundTabs.Count; k++)
        {
            int t = _foundTabs[k];
            string name = SettingsSchema.Tabs[t].Name;
            string label = TabLabel(name);
            Vector2 size = new(ImGuiNET.ImGui.CalcTextSize(label).X + 16, 24);
            if (k > 0 && used + 6 + size.X <= w) { ImGuiNET.ImGui.SameLine(0, 6); used += 6 + size.X; }
            else used = size.X;
            Vector2 p = ImGuiNET.ImGui.GetCursorScreenPos();
            ImGuiNET.ImGui.PushID(t);
            bool click = ImGuiNET.ImGui.InvisibleButton("##tab_link", size);
            bool hot = ImGuiNET.ImGui.IsItemHovered();
            ImGuiNET.ImGui.PopID();
            if (hot) SafeImGui.SetTooltip("Open the " + name + " tab.");
            dl.AddRectFilled(p, p + size, hot ? Lighten(BtnFill) : BtnFill, 3);
            dl.AddRect(p, p + size, hot ? Teal : BtnBord, 3);
            dl.AddText(new Vector2(p.X + 8, p.Y + (size.Y - ImGuiNET.ImGui.GetFontSize()) * 0.5f), hot ? Teal : Mute, label);
            if (click) { OpenTab(t, null); return true; }
        }
        ImGuiNET.ImGui.Dummy(new Vector2(0, 4));
        return false;
    }

    /// <summary>Ends the search on tab <paramref name="tab"/>, scrolled to <paramref name="section"/> (null: the top).</summary>
    private void OpenTab(int tab, SettingRow? section)
    {
        _tab = tab;
        _query = string.Empty;
        _scrollTo = section;
    }

    private static void MutedText(string text, float w)
    {
        ImGuiNET.ImGui.Dummy(new Vector2(0, 2));
        ImGuiNET.ImGui.PushFont(ImGuiFonts.Get(UiFont.Ui10));
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, Mute);
        ImGuiNET.ImGui.PushTextWrapPos(ImGuiNET.ImGui.GetCursorPosX() + w);
        ImGuiNET.ImGui.TextUnformatted(text);
        ImGuiNET.ImGui.PopTextWrapPos();
        ImGuiNET.ImGui.PopStyleColor();
        ImGuiNET.ImGui.PopFont();
    }

    // Tab icons by tab name (SettingsSchema); a tab not listed shows its name alone.
    private static readonly System.Collections.Generic.Dictionary<string, string> TabIcons = new()
    {
        ["Interface"] = PhosphorIcons.AppWindow,
        ["Game Client"] = PhosphorIcons.Monitor,
        ["Hotkeys"] = PhosphorIcons.Keyboard,
        ["General"] = PhosphorIcons.SlidersHorizontal,
        ["Recharge"] = PhosphorIcons.BatteryCharging,
        ["Combat"] = PhosphorIcons.Sword,
        ["Spell Combat"] = PhosphorIcons.MagicWand,
        ["Ranges"] = PhosphorIcons.Ruler,
        ["Navigation"] = PhosphorIcons.SneakerMove,
        ["Buffing"] = PhosphorIcons.Sparkle,
        ["Looting"] = PhosphorIcons.Bag,
        ["Inventory"] = PhosphorIcons.Backpack,
        ["Vendoring"] = PhosphorIcons.Storefront,
        ["Diagnostics"] = PhosphorIcons.Wrench,
    };
    private static readonly System.Collections.Generic.Dictionary<string, string> TabLabels = new();

    /// <summary>"icon  Name", built once per tab.</summary>
    private static string TabLabel(string name)
    {
        if (TabLabels.TryGetValue(name, out string? label)) return label;
        label = TabIcons.TryGetValue(name, out string? icon) ? icon + "  " + name : name;
        TabLabels[name] = label;
        return label;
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

    private static string[] BuildHeaders()
    {
        var headers = new string[SettingsSchema.Tabs.Length];
        for (int i = 0; i < headers.Length; i++)
            headers[i] = "Advanced Settings > " + SettingsSchema.Tabs[i].Name;
        return headers;
    }
}
