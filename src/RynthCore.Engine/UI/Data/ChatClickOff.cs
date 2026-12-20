// ============================================================================
//  RynthCore.Engine - UI/Data/ChatClickOff.cs
//  Clicking off RynthChat while typing in it ends typing, as clicking off a text
//  box does: the next keys go to the game again (a heal key in a fight). The
//  half-typed line stays, as after Escape.
//  A click that reaches the game ends it in Win32Backend's WndProc; this is the
//  rule for a click the RynthCore UI saw (EngineFrameController, after the panels
//  are drawn). Pure (tools\ChatInputTests compiles it in).
// ============================================================================

namespace RynthCore.Engine.UI.Data;

internal static class ChatClickOff
{
    /// <summary>
    /// Whether this frame's click ends chat typing. <paramref name="overUi"/>: the click is on a
    /// RynthCore window (io.WantCaptureMouse); <paramref name="overChat"/>: that window shows the
    /// chat's input line (a chat window or one of its popups: they keep typing, a click on the
    /// box even starts it); <paramref name="overNameplate"/>: a clickable monster nameplate, not a
    /// window. A click on neither is the game's, ended where it reaches AC.
    /// </summary>
    public static bool Ends(bool typing, bool clicked, bool overUi, bool overChat, bool overNameplate) =>
        typing && clicked && (overUi ? !overChat : overNameplate);
}
