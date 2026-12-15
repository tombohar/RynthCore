// ============================================================================
//  RynthCore.Engine - UI/Data/MonsterPayload.cs
//  What RynthPluginGetMonstersJson sends and RynthPluginSetMonstersJson takes:
//  the monster rules and what goes with them, and how it is read and written.
//  The types are nested in MonstersPanel, which the faces name them by; free of
//  Avalonia, so the offline tests compile it as is (tools\MonsterPanelTests).
// ============================================================================

using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace RynthCore.Engine.UI.Panels;

[JsonSerializable(typeof(MonstersPanel.Payload))]
[JsonSerializable(typeof(List<MonstersPanel.Rule>))]
[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true, WriteIndented = false, IncludeFields = true)]
internal partial class MonstersPanelJsonContext : JsonSerializerContext { }

internal static partial class MonstersPanel
{
    internal sealed class Payload
    {
        [JsonPropertyName("rules")]             public List<Rule>     Rules     { get; set; } = new();
        [JsonPropertyName("items")]             public List<ItemRef>  Items     { get; set; } = new();
        [JsonPropertyName("currentTargetName")] public string         CurrentTargetName { get; set; } = string.Empty;
        [JsonPropertyName("captured")]          public Dictionary<string, CapturedInfo> Captured { get; set; } = new();
    }

    internal sealed class CapturedInfo
    {
        [JsonPropertyName("maxHealth")]    public uint   MaxHealth    { get; set; }
        [JsonPropertyName("armorLevel")]   public int    ArmorLevel   { get; set; }
        [JsonPropertyName("weakestType")]  public string WeakestType  { get; set; } = string.Empty;
        [JsonPropertyName("weakestValue")] public double WeakestValue { get; set; } = 1.0;
        [JsonPropertyName("samples")]      public int    Samples      { get; set; }
    }

    internal sealed class ItemRef
    {
        [JsonPropertyName("id")]   public int    Id   { get; set; }
        [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    }
}
