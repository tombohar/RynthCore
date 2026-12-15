// The sample data the pictures show, in the plugin's own JSON shapes so the engine parses it as it
// does RynthAi's: about 800 monsters, a Default rule, name rules, rules of single monsters, a rule
// with an expression, weapons and pets picked per monster, a current target and some nearby.

using System.Text.Json;
using Row = System.Collections.Generic.Dictionary<string, object>;

namespace MonsterPanelShots;

internal static class Sample
{
    private const uint Sword = 101, Mace = 102, Wand = 103, Bow = 104, Shield = 105, Claw = 106;

    private static readonly (uint Id, string Name, string Kind)[] Items =
    {
        (Sword, "Frost Great Sword of Testing", "weapon"), (Mace, "Acid Singularity Mace", "weapon"),
        (Wand, "Sample Sceptre", "wand"), (Bow, "Practice Longbow", "launcher"),
        (Shield, "Round Shield", "shield"), (Claw, "Flaming Claw", "weapon"),
    };

    private static string NameOf(uint id) => Array.Find(Items, i => i.Id == id).Name;

    public const string Target = "Olthoi Legionary";

    public static string ItemsJson() => JsonSerializer.Serialize(Items.Select(i => new { id = i.Id, name = i.Name, kind = i.Kind }));

    public static (string Key, string Name)[] Pets() => new[]
    {
        ("", "Auto"), ("E:Fire", "Fire"), ("E:Cold", "Cold"), ("E:Acid", "Acid"), ("I:201", "Sample Essence (Acid)"),
    };

    private static Row Monster(uint wcid, string name, int kills, int hp, string weak, double sec, uint best = Mace)
    {
        return new Row
        {
            ["wcid"] = wcid, ["name"] = name, ["wid"] = best, ["weapon"] = NameOf(best), ["elem"] = "Acid", ["tier"] = 7, ["hp"] = hp,
            ["hpManual"] = false, ["crit"] = 812.0, ["critN"] = 14, ["noncrit"] = 391.0, ["noncritN"] = 120, ["casts"] = 3.4,
            ["kills"] = kills, ["key"] = "k" + wcid, ["bestWid"] = best, ["bestWeapon"] = NameOf(best), ["weak"] = weak,
            ["weakSrc"] = "the monster's armor (appraised)", ["secKill"] = sec, ["hitRate"] = sec > 0 ? 0.87 : -1.0,
            ["tiers"] = new[]
            {
                new Row { ["tier"] = 7, ["elem"] = "Acid", ["weapon"] = NameOf(best), ["crit"] = 812.0, ["critN"] = 14,
                          ["noncrit"] = 391.0, ["noncritN"] = 120, ["casts"] = 3.4, ["kills"] = kills },
                new Row { ["tier"] = -6, ["elem"] = "Cold", ["weapon"] = NameOf(best), ["crit"] = 233.0, ["critN"] = 3,
                          ["noncrit"] = 140.0, ["noncritN"] = 41, ["casts"] = 6.0, ["kills"] = Math.Max(1, kills / 5) },
            },
        };
    }

    private static Row With(this Row row, params (string Key, object Value)[] more)
    {
        foreach (var (key, value) in more) row[key] = value;
        return row;
    }

    /// <summary>What RynthAi's resolver sends with a row: the covering rule by name only, whose it
    /// is, and the rules with a condition that take its place while true.</summary>
    private static Row Covered(Row row)
    {
        string name = (string)row["name"];
        string[] named = { "Olthoi", "Drudge", "Armoredillo", "Virindi", "Banderling", "Sclavus", "Lugian", "Reedshark", "Zefir", "Golem" };
        string? cover = Array.Find(named, n => name.Contains(n));
        row["rule"] = name == "Shadow Lieutenant" ? name : cover ?? "Default";
        row["ruleFrom"] = name == "Shadow Lieutenant" || cover == name ? "own" : cover != null ? "name" : "default";
        if (name == "Tusker Guard") row["instead"] = new[] { "Tusker" };
        if (name == "Banderling Scout") row["instead"] = new[] { name };
        return row;
    }

    private static Row Stats() => new()
    {
        ["sw"] = 61, ["ev"] = 14, ["sp"] = 30, ["rs"] = 3, ["at"] = 120, ["yev"] = 50, ["ysp"] = 8, ["yrs"] = 1, ["k"] = 22,
        ["dd"] = 48210, ["dt"] = 2210, ["xp"] = 27160000, ["xk"] = 22, ["cd"] = 4200, ["cn"] = 2,
        ["hsf"] = 21, ["dsf"] = 231, ["msf"] = 40, ["hnf"] = 8, ["dnf"] = 432, ["mnf"] = 88,
    };

