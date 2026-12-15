// ============================================================================
//  RynthCore.Engine - ImGui/Panels/Classic/ClassicDashboard.cs
//  The RynthAi dashboard's Classic look. Since 2026-12-05 (Tom: "something
//  closer to what vtank looks like for anyone who doesn't have the desire to
//  learn the new", "I'm ok with using Rynth colors and fonts, I just want the
//  layout the same"): the classic tabbed bot window players already know, a
//  wide strip with a row of text tabs on top and the open tab under it, drawn
//  in Rynth's theme and fonts (ClassicKit). Our own drawing and wording; only
//  the layout follows the familiar one.
//
//  Tabs (RynthAiDashboardState.ClassicTabKeys): Options (every everyday
//  switch, ClassicOptionsTab), Profiles, Vitals, Monsters, Items, Consumables,
//  Buffs, Route, Meta, Loot and Advanced (every setting). Until 2026-12-12 the
//  last two showed only with Advanced Options on; that light now opens
//  RynthAi's Settings panel, and both tabs always show.
//
//  RynthAiFace draws this instead of the dashboard while
//  RynthAiDashboardState.Classic is on; the tab row's Modern button and
//  Settings > Display switch back. Minimized (the dashboard's shared flag)
//  shows a slim top row over a compact strip: the systems, Stop/Start and the
//  three vitals meters.
//
//  Layout, in layout px times ClassicKit.S (the UI scale x the dashboard's
//  size x the Classic text size): a 1 px border, the 22 px tab row (tabs on
//  the left; pop out, Modern, minimize and close on the right; the space between drags
//  the window), the body (8 px in).
//
//  Size (Tom 2026-12-06: "set up as one size, and then when you make it
//  bigger it just opens up empty space", "font sizing could be a different
//  setting", "the spacing of everything was better before"): one size for
//  every tab, by default the Options tab's (its columns or the tab row, and
//  its eight rows), which is also the smallest. Dragging the corner only adds
//  room, kept (RynthAiDashboardState.ClassicSize, layout px): a list (Meta,
//  Monsters, Loot ...) takes the rows that fit; Options keeps its spacing. A
//  tab taller than the window scrolls. The text size is its own setting
//  (ClassicTextScale: Ctrl+wheel over the window, the right-click menu), and
//  everything scales with it. Popped out, the body fills the pop-out.
//
//  AC's render thread only.
// ============================================================================

using System;
using System.Numerics;
using ImGuiNET;
using RynthCore.Engine.UI;
using RynthCore.Engine.UI.Data;
using static RynthCore.Engine.ImGuiBackend.Panels.Classic.ClassicKit;

namespace RynthCore.Engine.ImGuiBackend.Panels.Classic;

/// <summary>One tab of the Classic window.</summary>
internal interface IClassicTab
{
    string Name { get; }
    /// <summary>The tab became the open one (subscribe to what it reads).</summary>
    void Shown();
    /// <summary>The tab stopped showing (unsubscribe).</summary>
    void Hidden();
    /// <summary>Draws the tab's body at <paramref name="o"/>, <paramref name="w"/> wide; returns the height it used.</summary>
    float Draw(ClassicContext ctx, Vector2 o, float w);
}

/// <summary>What every tab gets each frame.</summary>
internal sealed class ClassicContext
{
    public RynthAiView? View;
    public RynthAiSnapshot Raw = new();
    public readonly Popup Popup = new("##classic_popup");
    /// <summary>Opens another tab (by its index in RynthAiDashboardState.ClassicTabKeys).</summary>
    public Action<int> OpenTab = _ => { };
}

internal sealed class ClassicDashboard
{
    public const float BorderW = 1, TabH = 22, BodyPad = 8, BottomPad = 8, MinLayoutW = 560;
    /// <summary>Layout px over the Options tab's height, so Meta and Route fit at the default size with two list rows.</summary>
    public const float ListRoom = 10;
    private const string SizePopupId = "##classic_size";

