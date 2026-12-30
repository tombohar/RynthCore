// ============================================================================
//  RynthCore.Engine - Plugins/PluginContractVersion.cs
//  The plugin API's version: the number of the last table (RynthCoreAPI) layout.
//
//  One file, compiled into three assemblies so they can't disagree:
//    - the engine (this folder), which hands it to plugins in RynthCoreAPI.Version;
//    - the SDK (RynthCore.PluginSdk), as RynthCoreHost.CurrentApiVersion;
//    - the launcher (RynthCore.App.Avalonia), as the API of the engine it installed,
//      to hold back feed plugins whose minEngineApi is newer.
//  tools\PluginManifestTests also checks the SDK's table covers this version.
// ============================================================================

namespace RynthCore.Engine.Plugins;

/// <summary>Current API version. Bump when adding fields to RynthCoreAPI (and the SDK's RynthCoreApiNative).</summary>
internal static class PluginContractVersion
{
    // v81: GetMergeStackResult (was v77 on QOL-items, then v80; renumbered after upstream's v77-v80).
    // v82: SalvageDirect (salvage without the salvage panel; was v81 on feature/salvage-direct).
    // v83: GetObjectServerAge and RemoveClientObject (ghost creatures, 2026-10-12).
    // v84: GetObjectProperties (every property of an object, for /ub propertydump; 2026-10-13).
    // v85: ArmConfirmation and GetLastConfirmation (answer the server's yes/no prompt, e.g. the
    //      craft chance, for a plugin; from SilentKelpie's build, 2026-10-15).
    // v86: GetServerStateJson (the server list, active server and owning plugins for every plugin;
    //      server plugins declare their server in their manifest; from SilentKelpie's build).
    // v87: GetWieldedItems (what the player wields and where, from the server's wield / contain /
    //      drop messages: EquipmentTracker; the client's own fields go stale, 2026-10-18).
    // v88: managed plugins find their common dependencies in Runtime\PluginShared (installed with
    //      RynthCore), so the update feed ships each managed plugin as one DLL; releases build the
    //      plugins managed (collectible: a reload frees them) and they declare minEngineApi 88.
    // v89: plugin windows: GetUiColor, GetUiFont and SetPanelOpen (the engine hosts the windows
    //      a plugin's sections manifest declares; the plugin draws them; docs/PLUGIN_WINDOWS.md).
    // v90: windows that draw their own frame (manifest "chrome": "none", "fitHeight"):
    //      PanelDragWithLastItem, SetPanelPopOut, PanelTextSize; GetUiColor's Muted and instrument
    //      shades (KeyFace, Hairline, Inset, Faint), GetUiFont's Dash and Narrow fonts (2026-10-21).
    // v91: SetAmbientLightFloor and GetAmbientLight: a floor under AC's world ambient light, drawn
    //      in this client only (D3D9/AmbientLight.cs; RynthVision's dungeon light, 2026-10-27).
    //      No table change, same release: RenderSettingsDrawer also draws "nameplates" and
    //      "combattext" (popped out too), the engine-owned tabs of RynthVision's own Vision window.
    // v92: SetActionKey op 3, a RynthCore command's key as an engine hotkey only (AC's keymap untouched),
    //      and the SDK's BindCommandKeyOnly / UnbindCommandKeyOnly; no new function or field, but a plugin
    //      calling them needs this SDK in Runtime\PluginShared (fix/keymap-follow-change, 2026-10-27).
    // v93: GetMonsterHealth: the monster plates' last SERVER health reading for an object and its age in ms
    //      (MonsterHudData.TryGetServerHealth; the plates' round-robin probe replies included, their hit
    //      estimates never), so a plugin can rank every nearby monster by health while the server streams
    //      only the queried one. The probe replies still don't reach plugins as UpdateHealth. Read-only,
    //      any thread (feature/hud-health-for-plugins, 2026-11-07). Note: feature/reload-state,
    //      feature/engine-events and the branches built on them (unmerged) also use 93 and 94; whichever
    //      merges second renumbers.
    // v94: WebPanelOpen, WebPanelNavigate, WebPanelClose and WebPanelGetState: a WebView2 web panel over the
    //      game window (WebPanel\WebPanelApi.cs; DreamWeave's in-game market and tools), appended after v93's
    //      GetMonsterHealth (was v93 on up/web-panel; renumbered after upstream's v93). The number is
    //      PROVISIONAL: the unmerged branches named under v93 also use 94; whichever merges second renumbers.
    // v95: no table change. SectionManifest.cs reads a plugin window's "barMenu" (a hover dropdown on its
    //      bar icon: up to 6 items of id, tooltip, icon and a /command the engine runs on click). Engines
    //      before v95 ignore the key (was v94 on up/bar-menu; renumbered after upstream's v93). The number
    //      is PROVISIONAL, as 94 is: whichever merges second renumbers.
    /// <summary>The API version that added the "barMenu" manifest key; a plugin declaring it pins its own copy against this.</summary>
    public const uint BarMenu = 95;

