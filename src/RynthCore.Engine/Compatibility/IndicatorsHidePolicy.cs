// ============================================================================
//  RynthCore.Engine - Compatibility/IndicatorsHidePolicy.cs
//
//  Pure decisions for "Hide retail indicators" (RetailIndicatorsHooks). No AC
//  memory here; tools\RetailIndicatorsTests runs them offline.
//
//  Which elements: AC's indicator strip is gmFloatyIndicatorsUI (element class
//  0x10000052), the movable window around gmIndicatorsUI (0x1000000A), as the
//  toolbar's gmFloatyToolbarUI is around gmToolbarUI. The floaty window is what
//  is hidden; an indicator strip inside one is never touched (AC opens and
//  closes the window, not its content). A docked strip (no floaty window around
//  it) is hidden itself, unless its parent is one of AC's panel containers:
//  hiding a container's panel makes the container close it with a panel notice
//  (gmPanelUI::ListenToElementMessage 0x004BD300), which would change AC's state.
//
//  When: hidden while the option is on and AC shows it; shown again once when
//  the option goes off, only what RynthCore hid and AC hasn't shown itself.
// ============================================================================

namespace RynthCore.Engine.Compatibility;

internal enum IndicatorsStep
{
    None = 0,
    /// <summary>Hide it and remember RynthCore hid it.</summary>
    Hide = 1,
    /// <summary>Show it again and forget it.</summary>
    Show = 2,
    /// <summary>Forget that RynthCore hid it (AC showed it again itself).</summary>
    Forget = 3,
}

internal static class IndicatorsHidePolicy
{
    public const int FloatyIndicatorsType = 0x10000052, IndicatorsType = 0x1000000A;

    /// <summary>AC's panel containers (AcPanels' hosts): a strip inside one is never hidden.</summary>
    public static bool IsPanelContainer(int type) =>
        type is 0x1000004F or 0x10000008 or 0x1000004E or 0x10000033 or 0x10000054;

    /// <summary>
    /// Whether an element of class <paramref name="type"/> is one to hide: the floaty window always; a docked
    /// strip only when no floaty window holds it and its parent isn't a panel container.
    /// </summary>
    public static bool IsTarget(int type, bool insideFloaty, int parentType) =>
        type == FloatyIndicatorsType
        || (type == IndicatorsType && !insideFloaty && !IsPanelContainer(parentType));

    public static IndicatorsStep Decide(bool wantHidden, bool visible, bool hiddenByUs)
    {
        if (wantHidden) return visible ? IndicatorsStep.Hide : IndicatorsStep.None;
        if (!hiddenByUs) return IndicatorsStep.None;
        return visible ? IndicatorsStep.Forget : IndicatorsStep.Show;
    }
}
