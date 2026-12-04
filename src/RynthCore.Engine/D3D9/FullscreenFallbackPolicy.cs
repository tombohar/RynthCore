// ============================================================================
//  RynthCore.Engine - D3D9/FullscreenFallbackPolicy.cs
//  The pure part of the full screen fallback (D3D9/DeviceResetHook.cs): when a
//  Reset into exclusive full screen is refused, and how the borderless retry's
//  presentation parameters are made. No AC, no D3D, no Win32;
//  tools/FullscreenFallbackTests compiles it in.
//
//  Why (2026-12-04): players saved as full screen get "Could not initialize
//  Direct3D. Please ensure that DirectX 9.0 or higher is installed." the moment
//  they enter the world, and the client stops. Measured on a test PC (Windows 11,
//  RTX 3080, 2560x1440): AC creates its device in exclusive full screen at
//  800x600 for the login screens, then at world entry calls
//  IDirect3DDevice9::Reset for its saved resolution. d3d9 refuses every
//  exclusive Reset with D3DERR_INVALIDCALL (0x8876086C): 2560x1440 at the default
//  rate and at 60 Hz, 800x600, and again after a successful windowed Reset. The
//  mode is in EnumAdapterModes and CheckDeviceType passes, so it is not the mode.
//  A plain client with nothing injected fails the same way. A windowed Reset at
//  the same size succeeds, so no default-pool resource is held.
//
//  So: a refused exclusive Reset is retried windowed at the same back buffer
//  size. AC's own code then places its pop-up window at (0,0) at that size, the
//  borderless full screen it would have had. From then on this process asks d3d9
//  for borderless directly, without another doomed exclusive try. The game is told
//  the Reset succeeded, and its own copy of the parameters is left as it asked.
// ============================================================================
using System;

namespace RynthCore.Engine.D3D9;

internal static class FullscreenFallbackPolicy
{
    /// <summary>D3DERR_INVALIDCALL: what d3d9 returns for the refused exclusive Reset.</summary>
    public const int D3DERR_INVALIDCALL = unchecked((int)0x8876086C);

    /// <summary>D3DPRESENT_PARAMETERS as 14 dwords (56 bytes, x86).</summary>
    public const int ParamCount = 14;
    public const int BackBufferWidth = 0, BackBufferHeight = 1, BackBufferFormat = 2, Windowed = 8, RefreshRate = 12;

    /// <summary>D3DFMT_X8R8G8B8 / D3DFMT_A8R8G8B8: formats a windowed back buffer takes as they are.</summary>
    public const int FormatX8R8G8B8 = 22, FormatA8R8G8B8 = 21;

    /// <summary>What to do with a Reset before calling d3d9.</summary>
    public enum Plan
    {
        /// <summary>Call d3d9 with AC's parameters.</summary>
        AsAsked,
        /// <summary>AC asks for exclusive full screen and d3d9 already refused it in this process: go borderless at once.</summary>
        BorderlessAtOnce,
    }

    public static Plan Decide(bool asksExclusive, bool exclusiveRefusedBefore)
        => asksExclusive && exclusiveRefusedBefore ? Plan.BorderlessAtOnce : Plan.AsAsked;

    /// <summary>
    /// After d3d9 answered <paramref name="hr"/> to AC's own parameters: retry borderless? Only for an
    /// exclusive request refused as an invalid call. A lost device (D3DERR_DEVICELOST: not in the
    /// foreground yet) is AC's to retry, as always, and a windowed request is never changed.
    /// </summary>
    public static bool ShouldRetryBorderless(int hr, bool asksExclusive)
        => asksExclusive && hr == D3DERR_INVALIDCALL;

    /// <summary>Does AC ask for exclusive full screen? (Windowed == FALSE.)</summary>
    public static bool AsksExclusive(ReadOnlySpan<int> pp) => pp.Length >= ParamCount && pp[Windowed] == 0;

    /// <summary>
    /// The borderless version of AC's parameters, written into <paramref name="into"/>: windowed, the
    /// refresh rate 0 (d3d9 requires it windowed), everything else as AC asked (size, format, buffers,
    /// depth, interval). With <paramref name="displayFormat"/> the back buffer format becomes
    /// D3DFMT_UNKNOWN (the desktop's): the second try, for a 16-bit request the card won't convert.
    /// </summary>
    public static void MakeBorderless(ReadOnlySpan<int> asked, Span<int> into, bool displayFormat)
    {
        if (asked.Length < ParamCount || into.Length < ParamCount)
            throw new ArgumentException("D3DPRESENT_PARAMETERS is 14 dwords.");
        asked[..ParamCount].CopyTo(into);
        into[Windowed] = 1;
        into[RefreshRate] = 0;
        if (displayFormat)
            into[BackBufferFormat] = 0;
    }

    /// <summary>Is a second, desktop-format try worth making after the first borderless try failed?</summary>
    public static bool WorthDisplayFormatTry(ReadOnlySpan<int> asked)
        => asked.Length >= ParamCount && asked[BackBufferFormat] is not (FormatX8R8G8B8 or FormatA8R8G8B8 or 0);
}
