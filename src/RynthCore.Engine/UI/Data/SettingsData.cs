// ============================================================================
//  RynthCore.Engine - UI/Data/SettingsData.cs
//  RynthAi's Advanced Settings (docs/IMGUI_PARITY_PLAN.md §2.4): the payload,
//  its hub source and save command, and the row types of the ONE schema both
//  faces draw from (SettingsSchema.cs; UI/Panels/SettingsPanel.cs,
//  ImGui/Panels/SettingsFace.cs).
//
//  To add a setting: add the property to RynthAiSettings (it must match
//  RynthAi's SettingsBridgePayload) and a row to SettingsSchema.Tabs (SettingsSchema.cs). Both
//  faces pick it up. The payload always carries every property, so a save
//  can't send a field missing (RynthAi applied missing fields as 0, 2026-09-27).
// ============================================================================

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RynthCore.Engine.UI.Data;

/// <summary>Mirrors RynthAi's SettingsBridgePayload (RynthPluginGet/SetSettingsJson).</summary>
internal sealed class RynthAiSettings
{
    // Display
    public bool ShowTargetStaminaMana { get; set; }
    // UI
    public bool SuppressRetailRadar { get; set; }
    // No rows (RynthAi's plugin-drawn radar/chat windows are gone); kept so the payload
    // still carries them - a field missing from a save is applied as false.
    public bool ShowRynthRadar { get; set; }
    public bool RadarClickThrough { get; set; }
    // Retail-chatbox suppression is owned by the RynthChat plugin ("Hide retail chat"
    // in its gear menu); routing it through RynthAi's settings push fought that toggle.
    public bool ShowRynthChat { get; set; }
    public bool ChatClickThrough { get; set; }
    public bool SuppressRetailPowerbar { get; set; }
    // Misc
    public bool EnableFPSLimit { get; set; }
    public int TargetFPSFocused { get; set; } = 60;
    public int TargetFPSBackground { get; set; } = 30;
    public bool EnableAutocram { get; set; }
    /// <summary>RynthSort's auto-sort is on (RynthAi sends it; never saved): Auto Cram is greyed out and off.</summary>
    public bool AutoSortOn { get; set; }
    public bool PeaceModeWhenIdle { get; set; }
    // RynthAi's Weapons Back After Heals. Nullable: an older RynthAi doesn't send it, and the
    // engine then sends none back (a false would turn it off).
    public bool? RearmAfterVitals { get; set; }
    // RynthAi's Fast Weapon Swap and Keep Hunting After Death. Nullable: a RynthAi without them doesn't
    // send them, the rows stay hidden and nothing is sent back.
    public bool? FastWeaponSwap { get; set; }
    public bool? KeepHuntingAfterDeath { get; set; }
    public bool StartMacroOnLogin { get; set; }
    public bool PatrolOnLogin { get; set; }
    // RynthAi's Hunt On Login (2026-11-11). Nullable: a RynthAi without it doesn't send it, and then the row is
    // hidden and nothing is sent back. One or the other with Patrol On Login (RynthAi's LoginAutoStart).
    public bool? HuntOnLogin { get; set; }
    // RynthAi's Resume Meta After Reload (2026-11-07). Nullable: an older RynthAi doesn't send it,
    // and then the row is hidden and nothing is sent back.
    public bool? ResumeMetaOnReload { get; set; }
    // RynthAi's Escape Acid and Lava. Default on; an older RynthAi doesn't send it, and a missing
    // field must not read as "off".
    public bool EscapeHazards { get; set; } = true;
    // Decal bridge: stop RynthAi's macro when VTank's starts (one bot per client). Default on;
    // an older RynthAi doesn't send it, and a missing field must not read as "off".
    public bool YieldToVTank { get; set; } = true;
    public bool EnableRaycasting { get; set; } = true;   // RynthAi's own default (2026-11-05)
    public bool UseArcs { get => true; set { } }   // no setting since 2026-12-23: arrows fly an arc. Still sent, for an older RynthAi
    public float BowArcVelocity { get; set; } = 25f;
    public float MissileArcClearance { get; set; } = 0.5f;
    // Vendoring (RynthAi AutoVendor; defaults match LegacyUiSettings)
    public bool AutoVendorEnabled { get; set; }
    public bool AutoVendorEnableBuying { get; set; } = true;
    public bool AutoVendorEnableSelling { get; set; } = true;
    public bool AutoVendorTestMode { get; set; } = true;
    public bool AutoVendorThink { get; set; }
    public bool AutoVendorShowMerchantInfo { get; set; } = true;
    public bool AutoVendorOnlyFromMainPack { get; set; }
    public int AutoVendorTries { get; set; } = 4;
    public int AutoVendorTriesTime { get; set; } = 5000;
    public bool LosDebugLog { get; set; }
    // RynthAi's Show Line of Sight (2026-11-26, a testing aid, off by default). Null until RynthAi sends it;
    // a save sends null back, which RynthAi leaves alone (an older RynthAi: the row is hidden).
    public bool? ShowLosLine { get; set; }
    public float CrossbowArcVelocity { get; set; } = 40f;
    public float AtlatlArcVelocity { get; set; } = 22f;
    // Arc spells' horizontal speed: ACE flies every player arc at 40 m/s across the ground.
    public float MagicArcVelocity { get; set; } = 40f;
    public int BlacklistAttempts { get; set; } = 3;
    public int BlacklistTimeoutSec { get; set; } = 30;
    // Combat > Targeting > Cast Settle (ms) (a row since 2026-11-11) and Ranges > Disengage Range.
    public int BlacklistCastSettleMs { get; set; } = 1500;
    public int MonsterDisengageRange { get; set; }
    // Combat > Weapon Swaps (2026-11-11: RynthAi had them, the panel didn't). Null until RynthAi sends them;
    // a save sends null back, which RynthAi leaves alone. OffhandDefault is RynthAi's spelling: Auto, Shield,
    // Weapon or None.
    public int? WeaponSwapSettleMs { get; set; }
    public int? WeaponSwapMinHealthPct { get; set; }
    public int? WeaponSwapMinGainPct { get; set; }
    // RynthAi's Slayer Must Match Element (2026-12-08). Nullable: an older RynthAi doesn't send it, and
    // then the row is hidden and nothing is sent back.
    public bool? SlayerMatchesElement { get; set; }
    public bool? PreferDualWield { get; set; }
    public string? OffhandDefault { get; set; }
    // Combat > Targeting. Null until RynthAi sends them; an older RynthAi leaves them alone.
    public int? TargetSelection { get; set; }
    public bool? TargetLock { get; set; }
    // Fight the monster I select (RynthAi 2026-11-01). Null: a RynthAi without it; it leaves it alone.
    public bool? FightSelectedTarget { get; set; }
    // Melee through walls (RynthAi 2026-11-15, on by default). Null until RynthAi sends it; a save from an
    // engine with the row never sends null over an older RynthAi's value (it leaves an absent one alone).
    public bool? MeleeThroughWalls { get; set; }
    // Debuff every monster in range before attacking (RynthAi 2026-11-22, off by default). Null until RynthAi
    // sends it; a save sends null back, which RynthAi leaves alone.
    public bool? DebuffAllBeforeAttacking { get; set; }
    // Debuffs only (no attack spells) (RynthAi 2026-12-21, off by default). Null until RynthAi sends it.
    public bool? DebuffsOnly { get; set; }
    // Vulned monsters first (RynthAi 2026-12-21, off by default). Null until RynthAi sends it.
    public bool? VulnedFirst { get; set; }
    // Swap to a wand for debuffs, and its "Not while a monster is hitting you" (RynthAi 2026-11-29; off, and on
    // by default). Buffing > Buff with the best melee-defense wand (off by default). Null until RynthAi sends
    // them; a save sends null back, which RynthAi leaves alone.
    public bool? DebuffWithWandInMelee { get; set; }
    public bool? DebuffWandSkipWhenHit { get; set; }
    public bool? BuffWandPrefersDefense { get; set; }
    public int TargetNoProgressTimeoutSec { get; set; }
    public int GiveQueueIntervalMs { get; set; }   // 0 = each give as soon as the server answers the last (RynthAi's default)
    // Recharge
    public int HealAt { get; set; } = 60;
    public int RestamAt { get; set; } = 30;
    // Once a recharge starts under Re-stam At, recharge to this % (0 = one recharge; an older RynthAi doesn't send it).
    public int RestamTo { get; set; } = 0;
    public int GetManaAt { get; set; } = 40;
    public int TopOffHP { get; set; } = 95;
    public int TopOffStam { get; set; } = 95;
    public int TopOffMana { get; set; } = 95;
    public int HealOthersAt { get; set; } = 50;
    public int RestamOthersAt { get; set; } = 10;
    public int InfuseOthersAt { get; set; } = 10;
    // Heal Others (2026-12-14): the switch, the range and Infuse's own-mana floor. Null = a RynthAi without
    // Heal Others: its rows stay hidden and nothing is sent back.
    public bool? HealOthersOn { get; set; }
    public int? HealOthersRange { get; set; }
    public int? InfuseOthersMinOwnMana { get; set; }
    // Top off others (2026-12-18): null = a RynthAi without them, rows hidden.
    public int? HealOthersTo { get; set; }
    public int? RestamOthersTo { get; set; }
    public int? InfuseOthersTo { get; set; }
    // Kits, potions and safety stops
    public bool UsePotions { get; set; } = true;
    public bool UseBuffItems { get; set; } = true;
    public int MakeRationsBelow { get; set; } = 5;
    public bool UseKitsInMagicMode { get; set; } = true;
    public bool PeaceModeForKits { get; set; }
    public int KitMinSuccessPct { get; set; } = 70;
    public int StaminaKitMinSuccessPct { get; set; } = 70;   // a RynthAi that doesn't send it: 70
    public int EmergencyHealAt { get; set; } = 30;
    public int StaminaToHealthAt { get; set; } = 30;
    public int StaminaToHealthMinStamina { get; set; } = 20;
    public bool StopMacroOnDeath { get; set; }
    // RynthAi Leave Game On Death (2026-12-02): 0 off, 1 log out, 2 exit the game. Null until RynthAi sends it;
    // a save sends null back, which RynthAi leaves alone.
    public int? LeaveGameOnDeath { get; set; }
    // RynthAi Recall On Death: 0 off, 1 cast DeathRecallSpellId, 2 use the item named DeathRecallItem.
    // An older RynthAi ignores them.
    public int DeathRecallMode { get; set; }
    public int DeathRecallSpellId { get; set; } = 48;   // Primary Portal Recall
    public string DeathRecallItem { get; set; } = string.Empty;
    public bool StopMacroOnNoComponents { get; set; }
    // RynthAi's Show No Components Warning (2026-11-27, on by default) and Buffing's Use fellowship buffs
    // in a fellowship (off by default). Null until RynthAi sends them; a save sends null back, which RynthAi
    // leaves alone (an older RynthAi: the rows are hidden).
    public bool? ShowNoComponentsWarning { get; set; }
    public bool? UseFellowshipBuffs { get; set; }
    // Recall When Low On Components (RynthAi's RynthAiPlugin.LowComponents.cs). An older RynthAi ignores them.
    public bool LowCompsRecall { get; set; }
    public int LowCompsTaperMin { get; set; } = 10;
    public int LowCompsScarabMin { get; set; } = 2;
    public bool StopLootingWhenPackFull { get; set; } = true;
    public bool StopMacroWhenPackFull { get; set; }
    // Melee Combat
    public bool UseRecklessness { get; set; }
    public int MeleeAttackPower { get; set; } = -1;
    public int MeleeAttackHeight { get; set; } = 1;
    public int MissileAttackPower { get; set; } = -1;
    public int MissileAttackHeight { get; set; } = 1;
    // RynthAi's Dirty Fighting rotation (2026-11-11; its Dirty Fighting window, /ra dfheight): on/off, the order
    // the effects are put on ("HML" and the like) and the height once all three are on (0 Low, 1 Medium, 2 High,
    // -1 the Attack Height setting). Null until RynthAi sends them; a save then sends null, which it leaves alone.
    public bool? DfHeightRotation { get; set; }
    public string? DfHeightOrder { get; set; }
    public int? DfDefaultHeight { get; set; }
    public bool UseNativeAttack { get; set; } = true;
    public bool SummonPets { get; set; }
    public int PetMinMonsters { get; set; } = 1;
    // RynthAi's Variable attack power, environment-hit throttle and pull-away kite (2026-10-12 and
    // 2026-10-16; Silentkelpie's). Mirrors of RynthAi's own settings, nullable like the Vaulted
    // switch below: a RynthAi that predates them omits them, the rows stay hidden, and a save
    // sends null, which RynthAi leaves alone. Their defaults here are only what a row shows for a
    // value that arrived.
    public int? VariablePowerMin { get; set; }
    public int? VariablePowerMax { get; set; }
    public int? MissileEnvironmentResponse { get; set; }
    public int? MagicEnvironmentResponse { get; set; }
    public int? EnvironmentImpactLimit { get; set; }
    public int? EnvironmentImpactWindowSec { get; set; }
    public int? EnvironmentApproachMeters { get; set; }
    public int? EnvironmentMinDistance { get; set; }
    public int? EnvironmentSkipSec { get; set; }
    public int? KitePullMeters { get; set; }
    public bool? KiteTagFirst { get; set; }
    // Spell Combat
    public int SpellCastIntervalMs { get; set; } = 400;
    public int AttackSpellIntervalMs { get; set; } = 1500;
    public bool CastDispelSelf { get; set; }
    public int MinRingTargets { get; set; } = 4;
    public int BlastRange { get; set; }
    public int MinBlastTargets { get; set; } = 3;
    // RynthAi's wall override (2026-10-08). Nullable in RynthAi's payload: an engine without these
    // rows leaves its values alone.
    public int WallRange { get; set; }
    public int MinWallTargets { get; set; } = 3;
    public int MinSkillLevelTier1 { get; set; } = 35;
    public int MinSkillLevelTier2 { get; set; } = 85;
    public int MinSkillLevelTier3 { get; set; } = 135;
    public int MinSkillLevelTier4 { get; set; } = 185;
    public int MinSkillLevelTier5 { get; set; } = 235;
    public int MinSkillLevelTier6 { get; set; } = 285;
    public int MinSkillLevelTier7 { get; set; } = 335;
    public int MinSkillLevelTier8 { get; set; } = 435;
    // Ranges
    public int MonsterRange { get; set; } = 50;
    public int RingRange { get; set; } = 5;
    public int ApproachRange { get; set; } = 4;
    public double CorpseApproachRangeMax { get; set; } = 10.0;
    public double CorpseApproachRangeMin { get; set; } = 2.0;
    public bool? WalkToCorpseMin { get; set; }   // RynthAi 2026-12-11; absent (an older RynthAi) = row hidden
    // Navigation
    public bool BoostNavPriority { get; set; }
    /// <summary>
    /// RynthAi's "Vaulted Dungeons" setting: the master switch of RynthILT's Vaulted Dungeons keeper
    /// (Infinite Leaftide / ACECustom only), off by default. It lives in the RynthAi profile (this is
    /// only a mirror, so there is exactly one copy); RynthILT reads it from RynthAi. Nullable like
    /// the Nav panel's switches: a RynthAi that predates it omits it, the row then stays hidden and a
    /// save sends null, which RynthAi leaves alone.
    /// </summary>
    public bool? EnableVaultedDungeons { get; set; }
    public float FollowNavMin { get; set; } = 1.5f;
    public float NavRingThickness { get; set; } = 6f;
    public float NavLineThickness { get; set; } = 6f;
    public float NavHeightOffset { get; set; } = 0.05f;
    public float NavSlopeSink { get; set; } = 1.5f;
    public bool ShowTerrainPassability { get; set; } = true;
    // Nav3D extras (RynthAi NavOverlay), both off by default: 0 off, 1 numbers, 2 numbers and names.
    public int NavLabelMode { get; set; }
    public bool NavGuideLine { get; set; }
    // RynthAi NavMarkerRenderer: 0 Beacon, 1 Classic, and Beacon's motion. Nullable like the Nav panel's
    // switches: a RynthAi that predates them omits them, the rows then stay hidden and a save sends null.
    public int? NavMarkerStyle { get; set; }
    public bool? NavMarkerMotion { get; set; }
    // RynthAi NavResumeNearest: macro start, route loads and resuming after a pause that moved
    // the character head for the closest waypoint. On by default; an older plugin ignores it.
    public bool NavResumeNearest { get; set; } = true;
    // RynthAi NavOverlay.TrackBreadcrumbs / ShowRouteMarkers: the Nav panel's Breadcrumbs and Route
    // overlay switches, also on Settings > Navigation. Null = a RynthAi that doesn't send them: the
    // rows hide, and a save sends null back, which RynthAi reads as unchanged.
    public bool? TrackBreadcrumbs { get; set; }
    public bool? ShowRouteOverlay { get; set; }
    // RynthAi NavOverlay.ShowHud (the Nav HUD window, /ra navhud) and NavRecoveryEnabled (Find A Way Back
    // When Stuck). Null = a RynthAi that doesn't send them: the rows hide, and a save sends null back.
    public bool? ShowNavHud { get; set; }
    public bool? NavRecoveryEnabled { get; set; }
    // RynthAi dungeon patrol (/ra dunnav-patrol; RynthAi DungeonPatrolOptions). The defaults are
    // the patrol as it was before these settings; an older plugin ignores them.
    public int DunPatrolCoverage { get; set; }               // 0 whole dungeon, 1 loops only, 2 everything, 3 sweep
    public int DunPatrolSkipDeadEnds { get; set; } = 10;     // dead-end areas of up to this many cells skipped (0 = none)
    public bool DunPatrolAvoidFloors { get; set; } = true;   // lava/acid floor cells kept out of the patrol
    public float DunPatrolWallDistance { get; set; } = 1f;   // every patrol point this far from walls where there is room
    public float DunPatrolLookInSize { get; set; } = 10f;    // rooms this big the patrol only skirts get a walk to their middle
    public float DunPatrolSightYd { get; set; } = 20f;       // sweep: how far a monster notices you (lane spacing)
    // RynthAi outdoor hunt (/ra hunt; OutdoorHunt, 2026-10-23). Null = a RynthAi without it: the rows hide,
    // and a save sends null back, which RynthAi reads as unchanged.
    public float? OutdoorHuntRange { get; set; }             // yd from the character: how far the next monster may be
    public float? OutdoorHuntRadius { get; set; }            // yd from where the hunt started (0 = anywhere)
    public int? OutdoorHuntPick { get; set; }                // what it goes for: 0 nearest monster, 1 biggest pack, 2 most XP
    // RynthAi's monster location tracker (2026-12-11). Null = a RynthAi without it: the row hides.
    public bool? TrackMobLocations { get; set; }
    public bool OpenDoors { get; set; }
    public float OpenDoorRange { get; set; } = 5f;
    // RynthAi OpenDoorsOnPathOnly: Open Doors opens only a closed door on the path of travel. An older plugin ignores it.
    public bool OpenDoorsOnPathOnly { get; set; }
    public bool AutoUnlockDoors { get; set; }
    public int MovementMode { get; set; }
    public float NavStopTurnAngle { get; set; } = 20f;
    public float NavResumeTurnAngle { get; set; } = 10f;
    public float NavDeadZone { get; set; } = 4f;
    public float NavSweepMult { get; set; } = 2.5f;
    public float NavLookaheadYards { get; set; } = 4f;
    public float NavShortcutYards { get; set; } = 1f;
    public float NavTurnRateDegPerSec { get; set; } = 270f;
    public float NavTier1TurnSpeed { get; set; } = 3f;
    public float PostPortalDelaySec { get; set; } = 4f;
    public float T2Speed { get; set; } = 1f;
    public float T2WalkWithinYd { get; set; } = 5f;
    public float T2DistanceTo { get; set; } = 0.5f;
    public float T2ReissueMs { get; set; } = 2000f;
    public float T2MaxRangeYd { get; set; } = 500f;
    public int T2MaxLandblocks { get; set; } = 3;
    // Buffing
    public bool EnableBuffing { get; set; } = true;
    public bool RebuffWhenIdle { get; set; }
    public int RebuffSecondsRemaining { get; set; } = 300;
    public int RebuffTopOffSecondsRemaining { get; set; } = 1200;
    // Cast our own buff even when gear already gives it (servers with buff augments). Default
    // on; a RynthAi that predates it doesn't send it, and must not read as off.
    public bool CastBuffsOverItemBuffs { get; set; } = true;
    // RynthAi's unticked prots and banes (buff base names). Null = never received from RynthAi:
    // sent back as null, which RynthAi reads as "unchanged".
    public System.Collections.Generic.List<string>? DisabledBuffs { get; set; }
    // The Classic Buffs tab's two lists (2026-12-12): Extra Buff Spells (spell ids, cast on top of the buff
    // list) and Blacklisted Buff Families (spell family ids, never cast). Null = this RynthAi doesn't send
    // them (older): sent back as null, which RynthAi reads as "unchanged". Replaced, never edited in place
    // (a clone shares the list with the snapshot it was made from).
    public System.Collections.Generic.List<int>? ExtraBuffSpellIds { get; set; }
    public System.Collections.Generic.List<int>? BlacklistedBuffFamilies { get; set; }
    // Buffing's Idle Margin (minutes) and Skip buffs this character can't use (rows since 2026-11-11).
    // Null until RynthAi sends them (0 is a real margin); a save sends null back, which RynthAi leaves alone.
    public int? RebuffIdleMarginMinutes { get; set; }
    public bool? SkipUnusableBuffs { get; set; }
    // Recast dispelled buffs in a fight (2026-12-01: recasting dispels is an option). Null until RynthAi sends it.
    public bool? RecastDispelledInFight { get; set; }
    // RynthAi FastBuffChain: the next buff goes out on the server's answer. Null = a RynthAi that doesn't send it.
    public bool? FastBuffChain { get; set; }
    public int BuffMinSkillLevelTier1 { get; set; } = 35;
    public int BuffMinSkillLevelTier2 { get; set; } = 85;
    public int BuffMinSkillLevelTier3 { get; set; } = 135;
    public int BuffMinSkillLevelTier4 { get; set; } = 185;
    public int BuffMinSkillLevelTier5 { get; set; } = 235;
    public int BuffMinSkillLevelTier6 { get; set; } = 285;
    public int BuffMinSkillLevelTier7 { get; set; } = 335;
    public int BuffMinSkillLevelTier8 { get; set; } = 435;
    // Crafting
    public bool EnableMissileCrafting { get; set; } = true;
    public string MissileCraftingState { get; set; } = string.Empty;
    public bool MissileCraftingActive { get; set; }
    public string MissileCraftingStatus { get; set; } = string.Empty;
    // Looting
    public bool EnableLooting { get; set; }
    public bool BoostLootPriority { get; set; }
    public bool LootOnlyRareCorpses { get; set; }
    public bool LootJumpEnabled { get; set; }
    public bool LootChestsMacroOff { get; set; } = true;   // Pickup with macro off; a RynthAi that doesn't send it leaves it on
    public bool LootChestsMacroOffLeaveOpen { get; set; }   // its "Leave the chest open", off by default
    public bool? LootNearbyChests { get; set; }             // Loot Nearby Chests (off by default); null until RynthAi sends it
    // Looting rows since 2026-11-11, null until RynthAi sends them (a save then sends null, which RynthAi
    // leaves alone): Loot Mode (0 the loot profile, 1 rares and needed mana stones only), the Item Tool's
    // chest relock wait (s), and Loot By Name (names separated by |, and the radius in yards).
    public int? LootMode { get; set; }
    public int? ChestRelockWaitSec { get; set; }
    public string? LootByNames { get; set; }
    public float? LootByNameRadius { get; set; }
    // Loot chat lines (General > Chat Messages, 2026-12-09), null until RynthAi sends them:
    // "[RynthAi] Looted [Keep] Pyreal" (each pickup) and "[RynthAi] Pyreal: [Keep] Pyreal" (which
    // rule an item matches). The names of the Chat Messages switches (feature/chat-toggles).
    public bool? ChatLootPickups { get; set; }
    public bool? ChatLootRule { get; set; }
    // The chat pass (2026-12-11), null until RynthAi sends them: loot details ("Loot rule:", "Nothing on
    // <corpse> matches", Keep # counts), "Casting: <spell>" lines, and progress notes (rebuff done, route).
    public bool? ChatLootDetails { get; set; }
    public bool? ChatCasting { get; set; }
    public bool? ChatStatus { get; set; }
    public int LootJumpHeight { get; set; } = 10;
    public int LootOwnership { get; set; }
    // Recover your own death corpse whole (default on), and travel back to it after a death
    // (default off). A RynthAi that predates them doesn't send them; on must not read as off.
    public bool LootOwnCorpse { get; set; } = true;
    public bool TravelToOwnCorpse { get; set; }
    // Selecting an item prints /ra iteminfo (default on; an older RynthAi doesn't send it).
    public bool ItemInfoOnSelect { get; set; } = true;
    public bool EnableAutostack { get; set; } = true;
    public bool ReadUnknownScrolls { get; set; } = true;   // VTank's default
    // Unbox Aetheria When Idle (default off; a RynthAi that predates it doesn't send it: off).
    public bool UnboxAetheriaWhenIdle { get; set; }
    public bool EnableCombineSalvage { get; set; } = true;
    public bool CombineBagsDuringSalvage { get; set; } = true;
    // Salvage with the 0x027D request sent straight to the server, no salvage panel on screen
    // (default on; used when the engine has API v81; an older RynthAi doesn't send it).
    public bool SalvageWithoutPanel { get; set; } = true;
    // Take items only a Salvage rule wants when no UST is carried, and keep them (default off; a RynthAi that predates it ignores it).
    public bool LootSalvageWithoutUst { get; set; }
    public int LootInterItemDelayMs { get; set; } = 50;
    public int LootContentSettleMs { get; set; } = 100;
    public int LootEmptyCorpseMs { get; set; } = 300;
    public int LootClosingDelayMs { get; set; } = 200;
    public int LootAssessWindowMs { get; set; } = 200;
    public int LootRetryTimeoutMs { get; set; } = 500;
    public int LootOpenRetryMs { get; set; } = 1500;
    public int LootCorpseTimeoutMs { get; set; } = 12000;
    public int SalvageOpenDelayFirstMs { get; set; } = 400;
    public int SalvageOpenDelayFastMs { get; set; } = 50;
    public int SalvageAddDelayFirstMs { get; set; } = 600;
    public int SalvageAddDelayFastMs { get; set; } = 50;
    public int SalvageSalvageDelayMs { get; set; } = 50;
    public int SalvageResultDelayFirstMs { get; set; } = 1000;
    public int SalvageResultDelayFastMs { get; set; } = 250;
    // Ground loot and item info
    public bool EnableGroundLoot { get; set; }
    // Diagnostics (RynthAi's RynthLog: per PC in Logs\Diagnostics\diagnostics.json, not the profile)
    public bool DiagDebugToChat { get; set; }
    public bool DiagFileLogAll { get; set; } = true;
    /// <summary>"Name=Level" per trace category, ','-joined; Level 0 Off, 1 Trace, 2 Info. See <see cref="TraceCategoryLevels"/>.</summary>
    public string DiagCategories { get; set; } = string.Empty;
    /// <summary>Read-only (RynthAi ignores it on save): the diagnostics folder.</summary>
    public string DiagFolder { get; set; } = string.Empty;

