// ============================================================================
//  RynthCore.Engine - UI/Data/HeldOrder.cs
//  Keeping a list's rows where they are while the player aims at them, though
//  newer numbers would sort them otherwise. Pure, so tools\MonsterPanelTests
//  compiles it as is.
// ============================================================================

using System;
using System.Collections.Generic;

namespace RynthCore.Engine.UI.Data;

internal static class HeldOrder
{
    /// <summary>
    /// Puts the rows of <paramref name="sorted"/> that were in <paramref name="shownBefore"/> back
    /// in the order they had there; rows not shown before follow, in their sorted order. A row is
    /// the same one by <paramref name="key"/>, else by <paramref name="name"/> (the key of a row
    /// standing for several kinds of one monster can change).
    /// </summary>
    public static void Keep<T>(List<T> sorted, IReadOnlyList<T> shownBefore, Func<T, string> key, Func<T, string> name)
    {
        if (sorted.Count == 0 || shownBefore.Count == 0) return;
        var byKey = new Dictionary<string, int>(StringComparer.Ordinal);
        var byName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < shownBefore.Count; i++)
        {
            byKey.TryAdd(key(shownBefore[i]), i);
            byName.TryAdd(name(shownBefore[i]), i);
        }

        var place = new int[sorted.Count];
        var taken = new HashSet<int>();
        // Every key match first, so a match by name can't take another row's place.
        for (int i = 0; i < sorted.Count; i++)
            place[i] = byKey.TryGetValue(key(sorted[i]), out int at) && taken.Add(at) ? at : -1;
        for (int i = 0; i < sorted.Count; i++)
            if (place[i] < 0)
                place[i] = byName.TryGetValue(name(sorted[i]), out int at) && taken.Add(at) ? at : shownBefore.Count + i;

        var order = new int[sorted.Count];
        for (int i = 0; i < order.Length; i++) order[i] = i;
        Array.Sort(order, (a, b) => place[a].CompareTo(place[b]));   // places are all different
        var rows = sorted.ToArray();
        for (int i = 0; i < order.Length; i++) sorted[i] = rows[order[i]];
    }
}
