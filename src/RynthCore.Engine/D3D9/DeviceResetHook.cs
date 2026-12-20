// ============================================================================
//  RynthCore.Engine - D3D9/DeviceResetHook.cs
//  IDirect3DDevice9::Reset:
//   1. release the engine's D3DPOOL_DEFAULT resources (the pop-outs' render
//      targets) just before AC resets a lost device;
//   2. full screen fallback (2026-12-04): when d3d9 refuses AC's Reset into
//      exclusive full screen, reset to a borderless window at the same size.
//
//  1. A plain D3D9 device can't be Reset while any default-pool resource is
//  alive: Reset fails, and AC shows "Could not initialize Direct3D" and stops
//  (2026-09-30 15:06, Lucy, PID 9384: the ImGui bar was popped out when the
//  device was lost — screen lock / display change). The resources are
//  recreated on the next frame, so nothing else changes.
//
//  2. Players saved as full screen got that same message at world entry, and
//  lost the client. d3d9 answers AC's exclusive Reset with D3DERR_INVALIDCALL on
//  current Windows, with nothing of ours in the way (a plain client fails too);
//  the windowed Reset at the same size works. FullscreenFallbackPolicy has the
//  measurements and the rules. AC is told the Reset succeeded and draws on as if
//  in full screen; its own window code makes the pop-up window cover the screen.
//
//  AC's main thread (Reset is called where EndScene is). Installed as soon as
//  AC's device exists (StartEarlyWatch, from InitWorker, so it is in before the
//  world-entry Reset), or from the device when the frame controller first sees it;
//  removed at shutdown.
// ============================================================================

using System;
using System.Runtime.InteropServices;
using System.Threading;
using RynthCore.Engine.Hooking;
using RynthCore.Engine.ImGuiBackend;

namespace RynthCore.Engine.D3D9;

internal static unsafe class DeviceResetHook
{
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ResetDelegate(IntPtr device, IntPtr presentationParameters);

    private static readonly object InstallLock = new();
    private static ResetDelegate? _original;
    private static ResetDelegate? _detour;
    private static IntPtr _address;
    private static volatile bool _installed;
    private static int _resets;

    // d3d9 refused an exclusive full screen Reset in this process: later ones go borderless at once.
    private static volatile bool _exclusiveRefused;
    // AC's last good Reset left the device in exclusive full screen (not the borderless fallback).
    private static volatile bool _exclusiveNow;
    // The device's own swap chain read exclusive full screen at the last ObserveDevice.
    private static volatile bool _exclusiveRead;
    private static long _nextObserveMs;
    private static int _observeLogs;

    /// <summary>
    /// True while AC's device is in exclusive full screen: as its last successful Reset left it (the
    /// world-entry Reset, and again after each alt-tab back), or as the device itself reads
    /// (ObserveDevice), which covers a Reset this hook never saw. False for windowed or borderless. Any
    /// thread. The web panel reads it: a window over an exclusive full screen game takes the foreground,
    /// and Windows minimises the game (report R-20261205-041513-c60e). With Decal the Reset slot is
    /// Inject.dll's and is never hooked, so before the device read this stayed false and the panel still
    /// dropped Decal players to the desktop (report R-20261218-015750-f3db).
    /// </summary>
    public static bool ExclusiveFullscreen => _exclusiveNow || _exclusiveRead;
    private static int _borderlessResets;

