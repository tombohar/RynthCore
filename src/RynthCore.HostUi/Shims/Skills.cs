// ============================================================================
//  RynthCore.HostUi - Shims/Skills.cs
//  What the engine's Skills panel (ImGui/Panels/SkillsFace*.cs, linked) reads
//  from inside acclient, answered by rynth-host:
//    - the player's numbers: PlayerProgressHooks (linked) reads them through
//      ClientObjectHooks.ReadPlayerProgressLive and EnchantmentHooks.
//      CopyPlayerStatMods, here HostBridge.ReadPlayerProgress / ReadStatBuffs
//      (HostContext.Training.cs builds them from the world model);
//    - the portal SkillTable and XpTable: SkillDat, here the tables rynth-host
//      read from the client's dat (HostBridge.SkillTables);
//    - raising and training: PlayerTraining, here HostBridge.SendTraining, the
//      same send the plugin API's Raise / TrainSkill (v79) use in rynth-host;
//    - the server clock and the world transition (portal space is a moment here);
//    - Aelrynth's skill mastery (MasteryFeed): never Aelrynth here, so the panel
//      draws and sends nothing of it;
//    - RynthILT's Progression commands (IltCommands.Progression).
// ============================================================================

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using RynthCore.Engine.Compatibility;
using RynthCore.Engine.UI.Data;
using RynthCore.HostUi;

namespace RynthCore.Engine.ImGuiBackend.Panels
{
    /// <summary>One skill from the portal SkillTable (the engine's ImGui/Panels/SkillsData.cs).</summary>
    internal sealed class SkillDatEntry
    {
        public uint Id;
        public string Name = "";
        public string Description = "";
        public uint Icon;
        public int TrainedCost;
        public int SpecializedCost;
        public uint Category;       // 1 combat, 2 other, 3 magic
        public uint MinLevel;       // 1 usable untrained, 2 trained or better
        public uint Attr1, Attr2, Divisor;
        public bool UsableUntrained => MinLevel <= 1;
    }

    internal sealed class SkillDatTables
    {
        public readonly Dictionary<uint, SkillDatEntry> Skills = new();
        public uint[] AttributeXp = Array.Empty<uint>();
        public uint[] VitalXp = Array.Empty<uint>();
        public uint[] TrainedXp = Array.Empty<uint>();
        public uint[] SpecializedXp = Array.Empty<uint>();
        public ulong[] LevelXp = Array.Empty<ulong>();
        /// <summary>The same arrays as one object (Compatibility/TrainingCosts).</summary>
        public XpTableData Xp = new();
    }

    /// <summary>
    /// The engine's SkillDat, over the tables rynth-host read from the client's portal dat (the engine reads
    /// the dat next to acclient.exe; rynth-host knows where the client's dats are).
    /// </summary>
    internal static class SkillDat
    {
        public static SkillDatTables? Tables => HostBridge.SkillTables();

        public static string Status => Tables is { } t
            ? $"{t.Skills.Count} skills, {t.AttributeXp.Length - 1} attribute and {t.TrainedXp.Length - 1} skill ranks"
            : "no client_portal.dat to read";

        public static void EnsureLoadQueued() { }

        public static bool IsMax(uint[] table, uint ranks) => TrainingCosts.IsMax(table, ranks);

        public static long CostOf(uint[] table, uint ranks, uint spent, int n) => TrainingCosts.CostOf(table, ranks, spent, n);

        public static int Affordable(uint[] table, uint ranks, uint spent, long available) =>
            TrainingCosts.Affordable(table, ranks, spent, available);
    }
}

namespace RynthCore.Engine.Compatibility
{
    /// <summary>Raising and training, through rynth-host's own send (HostContext.Training.cs).</summary>
    internal static class PlayerTraining
    {
        internal enum TrainKind : uint
        {
            Attribute = 1,
            Vital = 2,
            Skill = 3,
            // Untrained -> trained with skill credits (the amount is credits, not XP).
            TrainWithCredits = 4,
        }

