using System;
using System.Runtime.InteropServices;

namespace RynthCore.Engine.Compatibility;

/// <summary>
/// The world name as the client keeps it: gmClient::RecvNotice_WorldName copies what the server announced into
/// Client::m_worldName (Client::GetWorldName returns it; the character screen shows it). The server says it once, as it
/// sends the character list, and on 2 of 24 logins of 2026-12-24 that was before the engine's hook was in: the launcher's
/// name for the server was used instead, and RynthAi, which keys the settings folder on it, started the character on a
/// new Default profile. Reading the client's own copy doesn't depend on who was first.
/// </summary>
internal static class ClientWorldName
{
    /// <summary>Client::m_worldName, a PStringBase&lt;unsigned short&gt;: one pointer to the text itself.</summary>
    public const int WorldNameOffset = 0xA8;

    /// <summary>The length, terminator included, 4 bytes before the text (PStringBase&lt;unsigned short&gt;::allocate_ref_buffer).</summary>
    public const int LengthBeforeText = 4;

    private const int MaxChars = 256;

    /// <summary>The name, or null when the client has none yet or what is there isn't a plain line of text.
    /// <paramref name="readable"/>: is this many bytes from here readable. AC's main thread only.</summary>
    public static string? Read(IntPtr client, Func<IntPtr, int, bool> readable)
    {
        if (client == IntPtr.Zero || !readable(client + WorldNameOffset, IntPtr.Size)) return null;
        IntPtr text = Marshal.ReadIntPtr(client + WorldNameOffset);
        if (text == IntPtr.Zero || !readable(text - LengthBeforeText, LengthBeforeText)) return null;
        int length = Marshal.ReadInt32(text - LengthBeforeText);
        if (length <= 1 || length > MaxChars || !readable(text, length * sizeof(char))) return null;
        if (Marshal.ReadInt16(text, (length - 1) * sizeof(char)) != 0) return null;
        string name = Marshal.PtrToStringUni(text, length - 1);
        foreach (char c in name)
            if (char.IsControl(c)) return null;
        return string.IsNullOrWhiteSpace(name) ? null : name;
    }
}
