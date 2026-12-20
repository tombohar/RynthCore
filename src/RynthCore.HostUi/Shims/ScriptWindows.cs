// ============================================================================
//  RynthCore.HostUi - Shims/ScriptWindows.cs
//  Script windows (API v71) in rynth-host: the engine's registry, display-list
//  parser, replay and face are linked in as source; this gives them what the
//  engine's plugin manager gives them there.
//
//  The engine knows the calling plugin from its dispatch (PluginManager.CurrentDispatch);
//  here rynth-host's plugin host says which plugin is calling (Submit's pluginName), and
//  each plugin name keeps one owner record, since the registry keys owners by reference.
//  HostUi is static, so with several clients in one process plugins of the same name share
//  their windows (as the rest of HostUi: the client that attached last has it).
// ============================================================================

global using UiInfoNative = RynthCore.PluginSdk.UiInfoNative;

using System;
using System.Collections.Generic;
using RynthCore.Engine.Plugins;
using RynthCore.Engine.ImGuiBackend;
using RynthCore.Engine.UI.ScriptWindows;

namespace RynthCore.HostUi
{
    internal static unsafe class HostScripts
    {
        private static readonly Dictionary<string, LoadedPlugin> Owners = new(StringComparer.OrdinalIgnoreCase);

        private static LoadedPlugin? Owner(string? pluginName)
        {
            if (string.IsNullOrEmpty(pluginName)) return null;
            if (!Owners.TryGetValue(pluginName, out LoadedPlugin? owner))
                Owners[pluginName] = owner = new LoadedPlugin { DisplayName = pluginName };
            return owner;
        }

        /// <summary>UiSubmit for <paramref name="pluginName"/>: -2 when no plugin is calling (as the engine).</summary>
        public static int Submit(string? pluginName, byte* data, int length)
        {
            LoadedPlugin? owner = Owner(pluginName);
            if (owner == null) return -2;
            try { return ScriptWindowRegistry.Submit(owner, data, length); }
            catch (Exception ex)
            {
                HostBridge.Log($"ScriptWindows: {pluginName} UiSubmit threw {ex.GetType().Name}: {ex.Message}");
                return -1;
            }
        }

        /// <summary>UiPollEvents for <paramref name="pluginName"/>.</summary>
        public static int PollEvents(string? pluginName, byte* buffer, int capacity, int* remaining)
        {
            if (remaining != null) *remaining = 0;
            LoadedPlugin? owner = Owner(pluginName);
            if (owner == null) return -2;
            try { return ScriptWindowRegistry.PollEvents(owner, buffer, capacity, remaining); }
            catch (Exception ex)
            {
                HostBridge.Log($"ScriptWindows: {pluginName} UiPollEvents threw {ex.GetType().Name}: {ex.Message}");
                return 0;
            }
        }

        public static int GetInfo(UiInfoNative* info)
        {
            try { return ScriptWindowRegistry.GetInfo(info); }
            catch { return 0; }
        }

        /// <summary>The script windows a player can open from a bar (ShowInBar, BarButton): key, title, open now.</summary>
        public static List<(string Key, string Title, bool Open)> BarWindows()
        {
            // The engine's Scripts menu (BarItems) and the bar's own buttons (BarButtons): here both are buttons.
            var list = new List<(string, string, bool)>();
            var seen = new HashSet<string>();
            foreach (ScriptBarItem[] items in new[] { ScriptWindowRegistry.BarButtons, ScriptWindowRegistry.BarItems })
                foreach (ScriptBarItem item in items)
                    if (seen.Add(item.Window.PanelKey))
                        list.Add((item.Window.PanelKey, item.Window.Title, ImGuiPanelHost.IsOpen(item.Window.PanelKey)));
            return list;
        }

        /// <summary>Opens or closes a script window as the engine's bar does (its plugin hears why).</summary>
        public static void Toggle(string panelKey)
        {
            foreach (ScriptBarItem[] items in new[] { ScriptWindowRegistry.BarButtons, ScriptWindowRegistry.BarItems })
                foreach (ScriptBarItem item in items)
                    if (item.Window.PanelKey == panelKey)
                    {
                        ScriptWindowRegistry.PlayerSetVisible(item.Window, !ImGuiPanelHost.IsOpen(panelKey));
                        return;
                    }
        }

        /// <summary>A plugin stopped (unloaded or failed): its windows go.</summary>
        public static void Drop(string pluginName)
        {
            if (Owners.Remove(pluginName, out LoadedPlugin? owner)) ScriptWindowRegistry.DropOwner(owner);
        }
    }
}

namespace RynthCore.Engine.ImGuiBackend
{
    /// <summary>Script windows' Image ops: icons from the client's portal dat (HostIcons); a placeholder while one is made.</summary>
    internal static class ScriptIcons
    {
        public static bool TryGet(global::RynthCore.Engine.UI.ScriptWindows.ScriptIconKind kind, uint id, out System.IntPtr texture)
            => global::RynthCore.HostUi.HostIcons.TryGet((int)kind, id, out texture);

        public static bool TryGetItem(uint icon, uint underlay, uint overlay, uint effects, uint itemType, out System.IntPtr texture)
            => global::RynthCore.HostUi.HostIcons.TryGetItem(icon, underlay, overlay, effects, itemType, out texture);
    }

    /// <summary>Script windows' labels in the world: none in RynthHost (the client draws the world; a link client
    /// gets shapes through draw3d, not these labels).</summary>
    internal static class ScriptWorldLabels
    {
        public static void Publish(global::RynthCore.Engine.UI.ScriptWindows.DisplayList[] lists) { }
    }
}
