// ============================================================================
//  RynthCore.HostUi - Shims/EngineSettings.cs
//  The engine-side settings and services the Settings schema (SettingsSchema.cs,
//  linked) names in its rows: the engine's own settings (engine.json), the
//  nameplates, the bar, the chat windows, AC's window, the retail bars ... None of
//  them exist in rynth-host, so each is an inert stand-in with the engine's type
//  and default: the rows draw, a change is kept for the session and goes nowhere.
//  The RynthAi rows are the plugin's own (SettingsData.cs, linked) and do work.
// ============================================================================

using System;
using System.Collections.Generic;

namespace RynthCore.Engine.Plugins
{
    internal static class EngineSettings
    {
        public static bool EnableImGuiBackend { get; set; } = true;
        public static Compatibility.AutoIdMode AutoIdMode { get; set; } = Compatibility.AutoIdMode.All;
        public static bool BorderlessWindowed { get; set; }
        public static bool FitGameViewToWindow { get; set; } = true;   // Settings > Display (release line, 2026-12-04); only acclient.exe has a 3D view
        public static bool CloseOnServerDisconnect { get; set; } = true;
        public static bool HoldReloadInWorld { get; set; }
        public static int HoldReloadInWorldMaxMinutes { get; set; } = 30;
        public static bool InsertReleasesUi { get; set; }
        public static bool PanelLayoutPerCharacter { get; set; } = true;
        public static bool PopOutReturnsToLastSpot { get; set; } = true;
        public static bool RememberAcWindowPosition { get; set; } = true;
        public static bool RememberWindowLayout { get; set; } = true;
        public static bool UiCostLog { get; set; }
        public static int UiCostThresholdMs { get; set; } = 50;
        // Script windows' animations (op level 5); RynthHost keeps them on, as the engine does by default.
        public static bool ScriptWindowMotion => true;
        // Settings > Interface > Text Size (whole percent, 75-200); rynth-host draws at 100.
        public static int InterfaceTextSize { get; set; } = UI.InterfaceTextSize.DefaultPercent;
    }
}

namespace RynthCore.Engine.Compatibility
{
    /// <summary>Whether the character is in the world (script windows' UiGetInfo flag), as rynth-host's session says.</summary>
    internal static class LoginLifecycleHooks
    {
        public static bool HasObservedLoginComplete => RynthCore.HostUi.HostBridge.InWorld();
    }

    /// <summary>Out of the world is HasObservedLoginComplete false here: the session's state says both.</summary>
    internal static class LogoutLifecycleHooks
    {
        public static bool HasObservedLogout => false;
    }

    internal static class TeleportStateHooks
    {
        public static bool IsPortaling => RynthCore.HostUi.HostBridge.World?.Portaling == true;
    }

    internal enum AutoIdMode { All = 0, Limited = 1, Off = 2 }

    // ChatCommandOrigin and ChatCommandReplies: the engine's own file, linked (Compatibility/ChatCommandReplies.cs).

    /// <summary>
    /// Chat lines the engine would print go to the player's chat (HostBridge.WriteToChat), from the next hub step:
    /// any thread may queue one (Sense's import answers from the file thread).
    /// </summary>
    internal static partial class AcMainThreadQueue
    {
        private static readonly System.Collections.Concurrent.ConcurrentQueue<(string Text, int Type)> ChatLines = new();

        public static bool EnqueueWriteToChat(string text, int chatType)
        {
            ChatLines.Enqueue((text, chatType));
            return true;
        }

        /// <summary>Prints the queued lines. The plugin thread, between frames (HostDashboard.Step).</summary>
        internal static void FlushChat()
        {
            while (ChatLines.TryDequeue(out var line)) RynthCore.HostUi.HostBridge.WriteToChat(line.Text, line.Type);
        }
    }

    internal static class RynthCoreChatCommands
    {
        /// <summary>The engine's /rc commands aren't here; anything else goes to the plugins.</summary>
        public static bool TryHandle(string? line, ChatCommandOrigin origin)
        {
            if (string.IsNullOrWhiteSpace(line)) return false;
            RynthCore.HostUi.HostBridge.RunCommand(line);
            return true;
        }
    }

    internal static class LootWindowSettings
    {
        public static bool Enabled { get; set; }
        public static bool HideRetail { get; set; }
    }

    internal static class RetailToolbarHooks { public static bool HideRetailToolbar { get; set; } }
    internal static class RetailVitalsHooks { public static bool HideRetailVitals { get; set; } }
    internal static class RetailIndicatorsHooks { public static bool HideRetailIndicators { get; set; } }

    // TimeSyncHooks and EnchantmentHooks (the server clock and the player's enchantments): Shims/Skills.cs.

    internal static class PlayerPhysicsHooks
    {
        public static bool TryGetPlayerPoseSnapshot(out uint objCellId, out float x, out float y, out float z,
            out float qw, out float qz, out bool headingValid, out float heading)
        {
            objCellId = 0; x = y = z = qw = qz = heading = 0; headingValid = false;
            if (RynthCore.HostUi.HostBridge.World?.TryGetPlayerPose(out objCellId, out x, out y, out z, out qw, out qz) != true) return false;
            // The engine's heading here is GetPlayerHeading's: 0 = east, counter-clockwise (HeadingMath).
            heading = (90f - HeadingMath.CompassFromYaw(qw, qz) + 360f) % 360f;
            headingValid = true;
            return true;
        }

