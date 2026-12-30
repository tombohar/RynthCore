// ============================================================================
//  RynthCore.Engine - Compatibility/LootRangeHold.cs
//  Keeps AC's own range check from closing a chest that is being looted
//  (API v108 HoldContainerOpen, R-20261229-193409-3dad).
//
//  Read off acclient.exe: while AC's loot window (gmExternalContainerUI) shows a
//  container, CPlayerSystem::CalculateObjectRangeChecks (0x005600D0) checks once
//  a second that the character stands within its use radius. When it doesn't, it
//  calls the window's OnObjectRangeExit (0x004CC900), which hides the window, and
//  a hidden loot window uses the container it holds: the server closes it. A step
//  aside, or the server's walk back for the next item, was enough to lose a chest
//  half way through.
//
//  While a plugin holds a container, that one call does nothing. The client drops
//  a check once it has fired, so when the hold ends the same check is registered
//  again (CPlayerSystem::RegisterObjectRangeHandler, 0x00561040, with the values
//  the client itself gave it) and AC closes the window as ever if the character
//  still stands too far away. A hold runs out by itself: a plugin that stops, or
//  is unloaded, can't leave one behind.
//
//  Everything but Hold runs on AC's main thread (the range check, the queue drain).
// ============================================================================

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using RynthCore.Engine.Hooking;

namespace RynthCore.Engine.Compatibility;

internal static unsafe class LootRangeHold
{
    public const uint MaxMs = 30_000;

    // void __thiscall gmExternalContainerUI::OnObjectRangeExit(uint id), the whole function; this = the window + 0x5FC.
    private static readonly byte?[] PatRangeExit =
    [
        0x8B, 0x44, 0x24, 0x04, 0x3B, 0x41, 0x14, 0x75, 0x17, 0x8B, 0x91, 0x04, 0xFA, 0xFF, 0xFF, 0x81, 0xC1, 0x04, 0xFA, 0xFF, 0xFF,
        0xC7, 0x44, 0x24, 0x04, 0x00, 0x00, 0x00, 0x00, 0xFF, 0x62, 0x18, 0xC2, 0x04, 0x00
    ];
    // void __thiscall CPlayerSystem::RegisterObjectRangeHandler(handler, id, double range, int, int, double every, double howLong)
    private static readonly byte?[] PatRegister =
    [
        0x8B, 0x81, 0xDC, 0x02, 0x00, 0x00, 0x8B, 0x54, 0x24, 0x08, 0x83, 0xEC, 0x40, 0x85, 0xC0, 0x56, 0x8B, 0x74, 0x24, 0x48, 0x74, 0x14, 0x39, 0x30
    ];
    private const int HandlerInWindow = 0x5FC;   // the window's range handler part
    private const int GroundIdInHandler = 0x14;  // the container it shows
    private const int CheckListHead = 0x2DC;     // CPlayerSystem's first check
    // One check: handler, id, range (double), two flags, seconds between looks (double), ..., next check.
    private const int CheckId = 0x04, CheckRange = 0x08, CheckFlagA = 0x10, CheckFlagB = 0x11, CheckEvery = 0x18, CheckNext = 0x40;

    /// <summary>What the client registered, to give it back.</summary>
    private readonly record struct RangeCheck(IntPtr Handler, uint Id, double Range, int FlagA, int FlagB, double Every);

    private static IntPtr _original, _register;
    private static bool _hooked;
    private static string _status = "not installed yet";

    private static uint _heldId;
    private static long _heldUntil;
    private static RangeCheck? _owed;
    private static long _owedGiveUpAt;

    public static string Status => _status;

    /// <summary>Holds can work here (the hook and the client's own register call are both found).</summary>
    public static bool Ready => _hooked;

    public static void Initialize()
    {
        if (_hooked) return;
        if (!AcClientModule.TryReadTextSection(out AcClientTextSection text)) { _status = "acclient.exe not available"; return; }
        var exit = HookResolver.Resolve(text, "LootRangeHold.OnObjectRangeExit", PatRangeExit, 0);
        var register = HookResolver.Resolve(text, "LootRangeHold.RegisterObjectRangeHandler", PatRegister, 0);
        if (!exit.Success || exit.Source != HookResolver.ResolveSource.PatternScan
            || !register.Success || register.Source != HookResolver.ResolveSource.PatternScan)
        {
            _status = "the client's range check wasn't found; chests close on it as before";
        }
        else
        {
            _register = register.Address;
            try
            {
                delegate* unmanaged[Thiscall]<IntPtr, uint, void> detour = &RangeExitDetour;
                MinHook.Hook(exit.Address, (IntPtr)detour, out _original);
                _hooked = true;
                _status = $"hooked gmExternalContainerUI::OnObjectRangeExit @ 0x{exit.Address.ToInt32():X8}";
            }
            catch (Exception ex)
            {
                _original = IntPtr.Zero;
                _status = $"the hook failed - {ex.Message}; chests close on the range check as before";
            }
        }
        RynthLog.Compat("LootRangeHold: " + _status);
    }

