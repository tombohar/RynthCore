using RynthCore.Engine.Compatibility;

namespace ChatFilterTests;

// Before AC's chat target is captured in a login, a "/command" was typed into AC's window with
// simulated keys, which a client in the background can lose. A server command now goes out as
// "@command" (ACE runs it as the "/command"); AC's own commands and chat still take the chat bar.
internal static partial class Program
{
    private static void ServerCommandsWithoutChatTarget()
    {
        Case("server commands without a chat target: sent as @command");
        static string? At(string? c) => ServerCommandFallback.TryAsServerCommand(c, out string? a) ? a : null;
        Check(At("/fship list") == "@fship list", "/fship list -> @fship list");
        Check(At("  /myquests  ") == "@myquests", "/myquests -> @myquests (trimmed)");
        Check(At("/qb list") == "@qb list", "/qb list -> @qb list");
        Check(At("/age") == "@age", "/age -> @age");
        Check(At("/f hello all") == null, "/f is fellowship chat: the chat bar");
        Check(At("/a hello") == null, "/a is allegiance chat: the chat bar");
        Check(At("/tell Bob, hi") == null, "/tell: the chat bar");
        Check(At("/FRAMERATE") == null, "AC's own command (any case): the chat bar");
        Check(At("/ls") == null && At("/lifestone") == null && At("/mp") == null, "the recalls AC sends itself: the chat bar");
        Check(At("/logout") == null && At("/quit") == null, "leaving: the chat bar");
        Check(At("hello") == null, "plain text: not a command");
        Check(At("@fship list") == null, "already an @command: not this route");
        Check(At("/") == null && At("/ ") == null && At("/1") == null, "no command word");
        Check(At(null) == null && At("") == null, "nothing");
        Check(At("/say café") == null && At("/fship café") == null, "not printable ASCII: never sent this way");
        Check(At("/x " + new string('a', 200)) == null, "longer than Talk takes: never sent this way");
    }
}
