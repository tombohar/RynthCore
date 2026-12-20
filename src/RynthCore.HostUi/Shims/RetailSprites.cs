// ============================================================================
//  RynthCore.HostUi - Shims/RetailSprites.cs
//  The engine's retail AC art (ImGui/RetailSprites.cs: textures decoded from
//  portal.dat into D3D9 textures), which the Classic look's frames, meters and
//  tabs and the Inventory's Classic view draw with. Here a picture is a texture
//  id in the draw data, made by HostIcons from the client's client_portal.dat
//  with the same decoder (kind 3: a UI picture at its own size; kind 4: a
//  retail font's glyph sheet) and sent to the client as UI_TEXTURE the first
//  time a frame uses it. Until a picture is in (or without a dat rynth-host can
//  read) TryGet is false and the caller draws its flat stand-in, as the engine
//  does before its worker has decoded it.
// ============================================================================

using System;
using RynthCore.Engine.UI.ScriptWindows;
using RynthCore.HostUi;

namespace RynthCore.Engine.ImGuiBackend;

internal static class RetailSprites
{
    public static bool TryGet(uint textureId, out IntPtr texture)
    {
        texture = IntPtr.Zero;
        return AcIconDecoder.IsTextureId(textureId) && HostIcons.TryGet(3, textureId, out texture);
    }

    public static bool TryGetFontSheet(uint textureId, out IntPtr texture)
    {
        texture = IntPtr.Zero;
        return AcIconDecoder.IsTextureId(textureId) && HostIcons.TryGet(4, textureId, out texture);
    }
}
