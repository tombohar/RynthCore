using RynthCore.Engine.UI.Data;

namespace ChatInputTests;

/// <summary>
/// RynthChat's input line (ChatInputLine.cs) without AC: the caret keys with and without
/// Shift and Ctrl, Ctrl+A, and typing, Backspace, Delete, paste, copy and cut over a selected
/// range (report R-20261208-173730-db55; Ctrl+A is report R-20261127-191107-edb8).
/// Lines are written as text with '|' for the caret and '^' for the selection's anchor:
/// "ab^cd|e" is "abcde" with "cd" selected, the caret after it.
/// </summary>
internal static class Program
{
    private static int _checks, _failed;
    private static string _case = "";

    private static int Main()
    {
        PlainCaretKeys();
        ShiftSelects();
        CtrlByWord();
        WordBoundaries();
        CtrlShiftSelectsWords();
        HomeEnd();
        EditsOverRange();
        BackspaceDeleteWord();
        PasteOverRange();
        CopyCut();
        SelectAll();
        Edges();
        ClickOff();

        Console.WriteLine();
        Console.WriteLine($"{_checks - _failed}/{_checks} checks passed.");
        Console.WriteLine(_failed == 0 ? "ALL CHAT INPUT TESTS PASSED." : $"{_failed} FAILED.");
        return _failed == 0 ? 0 : 1;
    }

    // ── clicking off the chat while typing (ChatClickOff.cs) ───────────────

    private static void ClickOff()
    {
        Case("a click off the chat ends typing");
        // (typing, clicked, overUi, overChat, overNameplate)
        Check(ChatClickOff.Ends(true, true, true, false, false), "a click on another RynthCore window ends it");
        Check(!ChatClickOff.Ends(true, true, true, true, false), "a click on a chat window (or its popup) keeps it");
        Check(ChatClickOff.Ends(true, true, false, false, true), "a click on a monster nameplate ends it");
        Check(!ChatClickOff.Ends(true, true, true, true, true), "a chat window over a nameplate keeps it");
        Check(!ChatClickOff.Ends(true, true, false, false, false), "a click on the game is the WndProc's, not this rule's");
        Check(!ChatClickOff.Ends(true, false, true, false, true), "no click: typing goes on");
        Check(!ChatClickOff.Ends(false, true, true, false, true), "not typing: nothing to end");
    }

    // ── notation ────────────────────────────────────────────────────────────

    /// <summary>"ab^cd|e": the text without the marks, '|' the caret, '^' the anchor (none: -1).</summary>
    private static ChatInputLine L(string marked)
    {
        int caret = -1, anchor = -1;
        var text = new System.Text.StringBuilder();
        foreach (char c in marked)
        {
            if (c == '|') caret = text.Length;
            else if (c == '^') anchor = text.Length;
            else text.Append(c);
        }
        if (caret < 0) throw new ArgumentException($"no caret in \"{marked}\"");
        return new ChatInputLine(text.ToString(), caret, anchor);
    }

    private static string Show(ChatInputLine l)
    {
        var marks = new List<(int At, char Mark)> { (l.Cursor, '|') };
        if (l.Anchor >= 0) marks.Add((l.Anchor, '^'));
        string s = l.Text;
        foreach (var (at, mark) in marks.OrderByDescending(m => m.At).ThenBy(m => m.Mark == '|' ? 1 : 0))
            s = s.Insert(Math.Clamp(at, 0, s.Length), mark.ToString());
        return s;
    }

    /// <summary>The edit's result is exactly the marked line (same text, caret and anchor).</summary>
    private static void Is(ChatInputLine got, string want, string what)
    {
        bool ok = got == L(want);
        Check(ok, $"{what}: got \"{Show(got)}\", want \"{want}\"");
    }

    // ── caret keys ──────────────────────────────────────────────────────────

    private static void PlainCaretKeys()
    {
        Case("Left / Right without a selection");
        Is(L("abc|d").Left(), "ab|cd", "Left moves one");
        Is(L("ab|cd").Right(), "abc|d", "Right moves one");
        Is(L("|ab").Left(), "|ab", "Left stops at the start");
        Is(L("ab|").Right(), "ab|", "Right stops at the end");

        Case("Left / Right collapse a selection to its edge");
        Is(L("a^bcd|e").Left(), "a|bcde", "forward selection, Left: its left edge");
        Is(L("a^bcd|e").Right(), "abcd|e", "forward selection, Right: its right edge");
        Is(L("a|bcd^e").Left(), "a|bcde", "backward selection, Left: its left edge");
        Is(L("a|bcd^e").Right(), "abcd|e", "backward selection, Right: its right edge");
    }

