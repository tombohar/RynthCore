// ============================================================================
//  RynthCore.HostUi - Shims/PanelDrawScale.cs
//  The engine's UI/PanelDrawScale (a frameless window's own size, plugin API v90
//  PanelScale) with the engine's numbers, kept in memory for this run. The engine
//  stores it for the whole PC and bakes a bigger font set for each size over 100%;
//  rynth-host sends its font atlas to the client in one frame (16 MiB at most), so
//  a size here doesn't add a bake: a window over 100% draws from the normal fonts.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Globalization;

namespace RynthCore.Engine.UI;

internal static class PanelDrawScale
{
    public const int Min = 30, Max = 250, Step = 10;

    /// <summary>Settings picker labels: index 0 follows the text size, then 30% ... 250%.</summary>
    public static readonly string[] Names = BuildNames();

    private static string[] BuildNames()
    {
        var list = new List<string> { "Text size" };
        for (int p = Min; p <= Max; p += Step) list.Add(p.ToString(CultureInfo.InvariantCulture) + "%");
        return list.ToArray();
    }

    public static int ToIndex(int percent) => percent <= 0 ? 0 : (Math.Clamp(percent, Min, Max) - Min) / Step + 1;
    public static int FromIndex(int index) => index <= 0 ? 0 : Min + (index - 1) * Step;

    private static readonly object Sync = new();
    private static readonly Dictionary<string, int> Scales = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The window's size in percent, 0 = it follows its text size.</summary>
    public static int Get(string title)
    {
        lock (Sync) return Scales.TryGetValue(title, out int p) ? p : 0;
    }

    /// <summary>Sets it (30-250, rounded to 10%), or 0 to follow the text size again.</summary>
    public static void Set(string title, int percent)
    {
        percent = percent <= 0 ? 0 : (int)Math.Round(Math.Clamp(percent, Min, Max) / (double)Step) * Step;
        lock (Sync)
        {
            if (percent == 0) Scales.Remove(title); else Scales[title] = percent;
        }
    }

    /// <summary>No extra bakes here (see the header).</summary>
    public static int FontStep(int percent, float fontScale) => 0;

    /// <summary>No extra bakes here (see the header).</summary>
    public static List<int> FontStepsInUse(float fontScale) => new();
}
