// ============================================================================
//  RynthCore.Headless - Host/HostApi.Training.cs
//  The v79 slots: spending experience like the character window's "+"
//  (GetTrainingInfo, Raise, TrainSkill). The thin unmanaged layer over
//  HostContext.Training.cs, as the engine's PluginManager is over TrainingApi:
//  a throw answers 0 entries / SendFailed.
// ============================================================================

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using RynthCore.Engine.Compatibility;
using RynthCore.PluginSdk;

namespace RynthCore.Headless.Host;

internal static unsafe partial class HostApi
{
    static partial void FillTraining(RynthCoreApiNative* api)
    {
        api->GetTrainingInfoFn = (IntPtr)(delegate* unmanaged[Cdecl]<TrainingInfoNative*, TrainingEntryNative*, int, int>)&GetTrainingInfo;
        api->RaiseFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, uint, uint, long, long*, int>)&Raise;
        api->TrainSkillFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, int, int>)&TrainSkill;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int GetTrainingInfo(TrainingInfoNative* info, TrainingEntryNative* entries, int maxEntries)
    {
        try
        {
            HostContext? c = Ctx;
            if (c == null) return 0;
            return c.TrainingInfo(info, entries, maxEntries);
        }
        catch
        {
            return 0;
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int Raise(uint kind, uint stype, uint ranks, long expectedXp, long* xpSent)
    {
        try
        {
            HostContext? c = Ctx;
            if (c == null) return (int)RaiseStatus.NotInWorld;
            RaiseStatus r = c.Raise(kind, stype, ranks, expectedXp, out long sent);
            if (xpSent != null) *xpSent = sent;
            return (int)r;
        }
        catch (Exception ex)
        {
            Ctx?.Log($"Raise failed - {ex.GetType().Name}: {ex.Message}");
            return (int)RaiseStatus.SendFailed;
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int TrainSkill(uint stype, int expectedCredits)
    {
        try
        {
            HostContext? c = Ctx;
            if (c == null) return (int)RaiseStatus.NotInWorld;
            return (int)c.TrainSkill(stype, expectedCredits);
        }
        catch (Exception ex)
        {
            Ctx?.Log($"TrainSkill failed - {ex.GetType().Name}: {ex.Message}");
            return (int)RaiseStatus.SendFailed;
        }
    }
}
