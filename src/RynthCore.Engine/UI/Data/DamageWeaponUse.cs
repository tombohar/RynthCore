// ============================================================================
//  RynthCore.Engine - UI/Data/DamageWeaponUse.cs
//  "Weapons used" under an expanded monster row of the Damage panel's list
//  (2026-12-11): per weapon, hits and misses (hit %) and seconds per kill
//  against that monster, from the row's optional "wuse" (RynthAi
//  RynthAiPlugin.DamageWeaponUse.cs), best first.
//
//  On demand: the list JSON is rebuilt every 500 ms, so RynthAi writes "wuse"
//  only on the rows the panel has expanded. DamageSource sends it their names
//  (RynthPluginSetDamageWeaponUseRows, ExpandedJson below) whenever the set
//  changes, and again after a plugin reload. A row without "wuse" is either not
//  asked for yet or from an older RynthAi.
//
//  Standalone (System.Text.Json only): tools\DamageRowStatsTests compiles it.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

namespace RynthCore.Engine.UI.Data;

/// <summary>One weapon's accuracy and fight length against a Damage-list row ("wuse").</summary>
internal sealed class DamageWeaponUse
{
    public uint Id;
    public string Weapon = "";
    public int Hits, Misses;
    /// <summary>Average seconds to kill with it (timed kills); -1 = none timed.</summary>
    public double Sec = -1;
    public int SecN;

    /// <summary>
    /// The row's "wuse", in RynthAi's order (best first); null when the row has none (not asked for,
    /// or an older RynthAi), empty when nothing was used on it yet. Bad entries are skipped.
    /// </summary>
    public static List<DamageWeaponUse>? Parse(JsonElement row)
    {
        if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty("wuse", out JsonElement arr)
            || arr.ValueKind != JsonValueKind.Array)
            return null;
        var list = new List<DamageWeaponUse>();
        foreach (JsonElement e in arr.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Object) continue;
            var u = new DamageWeaponUse();
            if (e.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.Number && id.TryGetInt64(out long l)
                && l > 0 && l <= uint.MaxValue)
                u.Id = (uint)l;
            if (e.TryGetProperty("weapon", out var w) && w.ValueKind == JsonValueKind.String) u.Weapon = w.GetString() ?? "";
            u.Hits = Count(e, "hits");
            u.Misses = Count(e, "misses");
            u.SecN = Count(e, "secN");
            if (e.TryGetProperty("sec", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetDouble(out double sec)
                && sec > 0 && u.SecN > 0)
                u.Sec = sec;
            if (u.Id == 0 && u.Weapon.Length == 0) continue;
            list.Add(u);
        }
        return list;
    }

    private static int Count(JsonElement e, string name)
        => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n) && n > 0 ? n : 0;

    /// <summary>The name shown: the plugin's, else "Weapon &lt;id&gt;".</summary>
    public string Name => Weapon.Length > 0 ? Weapon : "Weapon " + Id.ToString(CultureInfo.InvariantCulture);

    /// <summary>"82%" (hits of hits + misses), "—" with no attack recorded.</summary>
    public string HitText
    {
        get
        {
            int n = Hits + Misses;
            return n > 0 ? (100.0 * Hits / n).ToString("0", CultureInfo.InvariantCulture) + "%" : "—";
        }
    }

    /// <summary>"(41/9)": hits / misses.</summary>
    public string CountText => "(" + Hits.ToString(CultureInfo.InvariantCulture) + "/" + Misses.ToString(CultureInfo.InvariantCulture) + ")";

    /// <summary>"12.4 s" per kill, "—" with no timed kill.</summary>
    public string SecText => Sec > 0 ? Sec.ToString("0.0", CultureInfo.InvariantCulture) + " s" : "—";

    /// <summary>
    /// The expanded rows' names as RynthPluginSetDamageWeaponUseRows reads them: a JSON array,
    /// sorted (case-insensitive, duplicates dropped) so the same set is always the same text,
    /// at most <paramref name="max"/> names. Non-ASCII is escaped, so the ANSI hand-off keeps it.
    /// </summary>
    public static string ExpandedJson(IEnumerable<string> names, int max = 64)
    {
        var sorted = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string n in names)
            if (!string.IsNullOrEmpty(n) && sorted.Count < max) sorted.Add(n);
        using var ms = new System.IO.MemoryStream();
        using (var w = new Utf8JsonWriter(ms))   // default encoder: non-ASCII written as \uXXXX
        {
            w.WriteStartArray();
            foreach (string n in sorted) w.WriteStringValue(n);
            w.WriteEndArray();
        }
        return System.Text.Encoding.UTF8.GetString(ms.ToArray());
    }
}
