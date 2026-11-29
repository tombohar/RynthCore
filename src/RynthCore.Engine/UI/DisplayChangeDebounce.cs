// ============================================================================
//  RynthCore.Engine - UI/DisplayChangeDebounce.cs
//  When a burst of display-layout messages is over (2026-11-27, a monitor
//  unplugged while the game ran). Windows sends WM_DISPLAYCHANGE, a work-area
//  WM_SETTINGCHANGE and sometimes WM_DPICHANGED several times for one monitor
//  added or removed, and moves or resizes windows in between. The engine looks
//  at the game window and the pop-outs once, after the messages have been quiet
//  for QuietMs (at most MaxWaitMs after the first), and treats window moves the
//  OS makes meanwhile, and for GraceMs after that look, as the display change's
//  (never saved as a pop-out's spot: DisplayLayoutWatch.Settling).
//  Pure (a clock passed in, no Win32): tools/EngineSettingsTests. One instance,
//  used under DisplayLayoutWatch's lock.
// ============================================================================

namespace RynthCore.Engine.UI;

internal sealed class DisplayChangeDebounce
{
    /// <summary>No display message for this long: the burst is over.</summary>
    public const long QuietMs = 1500;

    /// <summary>A burst that keeps going is looked at anyway this long after its first message.</summary>
    public const long MaxWaitMs = 8000;

    /// <summary>After the look, OS moves still count as the display change's for this long.</summary>
    public const long GraceMs = 3000;

    private bool _pending;
    private long _firstMs, _lastMs, _lookedAtMs;
    private int _count;

    /// <summary>A burst is waiting to be looked at.</summary>
    public bool Pending => _pending;

    /// <summary>A display message arrived at <paramref name="nowMs"/>.</summary>
    public void Note(long nowMs)
    {
        if (!_pending)
        {
            _pending = true;
            _firstMs = nowMs;
            _count = 0;
        }
        _lastMs = nowMs;
        _count++;
    }

    /// <summary>
    /// True once, when the burst is over (quiet for <see cref="QuietMs"/>, or <see cref="MaxWaitMs"/> since its
    /// first message): <paramref name="burstStartMs"/> is its first message, <paramref name="count"/> how many.
    /// </summary>
    public bool TakeDue(long nowMs, out long burstStartMs, out int count)
    {
        burstStartMs = _firstMs;
        count = _count;
        if (!_pending) return false;
        if (nowMs - _lastMs < QuietMs && nowMs - _firstMs < MaxWaitMs) return false;
        _pending = false;
        _lookedAtMs = nowMs;
        return true;
    }

    /// <summary>The look ran at <paramref name="nowMs"/> (it may run a little after <see cref="TakeDue"/>): the grace starts again.</summary>
    public void Looked(long nowMs) => _lookedAtMs = nowMs;

    /// <summary>
    /// Inside a display change: a burst is pending, or it was looked at less than <see cref="GraceMs"/> ago.
    /// A window move the OS makes now belongs to the display change.
    /// </summary>
    public bool Settling(long nowMs) => _pending || (_lookedAtMs != 0 && nowMs - _lookedAtMs < GraceMs);
}
