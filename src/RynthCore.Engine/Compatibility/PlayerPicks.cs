// ============================================================================
//  RynthCore.Engine - Compatibility/PlayerPicks.cs
//  What the PLAYER picked, as opposed to what a plugin selected (2026-11-28,
//  for an appraisal window that stays on the player's item while a bot
//  selects other things). Plugin API v100 GetPlayerPick.
//
//  Two kinds of pick:
//    Selected     the selection changed, and not through the plugin API
//                 (ClientHelperHooks.SetSelectedObjectId marks its own calls),
//                 within InputWindowMs of the player's own mouse button or key
//                 (a click in the 3D view or a pack, the selection keys); also
//                 a click on a RynthCore overlay (a radar dot, a nameplate).
//                 AC's own changes with no input near them (an auto-target
//                 after a kill, a despawn clearing the selection) don't count.
//    MiddleClick  a middle-button click (press and release, no drag) on the 3D
//                 view: the object under the cursor, AC's own SmartBox hover
//                 (SmartBoxMouseHooks). The selection does not change.
//
//  Everything here runs on AC's main thread (its WndProc, its input dispatch,
//  SetSelectedObject); the read is any thread, under the lock.
// ============================================================================

using System;
using System.Threading;

namespace RynthCore.Engine.Compatibility;

internal static class PlayerPicks
{
    /// <summary>The kind of pick (the API's numbers).</summary>
    public enum Kind : uint
    {
        None = 0,
        Selected = 1,
        MiddleClick = 2,
    }

    /// <summary>A selection change this soon after the player's own mouse button or key is the player's.</summary>
    public const long InputWindowMs = 1000;

    private static readonly object _lock = new();
    private static uint _id;
    private static Kind _kind;
    private static int _seq;
    private static long _lastInputMs = long.MinValue / 2;
    private static int _logged;

    [ThreadStatic] private static int t_apiSelectDepth;

    /// <summary>Wraps the engine's own SetSelectedObject call (the plugin API's selects): not the player's.</summary>
    public static void BeginApiSelect() => t_apiSelectDepth++;
    public static void EndApiSelect() { if (t_apiSelectDepth > 0) t_apiSelectDepth--; }
    public static bool InApiSelect => t_apiSelectDepth > 0;

    private const uint WM_KEYDOWN = 0x0100, WM_SYSKEYDOWN = 0x0104;
    private const uint WM_LBUTTONDOWN = 0x0201, WM_LBUTTONUP = 0x0202, WM_RBUTTONDOWN = 0x0204, WM_RBUTTONUP = 0x0205,
                       WM_MBUTTONDOWN = 0x0207, WM_MBUTTONUP = 0x0208, WM_LBUTTONDBLCLK = 0x0203;

    /// <summary>Every game-window message (Win32Backend.WndProcHook): notes the player's own buttons and keys.</summary>
    public static void NoteWndMsg(uint msg)
    {
        switch (msg)
        {
            case WM_KEYDOWN:
            case WM_SYSKEYDOWN:
            case WM_LBUTTONDOWN:
            case WM_LBUTTONUP:
            case WM_LBUTTONDBLCLK:
            case WM_RBUTTONDOWN:
            case WM_RBUTTONUP:
            case WM_MBUTTONDOWN:
            case WM_MBUTTONUP:
                Volatile.Write(ref _lastInputMs, Environment.TickCount64);
                break;
        }
    }

    /// <summary>The player pressed a mouse button or key in the last <paramref name="withinMs"/>.</summary>
    public static bool RecentUserInput(long withinMs = InputWindowMs) =>
        Environment.TickCount64 - Volatile.Read(ref _lastInputMs) <= withinMs;

    /// <summary>
    /// SelectedTargetHooks: the selection changed to <paramref name="id"/>. The player's when it
    /// wasn't the API's and came right after their own input.
    /// </summary>
    public static void OnSelectionChanged(uint id)
    {
        if (id == 0 || InApiSelect || !RecentUserInput()) return;
        Record(id, Kind.Selected, "selection");
    }

    /// <summary>Records a pick (a new sequence number, even for the same object again).</summary>
    public static void Record(uint id, Kind kind, string how)
    {
        if (id == 0) return;
        int seq;
        lock (_lock)
        {
            _id = id;
            _kind = kind;
            seq = ++_seq;
            if (_seq == int.MaxValue) _seq = 0;
        }
        if (Interlocked.Increment(ref _logged) <= 30)
            RynthLog.Compat($"PlayerPicks: #{seq} {kind} 0x{id:X8} ({how})");
    }

    /// <summary>The last pick: its sequence number (0 = none yet), object and kind. Any thread.</summary>
    public static int Read(out uint id, out uint kind)
    {
        lock (_lock)
        {
            id = _id;
            kind = (uint)_kind;
            return _seq;
        }
    }
}