    /// <summary>A private copy for a face to edit (all members are values or strings).</summary>
    // VTank's options page (the Classic dashboard's Main tab): RynthAi stores them with the profile and metas
    // read them (AutoFellowMgmt); UseDispelItems is the buff manager's, CustomPetRange is the pet manager's range. Nullable, like
    // EnableVaultedDungeons: a RynthAi that predates them (before 2026-10-19) omits them, their rows stay
    // hidden, and a save sends null, which RynthAi leaves alone.
    public bool? UseDispelItems { get; set; }
    public bool? AutoFellowMgmt { get; set; }
    // Open fellowship on create (2026-11-04): a fellowship RynthAi creates is opened, with AutoFellowMgmt on.
    public bool? OpenFellowOnCreate { get; set; }
    public bool? MChargesWhenOff { get; set; }
    public int? CustomPetRange { get; set; }

    /// <summary>
    /// The snapshot this copy was cloned from (null on a snapshot itself). <see cref="SettingsCommands.Save"/>
    /// sends only the fields that differ from it, so a face holding an old or default copy can change
    /// nothing but what the player just edited (2026-11-05: after a hot reload the dashboard held
    /// RynthAi's built-in defaults, and one click wrote them all over the character's profile).
    /// </summary>
    [JsonIgnore] public RynthAiSettings? Base { get; private set; }

