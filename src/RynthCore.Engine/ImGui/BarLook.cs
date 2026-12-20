// ============================================================================
//  RynthCore.Engine - ImGui/BarLook.cs
//  The overlay bar's look, apart from the bar itself (ImGuiBar.cs) so rynth-host's bar draws the same
//  (RynthCore.HostUi links this file): the square button size, the known panels' Phosphor icons and the
//  letter fallback, the icon button (lit in the theme's accent while its window is open), and the bar
//  window's and buttons' styles. Pure drawing helpers: no state. AC thread (the host's render path there).
// ============================================================================

using System;
using System.Collections.Generic;
using System.Numerics;
using ImGuiNET;

namespace RynthCore.Engine.ImGuiBackend;

internal static class BarLook
{
    // Square buttons, logical px (x the DPI scale).
    public const float ButtonSize = 20f, ButtonGap = 3f;

    // Known panels' icons (DrakBot's where the same window exists); others show their first letter.
    internal static readonly Dictionary<string, string> PanelIcons = new(StringComparer.OrdinalIgnoreCase)
    {
        ["RynthAi"] = PhosphorIcons.Robot,
        ["Chat"] = PhosphorIcons.ChatCircleText,
        ["ChatFilters"] = PhosphorIcons.Funnel,
        ["Radar"] = PhosphorIcons.Compass,
        ["Vision"] = PhosphorIcons.Eye,
        ["Nav"] = PhosphorIcons.MapTrifold,
        ["RynthNav"] = PhosphorIcons.NavigationArrow,
        ["Tracker"] = PhosphorIcons.ChartLineUp,
        ["Lua"] = PhosphorIcons.FileCode,
        ["Settings"] = PhosphorIcons.Gear,
        ["Damage"] = PhosphorIcons.ChartBar,
        ["Meta"] = PhosphorIcons.ListChecks,
        ["Items"] = PhosphorIcons.Backpack,
        ["Loot Editor"] = PhosphorIcons.TreasureChest,
        ["Skills"] = PhosphorIcons.GraduationCap,
        ["Sense"] = PhosphorIcons.Binoculars,
        ["Status"] = PhosphorIcons.Info,
        ["Inventory"] = PhosphorIcons.Package,   // not Backpack: the dashboard's Items launcher has that
        ["Log"] = PhosphorIcons.TerminalWindow,
        ["Item Count"] = PhosphorIcons.Bag,
        ["Mini Remote"] = PhosphorIcons.SquaresFour,
        ["Characters"] = PhosphorIcons.UsersThree,
        ["Item Tool"] = PhosphorIcons.Wrench,   // RynthAi's chest looter + Quick give
        // Plugin windows with a bar button of their own (script windows, by title).
        ["RynthSort"] = PhosphorIcons.SortAscending,
        ["Oracle"] = PhosphorIcons.Sparkle,
        ["Global Inventory"] = PhosphorIcons.GlobeHemisphereWest,
        // RynthDefective's weapon picker showed the letter D (2026-12-02, report R-20261201-172835-d875),
        // beside the other D, DreamWeave Skills (RynthServers names its own icon now). The item bar
        // ("Defective") gets one too, should its button ever show: RynthDefective hides it where the
        // Shortcuts bar stands in.
        ["Defective"] = PhosphorIcons.Lightning,          // one-touch use
        ["Defective Weapons"] = PhosphorIcons.Sword,
    };

    /// <summary>A panel's bar icon: its Phosphor icon, else its first letter (letter = true).</summary>
    internal static string IconFor(string title, out bool letter)
    {
        letter = !PanelIcons.TryGetValue(title, out string? icon);
        if (!letter) return icon!;
        return FirstLetter(title);
    }

    /// <summary>The bar's letter fallback: the first letter or digit of <paramref name="text"/>, upper-cased, else "?".</summary>
    internal static string FirstLetter(string text)
    {
        foreach (char c in text)
            if (char.IsLetterOrDigit(c)) return char.ToUpperInvariant(c).ToString();
        return "?";
    }

    /// <summary>
    /// A square bar button (the bar's button style) with an icon, or a letter, centred on it.
    /// <paramref name="open"/>: its window is open, so it draws in the theme's accent.
    /// </summary>
    internal static bool IconButton(string id, ImFontPtr font, string icon, Vector2 size, uint color, bool open = false)
    {
        Vector2 at = ImGuiNET.ImGui.GetCursorScreenPos();
        if (open)
        {
            ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Button, RynthTheme.BarButtonOpen);
            ImGuiNET.ImGui.PushStyleColor(ImGuiCol.ButtonHovered, RynthTheme.BarButtonOpenHover);
            ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Border, RynthTheme.BarButtonOpenBorder);
        }
        bool clicked = ImGuiNET.ImGui.Button(id, size);
        if (open) ImGuiNET.ImGui.PopStyleColor(3);
        PhosphorIcons.DrawCentered(ImGuiNET.ImGui.GetWindowDrawList(), font, icon, at, size, color);
        return clicked;
    }

    internal static void PushBarWindowStyle(float s)
    {
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(4, 3) * s);
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(ButtonGap, ButtonGap) * s);
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, RynthTheme.BarRounding);
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.WindowBg, RynthTheme.BarBackground);
    }

    internal static void PopBarWindowStyle()
    {
        ImGuiNET.ImGui.PopStyleColor();
        ImGuiNET.ImGui.PopStyleVar(5);
    }

    internal static void PushBarButtonStyle(float s)
    {
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, Vector2.Zero);
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 1f);
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 2f);
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Button, RynthTheme.BarButton);
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.ButtonHovered, RynthTheme.FrameHover);
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.ButtonActive, RynthTheme.FrameActive);
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Border, RynthTheme.BarButtonBorder);
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, RynthTheme.BarText);
    }

    internal static void PopBarButtonStyle()
    {
        ImGuiNET.ImGui.PopStyleColor(5);
        ImGuiNET.ImGui.PopStyleVar(3);
    }
}
