using RynthCore.Engine.Compatibility;
using R = RynthCore.Engine.Compatibility.LootWindowCloseReport;

namespace LootWindowProbeTests;

/// <summary>
/// What the loot window probe writes (LootWindowCloseReport.cs). AC's loot window uses the
/// container it holds when something hides it, and that Use closes the container on the server:
/// 700 times in the 7-11 Nov 2026 recordings, 8 of them chests the looter then left half looted.
/// The probe's lines have to say how far the character was and which client code hid the window.
/// </summary>
internal static class Program
{
    private static int _checks, _failed;
    private static string _case = "";

    private static int Main()
    {
        DistanceInOneCell();
        DistanceAcrossLandblocks();
        DistanceIndoors();
        NoDistanceOutOfTheWorld();
        DistanceWording();
        OpenWording();
        TheLine();
        TheFlightNoteFits();
        TheCap();

        Console.WriteLine($"{_checks} check(s), {_failed} failed.");
        return _failed == 0 ? 0 : 1;
    }

    private static void Check(bool ok, string what)
    {
        _checks++;
        if (ok) return;
        _failed++;
        Console.WriteLine($"[FAIL] {_case}: {what}");
    }

    private static void Near(float actual, float expected, string what) =>
        Check(MathF.Abs(actual - expected) < 0.001f, $"{what}: expected {expected}, got {actual}");

    private static void Eq(string actual, string expected, string what) =>
        Check(actual == expected, $"{what}: expected '{expected}', got '{actual}'");

    private static void DistanceInOneCell()
    {
        _case = nameof(DistanceInOneCell);
        // A 3-4-5 triangle on the ground, the container 0.5 m lower than the character.
        Check(R.Distance(0x12C10002, 10f, 20f, 6f, 0x12C10002, 13f, 24f, 5.5f, out float ground, out float up), "known");
        Near(ground, 5f, "ground");
        Near(up, -0.5f, "up");
    }

    private static void DistanceAcrossLandblocks()
    {
        _case = nameof(DistanceAcrossLandblocks);
        // The character at the east edge of landblock 12C1, the container just inside 13C1: 2 m apart.
        Check(R.Distance(0x12C10038, 191f, 50f, 0f, 0x13C10001, 1f, 50f, 0f, out float ground, out _), "east-west known");
        Near(ground, 2f, "east-west");
        // The same going north: C1 to C2.
        Check(R.Distance(0x12C10008, 50f, 190.5f, 0f, 0x12C20001, 50f, 0.5f, 0f, out ground, out _), "north-south known");
        Near(ground, 2f, "north-south");
        // And back the other way, so the sign of the landblock step doesn't matter.
        Check(R.Distance(0x13C10001, 1f, 50f, 0f, 0x12C10038, 191f, 50f, 0f, out ground, out _), "reverse known");
        Near(ground, 2f, "reverse");
    }

    private static void DistanceIndoors()
    {
        _case = nameof(DistanceIndoors);
        // Dungeon cells (low word 0x0100 and up) of one landblock share its origin.
        Check(R.Distance(0x12C10102, 30f, -40f, -12f, 0x12C1011A, 30f, -37f, -6f, out float ground, out float up), "known");
        Near(ground, 3f, "ground");
        Near(up, 6f, "up");
    }

    private static void NoDistanceOutOfTheWorld()
    {
        _case = nameof(NoDistanceOutOfTheWorld);
        Check(!R.Distance(0, 1f, 1f, 1f, 0x12C10002, 1f, 1f, 1f, out _, out _), "no character cell");
        Check(!R.Distance(0x12C10002, 1f, 1f, 1f, 0, 1f, 1f, 1f, out _, out _), "no container cell");
    }

