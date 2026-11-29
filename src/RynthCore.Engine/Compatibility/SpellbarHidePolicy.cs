// ============================================================================
//  RynthCore.Engine - Compatibility/SpellbarHidePolicy.cs
//
//  Pure decision for "Hide retail spell bar" (RetailSpellbarHooks), one AC
//  combat panel window and one frame at a time. No AC memory here;
//  tools\SpellBarTests runs it offline.
//
//  AC's spell bar is the spellcasting panel (gmSpellcastingUI) inside the
//  floaty combat panel window (gmFloatyCombatPanelUI, element class
//  0x10000054), which also holds the melee / missile combat panel. AC opens a
//  panel there as gmPanelUI::RecvNotice_SetPanelVisibility does (0x004BD380):
//  the panel and the window SetVisible(1), the panel becomes the window's
//  current one (+0x608); closing the current one hides it, clears current and
//  hides the window. So the window shows the spell bar when its current panel
//  is the spellcasting one and that panel's own visible flag is set.
//
//  Hidden is the window (as the toolbar's floaty window is), only while it
//  shows the spell bar; the melee / missile panel in the same window is never
//  hidden. Shown again is only a window RynthCore hid that AC still has a
//  panel open in (the option went off, "edit in AC's bar", or AC switched it
//  to the combat panel); one AC closed meanwhile stays closed.
// ============================================================================

namespace RynthCore.Engine.Compatibility;

internal enum SpellbarStep
{
    /// <summary>Leave the window as it is.</summary>
    None = 0,
    /// <summary>Hide the window (AC shows the spell bar in it) and remember RynthCore hid it.</summary>
    Hide = 1,
    /// <summary>Show the window again (RynthCore hid it, AC still has a panel open in it) and forget it.</summary>
    Show = 2,
    /// <summary>Forget that RynthCore hid it (AC showed it itself, or closed what was in it).</summary>
    Forget = 3,
}

internal static class SpellbarHidePolicy
{
    /// <param name="wantHidden">Hide retail spell bar is on and the player isn't editing in AC's bar.</param>
    /// <param name="windowVisible">The combat panel window's own visible flag.</param>
    /// <param name="currentIsSpellbar">The window's current panel is the spellcasting one.</param>
    /// <param name="currentShown">The window has a current panel and its own visible flag is set (AC has it open).</param>
    /// <param name="hiddenByUs">RynthCore hid this window and hasn't shown it again.</param>
    public static SpellbarStep Decide(bool wantHidden, bool windowVisible, bool currentIsSpellbar, bool currentShown, bool hiddenByUs)
    {
        bool spellbarOpen = currentIsSpellbar && currentShown;
        if (wantHidden && spellbarOpen)
            return windowVisible ? SpellbarStep.Hide : SpellbarStep.None;
        if (!hiddenByUs) return SpellbarStep.None;
        if (windowVisible) return SpellbarStep.Forget;
        return currentShown ? SpellbarStep.Show : SpellbarStep.Forget;
    }
}
