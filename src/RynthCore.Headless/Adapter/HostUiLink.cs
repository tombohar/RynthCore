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
        Bridge.NotifyPluginsUnloaded();   // exports bound for an earlier client's plugins are re-bound to these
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
        Bridge.InWorld = () => plugins.Context.Session.State == RynthCore.Headless.Session.SessionState.InWorld;
        Bridge.ObjectIcon = id =>
        {
            if (plugins.Context.World.Get(id) is not { } o) return null;
            var d = o.Desc;
            return (d.Icon, d.IconUnderlay ?? 0, d.IconOverlay ?? 0, d.UiEffects ?? 0, d.ItemType);
        };
        Bridge.SpellIcon = id => plugins.Context.Spells?.Get(id)?.Icon ?? 0;
        Bridge.PortalDat = () => plugins.Context.DatFolder is { } f ? System.IO.Path.Combine(f, "client_portal.dat") : null;
        // The Skills panel: the same numbers, tables and sends the plugin API's training slots use (HostContext.Training.cs).
        Bridge.ServerTime = () => plugins.Context.ServerTimeNow;
        Bridge.ReadPlayerProgress = dst => plugins.Context.ReadProgress(dst);
        Bridge.ReadStatBuffs = (spells, expiries, types, keys, values, categories) =>
            plugins.Context.ReadStatBuffs(spells, expiries, types, keys, values, categories);
        Bridge.SkillTables = () => plugins.Context.TrainingTables;
        Bridge.TrainingAvailable = () => HostContext.TrainingBound;
        Bridge.SendTraining = (kind, stype, amount) => plugins.Context.SendTraining(kind, stype, amount);
        // The Inventory panel: the items and the item actions (HostContext.Inventory.cs), and the server's
        // order of each pack (the engine's InventoryOrder, read from this client's messages only).
        HostContext context = plugins.Context;
        Bridge.Inventory = context.InventorySource();
        Bridge.World = context.WorldSource();   // Sense and the panels that show where things are (HostContext.Surroundings.cs)
        Bridge.WriteToChat = (text, type) => context.ActWriteToChat(text, type);
        Bridge.Character = () => context.Session.State == RynthCore.Headless.Session.SessionState.InWorld
            && context.World.PlayerObject is { Name.Length: > 0 } me
            ? (context.Session.WorldName, me.Name)
            : (string.Empty, string.Empty);
        // The spell bar: the server's favourites, the cast gate, and AC's bar's cast rule (HostContext.Inventory.cs).
        Bridge.SpellBars = context.SpellBarTabs;
        Bridge.CastBusy = () => context.CastBusyState;
        Bridge.Cast = context.CastFromBar;
        RynthCore.Engine.Net.InventoryOrder.Reset();
        context.Session.RawMessage += (_, m) =>
        {
            if (ReferenceEquals(_current, context)) RynthCore.Engine.Net.InventoryOrder.Observe(m.Span);
        };
        _current = context;
    }

    /// <summary>The client HostUi serves (the one attached last); only its messages feed InventoryOrder.</summary>
    private static HostContext? _current;
}
