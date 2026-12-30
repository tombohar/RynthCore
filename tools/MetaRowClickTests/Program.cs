using System.Collections;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using ImGuiNET;

namespace MetaRowClickTests;

/// <summary>See the csproj. The engine's types are internal: reached by reflection.</summary>
internal static unsafe class Program
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly Assembly Engine = Assembly.Load("RynthCore.Engine");
    private static int _checks, _failed;

    private static object _face = null!, _source = null!;
    private static Type _ruleType = null!, _payloadType = null!;
    private static readonly Vector2 WinPos = new(20, 20), WinSize = new(560, 520);

    private static int Main()
    {
        ImGui.SetCurrentContext(ImGui.CreateContext());
        ImGuiIOPtr io = ImGui.GetIO();
        io.NativePtr->IniFilename = null;
        io.DisplaySize = new Vector2(1000, 800);
        ImFontPtr font = io.Fonts.AddFontDefault();
        io.Fonts.GetTexDataAsRGBA32(out IntPtr _, out int _, out int _);
        io.Fonts.SetTexID((IntPtr)1);
        io.NativePtr->FontDefault = font.NativePtr;

        _ruleType = Type("RynthCore.Engine.UI.Data.MetaRuleDto");
        _payloadType = Type("RynthCore.Engine.UI.Data.MetaPayload");
        _source = Type("RynthCore.Engine.UI.Data.UiSources").GetField("Meta", Any)!.GetValue(null)!;
        _face = Activator.CreateInstance(Type("RynthCore.Engine.ImGuiBackend.Panels.MetaFace"), nonPublic: true)!;

        // Two states; "Default" has three rules, "Hunt" two.
        Publish(("Default", "a"), ("Default", "b"), ("Default", "c"), ("Hunt", "d"), ("Hunt", "e"));
        Frames(5);

        Click("b", "##up");
        Eq(Order(), "b a c d e", "up arrow, held a few frames: the rule moves up");
        Click("b", "##dn");
        Eq(Order(), "a b c d e", "down arrow moves it back");
        Click("a", "##up");
        Eq(Order(), "a b c d e", "the first rule of its state stays (no move into another state)");
        Click("d", "##up");
        Eq(Order(), "a b c d e", "the first rule of the next state stays too");
        Click("e", "##up");
        Eq(Order(), "a b c e d", "a move in the second state");
        if (FindButton("c", "##up", out _))
        {
            Press(); Press();
            Eq(Order(), "c a b e d", "two clicks in one place move the same rule twice, not back again");
            Press();
            Eq(Order(), "c a b e d", "a third stops at the top of the state");
        }
        else Fail("the third rule's up arrow isn't on screen");
        Click("c", "##dn"); Click("c", "##dn");
        Eq(Order(), "a b c e d", "and back down");
        Click("a", "##dup");
        Eq(Order(), "a a b c e d", "duplicate");
        Click("c", "##del");
        Click("c", "Delete?##del");
        Eq(Order(), "a a b e d", "delete, on its second click");

        Console.WriteLine($"{_checks} checks, {_failed} failed");
        return _failed == 0 ? 0 : 1;
    }

    // ── The window ──────────────────────────────────────────────────────

    private static Vector2 _mouse;
    private static bool _down;

    private static void Frames(int n = 1)
    {
        ImGuiIOPtr io = ImGui.GetIO();
        for (int i = 0; i < n; i++)
        {
            io.AddMousePosEvent(_mouse.X, _mouse.Y);
            io.AddMouseButtonEvent(0, _down);
            io.DeltaTime = 1 / 60f;
            ImGui.NewFrame();
            ImGui.SetNextWindowPos(WinPos);
            ImGui.SetNextWindowSize(WinSize);
            ImGui.Begin("Meta", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoSavedSettings);
            _face.GetType().GetMethod("Draw", Any)!.Invoke(_face, null);
            ImGui.End();
            ImGui.EndFrame();
        }
    }

    /// <summary>Moves the mouse over the rule's row, then onto the button, and clicks it: 4 frames down.</summary>
    private static void Click(string rule, string button)
    {
        if (!FindButton(rule, button, out Vector2 at)) { Fail($"{button} of rule '{rule}' isn't on screen"); return; }
        _mouse = at;
        Press();
        _mouse = new Vector2(1, 1); Frames(2);
    }

    /// <summary>A click where the mouse is: 4 frames down.</summary>
    private static void Press()
    {
        Frames(3);
        _down = true; Frames(4);
        _down = false; Frames(3);
    }

    /// <summary>The place of a row's button: the mouse sweeps the list's right side until ImGui says that button is under it.</summary>
    private static bool FindButton(string rule, string button, out Vector2 at)
    {
        uint want = ButtonId(Rules().Cast<object>().ToList().FindIndex(r => Name(r) == rule), button);
        for (float y = WinPos.Y + 40; y < WinPos.Y + WinSize.Y; y += 5)
            for (float x = WinPos.X + WinSize.X - 4; x > WinPos.X + WinSize.X - 130; x -= 8)
            {
                _mouse = at = new Vector2(x, y);
                Frames(2);
                if (igGetHoveredID() == want) return true;
            }
        at = default;
        return false;
    }

    /// <summary>ImGui's id of a row's button: the list's child window, the rule's index, the button.</summary>
    private static uint ButtonId(int index, string button)
    {
        uint meta = igImHashStr("Meta", 0, 0);
        uint list = igImHashStr($"Meta/##meta_rules_{igImHashStr("##meta_rules", 0, meta):X8}", 0, 0);
        return igImHashStr(button, 0, igImHashData(&index, 4, list));
    }

    [DllImport("cimgui", CallingConvention = CallingConvention.Cdecl)] private static extern uint igGetHoveredID();
    [DllImport("cimgui", CallingConvention = CallingConvention.Cdecl)] private static extern uint igImHashStr(string data, nuint size, uint seed);
    [DllImport("cimgui", CallingConvention = CallingConvention.Cdecl)] private static extern uint igImHashData(void* data, nuint size, uint seed);

    // ── The meta ────────────────────────────────────────────────────────

    private static void Publish(params (string State, string Name)[] rules)
    {
        object payload = Activator.CreateInstance(_payloadType, nonPublic: true)!;
        var list = (IList)_payloadType.GetProperty("Rules", Any)!.GetValue(payload)!;
        foreach (var (state, name) in rules)
        {
            object r = Activator.CreateInstance(_ruleType, nonPublic: true)!;
            _ruleType.GetProperty("State", Any)!.SetValue(r, state);
            _ruleType.GetProperty("Name", Any)!.SetValue(r, name);
            _ruleType.GetProperty("Condition", Any)!.SetValue(r, 1);
            list.Add(r);
        }
        _source.GetType().GetMethod("Publish", Any)!.Invoke(_source, new[] { payload });
    }

    private static IList Rules()
    {
        object data = _face.GetType().GetField("_data", Any)!.GetValue(_face)!;
        return (IList)_payloadType.GetProperty("Rules", Any)!.GetValue(data)!;
    }

    private static string Name(object rule) => (string)_ruleType.GetProperty("Name", Any)!.GetValue(rule)!;
    private static string Order() => string.Join(' ', Rules().Cast<object>().Select(Name));

    private static Type Type(string name) => Engine.GetType(name) ?? throw new InvalidOperationException(name + " not found");

    private static void Eq(string got, string want, string what)
    {
        _checks++;
        if (got == want) { Console.WriteLine($"  ok    {what}"); return; }
        _failed++;
        Console.WriteLine($"  FAIL  {what}: got '{got}', want '{want}'");
    }

    private static void Fail(string what) { _checks++; _failed++; Console.WriteLine($"  FAIL  {what}"); }
}
