// ============================================================================
//  RynthCore.HostUi - Shims/RetailSprites.cs
//  The engine's retail AC art (ImGui/RetailSprites.cs: textures decoded from
//  portal.dat into D3D9 textures), which the Classic look's frames and buff
//  icons draw with. Not here yet: every sprite is "not available", and the
//  Classic look draws its flat fallback, as the engine does before the dat loads.
//  (rynth-host can read the dats; sending them to the client as UI_TEXTURE is
//  the way to bring the art back.)
// ============================================================================

using System;

namespace RynthCore.Engine.ImGuiBackend;

internal static class RetailSprites
{
    public static bool TryGet(uint textureId, out IntPtr texture)
    {
        texture = IntPtr.Zero;
        return false;
    }

    public static bool TryGetFontSheet(uint textureId, out IntPtr texture)
    {
        texture = IntPtr.Zero;
        return false;
    }
}
