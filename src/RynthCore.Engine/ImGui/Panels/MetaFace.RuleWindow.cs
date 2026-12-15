// ============================================================================
//  RynthCore.Engine - ImGui/Panels/MetaFace.RuleWindow.cs
//  The Edit Meta Rule window (2026-12-12): the Meta panel's rule editor on
//  its own, in a window of its own. The Classic look's Meta tab opens it on a
//  rule (a row click) or on a new rule in the current state (New Rule), in
//  place of the Classic Meta Rule window, which it retires.
//
//  It is a second MetaFace that only ever shows the editor (RuleOnly): the
//  same State, Name, Conditions and Actions with All / Any / Not groups, the
//  same saving (0.75 s after the last change, at once on Close or when the
//  window shuts) and the same Delete rule. Back becomes Close; whenever the
//  editor ends (Close, Delete rule, Discard, another meta loaded) the window
//  shuts. The Meta panel itself is untouched and can be open beside it.
//  AC's render thread only.
// ============================================================================

using System.Numerics;
using RynthCore.Engine.UI.Data;

namespace RynthCore.Engine.ImGuiBackend.Panels;

internal sealed partial class MetaFace
{
    public const string RuleTitle = "Edit Meta Rule";

    /// <summary>This face is the Edit Meta Rule window: the rule editor only.</summary>
    private bool RuleOnly { get; init; }

    private static MetaFace? _ruleWindow;                 // the window's face, once made
    private static (int Index, MetaRuleDto Rule)? _ruleAsked;   // a rule to open at the window's next frame

    public static void RegisterRuleWindow() => ImGuiPanelHost.Register(RuleTitle,
        new PanelSpec(new Vector2(480, 420), new Vector2(380, 280), EdgeToEdge: true, GripInBody: true, OpenCentered: true),
        () => _ruleWindow = new MetaFace { RuleOnly = true });

    /// <summary>Opens the window on rule <paramref name="index"/> (as it is in <paramref name="rule"/>).</summary>
    public static void EditInWindow(int index, MetaRuleDto rule) => AskWindow(index, rule.Clone());

    /// <summary>Opens the window on a new rule in <paramref name="state"/>; it is added once it is filled in
    /// (or on Close), as the Meta panel's New Rule does.</summary>
    public static void NewInWindow(string state) =>
        AskWindow(-1, new MetaRuleDto { State = string.IsNullOrEmpty(state) ? "Default" : state, Action = 1 });

    private static void AskWindow(int index, MetaRuleDto rule)
    {
        _ruleAsked = (index, rule);
        if (!ImGuiPanelHost.IsOpen(RuleTitle)) ImGuiPanelHost.Open(RuleTitle);
        // Above the dashboard the click came from (where they overlap, clicks would go to it).
        ImGuiPanelHost.BringToFront(RuleTitle);
    }

    /// <summary>
    /// Shuts the window without saving (the rule open in it was deleted elsewhere: a save after that
    /// would land on whatever rule took its place).
    /// </summary>
    public static void CloseWindowUnsaved()
    {
        _ruleAsked = null;
        if (_ruleWindow is { } f)
        {
            f._autosave.Clear();
            f.CancelNaming();
            f._view = View.List;
        }
        if (ImGuiPanelHost.IsOpen(RuleTitle)) ImGuiPanelHost.Close(RuleTitle);
    }

    /// <summary>The rule the window is open on, for the Meta tab's highlight (-1: closed, or a rule not added yet).</summary>
    public static int WindowRuleIndex
    {
        get
        {
            if (_ruleWindow is not { } f || f._view != View.Editor || f._editIndex < 0 || !ImGuiPanelHost.IsOpen(RuleTitle)) return -1;
            // The tab may have moved rules since: find it again by what was last saved.
            return f._lastSaved != null ? MetaRuleEdit.Locate(f._data.Rules, f._lastSaved, f._editIndex) : f._editIndex;
        }
    }

    /// <summary>The window's part of Draw, before anything is drawn: false when there is nothing to show.</summary>
    private bool RuleWindowFrame()
    {
        if (_ruleAsked is { } asked)
        {
            _ruleAsked = null;
            OpenEditor(asked.Index, asked.Rule);
        }
        if (_view == View.Editor) return true;
        // Nothing open (the window came back with the saved layout) or the editor ended.
        if (ImGuiPanelHost.IsOpen(RuleTitle)) ImGuiPanelHost.Close(RuleTitle);
        return false;
    }
}
