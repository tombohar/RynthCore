// ============================================================================
//  RynthCore.Engine - Compatibility/ServerCommandFallback.cs
//  A slash command sent before AC's chat target is captured goes to the server
//  as "@command".
//
//  ChatCommandDispatcher.DispatchRaw sends a "/command" through AC's own
//  outgoing-chat function, with the chat manager AC passed the last time a line
//  went through its chat bar (ChatCallbackHooks.TryDispatchDirect). Until that
//  happens in a login it types the line into AC's window with simulated keys,
//  which a client in the background, or one with RynthChat's window popped out,
//  can lose while the dispatch says it went. A server command (anything AC
//  doesn't run itself) goes out as "@command" through Event_Talk instead, which
//  needs no captured target: ACE runs "@x" as it runs a forwarded "/x".
//  AC's own commands still take the keystrokes; when unsure, a command is
//  listed here (it then works as it always did).
//  Pure: tools/ChatFilterTests compiles this file.
// ============================================================================

using System;

namespace RynthCore.Engine.Compatibility;

internal static class ServerCommandFallback
{
    /// <summary>Commands AC's client runs itself, or chat it sends itself: these still need the chat bar.</summary>
    private static readonly string[] ClientCommands =
    {
        // Client settings, windows and information.
        "/framerate", "/render", "/clear", "/cls", "/filter", "/config", "/fillcomps", "/hide", "/chatlog",
        "/screenshot", "/ss", "/camera", "/loc", "/help", "/h", "/emotes", "/soundtrack", "/music",
        "/squelch", "/unsquelch", "/friends", "/consent", "/permit", "/afk", "/stance",
        // Leaving, dying and the recalls the client sends as actions.
        "/quit", "/exit", "/logout", "/logoff", "/die", "/lifestone", "/ls", "/marketplace", "/mp", "/house",
        // Chat: speech, tells, emotes and channels.
        "/say", "/s", "/tell", "/t", "/reply", "/r", "/retell", "/rt", "/emote", "/e", "/me", "/em",
        "/f", "/a", "/p", "/v", "/c", "/m", "/fellowship", "/allegiance", "/patron", "/vassals", "/covassals",
        "/monarch", "/general", "/trade", "/lfg", "/roleplay", "/society", "/olthoi",
        "/cg", "/ct", "/clfg", "/crp", "/cs", "/co",
    };

    /// <summary>
    /// "/fship list" is "@fship list". False for one of AC's own commands, a line that isn't a
    /// slash command, or one with characters Event_Talk can't carry (printable ASCII, 200 at most).
    /// </summary>
    public static bool TryAsServerCommand(string? command, out string? atCommand)
    {
        atCommand = null;
        string t = (command ?? "").Trim();
        if (t.Length < 2 || t[0] != '/' || t.Length > 200) return false;
        foreach (char c in t)
            if (c < 0x20 || c > 0x7E) return false;
        int sp = t.IndexOf(' ');
        string verb = sp < 0 ? t : t[..sp];
        if (!char.IsAsciiLetter(verb[1])) return false;
        foreach (string client in ClientCommands)
            if (verb.Equals(client, StringComparison.OrdinalIgnoreCase)) return false;
        atCommand = "@" + t.Substring(1);
        return true;
    }
}