    public RynthAiSettings Clone()
    {
        var copy = (RynthAiSettings)MemberwiseClone();
        copy.Base = Base ?? this;
        return copy;
    }
}

[JsonSerializable(typeof(RynthAiSettings))]
[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true, WriteIndented = false, IncludeFields = false)]
internal partial class RynthAiSettingsJsonContext : JsonSerializerContext { }

/// <summary>RynthPluginGetSettingsJson while a Settings face is open (5 s, and right after each save).</summary>
internal sealed unsafe class SettingsSource : UiSource<RynthAiSettings>
{
    private delegate* unmanaged[Cdecl]<IntPtr> _getSettingsJson;
    private string? _lastJson;

    public SettingsSource() : base("Settings", periodMs: 5000) { }

    protected internal override void Poll()
    {
        if (_getSettingsJson == null)
            _getSettingsJson = (delegate* unmanaged[Cdecl]<IntPtr>)PluginExportBinder.Resolve("RynthAi", "RynthPluginGetSettingsJson");
        if (_getSettingsJson == null) return;
        IntPtr ptr = _getSettingsJson();
        string? json = ptr == IntPtr.Zero ? null : Marshal.PtrToStringAnsi(ptr);
        if (string.IsNullOrEmpty(json) || json == "{}")
        {
            // RynthAi hasn't loaded the character's profile (it answers nothing until then): drop any
            // copy held from before, so no face shows or saves values that aren't the character's.
            if (_lastJson != null) { _lastJson = null; ClearSnapshot(); }
            return;
        }
        if (json == _lastJson) return;
        _lastJson = json;
        RynthAiSettings? parsed = JsonSerializer.Deserialize(json, RynthAiSettingsJsonContext.Default.RynthAiSettings);
        if (parsed != null) Publish(parsed);
    }

