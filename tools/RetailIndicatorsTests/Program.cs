using RynthCore.Engine.Compatibility;

namespace RetailIndicatorsTests;

/// <summary>IndicatorsHidePolicy: which elements, and when, alone and over a model of AC's floaty indicators window.</summary>
internal static class Program
{
    private static int _checks, _failed;

    private const int Floaty = IndicatorsHidePolicy.FloatyIndicatorsType, Strip = IndicatorsHidePolicy.IndicatorsType;
    private const int GamePlayRoot = 0x10000003, PanelHost = 0x10000033, Toolbar = 0x10000007;

    private static int Main()
    {
        Targets();
        Steps();
        Model();
        Console.WriteLine($"{_checks} check(s), {_failed} failed.");
        return _failed == 0 ? 0 : 1;
    }

    private static void Check(bool ok, string what)
    {
        _checks++;
        if (ok) { Console.WriteLine("[PASS] " + what); return; }
        _failed++;
        Console.WriteLine("[FAIL] " + what);
    }

    private static void Targets()
    {
        Check(Floaty == 0x10000052 && Strip == 0x1000000A, "the classes: gmFloatyIndicatorsUI 0x10000052, gmIndicatorsUI 0x1000000A");
        Check(IndicatorsHidePolicy.IsTarget(Floaty, insideFloaty: false, parentType: 0), "the floaty window is hidden");
        Check(IndicatorsHidePolicy.IsTarget(Floaty, insideFloaty: false, parentType: GamePlayRoot), "the floaty window, whatever its parent");
        Check(!IndicatorsHidePolicy.IsTarget(Strip, insideFloaty: true, parentType: Floaty), "never the strip inside the floaty window");
        Check(IndicatorsHidePolicy.IsTarget(Strip, insideFloaty: false, parentType: GamePlayRoot), "a docked strip (no floaty around it) is hidden");
        Check(!IndicatorsHidePolicy.IsTarget(Strip, insideFloaty: false, parentType: PanelHost),
            "never a strip that is a panel container's panel (hiding it would close the panel)");
        foreach (int host in new[] { 0x1000004F, 0x10000008, 0x1000004E, 0x10000033, 0x10000054 })
            Check(IndicatorsHidePolicy.IsPanelContainer(host), $"0x{host:X8} is a panel container");
        Check(!IndicatorsHidePolicy.IsPanelContainer(Toolbar) && !IndicatorsHidePolicy.IsPanelContainer(0), "the toolbar and no parent aren't");
        Check(!IndicatorsHidePolicy.IsTarget(Toolbar, false, 0) && !IndicatorsHidePolicy.IsTarget(0, false, 0), "nothing else is ever a target");
    }

    private static void Steps()
    {
        Check(IndicatorsHidePolicy.Decide(true, true, false) == IndicatorsStep.Hide, "on and shown -> hide");
        Check(IndicatorsHidePolicy.Decide(true, true, true) == IndicatorsStep.Hide, "on, AC showed it again -> hide again");
        Check(IndicatorsHidePolicy.Decide(true, false, true) == IndicatorsStep.None, "on and hidden -> nothing");
        Check(IndicatorsHidePolicy.Decide(true, false, false) == IndicatorsStep.None, "on, AC's own hidden twin -> left alone");
        Check(IndicatorsHidePolicy.Decide(false, false, true) == IndicatorsStep.Show, "off, RynthCore hid it -> shown again");
        Check(IndicatorsHidePolicy.Decide(false, true, true) == IndicatorsStep.Forget, "off, AC already showed it -> forgotten");
        Check(IndicatorsHidePolicy.Decide(false, false, false) == IndicatorsStep.None, "off, AC's hidden twin -> never shown");
        Check(IndicatorsHidePolicy.Decide(false, true, false) == IndicatorsStep.None, "off and shown, never touched -> nothing");
    }

    /// <summary>The floaty window (shown) and the docked twin (hidden by AC), each frame through the policy.</summary>
    private sealed class El
    {
        public bool Visible, HiddenByUs;
        public int Calls;
        public void Tick(bool want)
        {
            switch (IndicatorsHidePolicy.Decide(want, Visible, HiddenByUs))
            {
                case IndicatorsStep.Hide: Visible = false; HiddenByUs = true; Calls++; break;
                case IndicatorsStep.Show: Visible = true; HiddenByUs = false; Calls++; break;
                case IndicatorsStep.Forget: HiddenByUs = false; break;
            }
        }
    }

    private static void Model()
    {
        var floaty = new El { Visible = true };
        var docked = new El { Visible = false };   // AC shows one of the twins
        for (int f = 0; f < 3; f++) { floaty.Tick(false); docked.Tick(false); }
        Check(floaty.Visible && floaty.Calls == 0 && docked.Calls == 0, "off: nothing is ever called");

        floaty.Tick(true); docked.Tick(true);
        Check(!floaty.Visible && floaty.Calls == 1 && !docked.Visible && docked.Calls == 0, "on: the shown window hides, its hidden twin is left alone");
        floaty.Tick(true);
        Check(floaty.Calls == 1, "and stays hidden without another call");
        floaty.Visible = true;   // AC shows it again (a UI reload)
        floaty.Tick(true);
        Check(!floaty.Visible && floaty.Calls == 2, "AC shows it again: hidden again");

        floaty.Tick(false); docked.Tick(false);
        Check(floaty.Visible && !floaty.HiddenByUs && floaty.Calls == 3, "off again: shown once");
        Check(!docked.Visible && docked.Calls == 0, "the twin AC hid stays hidden");
        floaty.Tick(false);
        Check(floaty.Calls == 3, "and nothing after");
    }
}