    /// <summary><paramref name="salt"/> changes the numbers only (a new snapshot of the same monsters).</summary>
    public static string RowsJson(int salt = 0, bool inheriting = false)
    {
        var rows = new List<Row>
        {
            new()
            {
                ["wcid"] = 0, ["name"] = "Default", ["wid"] = 0, ["weapon"] = "", ["elem"] = "", ["tier"] = 0, ["hp"] = 0,
                ["hpManual"] = false, ["crit"] = 0.0, ["critN"] = 0, ["noncrit"] = 0.0, ["noncritN"] = 0, ["casts"] = 0.0,
                ["kills"] = 0, ["key"] = "default", ["isDefault"] = true, ["assignedWid"] = Sword, ["assignedWeapon"] = NameOf(Sword),
            },
            Monster(1001, Target, 214 + salt, 4200, "Bludgeon 1.0, Cold 0.9", 11.4)
                .With(("targeted", true), ("nearby", true), ("mstats", Stats())),
            Monster(1002, "Olthoi Soldier", 97 + salt, 3100, "Bludgeon 1.0, Fire 0.8", 9.1).With(("nearby", true)),
            Monster(1003, "Shadow Lieutenant", 41 + salt, 12500, "Slash 1.0", 31.7, Wand)
                .With(("nearby", true), ("hpManual", true), ("mstats", Stats())),
            Monster(1004, "Drudge Skulker", 388 + salt, 640, "Pierce 1.0, Slash 1.0", 2.8, Sword)
                .With(("nearby", true), ("weakSrc", "learned, then Drudge type"), ("weakN", 42), ("bestKills", 17)),
            Monster(1005, "Mosswart Mire Witch", 12 + salt, 2200, "Fire 1.0", 14.0, Claw)
                .With(("nearby", true), ("assignedWid", Claw), ("assignedWeapon", NameOf(Claw)),
                      ("assignedOff", Shield), ("assignedOffName", NameOf(Shield)), ("pet", "E:Fire"), ("petLabel", "Fire")),
            Monster(1006, "Tusker Guard", 5 + salt, 0, "", -1).With(("nearby", true), ("wid", 0u), ("bestWid", 0u), ("bestWeapon", "")),
            Monster(1007, "Armoredillo", 76 + salt, 1900, "Lightning 1.0, Acid 0.7", 8.2).With(("wcids", new uint[] { 1007, 1008, 1009 })),
            Monster(1010, "Banderling Scout", 3 + salt, 410, "Cold 1.0", 3.0).With(("nearby", true), ("hpEst", true)),
        };
        string[] kinds =
        {
            "Aerbax Shade", "Burun Hunter", "Carenzi Stalker", "Eater Ravener", "Fiun Mender", "Gromnie Hatchling", "Grievver Biter",
            "Lugian Boulderer", "Moarsman Priest", "Monouga Brute", "Mukkir Tracker", "Niffis Shellback", "Phyntos Swarmer",
            "Reedshark", "Sclavus Soldier", "Ursuin", "Virindi Servant", "Wasp Drone", "Zefir Gale", "Golem Sentry",
        };
        for (int i = rows.Count - 1; i < 793; i++)
        {
            string name = kinds[i % kinds.Length] + " " + (i / kinds.Length + 1).ToString("00");
            Row r = Monster((uint)(2000 + i), name, (i * 7) % 143 + salt, 300 + (i * 37) % 5200,
                (i % 3) switch { 0 => "Bludgeon 1.0, Pierce 0.86", 1 => "Fire 1.0", _ => "Cold 1.0, Slash 0.9" },
                i % 4 == 3 ? -1 : 2.0 + i % 23);
            if (i % 9 == 4) r.With(("assignedWid", Claw), ("assignedWeapon", NameOf(Claw)));
            if (i % 5 == 2) r.With(("mstats", Stats()));
            rows.Add(r);
        }
        foreach (Row row in rows.Skip(1)) Covered(row);
        if (inheriting)
            foreach (Row row in rows.Skip(1))
            {
                string name = (string)row["name"];
                if (name is "Drudge Skulker" or "Olthoi Soldier") row.With(("rule", name), ("ruleFrom", "own"));
            }
        return JsonSerializer.Serialize(rows);
    }