    protected internal override void Reset()
    {
        _getSettingsJson = null;
        _lastJson = null;
        ClearSnapshot();
    }
}

/// <summary>Saves the whole settings payload through RynthPluginSetSettingsJson, on the pump thread.</summary>
internal static unsafe class SettingsCommands
{
    private static delegate* unmanaged[Cdecl]<IntPtr, void> _setSettingsJson;

    static SettingsCommands()
    {
        Plugins.PluginManager.PluginsUnloaded += () => _setSettingsJson = null;
    }

    /// <summary>
    /// The fields of <paramref name="settings"/> that differ from the snapshot it was cloned from, as a
    /// JSON object (RynthAi lays sent fields over its own and keeps the rest). Null when nothing differs,
    /// or when the copy has no snapshot behind it (it was never filled from RynthAi: never sent whole).
    /// </summary>
    internal static string? ChangedFieldsJson(RynthAiSettings settings)
    {
        RynthAiSettings? baseline = settings.Base;
        if (baseline == null)
        {
            RynthLog.Compat("SettingsCommands: a settings save with no RynthAi snapshot behind it was not sent.");
            return null;
        }
        var now = JsonSerializer.SerializeToNode(settings, RynthAiSettingsJsonContext.Default.RynthAiSettings)?.AsObject();
        var before = JsonSerializer.SerializeToNode(baseline, RynthAiSettingsJsonContext.Default.RynthAiSettings)?.AsObject();
        if (now == null || before == null) return null;
        var changed = new System.Text.Json.Nodes.JsonObject();
        foreach (var (name, value) in now)
        {
            string a = value?.ToJsonString() ?? "null";
            string b = before.TryGetPropertyValue(name, out var old) ? old?.ToJsonString() ?? "null" : "\u0000";
            if (a != b) changed[name] = value?.DeepClone();
        }
        return changed.Count == 0 ? null : changed.ToJsonString();
    }

