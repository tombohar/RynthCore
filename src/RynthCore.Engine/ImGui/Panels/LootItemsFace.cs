// ============================================================================
//  RynthCore.Engine - ImGui/Panels/LootItemsFace.cs
//  Loot & Items: one window for what happens to items, with a list down the
//  side (report R-20261201-172835-d875, the first of the "places"). Each entry
//  is today's own screen drawn inside this window; their own windows, buttons
//  and commands are unchanged.
//
//    Loot rules         the Loot Editor (engine panel, embedded)
//    Looting settings   the Settings rows: the whole Looting tab
//    Why this item      RynthAi's "section:lootwhy"
//    Inventory          the Inventory panel (engine panel, embedded)
//    Item settings      the Settings rows: Inventory, less salvage
//    Sorting            RynthSort's "section:rynthsort"
//    All characters     RynthInventory's script window, replayed here. It is
//                       told each frame it shows here ("embedded:main"), so it
//                       keeps its list current without opening its own window.
//    Selling & salvage  the Settings rows: AutoVendor and Salvage
//
//  The settings entries show rows Settings has too (one value, two places to
//  change it).
//
//  Opened by a right-click on the RynthAi window's Looting key (on the loot
//  rules) and by /rc lootitems. No bar button.
//  The entry picked is saved for the whole PC (panel_columns.txt).
//  AC's render thread.
// ============================================================================

using System;
using System.Numerics;
using System.Threading;
using ImGuiNET;
using RynthCore.Engine.Plugins;
using RynthCore.Engine.UI;
using RynthCore.Engine.UI.Data;
using RynthCore.Engine.UI.ScriptWindows;
using static RynthCore.Engine.ImGuiBackend.Panels.FaceKit;

namespace RynthCore.Engine.ImGuiBackend.Panels;

internal sealed class LootItemsFace : IImGuiPanel
{
    public const string Title = "Loot & Items";
    private const string EmbedHost = "LootItems", SectionKey = "LootItems.section";
    private const float RowH = 24f, RailPad = 16f;
    private const string AllCharactersWindow = "RynthInventory/Main";

    private static ReadOnlySpan<byte> WhySurface => "section:lootwhy\0"u8;
    private static ReadOnlySpan<byte> SortSurface => "section:rynthsort\0"u8;
    private static ReadOnlySpan<byte> InventoryShownHere => "embedded:main\0"u8;

    private static int _section = -1;
    private static int _requested = -1;   // from /rc lootitems <entry>, taken on the next draw

    private readonly SettingsRows _rows = new();
    private bool _settingsSubscribed, _profilesSubscribed;
    private float _railW;

    public static void Register() => ImGuiPanelHost.Register(Title,
        new PanelSpec(new Vector2(780, 600), new Vector2(520, 360), EdgeToEdge: true, GripInBody: true),
        () => new LootItemsFace());

    /// <summary>Shows <paramref name="entry"/> on the next draw.</summary>
    public static void RequestSection(LootItemsEntry entry) => Volatile.Write(ref _requested, (int)entry);

    public void OnShown() { }

    public void OnHidden()
    {
        SubscribeSettings(false);
        SubscribeProfiles(false);
    }

    public void Draw()
    {
        float w = Begin(out Vector2 origin, out Vector2 size);
        if (_section < 0) _section = LootItemsEntries.Clamp((int)PanelColumnStore.Get(SectionKey, 0f));
        int requested = Interlocked.Exchange(ref _requested, -1);
        if (requested >= 0) Select(requested);

        Vector2 top = ImGuiNET.ImGui.GetCursorScreenPos();
        float bodyH = Math.Max(60f, Remaining(origin, size) - GripOverlap());
        float railW = DrawRail(top);

        float x = top.X + railW + 10f;
        ImGuiNET.ImGui.GetWindowDrawList().AddLine(new Vector2(x - 5f, top.Y), new Vector2(x - 5f, top.Y + bodyH), BtnBord);
        var box = new Vector2(Math.Max(60f, top.X + w - x), bodyH);
        ImGuiNET.ImGui.SetCursorScreenPos(new Vector2(x, top.Y));
        var entry = (LootItemsEntry)_section;
        SubscribeSettings(LootItemsEntries.Rows(entry).Length > 0);
        // Looting's Loot Profile row lists RynthAi's loot profiles from the dashboard snapshot.
        SubscribeProfiles(entry == LootItemsEntry.Looting);
        switch (entry)
        {
            case LootItemsEntry.Rules:
                ImGuiPanelHost.DrawEmbedded(EmbedHost, LootEditorFace.Title, box);
                break;
            case LootItemsEntry.Why:
                DrawSurface("RynthAi", WhySurface, "##li_why", box);
                break;
            case LootItemsEntry.Inventory:
                ImGuiPanelHost.DrawEmbedded(EmbedHost, InventoryFace.Title, box);
                break;
            case LootItemsEntry.Sorting:
                DrawSurface("RynthSort", SortSurface, "##li_sort", box);
                break;
            case LootItemsEntry.AllCharacters:
                DrawAllCharacters(box);
                break;
            default:
                DrawSettings(entry, box);
                break;
        }
        End(origin, size);
    }

    private void Select(int section)
    {
        _section = LootItemsEntries.Clamp(section);
        if ((int)PanelColumnStore.Get(SectionKey, 0f) != _section) PanelColumnStore.Set(SectionKey, _section);
    }