    /// <summary>The settings the Spells column speaks of: rings on, walls off, blasts on sight.</summary>
    public static string SettingsJson() =>
        JsonSerializer.Serialize(new { RingRange = 5, MinRingTargets = 4, WallRange = 0, MinWallTargets = 3, BlastRange = 0, MinBlastTargets = 3 });

    /// <summary>A server with difficulty tiers (RynthPluginGetAwakenedTierJson): the player stands in
    /// tier 2, which the rows describe.</summary>
    public static string TierJson() => JsonSerializer.Serialize(new { show = true, current = 2, view = 2, following = true, percent = 5.0, tiers = new[] { 0, 1, 2 } });

    /// <summary>Drudge Skulker's Monster Detail (RynthPluginGetMonsterDetailJson).</summary>
    public const uint DetailWcid = 1004;
    public const string DetailName = "Drudge Skulker";

    public static string DetailJson() => JsonSerializer.Serialize(new
    {
        wcid = DetailWcid, name = DetailName, hp = 640, hpSrc = "appraised", secKill = 2.8, hitRate = 0.91,
        weakSrc = "learned, then Drudge type", weakN = 42,
        weak = new[] { new { e = "Pierce", m = 1.0 }, new { e = "Slash", m = 1.0 }, new { e = "Fire", m = 0.8 } },
        casts = new[]
        {
            new { weapon = "Frost Great Sword of Testing", elem = "Slash", tier = 0, hits = 61, avg = 212.0, crit = 540.0, critN = 7,
                  noncrit = 170.0, noncritN = 54, casts = 2.1, kills = 29 },
        },
        weapons = new[] { new { weapon = "Frost Great Sword of Testing", hits = 61, misses = 6, sec = 2.8, secN = 17 } },
        summons = new[] { new { elem = "Fire", kills = 12, sec = 3.1 } },
        taken = new[] { new { elem = "Slash", hits = 22, avg = 41.0, max = 96.0 } },
    });

    /// <summary>Drudge Skulker's decision (RynthPluginGetMonsterDecisionJson).</summary>
    public static string DecisionJson()
    {
        static object Entry(string key, string value, string source, string why) => new { key, value, source, why };
        return JsonSerializer.Serialize(new
        {
            wcid = DetailWcid, name = DetailName, id = 0, live = false, rule = "Drudge", ruleFrom = "name", instead = Array.Empty<string>(),
            entries = new[]
            {
                Entry("rule", "Drudge", "name-rule", "'Drudge' is part of the monster's name"),
                Entry("priority", "3", "name-rule", "from Monsters rule 'Drudge'"),
                Entry("weapon", "Frost Great Sword of Testing", "learned", "learned: 2.8 s/kill over 17 kills vs Practice Longbow 6.0 s over 4"),
                Entry("element", "Slash", "weakness", "what hurts it most among what this character has"),
                Entry("prefer", "Auto", "auto", "neither the rule nor the DEFAULT row prefers a kind of damage"),
                Entry("offhand", "Round Shield", "pick", "picked for this monster"),
                Entry("pet", "none", "none", "Summon Pets is off, so none is summoned"),
                Entry("power", "melee Auto, missile Auto", "setting", "the Melee and Missile Power settings; no rule asks for another"),
                Entry("kite", "Off", "none", "no rule asks to pull it away"),
                Entry("debuff", "Imperil: Gossamer Flesh", "default-rule", "ticked on the Monsters DEFAULT row"),
                Entry("debuff", "Fester: not cast", "name-rule", "ticked on Monsters rule 'Drudge', but you know no Fester Other spell"),
                Entry("shapes", "Bolt", "name-rule", "from Monsters rule 'Drudge'"),
            },
            skipped = new[] { new { id = 2147485188u, name = "Spare Wand", from = "Damage tab", why = "not in the Items list" } },
        });
    }

    private static Row Rule(string name, int priority, params (string Key, object Value)[] more) =>
        new Row { ["Name"] = name, ["Priority"] = priority }.With(more);

