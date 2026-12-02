// ============================================================================
//  RynthCore.Engine - ImGui/Panels/SpellBarFace.cs
//
//  The Rynth spell bar (2026-11-28): a compact window with the player's AC
//  spell favourites, the same eight tabs in the same order as AC's spell bar
//  (Compatibility/AcSpellFavorites reads AC's own lists), so it can take the
//  place of AC's bar ("Hide retail spell bar", RetailSpellbarHooks).
//
//    tab strip  1..8; a dim number is an empty tab; the amber line marks the
//               tab AC's own bar has open (its spell keys cast from that tab)
//    icons      the tab's spells; hover: the name; click: cast it
//    pencil     (only while Hide retail spell bar is on) "Edit in AC's bar":
//               AC's bar shows again until it is pressed again, to drag
//               spells onto it from the spellbook or move them there
//    hourglass  a cast is in progress (the icons dim), or one is waiting
//
//  A click casts as AC's spell bar does: through RynthCore's cast queue (the
//  one RynthAi's casts take: AcMainThreadQueue, drained on AC's game tick) as
//  a cast with no target of RynthCore's own, which is AC's
//  ClientMagicSystem::CastSpell: a spell cast on yourself goes on you, any
//  other on your selected target, with AC's own checks and messages ("You
//  must select a suitable target", missing components).
//
//  Editing stays in AC's bar (AC's own favourites, saved by the server): this
//  window only shows them. An ordinary engine panel (registered by key, no bar
//  icon): it opens from Settings > Interface > In The Retail Toolbar's Place
//  > Spell bar, /rc spellbar or a hotkey, pops out and docks back like every
//  panel, and its place and open state are saved with the panel layout. The
//  tab it shows is a PanelStateStore value (spellbar.tab).
// ============================================================================

using System;
using System.Numerics;
using ImGuiNET;
using RynthCore.Engine.Compatibility;
using RynthCore.Engine.ImGuiBackend.Hud;
using RynthCore.Engine.UI;
using RynthCore.Engine.UI.Data;
using RynthCore.Engine.UI.ScriptWindows;
using static RynthCore.Engine.ImGuiBackend.Panels.FaceKit;

namespace RynthCore.Engine.ImGuiBackend.Panels;

internal sealed class SpellBarFace : IImGuiPanel
{
    public const string Title = "Spell Bar";
    private const string TabValueKey = "spellbar.tab";

    public static void Register() =>
        ImGuiPanelHost.Register(Title,
            new PanelSpec(new Vector2(320, 92), new Vector2(120, 62), EdgeToEdge: true, GripInBody: true),
            () => new SpellBarFace());

    private int _tab;
    private int _readGeneration = -1;
    private uint _castSpell;
    private long _castUntilMs;
    private string _message = "";
    private uint _messageColor;
    private long _messageUntilMs;

    public int PopOutIdleHz => 4;

    public void OnShown()
    {
        PortalSpellTable.EnsureLoadQueued();
        AcSpellFavorites.Want();
        RetailSpellbarHooks.WantAcTab();
        ReadTab();
        RetailSpellbarHooks.RequestAcTab(_tab);   // AC's number keys cast from the tab shown here
    }

    private void ReadTab()
    {
        _readGeneration = PanelStateStore.Generation;
        _tab = SpellBarModel.ParseTab(PanelStateStore.TryGetValue(TabValueKey, out string v) ? v : null);
    }

    // AC's open tab as last seen, to follow a change made with AC's own tab keys (-1 not seen yet).
    private int _lastAcTab = -1;