        /// <summary>rynth-host can send the raise game actions (always, while a session is attached).</summary>
        public static bool Available => HostBridge.TrainingAvailable();

        public static bool TrainAvailable => HostBridge.TrainingAvailable();

        /// <summary>Sends at once (rynth-host has no AC main thread to queue for); <paramref name="defer"/> is the engine's.</summary>
        public static bool Raise(TrainKind kind, uint stype, uint xp, bool defer = false)
        {
            bool ok = HostBridge.SendTraining((uint)kind, stype, xp);
            if (ok) PlayerProgressHooks.RefreshSoon();
            return ok;
        }

        public static bool TrainSkill(uint stype, uint credits, bool defer = false) =>
            Raise(TrainKind.TrainWithCredits, stype, credits, defer);
    }

    internal static class TimeSyncHooks
    {
        public static double GetCurrentServerTime() => HostBridge.ServerTime();
    }

    /// <summary>Dead / in portal space: rynth-host sends a raise straight away, so nothing is ever held.</summary>
    internal static class PlayerLifecycleLog
    {
        public static bool InWorldTransition => false;
    }

    internal static class ServerInfo
    {
        /// <summary>Aelrynth's skill mastery stays in the game client (RynthAelrynth's, later): never here.</summary>
        public static bool IsAelrynth => false;
        public static bool TryGetRadianceEarned(out long earned) { earned = 0; return false; }
    }

    /// <summary>One published mastery reply (never, here).</summary>
    internal sealed class MasterySnapshot
    {
        public required MasteryData Data { get; init; }
        public required int Version { get; init; }
        public required long ReceivedMs { get; init; }
        public required long EarnedAtReceipt { get; init; }
    }

    /// <summary>Aelrynth skill mastery: only ever on Aelrynth, which rynth-host never is.</summary>
    internal static class MasteryFeed
    {
        public static MasterySnapshot? Snapshot => null;
        public static bool Unsupported => false;
        public static bool NoChatHook => false;
        public static void PanelOpened() { }
        public static void RequestRefresh() { }
        public static long EstimateRadiance(MasterySnapshot s) => s.Data.Radiance;

        public static bool QueueRaise(MasterySkill skill, int count, out string why)
        {
            why = "Not on Aelrynth.";
            return false;
        }
    }

    internal static class EnchantmentHooks
    {
        /// <summary>The player's enchantments with their StatMod and spell category; -1 when not known.</summary>
        internal static int CopyPlayerStatMods(uint[] spellIds, double[] expiryTimes, uint[] modTypes, uint[] modKeys,
            float[] modVals, uint[] categories) =>
            HostBridge.ReadStatBuffs(spellIds, expiryTimes, modTypes, modKeys, modVals, categories);
    }
}

namespace RynthCore.Engine.UI.Data
{
    /// <summary>Commands to RynthILT (the engine's UI/Data/IltData.cs: only the Progression tab's).</summary>
    internal static unsafe class IltCommands
    {
        private static delegate* unmanaged[Cdecl]<IntPtr, void> _command;

        static IltCommands()
        {
            Plugins.PluginManager.PluginsUnloaded += () => _command = null;
        }

        /// <summary>"prog &lt;args&gt;" to RynthILT; a RynthAi from before the move takes it as its own remote command.</summary>
        public static void Progression(string value) => UiDataHub.Post("RynthILT prog", () =>
        {
            if (!Send("prog " + value)) RynthAiCommands.ApplyRemoteCommand("prog", value);
        });

        private static bool Send(string text)
        {
            if (_command == null)
                _command = (delegate* unmanaged[Cdecl]<IntPtr, void>)PluginExportBinder.Resolve("RynthILT", "RynthILTCommand");
            if (_command == null) return false;
            IntPtr utf8 = Marshal.StringToCoTaskMemUTF8(text);
            try { _command(utf8); }
            finally { Marshal.FreeCoTaskMem(utf8); }
            return true;
        }
    }
}
