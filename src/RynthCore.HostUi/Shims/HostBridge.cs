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

internal static class HostBridge
{
    /// <summary>The loaded plugins, in load order.</summary>
    public static Func<IReadOnlyList<HostPlugin>> Plugins = () => Array.Empty<HostPlugin>();

    /// <summary>A plugin's export by the plugin's name and the export's, or zero.</summary>
    public static Func<string, string, IntPtr> ResolveExport = (_, _) => IntPtr.Zero;

    /// <summary>Lets a plugin draw one of its surfaces (RynthPluginRenderEmbed) in the window being drawn: 1 drawn, 0 not ready, -1 no plugin, -2 failed.</summary>
    public static HostRenderEmbed RenderEmbed = (string _, string _, Vector2 _, out Vector2 want) => { want = Vector2.Zero; return -1; };

    /// <summary>A line for the host's log.</summary>
    public static Action<string> Log = _ => { };

    /// <summary>A chat command typed for the player (a /ra or /rc line), as the dashboard's buttons send some.</summary>
    public static Action<string> RunCommand = _ => { };

    /// <summary>The currently selected object in the client, 0 for none.</summary>
    public static Func<uint> SelectedObject = () => 0;

    /// <summary>An object's name, when the host knows it.</summary>
    public static Func<uint, string?> ObjectName = _ => null;
}
