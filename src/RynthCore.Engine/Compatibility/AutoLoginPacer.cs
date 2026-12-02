using System;

namespace RynthCore.Engine.Compatibility;

/// <summary>What the auto-login poll does on this tick at char-select.</summary>
internal enum AutoLoginStep
{
    /// <summary>Nothing this tick: the last attempt is still being answered, or its retry pause runs.</summary>
    Wait,
    /// <summary>Call CPlayerSystem::LogOnCharacter (on AC's main thread).</summary>
    CallLogOn,
    /// <summary>Double-click the character's row in AC's own list, the path a player uses.</summary>
    Click,
}

/// <summary>
/// Paces auto-login at char-select by what each attempt did. Pure (no AC calls, no clock of
/// its own) so Tools\AutoLoginTests can drive it.
///
/// Why (2026-12-01, from GitHub RynthCore PR 5 by Raajik, re-done here): LogOnCharacter
/// returns 0 even when the login goes through, so the old poll counted every call as a
/// failure. It called again every 600 ms for as long as char-select was up, and every
/// fourth "failure" it also double-clicked the list (pulling the window to the front)
/// at a row worked out wrongly. Reading the PC's logs: 36 of 39 auto-logins went in on
/// the first call; the other 3 showed World for ~110 ms and dropped back to char-select
/// 3-4 times (no client logoff call: the server turning the login down, most likely
/// while it still closed the last session) before one stuck. On Wine the report saw the
/// same drop-back repeat thousands of times; clicking the list instead fixed it there.
///
/// So each attempt is judged by its outcome, not the return value:
///  * turned down (the World screen was entered and we're back at char-select): try again
///    after a pause that doubles, 0.6 s up to 10 s. From the 5th turn-down on, every other
///    try is a click instead (the PR's fix, for the case that keeps bouncing).
///  * nothing happened (no screen change): wait 5 s for an answer, then call again; after
///    2 calls with no effect, click.
/// The caller records an attempt only when it actually ran (the call reached AC, or the
/// click was posted); one that didn't run is simply tried again on the next tick.
/// </summary>
internal sealed class AutoLoginPacer
{
    public const int SilentWaitMs = 5_000;
    public const int TurnedDownRetryFirstMs = 600;
    public const int TurnedDownRetryMaxMs = 10_000;
    public const int ClickAfterTurnDowns = 5;
    public const int ClickAfterSilentCalls = 2;

    /// <summary>The World screen counts as reached once it has been up this long (or AC
    /// reported LoginComplete): a turned-down login shows it for ~100 ms.</summary>
    public const int WorldSettleMs = 1_500;

    // Character list geometry on AC's char-select screen (client pixels, fixed layout;
    // ThwargFilter's LoginCharacterTools uses the same box). The box is a fixed grid of
    // 12 rows however many characters the account has: a click at y=249 picks the second
    // drawn character (row 1's centre only for 12 rows), while dividing the box by the
    // character count aimed at empty rows (PR 5's measurements).
    public const int CharacterListX = 121;
    public const int CharacterListTop = 209;
    public const int CharacterListBottom = 532;
    public const int CharacterListRows = 12;

    private AutoLoginStep _last = AutoLoginStep.Wait;   // Wait = nothing tried yet
    private long _lastAtMs;
    private int _worldEntriesAtLast;
    private long _backAtMs = -1;   // first tick we saw char-select again after the last attempt reached World
    private int _turnDowns;
    private int _silent;

    /// <summary>Attempts recorded since the last Reset.</summary>
    public int Attempts { get; private set; }
    /// <summary>Attempts the server turned down (World entered, back at char-select).</summary>
    public int TurnDowns => _turnDowns;
    /// <summary>The last recorded attempt, or Wait when none.</summary>
    public AutoLoginStep Last => _last;

