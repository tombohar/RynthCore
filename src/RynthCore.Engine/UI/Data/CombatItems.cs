// ============================================================================
//  RynthCore.Engine - UI/Data/CombatItems.cs
//  The Items list as the Monsters panel's weapon and off hand pickers get it
//  from RynthAi (RynthPluginGetCombatWeaponsJson), and what each picker offers.
//  Pure, so tools\MonsterPanelTests compiles it as is.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

namespace RynthCore.Engine.UI.Data;

/// <summary>A listed item. Kind is "weapon", "shield", "wand" or "launcher"; "" from a RynthAi
/// that doesn't say.</summary>
internal readonly record struct CombatItem(uint Id, string Name, string Kind);

/// <summary>The pickers' lists, each sorted by name. All: every listed item and learned weapon
/// (names are looked up here). MainHand: the weapon pickers'. OffHand: the off hand pickers'.</summary>
internal readonly record struct CombatChoices(
    List<(uint Id, string Name)> All, List<(uint Id, string Name)> MainHand, List<(uint Id, string Name)> OffHand);

internal static class CombatItems
{
    private const string Shield = "shield", Wand = "wand", Launcher = "launcher";

    private static bool Is(CombatItem item, string kind) => item.Kind.Equals(kind, StringComparison.OrdinalIgnoreCase);

    /// <summary>[{"id":..,"name":..,"kind":..}], kind optional. An entry whose id isn't a number is left
    /// out; what parses before any other bad entry is kept.</summary>
    public static List<CombatItem> Parse(string json)
    {
        var list = new List<CombatItem>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            foreach (JsonElement e in doc.RootElement.EnumerateArray())
            {
                string kind = e.TryGetProperty("kind", out JsonElement k) && k.ValueKind == JsonValueKind.String ? k.GetString() ?? "" : "";
                if (!e.TryGetProperty("id", out JsonElement id) || id.ValueKind != JsonValueKind.Number || !id.TryGetInt64(out long wid)) continue;
                list.Add(new CombatItem((uint)wid, e.GetProperty("name").GetString() ?? "", kind.Trim()));
            }
        }
        catch { }
        return list;
    }

    /// <summary>RynthAi's " (missing)" on a listed item the character no longer carries.</summary>
    public const string MissingSuffix = " (missing)";

    /// <summary>
    /// What the pickers offer, from the listed items and the weapons the learned numbers name.
    /// With kinds given, a weapon picker leaves out shields, and an off hand picker leaves out
    /// wands and launchers and offers listed items only (RynthAi takes no other off hand, and a
    /// learned weapon that isn't listed has no kind). With none given (an older RynthAi), both
    /// offer everything. An item of a kind not named here is offered by both.
    /// A learned weapon RynthAi can't name (sold, dropped or traded away: "Weapon 2147...") is only
    /// in All, for its name; the pickers leave it out. Listed items RynthAi marks " (missing)" sort
    /// after the carried ones. Two offered entries that still read the same get the low four hex
    /// digits of their ids ("#1A2B"); RynthAi tells its own listed twins apart before this.
    /// </summary>
    public static CombatChoices Choices(IReadOnlyList<CombatItem> items, IReadOnlyList<(uint Id, string Name)> learned)
    {
        bool kinds = false;
        foreach (CombatItem it in items)
            if (it.Kind.Length > 0) { kinds = true; break; }

        // Offered entries first, with where each goes, so twins are told apart in every list alike.
        var offered = new List<(uint Id, string Name, bool Main, bool Off)>();
        var all = new List<(uint Id, string Name)>();
        var seen = new HashSet<uint>();
        foreach (CombatItem it in items)
        {
            if (it.Id == 0 || !seen.Add(it.Id)) continue;
            offered.Add((it.Id, it.Name, !Is(it, Shield), !Is(it, Wand) && !Is(it, Launcher)));
        }
        foreach (var w in learned)
        {
            if (!seen.Add(w.Id)) continue;
            if (IsUnnamed(w.Id, w.Name)) { all.Add(w); continue; }
            offered.Add((w.Id, w.Name, true, !kinds));
        }

        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var o in offered) counts[o.Name] = counts.TryGetValue(o.Name, out int n) ? n + 1 : 1;

        var c = new CombatChoices(all, new(), new());
        foreach (var o in offered)
        {
            string name = counts[o.Name] > 1 ? Twin(o.Name, o.Id) : o.Name;
            var entry = (o.Id, name);
            c.All.Add(entry);
            if (o.Main) c.MainHand.Add(entry);
            if (o.Off) c.OffHand.Add(entry);
        }
        Comparison<(uint Id, string Name)> byName = (a, b) =>
        {
            int m = IsMissing(a.Name).CompareTo(IsMissing(b.Name));
            return m != 0 ? m : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
        };
        c.All.Sort(byName);
        c.MainHand.Sort(byName);
        c.OffHand.Sort(byName);
        return c;
    }

    /// <summary>A learned weapon's name RynthAi sends when the client no longer has it: "" or "Weapon &lt;id&gt;".</summary>
    public static bool IsUnnamed(uint id, string name) =>
        string.IsNullOrWhiteSpace(name) || name.Equals("Weapon " + id.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);

    private static bool IsMissing(string name) => name.EndsWith(MissingSuffix, StringComparison.Ordinal);

    /// <summary>"Name #1A2B", the tag ahead of " (missing)".</summary>
    private static string Twin(string name, uint id)
    {
        string tag = " #" + (id & 0xFFFF).ToString("X4", CultureInfo.InvariantCulture);
        return IsMissing(name) ? name.Substring(0, name.Length - MissingSuffix.Length) + tag + MissingSuffix : name + tag;
    }
}