    private static void ShiftSelects()
    {
        Case("Shift+Left / Shift+Right select a character at a time");
        Is(L("ab|cd").Left(shift: true), "a|b^cd", "Shift+Left from a caret");
        Is(L("ab|cd").Right(shift: true), "ab^c|d", "Shift+Right from a caret");
        Is(L("ab^c|d").Right(shift: true), "ab^cd|", "Shift+Right grows it");
        Is(L("ab^cd|").Left(shift: true), "ab^c|d", "Shift+Left shrinks it");
        Is(L("ab^c|d").Left(shift: true), "ab|cd", "back to the anchor: nothing selected");
        Is(L("ab^c|d").Left(shift: true).Left(shift: true), "a|b^cd", "and on past it, the other way");
        Is(L("|^ab").Left(shift: true), "|ab", "Shift+Left at the start: nothing to select");
        Is(L("ab|").Right(shift: true), "ab|", "Shift+Right at the end: nothing to select");
        Check(L("ab^c|d").HasSelection && L("ab^c|d").SelectedText == "c", "the selected text");
        Check(L("a|bc^d").SelectionStart == 1 && L("a|bc^d").SelectionEnd == 3, "start / end of a backward selection");
    }

    private static void CtrlByWord()
    {
        Case("Ctrl+Left / Ctrl+Right move by word");
        Is(L("say hello world|").Left(ctrl: true), "say hello |world", "Ctrl+Left from the end");
        Is(L("say hello |world").Left(ctrl: true), "say |hello world", "again");
        Is(L("say hel|lo world").Left(ctrl: true), "say |hello world", "from inside a word: its start");
        Is(L("|say hello").Left(ctrl: true), "|say hello", "at the start: stays");
        Is(L("|say hello world").Right(ctrl: true), "say |hello world", "Ctrl+Right: the next word's start");
        Is(L("say |hello world").Right(ctrl: true), "say hello |world", "again");
        Is(L("say hello |world").Right(ctrl: true), "say hello world|", "the last word: the end");
        Is(L("say hello world|").Right(ctrl: true), "say hello world|", "at the end: stays");
        Is(L("a^bc|d e").Left(ctrl: true), "|abcd e", "Ctrl+Left with a selection drops it and moves by word");
        Is(L("a^bc|d e").Right(ctrl: true), "abcd |e", "Ctrl+Right with a selection: from the caret");
    }

    private static void WordBoundaries()
    {
        Case("word boundaries");
        Check(ChatInputLine.WordLeft("hello   ", 8) == 0, "spaces then a word: its start");
        Check(ChatInputLine.WordRight("   hello", 0) == 3, "leading spaces: skipped to the word");
        Check(ChatInputLine.WordLeft("/tell Bob, hi", 6) == 1, "\"/tell \": back to the command word");
        Check(ChatInputLine.WordLeft("/tell Bob, hi", 1) == 0, "the slash is its own stop");
        Check(ChatInputLine.WordRight("/tell Bob, hi", 0) == 1, "past the slash: the word");
        Check(ChatInputLine.WordRight("/tell Bob, hi", 6) == 9, "Bob stops at the comma");
        Check(ChatInputLine.WordRight("/tell Bob, hi", 9) == 11, "the comma and its space");
        Check(ChatInputLine.WordLeft("go!!! now", 5) == 2, "a punctuation run is one stop");
        Check(ChatInputLine.WordRight("don't stop", 0) == 6, "an apostrophe stays in the word");
        Check(ChatInputLine.WordRight("snake_case x", 0) == 11, "an underscore stays in the word");
        Check(ChatInputLine.WordLeft("", 0) == 0 && ChatInputLine.WordRight("", 0) == 0, "empty text");
        Check(ChatInputLine.WordLeft("   ", 3) == 0 && ChatInputLine.WordRight("   ", 0) == 3, "spaces only");
        Check(ChatInputLine.WordLeft("ab", 99) == 0 && ChatInputLine.WordRight("ab", -4) == 2, "out-of-range index clamped");
    }

