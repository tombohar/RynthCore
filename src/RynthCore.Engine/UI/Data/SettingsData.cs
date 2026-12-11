// ============================================================================
//  RynthCore.Engine - UI/Data/SettingsData.cs
//  RynthAi's Advanced Settings (docs/IMGUI_PARITY_PLAN.md §2.4): the payload,
//  its hub source and save command, and the ONE schema both faces draw from
//  (UI/Panels/SettingsPanel.cs, ImGui/Panels/SettingsFace.cs).
//
//  To add a setting: add the property to RynthAiSettings (it must match
//  RynthAi's SettingsBridgePayload) and a row to SettingsSchema.Tabs. Both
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
    public bool UseArcs { get; set; }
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
    // RynthAi NavResumeNearest: macro start, route loads and resuming after a pause that moved
    // the character head for the closest waypoint. On by default; an older plugin ignores it.
    public bool NavResumeNearest { get; set; } = true;
    // RynthAi NavOverlay.TrackBreadcrumbs / ShowRouteMarkers: the Nav panel's Breadcrumbs and Route
    // overlay switches, also on Settings > Navigation. Null = a RynthAi that doesn't send them: the
    // rows hide, and a save sends null back, which RynthAi reads as unchanged.
    public bool? TrackBreadcrumbs { get; set; }
    public bool? ShowRouteOverlay { get; set; }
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
    // Buffing's Idle Margin (minutes) and Skip buffs this character can't use (rows since 2026-11-11).
    // Null until RynthAi sends them (0 is a real margin); a save sends null back, which RynthAi leaves alone.
    public int? RebuffIdleMarginMinutes { get; set; }
    public bool? SkipUnusableBuffs { get; set; }
    // Recast dispelled buffs in a fight (2026-12-01: recasting dispels is an option). Null until RynthAi sends it.
    public bool? RecastDispelledInFight { get; set; }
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
    // read them (UseDispelItems, AutoFellowMgmt); CustomPetRange is the pet manager's range. Nullable, like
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

internal static class SettingsSchema
{
    // Also drawn on the Nav panel (ImGui/Panels/NavFace.cs).
    public const string NavPointReachLabel = "Nav point reach (yd)";
    private static readonly string[] DashboardLooks = { "Modern (compact)", "Classic (retail)" };
    /// <summary>The Navigation row of RynthAi's Vaulted Dungeons master switch (<see cref="RynthAiSettings.EnableVaultedDungeons"/>).</summary>
    public const string VaultedDungeonsLabel = "Vaulted Dungeons";
    public const string NavPointReachTip =
        "How close to get to each nav point before moving on to the next, in yards. VTank calls it " +
        "Follow/Nav Min Distance (metas: FollowNavMin, or VTank's NavCloseStopRange). Follow stops this " +
        "close to its leader, and the nav marker ring shows it. Dungeon doorways use at most 1 yd. Up to 2 yd, " +
        "nav walks right up to each point before turning (tight dungeons); bigger values round corners.";

    // The Nav panel's two overlay switches (ImGui/Panels/NavFace.cs), also on Settings > Navigation.
    public const string BreadcrumbsTip =
        "Record the trail you walk and draw it on the ground (/ra navtrail on|off).\n" +
        "Turning it off hides the trail; /ra navtrail clear wipes it.";
    public const string RouteOverlayTip =
        "Draw the route in the world: waypoint rings and lines, waypoint labels and the guide line\n" +
        "to the active waypoint (/ra navoverlay on|off). The waypoint HUD window is separate.";
    private const string SameAsNavPanel = "\nThe same switch as on the Nav panel.";

    // Also shown by the dashboard's Ranges slide-out (ImGui/Panels/RangesSlideOut.cs), which
    // edits these same rows (found by label with Find).
    public const string MonsterRangeTip =
        "How far away a monster can be for the bot to attack it, in yards. Monsters inside it also\n" +
        "count as \"in combat\" for buffing and the In Combat heal/stamina/mana thresholds.";
    public const string RingRangeTip =
        "Ring spells replace a monster's other shape when at least Min Ring Targets monsters are\n" +
        "within this many yards (the monster's rule needs Ring on).";
    public const string ApproachRangeTip =
        "VTank's Approach Distance, in yards (metas: ApproachRange or ApproachDistance). Saved with\n" +
        "the profile for metas; RynthAi's own combat doesn't use it at the moment.";
    public const string CorpseMaxTip =
        "Corpses within this many yards are walked to and looted (Looting on). Further ones are left.";

    /// <summary>The first row with <paramref name="label"/> on any tab (null if none). Not for per-frame use.</summary>
    public static SettingRow? Find(string label)
    {
        foreach (SettingsTab tab in Tabs)
            foreach (SettingRow row in tab.Rows)
                if (row.Label == label) return row;
        return null;
    }

    public static readonly string[] AttackHeights = { "Low", "Medium", "High" };
    // RynthAi's EnvironmentResponse, in its order (0 Off .. 3).
    public static readonly string[] EnvironmentResponses = { "Off", "Move closer", "New target", "Move closer, then new target" };
    // The rows below show only once RynthAi has sent the value (an older RynthAi omits them).
    private static bool HasVariablePower(RynthAiSettings s) => s.VariablePowerMin.HasValue;
    private static bool HasEnvironmentThrottle(RynthAiSettings s) => s.EnvironmentImpactLimit.HasValue;
    private static bool HasKite(RynthAiSettings s) => s.KitePullMeters.HasValue;
    private static bool HasWeaponSwaps(RynthAiSettings s) => s.WeaponSwapMinGainPct.HasValue;
    // Combat > Debuffs With a Weapon: only with a RynthAi that sends Swap to a wand for debuffs (2026-11-29).
    private static bool HasDebuffWand(RynthAiSettings s) => s.DebuffWithWandInMelee.HasValue;
    private static bool HasDfRotation(RynthAiSettings s) => s.DfHeightRotation.HasValue;
    // RynthAi's DirtyFightingHeights.OrderChoices, and the labels its Dirty Fighting window shows.
    // One or two heights too (R-20261120-014055-59be: "pick just 1 or 2 heights"); an older RynthAi
    // takes only the six with all three and keeps High, Medium, Low for the rest.
    public static readonly string[] DfOrders =
    {
        "HML", "HLM", "MHL", "MLH", "LHM", "LMH",
        "HM", "HL", "MH", "ML", "LH", "LM",
        "H", "M", "L",
    };
    private static readonly string[] DfOrderLabels =
    {
        "High, Medium, Low", "High, Low, Medium", "Medium, High, Low", "Medium, Low, High", "Low, High, Medium", "Low, Medium, High",
        "High, Medium", "High, Low", "Medium, High", "Medium, Low", "Low, High", "Low, Medium",
        "High only", "Medium only", "Low only",
    };
    // RynthAi's DfDefaultHeight -1..2, shown in this order (index = value + 1).
    private static readonly string[] DfDefaultLabels = { "Attack Height setting", "Low", "Medium", "High" };
    private static int DfOrderIndex(string? order)
    {
        int i = Array.FindIndex(DfOrders, o => string.Equals(o, order, StringComparison.OrdinalIgnoreCase));
        return i < 0 ? 0 : i;
    }
    private static bool HasLootByName(RynthAiSettings s) => s.LootByNames != null;
    private static bool HasLootChat(RynthAiSettings s) => s.ChatLootPickups.HasValue || s.ChatLootRule.HasValue;

    /// <summary>Settings > Looting's first row: the loot profile picker.</summary>
    public const string LootProfileLabel = "Loot Profile";

    // RynthAi's loot profile list and the one in use, from the dashboard snapshot (SettingsFace keeps it
    // polled while Settings shows). Empty before RynthAi answers: the row is hidden.
    private static string[] LootProfileItems() => UiSources.RynthAi.Current?.Value.Raw.LootProfiles ?? Array.Empty<string>();

    private static int LootProfileIndex()
    {
        RynthAiSnapshot? raw = UiSources.RynthAi.Current?.Value.Raw;
        return raw == null ? 0 : LootProfilePick.Index(raw.LootProfiles, raw.CurrentLootPath, raw.SelectedLootIdx);
    }

    // The dashboard pickers' own switch (RynthPluginSelectProfile, kind 1): RynthAi saves the choice with the
    // character's settings and says in chat which profile is in use. Nothing in the settings copy changes.
    private static SettingRow LootProfileRow() =>
        new(SettingKind.Combo, LootProfileLabel,
            "The loot profile in use: what corpses, chests and ground items give up (with Loot Mode Profile).\n" +
            "The same list and switch as the dashboard's Loaded files (LOOT) and the Mini Remote's Loot row:\n" +
            "RynthAi\\LootProfiles (*.utl, *.json); a file copied in shows within a few seconds. Chat says\n" +
            "which profile is in use after a switch.",
            _ => LootProfileIndex(), (_, v) => RynthAiCommands.SelectProfile(1, (int)v), 0, 1000, 1,
            VisibleWhen: _ => LootProfileItems().Length > 0, ItemsNow: LootProfileItems);
    // RynthAi's Loot.LootModes, in its order.
    public static readonly string[] LootModeNames = { "Profile", "Rares and needed mana stones only" };
    // RynthAi's OffhandDefault values (OffhandRules.SettingValue), shown as they are.
    public static readonly string[] OffhandDefaults = { "Auto", "Shield", "Weapon", "None" };
    private static int OffhandIndex(string? value)
    {
        int i = Array.FindIndex(OffhandDefaults, v => string.Equals(v, value, StringComparison.OrdinalIgnoreCase));
        return i < 0 ? 0 : i;
    }

