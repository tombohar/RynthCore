// ============================================================================
//  RynthCore.Engine - UI/Data/MonsterSpellDefs.cs
//  The debuffs and spell shapes a monster rule can tick: their rule fields,
//  labels and tooltips, as every monster panel draws them. Part of
//  DamageCommands; in a file of its own, free of the plugin plumbing, so the
//  offline tests compile it as is (tools\MonsterPanelTests).
// ============================================================================

namespace RynthCore.Engine.UI.Data;

internal static partial class DamageCommands
{
    public static readonly (string Field, string Label, string Tip)[] DebuffDefs =
    {
        ("Imperil",     "Imperil",  "Imperil (Gossamer Flesh / Imperil Other)"),
        ("Vuln",        "Vuln",     "Vulnerability (element-matched)"),
        ("Fester",      "Fester",   "Fester (Decrepitude's Grasp / Fester Other)"),
        ("Yield",       "Yield",    "Yield (Magic Yield Other)"),
        ("Broadside",   "Broadside","Broadside (Missile Weapons Ineptitude)"),
        ("GravityWell", "Gravity",  "Gravity Well (Vulnerability Other)"),
    };

    /// <summary>The Void debuffs, cast with Void Magic (a character without it skips them). Drawn
    /// as their own group: the faces lay DebuffDefs out in one row.</summary>
    public static readonly (string Field, string Label, string Tip)[] VoidDebuffDefs =
    {
        ("Corrosion",        "Corrosion",   "Corrosion: Nether damage over about 15 seconds.\nA Void projectile; the damage starts when it hits."),
        ("Corruption",       "Corruption",  "Corruption: Nether damage over about 30 seconds.\nA Void blast (a spread of projectiles); the damage starts when it hits."),
        ("DestructiveCurse", "Destructive", "Destructive Curse: Nether damage over about 30 seconds."),
        ("WeakeningCurse",   "Weakening",   "Weakening Curse: the monster does less damage (15 seconds)."),
        ("FesteringCurse",   "Festering",   "Festering Curse: the monster is healed less (30 seconds)."),
    };

    public static readonly (string Field, string Label, string Tip)[] ShapeDefs =
    {
        ("UseArc",    "Arc",    "Arc spells"),
        ("UseBolt",   "Bolt",   "Bolt spells (default)"),
        ("UseRing",   "Ring",   "Ring spells"),
        ("UseStreak", "Streak", "Streak spells"),
        ("UseBlast",  "Blast",  "Blast spells (Flame Blast, Frost Blast...): a spread of projectiles, from level III.\n" +
                                "Used instead of Bolt when both are on (Arc and Streak come first). A character who knows\n" +
                                "no blast of the element casts its Bolt."),
        ("UseWall",   "Wall",   "Wall spells (Slithering Flames, Os' Wall...): a line of projectiles straight ahead.\n" +
                                "Cast only when Wall Range is on and Min Wall Targets monsters stand in the wall's path to\n" +
                                "the target; RynthAi turns to face the target first. Otherwise the monster's other shape, or a bolt."),
    };
}
