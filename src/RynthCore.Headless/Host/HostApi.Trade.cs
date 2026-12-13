// ============================================================================
//  RynthCore.Headless - Host/HostApi.Trade.cs
//  Player-to-player trade's API slots (v72): GetTradeState, GetTradeItems and
//  the six trade actions. Thin unmanaged wrappers over HostContext.Trade.cs,
//  answering as the engine does (Compatibility/PlayerTrade.cs through
//  PluginManager's v72 glue): GetTradeState the bytes written (0 on a bad
//  argument), GetTradeItems the side's total count (-1 for a bad side), the
//  actions 1 sent / 0 refused. Every one swallows its exceptions.
// ============================================================================

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using RynthCore.PluginSdk;

namespace RynthCore.Headless.Host;

internal static unsafe partial class HostApi
{
    static partial void FillTrade(RynthCoreApiNative* api)
    {
        api->GetTradeStateFn = (IntPtr)(delegate* unmanaged[Cdecl]<TradeStateNative*, int>)&GetTradeState;
        api->GetTradeItemsFn = (IntPtr)(delegate* unmanaged[Cdecl]<int, uint*, int, int>)&GetTradeItems;
        api->TradeOpenFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, int>)&TradeOpen;
        api->TradeAddFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, uint, int>)&TradeAdd;
        api->TradeAcceptFn = (IntPtr)(delegate* unmanaged[Cdecl]<int>)&TradeAccept;
        api->TradeDeclineFn = (IntPtr)(delegate* unmanaged[Cdecl]<int>)&TradeDecline;
        api->TradeResetFn = (IntPtr)(delegate* unmanaged[Cdecl]<int>)&TradeReset;
        api->TradeCloseFn = (IntPtr)(delegate* unmanaged[Cdecl]<int>)&TradeClose;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int GetTradeState(TradeStateNative* state)
    {
        try
        {
            HostContext? c = Ctx;
            return c == null ? 0 : c.TradeGetState(state);
        }
        catch { return 0; }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int GetTradeItems(int side, uint* buffer, int capacity)
    {
        try
        {
            HostContext? c = Ctx;
            return c == null ? -1 : c.TradeGetItems(side, buffer, capacity);
        }
        catch { return -1; }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int TradeOpen(uint targetId) => RunAct(c => c.TradeOpen(targetId));

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int TradeAdd(uint itemId, uint slot) => RunAct(c => c.TradeAdd(itemId, slot));

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int TradeAccept() => RunAct(c => c.TradeAccept());

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int TradeDecline() => RunAct(c => c.TradeDecline());

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int TradeReset() => RunAct(c => c.TradeReset());

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int TradeClose() => RunAct(c => c.TradeClose());
}
