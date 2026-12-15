// ============================================================================
//  RynthCore.Engine - UI/Data/MonsterRule.cs
//  One monster rule as RynthAi keeps it (RynthPluginGetMonstersJson /
//  RynthPluginSetMonstersJson). Nested in MonstersPanel, which the faces and the
//  JSON context name it by; in its own file, free of Avalonia, so the offline
//  tests of the rule logic compile it as is (tools\MonsterPanelTests).
// ============================================================================

using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RynthCore.Engine.UI.Panels;

internal static partial class MonstersPanel
{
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
        /// <summary>RynthAi's preferred loose ammo stack for this rule (0 = auto; a VirindiTank import
        /// sets it). The panels don't show it; it is here so that a save sends it back as it came.</summary>
        public int PreferredAmmoItemId { get; set; }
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

        // Inheritance and the picks (MonsterInherit). An older RynthAi sends none of these, and then
        // none is written back.

        /// <summary>The names of the fields this rule sets; null = every one. The others hold what
        /// the rule inherits, as RynthAi worked it out.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<string>? Set { get; set; }
        /// <summary>On the DEFAULT row, the list's version: 2 = the rules inherit, 3 = they hold the
        /// picks too.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int RulesSchema { get; set; }
        /// <summary>WeaponId's name and element and the id they were read from, filled by RynthAi.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? WeaponName { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? WeaponElement { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? WeaponNameId { get; set; }

        // The picks made in the Full view, kept apart from what the rule sets: they are for the
        // monster of exactly the rule's name and are never inherited.

        /// <summary>The weapon picked (on the DEFAULT row: the default weapon); WeaponId is a
        /// separate setting.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? WeaponPick { get; set; }
        /// <summary>WeaponPick's name and element and the id they were read from, filled by RynthAi.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? WeaponPickName { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? WeaponPickElement { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? WeaponPickNameId { get; set; }
        /// <summary>The off-hand item picked; OffhandId is a separate setting.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? OffhandPick { get; set; }
        /// <summary>The pet picked: "E:&lt;element&gt;" or "I:&lt;essence id&gt;".</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? PetPick { get; set; }

        /// <summary>The rule is there only to hold picks (MonsterInherit.IsPickRule): RynthAi says so
        /// of one it makes for that. A rule of the player's that happens to set nothing of its own
        /// does not have it, and covers monsters like any other.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool PicksOnly { get; set; }

        /// <summary>The fields this engine doesn't know, as they came, so that a save sends them
        /// back.</summary>
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? Unknown { get; set; }

        /// <summary>A copy to compare an edit against (the "Set" list and the unknown fields are
        /// shared).</summary>
        public Rule Clone() => (Rule)MemberwiseClone();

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
