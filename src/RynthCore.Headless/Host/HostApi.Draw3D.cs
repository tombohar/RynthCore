// ============================================================================
//  RynthCore.Headless - Host/HostApi.Draw3D.cs
//  The Nav3D slots (Nav3DClear / AddRing / AddRingEx / AddLine / AddTriangle) and the camera's
//  (WorldToScreen, GetViewportSize): thin wrappers over HostContext.Draw3D.cs. Without a client that
//  draws shapes ("draw3d") the shapes go nowhere and the camera slots answer 0, as the engine's do
//  before it has a view.
// ============================================================================

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using RynthCore.PluginSdk;

namespace RynthCore.Headless.Host;

internal static unsafe partial class HostApi
{
    static partial void FillDraw3D(RynthCoreApiNative* api)
    {
        api->Nav3DClearFn = (IntPtr)(delegate* unmanaged[Cdecl]<void>)&Nav3DClear;
        api->Nav3DAddRingFn = (IntPtr)(delegate* unmanaged[Cdecl]<float, float, float, float, float, uint, void>)&Nav3DAddRing;
        api->Nav3DAddRingExFn = (IntPtr)(delegate* unmanaged[Cdecl]<float, float, float, float, float, float, uint, void>)&Nav3DAddRingEx;
        api->Nav3DAddLineFn = (IntPtr)(delegate* unmanaged[Cdecl]<float, float, float, float, float, float, float, uint, void>)&Nav3DAddLine;
        api->Nav3DAddTriangleFn = (IntPtr)(delegate* unmanaged[Cdecl]<float, float, float, float, float, float, float, float, float, uint, void>)&Nav3DAddTriangle;
        api->WorldToScreenFn = (IntPtr)(delegate* unmanaged[Cdecl]<float, float, float, float*, float*, int>)&WorldToScreen;
        api->GetViewportSizeFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint*, uint*, int>)&GetViewportSize;
    }

    /// <summary>The engine's AddRing wall height (Nav3DRenderer.DefaultRingHeight).</summary>
    private const float DefaultRingHeight = 0.5f;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void Nav3DClear()
    {
        try { Ctx?.Draw3DClear(); } catch { }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void Nav3DAddRing(float x, float y, float z, float radius, float thickness, uint argb)
    {
        try { Ctx?.Draw3DRing(x, y, z, radius, thickness, DefaultRingHeight, argb); } catch { }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void Nav3DAddRingEx(float x, float y, float z, float radius, float thickness, float height, uint argb)
    {
        try { Ctx?.Draw3DRing(x, y, z, radius, thickness, height, argb); } catch { }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void Nav3DAddLine(float x1, float y1, float z1, float x2, float y2, float z2, float thickness, uint argb)
    {
        try { Ctx?.Draw3DLine(x1, y1, z1, x2, y2, z2, thickness, argb); } catch { }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void Nav3DAddTriangle(float x1, float y1, float z1, float x2, float y2, float z2, float x3, float y3, float z3, uint argb)
    {
        try { Ctx?.Draw3DTriangle(x1, y1, z1, x2, y2, z2, x3, y3, z3, argb); } catch { }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int WorldToScreen(float x, float y, float z, float* sx, float* sy)
    {
        try
        {
            float px = 0f, py = 0f;
            HostContext? c = Ctx;
            bool ok = c != null && c.WorldToScreen(x, y, z, out px, out py);
            if (sx != null) *sx = px;
            if (sy != null) *sy = py;
            return ok ? 1 : 0;
        }
        catch { return 0; }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int GetViewportSize(uint* width, uint* height)
    {
        try
        {
            uint w = 0, h = 0;
            HostContext? c = Ctx;
            if (c == null || !c.ViewportSize(out w, out h)) return 0;
            if (width != null) *width = w;
            if (height != null) *height = h;
            return 1;
        }
        catch { return 0; }
    }
}
