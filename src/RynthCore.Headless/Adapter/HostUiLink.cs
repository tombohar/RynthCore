// ============================================================================
//  RynthCore.Headless - Adapter/HostUiLink.cs
//  Points RynthCore.HostUi (the engine's dashboard code, fonts and theme) at this
//  host's plugins: their exports (the Settings drawers read RynthAi's settings
//  through them, as in the engine), their embeds, chat commands and the log.
//  HostUi is static, so the client that attached last is the one it serves.
// ============================================================================

using System.Numerics;
using RynthCore.Headless.Host;
using Bridge = RynthCore.HostUi.HostBridge;
using HostPlugin = RynthCore.HostUi.HostPlugin;

namespace RynthCore.Headless.Adapter;

internal static class HostUiLink
{
    public static void Attach(PluginHost plugins)
    {
        Bridge.Plugins = () => plugins.Plugins
            .Select(p => new HostPlugin(p.Name, string.Empty, p.Initialized && !p.Failed))
            .ToList();
        Bridge.ResolveExport = plugins.FindExport;
        Bridge.RenderEmbed = (string name, string surface, Vector2 size, out Vector2 want) =>
        {
            want = Vector2.Zero;
            PluginHost.Plugin? p = plugins.LivePlugins().FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            if (p == null) return -1;
            int r = plugins.RenderEmbed(p, surface, size.X, size.Y, out float w, out float h);
            want = new Vector2(w, h);
            return r;
        };
        Bridge.Log = line => plugins.Context.Log("[ui] " + line);
        Bridge.RunCommand = text => plugins.ChatBarEnter(text);
        Bridge.SelectedObject = () => plugins.Context.SelectedId;
        Bridge.ObjectName = id => plugins.Context.World.Get(id)?.Name;
    }
}