    // The tab names before the 2026-11-11 regroup, so "/rc settings misc" and a plugin's older link still land.
    private static readonly Dictionary<string, string> OldTabNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Display"] = "Interface", ["UI"] = "Interface", ["Misc"] = "General",
        ["Melee Combat"] = "Combat", ["Melee"] = "Combat", ["Crafting"] = "Combat",
    };

    /// <summary>The tab called <paramref name="name"/> (any case), or the tab an old name's rows went to; null if none.</summary>
    public static SettingsTab? FindTab(string name)
    {
        name = name.Trim();
        SettingsTab? tab = Array.Find(Tabs, t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (tab == null && OldTabNames.TryGetValue(name, out string? now))
            tab = Array.Find(Tabs, t => t.Name.Equals(now, StringComparison.OrdinalIgnoreCase));
        return tab;
    }
    public static readonly string[] LootOwnershipModes = { "My Kills Only", "Fellowship Kills", "All Corpses" };
    public static readonly string[] NavLabelModes = { "Off", "Numbers", "Numbers and names" };
    public static readonly string[] DunPatrolCoverages = { "Whole dungeon", "Loops only", "Everything", "Sweep (by sight)" };
    // RynthAi OutdoorHuntPick: 0 = nearest monster, 1 = biggest pack, 2 = most XP.
    public static readonly string[] OutdoorHuntPicks = { "Nearest monster", "Biggest pack", "Most XP" };
    public static readonly string[] DeathRecallModes = { "Off", "Cast a recall spell", "Use a recall item" };
    public static readonly string[] LeaveGameOnDeathModes = { "Off", "Log out", "Exit the game" };

    // The nav editor's recall spells. Filled with "Spell N (N)" and named from the client's spell
    // table as it loads: the combo reads this array every frame, and RecallSpellIndex refreshes it.
    private static readonly string[] RecallSpellItems = Array.ConvertAll(NavCommands.RecallIds, id => $"Spell {id} ({id})");
    private static bool _recallSpellItemsNamed;

    private static int RecallSpellIndex(RynthAiSettings s)
    {
        if (!_recallSpellItemsNamed)
        {
            string[] labels = NavCommands.RecallLabels;
            Array.Copy(labels, RecallSpellItems, Math.Min(labels.Length, RecallSpellItems.Length));
            _recallSpellItemsNamed = Array.TrueForAll(RecallSpellItems, l => !l.StartsWith("Spell ", StringComparison.Ordinal));
        }
        return Math.Max(0, Array.IndexOf(NavCommands.RecallIds, s.DeathRecallSpellId));
    }

    private static SettingRow Bool(string label, Func<RynthAiSettings, bool> get, Action<RynthAiSettings, bool> set,
        string? tip = null, Func<RynthAiSettings, bool>? when = null, bool gates = false,
        Func<RynthAiSettings, bool>? disabledWhen = null, string? disabledTip = null) =>
        new(SettingKind.Bool, label, tip, s => get(s) ? 1 : 0, (s, v) => set(s, v != 0), VisibleWhen: when, Gates: gates,
            DisabledWhen: disabledWhen, DisabledTip: disabledTip);

    /// <summary>Auto Cram's rows: off and greyed out while RynthSort's auto-sort is on (the two fought, 2026-11-03).</summary>
    private const string CramOffForSortTip = "Off while RynthSort's auto-sort is on: RynthSort keeps your packs sorted, and the two fight.\nTurn auto-sort off (RynthSort, or the dashboard's Sort key) to use Auto Cram.";

    private static SettingRow Int(string label, Func<RynthAiSettings, int> get, Action<RynthAiSettings, int> set,
        int min, int max, int step, string? tip = null, Func<RynthAiSettings, bool>? when = null) =>
        new(SettingKind.Int, label, tip, s => get(s), (s, v) => set(s, (int)Math.Round(v)), min, max, step, VisibleWhen: when);

    private static SettingRow Float(string label, Func<RynthAiSettings, float> get, Action<RynthAiSettings, float> set,
        float min, float max, float step, string? tip = null, Func<RynthAiSettings, bool>? when = null) =>
        new(SettingKind.Float, label, tip, s => get(s), (s, v) => set(s, (float)v), min, max, step, VisibleWhen: when);

    private static SettingRow Double(string label, Func<RynthAiSettings, double> get, Action<RynthAiSettings, double> set,
        double min, double max, double step, string? tip = null) =>
        new(SettingKind.Double, label, tip, get, set, min, max, step);

    private static SettingRow Combo(string label, string[] items, Func<RynthAiSettings, int> get, Action<RynthAiSettings, int> set,
        string? tip = null, Func<RynthAiSettings, bool>? when = null) =>
        new(SettingKind.Combo, label, tip, s => get(s), (s, v) => set(s, (int)v), 0, items.Length - 1, 1, items, VisibleWhen: when);

    // Text size rows are stored by the engine (PanelTextScale), not in the
    // RynthAi profile, so the settings object is ignored here.
    // RynthDefective's window titles (its sections manifest).
    private const string ShortcutsWindow = "Shortcuts", GamePanelsWindow = "Game Panels", SelectionWindow = "Selection",
        DayNightWindow = "Day/Night";

    // RynthDefective's extra Shortcuts bars (2026-11-04): "Shortcuts 2" ... "Shortcuts 5".
    private static string ExtraShortcutsWindow(int n) => ShortcutsWindow + " " + n.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static string ExtraShortcutsTip(int n) =>
        $"RynthDefective's extra shortcut bar {n}: slots of its own, clicked (no keys), in a window you can put anywhere.\n" +
        $"Add or remove bars from the Shortcuts bar's right-click menu. Also: /rdef bars show {n}.";

    // A plugin window shown or not; the row shows only while a plugin hosts it.
    private static SettingRow WindowShown(string label, string title, string tip) =>
        Bool(label, _ => ImGuiBackend.ImGuiPanelHost.IsOpen(title),
            (_, v) => { if (v) ImGuiBackend.ImGuiPanelHost.Open(title); else ImGuiBackend.ImGuiPanelHost.Close(title); },
            tip, when: _ => ImGuiBackend.ImGuiPanelHost.HasFace(title));

    // One chat window's Minimal mode (ChatModel.SetMinimal; the gear menu's switch). The main chat's row shows
    // while the chat is available; an extra window's while it is open or in Minimal mode.
    private static SettingRow MinimalRow(string key, string label) =>
        Bool("   " + label, _ => ChatModel.IsMinimal(key), (_, v) => ChatModel.SetMinimal(key, v),
            (key == ChatMinimal.MainKey
                ? "The main chat without its top (tabs, search, buttons, title bar and frame): only the lines and the input line.\n"
                : $"{key} without its top (the tab button, search, buttons, title bar and frame): only the lines.\n") +
            "Hold Ctrl to bring the top back while it's held. The same as the window's gear menu > Minimal mode.",
            when: _ => ImGuiBackend.ImGuiPanelHost.HasFace(key)
                       && (key == ChatMinimal.MainKey || ImGuiBackend.ImGuiPanelHost.IsOpen(key) || ChatModel.IsMinimal(key)));

    // Its size: how big it draws itself, 30% to 250% of normal, or with its text size (PanelDrawScale).
    private static SettingRow WindowSize(string label, string title) =>
        Combo("   " + label, PanelDrawScale.Names, _ => PanelDrawScale.ToIndex(PanelDrawScale.Get(title)),
            (_, v) => PanelDrawScale.Set(title, PanelDrawScale.FromIndex(v)),
            "How big it is: 30% to 250% of normal. \"Text size\" = as big as the panels' text (Text Size above).\nAlso: Ctrl+wheel over it.",
            when: _ => ImGuiBackend.ImGuiPanelHost.HasFace(title));

    // RynthVision's player plate lock (MonsterHudSettings, nameplate_settings.txt): locked unless it is fixed on
    // screen and unlocked (a plate following the character can't be dragged, so it reads as locked).
    private static bool SelfPlateLocked()
    {
        if (!ImGuiBackend.Hud.MonsterHudSettings.Loaded) { ImGuiBackend.Hud.MonsterHudSettings.EnsureLoadQueued(); return true; }
        return !ImGuiBackend.Hud.MonsterHudSettings.SelfMovable;
    }

    // Unlocking a following plate fixes it on screen at its saved spot (SetSelfLocked); saved at once.
    private static void SetSelfPlateLocked(bool locked)
    {
        if (!ImGuiBackend.Hud.MonsterHudSettings.Loaded) { ImGuiBackend.Hud.MonsterHudSettings.EnsureLoadQueued(); return; }
        ImGuiBackend.Hud.MonsterHudSettings.SetSelfLocked(locked);
        ImGuiBackend.Hud.MonsterHudSettings.Save();
    }

    // "Grey out what debuffs take" (MonsterHudSettings.SelfDebuffLoss); saved at once.
    private static bool SelfDebuffLoss()
    {
        if (!ImGuiBackend.Hud.MonsterHudSettings.Loaded) { ImGuiBackend.Hud.MonsterHudSettings.EnsureLoadQueued(); return true; }
        return ImGuiBackend.Hud.MonsterHudSettings.SelfDebuffLoss;
    }

    private static void SetSelfDebuffLoss(bool on)
    {
        if (!ImGuiBackend.Hud.MonsterHudSettings.Loaded) { ImGuiBackend.Hud.MonsterHudSettings.EnsureLoadQueued(); return; }
        ImGuiBackend.Hud.MonsterHudSettings.SelfDebuffLoss = on;
        ImGuiBackend.Hud.MonsterHudSettings.Save();
    }

    private static SettingRow TextSize(string label, string panelTitle) =>
        Combo("   " + label, PanelTextScale.SizeNames, _ => PanelTextScale.GetOwn(panelTitle), (_, v) => PanelTextScale.Set(panelTitle, v),
            "This panel's size: 100% = normal, 10% a step. Also: Ctrl+wheel over the panel.")
        with { VisibleWhen = _ => PanelTextScale.PerPanel };

    // One of the theme's eight colours (ImGuiBackend.RynthTheme); the settings object is ignored.
    private static SettingRow Colour(int index, string tip) =>
        new(SettingKind.Color, ImGuiBackend.ThemePalette.PrimaryNames[index], tip,
            _ => ImGuiBackend.RynthTheme.GetPrimary(index), (_, v) => ImGuiBackend.RynthTheme.SetPrimary(index, (uint)v));

    private static SettingRow Section(string text, Func<RynthAiSettings, bool>? when = null) =>
        new(SettingKind.Section, text, VisibleWhen: when);

    private static SettingRow Spacer(Func<RynthAiSettings, bool>? when = null) =>
        new(SettingKind.Spacer, "", VisibleWhen: when);

    private static SettingRow Note(string text, Func<RynthAiSettings, bool>? when = null) =>
        new(SettingKind.Note, text, VisibleWhen: when);

    private static SettingRow Button(string label, string buttonText, Action click, string? tip = null) =>
        new(SettingKind.Button, label, tip, ButtonText: buttonText, Click: click);

    // "Use AC's bags" (Interface > Hide The Game's Own): the same as /rc inv ac. Its second copy, Inventory >
    // AC's Own Bags, went 2026-12-04 (report R-20261201-172835-d875: one setting, one place).
    // A refusal goes to chat (the Settings window has no line for a button's answer).
    private const string UseAcBagsTip =
        "Close RynthCore's Inventory window and open the game's own inventory, as AC's backpack button or key does.\n" +
        "RynthCore never hides AC's bags; its Inventory window is an extra one (the RynthCore bar, or /rc inv).\n" +
        "With Hide retail toolbar on, the game's backpack button and its buy / split number box are hidden too.\n" +
        "Also: /rc inv ac, or right-click the Inventory window's title.";

    private static void UseAcBagsClick()
    {
        var (ok, message) = ImGuiBackend.Panels.InventoryFace.UseAcBags();
        if (!ok)
            Compatibility.AcMainThreadQueue.EnqueueWriteToChat(Compatibility.ChatCommandReplies.ReplyPrefix + message,
                Compatibility.ChatCommandReplies.FailChatType);
    }

    // A button that runs a RynthAi chat command as if typed (it answers in chat), through RynthAi's
    // "sendchat" remote command: a one-shot action that has no setting of its own.
    private static SettingRow ChatButton(string label, string buttonText, string command, string? tip = null) =>
        Button(label, buttonText, () => RynthAiCommands.ApplyRemoteCommand("sendchat", command), tip);

    // A button that asks first (Settings > Interface's layout reset): Click runs once the player confirms.
    private static SettingRow ConfirmButton(string label, string buttonText, Func<string> confirm, Action click, string? tip = null) =>
        new(SettingKind.Button, label, tip, ButtonText: buttonText, Click: click, Confirm: confirm);

    // A button that edits the settings (the panel saves the result like a typed value).
    private static SettingRow EditButton(string label, string buttonText, Action<RynthAiSettings> edit, string? tip = null) =>
        new(SettingKind.Button, label, tip, ButtonText: buttonText, Edit: edit);

    private static SettingRow Text(string label, Func<RynthAiSettings, string> get, Action<RynthAiSettings, string> set,
        string? tip = null, string? hint = null) =>
        new(SettingKind.Text, label, tip, GetText: get, SetText: set, Hint: hint);

    // A one-line status RynthAi computes (read-only; empty = hidden).
    private static SettingRow Status(Func<RynthAiSettings, string> get) =>
        new(SettingKind.Status, "", GetText: get, VisibleWhen: s => !string.IsNullOrEmpty(get(s)));

    // Settings > Spell Combat > Attack Spell Shapes: the Default monster rule's shapes. They ignore the
    // settings object (the rules come from UiSources.MonsterRules and go back through DamageCommands).
    private static SettingRow[] DefaultShapeRows()
    {
        var rows = new SettingRow[DefaultSpellShapes.Rows.Length];
        for (int i = 0; i < rows.Length; i++)
        {
            var (field, label, tip) = DefaultSpellShapes.Rows[i];
            rows[i] = Bool(label, _ => DefaultSpellShapes.Get(field), (_, v) => DefaultSpellShapes.Edit(field, v),
                tip + "\n\n" + DefaultSpellShapes.SectionTip, when: _ => DefaultSpellShapes.Loaded);
        }
        return rows;
    }

    // Settings > Navigation > Navmesh View: one of RynthNav's navmesh switches (UI/Data/NavmeshView.cs).
    // Shown while RynthNav sends its mesh state; a click sends /rnav mesh ..., never a RynthAi setting.
    private static SettingRow NavmeshSwitch(string label, string tip) =>
        Bool(label, _ => NavmeshView.GetSwitchNow(label), (_, v) => NavmeshView.SetSwitch(label, v),
            tip + NavmeshView.SameAsGoTab, when: _ => NavmeshView.AvailableNow);

    private static SettingRow[] Tiers(Func<RynthAiSettings, int>[] get, Action<RynthAiSettings, int>[] set)
    {
        var rows = new SettingRow[get.Length];
        for (int i = 0; i < rows.Length; i++)
            rows[i] = Int($"Level {i + 1}", get[i], set[i], 1, 500, 5);
        return rows;
    }

    // The prots and banes RynthAi lets you untick (its BuffManager.ToggleProtections/ToggleBanes):
    // (buff base name, label). The names must match RynthAi's.
    private static readonly (string Buff, string Label)[] ProtToggles =
    {
        ("Armor Self", "Armor"), ("Fire Protection Self", "Fire Protection"), ("Cold Protection Self", "Cold Protection"),
        ("Acid Protection Self", "Acid Protection"), ("Lightning Protection Self", "Lightning Protection"),
        ("Blade Protection Self", "Blade Protection"), ("Piercing Protection Self", "Piercing Protection"),
        ("Bludgeoning Protection Self", "Bludgeoning Protection"),
    };

    private static readonly (string Buff, string Label)[] BaneToggles =
    {
        ("Impenetrability", "Impenetrability"), ("Flame Bane", "Flame Bane"), ("Frost Bane", "Frost Bane"),
        ("Acid Bane", "Acid Bane"), ("Lightning Bane", "Lightning Bane"),
        ("Blade Bane", "Blade Bane"), ("Piercing Bane", "Piercing Bane"),
        ("Bludgeoning Bane", "Bludgeoning Bane"),
    };

    private static SettingRow[] BuffToggles((string Buff, string Label)[] toggles)
    {
        var rows = new SettingRow[toggles.Length];
        for (int i = 0; i < toggles.Length; i++)
        {
            string buff = toggles[i].Buff;
            rows[i] = Bool(toggles[i].Label, s => BuffOn(s, buff), (s, v) => SetBuffOn(s, buff, v),
                "Ticked: RynthAi casts it in the buff cycle. Unticked: it is skipped and never waited on.");
        }
        return rows;
    }

    private static bool BuffOn(RynthAiSettings s, string buff)
        => s.DisabledBuffs == null || !s.DisabledBuffs.Exists(b => string.Equals(b, buff, StringComparison.OrdinalIgnoreCase));

    /// <summary>A new list each time (RynthAi replaces its list rather than editing it).</summary>
    private static void SetBuffOn(RynthAiSettings s, string buff, bool on)
    {
        var list = s.DisabledBuffs == null ? new System.Collections.Generic.List<string>() : new System.Collections.Generic.List<string>(s.DisabledBuffs);
        list.RemoveAll(b => string.Equals(b, buff, StringComparison.OrdinalIgnoreCase));
        if (!on) list.Add(buff);
        s.DisabledBuffs = list;
    }

    private static SettingRow[] Concat(params object[] parts)
    {
        var list = new System.Collections.Generic.List<SettingRow>();
        foreach (object p in parts)
        {
            if (p is SettingRow r) list.Add(r);
            else if (p is SettingRow[] rs) list.AddRange(rs);
        }
        return list.ToArray();
    }

    public static readonly SettingsTab[] Tabs = WithScopes(new SettingsTab[]
    {
        // ── RynthCore · this PC: how Rynth looks and the game client (stored by the engine, mostly) ──
        new("Interface", new[]
        {
            Section("Look"),
            // Stored with the dashboard's state (RynthAiDashboardState), not in the RynthAi profile.
            Combo("RynthAi Dashboard Look", DashboardLooks, _ => RynthAiDashboardState.Classic ? 1 : 0,
                (_, v) => ImGuiBackend.Panels.RynthAiFace.SwitchLook(v == 1),
                "Modern: the compact dashboard. Classic: a retail-style window with tabs (Main, Monsters, Gear, Buffs,\nRoute, Loot, Meta, Tuning), drawn with the game's own pictures. Also: the button on either look's title bar."),
            // The colour theme is stored by the engine (theme.txt, ImGuiBackend.RynthTheme), not in the RynthAi profile.
            // The picker's list changes while the game runs (saved schemes), so it is asked each draw.
            new SettingRow(SettingKind.Combo, "Theme",
                "The colours of every RynthCore window: RynthCore's own, a preset, a scheme you saved, or Custom (your own colours).\n" +
                "Changing any colour below makes the theme Custom. Your own colours are kept whichever theme you pick: Custom brings them back.\n" +
                "Applies to all your clients as they start.",
                _ => ImGuiBackend.RynthTheme.PickerIndex, (_, v) => ImGuiBackend.RynthTheme.SetPicker((int)v), 0, 1000, 1,
                ItemsNow: ImGuiBackend.RynthTheme.PickerNames),
            Text("Save colours as", _ => string.Empty, (_, name) => ImGuiBackend.RynthTheme.SaveScheme(name),
                "Saves the colours in use under a name, as a scheme in the Theme list (the same name replaces it).\n" +
                "Saved for this PC (%AppData%\\RynthCore\\themes), so every character and client can pick it.",
                hint: "A name for these colours, then Enter"),
            Button("Saved scheme", "Delete it", () => ImGuiBackend.RynthTheme.DeleteCurrentScheme(),
                "Deletes the saved scheme in use. Its colours stay on screen as your own (Custom).")
                with { VisibleWhen = _ => ImGuiBackend.RynthTheme.SchemeInUse },
            Colour(0, "The main highlight: outlines, selected tabs and buttons, toggles that are on, the dashboard's accent line."),
            Colour(1, "Values, section headings and the bot's busy states (amber in RynthCore's colours)."),
            Colour(2, "Window and drawer backgrounds. The fields, rows and popups are shades of it."),
            Colour(3, "Panel title bars and table headers."),
            Colour(4, "Button and tab backgrounds."),
            Colour(5, "Button and field outlines; the dashboard's frame is a shade of it."),
            Colour(6, "Main text."),
            Colour(7, "Labels and quieter text."),
            Button("Reset Colours", "Use RynthCore's", () => ImGuiBackend.RynthTheme.SetPreset(0),
                "Back to RynthCore's own colours (the RynthCore theme)."),
            Spacer(),
            Section("Text Size (in-game panels)"),
            Combo("All Panels", PanelTextScale.SizeNames, _ => PanelTextScale.GetAll(), (_, v) => PanelTextScale.SetAll(v),
                "The size of every in-game panel: 100% = normal, 10% a step.\nOne panel on its own: Ctrl+wheel over it (it then keeps its own size)."),
            Bool("Size Each Panel Separately", _ => PanelTextScale.PerPanel, (_, v) => PanelTextScale.PerPanel = v,
                "Off: every panel uses All Panels. On: set each panel's text size below.", gates: true),
            TextSize("RynthAi Dashboard", "RynthAi"),
            TextSize("Meta", "Meta"),
            TextSize("Monsters", "Damage"),   // the Damage panel, shown as Monsters (the retired "Monsters" key had no face)
            TextSize("Settings", "Settings"),
            TextSize("Nav", "Nav"),
            TextSize("Items", "Items"),
            TextSize("Lua", "Lua"),
            TextSize("Radar", "Radar"),
            TextSize("Chat Filters", "ChatFilters"),
            TextSize("RynthNav", "RynthNav"),
            TextSize("Vision", "Vision"),
            TextSize("Status", "Status"),
            TextSize("Log", "Log"),
            TextSize("Tracker", "Tracker"),
            Spacer(),
            Section("RynthCore Toolbar"),
            Combo("Toolbar", PanelTextScale.SizeNames, _ => PanelTextScale.GetChrome(), (_, v) => PanelTextScale.SetChrome(v),
                "Size of the RynthCore icon bar (its icons and tooltips), separate from the panels: 0 = normal, each step 10% bigger.\nAlso: right-click the bar's grip, Ctrl+wheel over the bar, or /rc ui barsize."),
            // The bar's rows are stored by the engine (panel_state.txt, ImGuiBar), not in the RynthAi profile.
            Combo("Toolbar Rows", BarLayout.RowNames, _ => ImGuiBackend.ImGuiBar.Rows - BarLayout.MinRows,
                (_, v) => ImGuiBackend.ImGuiBar.SetRowLayout(v + BarLayout.MinRows, ImGuiBackend.ImGuiBar.MaxPerRow),
                "How many rows the RynthCore icon bar spreads its icons over (Icons Per Row can add more).\nAlso: right-click the bar's grip, or /rc ui barrows."),
            Combo("Toolbar Icons Per Row", BarLayout.MaxPerRowNames, _ => BarLayout.MaxPerRowToIndex(ImGuiBackend.ImGuiBar.MaxPerRow),
                (_, v) => ImGuiBackend.ImGuiBar.SetRowLayout(ImGuiBackend.ImGuiBar.Rows, BarLayout.IndexToMaxPerRow(v)),
                "The most icons one row of the bar holds; more icons start another row. No limit: the rows share them evenly.\nAlso: right-click the bar's grip, or /rc ui baricons."),
            Spacer(),
            // Stored with the panel layout (panel_state.txt, ImGuiBackend.PanelSnap), not in the RynthAi profile.
            Section("Windows"),
            Bool("Snap Windows Together", _ => ImGuiBackend.PanelSnap.Enabled, (_, v) => ImGuiBackend.PanelSnap.SetEnabled(v),
                "Drag a window near another window's edge, or the screen's, and it jumps to it. Let go touching another window\n" +
                "(or the RynthCore toolbar) and the two move together from then on: drag the first one and the other comes with it.\n" +
                "Drag a snapped window away to free it. Hold Alt while dragging to place a window without snapping.\n" +
                "In-game windows only (not popped-out ones). Off frees every snapped window. Saved with this character's window layout."),
            Button("Snapped Windows", "Unsnap All", () => ImGuiBackend.PanelSnap.UnsnapAll(),
                "Frees every snapped window in this layout. The windows stay where they are.")
                with { VisibleWhen = _ => ImGuiBackend.PanelSnap.Enabled && ImGuiBackend.PanelSnap.LinkCount > 0 },
            Spacer(),
            Section("Hide The Game's Own"),
            Bool("Hide retail radar", s => s.SuppressRetailRadar, (s, v) => s.SuppressRetailRadar = v,
                "Suppress the game's built-in radar (bezel, compass, coords, blips)."),
            // "Show RynthRadar" / "Radar Click-Through" and "Show RynthChat" / "Chat Click-Through"
            // drove RynthAi's plugin-drawn radar and chat windows, which the engine no longer
            // draws (plugin ImGui rendering is RYNTHCORE_FORCE_IMGUI only). The Radar and Chat
            // panels open from the bar and have their own click-through (hold Ctrl) in their
            // gear menus. "Hide retail chat" lives in the Chat panel's gear menu
            // ("Hide retail chat"). The four fields stay in the payload so RynthAi and the
            // engine keep round-tripping them whichever is newer.
            Bool("Hide retail power bar", s => s.SuppressRetailPowerbar, (s, v) => s.SuppressRetailPowerbar = v,
                "Hide the vanilla attack/magic power bar that appears under the cursor while charging.\nThe bar's underlying combat state still works — only the on-screen widget is hidden."),
            // Stored by the engine (RetailVitalsHooks, %LOCALAPPDATA%\RynthCore\retail_ui.txt),
            // not in the RynthAi profile, so the settings object is ignored here.
            Bool("Hide retail vitals bar", _ => Compatibility.RetailVitalsHooks.HideRetailVitals,
                (_, v) => Compatibility.RetailVitalsHooks.HideRetailVitals = v,
                "Hide the game's own health/stamina/mana bars; the RynthVision player plate and the RynthAi dashboard show them.\nSaved for this PC. Also: /rc ui retailvitals on|off."),
            // Stored by the engine (RetailToolbarHooks, retail_ui.txt beside the vitals), not in the profile.
            Bool("Hide retail toolbar", _ => Compatibility.RetailToolbarHooks.HideRetailToolbar,
                (_, v) => Compatibility.RetailToolbarHooks.HideRetailToolbar = v,
                "Hide the game's toolbar panel: the combat button, the panel buttons, the selection's health, examine, the backpack and the shortcut slots,\n" +
                "and the number box where you type how many to buy from a vendor or split off a stack (RynthDefective's Selection window has its own).\n" +
                "The shortcut keys keep working while it's hidden. Saved for this PC. Also: /rc ui retailtoolbar on|off."),
            // Stored by the engine (RetailSpellbarHooks, retail_ui.txt beside the toolbar), not in the profile.
            Bool("Hide retail spell bar", _ => Compatibility.RetailSpellbarHooks.HideRetailSpellbar,
                (_, v) => Compatibility.RetailSpellbarHooks.HideRetailSpellbar = v,
                "Hide the game's spell bar (its eight tabs of favourite spells and the cast button) whenever it shows, in magic mode.\n" +
                "The melee and missile bar in the same window still shows. Casting, the game's spell keys and RynthAi's casting keep working.\n" +
                "The Spell bar window below shows the same tabs and spells; click one to cast. Its pencil shows the game's bar again\n" +
                "while you add, move or remove spells. Saved for this PC. Also: /rc ui retailspellbar on|off."),
            // The Rynth loot window (2026-11-28), stored by the engine (LootWindowSettings, retail_ui.txt), not in the profile.
            Bool("Rynth loot window", _ => Compatibility.LootWindowSettings.Enabled,
                (_, v) => Compatibility.LootWindowSettings.Enabled = v,
                ImGuiBackend.Panels.LootWindowFace.EnableTip),
            Bool("Hide AC's loot window", _ => Compatibility.LootWindowSettings.HideRetail,
                (_, v) => Compatibility.LootWindowSettings.HideRetail = v,
                ImGuiBackend.Panels.LootWindowFace.HideTip,
                disabledWhen: _ => !Compatibility.LootWindowSettings.Enabled,
                disabledTip: "Turn on Rynth loot window (the line above) first: this only acts while that window shows."),
            // 2026-11-26: RynthCore's Inventory window never hides AC's; this is the way back to the game's own.
            Button("AC's own bags", "Use AC's bags", UseAcBagsClick, UseAcBagsTip),
            Spacer(),
            Section("Your Vitals"),
            Bool("Show Target Stamina / Mana", s => s.ShowTargetStaminaMana, (s, v) => s.ShowTargetStaminaMana = v,
                "When enabled, displays stamina and mana bars for the selected target (requires appraisal data)."),
            // RynthVision's own plate (2026-10-27: players couldn't find how to move it). The same setting as
            // Vision > Nameplates > Your plate > Lock position, stored by the engine (nameplate_settings.txt).
            Bool("Lock your vitals plate", _ => SelfPlateLocked(), (_, v) => SetSelfPlateLocked(v),
                "Your RynthVision plate (the health, stamina and mana bars). Untick it and the plate shows a frame:\n" +
                "drag it where you want it, then tick this again to lock it there. A plate that follows your character\n" +
                "is fixed on screen when you untick this. Same as Vision > Nameplates > Your plate > Lock position.\n" +
                "Also: /rv plates self lock on|off.",
                when: _ => ImGuiBackend.Hud.HudFeed.VisionInstalled),
            Bool("Grey out what debuffs take", _ => SelfDebuffLoss(), (_, v) => SetSelfDebuffLoss(v),
                "On your RynthVision plate: while a debuff lowers your maximum health, stamina or mana, the bar keeps its full\n" +
                "length and the part the debuff takes shows grey at its end, instead of the bar filling up to the lowered maximum.\n" +
                "Same as Vision > Nameplates > Your plate > Grey out what debuffs take. Also: /rv plates self lost on|off.",
                when: _ => ImGuiBackend.Hud.HudFeed.VisionInstalled),
            Note("To move it: untick, drag the plate itself (not where a panel covers it), then tick to lock it.",
                when: _ => ImGuiBackend.Hud.HudFeed.VisionInstalled && ImGuiBackend.Hud.MonsterHudSettings.SelfPlate),
            Note("Your plate is turned off: Vision > Nameplates > Your plate > Show your plate.",
                when: _ => ImGuiBackend.Hud.HudFeed.VisionInstalled && ImGuiBackend.Hud.MonsterHudSettings.Loaded
                           && !ImGuiBackend.Hud.MonsterHudSettings.SelfPlate),
            Spacer(),
            // The chat windows' Minimal mode (2026-11-28, UI/Data/ChatMinimal): stored with the chat's
            // options (rynthchat_settings.json, every client on this PC), not in the profile. The same
            // switch as each chat window's gear menu; an extra window's row shows while it is open or on.
            Section("Chat Windows", when: _ => ImGuiBackend.ImGuiPanelHost.HasFace(ChatMinimal.MainKey)),
            Bool("Minimal Mode: Every Chat Window", _ => ChatMinimal.AllOn(ChatModel.MinimalWindows),
                (_, v) => ChatModel.SetMinimalAll(v),
                "Every chat window (the main chat and Chat 2 to Chat 7) without its top: no tabs, search, buttons,\n" +
                "title bar or frame, only the lines (and the main chat's input line). Hold Ctrl to bring the tops back\n" +
                "while it's held, to switch tabs, move, resize, pop out or close a window. Saved for this PC.\nAlso: /rc chat minimal on|off.",
                when: _ => ImGuiBackend.ImGuiPanelHost.HasFace(ChatMinimal.MainKey)),
            MinimalRow(ChatMinimal.MainKey, "Minimal Mode: Main Chat"),
            MinimalRow(ChatWindows.Key(2), "Minimal Mode: Chat 2"),
            MinimalRow(ChatWindows.Key(3), "Minimal Mode: Chat 3"),
            MinimalRow(ChatWindows.Key(4), "Minimal Mode: Chat 4"),
            MinimalRow(ChatWindows.Key(5), "Minimal Mode: Chat 5"),
            MinimalRow(ChatWindows.Key(6), "Minimal Mode: Chat 6"),
            MinimalRow(ChatWindows.Key(7), "Minimal Mode: Chat 7"),
            Spacer(when: _ => ImGuiBackend.ImGuiPanelHost.HasFace(ChatMinimal.MainKey)),
            Section("In The Retail Toolbar's Place"),
            // RynthDefective's windows in its place (plugin windows the engine hosts, API v90): shown or
            // not (the panel's open state, remembered with the layout) and their size (the window's own
            // text size, as Ctrl+wheel over it sets). Only while a plugin hosts them.
            WindowShown("Shortcut bar", ShortcutsWindow,
                "RynthDefective's bar of your shortcut slots, in place of the retail toolbar's: the game's 18 with their keys, then RynthCore's.\nAlso: /rdef."),
            WindowSize("Shortcut bar size", ShortcutsWindow),
            WindowShown("Game panel buttons", GamePanelsWindow,
                "Small buttons for the game's panels (pack, attributes, spellbook, fellowship, map...), in place of the retail toolbar's.\nAlso: /rdef panels."),
            WindowSize("Game panel buttons size", GamePanelsWindow),
            WindowShown("Selection", SelectionWindow,
                "What you have selected, as the retail toolbar showed it: its name, how far and which way it is, a creature's health, and Use.\nAlso: /rdef selection."),
            WindowSize("Selection size", SelectionWindow),
            WindowShown("Day/Night timer", DayNightWindow,
                "A small timer: day or night in Dereth now, and the real time until the next dawn or dusk (a Dereth day is 2 h 7 min).\nAlso: /ra daynight (show, hide, clear, box)."),
            WindowSize("Day/Night timer size", DayNightWindow),
            // RynthCore's own (ImGui/Panels/SpellBarFace): AC's spell favourites, click to cast.
            WindowShown("Spell bar", ImGuiBackend.Panels.SpellBarFace.Title,
                "Your spell bar's favourites in a small window: the same eight tabs and spells as the game's spell bar.\n" +
                "Hover a spell for its name; click it to cast (on you, or on your target). Change the spells on the game's bar\n" +
                "(with Hide retail spell bar on, its pencil shows it). Size: Ctrl+wheel over it. Also: /rc spellbar."),
            // RynthDefective's extra bars (2026-11-04): up to three more windows, "Shortcuts 2" ... "Shortcuts 4"
            // (its ExtraBar), each row shown only while the plugin hosts that bar (the character has it).
            WindowShown("Shortcut bar 2", ExtraShortcutsWindow(2), ExtraShortcutsTip(2)),
            WindowSize("Shortcut bar 2 size", ExtraShortcutsWindow(2)),
            WindowShown("Shortcut bar 3", ExtraShortcutsWindow(3), ExtraShortcutsTip(3)),
            WindowSize("Shortcut bar 3 size", ExtraShortcutsWindow(3)),
            WindowShown("Shortcut bar 4", ExtraShortcutsWindow(4), ExtraShortcutsTip(4)),
            WindowSize("Shortcut bar 4 size", ExtraShortcutsWindow(4)),
            Spacer(),
            Section("Window Layout"),
            Bool("Remember Open Windows and Positions", _ => Plugins.EngineSettings.RememberWindowLayout,
                (_, v) => Plugins.EngineSettings.RememberWindowLayout = v,
                "On (default): reopen Rynth panels where you left them.\nOff: do not overwrite the saved panel layout or reopen panels from the last session. Applies to all your clients."),
            // Stored in engine.json for every client (EngineSettings); the layouts themselves by UI/PanelLayout.
            Bool("Panel Layout Per Character", _ => Plugins.EngineSettings.PanelLayoutPerCharacter,
                (_, v) => Plugins.EngineSettings.PanelLayoutPerCharacter = v,
                "On (default): each character keeps its own panel places (docked, popped out, the bar, plugin windows),\nso clients on this PC no longer move each other's panels. A new character starts from the default layout.\nOff: every client shares one layout, as before. /rc layout shows the files in use.\nThis client switches at once; your other clients when they start."),
            // Whose layout is in use and its folder (/rc layout's first line, short).
            Status(_ => PanelLayout.SettingsLine()),
            Button("Layout for New Characters", "Use this character's", () => PanelLayout.MakeDefaultFromSettings(),
                "Make this character's panel layout the default that new characters start from (/rc layout default).\nCharacters that already have a layout keep their own; the button below puts one back to the default.")
                with { VisibleWhen = _ => Plugins.EngineSettings.PanelLayoutPerCharacter },
            ConfirmButton("Reset This Character's Layout", "Reset...", () => PanelLayout.ResetConfirmText(), () => PanelLayout.ResetFromSettings(),
                "Put this character's panel layout back to the default for new characters: open panels move to the default's places.\nAsks first. Also: /rc layout reset confirm.")
                with { VisibleWhen = _ => Plugins.EngineSettings.PanelLayoutPerCharacter && PanelLayout.CanResetFromSettings },
            // Stored in engine.json for every client (EngineSettings); ImGuiPanelHost.StartPopOut reads it.
            Bool("Pop-outs Return to Their Last Spot", _ => Plugins.EngineSettings.PopOutReturnsToLastSpot,
                (_, v) => Plugins.EngineSettings.PopOutReturnsToLastSpot = v,
                "On (default): a panel you dock and later pop out again opens where you last had it popped out.\nOff: it pops out right where it sits in the game window. Applies to all your clients."),
            // Pop-outs are their own windows on the desktop: lost behind another window or far from
            // the game window, this lines them up on it again (2026-11-24 report). /rc layout here.
            Button("Bring Windows Back", "Bring here", () => ImGuiBackend.ImGuiPopOuts.RequestGather(static (text, ok) =>
                    Compatibility.AcMainThreadQueue.EnqueueWriteToChat("[RynthCore] " + text, ok ? 1 : 0x1A)),
                "Move every popped-out window (panels, the popped-out bar) onto the game window, lined up from its\ntop-left corner, and save them there. For windows you lost off the game window or behind another one.\nAlso: /rc layout here."),
            Button("Save Layout Now", "Save", () => AcWindowChrome.SaveLayoutNow(),
                "Write the open panels, the game window position (when Remember Game Window Position is on),\nthe Vision HUD and the ImGui window positions to disk now."),
        }, "RynthCore · this PC"),

        new("Game Client", new[]
        {
            Section("Game Window"),
            Bool("Borderless Windowed", _ => Plugins.EngineSettings.BorderlessWindowed,
                (_, v) =>
                {
                    Plugins.EngineSettings.BorderlessWindowed = v;
                    AcWindowChrome.RequestApply();   // applied from the game thread, not inside this frame
                },
                "On: hide the Asheron's Call window title bar and borders while staying windowed (exclusive fullscreen is left alone).\nOff (default): normal window chrome. Turning it off only gives back the chrome this setting removed.\nApplies to all your clients; others pick it up when they start."),
            Bool("Remember Game Window Position", _ => Plugins.EngineSettings.RememberAcWindowPosition,
                (_, v) =>
                {
                    Plugins.EngineSettings.RememberAcWindowPosition = v;
                    AcWindowChrome.RequestApply();
                },
                "On: save where the Asheron's Call window sits for each character and move it back there after you log in. The window's size always comes from the game's resolution, never from the saved spot: a window that isn't that size (a stretched picture) is put back to it. While this is on, the launcher's own memory of the window's spot (per account) stands aside.\nOff (default): the engine never moves the game window. A spot off every screen (a monitor that is gone) is pulled back onto one."),
            Spacer(),
            Section("Performance"),
            Bool("Enable FPS Limit", s => s.EnableFPSLimit, (s, v) => s.EnableFPSLimit = v, gates: true),
            Int("Focused FPS", s => s.TargetFPSFocused, (s, v) => s.TargetFPSFocused = v, 10, 240, 1, when: s => s.EnableFPSLimit),
            Int("Background FPS", s => s.TargetFPSBackground, (s, v) => s.TargetFPSBackground = v, 5, 60, 1, when: s => s.EnableFPSLimit),
            // Stored by the engine (D3D9/VideoPatch, %LOCALAPPDATA%\RynthCore\video_patch.txt, per
            // character), not in the RynthAi profile, so the settings object is ignored here.
            Combo("Video patch", D3D9.VideoPatchPolicy.ComboItems, _ => (int)D3D9.VideoPatch.Mode,
                (_, v) => D3D9.VideoPatch.SetMode((D3D9.VideoPatchMode)Math.Clamp(v, 0, 3), save: true, "Settings"),
                "Stop drawing the game to save CPU and GPU (game logic, the bot and the plugins keep running).\n" +
                "World when unfocused: the 3D world isn't drawn while another window has the focus.\n" +
                "World: the 3D world is never drawn; AC's windows and these panels still are.\n" +
                "All: AC's windows aren't drawn either (this session only; /rc video off restores).\n" +
                "Saved for this character. The phone live view shows what the client draws. Also: /rc video."),
            Int("   Frame cap while patched", _ => D3D9.VideoPatch.FrameCapFps, (_, v) => D3D9.VideoPatch.SetFrameCap(v), 0, 60, 1,
                "While the 3D world isn't drawn the client runs at most this many frames a second, so the\n" +
                "saved time is slept (0 = no extra cap). Saved for this PC. Also: /rc video fps <n>.",
                when: _ => D3D9.VideoPatch.Mode != D3D9.VideoPatchMode.Off),
            // Stored in engine.json for every client (EngineSettings.AutoIdMode, AutoIdPolicy).
            Combo("Background Identify", new[] { "All", "Limited", "Off" }, _ => (int)Plugins.EngineSettings.AutoIdMode,
                (_, v) => Plugins.EngineSettings.AutoIdMode = (Compatibility.AutoIdMode)Math.Clamp(v, 0, 2),
                "How much the client identifies (appraises) on its own, in the background.\n" +
                "All: everything in view, as before (monster levels on every nameplate; the most traffic).\n" +
                "Limited (default): monsters, ground items and other players only when selected; your pack\n" +
                "items after 30 s, at most 5 a second. Unselected monsters' nameplates show no level.\n" +
                "Off: nothing in the background.\n" +
                "RynthAi's own identifies (loot, monster weaknesses) are never limited. Applies to all your clients. Also: /rc autoid."),
            Spacer(),
            Section("Disconnects And Updates"),
            // Stored in engine.json for every client (EngineSettings), not in the RynthAi profile.
            Bool("Close Client on Server Disconnect", _ => Plugins.EngineSettings.CloseOnServerDisconnect,
                (_, v) => Plugins.EngineSettings.CloseOnServerDisconnect = v,
                "On (default): when the game shows \"The server has disconnected\" (only a Quit Game button),\n" +
                "the client closes itself 5 seconds later, so the launcher's auto-relaunch can start it again.\n" +
                "A logout or a quit never shows that screen. Applies to all your clients; others pick it up when they start."),
            // Stored in engine.json for every client (EngineSettings.HoldReloadInWorld, ReloadInWorldGate); opt-in.
            Bool("Hold reloads while in the world", _ => Plugins.EngineSettings.HoldReloadInWorld,
                (_, v) => Plugins.EngineSettings.HoldReloadInWorld = v,
                "On: when a new RynthCore build is deployed (the automatic engine reload), the reload waits until you\n" +
                "log out or reach character select instead of reloading mid-session. A workaround for client crashes\n" +
                "when reloads stack up while you are in the world (SilentKelpie's).\n" +
                "It never waits forever: after the time below it reloads anyway. A reload you ask for yourself\n" +
                "(the RL button, ERl, /rc rl, the hotkey) is never held.\n" +
                "Off (default): the engine reloads as soon as the new build is there. Applies to all your clients.", gates: true),
            Int("   Give up holding after (min)", _ => Plugins.EngineSettings.HoldReloadInWorldMaxMinutes,
                (_, v) => Plugins.EngineSettings.HoldReloadInWorldMaxMinutes = v, 1, 240, 1,
                "How long a held reload waits for you to leave the world before it reloads anyway (default 10).",
                when: _ => Plugins.EngineSettings.HoldReloadInWorld),
            Spacer(),
            Section("Server"),
            new SettingRow(SettingKind.ServerPick, "Server",
                "Which server this character counts as. Auto detects it (the connect host, the world name the server announces, RynthILT).\n"
                + "Picking a server forces it on and every other server off, for this character; every plugin follows at once.\n"
                + "Also: /rc server pick <id>|auto, and /rc server for the list."),
            Note("The list is every server the engine knows: the built-in ones and those declared by the loaded server plugins. \"Settings from\" is the plugin the others ask for that server's settings."),
        }),

        // The user hotkeys: stored by the engine for the PC (Hotkeys/HotkeyService.cs, hotkeys.txt),
        // not in the RynthAi profile; the ImGui face draws the whole editor for this one row.
        new("Hotkeys", new[]
        {
            // Stored in engine.json for every client (EngineSettings), not in the RynthAi profile.
            Bool("Insert Key Releases the UI", _ => Plugins.EngineSettings.InsertReleasesUi,
                (_, v) => { Plugins.EngineSettings.InsertReleasesUi = v; if (!v) ImGuiBackend.Win32Backend.ReclaimUi(); },
                "On: Insert switches between UI and GAME (shown on the RynthCore bar). In GAME, clicks pass through\nRynth windows to the game and Rynth text boxes can't be typed in. Press Insert again to get the UI back.\nOff (default): Insert does nothing. Applies to all your clients; others pick it up when they start."),
            Spacer(),
            new SettingRow(SettingKind.Hotkeys, "Hotkeys"),
        }),

        // ── RynthAi · saved in the character's profile ──
        new("General", new[]
        {
            Section("Starting Up"),
            Bool("Start Macro On Login", s => s.StartMacroOnLogin, (s, v) => s.StartMacroOnLogin = v,
                "Automatically starts the macro when RynthAi loads."),
            // Patrol On Login and Hunt On Login are one choice (RynthAi's LoginAutoStart.Exclusive): ticking one clears
            // the other here too, so the panel shows what RynthAi will keep and the save sends both.
            Bool("Patrol On Login", s => s.PatrolOnLogin,
                (s, v) => { s.PatrolOnLogin = v; if (v && s.HuntOnLogin == true) s.HuntOnLogin = false; },
                "Automatically starts dungeon patrol when RynthAi loads.\nOne or the other: ticking it clears Hunt On Login.",
                gates: true),
            Bool("Hunt On Login", s => s.HuntOnLogin ?? false,
                (s, v) => { s.HuntOnLogin = v; if (v) s.PatrolOnLogin = false; },
                "Starts the Outdoor Hunt from where you are once you're in the world (and the macro with it).\n" +
                "In a dungeon, or without RynthNav: it doesn't start, and says why in chat.\n" +
                "One or the other: ticking it clears Patrol On Login. Also: the Outdoor Hunt window, /ra hunt login on|off.",
                when: s => s.HuntOnLogin.HasValue, gates: true),
            Bool("Resume Meta After Reload", s => s.ResumeMetaOnReload != false, (s, v) => s.ResumeMetaOnReload = v,
                "After a hot reload (RynthCore or RynthAi updated while you play), the meta carries on where it was:\n" +
                "the same state, its variables, the rules that had already fired, the call stack, the watchdog and\n" +
                "the route with its waypoint. Nothing in Default runs again, so a meta that recalls in Default doesn't recall.\n" +
                "A real login (or a changed meta file) still starts in Default. Off: every reload starts the meta in Default.",
                when: s => s.ResumeMetaOnReload != null),
            Bool("Yield to VTank", s => s.YieldToVTank, (s, v) => s.YieldToVTank = v,
                "With Decal: when VTank's macro starts (/vt start), RynthAi's macro stops, and it won't start while VTank runs.\nOne bot per client. Without Decal this does nothing. Also: /ra vtankyield on|off."),
            Spacer(),
            Section("Between Fights"),
            Bool("Peace Mode When Idle", s => s.PeaceModeWhenIdle, (s, v) => s.PeaceModeWhenIdle = v),
            Bool("Weapons Back After Heals", s => s.RearmAfterVitals == true, (s, v) => s.RearmAfterVitals = v,
                "After a heal, restam or remana spell with nothing to fight, put the last fight's weapons\n(main hand and off hand) back on instead of waiting for the next monster."),
            Bool("Keep Hunting After Death", s => s.KeepHuntingAfterDeath ?? false, (s, v) => s.KeepHuntingAfterDeath = v,
                "After a death, if Outdoor Hunt was running, hunt again once you are back in the world\n" +
                "(macro still on). Also: the Outdoor Hunt window, /ra hunt keepdeath on|off.",
                when: s => s.KeepHuntingAfterDeath.HasValue),
            Spacer(),
            Section("Safety Stops"),
            Bool("Escape Acid and Lava", s => s.EscapeHazards, (s, v) => s.EscapeHazards = v,
                "When acid or lava hurts you, stop everything (combat, buffs, healing, looting)\nand walk back out the way you came. The spot is remembered so the patrol avoids it.\nTurn off for a character that walks through acid on purpose."),
            Bool("Stop Macro On Death", s => s.StopMacroOnDeath, (s, v) => s.StopMacroOnDeath = v,
                "Stop the macro when you die. Off by default: most metas run back on their own."),
            Combo("Leave Game On Death", LeaveGameOnDeathModes, s => Math.Clamp(s.LeaveGameOnDeath ?? 0, 0, LeaveGameOnDeathModes.Length - 1), (s, v) => s.LeaveGameOnDeath = v,
                "After a death while the macro runs, once you are back at the lifestone: stop the macro and\n" +
                "log out, or close the game. For a character left running on its own. Off by default.")
                with { VisibleWhen = s => s.LeaveGameOnDeath.HasValue },
            Bool("Stop Macro On No Components", s => s.StopMacroOnNoComponents, (s, v) => s.StopMacroOnNoComponents = v,
                "Stop the macro after 3 \"missing components\" failures within a minute."),
            Bool("Show No Components Warning", s => s.ShowNoComponentsWarning ?? true, (s, v) => s.ShowNoComponentsWarning = v,
                "When the server refuses one of RynthAi's spells for missing components, show a small\n" +
                "\"Out of components\" window at the top of the screen naming the spell. RynthAi passes that level\n" +
                "over for 10 minutes (or until you pick up scarabs or tapers) and casts a lower one. On by default;\n" +
                "the chat line stays either way.",
                when: s => s.ShowNoComponentsWarning.HasValue),
            Bool("Recall When Low On Components", s => s.LowCompsRecall, (s, v) => s.LowCompsRecall = v,
                "With the macro running: when your tapers (all kinds together) drop to Low Tapers At, or any one kind of\n" +
                "scarab (not Diamond) drops to Low Scarabs At, stop the macro and recall to the lifestone, and say in chat\n" +
                "which ran low. Only kinds you've carried this session count, so a character with no scarabs isn't 'low'.\n" +
                "Off by default.", gates: true),
            Int("Low Tapers At", s => s.LowCompsTaperMin, (s, v) => s.LowCompsTaperMin = v, 0, 500, 5,
                "Recall when your tapers, all kinds together, are at or under this many. 0 = don't check tapers. Default 10.",
                when: s => s.LowCompsRecall),
            Int("Low Scarabs At", s => s.LowCompsScarabMin, (s, v) => s.LowCompsScarabMin = v, 0, 50, 1,
                "Recall when any one kind of scarab (Lead, Iron, Copper, Silver, Gold, Pyreal, Platinum, Mana; not Diamond)\n" +
                "is at or under this many. 0 = don't check scarabs. Default 2.",
                when: s => s.LowCompsRecall),
            Bool("Stop Macro When Pack Full", s => s.StopMacroWhenPackFull, (s, v) => s.StopMacroWhenPackFull = v,
                "Stop the macro when no pack has a free slot."),
            Spacer(),
            Section("On Death"),
            Combo("Recall On Death", DeathRecallModes, s => Math.Clamp(s.DeathRecallMode, 0, DeathRecallModes.Length - 1), (s, v) => s.DeathRecallMode = v,
                "After you die with the macro running, once you've respawned: cast a recall spell or use\n" +
                "a recall item (a gem, scroll or token) from your pack. Nothing else runs until the teleport\n" +
                "lands; a fizzle is retried (5 tries, 60 s at most). Then nav rejoins the route at the closest\n" +
                "waypoint, and Travel Back To My Corpse walks to the corpse from there. Stop Macro On Death\n" +
                "still recalls first. Off by default: most metas handle a death themselves."),
            Combo("Recall Spell", RecallSpellItems, RecallSpellIndex, (s, v) => s.DeathRecallSpellId = NavCommands.RecallIds[Math.Clamp(v, 0, NavCommands.RecallIds.Length - 1)],
                "The recall spell to cast after a death (you must know it). Primary Portal Recall takes you\n" +
                "to where you last tied a primary portal, often next to your hunting ground.")
                with { VisibleWhen = s => s.DeathRecallMode == 1 },
            Text("Recall Item", s => s.DeathRecallItem, (s, v) => s.DeathRecallItem = v.Trim(),
                "Name of the item to use after a death, as it shows in your inventory. An exact match wins;\n" +
                "otherwise the first item whose name contains it.", hint: "item name, as in your inventory")
                with { VisibleWhen = s => s.DeathRecallMode == 2 },
            Spacer(when: s => s.AutoFellowMgmt.HasValue),
            Section("Fellowship", when: s => s.AutoFellowMgmt.HasValue),
            Bool("Auto Fellowship Management", s => s.AutoFellowMgmt ?? false, (s, v) => s.AutoFellowMgmt = v,
                "VTank's Auto Fellow Mgmt., saved with the profile. Metas read it (AutoFellowMgmt).",
                when: s => s.AutoFellowMgmt.HasValue, gates: true),
            Bool("   Open fellowship on create", s => s.OpenFellowOnCreate ?? true, (s, v) => s.OpenFellowOnCreate = v,
                "A fellowship RynthAi creates (/mt fellow create, or a meta's /fellowship create) is opened\n" +
                "as soon as you lead it, so every member can recruit, not just the leader. AC makes a new\n" +
                "fellowship closed.\nOnly right after RynthAi creates it: one you made or closed by hand is left alone.",
                when: s => s.AutoFellowMgmt == true && s.OpenFellowOnCreate.HasValue),
            Spacer(HasLootChat),
            Section("Chat Messages", HasLootChat),
            Bool("Show Loot Pickups", s => s.ChatLootPickups ?? true, (s, v) => s.ChatLootPickups = v,
                "\"Looted [Keep] Pyreal\": one line for each item the looter picks up.\n" +
                "Off, it goes to the log instead. Metas still see it, so a meta that watches\n" +
                "chat for \"Looted [Keep]\" keeps working.",
                when: s => s.ChatLootPickups.HasValue),
            Bool("Show Loot Rule", s => s.ChatLootRule ?? true, (s, v) => s.ChatLootRule = v,
                "\"Pyreal: [Keep] Pyreal\": which loot rule an item matches, said when you select an item\n" +
                "(when item info doesn't describe it) and for each item in a chest or bag you open.\n" +
                "/ra lootcheck still answers when you type it.",
                when: s => s.ChatLootRule.HasValue),
            Spacer(when: s => s.EnableVaultedDungeons.HasValue),
            Section("Server Features", when: s => s.EnableVaultedDungeons.HasValue),
            Bool(VaultedDungeonsLabel, s => s.EnableVaultedDungeons ?? false, (s, v) => s.EnableVaultedDungeons = v,
                "Master switch of the Vaulted Dungeons keeper (Infinite Leaftide / ACECustom only). Off by default.\n" +
                "While off the keeper does nothing: no recalls, no /rc quit, no Mini Remote tab, and a saved On or\n" +
                "Auto Start is ignored. Turning it off while it runs stops it at once.\n" +
                "On: the Mini Remote shows the \"Vaulted Dungeons\" tab on those worlds, where you pick a dungeon and a\n" +
                "tied Portal Recall Gem and start it yourself (/ilt vaulted on); it never resumes by itself after a\n" +
                "relog unless Auto Start On Arrival is ticked. Recalls wait while RynthAi is in combat or buffing.\n" +
                "Kill Client (/rc quit after N minutes without a kill) restarts on luminance, your killing blows and\n" +
                "pet captures; kills by pets or fellows that pay you no luminance do NOT.\n" +
                "Needs RynthILT and a RynthAi that has this setting; the other settings are per character in RynthILT.",
                when: s => s.EnableVaultedDungeons.HasValue),
        }, "RynthAi · saved in the profile"),

        new("Recharge", new[]
        {
            Section("In Combat — target within Monster Range (%)"),
            Int("Heal At", s => s.HealAt, (s, v) => s.HealAt = v, 0, 100, 1,
                "While a target is within Monster Range, cast Heal Self when HP < this %."),
            Int("Re-stam At", s => s.RestamAt, (s, v) => s.RestamAt = v, 0, 100, 1,
                "While a target is within Monster Range, cast Revitalize Self when Stamina < this %."),
            Int("Re-stam To", s => s.RestamTo, (s, v) => s.RestamTo = v, 0, 100, 1,
                "Once a recharge starts under Re-stam At, keep recharging until Stamina reaches this %\n(one Revitalize often doesn't get far). 0 = one recharge, as before."),
            Int("Get Mana At", s => s.GetManaAt, (s, v) => s.GetManaAt = v, 0, 100, 1,
                "While a target is within Monster Range, cast Stamina to Mana Self when Mana < this % (needs stam > 15%)."),
            Spacer(),
            Section("Idle Top-Off — no targets in range (%)"),
            Int("Top HP", s => s.TopOffHP, (s, v) => s.TopOffHP = v, 0, 100, 1,
                "When no targets are within Monster Range, heal up to this HP %. Usually set higher than Heal At."),
            Int("Top Stam", s => s.TopOffStam, (s, v) => s.TopOffStam = v, 0, 100, 1,
                "When no targets are within Monster Range, re-stam up to this %."),
            Int("Top Mana", s => s.TopOffMana, (s, v) => s.TopOffMana = v, 0, 100, 1,
                "When no targets are within Monster Range, recharge mana up to this %."),
            Spacer(),
            Section("Kits & Potions"),
            Bool("Use Potions", s => s.UsePotions, (s, v) => s.UsePotions = v,
                "Drink health, mana and stamina potions from the Items panel when a vital is low\nand no spell can fix it (no spell, Life Magic untrained, out of components)."),
            Int("Make Field Rations Below", s => s.MakeRationsBelow, (s, v) => s.MakeRationsBelow = v, 0, 100, 1,
                "Cook field rations (Cooking Pot on Dried Rations, 25 at a time) when you have fewer than this.\n0 = off. Rations restore stamina and are eaten like stamina potions."),
            Bool("Use Kits In Magic Mode", s => s.UseKitsInMagicMode, (s, v) => s.UseKitsInMagicMode = v,
                "Allow healing kits while in magic mode."),
            Bool("Peace Mode For Kits", s => s.PeaceModeForKits, (s, v) => s.PeaceModeForKits = v,
                "Switch to peace mode before using a healing kit."),
            Int("Emergency Heal At", s => s.EmergencyHealAt, (s, v) => s.EmergencyHealAt = v, 0, 100, 1,
                "At or under this health %, out of Magic mode a healing kit is used ahead of the\nnormal Heal At chain (kit, Heal Self, potion), and while a spell cast is pending a kit\nor potion is used. Stamina to Health has its own line below. 0 = off. Starts at 30."),
            Int("Stamina To Health At", s => s.StaminaToHealthAt, (s, v) => s.StaminaToHealthAt = v, 0, 100, 1,
                "At or under this health %, cast Stamina to Health Self ahead of the normal\nHeal At chain. Set it above Emergency Heal At to make it your emergency heal:\nbetween the two lines the spell goes first, kit or no kit. At or under Emergency\nHeal At, out of Magic mode a kit is tried first. If it can't be cast, the normal\nchain (kit, Heal Self, potion) runs. 0 = never cast it. Starts at 30."),
            Int("Stamina To Health Min Stamina", s => s.StaminaToHealthMinStamina, (s, v) => s.StaminaToHealthMinStamina = v, 0, 100, 1,
                "Cast Stamina to Health only while stamina is over this %, so it doesn't\ndrain you to nothing. Starts at 20."),
            Int("Kit Min Success %", s => s.KitMinSuccessPct, (s, v) => s.KitMinSuccessPct = v, 0, 100, 1,
                "Use a healing kit only when its chance to work is at least this %,\nworked out like the server does: Healing skill + the kit's bonus vs. what's missing.\nBelow it, the spell is cast instead. 0 = always use kits. Starts at 70."),
            Int("Stamina Kit Min Success %", s => s.StaminaKitMinSuccessPct, (s, v) => s.StaminaKitMinSuccessPct = v, 0, 100, 1,
                "The same for stamina kits: use one only when its chance to work is at least this %\n(Healing skill + the kit's bonus vs. the stamina missing). Below it Revitalize Self\nor a stamina potion goes instead. 0 = always use stamina kits. Starts at 70."),
            // The three Helper sliders (Heal / Re-stam / Infuse Others) are left out until RynthAi acts on them; their
            // fields stay in the payload (HealOthersAt, RestamOthersAt, InfuseOthersAt).
        }),

        // Melee Combat until 2026-11-11 (it held the missile settings too): every weapon setting, targeting and pets.
        new("Combat", new[]
        {
            Section("Attack Power & Height"),
            Bool("Use Recklessness", s => s.UseRecklessness, (s, v) => s.UseRecklessness = v,
                "When enabled and Recklessness is trained, auto power uses 80% instead of 100%."),
            Spacer(),
            Bool("Melee Auto Power", s => s.MeleeAttackPower < 0, (s, v) => s.MeleeAttackPower = v ? -1 : 100, gates: true),
            Int("Melee Power %", s => s.MeleeAttackPower, (s, v) => s.MeleeAttackPower = v, 0, 100, 5, when: s => s.MeleeAttackPower >= 0),
            Combo("Melee Attack Height", AttackHeights, s => s.MeleeAttackHeight, (s, v) => s.MeleeAttackHeight = v),
            Spacer(),
            Bool("Missile Auto Power", s => s.MissileAttackPower < 0, (s, v) => s.MissileAttackPower = v ? -1 : 100, gates: true),
            Int("Missile Power %", s => s.MissileAttackPower, (s, v) => s.MissileAttackPower = v, 0, 100, 5, when: s => s.MissileAttackPower >= 0),
            Combo("Missile Attack Height", AttackHeights, s => s.MissileAttackHeight, (s, v) => s.MissileAttackHeight = v),
            Spacer(HasDfRotation),
            Bool("Dirty Fighting rotation", s => s.DfHeightRotation ?? false, (s, v) => s.DfHeightRotation = v,
                "With Dirty Fighting trained, melee and missile attacks aim at the height of the next Dirty Fighting effect\n" +
                "the target doesn't have: High lowers its attack skills and the heals it gets, Medium makes it bleed, Low\n" +
                "lowers its defense skills. Off, or untrained, the Melee and Missile Attack Height above apply.\n" +
                "Also: RynthAi's Dirty Fighting window (/ra dfheight window).",
                when: HasDfRotation, gates: true),
            Combo("   Effect order", DfOrderLabels, s => DfOrderIndex(s.DfHeightOrder),
                (s, v) => s.DfHeightOrder = DfOrders[Math.Clamp(v, 0, DfOrders.Length - 1)],
                "The order the effects are put on the target: all three, or just one or two of them.\n" +
                "Default High, Medium, Low.",
                when: s => s.DfHeightRotation == true && s.DfHeightOrder != null),
            Combo("   Then attack", DfDefaultLabels, s => Math.Clamp((s.DfDefaultHeight ?? -1) + 1, 0, DfDefaultLabels.Length - 1),
                (s, v) => s.DfDefaultHeight = Math.Clamp(v, 0, DfDefaultLabels.Length - 1) - 1,
                "Once the effects in the order are on, the height attacks use (Attack Height setting: the Melee or Missile Attack Height\n" +
                "above). They go back to an effect about 5 seconds before it runs out; each lasts 20 seconds.",
                when: s => s.DfHeightRotation == true && s.DfDefaultHeight.HasValue),
            Spacer(),
            Section("Variable Power (monster rules)", HasVariablePower),
            Int("Variable Min %", s => s.VariablePowerMin ?? 50, (s, v) => s.VariablePowerMin = v, 0, 100, 5,
                "A monster rule's Power picks per monster (Monsters panel, a monster's detail):\n" +
                "Default (the settings above), High (100%), Reckless (80%, needs Recklessness trained),\n" +
                "Variable (a new random power each attack, between these two), or Reckless + Variable\n" +
                "(random, kept inside the Recklessness band 20-80%).",
                when: HasVariablePower),
            Int("Variable Max %", s => s.VariablePowerMax ?? 100, (s, v) => s.VariablePowerMax = v, 0, 100, 5,
                when: HasVariablePower),
            Spacer(HasVariablePower),
            Section("Targeting"),
            Combo("Targeting", new[] { "Lowest health", "Closest", "Farthest", "Least turning" },
                s => Math.Clamp(s.TargetSelection ?? 0, 0, 3), (s, v) => s.TargetSelection = Math.Clamp(v, 0, 3),
                "Which monster to attack, among those of the highest priority inside Monster Range.\n" +
                "Least turning: the one needing the smallest turn to face. Unknown health counts as full."),
            Bool("Target Lock", s => s.TargetLock ?? true, (s, v) => s.TargetLock = v,
                "On: keeps the target it picked until it dies, leaves range (Disengage Range), or a higher-priority monster shows up.\n" +
                "Off: switches whenever another monster is clearly better by the Targeting rule."),
            Bool("Fight the monster I select", s => s.FightSelectedTarget ?? false, (s, v) => s.FightSelectedTarget = v,
                "On: in a fight, a monster YOU select (click it, or pick it on the radar or in a Selection window)\n" +
                "is fought first, ahead of Targeting and Priority, until it dies, can't be reached, or you select\n" +
                "another monster or deselect. The bot's own selections never count. Ignored (Priority 0) and\n" +
                "never-attack monsters are not followed (/ra targetlock still forces them). Out to Disengage Range.\n" +
                "/ra fightselected [on|off]"),
            Bool("Melee through walls", s => s.MeleeThroughWalls ?? true, (s, v) => s.MeleeThroughWalls = v,
                "On: melee reaches a monster within 4 m even when the line of sight test says a wall is in the way\n" +
                "(a corner, a pillar, a thin dungeon wall: melee lands where the test is too strict). Not across a\n" +
                "building's wall: one of you inside its rooms and the other outside is left to the hunt, which walks\n" +
                "in through a door.\n" +
                "Off: a monster behind a wall is never a melee target for being close; it is treated like any monster\n" +
                "out of sight. On by default. /ra meleewalls [on|off]",
                when: s => s.MeleeThroughWalls.HasValue),
            Bool("Debuff every monster in range before attacking", s => s.DebuffAllBeforeAttacking ?? false, (s, v) => s.DebuffAllBeforeAttacking = v,
                "Casts each monster's Monsters-rule debuffs on every monster in range, nearest first, before attacking any (/ra debuffall).",
                when: s => s.DebuffAllBeforeAttacking.HasValue),
            Int("Attempts Before Blacklist", s => s.BlacklistAttempts, (s, v) => s.BlacklistAttempts = v, 1, 20, 1,
                "How many failed attack attempts on a mob before it gets blacklisted."),
            Int("Blacklist Timeout (sec)", s => s.BlacklistTimeoutSec, (s, v) => s.BlacklistTimeoutSec = v, 5, 120, 5,
                "How long a blacklisted mob is ignored before re-trying."),
            Int("No Progress Timeout (sec)", s => s.TargetNoProgressTimeoutSec, (s, v) => s.TargetNoProgressTimeoutSec = v, 0, 300, 10,
                "Blacklist a target after being engaged this many seconds without dealing damage.\n0 = disabled. Default 60s."),
            Int("Cast Settle (ms)", s => s.BlacklistCastSettleMs, (s, v) => s.BlacklistCastSettleMs = v, 500, 5000, 100,
                "After an offensive spell, how long to wait for its damage before the cast counts as a miss toward\n" +
                "Attempts Before Blacklist (so a slow damage message doesn't blacklist a monster you are hurting). Default 1500."),
            Spacer(),
            Section("Weapon Swaps", HasWeaponSwaps),
            Bool("Fast Weapon Swap", s => s.FastWeaponSwap ?? true, (s, v) => s.FastWeaponSwap = v,
                "Switch weapons through peace mode, every step the moment the server allows:\n" +
                "the wand is in hand about 0.2 s after the switch begins (4-7 s without),\n" +
                "and the weapons go back as fast, also when a monster comes while the wand\n" +
                "is out (swinging again in about 1 s). On by default. Peace mode costs your weapon's defense\n" +
                "for about half a second; the slow way goes without a weapon for about 3 s.",
                when: s => s.FastWeaponSwap.HasValue),
            Int("Weakness Swap Min Gain %", s => s.WeaponSwapMinGainPct ?? 20, (s, v) => s.WeaponSwapMinGainPct = v, 0, 200, 5,
                "A swap picked for the monster's weakness (Auto) happens only when the new weapon does at least this much\n" +
                "more damage than the one in hand. A weapon picked on the Damage tab, a slayer or a Monsters rule always\n" +
                "swaps. 0 = always swap. Default 20.", when: HasWeaponSwaps),
            Bool("Slayer Must Match Element", s => s.SlayerMatchesElement ?? false, (s, v) => s.SlayerMatchesElement = v,
                "A slayer of the monster is used only when its element is the one wanted: the Monsters rule's Element,\n" +
                "else the element the monster is weakest to that a listed weapon has. With no slayer of that element,\n" +
                "the weapon of that element instead. A slayer of another element only when no weapon of that element\n" +
                "exists. A slayer picked this way swaps in for a new target even past the swap limit.\n" +
                "Off: a slayer of the monster is always used first, whatever its element. Off by default.",
                when: s => s.SlayerMatchesElement.HasValue),
            Int("No Swap Under Target Health %", s => s.WeaponSwapMinHealthPct ?? 25, (s, v) => s.WeaponSwapMinHealthPct = v, 0, 100, 5,
                "No new swap onto a target at or under this much health: it is finished with the weapon in hand.\n0 = off. Default 25.",
                when: HasWeaponSwaps),
            Int("Wait After Target Switch (ms)", s => s.WeaponSwapSettleMs ?? 750, (s, v) => s.WeaponSwapSettleMs = v, 0, 3000, 50,
                "When the bot switches from one live target to another, a weapon swap waits this long first, so a target that\n" +
                "changes again doesn't cost a wasted swap. A new target after a kill swaps at once. 0 = never wait. Default 750.",
                when: HasWeaponSwaps),
            Bool("Prefer Dual Wield", s => s.PreferDualWield ?? false, (s, v) => s.PreferDualWield = v,
                "With the off hand on Auto: dual wield a second listed one-handed melee weapon rather than a shield, when the\n" +
                "Dual Wield skill is trained. Off by default (the shield).",
                when: s => s.PreferDualWield.HasValue),
            Combo("Off-hand Default", OffhandDefaults, s => OffhandIndex(s.OffhandDefault), (s, v) => s.OffhandDefault = OffhandDefaults[Math.Clamp(v, 0, OffhandDefaults.Length - 1)],
                "The off hand (the shield slot) when a monster's rule doesn't pick one:\n" +
                "  Auto - a listed shield with a one-handed weapon (dual wield instead with Prefer Dual Wield)\n" +
                "  Shield - a listed shield, or nothing\n" +
                "  Weapon - dual wield a second listed one-handed weapon (needs Dual Wield), else a listed shield\n" +
                "  None - the off hand is never touched",
                when: s => s.OffhandDefault != null),
            Spacer(HasWeaponSwaps),
            Section("Debuffs With a Weapon", HasDebuffWand),
            Bool("Swap to a wand for debuffs", s => s.DebuffWithWandInMelee ?? true, (s, v) => s.DebuffWithWandInMelee = v,
                "With a melee weapon or a launcher in hand, a monster whose Monsters rule has debuffs (Imperil, vulns,\n" +
                "Void ones) due: peace, the wand out, Magic, the debuffs, then the weapons back and the fight goes on.\n" +
                "The wand is the buff wand (with 'Buff with the best melee-defense wand', the best melee-defense one).\n" +
                "Each monster at most once a fight; a few seconds without weapon or shield each time. On by default.\n" +
                "Off: no debuffs with a weapon in hand. /ra debuffwand [on|off]",
                when: HasDebuffWand, gates: true),
            Bool("   Not while a monster is hitting you", s => s.DebuffWandSkipWhenHit ?? true, (s, v) => s.DebuffWandSkipWhenHit = v,
                "No wand detour while a monster is hitting you in melee (one within 6 m hit you in the last 4 s):\n" +
                "the fight goes on with the weapon. On by default. /ra debuffwand hit [on|off]",
                when: s => s.DebuffWandSkipWhenHit.HasValue && s.DebuffWithWandInMelee == true),
            Spacer(HasDebuffWand),
            Section("Line Of Sight"),
            Bool("Enable Raycasting", s => s.EnableRaycasting, (s, v) => s.EnableRaycasting = v),
            Bool("Show Line of Sight", s => s.ShowLosLine ?? false, (s, v) => s.ShowLosLine = v,
                "A line from you to the combat target: green when RynthAi's line-of-sight raycast says clear,\n" +
                "red when it says blocked, with a yellow marker where the raycast hit. Dashed green: clear without\n" +
                "a geometry test (raycasting off or warming up, or no geometry near the path). Thin dim lines go\n" +
                "to the other monsters in range. A testing aid; off by default. /ra losline [on|off].",
                when: s => s.ShowLosLine.HasValue),
            Bool("Use Arcs for Missile LoS", s => s.UseArcs, (s, v) => s.UseArcs = v,
                "A missile target must pass both the straight line and the real arrow arc, ceilings included (dungeons too).\nWhen off, all missile LoS checks are linear (eye-to-eye).", gates: true),
            Float("Bow", s => s.BowArcVelocity, (s, v) => s.BowArcVelocity = v, 10f, 60f, 0.5f,
                "Bow projectile speed (m/s). Lower = higher arc.", when: s => s.UseArcs),
            Float("Crossbow", s => s.CrossbowArcVelocity, (s, v) => s.CrossbowArcVelocity = v, 10f, 80f, 0.5f, when: s => s.UseArcs),
            Float("Atlatl", s => s.AtlatlArcVelocity, (s, v) => s.AtlatlArcVelocity = v, 10f, 60f, 0.5f, when: s => s.UseArcs),
            Float("Magic Arc", s => s.MagicArcVelocity, (s, v) => s.MagicArcVelocity = v, 10f, 60f, 0.5f,
                "Arc spells' horizontal speed (m/s). ACE: 40. Lower = higher arc.\nA monster rule with Arc on casts an arc only when this path reaches the target (walls, and ceilings in dungeons); otherwise its other shape (Streak, Blast) or a bolt. Needs Enable Raycasting. /ra lostest magic shows the arc to the selected mob."),
            Float("Arc Clearance (m)", s => s.MissileArcClearance, (s, v) => s.MissileArcClearance = MathF.Max(0f, v), 0f, 3f, 0.1f,
                "Extra headroom the arc must have at mid-flight. Raise it if arrows still hit ceilings; lower it if reachable mobs get skipped.", when: s => s.UseArcs),
            Bool("LoS Debug Log", s => s.LosDebugLog, (s, v) => s.LosDebugLog = v,
                "Log each blocked missile target and why (arc peak, where it hits) to the RynthCore log. /ra lostest bow tests the selected mob."),
            Spacer(),
            Section("Hitting the Environment", HasEnvironmentThrottle),
            Combo("Missile Response", EnvironmentResponses, s => s.MissileEnvironmentResponse ?? 0, (s, v) => s.MissileEnvironmentResponse = v,
                "When arrows or bolts keep hitting walls or objects instead of the target\n" +
                "(\"Your missile attack hit the environment.\"), stop shooting and:\n" +
                "  Move closer - run toward the target for a clearer shot\n" +
                "  New target - skip this one for a while and fight another\n" +
                "  Move closer, then new target - one approach, then switch\n" +
                "The only monster in reach is never skipped. Off by default. Magic: Magic Response below.",
                when: HasEnvironmentThrottle),
            Combo("Magic Response", EnvironmentResponses, s => s.MagicEnvironmentResponse ?? 0, (s, v) => s.MagicEnvironmentResponse = v,
                "When bolts, streaks, arcs or blasts keep stopping short of the target\n" +
                "(a wall, a pillar, the ceiling) with no hit or resist, stop casting and:\n" +
                "  Move closer - run toward the target for a clearer line\n" +
                "  New target - skip this one for a while and fight another\n" +
                "  Move closer, then new target - one approach, then switch\n" +
                "Rings and walls aren't judged. The only monster in reach is never skipped. Off by default.\n" +
                "Hits to trip, the window, distances and the skip time: below.",
                when: HasEnvironmentThrottle),
            Int("Hits to trip", s => s.EnvironmentImpactLimit ?? 2, (s, v) => s.EnvironmentImpactLimit = v, 1, 10, 1,
                "Environment hits on one target, within the window, before combat reacts (missiles and magic).",
                when: HasEnvironmentThrottle),
            Int("Window (s)", s => s.EnvironmentImpactWindowSec ?? 20, (s, v) => s.EnvironmentImpactWindowSec = v, 5, 120, 5,
                when: HasEnvironmentThrottle),
            Int("Move closer by (m)", s => s.EnvironmentApproachMeters ?? 6, (s, v) => s.EnvironmentApproachMeters = v, 1, 30, 1,
                when: HasEnvironmentThrottle),
            Int("Closest (m)", s => s.EnvironmentMinDistance ?? 3, (s, v) => s.EnvironmentMinDistance = v, 1, 30, 1,
                "Never moves nearer than this. Already this close, a new target is picked instead.",
                when: HasEnvironmentThrottle),
            Int("Skip target (s)", s => s.EnvironmentSkipSec ?? 30, (s, v) => s.EnvironmentSkipSec = v, 5, 300, 5,
                when: HasEnvironmentThrottle),
            Spacer(HasEnvironmentThrottle),
            Section("Missile Ammo Crafting"),
            Bool("Enable Missile Crafting", s => s.EnableMissileCrafting, (s, v) => s.EnableMissileCrafting = v,
                "Auto-manage missile ammo when the ammo slot is empty or low.", gates: true),
            Note("(Disabled)", when: s => !s.EnableMissileCrafting),
            Spacer(when: s => s.EnableMissileCrafting),
            new SettingRow(SettingKind.CraftingStatus, "State:", VisibleWhen: s => s.EnableMissileCrafting && !string.IsNullOrEmpty(s.MissileCraftingState)),
            Spacer(),
            Section("Pull Away (Kite)", HasKite),
            Int("Pull Distance (m)", s => s.KitePullMeters ?? 20, (s, v) => s.KitePullMeters = v, 3, 100, 1,
                "When a monster rule's Kite is PullAway (or Default follows the DEFAULT row set to PullAway),\n" +
                "tag the mob then run until it has been dragged this many metres from where it stood, then kill it.\n" +
                "Set per mob on the Monsters panel (Kite). Off for every monster until a rule asks for it.",
                when: HasKite),
            Bool("Tag Before Fleeing", s => s.KiteTagFirst ?? true, (s, v) => s.KiteTagFirst = v,
                "Land a hit before running so aggro sticks. Off = flee as soon as locked.",
                when: HasKite),
            Spacer(HasKite),
            Section("Native Attack And Pets"),
            Bool("Use Native Attack", s => s.UseNativeAttack, (s, v) => s.UseNativeAttack = v,
                "Uses the client's combat pipeline for attacks.\nThe client handles turn-to-face naturally (no backwards arrows)."),
            Bool("Summon Pets", s => s.SummonPets, (s, v) => s.SummonPets = v),
            Int("Pet Min Monsters", s => s.PetMinMonsters, (s, v) => s.PetMinMonsters = v, 1, 20, 1),
            new(SettingKind.Int, "Pet Range",
                "A pet is summoned when at least Pet Min Monsters attackable monsters are this close (yards).",
                s => s.CustomPetRange ?? 5, (s, v) => s.CustomPetRange = (int)Math.Round(v), 1, 50, 1,
                VisibleWhen: s => s.CustomPetRange.HasValue),
        }),

        new("Spell Combat", Concat(
            // The DEFAULT monster line's shapes (2026-11-26: "cast streaks instead of bolts" was only on
            // the Damage panel's DEFAULT line). UI/Data/DefaultSpellShapes.cs; shown once RynthAi has
            // sent its monster rules.
            Section(DefaultSpellShapes.SectionLabel, _ => DefaultSpellShapes.Loaded),
            Note("For every monster without its own entry. Each monster in Monsters can still have its own.",
                _ => DefaultSpellShapes.Loaded),
            DefaultShapeRows(),
            Status(_ => DefaultSpellShapes.Loaded ? DefaultSpellShapes.SummaryNow() : string.Empty),
            Button(DefaultSpellShapes.OpenMonstersLabel, "Open Monsters",
                () => ImGuiBackend.ImGuiPanelHost.Open(ImGuiBackend.Panels.DamageFace.Title), DefaultSpellShapes.OpenMonstersTip)
                with { VisibleWhen = _ => DefaultSpellShapes.Loaded },
            Spacer(_ => DefaultSpellShapes.Loaded),
            Section("Casting"),
            Int("Attack Spell Delay (ms)", s => s.AttackSpellIntervalMs, (s, v) => s.AttackSpellIntervalMs = v, 0, 5000, 50,
                "Least time between offensive (war/void) COMBAT casts at one target.\nThe next cast also waits until the last one is finished (the server's\nanswer and the casting animation), so 0 = cast again as soon as it is.\nDoes NOT affect buffing speed."),
            Bool("Cast Dispel Self", s => s.CastDispelSelf, (s, v) => s.CastDispelSelf = v),
            Bool("Use Dispel Items", s => s.UseDispelItems ?? false, (s, v) => s.UseDispelItems = v,
                "VTank's Use Dispel Items, saved with the profile. Metas read it (UseDispelItems).",
                when: s => s.UseDispelItems.HasValue),
            Bool("M. Charges When Off", s => s.MChargesWhenOff ?? false, (s, v) => s.MChargesWhenOff = v,
                "VTank's option of this name, saved with the profile for VTank users. RynthAi doesn't act on it yet.",
                when: s => s.MChargesWhenOff.HasValue),
            Spacer(),
            Section("Ring Spell Override"),
            Int("Min Ring Targets", s => s.MinRingTargets, (s, v) => s.MinRingTargets = v, 1, 20, 1,
                "If this many monsters are within ring range, ring spells are used instead of arc/bolt/streak."),
            Spacer(),
            Section("Blast Spell Override"),
            Int("Blast Range (yd)", s => s.BlastRange, (s, v) => s.BlastRange = v, 0, 100, 1,
                "0 = off: monsters with Blast on always cast blasts.\nAbove 0: a blast is cast only when Min Blast Targets monsters are\nwithin this range in the blast's fan toward the target (it fires 3\nprojectiles over 90 degrees); otherwise the monster's other shape, or a bolt."),
            Int("Min Blast Targets", s => s.MinBlastTargets, (s, v) => s.MinBlastTargets = v, 1, 20, 1,
                "How many monsters (the target included) must be in the blast's fan, within Blast Range."),
            Spacer(),
            Section("Wall Spell Override"),
            Int("Wall Range (yd)", s => s.WallRange, (s, v) => s.WallRange = v, 0, 100, 1,
                "0 = off: walls are never cast.\nAbove 0: monsters with Wall on cast a wall when Min Wall Targets monsters stand in its\npath toward the target, within this range. RynthAi turns to face the target first\n(a wall flies straight ahead of the caster)."),
            Int("Min Wall Targets", s => s.MinWallTargets, (s, v) => s.MinWallTargets = v, 1, 20, 1,
                "How many monsters (the target included) must be in the wall's path, within Wall Range."),
            Spacer(),
            Section("Spell Difficulty (Min Buffed Skill)"),
            Tiers(
                new Func<RynthAiSettings, int>[] { s => s.MinSkillLevelTier1, s => s.MinSkillLevelTier2, s => s.MinSkillLevelTier3, s => s.MinSkillLevelTier4,
                                                   s => s.MinSkillLevelTier5, s => s.MinSkillLevelTier6, s => s.MinSkillLevelTier7, s => s.MinSkillLevelTier8 },
                new Action<RynthAiSettings, int>[] { (s, v) => s.MinSkillLevelTier1 = v, (s, v) => s.MinSkillLevelTier2 = v, (s, v) => s.MinSkillLevelTier3 = v, (s, v) => s.MinSkillLevelTier4 = v,
                                                     (s, v) => s.MinSkillLevelTier5 = v, (s, v) => s.MinSkillLevelTier6 = v, (s, v) => s.MinSkillLevelTier7 = v, (s, v) => s.MinSkillLevelTier8 = v }))),

        new("Ranges", new[]
        {
            Section("Standard Ranges (Yards)"),
            Int("Monster Range", s => s.MonsterRange, (s, v) => s.MonsterRange = v, 1, 200, 1, MonsterRangeTip),
            Int("Ring Range", s => s.RingRange, (s, v) => s.RingRange = v, 1, 50, 1, RingRangeTip),
            Int("Approach Range", s => s.ApproachRange, (s, v) => s.ApproachRange = v, 1, 50, 1, ApproachRangeTip),
            Int("Disengage Range", s => s.MonsterDisengageRange, (s, v) => s.MonsterDisengageRange = v, 0, 200, 1,
                "Drop a locked target only once it is this far away (yards).\n0, or anything up to Monster Range, = automatic (Monster Range + 3)."),
            Spacer(),
            Section("Corpse Acquisition (Yards)"),
            Double("Corpse Max (yd)", s => s.CorpseApproachRangeMax, (s, v) => s.CorpseApproachRangeMax = v, 0.5, 50.0, 0.5, CorpseMaxTip),
            Double("Corpse Min (yd)", s => s.CorpseApproachRangeMin, (s, v) => s.CorpseApproachRangeMin = v, 0.5, 20.0, 0.5,
                "How close to walk to a corpse before opening it, in yards (never more than Corpse Max)."),
        }),

        new("Navigation", new[]
        {
            Bool("Boost Nav Priority", s => s.BoostNavPriority, (s, v) => s.BoostNavPriority = v,
                "While a nav route runs, only navigate: no hunting, no looting, no fighting back. With no route, at the end of a Once route or in Outdoor Hunt it hunts and loots as usual. Buffs and heals still run."),
            Float(NavPointReachLabel, s => s.FollowNavMin, (s, v) => s.FollowNavMin = v, 0.5f, 20f, 0.1f, NavPointReachTip),
            Spacer(),
            Section("Nav Marker Display"),
            Bool("Breadcrumbs", s => s.TrackBreadcrumbs ?? true, (s, v) => s.TrackBreadcrumbs = v,
                BreadcrumbsTip + SameAsNavPanel, when: s => s.TrackBreadcrumbs.HasValue),
            Bool("Route Overlay", s => s.ShowRouteOverlay ?? true, (s, v) => s.ShowRouteOverlay = v,
                RouteOverlayTip + SameAsNavPanel, when: s => s.ShowRouteOverlay.HasValue),
            Float("Ring Thickness", s => s.NavRingThickness, (s, v) => s.NavRingThickness = v, 1f, 16f, 1f),
            Float("Line Thickness", s => s.NavLineThickness, (s, v) => s.NavLineThickness = v, 1f, 16f, 1f),
            Float("Height Offset", s => s.NavHeightOffset, (s, v) => s.NavHeightOffset = v, -5f, 5f, 0.05f,
                "Vertical offset for nav markers above the ground. Negative = lower."),
            Float("Slope Sink", s => s.NavSlopeSink, (s, v) => s.NavSlopeSink = v, 0f, 8f, 0.1f,
                "Extra downward offset on slopes only, per unit of terrain steepness. 0 = off; flat ground is unaffected. ~1.5 cancels the float for a default-radius ring."),
            Bool("Show Terrain Passability", s => s.ShowTerrainPassability, (s, v) => s.ShowTerrainPassability = v,
                "Highlight impassable terrain triangles in red."),
            Combo("Waypoint Labels", NavLabelModes, s => Math.Clamp(s.NavLabelMode, 0, NavLabelModes.Length - 1), (s, v) => s.NavLabelMode = v,
                "Text over the route's waypoints within 60 yd. Numbers: each point's number (as in the Nav panel).\nNumbers and names: also checkpoints and jumps, and what happens at a point\n(recall, chat, pause, portal, NPC, vendor) above it."),
            Bool("Guide Line", s => s.NavGuideLine, (s, v) => s.NavGuideLine = v,
                "A line from your character to the waypoint nav is heading for."),
            Spacer(),
            // RynthNav's navmesh drawing (UI/Data/NavmeshView.cs): RynthNav's own settings, read from its
            // status and sent as /rnav mesh commands; the RynthAi settings object is ignored.
            Section(NavmeshView.SectionLabel),
            Note(NavmeshView.Unavailable(null), _ => NavmeshView.Status == null),
            Note(NavmeshView.Unavailable(new RynthNavStatus()), _ => NavmeshView.Status is { HasMesh: false }),
            NavmeshSwitch(NavmeshView.ShowLabel, NavmeshView.ShowTip),
            NavmeshSwitch(NavmeshView.FloorLabel, NavmeshView.FloorTip),
            NavmeshSwitch(NavmeshView.WallsLabel, NavmeshView.WallsTip),
            Int(NavmeshView.RadiusLabel, _ => NavmeshView.RadiusNow, (_, v) => NavmeshView.SetRadius(v),
                NavmeshView.RadiusMin, NavmeshView.RadiusMax, NavmeshView.RadiusStep,
                NavmeshView.RadiusTip + NavmeshView.SameAsGoTab, when: _ => NavmeshView.AvailableNow),
            Int(NavmeshView.DetailLabel, _ => NavmeshView.DetailNow, (_, v) => NavmeshView.SetDetail(v),
                NavmeshView.DetailMin, NavmeshView.DetailMax, NavmeshView.DetailStep,
                NavmeshView.DetailTip + NavmeshView.SameAsGoTab, when: _ => NavmeshView.AvailableNow),
            Status(_ => NavmeshView.Drawn(NavmeshView.Status)),
            Spacer(),
            Section("Doors"),
            Bool("Open Doors While Navigating", s => s.OpenDoors, (s, v) => s.OpenDoors = v,
                "Automatically open doors encountered during navigation.", gates: true),
            Float("Door Detection Range (yd)", s => s.OpenDoorRange, (s, v) => s.OpenDoorRange = v, 0.1f, 70f, 1f, when: s => s.OpenDoors),
            Bool("Only Doors On My Path", s => s.OpenDoorsOnPathOnly, (s, v) => s.OpenDoorsOnPathOnly = v,
                "Open only a closed door that is on the way: within the range along the route's next legs (or straight ahead when not on a route).\nOff: every closed door within the range is opened.", when: s => s.OpenDoors),
            Bool("Auto-Unlock Doors", s => s.AutoUnlockDoors, (s, v) => s.AutoUnlockDoors = v,
                "If a door is locked, try to use a lockpick from your Consumable Items list.", when: s => s.OpenDoors),
            Spacer(),
            Section("Getting Back On Route"),
            Bool("Go To Closest Waypoint", s => s.NavResumeNearest, (s, v) => s.NavResumeNearest = v,
                "On: starting the macro, loading a Circular or Linear route, and carrying on after a fight, loot, buff or door\n" +
                "that moved you 10 yd or more all head for the closest waypoint on the route. A waypoint you have already\n" +
                "walked past is skipped for the one after it, so nav doesn't turn back. Once routes only look ahead.\n" +
                "Off: nav carries on to the waypoint it was heading for, and a loaded route starts at its first point."),
            Spacer(),
            Section("Dungeon Patrol"),
            Combo("Coverage", DunPatrolCoverages, s => Math.Clamp(s.DunPatrolCoverage, 0, DunPatrolCoverages.Length - 1), (s, v) => s.DunPatrolCoverage = v,
                "Which parts of a dungeon the Dungeon Patrol (/ra dunnav-patrol) walks.\n" +
                "Whole dungeon: every room and corridor it can reach, except small dead ends (Skip Dead Ends Up To).\n" +
                "Loops only: just the corridors that go round in a loop or join two junctions. Every dead-end branch is left\n" +
                "out, however long: quicker laps, but in a hive most of the dungeon is never visited.\n" +
                "Everything: every dead end too, closets and all.\n" +
                "Sweep: the same parts as Whole dungeon, but walked only close enough that every spot is within Sight\n" +
                "Distance of the route with no wall in between. For open halls and pillar rooms, where Whole dungeon walks\n" +
                "every lane: monsters a few lanes over notice you anyway. Corridors and crypts change little.\n" +
                "A dungeon that is one long corridor is walked end to end whatever this says."),
            Float("Sight Distance (yd)", s => s.DunPatrolSightYd, (s, v) => s.DunPatrolSightYd = Math.Clamp(v, 5f, 60f), 5f, 60f, 1f,
                "Sweep: how far away a monster notices you, so how far apart the patrol's lanes may be. Bigger means wider\n" +
                "lanes and a shorter lap; too big and monsters out of sight around pillars get missed. Default 20.",
                when: s => s.DunPatrolCoverage == 3),
            Int("Skip Dead Ends Up To (cells)", s => s.DunPatrolSkipDeadEnds, (s, v) => s.DunPatrolSkipDeadEnds = v, 0, 30, 1,
                "Dead-end areas this small are not walked into: a closet, a short corridor with a small room at its end,\n" +
                "a little loop off a corridor. Counted in dungeon cells (the pieces a dungeon is built from: a stretch of\n" +
                "corridor is one, a small room a few), the whole dead end together. In a longer dead end the patrol goes\n" +
                "in and turns round where only this much is left ahead. A room at least as big as Walk Into Rooms From\n" +
                "is never skipped. 0 = walk into every dead end. Default 10.",
                when: s => s.DunPatrolCoverage != 2),
            Bool("Avoid Lava/Acid Floors", s => s.DunPatrolAvoidFloors, (s, v) => s.DunPatrolAvoidFloors = v,
                "On: lava and acid floors (cells whose floor texture is in HazardTextures.txt) are left out of the patrol;\n" +
                "it turns round before them. Off: the patrol walks over them, for characters that don't mind the damage.\n" +
                "Pools seen as objects, and cells you marked as hazards, are avoided either way. Default on."),
            Float("Distance From Walls (yd)", s => s.DunPatrolWallDistance, (s, v) => s.DunPatrolWallDistance = Math.Clamp(v, 0.5f, 2f), 0.5f, 2f, 0.25f,
                "How far every patrol waypoint keeps from walls and ledges, where there is room for it. More keeps the\n" +
                "character off walls and corners in wide rooms and corridors; less lets the route hug the walls. In a\n" +
                "corridor narrower than twice this, the waypoints go down its middle. Default 1."),
            Float("Walk Into Rooms From (yd)", s => s.DunPatrolLookInSize, (s, v) => s.DunPatrolLookInSize = Math.Clamp(v, 3f, 40f), 3f, 40f, 1f,
                "A room the patrol would only pass the edge of (in and out by the same doorway, or by two doorways close\n" +
                "together) gets a walk to its middle and back, so monsters in it are seen, if it is at least this big\n" +
                "(across its corners). Smaller rooms are only looked into from the doorway. Once per room per lap. Default 10."),
            Note("Changing these rebuilds a running patrol from where you stand; the macro keeps running."),
            Spacer(),
            Section("Outdoor Hunt", when: s => s.OutdoorHuntRange.HasValue),
            Float("Hunt Range (yd)", s => s.OutdoorHuntRange ?? 60f, (s, v) => s.OutdoorHuntRange = Math.Clamp(v, 10f, 2000f), 10f, 2000f, 5f,
                "Outdoor hunting (/ra hunt, the dashboard's Hunt button) walks from monster to monster round buildings,\n" +
                "trees, rocks and slopes too steep to climb (RynthNav's map; portals are kept clear of). This is how far\n" +
                "from you the next monster may be. It picks the one with the shortest walk, a higher Priority first, from\n" +
                "the monsters combat would fight; combat takes over once it is in range and in sight. Default 60.",
                when: s => s.OutdoorHuntRange.HasValue),
            Float("Hunt Radius (yd)", s => s.OutdoorHuntRadius ?? 0f, (s, v) => s.OutdoorHuntRadius = Math.Clamp(v, 0f, 2000f), 0f, 2000f, 10f,
                "Only monsters within this far of where you started hunting are picked. 0 = anywhere: it follows the\n" +
                "monsters across the map. With none in range it waits where it is. Default 0.",
                when: s => s.OutdoorHuntRadius.HasValue),
            Combo("Go for", OutdoorHuntPicks,
                s => Math.Clamp(s.OutdoorHuntPick ?? 0, 0, OutdoorHuntPicks.Length - 1),
                (s, v) => s.OutdoorHuntPick = Math.Clamp(v, 0, OutdoorHuntPicks.Length - 1),
                "Nearest monster: the closest one, as before.\n" +
                "Biggest pack: the most monsters together, a near pack preferred unless a farther one is clearly bigger.\n" +
                "Most XP: the pack worth the most experience, learned from your kills (unknown monsters count like a pack).",
                when: s => s.OutdoorHuntPick.HasValue),
            Note("Outdoors only (in a dungeon the Dungeon Patrol hunts). Loading a route, stopping the macro or going\ninto a dungeon ends it. Needs RynthNav.",
                when: s => s.OutdoorHuntRange.HasValue),
            Spacer(),
            Section("Steering"),
            Float("Stop & Turn Angle", s => s.NavStopTurnAngle, (s, v) => s.NavStopTurnAngle = v, 1f, 90f, 1f,
                "Stop forward motion and turn in place when heading error exceeds this."),
            Float("Resume Run Angle", s => s.NavResumeTurnAngle, (s, v) => s.NavResumeTurnAngle = v, 1f, 45f, 1f,
                "Resume running once the turn-in-place error drops below this."),
            Float("Dead Zone", s => s.NavDeadZone, (s, v) => s.NavDeadZone = v, 0.5f, 20f, 0.5f,
                "Ignore heading corrections smaller than this."),
            Float("Sweep Detect Mult", s => s.NavSweepMult, (s, v) => s.NavSweepMult = v, 0.5f, 10f, 0.1f,
                "Closest-approach detection radius multiplier."),
            Float("Lookahead (yd)", s => s.NavLookaheadYards, (s, v) => s.NavLookaheadYards = MathF.Max(0f, v), 0f, 30f, 0.5f,
                "Within this distance of a waypoint, blend the aim point toward the next one to round corners. The nav point reach limits it: 2 yd per yard of reach over 1 yd (none up to a 2 yd reach). 0 = off."),
            Float("Turn Rate (deg/s)", s => s.NavTurnRateDegPerSec, (s, v) => s.NavTurnRateDegPerSec = v, 30f, 720f, 15f,
                "Max turn speed while navigating. Higher = snappier turns, lower = gentler."),
            Float("Post-Portal Delay (s)", s => s.PostPortalDelaySec, (s, v) => s.PostPortalDelaySec = MathF.Max(0f, v), 0f, 30f, 0.25f,
                "Seconds to settle after any portal/recall teleport before nav resumes."),
            Spacer(when: s => s.MovementMode == 2),
            Section("Tier 2 Tuning", when: s => s.MovementMode == 2),
            Float("Speed", s => s.T2Speed, (s, v) => s.T2Speed = v, 0.1f, 5f, 0.1f, when: s => s.MovementMode == 2),
            Float("Walk Within (yd)", s => s.T2WalkWithinYd, (s, v) => s.T2WalkWithinYd = v, 1f, 50f, 1f, when: s => s.MovementMode == 2),
            Float("Stop Distance (yd)", s => s.T2DistanceTo, (s, v) => s.T2DistanceTo = v, 0.1f, 10f, 0.1f, when: s => s.MovementMode == 2),
            Float("Reissue Timeout (ms)", s => s.T2ReissueMs, (s, v) => s.T2ReissueMs = v, 100f, 10000f, 100f, when: s => s.MovementMode == 2),
            Float("Max Range (yd)", s => s.T2MaxRangeYd, (s, v) => s.T2MaxRangeYd = v, 50f, 2000f, 50f, when: s => s.MovementMode == 2),
            Int("Max Landblock Dist", s => s.T2MaxLandblocks, (s, v) => s.T2MaxLandblocks = v, 1, 20, 1, when: s => s.MovementMode == 2),
        }),

        new("Buffing", Concat(
            Bool("Enable Buffing", s => s.EnableBuffing, (s, v) => s.EnableBuffing = v),
            Button("Buff Profiles", "Spells...", () => RynthAiCommands.ApplyRemoteCommand("spells", "show"),
                "Open the RynthAi Spells window: browse the spell list by school, level and target,\nand build the buff profile buffing uses (pick it under Loaded Files > Buffs).\nAlso: /ra spells, /ra buffprofile <name>|none."),
            Bool("Rebuff When Idle", s => s.RebuffWhenIdle, (s, v) => s.RebuffWhenIdle = v, gates: true),
            Int("Rebuff With (seconds left)", s => s.RebuffSecondsRemaining, (s, v) => s.RebuffSecondsRemaining = v, 30, 1800, 30,
                "Recast a self buff when its remaining duration drops below this value.\nDefault 300 (5 minutes). Lower values rebuff more eagerly."),
            Int("Also Refresh Under (seconds left)", s => s.RebuffTopOffSecondsRemaining, (s, v) => s.RebuffTopOffSecondsRemaining = v, 30, 3600, 60,
                "When a buff is due, also recast every other buff with less than this much time left,\nso they land together. Buffs with more time are left alone. Default 1200 (20 minutes).\nAt or below 'Rebuff With', only the expiring buff is recast."),
            Int("Idle Margin (minutes)", s => s.RebuffIdleMarginMinutes ?? 2, (s, v) => s.RebuffIdleMarginMinutes = v, 0, 60, 1,
                "With Rebuff When Idle: while nothing is in range, a buff may be recast this many minutes earlier than\n" +
                "Rebuff With says, so quiet moments are used. 0 = no earlier than Rebuff With. Default 2.",
                when: s => s.RebuffIdleMarginMinutes.HasValue && s.RebuffWhenIdle),
            Bool("Cast buffs even when an item gives them", s => s.CastBuffsOverItemBuffs, (s, v) => s.CastBuffsOverItemBuffs = v,
                "Cast your own buff even when worn gear already gives that buff.\nFor servers with buff augments, where your own cast is stronger or lasts longer.\nOn by default: on retail it costs a few extra casts."),
            Bool("Recast dispelled buffs in a fight", s => s.RecastDispelledInFight ?? true, (s, v) => s.RecastDispelledInFight = v,
                "On: a buff a monster dispels is recast at once, fight or not.\nOff: it waits until no monster is within Monster Range (a melee character doesn't put its\n" +
                "weapon away mid-fight for it). A buff at 'Rebuff With' still goes in the fight and takes the dispelled one along.\nOn by default.",
                when: s => s.RecastDispelledInFight.HasValue),
            Bool("Skip buffs this character can't use", s => s.SkipUnusableBuffs ?? true, (s, v) => s.SkipUnusableBuffs = v,
                "Leave out the weapon enchantments this character has no use for: Blood Drinker, Heart Seeker and Swift Killer\n" +
                "with no melee or missile weapon (listed or in hand), Spirit Drinker and Hermetic Link with no wand, Defender with\n" +
                "neither. Buffs Left Out lists what was left out. On by default. A mastery for an untrained skill is never cast.",
                when: s => s.SkipUnusableBuffs.HasValue),
            Bool("Use fellowship buffs in a fellowship", s => s.UseFellowshipBuffs ?? false, (s, v) => s.UseFellowshipBuffs = v,
                "In a fellowship, a buff with a fellowship version casts that version instead (the Conclave attributes,\n" +
                "the Clutch defenses, the Chants masteries, the Wards protections, the Winds, the Endless Well), so every\n" +
                "member gets it. Same level rules as your own buffs, never a lower level than the self buff it replaces.\n" +
                "Solo it never applies. Works for the built-in list and for buff profiles. Off by default.",
                when: s => s.UseFellowshipBuffs.HasValue),
            ChatButton("Buffs Left Out", "List in chat", "/ra buff skipped",
                "The buffs RynthAi leaves out because this character can't use them, listed in chat (/ra buff skipped)."),
            Int("Buff Spell Interval (ms)", s => s.SpellCastIntervalMs, (s, v) => s.SpellCastIntervalMs = v, 100, 1500, 50,
                "Delay between BUFF / utility spell casts (not combat).\nLower = faster buff chains. 400ms is a good balance.\nBelow 200ms may cause fizzles or dropped casts on laggy servers."),
            Bool("Use Buff Items", s => s.UseBuffItems, (s, v) => s.UseBuffItems = v,
                "Use Asheron's Benediction, Asheron's Lesser Benediction and Blackmoor's Favor\nfrom your pack whenever their buff isn't on you (they're never used up)."),
            Bool("Buff with the best melee-defense wand", s => s.BuffWandPrefersDefense ?? false, (s, v) => s.BuffWandPrefersDefense = v,
                "When buffing has to take a wand out, use the listed caster with the highest melee defense bonus\n" +
                "(the defense you keep while buffing or debuffing with it), then the usual order. A caster already\n" +
                "in hand is used as it is. Off: the first listed caster. /ra buffwanddefense [on|off]",
                when: s => s.BuffWandPrefersDefense.HasValue),
            Spacer(),
            Section("Protections (untick to skip)"),
            BuffToggles(ProtToggles),
            Spacer(),
            Section("Banes (untick to skip)"),
            BuffToggles(BaneToggles),
            Spacer(),
            Section("Buff Difficulty (Min Buffed Skill)"),
            Tiers(
                new Func<RynthAiSettings, int>[] { s => s.BuffMinSkillLevelTier1, s => s.BuffMinSkillLevelTier2, s => s.BuffMinSkillLevelTier3, s => s.BuffMinSkillLevelTier4,
                                                   s => s.BuffMinSkillLevelTier5, s => s.BuffMinSkillLevelTier6, s => s.BuffMinSkillLevelTier7, s => s.BuffMinSkillLevelTier8 },
                new Action<RynthAiSettings, int>[] { (s, v) => s.BuffMinSkillLevelTier1 = v, (s, v) => s.BuffMinSkillLevelTier2 = v, (s, v) => s.BuffMinSkillLevelTier3 = v, (s, v) => s.BuffMinSkillLevelTier4 = v,
                                                     (s, v) => s.BuffMinSkillLevelTier5 = v, (s, v) => s.BuffMinSkillLevelTier6 = v, (s, v) => s.BuffMinSkillLevelTier7 = v, (s, v) => s.BuffMinSkillLevelTier8 = v }))),

        new("Looting", new[]
        {
            LootProfileRow(),
            Bool("Enable Looting", s => s.EnableLooting, (s, v) => s.EnableLooting = v),
            Bool("Boost Loot Priority", s => s.BoostLootPriority, (s, v) => s.BoostLootPriority = v),
            Combo("Loot Mode", LootModeNames, s => Math.Clamp(s.LootMode ?? 0, 0, LootModeNames.Length - 1),
                (s, v) => s.LootMode = Math.Clamp(v, 0, LootModeNames.Length - 1),
                "Profile (default): loot what the loaded loot profile keeps.\n" +
                "Rares and needed mana stones only: the loot profile isn't used; rares are looted, and mana stones while\n" +
                "you keep fewer than you want. Also: /ra loot mode, the dashboard's loot button, the meta setting LootMode.",
                when: s => s.LootMode.HasValue),
            Bool("Loot Only Rare Corpses", s => s.LootOnlyRareCorpses, (s, v) => s.LootOnlyRareCorpses = v),
            Bool("Learn Unknown Spells", s => s.ReadUnknownScrolls, (s, v) => s.ReadUnknownScrolls = v,
                "Loots scrolls of spells you don't know and can learn (magic school trained or\nspecialized, skill high enough), and reads them when it's safe. Scrolls already\nin your pack are read too. Needs Enable Looting for corpses."),
            Bool("Pickup with macro off", s => s.LootChestsMacroOff, (s, v) => s.LootChestsMacroOff = v,
                "A chest you open is looted by the loaded loot profile even with the macro or Looting off.", gates: true),
            Bool("   Leave the chest open", s => s.LootChestsMacroOffLeaveOpen, (s, v) => s.LootChestsMacroOffLeaveOpen = v,
                "When the pickup is done the chest stays open and chat says what was taken, so you can check it\n" +
                "and take anything your profile missed. Untick it and RynthAi closes the chest when it's done\n" +
                "(some chests lock again on close).", when: s => s.LootChestsMacroOff),
            Bool("Loot Nearby Chests", s => s.LootNearbyChests ?? false, (s, v) => s.LootNearbyChests = v,
                "While the macro runs with Looting on and you're not fighting, walks to a chest within loot range\n" +
                "(Corpse Max range), opens it and loots it by your loot profile, then leaves it alone until it resets\n" +
                "(it locks again, or the chest relock wait passes). A locked chest: a key you carry that fits is used;\n" +
                "else a lockpick, if your Lockpick skill gives you at least 50% against its lock; else it's skipped\n" +
                "and tried again in 10 minutes. Corpses come first. Off by default. Status: /ra chests.",
                when: s => s.LootNearbyChests.HasValue),
            Int("Chest relock wait (s)", s => s.ChestRelockWaitSec ?? 125, (s, v) => s.ChestRelockWaitSec = v, 5, 600, 5,
                "The Item Tool's chest key looter: the next key goes into a chest this long after it was opened (sooner when the\n" +
                "chest shows locked again). 125 covers ACE's usual chest reset (120 s); a chest that resets sooner can use less.\n" +
                "The same value as the Item Tool's re-lock wait. Also: /ra itemtool relock.",
                when: s => s.ChestRelockWaitSec.HasValue),
            Bool("Stop Looting When Pack Full", s => s.StopLootingWhenPackFull, (s, v) => s.StopLootingWhenPackFull = v,
                "Don't start on another corpse when no pack has a free slot (says so once in chat)."),
            Bool("Jump When Looting", s => s.LootJumpEnabled, (s, v) => s.LootJumpEnabled = v, gates: true),
            Int("Jump Height", s => s.LootJumpHeight, (s, v) => s.LootJumpHeight = v, 1, 100, 5, when: s => s.LootJumpEnabled),
            Bool("Loot Items On Ground", s => s.EnableGroundLoot, (s, v) => s.EnableGroundLoot = v,
                "Pick up loose items on the ground that match your loot profile, within Corpse Max range.\nCorpses always come first. Status and rescan: /ra groundloot."),
            Spacer(HasLootByName),
            Section("Loot By Name", HasLootByName),
            Text("Names", s => s.LootByNames ?? string.Empty, (s, v) => s.LootByNames = v.Trim(),
                "Anything lying in the world with one of these names, inside the radius below, is used while the bot runs\nwith Looting on: a chest or cache is opened (and looted by your loot profile), an item on the ground is\npicked up. Separate names with |. A name must match the whole name (any case); put * at the start and/or\nend to match part of one: *cache* matches Unearthed Cache. Also: /ra lootname add|remove|list.",
                hint: "Unearthed Cache | *Doubloon*") with { VisibleWhen = HasLootByName },
            Float("Radius (yd)", s => s.LootByNameRadius ?? 30f, (s, v) => s.LootByNameRadius = v, 3, 200, 1,
                "How far from the character to look for these names. Default 30.",
                when: s => HasLootByName(s) && !string.IsNullOrWhiteSpace(s.LootByNames)),
            Spacer(),
            Section("Corpse Ownership"),
            Combo("Loot From", LootOwnershipModes, s => s.LootOwnership, (s, v) => s.LootOwnership = v),
            Bool("Recover My Corpse", s => s.LootOwnCorpse, (s, v) => s.LootOwnCorpse = v,
                "When your own corpse (\"Corpse of <you>\") is within loot range, open it and take every\nitem on it, whatever the loot profile and Loot From say. Needs Enable Looting.\n/ra owncorpse says where your last corpse is."),
            Bool("Travel Back To My Corpse", s => s.TravelToOwnCorpse, (s, v) => s.TravelToOwnCorpse = v,
                "After a death, walk back to where you died with RynthNav (outdoor deaths only),\nfighting on the way as usual, recover the corpse, then carry on. Needs the macro\nrunning and RynthNav loaded. /ra owncorpse stop cancels."),
            ChatButton("Where Is My Corpse", "Say in chat", "/ra owncorpse",
                "Where your last corpse is, how far, and whether RynthAi is on its way to it (/ra owncorpse)."),
            ChatButton("Go To My Corpse", "Go", "/ra owncorpse go",
                "Walk back to your last corpse now with RynthNav and recover it (/ra owncorpse go)."),
            ChatButton("Stop Going To My Corpse", "Stop", "/ra owncorpse stop",
                "Stop the walk back to your corpse (/ra owncorpse stop)."),
            Spacer(),
            Section("Loot Timers (ms)"),
            EditButton("Optimized defaults", "Use optimized defaults", LootTimerDefaults.Apply,
                "Set the six loot timers RynthAi's corpse looting reads (everything here except Inter-Item\n" +
                "Delay and Closing Delay) to the optimized defaults, measured from live looting on ACE\n" +
                "(226 corpses): Content Settle 100, Empty Corpse Wait 300, Assess Window 300,\n" +
                "Loot Retry Timeout 1000, Corpse Open Retry 1500, Corpse Timeout 12000."),
            Int("Inter-Item Delay", s => s.LootInterItemDelayMs, (s, v) => s.LootInterItemDelayMs = v, 0, 5000, 25),
            Int("Content Settle", s => s.LootContentSettleMs, (s, v) => s.LootContentSettleMs = v, 0, 5000, 25,
                "Wait after an open for the container's items. Only used when the items\naren't already known; on ACE they always were. Optimized default: 100."),
            Int("Empty Corpse Wait", s => s.LootEmptyCorpseMs, (s, v) => s.LootEmptyCorpseMs = v, 0, 5000, 25,
                "Wait for a corpse's contents before probing it or calling it empty. Optimized default: 300."),
            Int("Closing Delay", s => s.LootClosingDelayMs, (s, v) => s.LootClosingDelayMs = v, 0, 5000, 25),
            Int("Assess Window", s => s.LootAssessWindowMs, (s, v) => s.LootAssessWindowMs = v, 0, 5000, 25,
                "Hold items for their appraisal. Measured replies: 127 ms typical,\n256 ms at the 95th percentile, 350 ms at most. Optimized default: 300."),
            Int("Loot Retry Timeout", s => s.LootRetryTimeoutMs, (s, v) => s.LootRetryTimeoutMs = v, 0, 10000, 100,
                "Wait, once the character is still, before resending a pickup that hasn't\nlanded. Too short resends pickups the server is still doing. Optimized default: 1000."),
            Int("Corpse Open Retry", s => s.LootOpenRetryMs, (s, v) => s.LootOpenRetryMs = v, 0, 10000, 100,
                "Wait before sending another open to a corpse that hasn't opened. Optimized default: 1500."),
            Int("Corpse Timeout", s => s.LootCorpseTimeoutMs, (s, v) => s.LootCorpseTimeoutMs = v, 0, 60000, 500,
                "Give up on a claimed corpse after this long. The clock stops during combat\nand buffing. Optimized default: 12000."),
        }),

        // New 2026-11-11: what happens to items once they are in your packs (from Looting, Misc and Display).
        new("Inventory", new[]
        {
            Section("Packs"),
            Bool("Enable Autostack", s => s.EnableAutostack, (s, v) => s.EnableAutostack = v),
            Bool("Enable Autocram", s => s.EnableAutocram, (s, v) => s.EnableAutocram = v,
                "Automatically moves items from your main pack into side packs.\nNote: recently used weapons stay in the main pack.",
                disabledWhen: s => s.AutoSortOn, disabledTip: CramOffForSortTip),
            ChatButton("Tidy Packs Now", "Stack and cram", "/mt autopack",
                "One pass now: stack what stacks and move items from the main pack into side packs (/mt autopack).\nAutostack and Autocram above do it on their own while they are on."),
            Button("Floating HUDs", "Inventory HUDs...", () => RynthAiCommands.ApplyRemoteCommand("huds", "show"),
                "Opens the floating pack item count HUD / Mini Remote setup (/ra huds).\nThe Item Count panel is separate (/rc itemcount; Inventory's Count button)."),
            Spacer(),
            Section("Aetheria"),
            Bool("Unbox Aetheria When Idle", s => s.UnboxAetheriaWhenIdle, (s, v) => s.UnboxAetheriaWhenIdle = v,
                "With the macro on and nothing to fight or loot, uses an Aetheria Mana Stone on each Coalesced\n" +
                "Aetheria in your pack, one at a time, to reveal its sigil. The server puts you in peace mode for\n" +
                "the clap; combat takes its stance again for the next fight. The stone isn't used up.\n" +
                "Says once in chat when coalesced aetheria are left and no stone is. Status: /ra aetheria."),
            ChatButton("Unbox Aetheria Now", "Unbox", "/ra aetheria unbox",
                "Unbox every Coalesced Aetheria in your pack now, one at a time, setting on or off\n" +
                "(with the macro on it waits for a quiet moment) (/ra aetheria unbox)."),
            Spacer(),
            Section("Salvage"),
            Bool("Combine Salvage Bags", s => s.EnableCombineSalvage, (s, v) => s.EnableCombineSalvage = v,
                "After the salvage queue empties, move same-name bags together so the server merges them."),
            Bool("Combine Bags During Salvage", s => s.CombineBagsDuringSalvage, (s, v) => s.CombineBagsDuringSalvage = v,
                "When salvaging an item, also add any under-full salvage bag of the same material to the salvage panel."),
            Bool("Salvage Without The Panel", s => s.SalvageWithoutPanel, (s, v) => s.SalvageWithoutPanel = v,
                "Salvage (and combine bags) by sending the salvage request to the server directly:\nAC's salvage panel never opens. When a request changes nothing, that batch is tried once\nthrough the panel. Needs an engine with plugin API v82; otherwise the panel is used."),
            Bool("Loot Salvage Without A UST", s => s.LootSalvageWithoutUst, (s, v) => s.LootSalvageWithoutUst = v,
                "With no UST (salvaging tool) in your pack, still take items only a Salvage rule wants and keep them\nin the pack, for a character that salvages elsewhere. Off: they stay on the corpse."),
            Spacer(),
            Section("Salvage Timers (ms) - First / Fast"),
            Int("Open (First)", s => s.SalvageOpenDelayFirstMs, (s, v) => s.SalvageOpenDelayFirstMs = v, 0, 5000, 50),
            Int("Open (Fast)", s => s.SalvageOpenDelayFastMs, (s, v) => s.SalvageOpenDelayFastMs = v, 0, 2000, 25),
            Int("Add Item (First)", s => s.SalvageAddDelayFirstMs, (s, v) => s.SalvageAddDelayFirstMs = v, 0, 5000, 50),
            Int("Add Item (Fast)", s => s.SalvageAddDelayFastMs, (s, v) => s.SalvageAddDelayFastMs = v, 0, 2000, 25),
            Int("Salvage Click", s => s.SalvageSalvageDelayMs, (s, v) => s.SalvageSalvageDelayMs = v, 0, 2000, 25),
            Int("Result (First)", s => s.SalvageResultDelayFirstMs, (s, v) => s.SalvageResultDelayFirstMs = v, 0, 5000, 50),
            Int("Result (Fast)", s => s.SalvageResultDelayFastMs, (s, v) => s.SalvageResultDelayFastMs = v, 0, 2000, 25),
            Spacer(),
            Section("Giving And Trading"),
            Int("Give Interval (ms)", s => s.GiveQueueIntervalMs, (s, v) => s.GiveQueueIntervalMs = v, 0, 2000, 25,
                "Smallest gap between two gives (/ub give, /ub ig, /ra give...). 0 = as fast as the server\ntakes them: each give goes as soon as the last one is answered."),
            Spacer(),
            Section("Item Info"),
            Bool("Describe Items When Selected", s => s.ItemInfoOnSelect, (s, v) => s.ItemInfoOnSelect = v,
                "Print a Mag-style description of an item in chat when you select it, identifying it\nfirst when needed. Items the bot selects while looting are skipped.\nAlso: /ra iteminfo on|off."),
            Button("Item Info Options", "Open...", () => RynthAiCommands.ApplyRemoteCommand("iteminfo", "window"),
                "Which fields the description shows, which item types are described on select, and its chat\ntype and text colour (/ra iteminfo window)."),
        }),

        new("Vendoring", new[]
        {
            Section("AutoVendor"),
            Bool("Enabled", s => s.AutoVendorEnabled, (s, v) => s.AutoVendorEnabled = v,
                "Buy and sell by a loot profile when a vendor opens (and allow /ub autovendor).\nProfile: <Vendor Name>.utl, else default.utl, from your character's AutoVendor folder,\nthen the server's (RynthAi\\AutoVendor\\<server>), then RynthAi\\AutoVendor."),
            Bool("Test Mode (only print what it would do)", s => s.AutoVendorTestMode, (s, v) => s.AutoVendorTestMode = v,
                "Lists what would be bought and sold without trading. Leave this on until the lists look right."),
            Bool("Buy", s => s.AutoVendorEnableBuying, (s, v) => s.AutoVendorEnableBuying = v),
            Bool("Sell", s => s.AutoVendorEnableSelling, (s, v) => s.AutoVendorEnableSelling = v),
            Bool("Only Sell From Main Pack", s => s.AutoVendorOnlyFromMainPack, (s, v) => s.AutoVendorOnlyFromMainPack = v),
            Bool("Show Merchant Info", s => s.AutoVendorShowMerchantInfo, (s, v) => s.AutoVendorShowMerchantInfo = v,
                "Print the vendor's buy/sell rates and max value when it opens."),
            Bool("Think When Finished", s => s.AutoVendorThink, (s, v) => s.AutoVendorThink = v,
                "Send 'AutoVendor finished: <vendor>' (and failures) as a /tell to yourself, for metas."),
            Spacer(),
            Section("/ub vendor open"),
            Int("Tries", s => s.AutoVendorTries, (s, v) => s.AutoVendorTries = v, 1, 20, 1),
            Int("Time Between Tries (ms)", s => s.AutoVendorTriesTime, (s, v) => s.AutoVendorTriesTime = v, 500, 30000, 250),
            Spacer(),
            Note("Never sold: equipped, attuned, bonded, retained, tinkered, imbued, inscribed, rare, zero value, packs, or anything a Keep rule could match."),
        }),

        // ── Support ──
        new("Diagnostics", new[]
        {
            Section("Logging & Debugging"),
            Bool("Debug to chat", s => s.DiagDebugToChat, (s, v) => s.DiagDebugToChat = v,
                "Echo trace lines and errors from the categories ticked below into the chat window.\nAlso: /ra debug on|off."),
            Bool("Daily RynthAi log file", s => s.DiagFileLogAll, (s, v) => s.DiagFileLogAll = v,
                "Mirror every RynthAi log line to rynthai_<date>.txt in the log folder (kept 7 days).\nAlso: /ra logs file on|off."),
            Button("Log Folder", "Open", () => RynthAiCommands.ApplyRemoteCommand("logs", "open"),
                "Open RynthAi's Logs\\Diagnostics folder in Explorer (/ra logs open)."),
            Button("Old Log Files", "Prune", () => RynthAiCommands.ApplyRemoteCommand("logs", "prune"),
                "Delete diagnostics files past the retention limit now (/ra logs prune)."),
            Spacer(),
            Section("Trace Per Category"),
            new SettingRow(SettingKind.TraceCategories, "Categories",
                "Ticked categories write their trace lines to Trace\\<Category>_<date>.txt (/ra trace <category> on|off)."),
            Note("+log = the category is at Info: its trace lines also go to the normal log. The launcher's Logging page sets Off, Trace or Info."),
            Note("Exceptions always go to exceptions_<date>.txt with full stack traces (throttled). Settings here are for this PC, not the profile."),
            Spacer(),
            // Stored in engine.json for every client (EngineSettings.UiCostLog, UiCostThresholdMs; ImGui/UiCost.cs).
            Section("UI Frame Cost"),
            Bool("Time the UI frame's parts", _ => Plugins.EngineSettings.UiCostLog,
                (_, v) => Plugins.EngineSettings.UiCostLog = v,
                "On (default): every panel, plugin window and overlay is timed as it draws, and a slow UI frame\n" +
                "writes one [UiCost] line to the log naming its slowest parts (at most one every 5 s). The heartbeat\n" +
                "adds uitop= with the top 3 while UI frames are slow. Costs a few microseconds a frame. Also: /rc uicost on|off."),
            Int("   Slow frame (ms)", _ => Plugins.EngineSettings.UiCostThresholdMs,
                (_, v) => Plugins.EngineSettings.UiCostThresholdMs = v,
                ImGuiBackend.UiCostModel.MinThresholdMs, ImGuiBackend.UiCostModel.MaxThresholdMs, 5,
                "A UI frame this long or longer is logged with its breakdown. Default 50. Also: /rc uicost <ms>.",
                when: _ => Plugins.EngineSettings.UiCostLog),
            Button("   Breakdown", "Print to chat",
                () => Compatibility.RynthCoreChatCommands.TryHandle("/rc uicost now", Compatibility.ChatCommandOrigin.Player),
                "Which parts of the UI frame took the time over the last few seconds, and the slowest frame part by part\n" +
                "(/rc uicost now)."),
        }, "Support"),
    });

    // ── Where each section is saved (2026-12-04, report R-20261201-172835-d875) ──────────────────────
    // The player couldn't tell which settings follow the profile and which stay with the PC. Every
    // section header carries a tag: the tab's own place (RynthCore's tabs and Diagnostics: this PC;
    // RynthAi's: the profile), unless the section says otherwise below. Methods, not static fields:
    // Tabs is built during static init, before fields declared after it.

    private const string PcTip = "Saved for this PC: every character on it uses these.";
    private const string ProfileTip =
        "Saved in the RynthAi settings profile (the Profile picker): characters on the same profile share these.";
    private const string CharacterTip = "Saved for this character only.";

    private static SettingsTab[] WithScopes(SettingsTab[] tabs)
    {
        for (int t = 0; t < tabs.Length; t++)
        {
            SettingRow[] rows = tabs[t].Rows;
            for (int i = 0; i < rows.Length; i++)
                if (rows[i].Kind == SettingKind.Section && rows[i].Scope == null)
                {
                    var (scope, tip) = ScopeOf(tabs[t].Name, rows[i].Label);
                    rows[i] = rows[i] with { Scope = scope, ScopeTip = tip };
                }
        }
        return tabs;
    }

    private static (string Scope, string Tip) ScopeOf(string tab, string section) => (tab, section) switch
    {
        ("Interface", "RynthCore Toolbar") => ("MIXED",
            "The toolbar's size is saved for this PC. Its rows and icons per row are saved with the window layout:\n" +
            "for this character while Panel Layout Per Character is on, else for this PC."),
        ("Interface", "Hide The Game's Own") => ("MIXED",
            "Hide retail radar and Hide retail power bar are saved in the RynthAi profile; the rest for this PC."),
        ("Interface", "Your Vitals") => ("MIXED",
            "Show Target Stamina / Mana is saved in the RynthAi profile; the rest for this PC."),
        ("Interface", "In The Retail Toolbar's Place") => ("MIXED",
            "Which windows show is saved with the window layout (for this character while Panel Layout Per\n" +
            "Character is on); their size for this PC."),
        ("Game Client", "Performance") => ("MIXED",
            "The FPS limit rows are saved in the RynthAi profile and the Video patch for this character;\n" +
            "the frame cap and Background Identify for this PC."),
        ("Game Client", "Server") => ("THIS CHARACTER", CharacterTip),
        // RynthNav's own switches (sent as /rnav mesh commands), not RynthAi's profile: no tag.
        ("Navigation", NavmeshView.SectionLabel) => ("", ""),
        ("Interface" or "Game Client" or "Hotkeys" or "Diagnostics", _) => ("THIS PC", PcTip),
        _ => ("PROFILE", ProfileTip),
    };
}