    private readonly IClassicTab[] _tabs;
    private readonly ClassicContext _ctx = new();
    private int _shownTab = -1;
    private float _layoutW = MinLayoutW;   // the default width in layout px (the Options columns or the tab row)
    private float _minimizedH = 126;       // the minimized window's height in layout px (measured)
    private float _hostPadY;               // the host body's bottom padding in layout px (the window keeps room for it)
    private Vector2 _fitted = new(-1, -1); // the size last asked of the host (screen px)
    private int _offFrames;                // frames the window has not had that size
    private bool _wasResizing;
    private string _note = string.Empty;
    private long _noteUntil;

    public ClassicDashboard()
    {
        _tabs = new IClassicTab[]
        {
            new ClassicOptionsTab(), new ClassicProfilesTab(), new ClassicVitalsTab(), new ClassicMonstersTab(),
            new ClassicGearTab(), new ClassicConsumablesTab(), new ClassicBuffsTab(),
            new ClassicRouteTab(), new ClassicMetaTab(), new ClassicLootTab(), new ClassicTuningTab(),
        };
        _ctx.OpenTab = i => RynthAiDashboardState.SetClassicTab(Math.Clamp(i, 0, _tabs.Length - 1));
    }

    /// <summary>Tabs showing now: all of them (2026-12-12: Advanced Options opens Settings instead of showing the last two).</summary>
    private int VisibleTabs => _tabs.Length;

    /// <summary>The default (and smallest) size in layout px: the Options tab, as wide as its columns or the tab row.</summary>
    private Vector2 DefaultLayout(bool minimized)
        => new(_layoutW, minimized ? _minimizedH : 2 * BorderW + TabH + BodyPad + ClassicOptionsTab.Height + BottomPad + ListRoom + _hostPadY);

    /// <summary>The size the window should have, in layout px: the player's (dragged bigger) or the default; minimized, its width.</summary>
    private Vector2 WantedLayout(bool minimized)
    {
        Vector2 size = Vector2.Max(DefaultLayout(false), RynthAiDashboardState.ClassicSize);
        return minimized ? new Vector2(size.X, _minimizedH) : size;
    }

    /// <summary>The window's size on screen (screen px), for the dashboard's size factor <paramref name="k"/>.</summary>
    public Vector2 TargetSize(float k) => WantedLayout(RynthAiDashboardState.Minimized) * (Scale(k) * RynthAiDashboardState.ClassicTextScale);

    /// <summary>The window's minimum (logical px): its default size, so dragging the corner only ever adds room.</summary>
    public Vector2 MinSize(float k)
        => DefaultLayout(RynthAiDashboardState.Minimized) * (Scale(k) * RynthAiDashboardState.ClassicTextScale) / Placement();

    public void OnShown() { _shownTab = -1; _fitted = new Vector2(-1, -1); _wasResizing = false; }

    public void OnHidden()
    {
        if (_shownTab >= 0) _tabs[_shownTab].Hidden();
        _shownTab = -1;
    }

    private static float Placement() => Math.Max(0.01f, ImGuiPanelHost.PlacementScale());

    private static float Scale(float k)
    {
        float ui = EngineFrameController.FontScale;
        if (!(ui > 0f) || !float.IsFinite(ui)) ui = 1f;
        return Math.Max(0.5f, ui * k);
    }