    private static void DistanceWording()
    {
        _case = nameof(DistanceWording);
        Eq(R.DistanceText(false, 3f, 1f), "an unknown distance away", "unknown");
        Eq(R.DistanceText(true, 1.418f, 0.01f), "1.42 m away", "level");
        // up is the container's height over the character: negative means the character is above it.
        Eq(R.DistanceText(true, 0.6f, -0.31f), "0.60 m away (0.31 m above it)", "in the air");
        Eq(R.DistanceText(true, 2f, 1.5f), "2.00 m away (1.50 m below it)", "below");
    }

    private static void OpenWording()
    {
        _case = nameof(OpenWording);
        Eq(R.OpenText(1043), "open 1043 ms", "known");
        Eq(R.OpenText(0), "open 0 ms", "zero");
        Eq(R.OpenText(-1), "open for an unknown time", "unknown");
    }

    private static void TheLine()
    {
        _case = nameof(TheLine);
        const string callers = " acclient.exe+0xCCB66 acclient.exe+0x63A10";
        string line = R.Line(7, 0x8029C111, "Unearthed Cache", 2034, true, 1.2f, 0f, 0x8029C111, 0, 0x80005581, callers);
        Check(line.StartsWith("LootWindowProbe: #7 ", StringComparison.Ordinal), "starts with the tag and number");
        Check(line.Contains("0x8029C111 'Unearthed Cache'", StringComparison.Ordinal), "names the container");
        Check(line.Contains("open 2034 ms", StringComparison.Ordinal), "how long it was open");
        Check(line.Contains("1.20 m away", StringComparison.Ordinal), "the distance");
        Check(line.Contains("engine's open container: this one", StringComparison.Ordinal), "the engine agrees it is open");
        Check(line.Contains("selected 0x80005581", StringComparison.Ordinal), "the selection");
        Check(line.EndsWith(callers, StringComparison.Ordinal), "ends with the callers");

        Check(R.Line(1, 0x80000001, "?", -1, false, 0f, 0f, 0, 1, 0, " <none>")
                .Contains("engine's open container: none", StringComparison.Ordinal), "no open container");
        Check(R.Line(1, 0x80000001, "?", -1, false, 0f, 0f, 0x80000002, 1, 0, " <none>")
                .Contains("engine's open container: 0x80000002", StringComparison.Ordinal), "another open container");
    }

    private static void TheFlightNoteFits()
    {
        _case = nameof(TheFlightNoteFits);
        string note = R.FlightNote(12, 0x8004AC55, 1045, true, 0.6f, 0f);
        Eq(note, "loot window hidden holding 0x8004AC55: client uses it (open 1045 ms, 0.6 m away) - LootWindowProbe #12", "the note");
        Check(note.Length <= R.FlightNoteCap, $"fits ({note.Length})");

        // The longest it can get: unknown distance, a long open, a five-digit number.
        string longest = R.FlightNote(99999, 0xFFFFFFFF, 123_456_789, false, 0f, 0f);
        Check(longest.Length <= R.FlightNoteCap, $"the longest fits ({longest.Length})");
        Check(longest.Contains("0xFFFFFFFF", StringComparison.Ordinal), "the longest still names the container");

        string unknownOpen = R.FlightNote(3, 0x80000001, -1, true, 12.34f, 0f);
        Check(unknownOpen.Contains("open for an unknown time, 12.3 m away", StringComparison.Ordinal), "unknown open time");
        Check(unknownOpen.Length <= R.FlightNoteCap, $"unknown open fits ({unknownOpen.Length})");
    }

    private static void TheCap()
    {
        _case = nameof(TheCap);
        Check(!R.Writes(0), "event 0 doesn't exist");
        Check(R.Writes(1), "the first writes");
        Check(R.Writes(R.MaxLines), "the last one under the cap writes");
        Check(!R.Writes(R.MaxLines + 1), "the next doesn't");
        Check(R.CapLine(R.MaxLines) == null, "no cap line at the cap");
        Check(R.CapLine(R.MaxLines + 1) != null, "one cap line just past it");
        Check(R.CapLine(R.MaxLines + 2) == null, "and never again");
    }
}