    /// <summary>The rules as a RynthAi with inheritance sends them: each says which fields it sets
    /// (the rest carry what it inherits), the picks of the Full view among them. One monster's rule
    /// under a name rule, one that lets Default's Imperil go, and one that only holds picks.</summary>
    public static string InheritingRulesJson()
    {
        // Sets what it gives; the values after "carried" are what it inherits.
        static Row Own(string name, int priority, (string, object)[] sets, params (string, object)[] carried)
        {
            var set = new List<string> { "Priority" };
            set.AddRange(sets.Select(s => s.Item1).Where(k => k != "MatchExpression"));
            return Rule(name, priority, carried).With(sets).With(("Set", set));
        }
        static (string, object)[] S(params (string, object)[] fields) => fields;

        var rules = new List<Row>
        {
            Rule("Default", 1, ("DamageType", "Auto"), ("UseBolt", true), ("Imperil", true), ("Vuln", true), ("RulesSchema", 3), ("WeaponPick", (int)Sword)),
            Own("Olthoi", 5, S(("DamageType", "Acid"), ("UseRing", true), ("Yield", true), ("Fester", true), ("ExVuln", "Cold"), ("WeaponId", (int)Mace)),
                ("UseBolt", true), ("Imperil", true), ("Vuln", true)),
            Own("Olthoi Soldier", 9, S(("Imperil", false), ("AttackPower", "High")),
                ("DamageType", "Acid"), ("UseBolt", true), ("UseRing", true), ("Vuln", true), ("Yield", true), ("Fester", true), ("ExVuln", "Cold"),
                ("WeaponId", (int)Mace)),
            Own("Drudge", 3, S(("DamageType", "Pierce")), ("UseBolt", true), ("Imperil", true), ("Vuln", true)),
            Own("Drudge Skulker", 3, S(("WeaponId", (int)Sword), ("Kite", "PullAway"), ("PetDamage", "Acid"), ("Broadside", true)),
                ("DamageType", "Pierce"), ("UseBolt", true), ("Imperil", true), ("Vuln", true)),
            Rule("Mosswart Mire Witch", 1, ("UseBolt", true), ("Imperil", true), ("Vuln", true), ("WeaponPick", (int)Claw),
                ("OffhandPick", (int)Shield), ("PetPick", "E:Fire"), ("Set", Array.Empty<string>()), ("PicksOnly", true)),
            Own("Shadow Lieutenant", 8, S(("Corrosion", true), ("UseArc", true), ("PreferredDamage", "War Magic"), ("PetDamage", "Fire"),
                ("OffhandId", 2), ("WeaponId", (int)Wand)), ("UseBolt", true), ("Imperil", true), ("Vuln", true)),
            Own("Tusker", 2, S(("MatchExpression", "range>5"), ("UseStreak", true)), ("UseBolt", true), ("Imperil", true), ("Vuln", true)),
            Own("Virindi", 6, S(("DamageType", "Fire"), ("Broadside", true), ("GravityWell", true), ("CustomDebuffs", "Harm Other")),
                ("UseBolt", true), ("Imperil", true), ("Vuln", true)),
        };
        return JsonSerializer.Serialize(new
        {
            rules,
            items = Items.Select(i => new { id = (int)i.Id, name = i.Name }),
            currentTargetName = Target,
        });
    }

    public static string RulesJson()
    {
        var rules = new List<Row>
        {
            Rule("Default", 1, ("DamageType", "Auto"), ("UseBolt", true), ("Imperil", true), ("Vuln", true)),
            Rule("Olthoi", 5, ("DamageType", "Acid"), ("UseRing", true), ("Imperil", true), ("Vuln", true), ("Yield", true),
                ("Fester", true), ("ExVuln", "Cold"), ("WeaponId", (int)Mace)),
            Rule("Drudge", 3, ("UseBolt", true)),
            Rule("Shadow Lieutenant", 8, ("Imperil", true), ("Vuln", true), ("Corrosion", true), ("UseArc", true),
                ("PreferredDamage", "War Magic"), ("PetDamage", "Fire"), ("OffhandId", 2), ("WeaponId", (int)Wand)),
            Rule("Tusker", 2, ("MatchExpression", "range>5"), ("UseStreak", true), ("Imperil", true)),
            Rule("Armoredillo", 4, ("Imperil", true), ("CustomDebuffs", "Harm Other")),
            Rule("Virindi", 6, ("DamageType", "Fire"), ("Imperil", true), ("Broadside", true), ("GravityWell", true)),
            Rule("Banderling", 0),
            Rule("Banderling Scout", 7, ("MatchExpression", "range<8"), ("UseArc", true), ("Vuln", true)),
            Rule("Sclavus", 2, ("WeaponId", (int)Claw)),
            Rule("Lugian", 2, ("Vuln", true)),
            Rule("Reedshark", 1),
            Rule("Zefir", 3, ("DamageType", "Lightning")),
            Rule("Golem", 2, ("DamageType", "Bludgeon"), ("Imperil", true)),
        };
        return JsonSerializer.Serialize(new
        {
            rules,
            items = Items.Select(i => new { id = (int)i.Id, name = i.Name }),
            currentTargetName = Target,
        });
    }
}
