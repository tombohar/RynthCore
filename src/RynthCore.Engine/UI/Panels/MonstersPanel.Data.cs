// ============================================================================
//  RynthCore.Engine — UI/Panels/MonstersPanel.Data.cs
//  The panel's data: the plugin's Monsters JSON (Payload, Rule, CapturedInfo,
//  ItemRef) and its serializer context. Pure, no Avalonia: rynth-host
//  (RynthCore.HostUi) links it for the dashboard's Monsters and Damage pages,
//  without the Avalonia panel. Split from MonstersPanel.cs (no change in the engine).
// ============================================================================

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using RynthCore.Engine.Plugins;
using RynthCore.Engine.UI.Data;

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

    internal sealed class Rule
    {
        public string Name { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public string MatchExpression { get; set; } = string.Empty;
        public int Priority { get; set; } = 1;
        public string DamageType { get; set; } = "Auto";
        /// <summary>Auto, Melee, Missile, "War Magic" or "Void Magic": the kind of damage to fight with. Off in rules saved before 2026-10-16.</summary>
        public string PreferredDamage { get; set; } = "Auto";
        public int WeaponId { get; set; }
        public bool Fester { get; set; }
        public bool Broadside { get; set; }
        public bool GravityWell { get; set; }
        public bool Imperil { get; set; }
        public bool Yield { get; set; }
        public bool Vuln { get; set; }
        /// <summary>The Void debuffs (Void Magic): Corrosion, Corruption and Destructive Curse (Nether
        /// damage over time), Weakening Curse and Festering Curse. Off in rules saved before 2026-10-27.</summary>
        public bool Corrosion { get; set; }
        public bool Corruption { get; set; }
        public bool DestructiveCurse { get; set; }
        public bool WeakeningCurse { get; set; }
        public bool FesteringCurse { get; set; }
        public bool UseArc { get; set; }
        public bool UseRing { get; set; }
        public bool UseStreak { get; set; }
        public bool UseBolt { get; set; } = true;
        /// <summary>Blast spells (a spread of projectiles). Off in rules saved before 2026-10-03.</summary>
        public bool UseBlast { get; set; }
        /// <summary>Wall spells (RynthAi faces the target, then casts). Off in rules saved before 2026-10-08.</summary>
        public bool UseWall { get; set; }
        public string ExVuln { get; set; } = "None";
        public int OffhandId { get; set; }
        public string PetDamage { get; set; } = "PAuto";
        /// <summary>Debuffs the player typed in, comma separated (spell base or full names).</summary>
        public string CustomDebuffs { get; set; } = string.Empty;
        /// <summary>Melee/missile attack power for this monster: one of DamageData.AttackPowerModes
        /// ("Default" follows the DEFAULT line, which follows the global Power settings). Rules saved
        /// before 2026-10-12 load as Default.</summary>
        public string AttackPower { get; set; } = "Default";
        /// <summary>Pull-away kite for this monster: Default / Off / PullAway (RynthAi KiteModes).
        /// Default follows the DEFAULT line (Off on that line). Rules saved before 2026-10-16 load as Default.</summary>
        public string Kite { get; set; } = "Default";

        public bool GetToggle(string field) => field switch
        {
            "Fester"      => Fester,
            "Broadside"   => Broadside,
            "GravityWell" => GravityWell,
            "Imperil"     => Imperil,
            "Yield"       => Yield,
            "Vuln"        => Vuln,
            "Corrosion"        => Corrosion,
            "Corruption"       => Corruption,
            "DestructiveCurse" => DestructiveCurse,
            "WeakeningCurse"   => WeakeningCurse,
            "FesteringCurse"   => FesteringCurse,
            "UseArc"      => UseArc,
            "UseBolt"     => UseBolt,
            "UseRing"     => UseRing,
            "UseStreak"   => UseStreak,
            "UseBlast"    => UseBlast,
            "UseWall"     => UseWall,
            _             => false,
        };

        public void SetToggle(string field, bool v)
        {
            switch (field)
            {
                case "Fester":      Fester = v; break;
                case "Broadside":   Broadside = v; break;
                case "GravityWell": GravityWell = v; break;
                case "Imperil":     Imperil = v; break;
                case "Yield":       Yield = v; break;
                case "Vuln":        Vuln = v; break;
                case "Corrosion":        Corrosion = v; break;
                case "Corruption":       Corruption = v; break;
                case "DestructiveCurse": DestructiveCurse = v; break;
                case "WeakeningCurse":   WeakeningCurse = v; break;
                case "FesteringCurse":   FesteringCurse = v; break;
                case "UseArc":      UseArc = v; break;
                case "UseBolt":     UseBolt = v; break;
                case "UseRing":     UseRing = v; break;
                case "UseStreak":   UseStreak = v; break;
                case "UseBlast":    UseBlast = v; break;
                case "UseWall":     UseWall = v; break;
            }
        }
    }
}
