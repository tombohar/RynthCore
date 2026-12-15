// ============================================================================
//  RynthCore.Engine - UI/Data/MonsterDecision.cs
//  RynthAi's word on what it will do against one monster
//  (RynthPluginGetMonsterDecisionJson), made into the lines Monster Detail
//  shows. Every string is built here, once per answer. "value" and "why" are
//  RynthAi's own text and are only shown; the colour comes from "source", a
//  closed list. Pure, so tools\MonsterPanelTests compiles it as is.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

namespace RynthCore.Engine.UI.Data;

/// <summary>Where a decided value comes from, which is its colour.</summary>
internal enum DecisionTone
{
    /// <summary>A source this engine does not know.</summary>
    Plain,
    /// <summary>Picked for the monster, or set by its own rule.</summary>
    Own,
    /// <summary>A name rule (or one with a condition) that covers it.</summary>
    Named,
    /// <summary>The DEFAULT line, a setting, automatic, or nothing.</summary>
    Inherited,
    /// <summary>Worked out from the monster: learned, its weakness, a slayer weapon.</summary>
    Worked,
}

internal enum DecisionState
{
    /// <summary>RynthAi does not tell (an older plugin, or not loaded).</summary>
    Unavailable,
    /// <summary>Asked; RynthAi has not worked it out yet.</summary>
    Pending,
    /// <summary>RynthAi has nothing to say of this monster.</summary>
    Nothing,
    Answered,
}

/// <summary>One decided thing: what it is ("" for a further line of the same), the value, its colour,
/// and why.</summary>
internal sealed record DecisionLine(string Label, string Value, DecisionTone Tone, string Why);

internal sealed class MonsterDecision
{
    /// <summary>The monster asked about.</summary>
    public uint Wcid;
    public DecisionState State;
    /// <summary>The line over the entries: whether this is the monster being fought, or by name.</summary>
    public string Basis = "";
    /// <summary>The rules whose condition can take over; "" for none.</summary>
    public string Instead = "";
    public DecisionLine[] Lines = Array.Empty<DecisionLine>();
    /// <summary>The line on the spell shapes (also one of <see cref="Lines"/>); null = none given.</summary>
    public DecisionLine? Shapes;
    /// <summary>The weapons (and off hand) passed over, one line each, and the fold's label.</summary>
    public string[] Skipped = Array.Empty<string>();
    public string SkippedTitle = "";

    public const string LiveBasis = "About the one being fought: rule conditions are judged on it.";
    public const string NameBasis = "By name, not a fight: rule conditions are not judged.";

    public static DecisionTone ToneOf(string source) => source switch
    {
        "pick" or "own-rule" => DecisionTone.Own,
        "name-rule" => DecisionTone.Named,
        "default-rule" or "stored-default" or "setting" or "auto" or "none" => DecisionTone.Inherited,
        "learned" or "weakness" or "slayer" => DecisionTone.Worked,
        _ => DecisionTone.Plain,
    };

    public static string LabelOf(string key) => key switch
    {
        "rule" => "Rule",
        "priority" => "Priority",
        "weapon" => "Weapon",
        "element" => "Element",
        "prefer" => "Prefer",
        "offhand" => "Off hand",
        "pet" => "Pet",
        "power" => "Power",
        "kite" => "Kite",
        "debuff" => "Debuff",
        "shapes" => "Shapes",
        _ => key,
    };

    public static MonsterDecision Unavailable(uint wcid) => new() { Wcid = wcid, State = DecisionState.Unavailable };

    /// <summary>
    /// The export's answer to a question about <paramref name="wcid"/>, called
    /// <paramref name="name"/>. An answer about another monster (the question just changed) counts
    /// as not answered yet; a live one may name another wcid of the same name.
    /// </summary>
    public static MonsterDecision Read(string json, uint wcid, string name)
    {
        var d = new MonsterDecision { Wcid = wcid, State = DecisionState.Nothing };
        try
        {
            using var doc = JsonDocument.Parse(json);
            JsonElement r = doc.RootElement;
            if (r.TryGetProperty("pending", out JsonElement p) && p.ValueKind == JsonValueKind.True)
            {
                d.State = DecisionState.Pending;
                return d;
            }
            if (!r.TryGetProperty("entries", out JsonElement entries) || entries.ValueKind != JsonValueKind.Array) return d;
            if (Number(r, "wcid") != wcid && !Text(r, "name").Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                d.State = DecisionState.Pending;
                return d;
            }
            var lines = new List<DecisionLine>();
            string last = "";
            foreach (JsonElement e in entries.EnumerateArray())
            {
                string key = Text(e, "key");
                lines.Add(new DecisionLine(key == last ? "" : LabelOf(key), Text(e, "value"), ToneOf(Text(e, "source")), Text(e, "why")));
                if (key == "shapes") d.Shapes ??= lines[^1];
                last = key;
            }
            d.Lines = lines.ToArray();
            d.State = DecisionState.Answered;
            d.Basis = r.TryGetProperty("live", out JsonElement live) && live.ValueKind == JsonValueKind.True ? LiveBasis : NameBasis;
            var instead = new List<string>();
            if (r.TryGetProperty("instead", out JsonElement list) && list.ValueKind == JsonValueKind.Array)
                foreach (JsonElement e in list.EnumerateArray())
                    if (e.ValueKind == JsonValueKind.String) instead.Add(e.GetString()!);
            if (instead.Count > 0) d.Instead = "Can take over while its condition is true: " + string.Join(", ", instead);
            var skipped = new List<string>();
            if (r.TryGetProperty("skipped", out JsonElement passed) && passed.ValueKind == JsonValueKind.Array)
                foreach (JsonElement e in passed.EnumerateArray())
                    skipped.Add(SkippedLine(e));
            d.Skipped = skipped.ToArray();
            if (skipped.Count > 0) d.SkippedTitle = "Passed over (" + skipped.Count.ToString(CultureInfo.InvariantCulture) + ")###dec_skipped";
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { d.State = DecisionState.Nothing; }
        return d;
    }

    private static string SkippedLine(JsonElement e)
    {
        string item = Text(e, "name");
        if (item.Length == 0)
            item = "item 0x" + Number(e, "id").ToString("X8", CultureInfo.InvariantCulture);
        string from = Text(e, "from"), why = Text(e, "why");
        return item + (from.Length > 0 ? " (" + from + ")" : "") + (why.Length > 0 ? ": " + why : "");
    }

    private static long Number(JsonElement e, string property) =>
        e.TryGetProperty(property, out JsonElement v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long n) ? n : 0;

    private static string Text(JsonElement e, string property) =>
        e.TryGetProperty(property, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
}