    /// <summary>
    /// Applies a row's edit to a face's copy; true when the copy should be saved. A click before
    /// RynthAi's first snapshot had reached the copy changed one that was never sent and was then
    /// replaced, so the toggle snapped back unsaved. The copy is filled from
    /// <paramref name="snapshot"/> first; with no snapshot at all the edit goes to a throw-away
    /// copy, so engine-stored rows (their setters ignore it) still act and RynthAi's stay as they are.
    /// </summary>
    internal static bool ApplyEdit(ref RynthAiSettings data, RynthAiSettings? snapshot, Action<RynthAiSettings> edit)
    {
        if (data.Base == null && snapshot != null)
            data = snapshot.Clone();
        if (data.Base == null)
        {
            edit(data.Clone());
            return false;
        }
        edit(data);
        return true;
    }

    /// <summary>
    /// <paramref name="settings"/> must be a copy the caller no longer changes
    /// (it is serialized later, on the pump thread). Any thread.
    /// </summary>
    public static void Save(RynthAiSettings settings)
    {
        UiDataHub.Post("RynthAi settings save", () =>
        {
            if (_setSettingsJson == null)
                _setSettingsJson = (delegate* unmanaged[Cdecl]<IntPtr, void>)PluginExportBinder.Resolve("RynthAi", "RynthPluginSetSettingsJson");
            if (_setSettingsJson == null) return;
            string? json = ChangedFieldsJson(settings);
            if (json == null) return;   // nothing changed, or a copy with no snapshot behind it
            IntPtr ansi = Marshal.StringToHGlobalAnsi(json);
            try { _setSettingsJson(ansi); }
            finally { Marshal.FreeHGlobal(ansi); }
            UiSources.Settings.RequestRefresh();
            UiSources.Nav.RequestRefresh();   // the Nav panel's Breadcrumbs / Route overlay switches
        });
    }
}

