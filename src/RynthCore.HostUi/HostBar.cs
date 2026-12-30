// ============================================================================
//  RynthCore.HostUi - HostBar.cs
//  rynth-host's "Rynth" bar in the look of the game's (ImGui/ImGuiBar.cs, through the linked
//  ImGui/BarLook.cs): the grip in the RC label's green (drag it to move the bar), the fold caret,
//  then square Phosphor icon buttons with the names in tooltips, lit in the theme's accent while
//  their window is open, in the rows the player set (Settings > Display; BarLayout).
//
//  Its buttons, in the game's order: the engine panels rynth-host has a face for and the game's bar
//  gives a button (EnginePanels), then the plugins' windows with "bar", then the plugins' script
//  windows. Left out next to the game's: RL and pop out (no hot reload or pop-outs here), the grip's
//  menu (bar size) and the bar icon dropdowns ("barMenu"). It starts at the left edge (Start)
//  until the player drags it; RemoteWindows remembers where (BarPlace). Runs on RemoteUi's render path, with its ImGui context current.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Numerics;
using ImGuiNET;
using RynthCore.Engine;
using RynthCore.Engine.ImGuiBackend;
using static RynthCore.Engine.ImGuiBackend.BarLook;

namespace RynthCore.HostUi;

public static class HostBar
{
    /// <summary>One bar button: <paramref name="Icon"/> is a Phosphor glyph, or "" for the title's known icon or letter.</summary>
    public sealed record Button(string Id, string Title, string Icon, bool Open);

    private const ImGuiWindowFlags Flags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize
        | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoMove
        | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoFocusOnAppearing
        | ImGuiWindowFlags.NoBringToFrontOnFocus | ImGuiWindowFlags.NoNav;

    /// <summary>
    /// Where the bar sits until it is dragged, at 100%: the left edge, under the corner where DreamWeave Web has its own icons
    /// (they covered the grip at 12, 12) and under RynthAi's dashboard as it first opens.
    /// </summary>
    public static readonly Vector2 Start = new(12f, 320f);

    private const string Tooltip = "Rynth (RynthHost)\nDrag here to move the bar.";

    /// <summary>
    /// The engine panels that get a bar button here, by the game bar's rules (ImGuiBar.EnsureButtons): Lua
    /// while RynthLua runs (its own button since it became a plugin); Inventory; Skills only while
    /// RynthOracle can't show its tabs (SkillsRouting.ShowSkillsBarIcon); Sense; Item Tool, RynthAi's chest looter;
    /// RynthNav while the RynthNav plugin runs (its panel: places, routes, the arrow);
    /// Settings only without RynthAi (otherwise RynthAi's launcher opens it). Not one a plugin's own window
    /// takes the place of (<paramref name="takenByPlugin"/>), and only ones rynth-host has a face for: the
    /// game's other panels (Chat, Radar, Status, Log, Mini Remote, ...) aren't here. Pure.
    /// </summary>
    public static List<string> EnginePanels(bool rynthAi, bool rynthLua, bool skillsIcon, Func<string, bool> takenByPlugin,
        bool rynthTracker = false, bool rynthNav = false)
    {
        var list = new List<string>();
        void Add(string title, bool wanted)
        {
            if (wanted && !takenByPlugin(title)) list.Add(title);
        }
        Add(Engine.ImGuiBackend.Panels.SettingsFace.Title, !rynthAi);
        Add(Engine.ImGuiBackend.Panels.LuaFace.Title, rynthLua);
        Add(Engine.ImGuiBackend.Panels.TrackerFace.Title, rynthTracker);
        Add(Engine.ImGuiBackend.Panels.InventoryFace.Title, true);
        Add(Engine.ImGuiBackend.Panels.SkillsFace.Title, skillsIcon);
        Add(Engine.ImGuiBackend.Panels.SenseFace.Title, true);
        Add(Engine.ImGuiBackend.Panels.ItemToolFace.Title, rynthAi);
        Add(Engine.ImGuiBackend.Panels.RynthNavFace.Title, rynthNav);
        return list;
    }

