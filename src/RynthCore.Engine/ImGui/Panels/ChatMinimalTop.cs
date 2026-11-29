// ============================================================================
//  RynthCore.Engine - ImGui/Panels/ChatMinimalTop.cs
//  A chat window's top in Minimal mode (2026-11-28; UI/Data/ChatMinimal.cs has
//  the pure part): one per chat face (ChatFace, ChatWindowFace). Each frame the
//  panel host asks the face whether its top hides (IImGuiPanel.HideTop, before
//  the panel is drawn); the face answers with Evaluate and then draws without
//  its top row, keeping the row's room so the lines stay where they are, and
//  tells this where its lines begin (NoteLines). Docked, the mouse over that
//  empty top goes through to the game (the face's ClickThrough). Popped out,
//  nothing is painted there, so the desktop lets the mouse through by itself.
//  AC's thread (the panel host's frames, docked or popped out).
// ============================================================================

using System.Numerics;
using ImGuiNET;
using RynthCore.Engine.UI.Data;

namespace RynthCore.Engine.ImGuiBackend.Panels;

internal sealed class ChatMinimalTop
{
    private readonly string _key;
    private bool _shown = true;
    private bool _through;
    private float _left, _right, _linesTop = float.NaN;

    public ChatMinimalTop(string key) => _key = key;

    /// <summary>This frame's answer (<see cref="Evaluate"/>): the top is hidden. The face's Draw reads it.</summary>
    public bool Hidden { get; private set; }

    /// <summary>Docked, top hidden: the mouse is over the empty top, so the window lets the click through.</summary>
    public bool ClickThrough => _through;

    /// <summary>
    /// Once per frame, for the host (IImGuiPanel.HideTop): whether the top hides this frame. With
    /// Minimal mode off it never does; on, it shows while Ctrl is held and while it is still in use
    /// after Ctrl is let go (a button held, a menu open, a box being typed in).
    /// </summary>
    public bool Evaluate()
    {
        if (!ChatModel.IsMinimal(_key))
        {
            _shown = true;
            Hidden = _through = false;
            return false;
        }
        ImGuiIOPtr io = ImGuiNET.ImGui.GetIO();
        bool held = ImGuiNET.ImGui.IsAnyMouseDown();
        bool busy = held || ImGuiNET.ImGui.IsAnyItemActive()
            || ImGuiNET.ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopupId | ImGuiPopupFlags.AnyPopupLevel);
        _shown = ChatMinimal.TopShown(minimal: true, io.KeyCtrl, _shown, busy);
        Hidden = !_shown;
        // A press keeps what it began with (a drag off the lines up over the top stays the window's).
        if (!Hidden) _through = false;
        else if (!held)
        {
            Vector2 m = io.MousePos;
            _through = !ImGuiPopOuts.InPopOutFrame && ChatMinimal.OverHiddenTop(true, m.X, m.Y, _left, _right, _linesTop);
        }
        return Hidden;
    }

    /// <summary>The face's Draw: the window's left and right edges and where what it shows begins (screen px).</summary>
    public void NoteLines(float left, float right, float linesTop)
    {
        _left = left;
        _right = right;
        _linesTop = linesTop;
    }
}