/// <summary>
/// The optimized loot timer defaults, in ms: the same values as RynthSuite's LootBaseline.cs
/// (RynthAi), measured from live corpse looting on ACE (226 corpses, 39 pickups; from
/// Silentkelpie's PR 6). Keep the two in step. The "Use optimized defaults" button on Settings
/// writes them; the properties of <see cref="RynthAiSettings"/> keep their own initial values.
/// </summary>
internal static class LootTimerDefaults
{
    public const int ContentSettleMs = 100;
    public const int EmptyCorpseMs = 300;
    /// <summary>Above the 256 ms 95th percentile of the measured appraisal replies.</summary>
    public const int AssessWindowMs = 300;
    /// <summary>No pickup needed a retry at 1000 ms (it counts from when the character is still).</summary>
    public const int RetryTimeoutMs = 1000;
    public const int OpenRetryMs = 1500;
    public const int CorpseTimeoutMs = 12000;

    /// <summary>Writes the six optimized defaults into <paramref name="s"/>.</summary>
    public static void Apply(RynthAiSettings s)
    {
        s.LootContentSettleMs = ContentSettleMs;
        s.LootEmptyCorpseMs = EmptyCorpseMs;
        s.LootAssessWindowMs = AssessWindowMs;
        s.LootRetryTimeoutMs = RetryTimeoutMs;
        s.LootOpenRetryMs = OpenRetryMs;
        s.LootCorpseTimeoutMs = CorpseTimeoutMs;
    }
}