    /// <summary>
    /// Keeps the range check from closing <paramref name="containerId"/> for <paramref name="ms"/> (at most
    /// <see cref="MaxMs"/>; 0 ends the hold). One container at a time. False when it can't. Any thread.
    /// </summary>
    public static bool Hold(uint containerId, uint ms)
    {
        if (!_hooked || containerId == 0) return false;
        if (ms == 0)
        {
            if (Volatile.Read(ref _heldId) == containerId) Volatile.Write(ref _heldUntil, 0);
            return true;
        }
        Volatile.Write(ref _heldUntil, Environment.TickCount64 + Math.Min(ms, MaxMs));
        Volatile.Write(ref _heldId, containerId);
        return true;
    }

    private static bool IsHeld(uint id) =>
        id != 0 && Volatile.Read(ref _heldId) == id && Environment.TickCount64 < Volatile.Read(ref _heldUntil);

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvThiscall) })]
    private static void RangeExitDetour(IntPtr handler, uint id)
    {
        try
        {
            if (IsHeld(id) && TryReadCheck(handler, id, out RangeCheck check))
            {
                _owed = check;
                _owedGiveUpAt = 0;
                RynthLog.Compat($"LootRangeHold: 0x{id:X8} is being looted: AC's close for standing {check.Range:0.0} m or more away is held.");
                return;
            }
        }
        catch { }
        if (_original != IntPtr.Zero) ((delegate* unmanaged[Thiscall]<IntPtr, uint, void>)_original)(handler, id);
    }

    /// <summary>The check that has just fired, in the client's own list. Not found: nothing is held back, since it couldn't be given back.</summary>
    private static bool TryReadCheck(IntPtr handler, uint id, out RangeCheck check)
    {
        check = default;
        IntPtr players = CharacterManagementHooks.PlayerSystemOnMainThread();
        if (players == IntPtr.Zero || !ClientObjectHooks.IsReadableSpan(players, CheckListHead + 4)) return false;
        IntPtr at = Marshal.ReadIntPtr(players, CheckListHead);
        for (int n = 0; at != IntPtr.Zero && n < 256; n++)
        {
            if (!ClientObjectHooks.IsReadableSpan(at, CheckNext + 4)) return false;
            if (Marshal.ReadIntPtr(at) == handler && unchecked((uint)Marshal.ReadInt32(at, CheckId)) == id)
            {
                byte* p = (byte*)at;
                check = new RangeCheck(handler, id, *(double*)(p + CheckRange), p[CheckFlagA], p[CheckFlagB], *(double*)(p + CheckEvery));
                return true;
            }
            at = Marshal.ReadIntPtr(at, CheckNext);
        }
        return false;
    }

    /// <summary>AC's main thread, every drain: a hold that held a close back has ended, so the client gets its check again.</summary>
    public static void MainThreadTick()
    {
        if (_owed is not { } check) return;
        if (IsHeld(check.Id)) return;
        // The window it was for must still be there and still show that container: a closed one, another
        // chest or a logout ends it. AcPanels looks for the window every few seconds, so it gets a moment.
        long now = Environment.TickCount64;
        if (_owedGiveUpAt == 0) _owedGiveUpAt = now + 10_000;
        IntPtr window = AcPanels.LootWindowElement();
        if (window == IntPtr.Zero)
        {
            if (now >= _owedGiveUpAt || !UiFlowHooks.InWorldOrUnknown) _owed = null;
            return;
        }
        _owed = null;
        if (window + HandlerInWindow != check.Handler || !ClientObjectHooks.IsReadableSpan(check.Handler, GroundIdInHandler + 4)
            || unchecked((uint)Marshal.ReadInt32(check.Handler, GroundIdInHandler)) != check.Id) return;
        IntPtr players = CharacterManagementHooks.PlayerSystemOnMainThread();
        if (players == IntPtr.Zero || _register == IntPtr.Zero) return;
        ((delegate* unmanaged[Thiscall]<IntPtr, IntPtr, uint, double, int, int, double, double, void>)_register)(
            players, check.Handler, check.Id, check.Range, check.FlagA, check.FlagB, check.Every, 0.0);
        RynthLog.Compat($"LootRangeHold: 0x{check.Id:X8} is done being looted: AC's range check is back on it.");
    }
}