        /// <summary>Compass heading: 0 = north, clockwise.</summary>
        public static bool TryGetPlayerCompassSnapshot(out float heading)
        {
            heading = 0;
            if (!TryGetPlayerPoseSnapshot(out _, out _, out _, out _, out float qw, out float qz, out _, out _)) return false;
            heading = HeadingMath.CompassFromYaw(qw, qz);
            return true;
        }
    }
}

namespace RynthCore.Engine.UI
{
    internal static class AcWindowChrome
    {
        public static void RequestApply() { }
        public static void SaveLayoutNow() { }
    }

    internal static class PanelLayout
    {
        public static bool CanResetFromSettings => false;
        public static string ResetConfirmText() => "Panel layouts are RynthCore's (in the game client).";
        public static void ResetFromSettings() { }
        public static void MakeDefaultFromSettings() { }
        public static string SettingsLine() => "Panel layouts are kept by RynthCore in the game client.";
    }
}

namespace RynthCore.Engine.UI.Data
{
    internal static class ChatModel
    {
        private static readonly HashSet<string> Minimal = new(StringComparer.OrdinalIgnoreCase);
        public static string[] MinimalWindows => new List<string>(Minimal).ToArray();
        public static bool IsMinimal(string key) => Minimal.Contains(key);
        public static void SetMinimal(string key, bool on) { if (on) Minimal.Add(key); else Minimal.Remove(key); }
        public static void SetMinimalAll(bool on) { if (!on) Minimal.Clear(); }
    }
}

namespace RynthCore.Engine.ImGuiBackend
{
    internal static class ImGuiBar
    {
        private static int _rows = 1, _maxPerRow;
        public static int Rows => _rows;
        public static int MaxPerRow => _maxPerRow;
        public static void SetRowLayout(int rows, int maxPerRow) { _rows = rows; _maxPerRow = maxPerRow; }
        // The toolbar's layout (Settings > Toolbar Layout); the host has no bar, so this only remembers the choice.
        public static bool Vertical { get; private set; }
        public static void SetVertical(bool vertical) => Vertical = vertical;
    }

    /// <summary>Settings > Interface > Windows' snapping switch; the snapping itself is RynthCore.HostUi.HostSnap (one per client).</summary>
    internal static class PanelSnap
    {
        public static bool Enabled { get; private set; } = true;
        public static int LinkCount => RynthCore.HostUi.HostSnap.Current?.LinkCount ?? 0;
        public static void SetEnabled(bool on) => Enabled = on;
        public static void UnsnapAll() => RynthCore.HostUi.HostSnap.Current?.UnsnapAll();
    }

    internal static class UiCostModel
    {
        public const int MinThresholdMs = 5;
        public const int MaxThresholdMs = 2000;
    }
}

namespace RynthCore.Engine.ImGuiBackend.Hud
{
    internal static class MonsterHudSettings
    {
        public static bool Loaded => true;
        public static void EnsureLoadQueued() { }
        public static void Save() { }
        public static bool SelfDebuffLoss = true;
        public static bool SelfPlate = true;
        public static bool SelfMovable => false;
        public static bool SetSelfLocked(bool locked) => false;
    }

    internal static class HudFeed
    {
        public static bool VisionInstalled => false;
    }

    internal static class MonsterHudSettingsUi
    {
        public static void DrawNameplates(float w) => Note();
        public static void DrawCombatText(float w) => Note();

        private static void Note() =>
            ImGuiNET.ImGui.TextColored(ImGuiNET.ImGui.ColorConvertU32ToFloat4(RynthTheme.TextMuted),
                "Nameplates and combat text are RynthCore's (in the game client).");
    }
}

namespace RynthCore.Engine.D3D9
{
    /// <summary>The engine's D3D9 video patch: there is no D3D9 here.</summary>
    internal static class VideoPatch
    {
        public static VideoPatchMode Mode => VideoPatchMode.Off;
        public static int FrameCapFps => VideoPatchPolicy.DefaultFrameCapFps;
        public static string SetMode(VideoPatchMode mode, bool save, string source) => "The video patch is RynthCore's (in the game client).";
        public static string SetFrameCap(int fps) => "The video patch is RynthCore's (in the game client).";
    }

    /// <summary>The dashboard's FPS: the panels' frame rate here (HostDashboard measures it).</summary>
    internal static class EndSceneHook
    {
        internal static volatile float MeasuredFps;
    }
}

namespace RynthCore.Engine
{
    internal static class EntryPoint
    {
        /// <summary>The dashboard's uptime counts from when rynth-host started its panels.</summary>
        internal static DateTime InitStartedUtc { get; set; } = DateTime.UtcNow;

        /// <summary>
        /// The cimgui module ImGui.NET loaded (CodeEditor looks for our RynthTE_* editor exports in it; ImGui.NET's
        /// own cimgui has none, so the Lua and Meta source editors say they are unavailable, as on an old engine).
        /// </summary>
        internal static IntPtr ImGuiNativeHandle =>
            System.Runtime.InteropServices.NativeLibrary.TryLoad("cimgui", typeof(ImGuiNET.ImGui).Assembly, null, out IntPtr h) ? h : IntPtr.Zero;
    }
}
