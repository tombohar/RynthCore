// ============================================================================
//  RynthCore.Headless - Host/HostApi.Ui.cs
//  The slots a plugin needs before it lists its own windows: a window that draws its own frame
//  (RynthAi's dashboard) is only put in the plugin's manifest when the host has all of
//  PanelDragWithLastItem, SetPanelPopOut and PanelTextSize (RynthCoreHost.HasFramelessWindows), and
//  other windows open and close each other through SetPanelOpen. They act on the ImGui context the
//  panels are drawn in (Adapter/RemoteUi); a pop-out and a text size step don't exist here.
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
            ImGui.SetWindowPos(ImGui.GetWindowPos() + ImGui.GetIO().MouseDelta);
        }
        catch { /* nothing to drag */ }
    }

    /// <summary>There are no separate windows to pop out into: -1, "no such open panel".</summary>
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int UiSetPanelPopOut(IntPtr key, int mode) => -1;

    /// <summary>Text sizes don't step here (the client's scale does that): always 100 %.</summary>
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int UiPanelTextSize(IntPtr key, int delta) => 100;
}