    private static void CtrlShiftSelectsWords()
    {
        Case("Ctrl+Shift+Left / Ctrl+Shift+Right select by word");
        Is(L("say hello|").Left(shift: true, ctrl: true), "say |hello^", "Ctrl+Shift+Left selects the word");
        Is(L("say |hello^").Left(shift: true, ctrl: true), "|say hello^", "again grows it");
        Is(L("|say hello").Right(shift: true, ctrl: true), "^say |hello", "Ctrl+Shift+Right selects to the next word");
        Is(L("^say |hello").Right(shift: true, ctrl: true), "^say hello|", "again grows it to the end");
        Is(L("say ^hello|").Left(shift: true, ctrl: true), "say |hello", "back over the anchor's word: nothing selected");
    }

    private static void HomeEnd()
    {
        Case("Home / End, with and without Shift");
        Is(L("ab|cd").Home(), "|abcd", "Home");
        Is(L("ab|cd").End(), "abcd|", "End");
        Is(L("ab|cd").Home(shift: true), "|ab^cd", "Shift+Home selects to the start");
        Is(L("ab|cd").End(shift: true), "ab^cd|", "Shift+End selects to the end");
        Is(L("ab^c|d").Home(shift: true), "|ab^cd", "Shift+Home keeps the anchor");
        Is(L("ab^c|d").Home(), "|abcd", "Home drops a selection");
        Is(L("a^b|cd").End(), "abcd|", "End drops a selection");
        Is(L("|ab^cd").End(shift: true), "ab^cd|", "Shift+End past the anchor flips the range");
    }

    // ── edits ───────────────────────────────────────────────────────────────

    private static void EditsOverRange()
    {
        Case("typing, Backspace and Delete over a range");
        Is(L("say ^hello| all").Type('X'), "say X| all", "typing replaces the range");
        Is(L("say |hello^ all").Type('X'), "say X| all", "a backward range too");
        Is(L("say ^hello| all").Backspace(), "say | all", "Backspace deletes the range");
        Is(L("say |hello^ all").Delete(), "say | all", "Delete deletes the range");
        Is(L("say ^hello| all").Backspace(ctrl: true), "say | all", "Ctrl+Backspace with a range: just the range");
        Is(L("say ^hello| all").Delete(ctrl: true), "say | all", "Ctrl+Delete with a range: just the range");

        Case("edits without a selection are as before");
        Is(L("/a he|llo all").Type('X'), "/a heX|llo all", "type at the caret");
        Is(L("/a he|llo all").Backspace(), "/a h|llo all", "Backspace before the caret");
        Is(L("/a he|llo all").Delete(), "/a he|lo all", "Delete after the caret");
        Is(L("|ab").Backspace(), "|ab", "Backspace at the start: no change");
        Is(L("ab|").Delete(), "ab|", "Delete at the end: no change");
        Check(new ChatInputLine("ab", 99).Type('c') == L("abc|"), "a caret past the end is clamped");
        Check(new ChatInputLine("ab", 1, 99).SelectedText == "b", "an anchor past the end is clamped");
    }

    private static void BackspaceDeleteWord()
    {
        Case("Ctrl+Backspace / Ctrl+Delete delete a word");
        Is(L("say hello|").Backspace(ctrl: true), "say |", "Ctrl+Backspace: the word before");
        Is(L("say hello |").Backspace(ctrl: true), "say |", "and the spaces after it");
        Is(L("say hel|lo").Backspace(ctrl: true), "say |lo", "from inside a word: to its start");
        Is(L("|say hello").Delete(ctrl: true), "|hello", "Ctrl+Delete: the word and its spaces");
        Is(L("say |hello").Delete(ctrl: true), "say |", "the last word");
        Is(L("|ab").Backspace(ctrl: true), "|ab", "Ctrl+Backspace at the start: no change");
        Is(L("ab|").Delete(ctrl: true), "ab|", "Ctrl+Delete at the end: no change");
    }

    private static void PasteOverRange()
    {
        Case("paste at the caret or over the range");
        Is(L("/a he|llo all").Paste("XY"), "/a heXY|llo all", "paste at the caret");
        Is(L("say ^hello| all").Paste("bye"), "say bye| all", "paste replaces the range");
        Is(L("say |hello^ all").Paste("a\r\nb"), "say a b| all", "line breaks become spaces");
        Is(L("say ^hello| all").Paste(null), "say ^hello| all", "nothing to paste: the range stays");
        Is(L("say ^hello| all").Paste("\r\n"), "say ^hello| all", "only breaks: the range stays");
        string almost = new('y', ChatInputPaste.MaxLineChars - 2);
        var full = new ChatInputLine(almost + "abc", almost.Length + 3, almost.Length);
        Check(full.Paste("12345") == new ChatInputLine(almost + "12", almost.Length + 2), "the range's room counts toward the cap");
    }

