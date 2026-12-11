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

    internal static class WorldMapFace { public const string Title = "World Map"; }

    internal static class SkillsFace
    {
        public const string Title = "Skills";
        public static void ShowProgression() => UI.PanelRouter.Toggle(Title);
        public static void RequestTab(int tab) { }
    }

    internal static class DamageFace { public const string Title = "Damage"; }

    internal static class DamageDetailFace
    {
        public const string Title = "Monster Detail";
        public static void Show(uint wcid, string name) => ImGuiPanelHost.Open(Title);
    }

    internal static class InventoryFace
    {
        public const string Title = "Inventory";
        internal const string UseAcBagsTip =
            "Close this window and open the game's own inventory (its backpack, as AC's backpack button or key does).\n" +
            "RynthCore never hides AC's bags: this window is an extra one. Open it again from the RynthCore bar or /rc inv.";
        internal static (bool Ok, string Message) UseAcBags() => (false, "The inventory window is RynthCore's (in the game client).");
    }

    internal static class ItemCountFace { public const string Title = "Item Count"; }

    internal static class ItemToolFace { public const string Title = "Item Tool"; }

    internal static class SpellBarFace { public const string Title = "Spell Bar"; }

    internal static class LootWindowFace
    {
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

    internal static class OracleSkillsEmbed
    {
        public const string OraclePanelKeyFragment = "RynthOracle/Oracle";
        public static int ActiveTab => 0;
        public static bool TabsAvailable(bool oracleWindowRegistered) => false;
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