    public void Draw(RynthAiView? view, RynthAiSnapshot raw, float k)
    {
        S = Scale(k) * RynthAiDashboardState.ClassicTextScale;
        _ctx.View = view;
        _ctx.Raw = raw;
        bool minimized = RynthAiDashboardState.Minimized;
        int visible = VisibleTabs;
        int tab = RynthAiDashboardState.ClassicTab;
        if (tab < 0 || tab >= visible) tab = 0;
        if (minimized) tab = -1;
        if (tab != _shownTab)
        {
            if (_shownTab >= 0) _tabs[_shownTab].Hidden();
            if (tab >= 0) _tabs[tab].Shown();
            _shownTab = tab;
        }

        Vector2 wp = ImGuiNET.ImGui.GetWindowPos(), ws = ImGuiNET.ImGui.GetWindowSize();
        // The host's body padding: the open tab's child stays inside it (Body), so the default height has room for it.
        Vector2 hostPad = ImGuiNET.ImGui.GetCursorStartPos() + new Vector2(ImGuiNET.ImGui.GetScrollX(), ImGuiNET.ImGui.GetScrollY());
        _hostPadY = MathF.Ceiling(Math.Max(0f, hostPad.Y) / S);
        bool popped = ImGuiPopOuts.InPopOutFrame;
        bool resizing = !popped && ImGuiPanelHost.IsResizing(RynthAiFace.Title);
        ClassicOptionsTab.EnsureLayout();
        _layoutW = MathF.Ceiling(Math.Max(MinLayoutW, Math.Max(ClassicOptionsTab.LayoutWidth + 2 * BodyPad + 2 * BorderW, TabRowLayoutWidth())));
        ClassicOptionsTab.SpreadWidth = Px(_layoutW - 2 * BorderW - 2 * BodyPad);
        // Let go of the corner: that size is the player's (layout px, so a text size change keeps the room).
        if (_wasResizing && !resizing && !minimized) RynthAiDashboardState.SetClassicSize(ws / S);
        _wasResizing = resizing;

        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        dl.PushClipRect(wp, wp + ws, false);
        try
        {
            float border = Px(BorderW);
            var inner0 = wp + new Vector2(border, border);
            float innerW = ws.X - 2 * border;
            int own = RynthAiDashboardState.ClassicOpacity;   // the panel's own, else RynthAi's Background Opacity
            byte alpha = own > 0 ? (byte)Math.Round(own * 2.55) : view?.PanelAlpha ?? 242;
            BgOpacity = alpha / 255f;
            Backdrop(dl, wp, wp + ws, alpha);

            TopRow(dl, inner0, innerW, raw, minimized, tab, visible);
            float y = inner0.Y + Px(TabH);
            dl.AddLine(new Vector2(inner0.X, y), new Vector2(inner0.X + innerW, y), RynthTheme.Hairline, 1f);
            if (minimized)
            {
                // + room under the last meter for the host's resize grip (it sat over the mana percent).
                float used = CompactStrip(dl, new Vector2(inner0.X + Px(BodyPad), y + Px(6)), innerW - 2 * Px(BodyPad), view, raw) + Px(12);
                _minimizedH = MathF.Ceiling((Px(TabH) + used + 2 * border) / S);
            }
            Frame(dl, wp, wp + ws);
            if (!minimized)
                Body(tab, new Vector2(inner0.X, y + 1), new Vector2(innerW, wp.Y + ws.Y - border - y - 1), wp + ws - hostPad);
            if (!popped && !resizing) Fit(TargetLayoutPx(minimized));
        }
        finally
        {
            dl.PopClipRect();
        }
        if (!popped) TextSizeWithWheel();
        _ctx.Popup.Draw();
        SizePopup();
        // Never a format string: the note has a '%' in it.
        if (_note.Length > 0 && Environment.TickCount64 < _noteUntil) ImGuiNET.ImGui.SetTooltip(_note.Replace("%", "%%"));
    }

    private Vector2 TargetLayoutPx(bool minimized) => WantedLayout(minimized) * S;

