// =============================================================================
//  RynthCore.Engine - D3D9/GameViewFitPolicy.cs
//  The rules for GameViewFit: when AC's 3D view counts as stuck smaller than the
//  frame it draws in, when to fit it, and the one-line layout that does it.
//  No AC, no D3D: tools/GameViewFitTests compiles this file in.
// =============================================================================

namespace RynthCore.Engine.D3D9;

/// <summary>
/// AC keeps a screen layout per character. Its <c>&lt;SBOX&gt;</c> entry sizes the 3D view. When the
/// display mode drops (another client going exclusive full screen at 800x600), AC shrinks the
/// 3D view with it, never grows it back, and the small size is saved with the character: every
/// later login draws the world in an 800x600 corner of a 1920x1080 window, black around it
/// (2026-12-04). AC's own <c>@loadui &lt;name&gt;</c> reads <c>&lt;name&gt;.txt</c> from its
/// UserPreferences folder and resizes each element the file names; one <c>&lt;SBOX&gt;</c> line at
/// the frame's size puts the 3D view back (tried by hand first, on the client that had it).
/// </summary>
internal static class GameViewFitPolicy
{
    /// <summary>Pixels the 3D view may fall short of the frame on a side before it counts.</summary>
    public const int SlackPx = 8;

    /// <summary>How long the view must stay short before a fit: past AC's own layout load at login.</summary>
    public const long HoldMs = 5_000;

    /// <summary>Between two tries for the same frame size.</summary>
    public const long RetryMs = 10_000;

    /// <summary>Tries in a row that leave the view short before giving up until the next login.</summary>
    public const int MaxTries = 3;

    /// <summary>The layout file's name for <c>@loadui</c>; AC refuses a name over 16 characters.</summary>
    public const string LayoutName = "rynthfit";

    /// <summary>
    /// True when AC's 3D view (the viewport at the end of its frame) starts at the frame's top-left
    /// corner and is smaller than the frame by more than <see cref="SlackPx"/> on a side. A view at
    /// another spot is not AC's 3D view (a paperdoll, a portrait), and a view bigger than the frame
    /// is not one we can fit.
    /// </summary>
    public static bool IsShort(int viewX, int viewY, int viewW, int viewH, int frameW, int frameH)
    {
        if (viewX != 0 || viewY != 0) return false;
        if (viewW <= 0 || viewH <= 0) return false;
        if (frameW < 640 || frameH < 480) return false;
        if (viewW > frameW || viewH > frameH) return false;
        return frameW - viewW > SlackPx || frameH - viewH > SlackPx;
    }

    /// <summary>The layout file's text: only the 3D view, so every panel keeps its place.</summary>
    public static string LayoutText(int frameW, int frameH) =>
        $"<SBOX> X:0 Y: 0 W: {frameW} H: {frameH}\r\n";

    /// <summary>The chat line that loads it.</summary>
    public static string Command => "@loadui " + LayoutName;

    public enum Step { Wait, Fit, GiveUp }

    /// <summary>What one client remembers between samples.</summary>
    public sealed class State
    {
        public long ShortSinceMs = -1;
        public int FrameW, FrameH;
        public int Tries;
        public long LastTryMs;
        public bool GaveUp;

        public void Reset()
        {
            ShortSinceMs = -1;
            FrameW = FrameH = 0;
            Tries = 0;
            LastTryMs = 0;
            GaveUp = false;
        }
    }

    /// <summary>
    /// One sample. <paramref name="inWorld"/> false (logged out, at character select) forgets
    /// everything; <paramref name="busy"/> (portal space, a world transition) only restarts the
    /// wait. A view that is no longer short ends a run of tries, so a later drop is fitted again.
    /// </summary>
    public static Step Next(State s, long nowMs, bool inWorld, bool busy, bool isShort, int frameW, int frameH)
    {
        if (!inWorld)
        {
            s.Reset();
            return Step.Wait;
        }
        if (busy)
        {
            s.ShortSinceMs = -1;
            return Step.Wait;
        }
        if (!isShort)
        {
            s.ShortSinceMs = -1;
            s.Tries = 0;
            s.GaveUp = false;
            return Step.Wait;
        }
        if (frameW != s.FrameW || frameH != s.FrameH)
        {
            // A new frame size (a Reset): AC may size its view to it by itself, so the wait starts over.
            s.FrameW = frameW;
            s.FrameH = frameH;
            s.Tries = 0;
            s.GaveUp = false;
            s.ShortSinceMs = nowMs;
            return Step.Wait;
        }
        if (s.GaveUp) return Step.Wait;
        if (s.ShortSinceMs < 0)
        {
            s.ShortSinceMs = nowMs;
            return Step.Wait;
        }
        if (nowMs - s.ShortSinceMs < HoldMs) return Step.Wait;
        if (s.Tries > 0 && nowMs - s.LastTryMs < RetryMs) return Step.Wait;
        if (s.Tries >= MaxTries)
        {
            s.GaveUp = true;
            return Step.GiveUp;
        }
        s.Tries++;
        s.LastTryMs = nowMs;
        return Step.Fit;
    }
}
