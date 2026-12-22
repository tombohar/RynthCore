// ============================================================================
//  RynthCore.Engine - Compatibility/LogOffRequestPolicy.cs
//
//  When a log off asked for with /rc logout is handed to AC (AcLogOff.cs does it).
//  No engine dependencies: tools/DisconnectCloseTests compiles this file.
//
//  AC's own log out button refuses in mid-air ("Cannot log off while in mid-air."), and in
//  portal space there is no world to leave yet. A bot can't press it again, so both wait:
//    - portal space: up to PortalWaitMs, then it gives up and says so;
//    - mid-air:      until the landing, up to AirWaitMs; then it goes anyway, as AC's own
//                    idle log off does (that one never looks at the ground).
//  Leaving the world or a client that is closing ends the request: there is nothing left to do.
// ============================================================================

namespace RynthCore.Engine.Compatibility;

internal static class LogOffRequestPolicy
{
    public const long PortalWaitMs = 60_000;
    public const long AirWaitMs = 10_000;

    public enum Verdict { Wait, Go, GiveUp, Over }

    /// <param name="ageMs">Since the request.</param>
    /// <param name="inWorld">A character is in the world.</param>
    /// <param name="onGround">Null = can't be read: not held for it.</param>
    public static Verdict Decide(long ageMs, bool inWorld, bool exiting, bool portaling, bool? onGround)
    {
        if (exiting || (!inWorld && !portaling)) return Verdict.Over;
        if (portaling) return ageMs < PortalWaitMs ? Verdict.Wait : Verdict.GiveUp;
        return onGround == false && ageMs < AirWaitMs ? Verdict.Wait : Verdict.Go;
    }
}
