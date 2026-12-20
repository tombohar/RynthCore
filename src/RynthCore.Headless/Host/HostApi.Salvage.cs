// ============================================================================
//  RynthCore.Headless - Host/HostApi.Salvage.cs
//  The salvage panel's API slots (SalvagePanelOpen / AddItem / Execute): thin
//  unmanaged wrappers over HostContext.Salvage.cs, answering as the engine does
//  (1 done, 0 refused; see there for what each refuses).
//
//  Plugins open the panel by using a UST (the retail double-click): ActUse tells
//  the panel of every use it sends (HostContext.SalvageNoteUse).
// ============================================================================

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using RynthCore.PluginSdk;

namespace RynthCore.Headless.Host;

internal static unsafe partial class HostApi
{
    static partial void FillSalvagePanel(RynthCoreApiNative* api)
    {
        api->SalvagePanelOpenFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, int>)&SalvagePanelOpen;
        api->SalvagePanelAddItemFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, int>)&SalvagePanelAddItem;
        api->SalvagePanelExecuteFn = (IntPtr)(delegate* unmanaged[Cdecl]<int>)&SalvagePanelExecute;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int SalvagePanelOpen(uint tool) => RunAct(c => c.SalvagePanelOpen(tool));

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int SalvagePanelAddItem(uint item) => RunAct(c => c.SalvagePanelAddItem(item));

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int SalvagePanelExecute() => RunAct(c => c.SalvagePanelExecute());
}