    /// <summary>
    /// Shows <paramref name="tab"/> and, with <paramref name="toAc"/>, opens it in AC's own spell bar too:
    /// AC's number keys cast from AC's open tab, so with tab 3 shown here "2" cast tab 1's spell
    /// (report R-20261130-201657-0c9d, 2026-12-01).
    /// </summary>
    private void SelectTab(int tab, bool toAc = true)
    {
        _tab = SpellBarModel.ClampTab(tab);
        PanelStateStore.SetValue(TabValueKey, _tab.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (toAc) RetailSpellbarHooks.RequestAcTab(_tab);
    }

    /// <summary>AC's tab changed by its own keys (next / previous / first / last tab): this bar follows.</summary>
    private void FollowAcTab()
    {
        int acTab = RetailSpellbarHooks.AcOpenTab;
        if (acTab < 0 || acTab == _lastAcTab) return;
        bool changedInAc = _lastAcTab >= 0;
        _lastAcTab = acTab;
        if (changedInAc && acTab != _tab && !RetailSpellbarHooks.AcTabRequestPending)
            SelectTab(acTab, toAc: false);
    }

    public void Draw()
    {
        AcSpellFavorites.Want();
        RetailSpellbarHooks.WantAcTab();
        if (PanelStateStore.Generation != _readGeneration) ReadTab();
        FollowAcTab();

        float k = PanelTextScale.Factor(ImGuiFonts.CurrentStep);
        float w = Begin(out Vector2 origin, out Vector2 size);
        uint[][]? tabs = AcSpellFavorites.Tabs;
        long now = Environment.TickCount64;
        bool busy = CastGate.GetCastBusyState() == 1 || (_castSpell != 0 && now < _castUntilMs);

        DrawStrip(w, k, tabs, busy, now);

        uint[] spells = SpellBarModel.Spells(tabs, _tab);
        float bodyH = Math.Max(20, Remaining(origin, size) - GripOverlap());
        if (tabs == null)
            Label(LoginLifecycleHooks.HasObservedLoginComplete ? "Reading your spell bar..." : "Log in to see your spell bar.", Faded(Mute));
        else if (spells.Length == 0)
        {
            ImGuiNET.ImGui.PushTextWrapPos(ImGuiNET.ImGui.GetCursorPosX() + w);
            Label($"Tab {SpellBarModel.TabLabel(_tab)} is empty. Add spells on AC's spell bar (drag them from your spellbook)" +
                  (RetailSpellbarHooks.HideRetailSpellbar ? "; the pencil shows it." : "."), Faded(Mute));
            ImGuiNET.ImGui.PopTextWrapPos();
        }
        else
        {
            ImGuiNET.ImGui.PushStyleColor(ImGuiCol.ChildBg, 0u);
            ImGuiNET.ImGui.BeginChild("##spellbar_icons", new Vector2(w, bodyH));
            DrawIcons(spells, k, busy, now);
            ImGuiNET.ImGui.EndChild();
            ImGuiNET.ImGui.PopStyleColor();
        }
        End(origin, size);
    }

    // ── The tab strip, the pencil and the busy mark ─────────────────────

    private void DrawStrip(float w, float k, uint[][]? tabs, bool busy, long now)
    {
        Vector2 start = ImGuiNET.ImGui.GetCursorScreenPos();
        float h = 18 * k, tw = 18 * k, gap = 2 * k;
        int acTab = RetailSpellbarHooks.AcOpenTab;
        var dl = ImGuiNET.ImGui.GetWindowDrawList();

        // Right end: the pencil (Hide retail spell bar on), then the busy hourglass to its left.
        float right = start.X + w;
        if (RetailSpellbarHooks.HideRetailSpellbar)
        {
            bool editing = RetailSpellbarHooks.EditingInAcBar;
            right -= h;
            if (IconButton("##spellbar_edit", PhosphorIcons.PencilSimple, new Vector2(right, start.Y), new Vector2(h, h),
                    editing ? Amber : Text, editing ? Selected : BtnFill, border: editing ? Amber : 0, font: UiFont.Ui11))
                RetailSpellbarHooks.EditingInAcBar = !editing;
            SafeImGui.SetItemTooltip(editing
                ? "AC's spell bar is shown so you can change it: drag spells onto it from your spellbook,\nmove them, or drag them off. Click again to hide it."
                : "Edit in AC's bar: shows AC's spell bar (in magic mode) until you click again,\nto add, move or remove spells. This window follows it.");
            right -= gap;
        }
        if (busy)
        {
            right -= h;
            PhosphorIcons.DrawCentered(dl, ImGuiFonts.Get(UiFont.Ui11), PhosphorIcons.HourglassMedium,
                new Vector2(right, start.Y), new Vector2(h, h), Amber);
            ImGuiNET.ImGui.SetCursorScreenPos(new Vector2(right, start.Y));
            ImGuiNET.ImGui.InvisibleButton("##spellbar_busy", new Vector2(h, h));
            ImGuiNET.ImGui.SetItemTooltip("Casting (or a cast is waiting its turn).");
            right -= gap;
        }

        // The tabs, as many as fit before the right end (a narrow window shows the first ones).
        for (int i = 0; i < SpellBarModel.TabCount; i++)
        {
            float x = start.X + i * (tw + gap);
            if (x + tw > right) break;
            int n = SpellBarModel.Spells(tabs, i).Length;
            bool sel = i == _tab;
            uint fg = sel ? Teal : n == 0 ? Faded(Text) : Text;
            ImGuiNET.ImGui.PushID(i);
            if (Button("##spellbar_tab", SpellBarModel.TabLabel(i), new Vector2(x, start.Y), new Vector2(tw, h), fg,
                    sel ? Selected : BtnFill, border: sel ? Teal : 0))
                SelectTab(i);
            SafeImGui.SetItemTooltip($"Tab {SpellBarModel.TabLabel(i)}: {(n == 0 ? "empty" : n == 1 ? "1 spell" : $"{n} spells")}" +
                                     (i == acTab ? "\nAC's spell bar has this tab open: its spell keys cast from it." : "") +
                                     (sel && i != acTab && acTab >= 0 ? "\nOpening it in AC's spell bar too, so its spell keys follow." : ""));
            ImGuiNET.ImGui.PopID();
            if (i == acTab)
                dl.AddLine(new Vector2(x + 3, start.Y + h - 1.5f), new Vector2(x + tw - 3, start.Y + h - 1.5f), Amber, 2f);
        }

        // A message (a cast that couldn't be queued) over the strip's free middle, for 3 s.
        if (_message.Length > 0 && now < _messageUntilMs)
        {
            float mx = start.X + SpellBarModel.TabCount * (tw + gap) + 4;
            if (mx < right - 20)
            {
                dl.PushClipRect(new Vector2(mx, start.Y), new Vector2(right - 2, start.Y + h), true);
                dl.AddText(new Vector2(mx, start.Y + (h - ImGuiNET.ImGui.GetFontSize()) * 0.5f), _messageColor, _message);
                dl.PopClipRect();
            }
        }
        NextLine(start, h + 4 * k);
    }

    // ── The icons ────────────────────────────────────────────────────────

    private void DrawIcons(uint[] spells, float k, bool busy, long now)
    {
        float cell = 28 * k, gap = 3 * k;
        float avail = ImGuiNET.ImGui.GetContentRegionAvail().X;
        int cols = SpellBarModel.Columns(avail, cell, gap);
        Vector2 start = ImGuiNET.ImGui.GetCursorScreenPos();
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        for (int i = 0; i < spells.Length; i++)
        {
            uint spell = spells[i];
            var p = new Vector2(start.X + (i % cols) * (cell + gap), start.Y + (i / cols) * (cell + gap));
            ImGuiNET.ImGui.SetCursorScreenPos(p);
            ImGuiNET.ImGui.PushID(i);
            bool click = ImGuiNET.ImGui.InvisibleButton("##spell", new Vector2(cell, cell));
            bool hot = ImGuiNET.ImGui.IsItemHovered();
            ImGuiNET.ImGui.PopID();
            if (hot)
            {
                string name = PortalSpellTable.TryGetName(spell, out string n) ? n : $"Spell {spell}";
                SafeImGui.SetItemTooltip(name + "\nClick to cast: on you for a spell cast on yourself, else on your selected target.");
            }

            if (ScriptIcons.TryGet(ScriptIconKind.Spell, spell, out IntPtr tex))
                dl.AddImage(tex, p, p + new Vector2(cell, cell));
            else
                dl.AddRectFilled(p, p + new Vector2(cell, cell), BtnFill, 3);
            if (busy) dl.AddRectFilled(p, p + new Vector2(cell, cell), 0x80000000u);
            bool justCast = spell == _castSpell && now < _castUntilMs;
            uint border = justCast ? Teal : hot ? Lighten(BtnBord) : BtnBord;
            dl.AddRect(p, p + new Vector2(cell, cell), border, 3, ImDrawFlags.None, justCast || hot ? 2f : 1f);
            if (click) Cast(spell, now);
        }
        int rows = SpellBarModel.Rows(spells.Length, cols);
        ImGuiNET.ImGui.SetCursorScreenPos(start);
        ImGuiNET.ImGui.Dummy(new Vector2(cols * (cell + gap) - gap, Math.Max(0, rows * (cell + gap) - gap)));
    }

    private void Cast(uint spell, long now)
    {
        if (!LoginLifecycleHooks.HasObservedLoginComplete) { Say("Not in the world.", Amber, now); return; }
        // RynthCore's cast queue, target 0: AC's own ClientMagicSystem::CastSpell on AC's game tick, which
        // casts a spell cast on yourself on you and any other on the selected target (see the header).
        if (AcMainThreadQueue.EnqueueCast(0, spell))
        {
            _castSpell = spell;
            _castUntilMs = now + 700;
            _message = "";
        }
        else
            Say("Can't cast yet: another cast is waiting, or you're between places.", Amber, now);
    }

    private void Say(string text, uint color, long now)
    {
        _message = text;
        _messageColor = color;
        _messageUntilMs = now + 3000;
    }

    // ── Opening and closing (any thread) ────────────────────────────────

    /// <summary>The window is registered (the ImGui layer is on). Any thread.</summary>
    public static bool Available => ImGuiPanelHost.HasFace(Title);
}
