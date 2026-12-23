// ============================================================================
//  RynthCore.Headless - Host/HostApi.Ui.cs
//  The slots a plugin needs before it lists its own windows: a window that draws its own frame
//  (RynthAi's dashboard) is only put in the plugin's manifest when the host has all of
//  PanelDragWithLastItem, SetPanelPopOut and PanelTextSize (RynthCoreHost.HasFramelessWindows), and
//  other windows open and close each other through SetPanelOpen. They act on the ImGui context the
//  panels are drawn in (Adapter/RemoteUi); a pop-out doesn't exist here. The theme, fonts, Settings
//  drawers and text sizes are the engine's own code (RynthCore.HostUi).
// ============================================================================

using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using ImGuiNET;
using RynthCore.PluginSdk;

namespace RynthCore.Headless.Host;

internal static unsafe partial class HostApi
{
    static partial void FillUi(RynthCoreApiNative* api)
    {
        api->SetPanelOpenFn = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, int, int>)&UiSetPanelOpen;
        api->PanelDragWithLastItemFn = (IntPtr)(delegate* unmanaged[Cdecl]<void>)&UiPanelDragWithLastItem;
        api->SetPanelPopOutFn = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, int, int>)&UiSetPanelPopOut;
        api->PanelTextSizeFn = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, int, int>)&UiPanelTextSize;
        // The engine's look (RynthCore.HostUi): the player's theme, the engine's fonts, the Settings
        // drawers and a window's draw size, answered by the engine's own code.
        api->GetUiColorFn = (IntPtr)(delegate* unmanaged[Cdecl]<int, uint>)&UiGetColor;
        api->GetUiFontFn = (IntPtr)(delegate* unmanaged[Cdecl]<int, IntPtr>)&UiGetFont;
        api->RenderSettingsDrawerFn = (IntPtr)(delegate* unmanaged[Cdecl]<byte*, float, float, int, float>)&UiRenderSettingsDrawer;
        api->PanelScaleFn = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, int, int>)&UiPanelScale;
        // Script windows (v71): the windows plugins describe as display lists (RynthSort, RynthDefective,
        // RynthInventory, RynthOracle, RynthLua), replayed by the engine's own code (HostUi's HostScripts).
        api->UiSubmitFn = (IntPtr)(delegate* unmanaged[Cdecl]<byte*, int, int>)&UiSubmit;
        api->UiPollEventsFn = (IntPtr)(delegate* unmanaged[Cdecl]<byte*, int, int*, int>)&UiPollEvents;
        api->UiGetInfoFn = (IntPtr)(delegate* unmanaged[Cdecl]<UiInfoNative*, int>)&UiGetInfo;
        api->GetIconTextureFn = (IntPtr)(delegate* unmanaged[Cdecl]<int, uint, IntPtr>)&UiGetIconTexture;
        // v104: pictures from a plugin's own pixels (there is no D3D device here for it to make them on).
        api->CreateTextureFn = (IntPtr)(delegate* unmanaged[Cdecl]<byte*, int, int, IntPtr>)&UiCreateTexture;
        api->ReleaseTextureFn = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, void>)&UiReleaseTexture;
    }

    /// <summary>v104 CreateTexture: the plugin's RGBA as a texture id (HostIcons.AddPicture); null when it can't be.</summary>
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static IntPtr UiCreateTexture(byte* rgba, int width, int height)
    {
        try
        {
            if (rgba == null || width <= 0 || height <= 0 || (long)width * height * 4 > RynthCore.HostUi.HostIcons.MaxPictureBytes) return IntPtr.Zero;
            var pixels = new byte[width * height * 4];
            new ReadOnlySpan<byte>(rgba, pixels.Length).CopyTo(pixels);
            return RynthCore.HostUi.HostIcons.AddPicture(width, height, pixels);
        }
        catch { return IntPtr.Zero; }
    }

    /// <summary>v104 ReleaseTexture: a CreateTexture picture let go (HostIcons.RemovePicture).</summary>
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void UiReleaseTexture(IntPtr texture)
    {
        try { RynthCore.HostUi.HostIcons.RemovePicture(texture); }
        catch { }
    }

    /// <summary>
    /// v90 GetIconTexture: an icon (0), an object's (1), a spell's (2), a retail UI picture (3) or a font's glyph
    /// sheet (4) from the client's portal dat, as a texture id the client is sent with the first frame that uses
    /// it; null while it is made or when it can't be (no dat, unknown id).
    /// </summary>
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static IntPtr UiGetIconTexture(int kind, uint id)
    {
        try { return RynthCore.HostUi.HostIcons.TryGet(kind, id, out IntPtr texture) ? texture : IntPtr.Zero; }
        catch { return IntPtr.Zero; }
    }

    /// <summary>v71 UiSubmit: the calling plugin's display list (-2 when no plugin is being called).</summary>
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int UiSubmit(byte* data, int length) =>
        RynthCore.HostUi.HostScripts.Submit(PluginHost.DispatchingName, data, length);

    /// <summary>v71 UiPollEvents: the calling plugin's window events.</summary>
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int UiPollEvents(byte* buffer, int capacity, int* remaining) =>
        RynthCore.HostUi.HostScripts.PollEvents(PluginHost.DispatchingName, buffer, capacity, remaining);

    /// <summary>v71 UiGetInfo: limits, the display size and whether the character is in the world.</summary>
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int UiGetInfo(UiInfoNative* info) => RynthCore.HostUi.HostScripts.GetInfo(info);

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static uint UiGetColor(int token) => RynthCore.HostUi.HostDashboard.UiColor(token);

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static IntPtr UiGetFont(int font) => RynthCore.HostUi.HostDashboard.UiFont(font);

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static float UiRenderSettingsDrawer(byte* key, float width, float room, int flags) =>
        RynthCore.HostUi.HostDashboard.SettingsDrawer(key, width, room, flags);

    /// <summary>A frameless window's draw size in % (0 = it follows its text size).</summary>
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int UiPanelScale(IntPtr key, int percent)
    {
        try
        {
            string? title = key != IntPtr.Zero ? Marshal.PtrToStringUTF8(key) : null;
            return string.IsNullOrWhiteSpace(title) ? -1 : RynthCore.HostUi.HostDashboard.DrawScale(title.Trim(), percent);
        }
        catch { return -1; }
    }

    /// <summary>Open (1), close (0), toggle (2) or ask (-1) a window by its title: 1 open / 0 closed afterwards, -1 no such window.</summary>
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int UiSetPanelOpen(IntPtr key, int mode)
    {
        try
        {
            string? title = key != IntPtr.Zero ? Marshal.PtrToStringUTF8(key) : null;
            Func<string, int, int>? hook = Ctx?.PanelOpen;
            return string.IsNullOrEmpty(title) || hook == null ? -1 : hook(title, mode);
        }
        catch { return -1; }
    }

    /// <summary>While ImGui's last item is held and dragged, the window being drawn follows the pointer.</summary>
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void UiPanelDragWithLastItem()
    {
        try
        {
            if (ImGui.GetCurrentContext() == IntPtr.Zero) return;
            if (!ImGui.IsItemActive() || !ImGui.IsMouseDragging(ImGuiMouseButton.Left, 0f)) return;
            // Through the client's snapper (RynthCore.HostUi.HostSnap), keyed by the window being drawn.
            if (RynthCore.HostUi.HostSnap.Current is { } snap && RynthCore.Engine.ImGuiBackend.ImGuiPanelHost.DrawingTitle is { Length: > 0 } title)
                ImGui.SetWindowPos(snap.Drag(title, ImGui.GetWindowPos(), ImGui.GetWindowSize(), ImGui.GetIO().MouseDelta, ImGui.GetIO().DisplaySize));
            else
                ImGui.SetWindowPos(ImGui.GetWindowPos() + ImGui.GetIO().MouseDelta);
        }
        catch { /* nothing to drag */ }
    }

    /// <summary>There are no separate windows to pop out into: -1, "no such open panel".</summary>
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int UiSetPanelPopOut(IntPtr key, int mode) => -1;

    /// <summary>Steps a window's text size (the engine's panel_text_size.txt) and returns it in % of normal.</summary>
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int UiPanelTextSize(IntPtr key, int delta)
    {
        try
        {
            string? title = key != IntPtr.Zero ? Marshal.PtrToStringUTF8(key) : null;
            return string.IsNullOrWhiteSpace(title) ? -1 : RynthCore.HostUi.HostDashboard.TextSize(title.Trim(), delta);
        }
        catch { return -1; }
    }
}
