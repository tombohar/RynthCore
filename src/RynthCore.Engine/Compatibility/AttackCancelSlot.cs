// ============================================================================
//  RynthCore.Engine - Compatibility/AttackCancelSlot.cs
//
//  A plugin's CancelAttack, waiting for AC's main thread.
//
//  It used to wait in the action ring, behind whatever was queued before it and through a
//  world transition. The server repeats a bow's shot by itself until the cancel arrives, so
//  every wait was more shots: 7.8 s of them at a wall after a short teleport (the wall test
//  on the local server, 2026-12-24: RynthAi asked 62 ms after the move, four arrows met the
//  wall before the cancel left). An attack queued before the cancel still went out first, too:
//  a raw attack request waits for the swing in progress, over a second at times, so it left
//  long after the plugin had seen the wall.
//
//  Now the cancel has its own slot. The drain sends it first, whatever holds the ring: it is a
//  bare message to the server (CM_Combat::Event_CancelAttack packs 0x1B7 and sends it; the
//  client does the same from its own power bar at any moment) and touches no world object. And
//  it takes back the attack requests queued before it (Withdrawn): they are never sent, which
//  is what "attack, then cancel" comes to. Those queued after it stand.
//
//  Pure: no engine state. Compiled into tools\EngineRobustnessTests.
// ============================================================================

using System.Threading;

namespace RynthCore.Engine.Compatibility;

internal sealed class AttackCancelSlot
{
    private readonly object _lock = new();
    private int _generation;
    private bool _pending;
    private long _at;
    private int _epoch;

    /// <summary>Stamped on each attack request as it is queued (any thread).</summary>
    public int Generation => Volatile.Read(ref _generation);

    /// <summary>Any thread: a cancel to send. One already waiting is enough for both (its time is kept).</summary>
    public void Request(long nowMs, int loginEpoch)
    {
        lock (_lock)
        {
            _generation++;
            if (_pending && _epoch == loginEpoch) return;
            _pending = true;
            _at = nowMs;
            _epoch = loginEpoch;
        }
    }

    /// <summary>A cancel sent straight from AC's main thread: the requests queued before it go too.</summary>
    public void WithdrawQueued()
    {
        lock (_lock) _generation++;
    }

    /// <summary>The drain: true when a cancel is to be sent now. One from an earlier login is forgotten.</summary>
    public bool Take(long nowMs, int loginEpoch, out long ageMs)
    {
        ageMs = 0;
        if (!Volatile.Read(ref _pending)) return false;
        lock (_lock)
        {
            if (!_pending) return false;
            _pending = false;
            ageMs = nowMs - _at;
            return _epoch == loginEpoch;
        }
    }

    /// <summary>An attack request queued under <paramref name="generation"/>: cancelled since, so not to be sent.</summary>
    public bool Withdrawn(int generation) => generation != Generation;
}