    /// <summary>
    /// Draws the bar; the <see cref="Button.Id"/> clicked this frame, or null. <paramref name="collapsed"/> is
    /// the fold caret's state (the caller keeps it). <paramref name="at"/>: where it has to go this frame, or null to
    /// stay. <paramref name="drawn"/> hears where it was drawn and how big. Nothing is drawn without buttons.
    /// </summary>
    public static string? Draw(IReadOnlyList<Button> buttons, float s, ref bool collapsed, Vector2? at = null,
        Action<Vector2, Vector2>? drawn = null)
    {
        if (buttons.Count == 0) return null;
        s = Math.Max(0.5f, s);
        if (at is { } p) ImGui.SetNextWindowPos(p, ImGuiCond.Always);
        else ImGui.SetNextWindowPos(Start * s, ImGuiCond.FirstUseEver);
        HostSnap? snap = HostSnap.Current;
        PushBarWindowStyle(s);
        string? clicked = null;
        bool begun = ImGui.Begin("Rynth##rwbar", Flags);
        try
        {
            if (begun) clicked = DrawContent(buttons, s, ref collapsed);
            // Windows snap to the bar, and the ones dropped against it move with it (HostSnap).
            if (begun) drawn?.Invoke(ImGui.GetWindowPos(), ImGui.GetWindowSize());
            if (begun) snap?.Report(HostSnap.BarKey, ImGui.GetWindowPos(), ImGui.GetWindowSize());
        }
        finally
        {
            ImGui.End();
            PopBarWindowStyle();
        }
        return clicked;
    }

    private static string? DrawContent(IReadOnlyList<Button> buttons, float s, ref bool collapsed)
    {
        var square = new Vector2(ButtonSize, ButtonSize) * s;
        ImDrawListPtr dl = ImGui.GetWindowDrawList();
        ImFontPtr iconFont = ImGuiFonts.Get(UiFont.Ui14);

        // The grip: drags the bar, kept on the screen.
        Vector2 gripPos = ImGui.GetCursorScreenPos();
        var gripSize = new Vector2(square.X * 0.8f, square.Y);
        ImGui.InvisibleButton("##bardrag", gripSize);
        if (ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left, 0f))
        {
            Vector2 display = ImGui.GetIO().DisplaySize;
            Vector2 size = ImGui.GetWindowSize();
            Vector2 next = ImGui.GetWindowPos() + ImGui.GetIO().MouseDelta;
            if (HostSnap.Current is { } snap)
                next = snap.Drag(HostSnap.BarKey, ImGui.GetWindowPos(), size, ImGui.GetIO().MouseDelta, display);
            else if (display.X > 1f && display.Y > 1f)
                next = new Vector2(Math.Clamp(next.X, 0f, Math.Max(0f, display.X - size.X)), Math.Clamp(next.Y, 0f, Math.Max(0f, display.Y - size.Y)));
            ImGui.SetWindowPos(next);
        }
        SafeImGui.SetItemTooltip(Tooltip);
        PhosphorIcons.DrawCentered(dl, iconFont, PhosphorIcons.DotsSixVertical, gripPos, gripSize, RynthTheme.RcLabel);

        // The fold caret: the bar folds to its grip and this caret.
        ImGui.SameLine(0, 0);
        Vector2 caretPos = ImGui.GetCursorScreenPos();
        var caretSize = new Vector2(square.X * 0.6f, square.Y);
        if (ImGui.InvisibleButton("##barcollapse", caretSize)) collapsed = !collapsed;
        bool caretHot = ImGui.IsItemHovered();
        SafeImGui.SetItemTooltip(collapsed ? "Show the bar" : "Fold the bar to this button");
        PhosphorIcons.DrawCentered(dl, iconFont, collapsed ? PhosphorIcons.CaretRight : PhosphorIcons.CaretLeft, caretPos, caretSize,
            caretHot ? RynthTheme.RcLabel : 0xFF9A9A9Au);
        if (collapsed) return null;

        // The icons, in the player's rows (each row starts under the first icon).
        int perRow = Engine.UI.BarLayout.PerRow(buttons.Count, ImGuiBar.Rows, ImGuiBar.MaxPerRow);
        ImGui.SameLine();
        float iconsX = ImGui.GetCursorPosX();
        ImFontPtr letterFont = ImGuiFonts.Get(UiFont.UiBold11);
        string? clicked = null;
        PushBarButtonStyle(s);
        for (int i = 0; i < buttons.Count; i++)
        {
            if (i > 0)
            {
                if (i % perRow != 0) ImGui.SameLine();
                else ImGui.SetCursorPosX(iconsX);
            }
            Button b = buttons[i];
            bool letter = false;
            string icon = b.Icon.Length > 0 ? b.Icon : IconFor(b.Title, out letter);
            if (IconButton("##hb_" + b.Id, letter ? letterFont : iconFont, icon, square, RynthTheme.BarText, b.Open))
                clicked = b.Id;
            SafeImGui.SetItemTooltip(b.Title);
        }
        PopBarButtonStyle();
        return clicked;
    }
}