    /// <summary>The list down the left; returns its width.</summary>
    private float DrawRail(Vector2 p)
    {
        if (_railW <= 0f)
        {
            float widest = 0f;
            foreach (LootItemsEntryInfo e in LootItemsEntries.All) widest = MathF.Max(widest, ImGuiNET.ImGui.CalcTextSize(e.Label).X);
            _railW = widest + RailPad;
        }
        for (int i = 0; i < LootItemsEntries.All.Length; i++)
        {
            LootItemsEntryInfo e = LootItemsEntries.All[i];
            bool selected = i == _section;
            if (Button("##li_rail" + i, e.Label, p, new Vector2(_railW, RowH), Text, selected ? Selected : BtnFill,
                    leftAlign: true, border: selected ? Teal : 0))
                Select(i);
            SafeImGui.SetItemTooltip(e.Tooltip);
            p.Y += RowH + 4f;
        }
        return _railW;
    }

    /// <summary>A plugin's surface in a child of <paramref name="box"/>, or why there is nothing to show.</summary>
    private static void DrawSurface(string plugin, ReadOnlySpan<byte> surface, string id, Vector2 box)
    {
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        bool open = ImGuiNET.ImGui.BeginChild(id, box, ImGuiChildFlags.None, ImGuiWindowFlags.NoBackground);
        ImGuiNET.ImGui.PopStyleVar();
        try
        {
            if (!open) return;
            // Plugin widgets use the default UI font, as in their own windows.
            ImGuiNET.ImGui.PushFont(ImGuiFonts.Get(UiFont.Ui11));
            int result;
            try { result = PluginManager.RenderEmbed(plugin, surface, box, out _); }
            finally { ImGuiNET.ImGui.PopFont(); }
            if (result != PluginManager.EmbedDrawn)
                Wrapped(result == PluginManager.EmbedFailed
                    ? $"{plugin} couldn't draw this (see the log). It comes back when the plugin reloads."
                    : $"This comes with {plugin}: it isn't loaded, is older than this window, or you aren't logged in yet.",
                    Mute, box.X - 8f);
        }
        finally { ImGuiNET.ImGui.EndChild(); }
    }

    private static void DrawAllCharacters(Vector2 box)
    {
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(6, 4));
        bool open = ImGuiNET.ImGui.BeginChild("##li_ginv", box, ImGuiChildFlags.AlwaysUseWindowPadding, ImGuiWindowFlags.NoBackground);
        ImGuiNET.ImGui.PopStyleVar();
        try
        {
            if (!open) return;
            ScriptWindow? window = ScriptWindowRegistry.Find(AllCharactersWindow);
            if (window == null)
            {
                Wrapped("All characters comes with RynthInventory (Global Inventory): it isn't loaded.", Mute, box.X - 8f);
                return;
            }
            PluginManager.RenderEmbed("RynthInventory", InventoryShownHere, box, out _);
            ImGuiNET.ImGui.PushFont(ImGuiFonts.Get(UiFont.Ui11));
            try
            {
                ScriptWindowMetrics.Refresh();
                ScriptWindowReplay.Draw(window);
            }
            finally { ImGuiNET.ImGui.PopFont(); }
        }
        finally { ImGuiNET.ImGui.EndChild(); }
    }

    private void DrawSettings(LootItemsEntry entry, Vector2 box)
    {
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(6, 4));
        // One child per entry, so each keeps its own scroll position.
        ImGuiNET.ImGui.PushID((int)entry);
        bool open = ImGuiNET.ImGui.BeginChild("##li_settings", box, ImGuiChildFlags.AlwaysUseWindowPadding, ImGuiWindowFlags.NoBackground);
        ImGuiNET.ImGui.PopStyleVar();
        try
        {
            if (!open) return;
            if (UiSources.Settings.Current == null)
            {
                Wrapped("Waiting for RynthAi (log in, and RynthAi must be loaded).", Mute, box.X - 8f);
                return;
            }
            _rows.Sync();
            float rw = ImGuiNET.ImGui.GetContentRegionAvail().X - 2f;
            ImGuiNET.ImGui.PushFont(ImGuiFonts.Get(UiFont.Ui11));
            ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(4, 0));
            try
            {
                SettingRow[] rows = LootItemsEntries.Rows(entry);
                for (int i = 0; i < rows.Length; i++)
                {
                    if (!rows[i].IsVisible(_rows.Data)) continue;
                    ImGuiNET.ImGui.PushID(i);
                    _rows.DrawRow(rows[i], rw);
                    ImGuiNET.ImGui.PopID();
                }
            }
            finally
            {
                ImGuiNET.ImGui.PopStyleVar();
                ImGuiNET.ImGui.PopFont();
            }
        }
        finally
        {
            ImGuiNET.ImGui.EndChild();
            ImGuiNET.ImGui.PopID();
        }
    }

    /// <summary>Wrapped words in <paramref name="color"/> (a note where there is nothing to show).</summary>
    private static void Wrapped(string text, uint color, float width)
    {
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, color);
        ImGuiNET.ImGui.PushTextWrapPos(ImGuiNET.ImGui.GetCursorPosX() + width);
        SafeImGui.TextWrapped(text);
        ImGuiNET.ImGui.PopTextWrapPos();
        ImGuiNET.ImGui.PopStyleColor();
    }

    private void SubscribeSettings(bool wanted)
    {
        if (wanted == _settingsSubscribed) return;
        _settingsSubscribed = wanted;
        if (wanted) { UiSources.Settings.Subscribe(); UiSources.Settings.RequestRefresh(); }
        else UiSources.Settings.Unsubscribe();
    }

    private void SubscribeProfiles(bool wanted)
    {
        if (wanted == _profilesSubscribed) return;
        _profilesSubscribed = wanted;
        if (wanted) { UiSources.RynthAi.Subscribe(); UiSources.RynthAi.RequestRefresh(); }
        else UiSources.RynthAi.Unsubscribe();
    }
}
