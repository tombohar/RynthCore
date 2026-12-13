// ============================================================================
//  RynthCore.HostUi - Shims/Plugins.cs
//  The engine's plugin manager, as far as the dashboard's files use it: the list
//  of loaded plugins, their exports (PluginExportBinder) and embedded surfaces
//  (the Mini Remote drawer). Backed by HostBridge, so by rynth-host's PluginHost.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Numerics;
using RynthCore.HostUi;

namespace RynthCore.Engine.Plugins;

internal sealed class LoadedPlugin
{
    public required string DisplayName { get; init; }
    public string VersionString { get; init; } = string.Empty;
    /// <summary>Not a module here: an index into the host's plugins, plus one (zero is none).</summary>
    public IntPtr ModuleHandle { get; init; }
    public bool Initialized { get; init; } = true;
    public bool Failed { get; init; }
}

internal static class PluginManager
{
    internal const int EmbedDrawn = 1, EmbedNotReady = 0, EmbedNoPlugin = -1, EmbedFailed = -2;

    private static LoadedPlugin[] _plugins = Array.Empty<LoadedPlugin>();
    private static IReadOnlyList<HostPlugin>? _from;

    /// <summary>The host's plugins, rebuilt when its list changes.</summary>
    public static IReadOnlyList<LoadedPlugin> Plugins
    {
        get
        {
            IReadOnlyList<HostPlugin> now = HostBridge.Plugins();
            if (ReferenceEquals(now, _from) && _plugins.Length == now.Count) return _plugins;
            var list = new LoadedPlugin[now.Count];
            for (int i = 0; i < list.Length; i++)
                list[i] = new LoadedPlugin
                {
                    DisplayName = now[i].Name,
                    VersionString = now[i].Version,
                    ModuleHandle = (IntPtr)(i + 1),
                    Failed = !now[i].Running,
                };
            _from = now;
            _plugins = list;
            return list;
        }
    }

    /// <summary>Raised when the host unloads its plugins (sources reset their snapshots).</summary>
    public static event Action? PluginsUnloaded;

    internal static void RaiseUnloaded() => PluginsUnloaded?.Invoke();

    /// <summary>A remote command to a plugin (its RynthPluginApplyRemoteCommand), as the host's SendPluginCommand slot sends it.</summary>
    internal static unsafe bool SendPluginCommand(string pluginName, string action, string value)
    {
        IntPtr fn = HostBridge.ResolveExport(pluginName, "RynthPluginApplyRemoteCommand");
        if (fn == IntPtr.Zero) return false;
        IntPtr a = System.Runtime.InteropServices.Marshal.StringToHGlobalAnsi(action);
        IntPtr v = System.Runtime.InteropServices.Marshal.StringToHGlobalAnsi(value);
        try { ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void>)fn)(a, v); }
        finally
        {
            System.Runtime.InteropServices.Marshal.FreeHGlobal(a);
            System.Runtime.InteropServices.Marshal.FreeHGlobal(v);
        }
        return true;
    }

    internal static int RenderEmbed(string pluginName, ReadOnlySpan<byte> surfaceUtf8, Vector2 size, out Vector2 want)
    {
        int end = surfaceUtf8.IndexOf((byte)0);
        string surface = System.Text.Encoding.UTF8.GetString(end < 0 ? surfaceUtf8 : surfaceUtf8[..end]);
        try { return HostBridge.RenderEmbed(pluginName, surface, size, out want); }
        catch (Exception ex)
        {
            want = Vector2.Zero;
            HostBridge.Log($"PluginManager: {pluginName} RenderEmbed threw {ex.GetType().Name}: {ex.Message}");
            return EmbedFailed;
        }
    }
}

/// <summary>Managed plugins' exports by "module" (here, PluginManager's index handle).</summary>
internal static class ManagedPlugins
{
    public static IntPtr GetProcAddress(IntPtr module, string export)
    {
        IReadOnlyList<LoadedPlugin> plugins = PluginManager.Plugins;
        int i = (int)module - 1;
        if (i < 0 || i >= plugins.Count) return IntPtr.Zero;
        return HostBridge.ResolveExport(plugins[i].DisplayName, export);
    }
}

/// <summary>v89 GetUiColor tokens (the engine's PluginContract.cs). Append only.</summary>
internal enum UiColorToken
{
    Text = 0, TextMuted = 1, Accent = 2, Highlight = 3, Button = 4, Border = 5, Field = 6, Selected = 7,
    RowAlt = 8, Background = 9, PanelGlass = 10, AccentFill = 11, BoxBg = 12, FrameBg = 13, FrameHover = 14,
    FrameActive = 15, Green = 16, Red = 17, TitleBar = 18, WindowBorder = 19,
    Muted = 20, KeyFace = 21, Hairline = 22, Inset = 23, Faint = 24,
}

/// <summary>v89 GetUiFont fonts (the engine's PluginContract.cs). Append only.</summary>
internal enum UiFontToken
{
    Ui9 = 0, Ui10 = 1, Ui11 = 2, Ui14 = 3, Ui18 = 4, UiBold11 = 5, UiBold14 = 6,
    Mono9 = 7, Mono10 = 8, Mono12 = 9, Chat10 = 10, Chat12 = 11, Chat14 = 12,
    Dash9 = 13, Dash10 = 14, Dash11 = 15, Dash14 = 16,
    Narrow9 = 17, Narrow10 = 18, Narrow11 = 19, NarrowBold11 = 20, NarrowBold13 = 21,
}
