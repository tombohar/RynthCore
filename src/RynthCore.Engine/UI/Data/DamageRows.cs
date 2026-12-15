// ============================================================================
//  RynthCore.Engine - UI/Data/DamageRows.cs
//  The rows of RynthPluginGetMonsterDamageJson and how they are read. Pure, so
//  tools\MonsterPanelTests compiles it as is.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Text.Json;

namespace RynthCore.Engine.UI.Data;

/// <summary>One row of RynthPluginGetMonsterDamageJson (a monster, per weapon/element/tier key).</summary>
internal sealed class DamageRow
{
    public uint Wcid; public string Name = ""; public uint Wid; public string Weapon = "";
    public string Elem = ""; public int Tier; public int Hp; public bool HpManual;
    /// <summary>Hp is an estimate: tier 0's plus the tier's scaling (that tier not appraised yet).</summary>
    public bool HpEst;
    public double Crit; public int CritN; public double NonCrit; public int NonCritN;
    public double Casts; public int Kills; public string Key = "";
    /// <summary>Every wcid of a row of several kinds (monsters of one name, e.g. retail's five
    /// Rampagers), ascending; empty for one kind. Wcid is the one edits and details go to; the
    /// plugin applies an edit to all of them.</summary>
    public uint[] Wcids = Array.Empty<uint>();
    /// <summary>Per-monster (wcid) weapon state, the same on every row of a wcid.</summary>
    public uint AssignedWid; public string AssignedWeapon = "";
    public uint BestWid; public string BestWeapon = "";
    public uint AssignedOff; public string AssignedOffName = "";
    public string Pet = ""; public string PetLabel = "Auto";
    /// <summary>What the monster takes most damage from ("Bludgeon 1.0, Pierce 0.86") and where that came from.</summary>
    public string Weak = ""; public string WeakSrc = "";
    /// <summary>The counted kills or hits a learned weakness rests on ("weakN"); 0 when not sent.</summary>
    public int WeakSamples;
    /// <summary>Seconds per kill and hit rate (0-1) over every weapon; -1 = not learned yet.</summary>
    public double SecKill = -1, HitRate = -1;
    /// <summary>The monster being fought (or selected) right now.</summary>
    public bool Targeted;
    /// <summary>One of these is on the player's landblock.</summary>
    public bool Nearby;
    /// <summary>RynthAi's word on the rule covering this monster (the row's optional "rule",
    /// "ruleFrom" and "instead"); null from an older plugin, and on the DEFAULT line.</summary>
    public MonsterRuleLogic.SentRule? Rule;
    public List<DamageTierStat> Tiers = new();
    /// <summary>The synthetic top "Default" line (wcid 0).</summary>
    public bool IsDefault;
    /// <summary>Evades, resists, attacks and spells both ways since login (the row's optional "mstats",
    /// DamageRowStats.cs); null when the plugin sends none.</summary>
    public DamageRowStats? Stats;
    /// <summary>The weapons used against it, best first (the row's optional "wuse", DamageWeaponUse.cs):
    /// sent only for rows the panel has expanded; null when not sent.</summary>
    public List<DamageWeaponUse>? WeaponUses;
}

internal sealed class DamageTierStat
{
    public int Tier; public string Elem = ""; public string Weapon = "";
    public double Crit; public int CritN; public double NonCrit; public int NonCritN;
    public double Casts; public int Kills;
}

