// ============================================================================
//  RynthCore.Engine - UI/Data/ChatMinimal.cs
//  Minimal mode for the chat windows (2026-11-28, a player's request), the
//  pure part. A chat window in Minimal mode doesn't draw its top: the panel's
//  header (title, pop-out, close), its frame, and the window's own top row
//  (tabs or the tab button, search, New chat window, Filters, the gear). Only
//  the lines show (and the main chat's input line). Holding Ctrl brings the top
//  back while it's held, as the chat's Ctrl-gated click-through does, so the
//  window can still switch tabs, move, resize, pop out or close. The lines
//  never move when the top hides or shows: its room is kept, just not drawn,
//  and docked the mouse over that empty room reaches the game.
//
//  Per window: the main chat ("Chat") and each extra window ("Chat 2".."Chat
//  7") has its own switch, saved with the other chat options in
//  rynthchat_settings.json ("minimalWindows": the keys that are on; left out
//  while none is), so every client on the PC shares it as it shares
//  click-through. The panel layout (panel_state.txt) is not touched.
//
//  No ImGui and no engine state here: tools/ChatWindowTests compiles this file.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Globalization;

namespace RynthCore.Engine.UI.Data;

/// <summary>What "/rc chat minimal ..." asks for.</summary>
internal enum ChatMinimalVerb { Status, On, Off, Error }

/// <summary>
/// A parsed "/rc chat" line. <see cref="Key"/>: the window ("Chat", "Chat 2"..), or null for every
/// chat window.
/// </summary>
internal readonly record struct ChatMinimalCommand(ChatMinimalVerb Verb, string? Key = null, string Error = "");

internal static class ChatMinimal
{
    /// <summary>The main chat's panel key (ChatFace.Title).</summary>
    public const string MainKey = "Chat";

    public const string Usage = "Usage: /rc chat minimal [on|off|status] [all|main|2-7]";

    /// <summary>Every chat window's key: the main chat, then Chat 2 to Chat 7.</summary>
    public static IEnumerable<string> AllKeys()
    {
        yield return MainKey;
        foreach (string k in ChatWindows.Keys()) yield return k;
    }

    /// <summary>The key as the engine spells it ("chat 3" is "Chat 3"), or null when it isn't a chat window.</summary>
    public static string? Canonical(string? key)
    {
        string k = (key ?? "").Trim();
        if (k.Equals(MainKey, StringComparison.OrdinalIgnoreCase)) return MainKey;
        return ChatWindows.TryNumber(k, out int n) ? ChatWindows.Key(n) : null;
    }

    /// <summary>
    /// The saved list made safe: chat window keys only, spelled as the engine does, once each, in
    /// window order (so the file reads the same whatever order they were turned on in).
    /// </summary>
    public static string[] Normalize(IEnumerable<string?>? saved)
    {
        var on = new HashSet<string>(StringComparer.Ordinal);
        if (saved != null)
            foreach (string? s in saved)
                if (Canonical(s) is string k) on.Add(k);
        var list = new List<string>();
        foreach (string k in AllKeys())
            if (on.Contains(k)) list.Add(k);
        return list.ToArray();
    }