    /// <summary>
    /// Reads whether the device is in exclusive full screen from its implicit swap chain's present
    /// parameters (Windowed == 0). AC's main thread only (EndScene), at most twice a second. Never throws.
    /// </summary>
    public static void ObserveDevice(IntPtr device)
    {
        if (device == IntPtr.Zero) return;
        long now = Environment.TickCount64;
        if (now < _nextObserveMs) return;
        _nextObserveMs = now + 500;

        IntPtr swapChain = IntPtr.Zero;
        try
        {
            IntPtr deviceVt = Marshal.ReadIntPtr(device);
            var getSwapChain = (delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)
                Marshal.ReadIntPtr(deviceVt, DeviceVTableIndex.GetSwapChain * IntPtr.Size);
            if (getSwapChain(device, 0, &swapChain) < 0 || swapChain == IntPtr.Zero) return;

            IntPtr chainVt = Marshal.ReadIntPtr(swapChain);
            // IDirect3DSwapChain9::GetPresentParameters, slot 9 (after GetDevice).
            var getPresent = (delegate* unmanaged[Stdcall]<IntPtr, int*, int>)Marshal.ReadIntPtr(chainVt, 9 * IntPtr.Size);
            int* pp = stackalloc int[FullscreenFallbackPolicy.ParamCount];
            if (getPresent(swapChain, pp) < 0) return;

            bool exclusive = FullscreenFallbackPolicy.AsksExclusive(new ReadOnlySpan<int>(pp, FullscreenFallbackPolicy.ParamCount));
            if (exclusive != _exclusiveRead && Interlocked.Increment(ref _observeLogs) <= 20)
                RynthLog.D3D9($"DeviceResetHook: the device reads {(exclusive ? "exclusive full screen" : "windowed")} (Reset hook {(_installed ? "in" : "not in")}).");
            _exclusiveRead = exclusive;
        }
        catch { }
        finally
        {
            if (swapChain != IntPtr.Zero)
            {
                try
                {
                    var release = (delegate* unmanaged[Stdcall]<IntPtr, uint>)Marshal.ReadIntPtr(Marshal.ReadIntPtr(swapChain), 2 * IntPtr.Size);
                    release(swapChain);
                }
                catch { }
            }
        }
    }

    /// <summary>
    /// Looks for AC's device from InitWorker on (it exists from the login screens) and installs the
    /// hook as soon as it is there, so the full screen fallback is in place before AC's world-entry
    /// Reset. Without a usable device (a Decal client: Decal owns the device's vtable) it stops and
    /// the hook goes in with the EndScene hook after login, as before.
    /// </summary>
    public static void StartEarlyWatch()
    {
        if (_installed) return;
        EngineThreads.Start("RynthCore.ResetHookWatch", () =>
        {
            long deadline = Environment.TickCount64 + 15 * 60_000;
            while (!_installed && Environment.TickCount64 < deadline)
            {
                IntPtr device = AcGameDevice.TryFind(out string why, out bool worthRetry);
                if (device != IntPtr.Zero)
                {
                    InstallFromDevice(device, "AC's device, as soon as it was there");
                    return;
                }
                if (!worthRetry)
                {
                    RynthLog.D3D9($"DeviceResetHook: not installed early ({why}); it goes in with the EndScene hook after login.");
                    return;
                }
                if (!EngineThreads.Sleep(100)) return;
            }
        });
    }

    public static void InstallFromDevice(IntPtr device) => InstallFromDevice(device, "the frame controller");

    private static void InstallFromDevice(IntPtr device, string from)
    {
        if (_installed || device == IntPtr.Zero) return;
        lock (InstallLock)
        {
            if (_installed) return;
            try
            {
                // Without Decal: the device's vtable slot, as before. With Decal: d3d9's own Reset
                // (Decal wraps Reset; its code is never hooked) - zero means not hooked.
                _address = DecalD3D9.HookTarget(device, DeviceVTableIndex.Reset);
                if (_address == IntPtr.Zero) return;
                _detour = ResetDetour;
                _original = Marshal.GetDelegateForFunctionPointer<ResetDelegate>(
                    MinHook.HookCreate(_address, Marshal.GetFunctionPointerForDelegate(_detour)));
                Thread.MemoryBarrier();
                MinHook.Enable(_address);
                _installed = true;
                RynthLog.D3D9($"DeviceResetHook: installed at 0x{_address.ToInt32():X8} (from {from}).");
            }
            catch (Exception ex)
            {
                RynthLog.D3D9($"DeviceResetHook: install failed - {ex.Message}");
            }
        }
    }

    public static void Uninstall()
    {
        lock (InstallLock)
        {
            if (!_installed) return;
            RynthLog.D3D9($"DeviceResetHook: disable = {MinHook.StatusString(MinHook.MH_DisableHook(_address))}, remove = {MinHook.StatusString(MinHook.MH_RemoveHook(_address))}.");
            _installed = false;
            _original = null;
            _detour = null;
        }
    }

