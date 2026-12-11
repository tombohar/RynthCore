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
    }
}

namespace RynthCore.Engine.Compatibility
{
    internal enum AutoIdMode { All = 0, Limited = 1, Off = 2 }

    internal enum ChatCommandOrigin { Script = 0, Player = 1 }

    internal static class ChatCommandReplies
    {
        public const string ReplyPrefix = "[RynthCore] ";
        public const int FailChatType = 0x1A;
    }

    /// <summary>Chat lines the engine would print go to the plugins' chat here (HostBridge).</summary>
    internal static class AcMainThreadQueue
    {
        public static bool EnqueueWriteToChat(string text, int chatType)
        {
            RynthCore.HostUi.HostBridge.Log(text);
            return true;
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

    internal static class RetailSpellbarHooks { public static bool HideRetailSpellbar { get; set; } }
    internal static class RetailToolbarHooks { public static bool HideRetailToolbar { get; set; } }
    internal static class RetailVitalsHooks { public static bool HideRetailVitals { get; set; } }

    internal static class TimeSyncHooks
    {
        public static double GetCurrentServerTime() => 0;
    }

    /// <summary>The player's enchantments: not tracked by rynth-host yet (the Classic Buffs tab shows none).</summary>
    internal static class EnchantmentHooks
    {
        internal static int CopyPlayerStatMods(uint[] spellIds, double[] expiryTimes, uint[] modTypes, uint[] modKeys,
            float[] modVals, uint[] categories) => 0;
    }

    internal static class PlayerPhysicsHooks
    {
        public static bool TryGetPlayerPoseSnapshot(out uint objCellId, out float x, out float y, out float z,
            out float qw, out float qz, out bool headingValid, out float heading)
        {
            objCellId = 0; x = y = z = qw = qz = heading = 0; headingValid = false;
            return false;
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
    }

    internal static class PanelSnap
    {
        public static bool Enabled { get; private set; }
        public static int LinkCount => 0;
        public static void SetEnabled(bool on) => Enabled = on;
        public static void UnsnapAll() { }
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
    }
}