    // v96: RESERVED for another contributor's request slot (jump-loot resend); not used here.
    // v97: no table change. ArmConfirmation takes ConfirmationArmPolicy.ArmFlagLeaveBelow (0x100) OR'ed into
    //      minPercent: a second, sticky slot. A prompt at or above its minimum is answered Yes, one below it (or
    //      without a percent) is left to the client's dialog instead of answered No, and the arm stays armed for
    //      the next prompt until it times out (120 s at most) or is disarmed (the flag with timeoutMs <= 0). The
    //      v85 one-shot slot goes first, and a one-shot arm or disarm never touches the sticky one. Outcome 5
    //      (AcceptedSticky): the sticky arm said Yes (RynthAi's "Auto-confirm crafting", 2026-11-11). Engines
    //      before v97 refuse the flag as bad arguments (-3), so a plugin fails cleanly there. The SDK's
    //      HasConfirmationLeaveBelow / ArmConfirmationLeaveBelow / DisarmConfirmationLeaveBelow. PROVISIONAL like
    //      94 and 95 (feature/auto-confirm-craft): whichever merges second renumbers (never onto 96).
    /// <summary>The API version whose ArmConfirmation takes the leave-below (sticky) flag.</summary>
    public const uint ConfirmationLeaveBelow = 97;

    // v98: no table change. Runtime\PluginShared's RynthCore.LootSdk gained Keep # per day (VTankLootRule.PerDayHours,
    //      LootPerDay, LootEditSession.Say; 2026.11.23.1). Release plugins ship alone and bind PluginShared's copy,
    //      so a RynthAi built against it threw MissingMethodException on a 2026.11.19.1 core and turned looting off.
    //      The number had stayed 97, so the launcher let it install there (2026.11.23.3). A changed public surface in
    //      a PluginShared assembly needs an API bump, like a table change.
    /// <summary>The API version whose PluginShared RynthCore.LootSdk has Keep # per day.</summary>
    public const uint LootSdkPerDay = 98;

    // v99: CameraAction(action, pressed): AC's own camera keys from a plugin (Compatibility\AcCamera.cs) - turn,
    //      raise, lower, closer and farther held until let go, the default view ("home") and first person - for
    //      the phone's Live view (RynthRemote 0.11). The SDK's HasCameraAction / CameraAction / RynthCameraAction.
    /// <summary>The API version with CameraAction.</summary>
    public const uint Camera = 99;

    // v100: GetPlayerPick(objectId*, kind*) -> seq: the player's last pick (Compatibility\PlayerPicks.cs), a selection
    //      of their own (not one made through this API, right after their own mouse button or key) or a middle-click
    //      on the 3D view (AC's object under the cursor, SmartBoxMouseHooks; the selection is unchanged); and
    //      GetCreatureAttributes(id, values*6, enchantBits*): a creature's six attributes from its last successful
    //      assess (AppraisalHooks). For an appraisal window that stays on the player's pick while a bot selects
    //      (RynthDefective's Appraisal, feature/appraisal-window, 2026-11-28). The SDK's HasPlayerPick /
    //      GetPlayerPick / RynthPickKind, HasCreatureAttributes / TryGetCreatureAttributes. Also: a plugin's sections
    //      manifest may declare 12 windows (SectionManifest.MaxWindows, was 8). PROVISIONAL: whichever
    //      branch merges second renumbers.
    /// <summary>The API version with GetPlayerPick and GetCreatureAttributes.</summary>
    public const uint PlayerPick = 100;

    // v101: no table change. GetPlayerPick reports kind 3 (Hotkey): the player's "Appraise the selected / hovered
    //      object" hotkey (Settings > Hotkeys; the object under the mouse, else the selection). A plugin that lets the
    //      player turn the middle-click off (RynthDefective's Appraisal trigger) needs this engine, or the player is
    //      left with no way to appraise. The SDK's HasAppraiseHotkey (2026-12-11).
    /// <summary>The API version whose GetPlayerPick reports the Appraise hotkey (kind 3).</summary>
    public const uint AppraiseHotkey = 101;

