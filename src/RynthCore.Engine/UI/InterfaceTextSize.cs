// ============================================================================
//  RynthCore.Engine - UI/InterfaceTextSize.cs
//  The player's interface text size (a 2026-12-16 #rynthsuite Discord ask: "is there an
//  I'm blind button"): one PC-wide percentage, 75% to 200%, 100% by default (today's look),
//  that multiplies the engine's UI scale. The UI scale (EngineFrameController) is the DPI
//  scale times this factor, so it grows every ImGui window at once: the engine's panels,
//  the bar, plugin windows, pop-outs (their chrome and style), PanelSnap's reach. The two
//  per-panel sizes stack on top: a panel's own text size step (PanelTextScale) and the
//  chat's Font size multiply it, as they multiplied the DPI scale before.
//
//  Positions are not scaled by it: saved window places stay in logical units at the DPI
//  scale only (EngineFrameController.DpiScale, ImGuiPanelHost.PlacementScale), so a bigger
//  text size never pushes a window off the screen.
//
//  Stored in engine.json ("InterfaceTextSize", whole percent; EngineSettings), set in
//  Settings > Interface > Text Size. Pure (no ImGui, no files). Tests: tools/PanelTextScaleTests.
// ============================================================================

using System;
using System.Globalization;

namespace RynthCore.Engine.UI;

internal static class InterfaceTextSize
{
    /// <summary>The choices, in percent, smallest first.</summary>
    public static readonly int[] Percents = { 75, 90, 100, 110, 125, 150, 175, 200 };

    public const int DefaultPercent = 100;

    /// <summary>Picker labels, index = <see cref="ToIndex"/>.</summary>
    public static readonly string[] Names = BuildNames();

    private static string[] BuildNames()
    {
        var names = new string[Percents.Length];
        for (int i = 0; i < names.Length; i++) names[i] = Describe(Percents[i]);
        return names;
    }

    /// <summary>The choice nearest <paramref name="percent"/> (a hand-edited 80 becomes 75; 0, or less, is the default).</summary>
    public static int Clamp(int percent)
    {
        if (percent <= 0) return DefaultPercent;
        int best = Percents[0];
        foreach (int p in Percents)
            if (Math.Abs(p - percent) < Math.Abs(best - percent)) best = p;
        return best;
    }

    /// <summary>The picker index of <paramref name="percent"/> (snapped to a choice first).</summary>
    public static int ToIndex(int percent) => Array.IndexOf(Percents, Clamp(percent));

    /// <summary>The percent a picker index stands for (out of range is the nearest end).</summary>
    public static int FromIndex(int index) => Percents[Math.Clamp(index, 0, Percents.Length - 1)];

    /// <summary>The multiplier for a percent: 1.5 for 150.</summary>
    public static float Factor(int percent) => Clamp(percent) / 100f;

    /// <summary>The UI scale: the DPI scale (UiScale.ForWindow) times the text size.</summary>
    public static float Effective(float dpiScale, int percent) => (dpiScale > 0f ? dpiScale : 1f) * Factor(percent);

    /// <summary>"125%".</summary>
    public static string Describe(int percent) => percent.ToString(CultureInfo.InvariantCulture) + "%";
}