    public static bool IsOn(IReadOnlyCollection<string> set, string key)
    {
        string? k = Canonical(key);
        if (k == null) return false;
        foreach (string s in set)
            if (string.Equals(s, k, StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>The set with <paramref name="key"/> turned on or off (a key that isn't a chat window: unchanged).</summary>
    public static string[] With(IReadOnlyCollection<string> set, string key, bool on)
    {
        string? k = Canonical(key);
        var list = new List<string>(set);
        if (k == null) return Normalize(list);
        list.RemoveAll(s => string.Equals(Canonical(s), k, StringComparison.Ordinal));
        if (on) list.Add(k);
        return Normalize(list);
    }

    /// <summary>Every chat window on, or none.</summary>
    public static string[] WithAll(bool on) => on ? Normalize(AllKeys()) : Array.Empty<string>();

    /// <summary>True when every chat window is on.</summary>
    public static bool AllOn(IReadOnlyCollection<string> set)
    {
        foreach (string k in AllKeys())
            if (!IsOn(set, k)) return false;
        return true;
    }

    /// <summary>What the player calls a window: "the main chat", "Chat 3".</summary>
    public static string Name(string key) =>
        string.Equals(Canonical(key), MainKey, StringComparison.Ordinal) ? "the main chat" : Canonical(key) ?? key;

    // ── The top, frame by frame ─────────────────────────────────────────

    /// <summary>
    /// Whether a window's top shows this frame. Off: always. On: while Ctrl is held, and after Ctrl
    /// is let go for as long as the top is in use (<paramref name="busy"/>: a mouse button held, a
    /// menu open, a box being typed in), so a drag, a resize or a menu begun with Ctrl isn't cut off.
    /// A top that was hidden doesn't come back for being busy: a click on the lines stays a click on
    /// the lines.
    /// </summary>
    public static bool TopShown(bool minimal, bool ctrl, bool shownLastFrame, bool busy) =>
        !minimal || ctrl || (shownLastFrame && busy);

    /// <summary>
    /// Docked, with the top hidden: the mouse is over the window's empty top (above the lines,
    /// within the window's width), so the window lets that click through to the game.
    /// <paramref name="linesTop"/> is NaN until the window has drawn once.
    /// </summary>
    public static bool OverHiddenTop(bool hidden, float mouseX, float mouseY, float left, float right, float linesTop) =>
        hidden && !float.IsNaN(linesTop) && mouseY < linesTop && mouseX >= left && mouseX < right;

    // ── /rc chat ────────────────────────────────────────────────────────

    /// <summary>
    /// "/rc chat" arguments: minimal [on|off|status] [all|main|1|2-7|chat 3]. Alone, minimal is the
    /// status. on / off without a window: every chat window.
    /// </summary>
    public static ChatMinimalCommand Parse(string? args)
    {
        string[] words = (args ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return Bad("");
        if (!words[0].Equals("minimal", StringComparison.OrdinalIgnoreCase) && !words[0].Equals("min", StringComparison.OrdinalIgnoreCase))
            return Bad($"Unknown '{words[0]}'. ");
        ChatMinimalVerb verb = ChatMinimalVerb.Status;
        int at = 1;
        if (words.Length > 1)
        {
            switch (words[1].ToLowerInvariant())
            {
                case "on": case "true": case "1": verb = ChatMinimalVerb.On; at = 2; break;
                case "off": case "false": case "0": verb = ChatMinimalVerb.Off; at = 2; break;
                case "status": case "list": verb = ChatMinimalVerb.Status; at = 2; break;
            }
        }
        string target = string.Join(' ', words, at, words.Length - at);
        if (target.Length == 0) return new ChatMinimalCommand(verb);
        if (target.Equals("all", StringComparison.OrdinalIgnoreCase) || target.Equals("every", StringComparison.OrdinalIgnoreCase))
            return new ChatMinimalCommand(verb);
        string? key = TargetKey(target);
        return key == null ? Bad($"No chat window '{target}'. ") : new ChatMinimalCommand(verb, key);
    }

    /// <summary>"main", "1", "chat", "2".."7", "chat 3": the window's key; null for anything else.</summary>
    private static string? TargetKey(string target)
    {
        string t = target.Trim();
        if (t.Equals("main", StringComparison.OrdinalIgnoreCase) || t.Equals("chat", StringComparison.OrdinalIgnoreCase)
            || t.Equals("1", StringComparison.Ordinal) || t.Equals("chat 1", StringComparison.OrdinalIgnoreCase))
            return MainKey;
        if (t.StartsWith("chat ", StringComparison.OrdinalIgnoreCase)) t = t[5..].Trim();
        return int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out int n)
               && n >= ChatWindows.FirstNumber && n <= ChatWindows.LastNumber
            ? ChatWindows.Key(n) : null;
    }

    private static ChatMinimalCommand Bad(string why) => new(ChatMinimalVerb.Error, Error: why + Usage);

    /// <summary>The status line: which windows are in Minimal mode now.</summary>
    public static string StatusLine(IReadOnlyCollection<string> set)
    {
        string[] on = Normalize(set);
        if (on.Length == 0) return "Chat minimal mode is off for every chat window. " + Usage;
        if (AllOn(on)) return "Chat minimal mode is on for every chat window (hold Ctrl to show their tops).";
        var names = new List<string>();
        foreach (string k in on) names.Add(Name(k));
        return "Chat minimal mode is on for " + string.Join(", ", names) + " (hold Ctrl to show the top); off for the rest.";
    }

    /// <summary>The reply after a change: what is on or off now.</summary>
    public static string ChangedLine(string? key, bool on) =>
        key == null
            ? (on ? "Chat minimal mode on for every chat window: hold Ctrl to show a window's top." : "Chat minimal mode off for every chat window.")
            : (on ? $"Chat minimal mode on for {Name(key)}: hold Ctrl to show its top." : $"Chat minimal mode off for {Name(key)}.");
}
