using RynthCore.Engine.Compatibility;

namespace EngineRobustnessTests;

// The relog crash guard: the player's qualities stay shut from a logout to the next PlayerDesc.
internal static partial class Program
{
    private static void RunPlayerDescWaitTests()
    {
        _case = "relog guard";
        const long max = PlayerDescWait.FallbackMs;
        var w = new PlayerDescWait();
        Check(!w.IsUnsettled(1_000, 0), "no logout yet (injected before the first login): open");

        w.Begin(100_000);
        Check(w.IsUnsettled(100_001, 0), "just logged out: shut");
        Check(w.IsUnsettled(100_000 + 10 * max, 0), "any time at character select: still shut");
        Check(w.IsUnsettled(100_000 + 10 * max, 50_000), "the old character's LoginComplete doesn't count");
        w.Arrived();
        Check(!w.IsUnsettled(100_000 + 10 * max, 0), "PlayerDesc arrived: open");

        w.Begin(200_000);
        Check(w.IsUnsettled(500_000 + max - 1, 500_000), "PlayerDesc late after LoginComplete: still shut");
        Check(!w.IsUnsettled(500_000 + max, 500_000), "no PlayerDesc for 30 s after LoginComplete: open again");
        Check(!w.IsUnsettled(500_001, 0), "...and it stays open until the next logout");
        w.Begin(900_000);
        Check(w.IsUnsettled(900_001, 500_000), "the next logout shuts it again");
    }
}
