// ============================================================================
//  RynthCore.HostUi - Shims/OtherFaces.cs
//  The engine panels the dashboard opens or names (its launchers, menus and
//  drawers) that rynth-host doesn't draw yet. Each is a placeholder window with
//  the engine's title, so the buttons toggle and light up as they do in the game;
//  the members the dashboard calls on them keep the engine's signatures.
// ============================================================================

using System;
using System.Numerics;
using ImGuiNET;
using RynthCore.Engine.UI.Data;

namespace RynthCore.Engine.ImGuiBackend.Panels
{
    /// <summary>A window for a panel that isn't in rynth-host yet.</summary>
    internal sealed class PlaceholderFace : IImGuiPanel
    {
        private readonly string _title;

        private PlaceholderFace(string title) => _title = title;

        public static void Register(string title) =>
            ImGuiPanelHost.Register(title, new PanelSpec(new Vector2(320, 140), new Vector2(220, 90)), () => new PlaceholderFace(title));

        public void Draw()
        {
            ImGui.PushFont(ImGuiFonts.Get(UiFont.Ui11));
            ImGui.PushTextWrapPos(0f);
            ImGui.TextColored(ImGui.ColorConvertU32ToFloat4(RynthTheme.TextMuted),
                $"{_title} isn't in RynthHost yet. It opens here once it is ported from the RynthCore engine.");
            ImGui.PopTextWrapPos();
            ImGui.PopFont();
        }
    }

    /// <summary>
    /// The World Map on rynth-host: RynthRadar is the map there (it wheels out to the world), so opening it (RynthNav's
    /// Map button, the dashboard's) shows or hides the radar instead, by "/radar" (RynthRadar's toggle, as typed), and
    /// closes again at once.
    /// </summary>
    internal sealed class RadarMapFace : IImGuiPanel
    {
        private readonly string _title;

        private RadarMapFace(string title) => _title = title;

        public static void Register(string title) =>
            ImGuiPanelHost.Register(title, new PanelSpec(new Vector2(1, 1), new Vector2(1, 1), PanelChrome.None, Background: 0),
                () => new RadarMapFace(title));

        public void OnShown() => RynthCore.HostUi.HostBridge.RunCommand("/radar");

        public void Draw() => ImGuiPanelHost.Close(_title);
    }

    internal static class WorldMapFace { public const string Title = "World Map"; }
    internal static class MiniMapFace { public const string Title = "Mini Map"; }





    internal static class LootWindowFace
    {
        public const string Title = "Loot Window";
        internal const string HideTip = "Hide AC's loot window while the Rynth loot window shows (RynthCore, in the game client).";
        internal const string EnableTip = "The Rynth loot window (RynthCore, in the game client).";
    }

    internal static class ServerPickSettingsUi
    {
        public static void Draw(float width, string? tooltip) =>
            ImGui.TextColored(ImGui.ColorConvertU32ToFloat4(RynthTheme.TextMuted), "The game server is picked in RynthCore (in the game client).");
    }

    internal static class MiniRemoteFace
    {
        public const string Title = "Mini Remote";
        public static bool ShowsSection(string sectionId) => false;
    }

    internal static class DungeonMapFace
    {
        public const string Title = "Dungeon Map";
        public static void Register() => PlaceholderFace.Register(Title);
    }

    internal static class LootEditorFace
    {
        public const string Title = "Loot Editor";
        internal const string LootWhyLabel = "Why this loot rule?";
        internal const string LootWhyTip = "Shows in chat which rule of the loot profile matched the item you have selected, and why.";

        public static void Register() => PlaceholderFace.Register(Title);

        public static void ToggleFor(string? path) => UI.PanelRouter.Toggle(Title);

        public static void LaunchExternal(string? path) => UI.PanelRouter.Toggle(Title);

        internal static void AskLootWhy() => RynthAiCommands.ApplyRemoteCommand("lootwhy", "show");
    }

    /// <summary>The Hotkeys settings row: hotkeys are the engine's (per PC, hotkeys.txt), not rynth-host's.</summary>
    internal static class ReportFace { public const string Title = Report.ProblemReport.PanelTitle; }

    internal sealed class HotkeysSettingsUi
    {
        public const string TabName = "Hotkeys";

        public void Leave() { }

        public bool Draw(float w)
        {
            ImGui.TextColored(ImGui.ColorConvertU32ToFloat4(RynthTheme.TextMuted), "Hotkeys are set in RynthCore (in the game client).");
            return false;
        }
    }
}

namespace RynthCore.Engine.Report
{
    /// <summary>The engine's problem report: only its panel's name and opening it (a placeholder here).</summary>
    internal static class ProblemReport
    {
        public const string PanelTitle = "Report a problem";
        public static void OpenPanel() => UI.PanelRouter.Toggle(PanelTitle);
    }
}
