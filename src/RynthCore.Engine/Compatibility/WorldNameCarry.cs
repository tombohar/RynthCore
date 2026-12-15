using System;

namespace RynthCore.Engine.Compatibility;

/// <summary>
/// Keeps the world name the server announced at login in a process environment variable, so it
/// outlives an engine hot reload. The server announces the name once, at login; a reload in world
/// loads a new engine whose statics start empty, and without this the name fell back to the
/// launcher's profile name, which the player typed and may be spelled differently ("Infinite
/// Leaftide" for "InfiniteLeaftide"). Plugins keyed folders on it and opened a second, empty
/// settings folder. The environment block belongs to the process, not to the runtime or the load
/// context, so every engine generation in this client sees it. The value carries the process id
/// so a child process that inherits the block never takes it for its own login.
/// </summary>
internal static class WorldNameCarry
{
    public const string VariableName = "RYNTHCORE_WORLD_NAME";

    /// <summary>"pid|name".</summary>
    public static string Format(int processId, string name) => processId.ToString() + "|" + name;

    /// <summary>The name, when the value was written by <paramref name="processId"/>; else null.</summary>
    public static string? Parse(string? value, int processId)
    {
        if (string.IsNullOrEmpty(value)) return null;
        int bar = value.IndexOf('|');
        if (bar <= 0 || !int.TryParse(value.AsSpan(0, bar), out int pid) || pid != processId) return null;
        string name = value.Substring(bar + 1);
        return name.Length > 0 ? name : null;
    }

    /// <summary>Stores the announced name; a later login (another server) overwrites it.</summary>
    public static void Store(string name)
    {
        try { Environment.SetEnvironmentVariable(VariableName, Format(Environment.ProcessId, name)); }
        catch { }
    }

    /// <summary>The name an earlier engine generation in this process stored, or null.</summary>
    public static string? Read()
    {
        try { return Parse(Environment.GetEnvironmentVariable(VariableName), Environment.ProcessId); }
        catch { return null; }
    }
}
