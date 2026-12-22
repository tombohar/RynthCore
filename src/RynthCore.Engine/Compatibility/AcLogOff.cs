using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace RynthCore.Engine.Compatibility;

/// <summary>
/// Logs the character off to character select, as AC's own log out button does
/// (gmGamePlayUI::EndSession ends in CPlayerSystem::LogOffCharacter(false), which also waits for
/// an action the server hasn't answered). /rc logout, and RynthAi's Leave Game On Death and
/// /mt and /ub logout.
/// AC has no "/logout" command: sent as chat it goes to the server, which answers that it is
/// unknown (a 2026-12-21 report: Leave Game On Death never logged anyone out).
/// </summary>
internal static class AcLogOff
{
    private const int TransientStateOffset = 0xAC;   // CPhysicsObj::transient_state
    private const uint ContactBit = 1;               // the bit AC's own mid-air check reads

    private static long _askedAt;   // TickCount64, 0 = nothing asked

    /// <summary>Any thread. False with the reason when it can't be done here.</summary>
    public static bool Request(out string problem)
    {
        problem = "";
        if (!LogoffOriginProbe.CanLogOff)
        {
            problem = "this game client's log off function wasn't found";
            return false;
        }
        Interlocked.CompareExchange(ref _askedAt, Math.Max(1, Environment.TickCount64), 0);
        return true;
    }

    /// <summary>Game thread, before AC's tick: the moment AC's own keys and buttons arrive.</summary>
    public static void Tick(bool portaling)
    {
        long asked = Volatile.Read(ref _askedAt);
        if (asked == 0) return;

        IntPtr player = PlayerObject();
        long age = Environment.TickCount64 - asked;
        var verdict = LogOffRequestPolicy.Decide(age, player != IntPtr.Zero, GameTickHooks.GameLoopExiting, portaling, OnGround(player));
        if (verdict == LogOffRequestPolicy.Verdict.Wait) return;

        Volatile.Write(ref _askedAt, 0);
        switch (verdict)
        {
            case LogOffRequestPolicy.Verdict.Go:
                RynthLog.Info($"AcLogOff: logging the character off ({age} ms after it was asked).");
                if (!LogoffOriginProbe.LogOffNow())
                    Say("Can't log out: AC's player system isn't there.");
                break;
            case LogOffRequestPolicy.Verdict.GiveUp:
                Say("Not logged out: still in portal space.");
                break;
            default:
                RynthLog.Info("AcLogOff: no character in the world any more - nothing to log off.");
                break;
        }
    }

    private static void Say(string text)
    {
        RynthLog.Warn("AcLogOff: " + text);
        AcMainThreadQueue.EnqueueWriteToChat("[RynthCore] " + text, 1);
    }

    private static IntPtr PlayerObject() =>
        SmartBoxLocator.TryGetPlayer(out IntPtr player, out _, out _) ? player : IntPtr.Zero;

    private static bool? OnGround(IntPtr player) =>
        player == IntPtr.Zero || !SmartBoxLocator.IsMemoryReadable(player + TransientStateOffset, 4)
            ? null
            : ((uint)Marshal.ReadInt32(player + TransientStateOffset) & ContactBit) != 0;
}