internal static class DamageRows
{
    /// <summary>The rows that can be read. An optional value of another kind than asked for (null,
    /// or text for a number) counts as not sent; a row that can't be read is left out by itself.</summary>
    public static List<DamageRow> Parse(string json)
    {
        var list = new List<DamageRow>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            foreach (JsonElement e in doc.RootElement.EnumerateArray())
            try
            {
                var row = new DamageRow
                {
                    Wcid = (uint)e.GetProperty("wcid").GetInt64(),
                    Name = e.GetProperty("name").GetString() ?? "",
                    Wid = (uint)e.GetProperty("wid").GetInt64(),
                    Weapon = e.GetProperty("weapon").GetString() ?? "",
                    Elem = e.GetProperty("elem").GetString() ?? "",
                    Tier = e.GetProperty("tier").GetInt32(),
                    Hp = e.GetProperty("hp").GetInt32(),
                    HpManual = e.GetProperty("hpManual").GetBoolean(),
                    Crit = e.GetProperty("crit").GetDouble(),
                    CritN = e.GetProperty("critN").GetInt32(),
                    NonCrit = e.GetProperty("noncrit").GetDouble(),
                    NonCritN = e.GetProperty("noncritN").GetInt32(),
                    Casts = e.GetProperty("casts").GetDouble(),
                    Kills = e.GetProperty("kills").GetInt32(),
                    Key = e.GetProperty("key").GetString() ?? "",
                };
                // Optional fields: an older plugin omits them.
                if (Whole(e, "assignedWid") is { } aw) row.AssignedWid = (uint)aw;
                row.AssignedWeapon = Text(e, "assignedWeapon") ?? "";
                if (Whole(e, "bestWid") is { } bw) row.BestWid = (uint)bw;
                row.BestWeapon = Text(e, "bestWeapon") ?? "";
                if (Whole(e, "assignedOff") is { } ao) row.AssignedOff = (uint)ao;
                row.AssignedOffName = Text(e, "assignedOffName") ?? "";
                row.IsDefault = True(e, "isDefault");
                row.HpEst = True(e, "hpEst");
                if (e.TryGetProperty("wcids", out var wa) && wa.ValueKind == JsonValueKind.Array)
                {
                    var kinds = new List<uint>();
                    foreach (var w in wa.EnumerateArray())
                        if (w.ValueKind == JsonValueKind.Number && w.TryGetInt64(out long wl)) kinds.Add((uint)wl);
                    if (kinds.Count > 1) row.Wcids = kinds.ToArray();
                }
                row.Pet = Text(e, "pet") ?? "";
                row.PetLabel = Text(e, "petLabel") ?? "Auto";
                row.Weak = Text(e, "weak") ?? "";
                row.WeakSrc = Text(e, "weakSrc") ?? "";
                row.WeakSamples = MonsterFullView.SamplesSent(e);
                if (Real(e, "secKill") is { } sk) row.SecKill = sk;
                if (Real(e, "hitRate") is { } hr) row.HitRate = hr;
                row.Targeted = True(e, "targeted");
                row.Nearby = True(e, "nearby");
                row.Rule = MonsterRuleLogic.SentRule.Read(e);
                row.Stats = DamageRowStats.Parse(e);
                row.WeaponUses = DamageWeaponUse.Parse(e);
                if (e.TryGetProperty("tiers", out var tarr) && tarr.ValueKind == JsonValueKind.Array)
                    foreach (JsonElement te in tarr.EnumerateArray())
                        row.Tiers.Add(new DamageTierStat
                        {
                            Tier = te.GetProperty("tier").GetInt32(),
                            Elem = te.GetProperty("elem").GetString() ?? "",
                            Weapon = te.GetProperty("weapon").GetString() ?? "",
                            Crit = te.GetProperty("crit").GetDouble(),
                            CritN = te.GetProperty("critN").GetInt32(),
                            NonCrit = te.GetProperty("noncrit").GetDouble(),
                            NonCritN = te.GetProperty("noncritN").GetInt32(),
                            Casts = te.GetProperty("casts").GetDouble(),
                            Kills = te.GetProperty("kills").GetInt32(),
                        });
                list.Add(row);
            }
            catch { }
        }
        catch { }
        return list;
    }

    private static long? Whole(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long n) ? n : null;

    private static double? Real(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double n) ? n : null;

    private static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool True(JsonElement e, string name) => e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.True;
}
