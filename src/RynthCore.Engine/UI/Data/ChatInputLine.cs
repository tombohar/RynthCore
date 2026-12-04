// ============================================================================
//  RynthCore.Engine - UI/Data/ChatInputLine.cs
//  RynthChat's input line and its edits: a caret, and after Ctrl+A all of the
//  line selected (report R-20261127-191107-edb8; AC's own chat box does it).
//  Pure (tools\ChatTellTests compiles it in).
// ============================================================================

using System;

namespace RynthCore.Engine.UI.Data;

/// <summary>
/// The input line. After <see cref="SelectAll"/> the whole line is selected: typing, Backspace,
/// Delete or a paste replaces all of it, and a caret key (Left, Right, Home, End) drops the
/// selection. Copy and cut always take the whole line, selected or not.
/// </summary>
internal readonly record struct ChatInputLine(string Text, int Cursor, bool AllSelected)
{
    public static readonly ChatInputLine Empty = new("", 0, false);

    /// <summary>True while there is selected text (an empty line has nothing to select).</summary>
    public bool HasSelection => AllSelected && Text.Length > 0;

    private int Caret => Math.Clamp(Cursor, 0, Text.Length);

    public ChatInputLine SelectAll() => new(Text, Text.Length, Text.Length > 0);

    public ChatInputLine Type(char c)
    {
        if (HasSelection) return new(c.ToString(), 1, false);
        int k = Caret;
        return new(Text[..k] + c + Text[k..], k + 1, false);
    }

    public ChatInputLine Backspace()
    {
        if (HasSelection) return Empty;
        int k = Caret;
        return k > 0 ? new(Text[..(k - 1)] + Text[k..], k - 1, false) : new(Text, k, false);
    }

    public ChatInputLine Delete()
    {
        if (HasSelection) return Empty;
        int k = Caret;
        return k < Text.Length ? new(Text[..k] + Text[(k + 1)..], k, false) : new(Text, k, false);
    }

    /// <summary>With the line selected, Left goes to its start and Right to its end, as in a text box.</summary>
    public ChatInputLine Left() => new(Text, HasSelection ? 0 : Math.Max(0, Caret - 1), false);
    public ChatInputLine Right() => new(Text, HasSelection ? Text.Length : Math.Min(Text.Length, Caret + 1), false);
    public ChatInputLine Home() => new(Text, 0, false);
    public ChatInputLine End() => new(Text, Text.Length, false);

    /// <summary>
    /// The clipboard text at the caret, or in place of the selected line. Nothing to paste
    /// (an empty or non-text clipboard) changes nothing: the selection stays.
    /// </summary>
    public ChatInputLine Paste(string? clip)
    {
        if (ChatInputPaste.Clean(clip).Length == 0) return this;
        ChatInputLine from = HasSelection ? Empty : this;
        string text = ChatInputPaste.Insert(from.Text, from.Caret, clip, out int cursor);
        return new(text, cursor, false);
    }
}