// ── Schema ─────────────────────────────────────────────────────────────────

internal enum SettingKind { Bool, Int, Float, Double, Combo, Section, Spacer, Note, CraftingStatus, Button, TraceCategories, Text, Status,
    /// <summary>The user hotkeys editor (ImGui/Panels/HotkeysSettingsUi.cs; stored by the engine, not RynthAi).</summary>
    Hotkeys,
    /// <summary>A colour (#AARRGGBB in Get/Set): a swatch that opens a picker. The theme's colours (engine-stored).</summary>
    Color,
    /// <summary>
    /// The server picker and the server list (Diagnostics): which server this character counts
    /// as, from the servers the engine and the loaded plugins know (UI/Sections/ServerSelection.cs).
    /// Stored by the engine per character (server_force.txt), not RynthAi.
    /// </summary>
    ServerPick }

/// <summary>
/// Reads and edits <see cref="RynthAiSettings.DiagCategories"/> ("Name=Level,..."). The category
/// list comes from RynthAi, so a category it adds shows up without an engine change.
/// </summary>
internal static class TraceCategoryLevels
{
    public const int Off = 0, Trace = 1, Info = 2;

    /// <summary>The categories in RynthAi's order; malformed entries are skipped.</summary>
    public static List<(string Name, int Level)> Parse(string? levels)
    {
        var list = new List<(string, int)>();
        if (string.IsNullOrWhiteSpace(levels)) return list;
        foreach (string entry in levels.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int eq = entry.IndexOf('=');
            if (eq <= 0 || !int.TryParse(entry[(eq + 1)..], out int level)) continue;
            list.Add((entry[..eq], Math.Clamp(level, Off, Info)));
        }
        return list;
    }