    /// <summary>
    /// Called at char-select. <paramref name="worldEntries"/> is UiFlowHooks.WorldEntries;
    /// <paramref name="canClick"/> is false when the character's row isn't known.
    /// </summary>
    public AutoLoginStep Next(long nowMs, int worldEntries, bool canClick)
    {
        if (_last == AutoLoginStep.Wait)
            return AutoLoginStep.CallLogOn;

        if (worldEntries != _worldEntriesAtLast)
        {
            // The last attempt reached World and we're at char-select again: turned down.
            if (_backAtMs < 0)
                _backAtMs = nowMs;
            int turnDowns = _turnDowns + 1;
            if (nowMs - _backAtMs < TurnedDownRetryMs(turnDowns))
                return AutoLoginStep.Wait;
            return canClick && turnDowns >= ClickAfterTurnDowns && _last != AutoLoginStep.Click
                ? AutoLoginStep.Click
                : AutoLoginStep.CallLogOn;
        }

        if (nowMs - _lastAtMs < SilentWaitMs)
            return AutoLoginStep.Wait;

        // No screen change at all since the last attempt.
        int silent = _silent + 1;
        return canClick && _last == AutoLoginStep.CallLogOn && silent >= ClickAfterSilentCalls
            ? AutoLoginStep.Click
            : AutoLoginStep.CallLogOn;
    }

    /// <summary>Records an attempt that actually ran, judging the one before it.</summary>
    public void Record(AutoLoginStep step, long nowMs, int worldEntries)
    {
        if (step == AutoLoginStep.Wait)
            return;

        if (_last != AutoLoginStep.Wait)
        {
            if (worldEntries != _worldEntriesAtLast)
            {
                _turnDowns++;
                _silent = 0;
            }
            else
            {
                _silent++;
            }
        }

        _last = step;
        _lastAtMs = nowMs;
        _worldEntriesAtLast = worldEntries;
        _backAtMs = -1;
        Attempts++;
    }

    /// <summary>Back to a fresh char-select (after a bounce out of the world).</summary>
    public void Reset()
    {
        _last = AutoLoginStep.Wait;
        _lastAtMs = 0;
        _worldEntriesAtLast = 0;
        _backAtMs = -1;
        _turnDowns = 0;
        _silent = 0;
        Attempts = 0;
    }

    /// <summary>Pause before the next try after the n-th turn-down (n from 1): 0.6, 1.2, 2.4, 4.8, 9.6, then 10 s.</summary>
    public static int TurnedDownRetryMs(int turnDowns)
    {
        if (turnDowns <= 1)
            return TurnedDownRetryFirstMs;
        long ms = (long)TurnedDownRetryFirstMs << Math.Min(turnDowns - 1, 20);
        return (int)Math.Min(ms, TurnedDownRetryMaxMs);
    }

    /// <summary>
    /// True once the client is really in the world: LoginComplete seen, or the World screen
    /// up for WorldSettleMs. <paramref name="lastScreenChangeMs"/> 0 = no screen tracking
    /// (UiFlowHooks never saw a change): the World mode alone counts, as before.
    /// </summary>
    public static bool IsSettledInWorld(bool loginComplete, bool worldMode, long nowMs, long lastScreenChangeMs)
    {
        if (loginComplete)
            return true;
        if (!worldMode)
            return false;
        return lastScreenChangeMs == 0 || nowMs - lastScreenChangeMs >= WorldSettleMs;
    }

    /// <summary>Client y of the centre of drawn row <paramref name="drawnRow"/> (0 = first character).</summary>
    public static int CharacterRowY(int drawnRow)
    {
        float rowHeight = (CharacterListBottom - CharacterListTop) / (float)CharacterListRows;
        return (int)(CharacterListTop + rowHeight / 2.0f + rowHeight * drawnRow);
    }

    /// <summary>A row the click can hit: inside the 12-row box.</summary>
    public static bool IsClickableRow(int drawnRow) => drawnRow >= 0 && drawnRow < CharacterListRows;
}