    private static int ResetDetour(IntPtr device, IntPtr presentationParameters)
    {
        int n = Interlocked.Increment(ref _resets);
        try
        {
            int released = ImGuiPopOuts.ReleaseDeviceResources();
            int overlay = OverlayTextureRenderer.ReleaseDefaultPoolResources();
            if (n <= 20)
                RynthLog.D3D9($"DeviceResetHook: device Reset #{n}: released {released} pop-out surface set(s){(overlay > 0 ? " and the overlay's shared texture" : "")} first.");
        }
        catch (Exception ex)
        {
            try { RynthLog.D3D9($"DeviceResetHook: releasing before Reset threw {ex.GetType().Name}: {ex.Message}"); } catch { }
        }

        bool exclusive = false;
        try
        {
            exclusive = presentationParameters != IntPtr.Zero && FullscreenFallbackPolicy.AsksExclusive(
                new ReadOnlySpan<int>((void*)presentationParameters, FullscreenFallbackPolicy.ParamCount));
        }
        catch { }

        if (FullscreenFallbackPolicy.Decide(exclusive, _exclusiveRefused) == FullscreenFallbackPolicy.Plan.BorderlessAtOnce)
        {
            int hrAtOnce = ResetBorderless(device, presentationParameters, out string howAtOnce);
            int b = Interlocked.Increment(ref _borderlessResets);
            if (b <= 20 || hrAtOnce < 0)
            {
                try { RynthLog.D3D9($"DeviceResetHook: Reset #{n}: full screen {Size(presentationParameters)} as a borderless window (d3d9 refused exclusive earlier){howAtOnce} = 0x{hrAtOnce:X8}."); } catch { }
            }
            if (hrAtOnce >= 0) { _exclusiveNow = false; return hrAtOnce; }
            // Borderless failed too: AC's own request, as before the fallback.
        }

        int hr = _original!(device, presentationParameters);
        if (n <= 20 || hr < 0)
        {
            try { RynthLog.D3D9($"DeviceResetHook: Reset #{n} returned 0x{hr:X8}{(hr >= 0 && exclusive ? " (exclusive full screen)" : "")}."); } catch { }
        }
        if (hr >= 0) _exclusiveNow = exclusive;

        if (FullscreenFallbackPolicy.ShouldRetryBorderless(hr, exclusive))
        {
            _exclusiveRefused = true;
            int hrB = ResetBorderless(device, presentationParameters, out string how);
            Interlocked.Increment(ref _borderlessResets);
            try
            {
                RynthLog.D3D9(hrB >= 0
                    ? $"DeviceResetHook: d3d9 refused exclusive full screen {Size(presentationParameters)} (0x{hr:X8}); reset to a borderless window at the same size instead{how}. AC carries on in it."
                    : $"DeviceResetHook: d3d9 refused exclusive full screen {Size(presentationParameters)} (0x{hr:X8}), and the borderless window too{how} (0x{hrB:X8}); AC gets its own error.");
            }
            catch { }
            if (hrB >= 0) { _exclusiveNow = false; return hrB; }
        }
        return hr;
    }

    /// <summary>Reset with AC's parameters made borderless (a copy: AC's own stay as it asked).</summary>
    private static int ResetBorderless(IntPtr device, IntPtr presentationParameters, out string how)
    {
        how = "";
        var asked = new ReadOnlySpan<int>((void*)presentationParameters, FullscreenFallbackPolicy.ParamCount);
        int* copy = stackalloc int[FullscreenFallbackPolicy.ParamCount];
        var into = new Span<int>(copy, FullscreenFallbackPolicy.ParamCount);
        FullscreenFallbackPolicy.MakeBorderless(asked, into, displayFormat: false);
        int hr = _original!(device, (IntPtr)copy);
        if (hr < 0 && FullscreenFallbackPolicy.WorthDisplayFormatTry(asked))
        {
            FullscreenFallbackPolicy.MakeBorderless(asked, into, displayFormat: true);
            hr = _original!(device, (IntPtr)copy);
            how = " (in the desktop's colour format)";
        }
        return hr;
    }

    private static string Size(IntPtr pp)
    {
        if (pp == IntPtr.Zero) return "?";
        int* p = (int*)pp;
        return $"{p[FullscreenFallbackPolicy.BackBufferWidth]}x{p[FullscreenFallbackPolicy.BackBufferHeight]}";
    }
}