    private static string Format(List<(string Name, int Level)> list)
    {
        var parts = new string[list.Count];
        for (int i = 0; i < list.Count; i++) parts[i] = list[i].Name + "=" + list[i].Level;
        return string.Join(",", parts);
    }

    /// <summary>
    /// Turns tracing on or off for one category (empty <paramref name="name"/> with a
    /// <paramref name="prefix"/>: every category starting with it; both empty: all). On keeps
    /// a category already at Info at Info, the same rule as /ra trace.
    /// </summary>
    public static string Set(string? levels, string name, bool on, string prefix = "")
    {
        List<(string Name, int Level)> list = Parse(levels);
        for (int i = 0; i < list.Count; i++)
        {
            var (n, level) = list[i];
            bool match = name.Length > 0
                ? string.Equals(n, name, StringComparison.OrdinalIgnoreCase)
                : n.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
            if (!match) continue;
            list[i] = (n, !on ? Off : level == Off ? Trace : level);
        }
        return Format(list);
    }

    /// <summary>Checkbox label: the name, plus " +log" at Info (trace lines also go to the normal log).</summary>
    public static string Label(string name, int level) => level == Info ? name + " +log" : name;
}

/// <summary>
/// One row of a settings tab. Numeric values go through double (bools as
/// 0/1, combos as the index). <see cref="Gates"/> marks rows whose value
/// shows or hides other rows (the Avalonia face rebuilds the tab on change).
/// </summary>
internal sealed record SettingRow(
    SettingKind Kind,
    string Label,
    string? Tooltip = null,
    Func<RynthAiSettings, double>? Get = null,
    Action<RynthAiSettings, double>? Set = null,
    double Min = 0,
    double Max = 0,
    double Step = 1,
    string[]? Items = null,
    Func<RynthAiSettings, bool>? VisibleWhen = null,
    bool Gates = false,
    // Button rows: the button's caption (Label is the row label) and its action. Any thread.
    string? ButtonText = null,
    Action? Click = null,
    // Text rows: the string value (committed on Enter / focus loss); Status rows: GetText only.
    Func<RynthAiSettings, string>? GetText = null,
    Action<RynthAiSettings, string>? SetText = null,
    // Text rows: greyed hint shown while the box is empty.
    string? Hint = null,
    // Button rows that change settings: applied to the panel's copy, which is then saved like
    // any other edit (Click, when also set, runs after).
    Action<RynthAiSettings>? Edit = null,
    // Combo rows whose list changes while the game runs (the Theme picker's saved schemes):
    // asked each time the row draws, in place of Items.
    Func<string[]>? ItemsNow = null,
    // Button rows that can't be undone: the question a click asks first (asked when it opens);
    // Click/Edit run only when the player confirms.
    Func<string>? Confirm = null,
    // Bool rows: greyed out, shown off and not clickable while this holds; DisabledTip says why.
    Func<RynthAiSettings, bool>? DisabledWhen = null,
    string? DisabledTip = null,
    // Section rows: where the section's settings are saved, a small tag on its header ("THIS PC",
    // "PROFILE", "THIS CHARACTER", "MIXED"), and the tag's tooltip. SettingsSchema.WithScopes sets them.
    string? Scope = null,
    string? ScopeTip = null)
{
    public bool IsDisabled(RynthAiSettings s) => DisabledWhen != null && DisabledWhen(s);

    public bool IsVisible(RynthAiSettings s) => VisibleWhen == null || VisibleWhen(s);

    /// <summary>A Combo row's list now: ItemsNow's when it has one, else Items.</summary>
    public string[] CurrentItems => ItemsNow?.Invoke() ?? Items ?? Array.Empty<string>();
}

/// <summary>A Settings tab. <paramref name="Group"/>: a heading the sidebar draws above this tab (the tabs below it, to the next one, are that group).</summary>
internal sealed record SettingsTab(string Name, SettingRow[] Rows, string? Group = null);