    /// <summary>
    /// The open tab in a child window filling the rest of the window: a tab that needs more height than the
    /// window has scrolls; one with a list gives the list the rows that fit (ClassicKit.BodyBottom).
    /// </summary>
    private void Body(int tab, Vector2 pos, Vector2 size, Vector2 hostEnd)
    {
        // Inside the host's body padding (hostEnd): a child reaching the window's edge makes the host's body
        // scroll by a few px, and a scrolling body gets the resize grip's strip under it
        // (ImGuiPanelHost.DrawPanel), which cut the last row off at every size and left a dead band after a drag.
        size = Vector2.Min(size, hostEnd - pos);
        if (size.X < 2 || size.Y < 2) return;
        ImGuiNET.ImGui.SetCursorScreenPos(pos);
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarSize, Px(10));
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.ChildBg, 0u);
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.ScrollbarBg, 0u);
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.ScrollbarGrab, RynthTheme.Border);
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.ScrollbarGrabHovered, Accent);
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.ScrollbarGrabActive, Accent);
        // The wheel is the lists' (ClassicKit.Wheel); the body scrolls with what they leave (below).
        bool open = ImGuiNET.ImGui.BeginChild("##cl_body", size, ImGuiChildFlags.None,
            ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoScrollWithMouse);
        ImGuiNET.ImGui.PopStyleColor(5);
        ImGuiNET.ImGui.PopStyleVar(2);
        try
        {
            if (!open) return;
            float pad = Px(BodyPad);
            Vector2 o = ImGuiNET.ImGui.GetCursorScreenPos() + new Vector2(pad, pad);   // moves with the scroll
            float bodyW = ImGuiNET.ImGui.GetWindowSize().X - 2 * pad
                - (ImGuiNET.ImGui.GetScrollMaxY() > 0 ? Px(10) : 0);
            BodyBottom = o.Y + size.Y - pad - Px(BottomPad);
            WheelUsed = false;
            float used = _tabs[tab].Draw(_ctx, o, bodyW);
            // The content's height, for the scrollbar (none for a pixel or two over, rounding).
            float end = o.Y + used + Px(BottomPad), visibleEnd = o.Y - pad + size.Y;
            if (end <= visibleEnd + Px(3)) end = visibleEnd - 1;
            ImGuiNET.ImGui.SetCursorScreenPos(new Vector2(o.X, end));
            ImGuiNET.ImGui.Dummy(Vector2.Zero);
            ImGuiIOPtr io = ImGuiNET.ImGui.GetIO();
            if (!WheelUsed && !io.KeyCtrl && io.MouseWheel != 0f && ImGuiNET.ImGui.IsWindowHovered()
                && ImGuiNET.ImGui.GetScrollMaxY() > 0)
                ImGuiNET.ImGui.SetScrollY(Math.Clamp(ImGuiNET.ImGui.GetScrollY() - io.MouseWheel * Px(54), 0, ImGuiNET.ImGui.GetScrollMaxY()));
        }
        finally { ImGuiNET.ImGui.EndChild(); }
    }

    /// <summary>The tab row's width in layout px: every tab, the buttons, room to drag.</summary>
    private float TabRowLayoutWidth()
    {
        float w = 2 * BorderW + 2 + 40 + 4 + 4 * 18 + 3 * 2 + 4;   // four buttons: pop out, Modern, minimize, close
        foreach (IClassicTab t in _tabs) w += LayoutWidth(t.Name, 11) + 12;
        return w;
    }

    /// <summary>Asks the host for the window's size when that changed, or the window still isn't that size.</summary>
    private void Fit(Vector2 want)
    {
        want = new Vector2(MathF.Ceiling(want.X), MathF.Ceiling(want.Y));
        Vector2 ws = ImGuiNET.ImGui.GetWindowSize();
        bool changed = Math.Abs(want.X - _fitted.X) >= 1 || Math.Abs(want.Y - _fitted.Y) >= 1;
        bool off = Math.Abs(ws.X - want.X) >= 1 || Math.Abs(ws.Y - want.Y) >= 1;
        if (!changed)
        {
            if (!off) { _offFrames = 0; return; }
            if (++_offFrames < 30) return;   // not taken yet: ask again now and then, not every frame
        }
        _offFrames = 0;
        _fitted = want;
        float place = Placement();
        ImGuiPanelHost.RequestSize(RynthAiFace.Title, want / place);
        // Bigger near the edge of the screen moves the window in instead of running off it: the host pulls
        // it onto the screen from its home at the new size (UI/PanelPlacement), and back once it fits.
        ImGuiPanelHost.RequestPos(RynthAiFace.Title, ImGuiNET.ImGui.GetWindowPos() / place);
    }

    /// <summary>Ctrl+wheel over the window: its text size 10% up or down (its own; not the dashboard's, which Modern shares).</summary>
    private void TextSizeWithWheel()
    {
        ImGuiIOPtr io = ImGuiNET.ImGui.GetIO();
        if (!io.KeyCtrl || io.MouseWheel == 0f) return;
        if (!ImGuiNET.ImGui.IsWindowHovered(ImGuiHoveredFlags.RootAndChildWindows | ImGuiHoveredFlags.AllowWhenBlockedByActiveItem)) return;
        int dir = io.MouseWheel > 0f ? 1 : -1;
        io.MouseWheel = 0f;   // used here: the host doesn't also step the dashboard's text size
        StepTextSize(dir);
    }

    private void StepTextSize(int dir)
    {
        int pct = (int)MathF.Round(RynthAiDashboardState.ClassicTextScale * 10f) * 10 + dir * 10;
        RynthAiDashboardState.SetClassicTextScale(pct / 100f);
        _note = "Text size " + (int)MathF.Round(RynthAiDashboardState.ClassicTextScale * 100f) + "%  (Ctrl+wheel)";
        _noteUntil = Environment.TickCount64 + 1200;
    }

    // ── The top row: tabs, drag space, buttons ──────────────────────────

    /// <summary>Draws the top row; returns the width the tabs and buttons need (screen px).</summary>
    private float TopRow(ImDrawListPtr dl, Vector2 o, float w, RynthAiSnapshot raw, bool minimized, int open, int visible)
    {
        float h = Px(TabH);
        float btn = Px(18), by = o.Y + (h - btn) * 0.5f;

        // Buttons at the right: pop out / dock back, Modern look, minimize / expand, close.
        float bx = o.X + w - Px(4) - btn;
        if (CloseButton("##cl_close", new Vector2(bx, by), btn))
            ImGuiPanelHost.Close(RynthAiFace.Title);
        SafeImGui.SetItemTooltip("Close");
        bx -= btn + Px(2);
        if (TitleIcon("##cl_min", minimized ? PhosphorIcons.ArrowsOutLineVertical : PhosphorIcons.ArrowsInLineVertical, new Vector2(bx, by), btn))
            RynthAiDashboardState.SetMinimized(!minimized);
        SafeImGui.SetItemTooltip(minimized ? "Expand" : "Minimize");
        bx -= btn + Px(2);
        if (TitleIcon("##cl_modern", PhosphorIcons.SquaresFour, new Vector2(bx, by), btn))
            RynthAiFace.SwitchLook(classic: false);
        SafeImGui.SetItemTooltip("Modern look (the compact dashboard)");
        if (PanelRouter.CanPopOut)
        {
            // Out of the client into a window of its own, and back (2026-12-12; the Modern look's chip does the same).
            bx -= btn + Px(2);
            if (TitleIcon("##cl_pop", ImGuiPanelHost.PopOutGlyph, new Vector2(bx, by), btn))
                ImGuiPanelHost.TogglePopOut(RynthAiFace.Title);
            SafeImGui.SetItemTooltip(ImGuiPanelHost.PopOutTooltip);
        }
        float buttonsLeft = bx - Px(4);
        float buttonsW = o.X + w - buttonsLeft;

        float x = o.X + Px(2);
        if (minimized)
        {
            // "RynthAi", then running/stopped and the profile.
            TextMid(dl, x + Px(4), o.Y, h, "RynthAi", Gold, 11, bold: true);
            float tx = x + Px(4) + Measure("RynthAi", 11, true).X + Px(8);
            string sub = (raw.MacroRunning ? "running" : "stopped") + " · " + (_ctx.View?.ProfileText ?? "Default");
            TextClip(dl, tx, o.Y, h, buttonsLeft, sub, raw.MacroRunning ? Green : Dim, 10);
            x = tx + Measure(sub, 10).X;
        }
        else
        {
            for (int i = 0; i < visible; i++)
            {
                float tw = TabWidth(_tabs[i].Name);
                if (Tab("##cl_tab" + i, _tabs[i].Name, new Vector2(MathF.Round(x), o.Y), MathF.Round(tw), h, i == open))
                    RynthAiDashboardState.SetClassicTab(i);
                x += tw;
            }
        }

        // Drag surface: between the tabs and the buttons. Right-click: the window's size.
        float dragX = x + Px(2);
        if (buttonsLeft - dragX > 1)
        {
            ImGuiNET.ImGui.SetCursorScreenPos(new Vector2(dragX, o.Y));
            ImGuiNET.ImGui.InvisibleButton("##cl_drag", new Vector2(buttonsLeft - dragX, h));
            ImGuiPanelHost.DragWindowWithLastItem();
            SafeImGui.SetItemTooltip("Drag to move.  Right-click: text size, opacity and window size.  Ctrl+wheel: text size.");
            if (ImGuiNET.ImGui.IsItemClicked(ImGuiMouseButton.Right)) ImGuiNET.ImGui.OpenPopup(SizePopupId);
        }
        // Ctrl+wheel: the panel host steps its size (over any panel).
        return x - o.X + Px(40) + buttonsW;
    }

    private static bool TitleIcon(string id, string glyph, Vector2 pos, float size)
    {
        ImGuiNET.ImGui.SetCursorScreenPos(pos);
        bool clicked = ImGuiNET.ImGui.InvisibleButton(id, new Vector2(size, size));
        bool hot = ImGuiNET.ImGui.IsItemHovered();
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        if (hot) dl.AddRectFilled(pos, pos + new Vector2(size, size), Hover, Px(2));
        Icon(dl, glyph, pos, new Vector2(size, size), hot ? Accent : Dim);
        return clicked;
    }

    private void SizePopup()
    {
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.PopupBg, RynthTheme.Background);
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Border, Accent);
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(8, 8));
        bool open = ImGuiNET.ImGui.BeginPopup(SizePopupId);
        ImGuiNET.ImGui.PopStyleVar();
        ImGuiNET.ImGui.PopStyleColor(2);
        if (!open) return;
        try
        {
            int pct = (int)MathF.Round(RynthAiDashboardState.ClassicTextScale * 100f);
            ImGuiNET.ImGui.TextUnformatted("Text size");
            ImGuiNET.ImGui.BeginDisabled(pct <= RynthAiDashboardState.MinClassicText);
            if (ImGuiNET.ImGui.Button(" - ##ct_smaller")) StepTextSize(-1);
            ImGuiNET.ImGui.EndDisabled();
            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.BeginDisabled(pct >= RynthAiDashboardState.MaxClassicText);
            if (ImGuiNET.ImGui.Button(" + ##ct_bigger")) StepTextSize(1);
            ImGuiNET.ImGui.EndDisabled();
            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.AlignTextToFramePadding();
            ImGuiNET.ImGui.TextUnformatted(pct + "%");
            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.BeginDisabled(pct == RynthAiDashboardState.DefaultClassicText);
            if (ImGuiNET.ImGui.Button("Reset##ct_reset")) RynthAiDashboardState.SetClassicTextScale(RynthAiDashboardState.DefaultClassicText / 100f);
            ImGuiNET.ImGui.EndDisabled();
            ImGuiNET.ImGui.Spacing();
            // Background opacity: the panel's backgrounds only (text and buttons stay solid), 10% steps.
            int own = RynthAiDashboardState.ClassicOpacity;
            int op = own > 0 ? own : (int)MathF.Round(BgOpacity * 100f);
            ImGuiNET.ImGui.TextUnformatted("Background opacity");
            ImGuiNET.ImGui.BeginDisabled(op <= RynthAiDashboardState.MinClassicOpacity);
            if (ImGuiNET.ImGui.Button(" - ##co_less")) RynthAiDashboardState.SetClassicOpacity(Math.Max(RynthAiDashboardState.MinClassicOpacity, (op + 9) / 10 * 10 - 10));
            ImGuiNET.ImGui.EndDisabled();
            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.BeginDisabled(op >= RynthAiDashboardState.MaxClassicOpacity);
            if (ImGuiNET.ImGui.Button(" + ##co_more")) RynthAiDashboardState.SetClassicOpacity(Math.Min(RynthAiDashboardState.MaxClassicOpacity, op / 10 * 10 + 10));
            ImGuiNET.ImGui.EndDisabled();
            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.AlignTextToFramePadding();
            ImGuiNET.ImGui.TextUnformatted(op + "%");
            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.BeginDisabled(own == 0);
            if (ImGuiNET.ImGui.Button("Reset##co_reset")) RynthAiDashboardState.SetClassicOpacity(0);
            ImGuiNET.ImGui.EndDisabled();
            SafeImGui.SetItemTooltip("Back to RynthAi's Background Opacity setting");
            ImGuiNET.ImGui.Spacing();
            ImGuiNET.ImGui.TextUnformatted("Window size");
            bool custom = RynthAiDashboardState.ClassicSize.X > 0;
            ImGuiNET.ImGui.BeginDisabled(!custom);
            if (ImGuiNET.ImGui.Button("Back to the normal size##cw_reset")) RynthAiDashboardState.SetClassicSize(Vector2.Zero);
            ImGuiNET.ImGui.EndDisabled();
            ImGuiNET.ImGui.TextDisabled("Drag the bottom-right corner for more room. Ctrl+wheel: text size.");
        }
        finally { ImGuiNET.ImGui.EndPopup(); }
    }

    // ── Minimized: systems, Stop/Start, vitals ──────────────────────────

    private static readonly string[] ShortNames = { "Combat", "Buff", "Nav", "Loot", "Meta" };

    private static float CompactStrip(ImDrawListPtr dl, Vector2 o, float w, RynthAiView? view, RynthAiSnapshot raw)
    {
        float y = o.Y;
        // Five lights (subsystem toggles), then Stop / Start.
        float plateW = Px(46);
        float gemW = (w - plateW - Px(6)) / 5;
        for (int i = 0; i < 5; i++)
        {
            bool on = SubsystemOn(raw, i);
            if (Gem("##cl_cs" + i, ShortNames[i], new Vector2(o.X + i * gemW, y), gemW, on, 20))
                RynthAiCommands.SetSubsystemEnabled(i, !on);
            SafeImGui.SetItemTooltip(SubsystemNames[i] + (on ? " on. Click to turn it off." : " off. Click to turn it on."));
        }
        if (Plate("##cl_cs_run", raw.MacroRunning ? "Stop" : "Start", new Vector2(o.X + w - plateW, y + Px(1.5f))))
            RynthAiCommands.ToggleMacro();
        SafeImGui.SetItemTooltip(raw.MacroRunning ? "Macro running. Click to stop it." : "Macro stopped. Click to start it.");
        y += Px(24);

        VitalView hp = view?.Health ?? default, st = view?.Stamina ?? default, mn = view?.Mana ?? default;
        y = CompactVital(dl, o.X, y, w, Vital.Health, hp);
        y = CompactVital(dl, o.X, y, w, Vital.Stamina, st);
        y = CompactVital(dl, o.X, y, w, Vital.Mana, mn);
        return y - o.Y;
    }

    private static float CompactVital(ImDrawListPtr dl, float x, float y, float w, Vital vital, VitalView v)
    {
        float rowH = Px(22), valW = Px(36);
        Heart(dl, new Vector2(x, y - Px(1.5f)), vital);
        float mx = x + Px(28), mw = w - Px(28) - valW - Px(6);
        Meter(dl, new Vector2(mx, y + (rowH - Px(16)) * 0.5f), mw, vital, v.Fraction);
        TextRight(dl, x + w, y, rowH, (int)MathF.Round(v.Fraction * 100) + "%", Text, 10);
        return y + rowH;
    }

    internal static readonly string[] SubsystemNames = { "Combat", "Buffing", "Navigation", "Looting", "Meta" };

    internal static bool SubsystemOn(RynthAiSnapshot raw, int i) => i switch
    {
        0 => raw.CombatEnabled, 1 => raw.BuffingEnabled, 2 => raw.NavigationEnabled, 3 => raw.LootingEnabled, _ => raw.MetaEnabled,
    };
}
