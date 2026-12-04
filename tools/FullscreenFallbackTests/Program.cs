using RynthCore.Engine.D3D9;
using P = RynthCore.Engine.D3D9.FullscreenFallbackPolicy;

namespace FullscreenFallbackTests;

/// <summary>The full screen fallback's rules (FullscreenFallbackPolicy).</summary>
internal static class Program
{
    private static int _checks, _failed;
    private static string _case = "";

    private const int DeviceLost = unchecked((int)0x88760868);   // D3DERR_DEVICELOST
    private const int NotAvailable = unchecked((int)0x8876086A); // D3DERR_NOTAVAILABLE

    // AC's world-entry Reset on a test PC (2026-12-04): 2560x1440 X8R8G8B8, 1 buffer, DISCARD,
    // hwnd 0x15C0A30, exclusive, auto depth D24S8, flags 0, refresh 0 (default), interval ONE.
    private static int[] WorldEntry() => [2560, 1440, 22, 1, 0, 0, 1, 0x15C0A30, 0, 1, 75, 0, 0, 1];

    private static int Main()
    {
        RetriesOnlyARefusedExclusiveReset();
        LaterExclusiveResetsGoBorderlessAtOnce();
        BorderlessKeepsEverythingButWindowedAndRate();
        AcsCopyIsNotTouched();
        DisplayFormatTry();
        ShortBuffersAreRefused();

        Console.WriteLine(_failed == 0 ? $"PASS ({_checks} assertions)" : $"FAIL ({_failed} of {_checks} assertions)");
        return _failed == 0 ? 0 : 1;
    }

    private static void Case(string name) { _case = name; Console.WriteLine("ok   " + name); }

    private static void Check(bool ok, string what)
    {
        _checks++;
        if (ok) return;
        _failed++;
        Console.WriteLine($"FAIL {_case}: {what}");
    }

    private static void RetriesOnlyARefusedExclusiveReset()
    {
        Case("retry borderless only for an exclusive Reset refused as an invalid call");
        int[] pp = WorldEntry();
        Check(P.AsksExclusive(pp), "AC's world-entry Reset asks for exclusive full screen");
        Check(P.ShouldRetryBorderless(P.D3DERR_INVALIDCALL, true), "refused exclusive -> retry");
        Check(!P.ShouldRetryBorderless(0, true), "an exclusive Reset that worked stays exclusive");
        Check(!P.ShouldRetryBorderless(DeviceLost, true), "a lost device is AC's to retry (not in the foreground yet)");
        Check(!P.ShouldRetryBorderless(NotAvailable, true), "only the invalid call seen on the PC");
        Check(!P.ShouldRetryBorderless(P.D3DERR_INVALIDCALL, false), "a windowed Reset is never changed");
        pp[P.Windowed] = 1;
        Check(!P.AsksExclusive(pp), "Windowed=TRUE is not exclusive");
    }

    private static void LaterExclusiveResetsGoBorderlessAtOnce()
    {
        Case("after one refusal, exclusive Resets go borderless without another try");
        Check(P.Decide(true, false) == P.Plan.AsAsked, "first exclusive Reset: d3d9 gets AC's request");
        Check(P.Decide(true, true) == P.Plan.BorderlessAtOnce, "later exclusive Reset: borderless at once");
        Check(P.Decide(false, true) == P.Plan.AsAsked, "a windowed Reset is passed as asked, refusal or not");
        Check(P.Decide(false, false) == P.Plan.AsAsked, "windowed, no refusal: as asked");
    }

    private static void BorderlessKeepsEverythingButWindowedAndRate()
    {
        Case("the borderless parameters: windowed, rate 0, the rest as AC asked");
        int[] asked = WorldEntry();
        asked[P.RefreshRate] = 60;
        int[] into = new int[P.ParamCount];
        P.MakeBorderless(asked, into, displayFormat: false);
        Check(into[P.Windowed] == 1, "windowed");
        Check(into[P.RefreshRate] == 0, "refresh rate 0 (required windowed)");
        Check(into[P.BackBufferWidth] == 2560 && into[P.BackBufferHeight] == 1440, "same back buffer size");
        Check(into[P.BackBufferFormat] == 22, "same format");
        for (int i = 0; i < P.ParamCount; i++)
            if (i is not (P.Windowed or P.RefreshRate))
                Check(into[i] == asked[i], $"dword {i} kept");
    }

    private static void AcsCopyIsNotTouched()
    {
        Case("AC's own parameters stay as it asked");
        int[] asked = WorldEntry();
        int[] before = (int[])asked.Clone();
        int[] into = new int[P.ParamCount];
        P.MakeBorderless(asked, into, displayFormat: true);
        Check(asked.SequenceEqual(before), "the request is unchanged");
    }

    private static void DisplayFormatTry()
    {
        Case("a second try in the desktop's format only for other formats");
        int[] asked = WorldEntry();
        Check(!P.WorthDisplayFormatTry(asked), "X8R8G8B8 is the desktop's already");
        asked[P.BackBufferFormat] = P.FormatA8R8G8B8;
        Check(!P.WorthDisplayFormatTry(asked), "A8R8G8B8 neither");
        asked[P.BackBufferFormat] = 23;   // D3DFMT_R5G6B5, a 16-bit colour setting
        Check(P.WorthDisplayFormatTry(asked), "16-bit: worth the second try");
        int[] into = new int[P.ParamCount];
        P.MakeBorderless(asked, into, displayFormat: true);
        Check(into[P.BackBufferFormat] == 0, "D3DFMT_UNKNOWN = the desktop's format");
        Check(into[P.Windowed] == 1 && into[P.RefreshRate] == 0, "still borderless");
    }

    private static void ShortBuffersAreRefused()
    {
        Case("a short buffer is never read as parameters");
        Check(!P.AsksExclusive(new int[13]), "13 dwords: not a request");
        bool threw = false;
        try { P.MakeBorderless(new int[13], new int[P.ParamCount], false); }
        catch (ArgumentException) { threw = true; }
        Check(threw, "MakeBorderless refuses 13 dwords");
    }
}
