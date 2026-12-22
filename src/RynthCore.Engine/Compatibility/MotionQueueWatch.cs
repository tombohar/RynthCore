using System.Globalization;

namespace RynthCore.Engine.Compatibility;

/// <summary>
/// When to log the character's motion queues: "swinging at air, tiny hops, can't move"
/// (R-20261123-152528-b02d, R-20261209-002250-6372, R-20261211-215744-dd10, R-20261217-232733-5ad9,
/// R-20261218-011508-8d24). No game reads here; AcMainThreadQueue looks and logs.
///
/// The client keeps two lists. CMotionInterp's pending motions (what motions_pending asks) and
/// MotionTableManager's pending animations get an entry each for every motion taken, and a finished
/// animation takes the first entry off both. So:
///  - both lengths equal and falling, actions among them: swings (or casts) still being played.
///    The frame rate says how fast; a swing at speed 4.2 should not play at a speed-1 rate.
///  - more motions than animations: entries nothing will take off (StopCompletely and
///    enter_default_state add one even when the animation side took none).
///  - both equal and not falling, the counter still: the animation itself is not advancing.
/// </summary>
internal sealed class MotionQueueWatch
{
    public enum Say { Nothing, Busy, Emptied }

    public const long BusyMsMin = 5_000;      // busy this long, and
    public const long NoSwingMsMin = 2_500;   // no attack in progress this long: worth a line
    public const long EveryMs = 5_000;        // then one every 5 s,
    public const long EveryLaterMs = 30_000;  // and every 30 s once it has gone on for
    public const long LaterAfterMs = 120_000; // two minutes

    private long _busySince = -1;
    private long _swingAt = -1;
    private long _nextLine;
    private bool _said;

    public long BusyMs(long now) => _busySince < 0 ? 0 : now - _busySince;
    public long NoSwingMs(long now) => _busySince < 0 ? 0 : now - (_swingAt < 0 ? _busySince : _swingAt);

    /// <summary>How long the last busy spell lasted.</summary>
    public long LastBusyMs { get; private set; }

    public void Reset()
    {
        _busySince = -1;
        _swingAt = -1;
        _said = false;
    }

    public Say Look(bool busy, bool swinging, long now)
    {
        if (!busy)
        {
            bool said = _said;
            LastBusyMs = BusyMs(now);
            Reset();
            return said ? Say.Emptied : Say.Nothing;
        }
        if (_busySince < 0) _busySince = now;
        if (swinging) _swingAt = now;
        if (BusyMs(now) < BusyMsMin || NoSwingMs(now) < NoSwingMsMin) return Say.Nothing;
        if (_said && now < _nextLine) return Say.Nothing;
        _said = true;
        _nextLine = now + (BusyMs(now) >= LaterAfterMs ? EveryLaterMs : EveryMs);
        return Say.Busy;
    }

    public static string Describe(int motions, int motionActions, uint headMotion, int anims, int animActions, uint headAnim,
        uint groups, int counter, float framerate, uint forward, int jumpCharge, int cap)
    {
        CultureInfo inv = CultureInfo.InvariantCulture;
        string N(int n) => n > cap ? $"over {cap}" : n.ToString(inv);
        string fps = float.IsNaN(framerate) ? "nothing playing" : $"playing at {framerate.ToString("0.##", inv)} fps";
        return $"Queues: motions {N(motions)} ({motionActions} actions, first 0x{headMotion:X8}), " +
               $"animations {N(anims)} ({animActions} actions, first 0x{headAnim:X8}, {groups} to finish, counter {counter.ToString(inv)}), " +
               $"{fps}, forward 0x{forward:X8}, jump charge {jumpCharge.ToString(inv)}.";
    }
}
