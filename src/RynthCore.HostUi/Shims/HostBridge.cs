// ============================================================================
//  RynthCore.HostUi - Shims/HostBridge.cs
//  What the engine's dashboard files get from the program that hosts them. In
//  acclient.exe that is the engine; in rynth-host it is RynthCore.Headless, which
//  fills these in before the first frame (HostDashboard.Attach). Everything here
//  runs on the one thread that ticks the plugins and draws the panels.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Numerics;

namespace RynthCore.HostUi;

/// <summary>A plugin the host has loaded, as the dashboard's files see one.</summary>
internal readonly record struct HostPlugin(string Name, string Version, bool Running);

internal delegate int HostRenderEmbed(string pluginName, string surface, Vector2 size, out Vector2 want);

/// <summary>
/// The objects the client knows about and where the character stands, as the Sense panel and the Ranges drawer
/// read them (the engine's main-thread snapshots). Filled in by RynthCore.Headless (HostContext.Surroundings.cs).
/// </summary>
internal interface IHostWorld
{
    /// <summary>Every object the server described to this client.</summary>
    uint[] ObjectIds();
    /// <summary>The object's type, description bits, container, wielder and weenie class.</summary>
    bool TryGetHeader(uint id, out uint itemType, out uint bitfield, out uint container, out uint wielder, out uint wcid);
    bool TryGetPosition(uint id, out uint cell, out float x, out float y, out float z);
    bool TryGetAttackable(uint id, out bool attackable);
    bool TryGetInstanceId(uint id, uint stype, out uint value);
    bool TryGetPlayerPose(out uint cell, out float x, out float y, out float z, out float qw, out float qz);
    bool Portaling { get; }
}

internal static class HostBridge
{
    /// <summary>The world around the character; null without a client.</summary>
    public static IHostWorld? World;

    /// <summary>Prints a line in the player's chat (text, AC chat type). On the plugin thread only: HostDashboard.Step sends what was queued.</summary>
    public static Action<string, int> WriteToChat = (_, _) => { };

    /// <summary>The loaded plugins, in load order.</summary>
    public static Func<IReadOnlyList<HostPlugin>> Plugins = () => Array.Empty<HostPlugin>();

    /// <summary>A plugin's export by the plugin's name and the export's, or zero.</summary>
    public static Func<string, string, IntPtr> ResolveExport = (_, _) => IntPtr.Zero;

    /// <summary>
    /// rynth-host is shutting down a client's plugins, or a new client's plugins took over: the dashboard's data
    /// sources and commands drop the exports they bound (and their snapshots) and bind to the live plugins again,
    /// as the engine's do on PluginManager.PluginsUnloaded. Without it, after a relog the Items faces kept reading
    /// and saving through the previous RynthAi copy, which had shut down: empty lists, and saves of those lists.
    /// </summary>
    public static void NotifyPluginsUnloaded() => RynthCore.Engine.Plugins.PluginManager.RaiseUnloaded();

    /// <summary>Lets a plugin draw one of its surfaces (RynthPluginRenderEmbed) in the window being drawn: 1 drawn, 0 not ready, -1 no plugin, -2 failed.</summary>
    public static HostRenderEmbed RenderEmbed = (string _, string _, Vector2 _, out Vector2 want) => { want = Vector2.Zero; return -1; };

    /// <summary>A line for the host's log.</summary>
    public static Action<string> Log = _ => { };

    /// <summary>A chat command typed for the player (a /ra or /rc line), as the dashboard's buttons send some.</summary>
    public static Action<string> RunCommand = _ => { };

    /// <summary>The currently selected object in the client, 0 for none.</summary>
    public static Func<uint> SelectedObject = () => 0;

    /// <summary>The Inventory panel's reads and item actions (Shims/Inventory.cs); null without a character.</summary>
    public static IHostInventory? Inventory;

    /// <summary>The world and character in it ("" for both outside the world): the per-character files' key.</summary>
    public static Func<(string Server, string Character)> Character = () => (string.Empty, string.Empty);

    /// <summary>The spell bar: the eight tabs of spell favourites (null when unknown), the cast-busy state, and a cast.</summary>
    public static Func<uint[][]?> SpellBars = () => null;
    public static Func<int> CastBusy = () => 0;
    /// <summary>Target 0: AC's own rule (on yourself for a spell cast on yourself, else the selected target).</summary>
    public static Func<uint, uint, bool> Cast = (_, _) => false;

    /// <summary>An object's name, when the host knows it.</summary>
    public static Func<uint, string?> ObjectName = _ => null;

    /// <summary>True while the character is in the world.</summary>
    public static Func<bool> InWorld = () => false;

    /// <summary>An object's icon layers (icon, underlay, overlay, UI effects, item type), null when unknown.</summary>
    public static Func<uint, (uint Icon, uint Underlay, uint Overlay, uint Effects, uint ItemType)?> ObjectIcon = _ => null;

    /// <summary>A spell's icon id, 0 when unknown.</summary>
    public static Func<uint, uint> SpellIcon = _ => 0;

    /// <summary>The client's client_portal.dat (icons), null when there is none to read.</summary>
    public static Func<string?> PortalDat = () => null;

    // ── the Skills panel (Shims/Skills.cs) ──────────────────────────────

    /// <summary>The server's clock (seconds), 0 before the first sync.</summary>
    public static Func<double> ServerTime = () => 0;

    /// <summary>The player's skills, attributes, vitals and XP into the snapshot; false when not in the world.</summary>
    public static Func<Engine.Compatibility.PlayerProgress, bool> ReadPlayerProgress = _ => false;

    /// <summary>The player's enchantments (spell, expiry, StatMod type, key, value, category); the count, -1 when unknown.</summary>
    public static Func<uint[], double[], uint[], uint[], float[], uint[], int> ReadStatBuffs = (_, _, _, _, _, _) => -1;

    /// <summary>The portal SkillTable and XpTable, null when the client's dat can't be read.</summary>
    public static Func<Engine.ImGuiBackend.Panels.SkillDatTables?> SkillTables = () => null;

    /// <summary>True when raises can be sent (a session is attached).</summary>
    public static Func<bool> TrainingAvailable = () => false;

    /// <summary>Sends a raise (kind 1 attribute, 2 vital, 3 skill: XP) or a train (4: credits), as the plugin API does.</summary>
    public static Func<uint, uint, uint, bool> SendTraining = (_, _, _) => false;
}