    private static void CopyCut()
    {
        Case("copy and cut");
        Check(L("say ^hello| all").CopyText == "hello", "copy: the range");
        Check(L("say |hello^ all").CopyText == "hello", "copy: a backward range");
        Check(L("say hel|lo all").CopyText == "say hello all", "copy with nothing selected: all of the line");
        Is(L("say ^hello| all").Cut(out string clip), "say | all", "cut removes the range");
        Check(clip == "hello", "and hands it over");
        Check(L("say hel|lo all").Cut(out clip) == ChatInputLine.Empty && clip == "say hello all", "cut with nothing selected: all of the line");
        Check(ChatInputLine.Empty.Cut(out clip) == ChatInputLine.Empty && clip == "", "cut of an empty line: nothing");
    }

    // ── Ctrl+A (report R-20261127-191107-edb8), as before ranges ────────────

    private static void SelectAll()
    {
        Case("Ctrl+A selects it all; the next key replaces it");
        var line = L("/a he|llo all");
        var all = line.SelectAll();
        Is(all, "^/a hello all|", "selected, caret at the end");
        Check(all.HasSelection && all.SelectedText == line.Text, "all of it");
        Is(all.Type('x'), "x|", "typing replaces the whole line");
        Check(all.Backspace() == ChatInputLine.Empty && all.Delete() == ChatInputLine.Empty, "Backspace / Delete clear it");
        Is(all.Paste("hi\r\nthere"), "hi there|", "a paste replaces it");
        Check(all.Paste("\r\n") == all && all.Paste(null) == all, "nothing to paste: still selected");
        Is(all.Left(), "|/a hello all", "Left: caret to the start, selection gone");
        Is(all.Right(), "/a hello all|", "Right: caret to the end");
        Is(all.Home(), "|/a hello all", "Home drops it");
        Is(all.End(), "/a hello all|", "End drops it");
        Is(all.Left(shift: true), "^/a hello al|l", "Shift+Left trims it from the end");
        Is(all.Home(shift: true), "|/a hello all", "Shift+Home: back to the anchor, nothing selected");
        Check(all.CopyText == line.Text, "copy takes the line");
        Check(!ChatInputLine.Empty.SelectAll().HasSelection, "an empty line: nothing selected");
        Check(ChatInputLine.Empty.SelectAll().Type('a') == L("a|"), "then typing is typing");
    }

    private static void Edges()
    {
        Case("edges");
        var empty = ChatInputLine.Empty;
        foreach (bool shift in new[] { false, true })
        foreach (bool ctrl in new[] { false, true })
        {
            Check(empty.Left(shift, ctrl) == empty && empty.Right(shift, ctrl) == empty, $"empty line, Left/Right shift={shift} ctrl={ctrl}");
            Check(empty.Backspace(ctrl) == empty && empty.Delete(ctrl) == empty, $"empty line, Backspace/Delete ctrl={ctrl}");
        }
        Check(empty.Home(true) == empty && empty.End(true) == empty, "empty line, Shift+Home/End");
        Check(!empty.HasSelection && empty.SelectedText == "" && empty.CopyText == "", "empty line: nothing selected or copied");
        Is(L("a|b").Left(shift: true).Right(shift: true), "a|b", "selecting and unselecting leaves no anchor behind");
        Check(!new ChatInputLine("ab", 1, 1).HasSelection, "anchor == caret: nothing selected");
        Is(L("a^b|").Right(shift: true), "a^b|", "Shift+Right at the end keeps the range");
        Is(L("|a^b").Left(shift: true), "|a^b", "Shift+Left at the start keeps the range");
    }

    // ── harness ─────────────────────────────────────────────────────────────

    private static void Case(string name)
    {
        _case = name;
        Console.WriteLine($"-- {name}");
    }

    private static void Check(bool ok, string what)
    {
        _checks++;
        if (ok) return;
        _failed++;
        Console.WriteLine($"   FAIL [{_case}] {what}");
    }
}
