using RynthCore.Engine.UI.Data;

namespace ChatFilterTests;

internal static partial class Program
{
    // ── A click on a name in chat starts "/tell name, " (ChatTellTarget) ──

    private static void TellTargets()
    {
        Case("tell target: the name in the line, and nothing else on it");

        void Is(string text, string? sender, string name)
        {
            bool found = ChatTellTarget.TryFind(text, sender, out string got, out int start, out int length);
            Check(found && got == name && text.Substring(start, length) == name, $"'{text}' -> '{name}' (got '{got}' at {start}+{length})");
        }

        void None(string? text, string? sender = null) =>
            Check(!ChatTellTarget.TryFind(text, sender, out _, out _, out _), $"'{text}' names nobody");

        Is("Bob tells you, \"hi\"", "Bob", "Bob");
        Is("Bob says, \"hi\"", "Bob", "Bob");
        Is("[General] Bob says, \"hi\"", "Bob", "Bob");
        Is("Bob Smith says to your fellowship, \"pull\"", "Bob Smith", "Bob Smith");
        Is("Your patron Bob tells you, \"hi\"", null, "Bob");
        Is("[Allegiance] Your vassal Bob says, \"hi\"", null, "Bob");
        Is("You tell Bob, \"hi\"", null, "Bob");
        Is("Town Crier tells you, \"Hear ye\"", null, "Town Crier");
        Is("Bob waves.", "Bob", "Bob");

        // An NPC's reply answers only on the name: the span is the name, not the line.
        ChatTellTarget.TryFind("Town Crier tells you, \"Hear ye\"", null, out _, out int at, out int len);
        Check(at == 0 && len == "Town Crier".Length, "an NPC reply's span is its name only");

        None("You say, \"Bob says, hi\"");
        None("You say to your fellowship, \"pull\"");
        None("You tell Bob");
        None("You hit a Drudge for 12 points of damage!");
        None("Bob waves.");
        None("\"Bob says, \" is how the line starts");
        None("");
        None(null);
    }
}
