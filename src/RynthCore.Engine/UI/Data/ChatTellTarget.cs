// ============================================================================
//  RynthCore.Engine - UI/Data/ChatTellTarget.cs
//  Who a click on a name in the chat window addresses with /tell. A click on a
//  speaker's name (or the name after "You tell") puts "/tell <name>, " in the
//  chat input; it never sends. Only the name answers: a click elsewhere on the
//  line, an NPC's reply included, does nothing.
//  From RynthCore PR 6.
//  No engine state: tools/ChatFilterTests compiles this file.
// ============================================================================

using System;

namespace RynthCore.Engine.UI.Data;

internal static class ChatTellTarget
{
    private static readonly string[] Verbs = { " tells you, \"", " says, \"", " says to " };

    // "Your patron Name tells you, ..." - the name is what follows the relation.
    private static readonly string[] Relations = { "Your patron ", "Your vassal ", "Your monarch ", "Your follower " };

    /// <summary>
    /// The name a chat line offers to /tell, and where it sits in <paramref name="text"/> (the line
    /// as shown, name links already stripped). False when the line names nobody to tell.
    /// </summary>
    public static bool TryFind(string? text, string? sender, out string name, out int start, out int length)
    {
        name = string.Empty;
        start = length = 0;
        if (string.IsNullOrEmpty(text))
            return false;

        int body = AfterTag(text);

        // Your own tell: "You tell Name, \"...\"".
        const string youTell = "You tell ";
        if (string.CompareOrdinal(text, body, youTell, 0, youTell.Length) == 0)
        {
            int from = body + youTell.Length;
            int comma = text.IndexOf(", \"", from, StringComparison.Ordinal);
            return comma > from && Take(text, from, comma, out name, out start, out length);
        }

        // Incoming speech: the name sits before the verb.
        foreach (string verb in Verbs)
        {
            int at = text.IndexOf(verb, body, StringComparison.Ordinal);
            if (at <= body)
                continue;
            // A quote before the verb means this is not the speaker prefix.
            if (text.IndexOf('"', body, at - body) >= 0)
                continue;
            int from = body;
            foreach (string relation in Relations)
            {
                if (at - from > relation.Length && string.CompareOrdinal(text, from, relation, 0, relation.Length) == 0)
                {
                    from += relation.Length;
                    break;
                }
            }
            return Take(text, from, at, out name, out start, out length);
        }

        // Other lines that name someone (an emote): the sender, where the line shows it.
        if (!string.IsNullOrEmpty(sender))
        {
            int at = text.IndexOf(sender, StringComparison.Ordinal);
            if (at >= 0)
                return Take(text, at, at + sender.Length, out name, out start, out length);
        }
        return false;
    }

    /// <summary>Index of the speaker after an optional "[Tag] " prefix.</summary>
    private static int AfterTag(string text)
    {
        int i = 0;
        while (i < text.Length && text[i] == ' ') i++;
        if (i < text.Length && text[i] == '[')
        {
            int close = text.IndexOf(']', i + 1);
            if (close > i && close + 1 < text.Length && text[close + 1] == ' ')
                return close + 2;
        }
        return i;
    }

    /// <summary>
    /// The span as a name /tell can address: present, not "You", short, and free of quotes, commas
    /// (they end the name in "/tell name, message") and control characters.
    /// </summary>
    private static bool Take(string text, int from, int to, out string name, out int start, out int length)
    {
        while (from < to && text[from] == ' ') from++;
        while (to > from && text[to - 1] == ' ') to--;
        start = from;
        length = to - from;
        name = string.Empty;
        if (length <= 0 || length > 64)
            return false;
        for (int i = from; i < to; i++)
        {
            char c = text[i];
            if (c == '"' || c == ',' || c < ' ')
                return false;
        }
        name = text.Substring(from, length);
        return !name.Equals("You", StringComparison.OrdinalIgnoreCase);
    }
}
