// ============================================================================
//  RynthCore.Headless - Host/HostApi.ServerMessages.cs
//  v78 SetServerMessageInterest: whole server messages for the plugins that ask (RynthAi: the
//  fellowship, combat by name, "The door is locked!"). PluginHost keeps who wants what.
// ============================================================================

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using RynthCore.PluginSdk;

namespace RynthCore.Headless.Host;

internal static unsafe partial class HostApi
{
    static partial void FillServerMessages(RynthCoreApiNative* api)
        => api->SetServerMessageInterestFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint*, int, uint*, int, int>)&SetServerMessageInterest;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int SetServerMessageInterest(uint* opcodes, int opcodeCount, uint* gameEvents, int eventCount)
    {
        if (opcodeCount < 0 || eventCount < 0 || (opcodes == null && opcodeCount > 0) || (gameEvents == null && eventCount > 0)) return -3;
        try
        {
            return Ctx?.Plugins?.SetServerMessageInterest(new ReadOnlySpan<uint>(opcodes, opcodeCount), new ReadOnlySpan<uint>(gameEvents, eventCount)) ?? -1;
        }
        catch { return -3; }
    }
}
