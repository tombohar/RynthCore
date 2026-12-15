// ============================================================================
//  RynthCore.Engine - Compatibility/LootWindowCloseReport.cs
//
//  What LootWindowCloseProbe writes: how far the character stands from the
//  container, the log line, the flight recorder note, and how many lines a
//  session may write. Pure: no AC memory, so the host test
//  (tools/LootWindowProbeTests) compiles it in.
// ============================================================================

using System;
using System.Globalization;

namespace RynthCore.Engine.Compatibility;

internal static class LootWindowCloseReport
{
    /// <summary>Lines a session writes at most (about 140 events a day were seen on one client).</summary>
    public const int MaxLines = 400;

    /// <summary>The flight recorder keeps this much of a note (FlightEntry.DataCap).</summary>
    public const int FlightNoteCap = 120;

    private const float LandblockSize = 192f;

    /// <summary>
    /// Metres between two positions given as AC's cell id and landblock-local coordinates:
    /// across the ground and up (positive: the second is higher). The cell's high byte is the
    /// landblock's east-west index and the next its north-south index, each 192 m wide, indoors
    /// and outdoors alike. False when either cell is 0 (not in the world).
    /// </summary>
    public static bool Distance(uint cellA, float xa, float ya, float za, uint cellB, float xb, float yb, float zb,
                                out float ground, out float up)
    {
        ground = up = 0f;
        if (cellA == 0 || cellB == 0)
            return false;
        float dx = (((cellB >> 24) & 0xFF) - (float)((cellA >> 24) & 0xFF)) * LandblockSize + (xb - xa);
        float dy = (((cellB >> 16) & 0xFF) - (float)((cellA >> 16) & 0xFF)) * LandblockSize + (yb - ya);
        ground = MathF.Sqrt(dx * dx + dy * dy);
        up = zb - za;
        return true;
    }

    /// <summary>"1.42 m away (0.31 m above it)", or "an unknown distance away" when it couldn't be read.</summary>
    public static string DistanceText(bool known, float ground, float up)
    {
        if (!known)
            return "an unknown distance away";
        string g = ground.ToString("0.00", CultureInfo.InvariantCulture);
        float a = MathF.Abs(up);
        if (a < 0.05f)
            return $"{g} m away";
        string u = a.ToString("0.00", CultureInfo.InvariantCulture);
        return $"{g} m away ({u} m {(up < 0 ? "above" : "below")} it)";
    }

    /// <summary>"open 1043 ms", or "open for an unknown time" (this container's open wasn't seen).</summary>
    public static string OpenText(long openMs) =>
        openMs < 0 ? "open for an unknown time" : $"open {openMs.ToString(CultureInfo.InvariantCulture)} ms";

    /// <summary>
    /// The log line. <paramref name="callers"/> is the stack sweep as LogoffOriginProbe writes it
    /// (" acclient.exe+0x..." per frame, or " &lt;none&gt;").
    /// </summary>
    public static string Line(int number, uint container, string name, long openMs, bool distanceKnown, float ground,
                              float up, uint engineGroundContainer, int busy, uint selected, string callers)
    {
        string engine = engineGroundContainer == container ? "this one"
            : engineGroundContainer == 0 ? "none" : $"0x{engineGroundContainer:X8}";
        return $"LootWindowProbe: #{number} AC's loot window was hidden while it held 0x{container:X8} '{name}', so the " +
               $"client uses that container now (the server closes it). It was {OpenText(openMs)}; the character is " +
               $"{DistanceText(distanceKnown, ground, up)}; engine's open container: {engine}; busy {busy}; " +
               $"selected 0x{selected:X8}. acclient callers (may include stale frames):{callers}";
    }

    /// <summary>The flight recorder note: the same event in at most <see cref="FlightNoteCap"/> characters.</summary>
    public static string FlightNote(int number, uint container, long openMs, bool distanceKnown, float ground, float up)
    {
        string where = distanceKnown ? ground.ToString("0.0", CultureInfo.InvariantCulture) + " m away" : "distance unknown";
        string note = $"loot window hidden holding 0x{container:X8}: client uses it ({OpenText(openMs)}, {where}) " +
                      $"- LootWindowProbe #{number}";
        return note.Length <= FlightNoteCap ? note : note.Substring(0, FlightNoteCap);
    }

    /// <summary>Whether event <paramref name="number"/> (1-based) still gets its line.</summary>
    public static bool Writes(int number) => number >= 1 && number <= MaxLines;

    /// <summary>The one line written when the cap is reached; null for every other event.</summary>
    public static string? CapLine(int number) =>
        number == MaxLines + 1
            ? $"LootWindowProbe: {MaxLines} events written this session; the rest are counted only (the flight recorder still gets its note)."
            : null;
}
