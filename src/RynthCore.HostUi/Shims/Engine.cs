// ============================================================================
//  RynthCore.HostUi - Shims/Engine.cs
//  Engine services the dashboard's files call that have nothing to do with
//  acclient here: the log, threads, memory marks, the AC-thread guard, and the
//  few client hooks the Ranges drawer reads (answered from what the host knows).
// ============================================================================

using System;
using System.Threading;
using RynthCore.HostUi;

namespace RynthCore.Engine
{
    internal static class RynthLog
    {
        internal static void UI(string msg) => HostBridge.Log(msg);
        internal static void Info(string msg) => HostBridge.Log(msg);
        internal static void Plugin(string msg) => HostBridge.Log(msg);
        internal static void Compat(string msg) => HostBridge.Log(msg);
        internal static void Verbose(string msg) { }
        internal static void Debug(string msg) { }
        internal static void Warning(string msg) => HostBridge.Log(msg);
        internal static void Warn(string msg) => HostBridge.Log(msg);
        internal static void Error(string msg) => HostBridge.Log(msg);
    }

    internal static class EngineThreads
    {
        public static Thread Start(string name, ThreadStart body, ApartmentState apartment = ApartmentState.Unknown)
        {
            var t = new Thread(body) { Name = name, IsBackground = true };
            if (apartment != ApartmentState.Unknown) t.SetApartmentState(apartment);
            t.Start();
            return t;
        }
    }
}

namespace RynthCore.Engine.Compatibility
{
    internal static class MemoryUse
    {
        public static void Mark(string label) { }
    }

    /// <summary>
    /// rynth-host has one thread for the plugins' tick and the panels' frame. The engine tells AC's
    /// render thread (where fonts are handed out and panels draw) from the pump (where plugin exports
    /// are bound and polled); here the frame is "AC's thread" while it is being drawn, and the rest of
    /// the tick is the pump.
    /// </summary>
    internal static class MainThreadGuard
    {
        public static bool IsOnMainThread() => RynthCore.HostUi.HostDashboard.InFrame;
    }

    internal static partial class ClientHelperHooks
    {
        public static uint GetSelectedItemId() => HostBridge.SelectedObject();
    }

    internal static partial class ClientObjectHooks
    {
        public static bool TryGetSnapshotName(uint objectId, out string name)
        {
            name = HostBridge.ObjectName(objectId) ?? string.Empty;
            return name.Length > 0;
        }

        public static bool TryGetSnapshotAttackable(uint objectId, out bool attackable) { attackable = false; return false; }
        public static bool TryGetSnapshotItemType(uint objectId, out uint typeFlags) { typeFlags = 0; return false; }
        public static bool TryGetSnapshotPwdInfo(uint objectId, out uint bitfield, out uint containerId, out uint wielderId)
        {
            bitfield = containerId = wielderId = 0;
            return false;
        }
        public static bool TryGetObjectWcid(uint objectId, out uint wcid) { wcid = 0; return false; }

        /// <summary>The Skills panel's numbers (PlayerProgressHooks.Prefetch), from rynth-host's world model.</summary>
        internal static bool ReadPlayerProgressLive(PlayerProgress dst)
        {
            dst.Clear();
            return HostBridge.ReadPlayerProgress(dst);
        }
        public static bool TryGetObjectInstanceIdProperty(uint objectId, uint stype, out uint value) { value = 0; return false; }
    }
}
