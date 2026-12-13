// ============================================================================
//  RynthCore.HostUi - Shims/SpellBar.cs
//  What the engine's Spell Bar face (linked unchanged) reads and does:
//
//    favourites  the eight tabs of the player's spell favourites. The engine reads
//                AC's own lists live; here they are the server's, as its
//                PlayerDescription sent them at login (a change the player makes
//                in AC's bar later isn't seen until the next login)
//    cast        a click casts as AC's bar does: a spell cast on yourself on you,
//                any other on the selected target (HostBridge.Cast)
//    AC's bar    which tab AC's own bar has open, and hiding it: AC's UI, not here
//                (no tab is marked; the pencil's "Edit in AC's bar" only flips)
//    tab         the tab shown is kept for the run (PanelStateStore's value)
// ============================================================================

using System.Collections.Generic;
using RynthCore.HostUi;

namespace RynthCore.Engine.Compatibility
{
    internal static class AcSpellFavorites
    {
        public static uint[][]? Tabs => HostBridge.InWorld() ? HostBridge.SpellBars() : null;
        public static void Want() { }
    }

    internal static class RetailSpellbarHooks
    {
        public static bool HideRetailSpellbar { get; set; }
        public static bool EditingInAcBar { get; set; }
        /// <summary>The tab AC's own bar has open: not known here (-1 marks none).</summary>
        public static int AcOpenTab => -1;
        public static bool AcTabRequestPending => false;
        public static void WantAcTab() { }
        public static void RequestAcTab(int tab) { }
    }

    internal static class CastGate
    {
        /// <summary>1 while a cast is in flight (the plugin API's GetCastBusyState).</summary>
        public static int GetCastBusyState() => HostBridge.CastBusy();
    }

    internal static partial class AcMainThreadQueue
    {
        /// <summary>The spell bar's cast (target 0: AC's own rule, the selected target unless the spell is cast on yourself).</summary>
        public static bool EnqueueCast(uint targetId, uint spellId) => HostBridge.Cast(targetId, spellId);
    }
}

namespace RynthCore.Engine.UI
{
    /// <summary>The panels' small saved values (the spell bar's tab): kept for the run here.</summary>
    internal static class PanelStateStore
    {
        private static readonly Dictionary<string, string> Values = new(System.StringComparer.Ordinal);

        public static int Generation => 0;

        public static bool TryGetValue(string key, out string value)
        {
            lock (Values) return Values.TryGetValue(key, out value!);
        }

        public static void SetValue(string key, string value)
        {
            lock (Values) Values[key] = value;
        }
    }
}