    // v102: SetMotionSpeed(motion, enabled, speed, hold): a movement motion at a fraction of full speed through AC's own
    //       MovePlayer (turn, walk, run, sidestep), changeable while held - the phone's analog stick (RynthRemote 0.12).
    //       Its table slot follows v100's two (GetPlayerPickFn, GetCreatureAttributesFn), the same shape as the release line.
    /// <summary>The API version with SetMotionSpeed.</summary>
    public const uint MotionSpeed = 102;

    // v103: GetClientDataFolder(buffer, length) -> bytes: the folder holding the client's .dat files (client_portal.dat,
    //      client_cell_1.dat), UTF-8. The engine answers acclient.exe's own folder; rynth-host the folder its link client
    //      named in HELLO's datDir (else --ac-folder, else the default install). For plugins that read the dats
    //      themselves (RynthVision's terrain, RynthAi's line of sight and spell components), which used to take the
    //      running program's folder: right in acclient.exe, wrong in rynth-host (2026-12-14). The SDK's
    //      HasClientDataFolder / GetClientDataFolder. Its slot follows SetMotionSpeedFn (v102). It was 102 on the
    //      rynth-host branch until it met the PC line, where SetMotionSpeed had taken 102 (2026-12-14).
    /// <summary>The API version with GetClientDataFolder.</summary>
    public const uint ClientDataFolder = 103;

    // v104: CreateTexture(rgba, width, height) -> texture id, ReleaseTexture(id): a picture from the plugin's own pixels
    //       for ImGui.Image. rynth-host fills them: it keeps the pixels with its icons (HostIcons) and sends them to each
    //       client the first time a frame uses the id (UI_TEXTURE op 1), and drops them there when released (op 0).
    //       The engine leaves them null: in acclient.exe a plugin makes D3D textures on D3DDevice, which rynth-host
    //       has none of (RynthAi's ACMAPS window drew nothing there, "Drawing the map..." for ever, 2026-12-23).
    //       The SDK's HasCreateTexture / CreateTexture / ReleaseTexture. Their slots follow GetClientDataFolderFn (v103).
    /// <summary>The API version with CreateTexture / ReleaseTexture.</summary>
    public const uint PluginTextures = 104;

    // v105: GetObjectBody(id, setupId*, height*, radius*): an object's model id and its height and radius in metres, scale
    //       included, as AC's physics has them (Compatibility\ObjectBody.cs, read in the attackable walk); and
    //       GetCharacterOptions(options1*, options2*): the character's option flags. The server aims every shot by the
    //       target's height (RynthAi's line of sight took every monster for the same height, 2026-12-23), and flies
    //       missiles a fifth faster with Use Fast Missiles on. rynth-host leaves both empty. The SDK's HasObjectBody /
    //       TryGetObjectBody, HasCharacterOptions / TryGetCharacterOptions.
    /// <summary>The API version with GetObjectBody and GetCharacterOptions.</summary>
    public const uint ObjectBody = 105;

    // v106: RequestFellowshipUpdates(): ask the server for the fellowship members' vitals as they change, as AC's Fellowship
    //       panel does when it opens (Compatibility\FellowshipUpdates.cs). RynthAi's Heal Others worked from old numbers
    //       with the panel closed (2026-12-28). rynth-host fills it too. The SDK's HasFellowshipUpdates /
    //       RequestFellowshipUpdates.
    /// <summary>The API version with RequestFellowshipUpdates.</summary>
    public const uint FellowshipUpdates = 106;

    // v107: Nav3DAddMesh(): world shapes with a colour at every corner, additive light, parts seen through walls and corners
    //       that face the camera, in a buffer that grows (D3D9\NavMesh.cs). The older Nav3D calls keep their one colour a
    //       shape and their fixed buffer. rynth-host leaves it empty. The SDK's HasNav3DMesh / Nav3DAddMesh.
    /// <summary>The API version with Nav3DAddMesh.</summary>
    public const uint Nav3DMesh = 107;
    // v108: SendTellById(): a tell by object id, which an NPC hears (ChatCommandDispatcher.TellById), and
    //       HoldContainerOpen(): AC's range check doesn't close a chest while it is looted (Compatibility\LootRangeHold.cs).
    //       rynth-host fills SendTellById; it has no loot window to hold. The SDK's HasSendTellById / SendTellById,
    //       HasHoldContainerOpen / HoldContainerOpen.
    /// <summary>The API version with SendTellById and HoldContainerOpen.</summary>
    public const uint TellById = 108;

    public const uint Current = 108;
}
