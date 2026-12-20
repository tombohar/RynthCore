// ============================================================================
//  RynthCore.Engine - Compatibility/PlayerDescWait.cs
//  The relog crash guard. Between a logout and the next character's PlayerDesc the
//  player's qualities (CACQualities) are still being built, and AC's Inq* helpers
//  fault on them. PlayerVitalsHooks starts the wait at logout and ends it when
//  PlayerDesc arrives; until then nothing reads the player's qualities.
//  A PlayerDesc that never arrives must not leave them shut for good, so the wait
//  also ends FallbackMs after the next LoginComplete (never measured from the
//  logout: a player can sit at character select for as long as they like).
//  From RynthCore PR 6.
//  No engine state: tools/EngineRobustnessTests compiles this file.
// ============================================================================

using System;
using System.Threading;

namespace RynthCore.Engine.Compatibility;

internal sealed class PlayerDescWait
{
    /// <summary>How long after LoginComplete a PlayerDesc that never came stops being waited for.</summary>
    public const long FallbackMs = 30_000;

    private long _sinceMs;   // Environment.TickCount64 of the logout; 0 = not waiting

    /// <summary>A logout: the next PlayerDesc is owed.</summary>
    public void Begin(long nowMs) => Interlocked.Exchange(ref _sinceMs, Math.Max(1, nowMs));

    /// <summary>PlayerDesc arrived.</summary>
    public void Arrived() => Interlocked.Exchange(ref _sinceMs, 0);

    /// <param name="nowMs">Environment.TickCount64.</param>
    /// <param name="loginCompleteAtMs">When LoginComplete was last seen; 0 = not yet this session.</param>
    public bool IsUnsettled(long nowMs, long loginCompleteAtMs)
    {
        long since = Interlocked.Read(ref _sinceMs);
        if (since == 0)
            return false;
        // A LoginComplete from before the logout says nothing about the next character.
        if (loginCompleteAtMs <= since || nowMs - loginCompleteAtMs < FallbackMs)
            return true;
        Interlocked.CompareExchange(ref _sinceMs, 0, since);
        return false;
    }
}
