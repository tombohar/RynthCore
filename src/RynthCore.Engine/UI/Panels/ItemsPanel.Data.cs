// ============================================================================
//  RynthCore.Engine — UI/Panels/ItemsPanel.Data.cs
//  The panel's data: the plugin's Items JSON (Payload, WeaponEntry ...) and its
//  serializer context. Pure, no Avalonia: rynth-host (RynthCore.HostUi) links it for the
//  dashboard's Classic Gear tab, without the Avalonia panel.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using RynthCore.Engine.UI.Data;

namespace RynthCore.Engine.UI.Panels;

[JsonSerializable(typeof(ItemsPanel.Payload))]
[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true, WriteIndented = false, IncludeFields = true)]
internal partial class ItemsPanelJsonContext : JsonSerializerContext { }

internal static partial class ItemsPanel
{
    internal sealed class Payload
    {
        [JsonPropertyName("weapons")]           public List<WeaponEntry>     Weapons           { get; set; } = new();
        [JsonPropertyName("consumables")]       public List<ConsumableEntry> Consumables       { get; set; } = new();
        [JsonPropertyName("enableManaTapping")] public bool                  EnableManaTapping { get; set; }
        [JsonPropertyName("manaTapMinMana")]    public int                   ManaTapMinMana    { get; set; } = 2500;
        [JsonPropertyName("manaStoneKeepCount")]public int                   ManaStoneKeepCount{ get; set; } = 5;
        // Mana tap with macro off (RynthAi from 2026-11-19). Null from an older plugin: the toggle is hidden.
        [JsonPropertyName("manaTapMacroOff")]   public bool?                 ManaTapMacroOff   { get; set; }
        [JsonPropertyName("currentTargetName")] public string                CurrentTargetName { get; set; } = string.Empty;
        /// <summary>
        /// Listed weapons the character no longer carries (not in the pack, not wielded), by id
        /// (RynthAi from 2026-10-11; empty from older plugins). Display only: RynthAi ignores
        /// it when the payload is saved back.
        /// </summary>
        [JsonPropertyName("missingIds")]        public List<int>             MissingIds        { get; set; } = new();
        // Null when the plugin predates shields (RynthAi < 0.6.20); the plugin then ignores it on write-back.
        [JsonPropertyName("autoEquipShield")]   public bool?                 AutoEquipShield   { get; set; }
    }

    internal sealed class WeaponEntry
    {
        [JsonPropertyName("id")]      public int    Id      { get; set; }
        [JsonPropertyName("name")]    public string Name    { get; set; } = string.Empty;
        [JsonPropertyName("element")] public string Element { get; set; } = "Slash";
        // "Weapon" or "Shield" (older settings may hold "Loot"). Round-tripped untouched.
        [JsonPropertyName("action")]  public string Action  { get; set; } = "Weapon";
        // Melee, Missile, "War Magic", "Void Magic", Shield, Ammo, or "" (not known). Set by RynthAi for
        // display (the Items face groups by it); sent back untouched and ignored there.
        [JsonPropertyName("kind")]    public string Kind    { get; set; } = string.Empty;
        // True = "No buff" (RynthAi ItemRule.KeepBuffed off), sent for every entry by RynthAi and
        // applied back by it for shield entries only. Null = the plugin predates it: no toggle is
        // drawn, and none is written back (RynthAi keeps its saved value).
        [JsonPropertyName("noBuff")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? NoBuff { get; set; }

        // "Use for" of a caster row (RynthAi from 2026-11-29, ItemRule.UseFor): "Any", "Buffs" or "Debuffs" =
        // which caster buffing and the debuff detour take out. Sent for caster rows only (the faces' cue to draw
        // the picker), applied back by RynthAi; null = not a caster, or a plugin that predates it: no picker,
        // and nothing written back (RynthAi keeps its saved value).
        [JsonPropertyName("useFor")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? UseFor { get; set; }

        public bool IsShield => string.Equals(Action, ItemsCommands.ShieldAction, StringComparison.OrdinalIgnoreCase);

        /// <summary>The faces draw their "Use for" picker: a caster row (not a shield) from a plugin that sends the field.</summary>
        [JsonIgnore] public bool ShowsUseFor => !IsShield && UseFor != null;

        /// <summary>The faces draw their "No buff" toggle: a shield entry (Action "Shield", the only
        /// kind RynthAi applies it to) from a plugin that sends the field.</summary>
        [JsonIgnore] public bool ShowsNoBuff => IsShield && NoBuff.HasValue;
    }

    internal sealed class ConsumableEntry
    {
        [JsonPropertyName("id")]   public int    Id   { get; set; }
        [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
        [JsonPropertyName("type")] public string Type { get; set; } = "General";
    }

}
