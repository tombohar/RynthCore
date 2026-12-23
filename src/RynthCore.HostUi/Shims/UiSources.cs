// ============================================================================
//  RynthCore.HostUi - Shims/UiSources.cs
//  The engine's UiSources (UI/Data/UiSources.cs), with only the sources the
//  dashboard and its drawers read. The sources themselves are the engine's
//  (linked); they poll the plugins' exports through PluginExportBinder, on the
//  hub step rynth-host runs after each plugin tick (HostDashboard.Tick).
// ============================================================================

namespace RynthCore.Engine.UI.Data;

internal static class UiSources
{
    public static readonly RynthAiSource RynthAi = new();
    public static readonly PatrolSource Patrol = new();
    public static readonly SettingsSource Settings = new();
    public static readonly MetaSource Meta = new();
    public static readonly NavSource Nav = new();
    public static readonly ItemsSource Items = new();
    public static readonly RynthNavSource RynthNav = new();
    // The RynthNav panel and its arrow (RynthNavFace, RynthNavArrowFace): the Atlas, the mob locations, the arrow watch.
    public static readonly RynthNavAtlasSource RynthNavAtlas = new();
    public static readonly MobLocationSource MobLocations = new();
    public static readonly RynthNavArrowWatch RynthNavArrowWatch = new();
    public static readonly RynthSortWatch RynthSortWatch = new();
    public static readonly DamageSource Damage = new();
    public static readonly MonsterRulesSource MonsterRules = new();
    public static readonly MonsterDetailSource MonsterDetail = new();
    public static readonly LootEditSource LootEdit = new();
    public static readonly ProgressionSource Progression = new();
    public static readonly ItemToolSource ItemTool = new();
    public static readonly LuaSource Lua = new();
    public static readonly TrackerSource Tracker = new();
    public static readonly SenseSource Sense = new();

    static UiSources()
    {
        // The engine's order, less the sources not here.
        UiDataHub.Register(Settings);
        UiDataHub.Register(Meta);
        UiDataHub.Register(LootEdit);
        UiDataHub.Register(Nav);
        UiDataHub.Register(Items);
        UiDataHub.Register(RynthNav);
        UiDataHub.Register(RynthNavAtlas);
        UiDataHub.Register(MobLocations);
        UiDataHub.Register(RynthNavArrowWatch);
        UiDataHub.Register(RynthSortWatch);
        UiDataHub.Register(Damage);
        UiDataHub.Register(MonsterRules);
        UiDataHub.Register(MonsterDetail);
        UiDataHub.Register(RynthAi);
        UiDataHub.Register(Patrol);
        UiDataHub.Register(Progression);
        UiDataHub.Register(ItemTool);
        UiDataHub.Register(Lua);
        UiDataHub.Register(Tracker);
        UiDataHub.Register(Sense);
    }

    /// <summary>Runs the static constructor, so the sources are registered before the first hub step.</summary>
    internal static void EnsureRegistered() { }
}

/// <summary>The engine's ChatSpan (UI/Data/ChatRouting.cs): a coloured run of chat text. ChatCoords (the RynthNav panel's coordinates) needs only this.</summary>
internal readonly record struct ChatSpan(int Start, int Length, uint Argb);
