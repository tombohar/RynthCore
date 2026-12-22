namespace RynthCore.Engine.Compatibility;

/// <summary>
/// Whether a queued attack request is held back (dropped; the bot asks again) because the character
/// still has a swing or cast to play. The client queues every action motion with no limit and never
/// merges them, so asking for more while one is pending is how the queue grows ("swinging at air,
/// tiny jumps": see <see cref="GestureDeferRule"/>). No game reads here.
///
/// After <see cref="MaxHoldMs"/> of holding with the queue never seen without one, one request goes
/// through, so a queue that has stopped moving cannot end attacking for good.
/// </summary>
internal sealed class SwingHoldRule
{
    public const long MaxHoldMs = 5_000;

    private long _since = -1;

    public bool Hold(int pendingActions, long now)
    {
        if (pendingActions <= 0)
        {
            _since = -1;
            return false;
        }
        if (_since < 0) _since = now;
        if (now - _since < MaxHoldMs) return true;
        _since = now;
        return false;
    }

    /// <summary>The motion list was seen empty between two requests: the next hold starts its own time.</summary>
    public void Emptied() => _since = -1;
}
