using System;

namespace RynthCore.Engine.Compatibility;

/// <summary>Which tells go by the object's id instead of its name (ChatCommandDispatcher.DispatchTell).</summary>
internal static class TellTarget
{
    /// <summary>The client's own test for a player's id (HearDirectSpeech).</summary>
    public static bool IsPlayer(uint id) => id is >= 0x50000001 and <= 0x6FFFFFFF;

    /// <summary>
    /// "/tell"'s "name, message" is to <paramref name="name"/> (letter case aside, a comma in the name
    /// allowed), with something to say.
    /// </summary>
    public static bool IsTellTo(string args, string? name, out string message)
    {
        message = "";
        name = name?.Trim();
        if (string.IsNullOrEmpty(name)) return false;
        args = args.TrimStart();
        if (!args.StartsWith(name, StringComparison.OrdinalIgnoreCase)) return false;
        string rest = args[name.Length..].TrimStart();
        if (rest.Length == 0 || rest[0] != ',') return false;
        message = rest[1..].Trim();
        return message.Length > 0;
    }
}
