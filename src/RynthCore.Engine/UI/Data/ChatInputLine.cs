// ============================================================================
//  RynthCore.Engine - UI/Data/ChatInputLine.cs
//  RynthChat's input line and its edits: a caret and a selected range, edited
//  as a Windows text box edits one. Ctrl+A selects the whole line (report
//  R-20261127-191107-edb8; AC's own chat box does it). Shift with the caret
//  keys selects part of it, Ctrl moves by word, and typing, Backspace, Delete,
//  paste and cut act on the range (report R-20261208-173730-db55).
//  Pure (tools\ChatInputTests compiles it in).
// ============================================================================

using System;

namespace RynthCore.Engine.UI.Data;

/// <summary>
/// The input line. <see cref="Anchor"/> is the fixed end of the selection and
/// <see cref="Cursor"/> the moving end (the caret); -1, or the caret's own index, means nothing
/// is selected. Every edit returns the anchor as -1 when the range is empty, so two lines that
/// look the same compare equal.
/// </summary>
internal readonly record struct ChatInputLine(string Text, int Cursor, int Anchor = -1)
{
    public static readonly ChatInputLine Empty = new("", 0);

    private int Caret => Math.Clamp(Cursor, 0, Text.Length);
    private int AnchorAt => Anchor < 0 ? Caret : Math.Clamp(Anchor, 0, Text.Length);

    /// <summary>True while some text is selected (an empty line has nothing to select).</summary>
    public bool HasSelection => AnchorAt != Caret;

    /// <summary>The selection's left edge (the caret when nothing is selected).</summary>
    public int SelectionStart => Math.Min(AnchorAt, Caret);

    /// <summary>The selection's right edge, exclusive (the caret when nothing is selected).</summary>
    public int SelectionEnd => Math.Max(AnchorAt, Caret);

    /// <summary>The selected text, or "" with nothing selected.</summary>
    public string SelectedText => Text[SelectionStart..SelectionEnd];

    /// <summary>What Ctrl+C copies: the selected text, or all of the line with nothing selected.</summary>
    public string CopyText => HasSelection ? SelectedText : Text;

    /// <summary>A line with the anchor dropped when it marks no range.</summary>
    private static ChatInputLine Make(string text, int cursor, int anchor) =>
        new(text, cursor, anchor < 0 || anchor == cursor ? -1 : anchor);

    /// <summary>The line with the selected range replaced by <paramref name="insert"/>, caret after it.</summary>
    private ChatInputLine Replace(int start, int end, string insert) =>
        Make(Text[..start] + insert + Text[end..], start + insert.Length, -1);

    // ── Selection ─────────────────────────────────────────────────────────

    public ChatInputLine SelectAll() => Make(Text, Text.Length, 0);

    /// <summary>
    /// The caret moved to <paramref name="target"/>: with Shift the selection runs from the
    /// existing anchor (or the old caret) to it; without, nothing is selected.
    /// </summary>
    private ChatInputLine MoveTo(int target, bool shift) =>
        Make(Text, target, shift ? AnchorAt : -1);

    /// <summary>
    /// Left one character, or with Ctrl to the start of the word before the caret. A selection
    /// with a plain Left (no Shift, no Ctrl) collapses to its left edge, as in a text box.
    /// </summary>
    public ChatInputLine Left(bool shift = false, bool ctrl = false)
    {
        if (!shift && !ctrl && HasSelection) return Make(Text, SelectionStart, -1);
        return MoveTo(ctrl ? WordLeft(Text, Caret) : Math.Max(0, Caret - 1), shift);
    }

    /// <summary>Right one character, or with Ctrl to the start of the next word; see <see cref="Left"/>.</summary>
    public ChatInputLine Right(bool shift = false, bool ctrl = false)
    {
        if (!shift && !ctrl && HasSelection) return Make(Text, SelectionEnd, -1);
        return MoveTo(ctrl ? WordRight(Text, Caret) : Math.Min(Text.Length, Caret + 1), shift);
    }

    public ChatInputLine Home(bool shift = false) => MoveTo(0, shift);
    public ChatInputLine End(bool shift = false) => MoveTo(Text.Length, shift);

    // ── Edits ─────────────────────────────────────────────────────────────

    public ChatInputLine Type(char c) => Replace(SelectionStart, SelectionEnd, c.ToString());

    /// <summary>Deletes the selection, else the character (Ctrl: the word) before the caret.</summary>
    public ChatInputLine Backspace(bool ctrl = false)
    {
        if (HasSelection) return Replace(SelectionStart, SelectionEnd, "");
        int k = Caret;
        int from = ctrl ? WordLeft(Text, k) : Math.Max(0, k - 1);
        return Replace(from, k, "");
    }

    /// <summary>Deletes the selection, else the character (Ctrl: up to the next word) after the caret.</summary>
    public ChatInputLine Delete(bool ctrl = false)
    {
        if (HasSelection) return Replace(SelectionStart, SelectionEnd, "");
        int k = Caret;
        int to = ctrl ? WordRight(Text, k) : Math.Min(Text.Length, k + 1);
        return Replace(k, to, "");
    }

    /// <summary>
    /// The clipboard text at the caret, or in place of the selection. Nothing to paste
    /// (an empty or non-text clipboard) changes nothing: the selection stays.
    /// </summary>
    public ChatInputLine Paste(string? clip)
    {
        if (ChatInputPaste.Clean(clip).Length == 0) return this;
        string rest = Text[..SelectionStart] + Text[SelectionEnd..];
        string text = ChatInputPaste.Insert(rest, SelectionStart, clip, out int cursor);
        return Make(text, cursor, -1);
    }

    /// <summary>
    /// Ctrl+X: the selection goes to <paramref name="clip"/> and out of the line; with nothing
    /// selected all of the line does (as before ranges existed).
    /// </summary>
    public ChatInputLine Cut(out string clip)
    {
        clip = CopyText;
        return HasSelection ? Replace(SelectionStart, SelectionEnd, "") : Empty;
    }

    // ── Word boundaries (Windows-like) ────────────────────────────────────

    private enum CharKind { Space, Word, Punct }

    private static CharKind Kind(char c) =>
        char.IsWhiteSpace(c) ? CharKind.Space
        : char.IsLetterOrDigit(c) || c == '_' || c == '\'' ? CharKind.Word
        : CharKind.Punct;

    /// <summary>
    /// Ctrl+Left's stop: back over any spaces, then over the run of word characters (or of
    /// punctuation) before them. "say hello|" goes to "say |hello".
    /// </summary>
    public static int WordLeft(string text, int k)
    {
        int i = Math.Clamp(k, 0, text.Length);
        while (i > 0 && Kind(text[i - 1]) == CharKind.Space) i--;
        if (i == 0) return 0;
        CharKind run = Kind(text[i - 1]);
        while (i > 0 && Kind(text[i - 1]) == run) i--;
        return i;
    }

    /// <summary>
    /// Ctrl+Right's stop: past the run the caret is in (word characters or punctuation),
    /// then past the spaces after it, to the start of the next word. "|say hello" goes to
    /// "say |hello".
    /// </summary>
    public static int WordRight(string text, int k)
    {
        int i = Math.Clamp(k, 0, text.Length), n = text.Length;
        if (i < n && Kind(text[i]) != CharKind.Space)
        {
            CharKind run = Kind(text[i]);
            while (i < n && Kind(text[i]) == run) i++;
        }
        while (i < n && Kind(text[i]) == CharKind.Space) i++;
        return i;
    }
}
