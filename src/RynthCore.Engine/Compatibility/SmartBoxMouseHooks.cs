// ============================================================================
//  RynthCore.Engine - Compatibility/SmartBoxMouseHooks.cs
//  A middle-click on the 3D view picks the object under the cursor for plugins
//  (PlayerPicks MiddleClick, plugin API v100 GetPlayerPick; 2026-11-28, for an
//  appraisal window), without changing AC's selection.
//
//  The click: the game window's own WM_MBUTTONDOWN / WM_MBUTTONUP, the ones
//  RynthCore's windows didn't take (Win32Backend.WndProcHook calls OnGameMouse
//  after its ImGui capture). AC's UI never sees a plain middle press: retail
//  binds the middle button to CameraInstantMouseLook (CameraControls) as well as
//  SelectMid (MouseCommands), and the camera binding takes the press, so the 3D
//  view gets no SelectMid (action 9); only a middle DOUBLE-click arrives there,
//  as SelectDblMid (action 12). The live logs of 2026-11-28 16:45 showed it:
//  actions 7 (SelectLeft) and 10 (SelectDblLeft) for left clicks, 12 once, never
//  9. So a click is: down, then up within ClickMaxMs, the cursor never more than
//  ClickMaxMovePx from the press. A middle drag is mouse look, and while mouse
//  look is on AC warps the cursor to the screen centre on every move
//  (CInputManager_WIN32::GetInput 0x0068A830, SetCursorPos), so a drag always
//  moves it far: it never picks.
//
//  Where: AC's own answer, AcMouseOver (the UI manager's element under the
//  mouse). World (or Unknown, the manager not seen yet): the 3D view's object
//  below. One of AC's windows: the item whose icon is under the cursor (a pack,
//  a corpse, a vendor, the paper doll), by AC's own InqDropIconInfo as its
//  tooltip uses (UiElementHooks.TryIdentifyElement); anything else there (the
//  chat, a button) picks nothing, never the world object behind the window.
//
//  What: UIElement_SmartBoxWrapper (AC's 3D view element) keeps its hover
//  find's answer at +0x60C. Every Global_Loop (0x004E62B0, every frame) the
//  wrapper asks SmartBox::find_object for the object under the cursor; its
//  RecvNotice_SmartBoxObjectFound (0x004E6760, this = wrapper+0x5F8) keeps the
//  answer at this+0x14 (it lights that object and shows its name tooltip). Read
//  at the press, before AC handles it. The live logs confirmed the offset (the
//  names under the cursor: an arena sign, a bell, the player, a corpse).
//  The wrapper itself comes from that Global_Loop (hooked only to note `this`)
//  and from its MouseDown/MouseUp (0x004E6390/0x004E64B0, thiscall x, y,
//  action, ret 0Ch; logged for the first clicks, the action numbers above).
//
//  Pattern only (like RetailToolbarHooks): a guessed address for a hook target
//  is worse than no middle-click pick. AC's main thread; never throws into AC.
// ============================================================================

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using RynthCore.Engine.Hooking;

namespace RynthCore.Engine.Compatibility;

internal static unsafe class SmartBoxMouseHooks
{
    private const int MouseDownFallbackVa = 0x004E6390;
    private const int MouseUpFallbackVa = 0x004E64B0;
    private const int GlobalLoopFallbackVa = 0x004E62B0;

    // tools/pe_pattern.py GEN, unique in the live acclient.exe window (2026-11-28).
    // push ebx; mov ebx,[esp+8]; push ebp; mov ebp,[esp+14h]; push esi; push edi; mov edi,[esp+18h]; push ebp
    private static readonly byte?[] MouseDownPattern =
    [
        0x53, 0x8B, 0x5C, 0x24, 0x08, 0x55, 0x8B, 0x6C, 0x24, 0x14, 0x56, 0x57, 0x8B, 0x7C, 0x24, 0x18, 0x55,
    ];
    private static readonly byte?[] MouseUpPattern =
    [
        0x53, 0x8B, 0x5C, 0x24, 0x0C, 0x55, 0x8B, 0x6C, 0x24, 0x0C, 0x56, 0x57, 0x8B, 0x7C, 0x24, 0x1C,
        0x57, 0x53, 0x55, 0x8B, 0xF1, 0xE8, null, null, null, null, 0x8B,
    ];
    // push esi; mov esi,ecx; mov ecx,[esi+5FCh]; test ecx,ecx; push edi  (thiscall, no arguments, ret)
    private static readonly byte?[] GlobalLoopPattern =
    [
        0x56, 0x8B, 0xF1, 0x8B, 0x8E, 0xFC, 0x05, 0x00, 0x00, 0x85, 0xC9, 0x57,
    ];

    /// <summary>UIElement_SmartBoxWrapper: the object under the cursor (its hover find's last answer).</summary>
    private const int HoveredObjectOffset = 0x60C;

    /// <summary>UIElement_UIItem, an item's icon in AC's windows (GetUIElementType 0x004E1D60), and its object id.</summary>
    private const int UIItemType = 0x10000032, UIItemObjectOffset = 0x5FC;

    private const long ClickMaxMs = 600;
    private const int ClickMaxMovePx = 6;

    private const uint WM_MOUSEMOVE = 0x0200, WM_MBUTTONDOWN = 0x0207, WM_MBUTTONUP = 0x0208, WM_MBUTTONDBLCLK = 0x0209;

    private static IntPtr _originalDown, _originalUp, _originalLoop;
    private static string _statusMessage = "Not probed yet.";
    private static int _actionsLogged, _clicksLogged;

    /// <summary>AC's 3D view element (main thread; it lives as long as the game-play UI).</summary>
    private static IntPtr _wrapper;

    // The middle press in progress (main thread only).
    private static bool _midDown, _midMoved;
    private static uint _midId;
    private static string _midSource = "world";
    private static int _midX, _midY;
    private static long _midAtMs;

    public static bool IsInstalled { get; private set; }
    public static string StatusMessage => _statusMessage;

    public static void Initialize()
    {
        if (IsInstalled) return;
        if (!AcClientModule.TryReadTextSection(out AcClientTextSection text))
        {
            _statusMessage = "acclient.exe not available.";
            return;
        }

        var down = HookResolver.Resolve(text, "SmartBoxMouseHooks.UIElement_SmartBoxWrapper::MouseDown", MouseDownPattern, MouseDownFallbackVa);
        var up = HookResolver.Resolve(text, "SmartBoxMouseHooks.UIElement_SmartBoxWrapper::MouseUp", MouseUpPattern, MouseUpFallbackVa);
        var loop = HookResolver.Resolve(text, "SmartBoxMouseHooks.UIElement_SmartBoxWrapper::Global_Loop", GlobalLoopPattern, GlobalLoopFallbackVa);
        if (!loop.Success || loop.Source != HookResolver.ResolveSource.PatternScan)
        {
            _statusMessage = $"Global_Loop not found by pattern ({loop.Detail}); middle-click picks off.";
            RynthLog.Compat($"SmartBoxMouseHooks: {_statusMessage}");
            return;
        }

        try
        {
            delegate* unmanaged[Thiscall]<IntPtr, void> loopDetour = &GlobalLoopDetour;
            MinHook.Hook(loop.Address, (IntPtr)loopDetour, out _originalLoop);
            IsInstalled = true;
            string extra = "";
            // The click logs only (which action numbers AC sends the 3D view): optional.
            if (down.Success && down.Source == HookResolver.ResolveSource.PatternScan
                && up.Success && up.Source == HookResolver.ResolveSource.PatternScan)
            {
                delegate* unmanaged[Thiscall]<IntPtr, int, int, int, void> downDetour = &MouseDownDetour;
                MinHook.Hook(down.Address, (IntPtr)downDetour, out _originalDown);
                delegate* unmanaged[Thiscall]<IntPtr, int, int, int, void> upDetour = &MouseUpDetour;
                MinHook.Hook(up.Address, (IntPtr)upDetour, out _originalUp);
                extra = $", MouseDown @ 0x{down.Address.ToInt32():X8}, MouseUp @ 0x{up.Address.ToInt32():X8}";
            }
            _statusMessage = $"Hooked Global_Loop @ 0x{loop.Address.ToInt32():X8}{extra}.";
        }
        catch (Exception ex)
        {
            _statusMessage = $"hook threw {ex.GetType().Name}: {ex.Message}";
        }
        RynthLog.Compat($"SmartBoxMouseHooks: {_statusMessage}");
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvThiscall) })]
    private static void GlobalLoopDetour(IntPtr self)
    {
        if (self != IntPtr.Zero) _wrapper = self;
        ((delegate* unmanaged[Thiscall]<IntPtr, void>)_originalLoop)(self);
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvThiscall) })]
    private static void MouseDownDetour(IntPtr self, int x, int y, int action)
    {
        try { if (self != IntPtr.Zero) _wrapper = self; LogAction("down", self, x, y, action); } catch { }
        ((delegate* unmanaged[Thiscall]<IntPtr, int, int, int, void>)_originalDown)(self, x, y, action);
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvThiscall) })]
    private static void MouseUpDetour(IntPtr self, int x, int y, int action)
    {
        ((delegate* unmanaged[Thiscall]<IntPtr, int, int, int, void>)_originalUp)(self, x, y, action);
        try { LogAction("up", self, x, y, action); } catch { }
    }

    private static uint Hovered(IntPtr self) =>
        self == IntPtr.Zero ? 0u : unchecked((uint)Marshal.ReadInt32(self + HoveredObjectOffset));

    /// <summary>
    /// Win32Backend.WndProcHook: a mouse message on its way to AC (RynthCore's windows didn't take it).
    /// The middle button's press, moves and release make a click. AC's main thread; never throws.
    /// </summary>
    public static void OnGameMouse(uint msg, IntPtr lParam)
    {
        try
        {
            switch (msg)
            {
                case WM_MBUTTONDOWN:
                case WM_MBUTTONDBLCLK:
                    Press(lParam);
                    break;
                case WM_MOUSEMOVE:
                    if (_midDown && !_midMoved)
                    {
                        int x = (short)((long)lParam & 0xFFFF), y = (short)(((long)lParam >> 16) & 0xFFFF);
                        if (Math.Abs(x - _midX) > ClickMaxMovePx || Math.Abs(y - _midY) > ClickMaxMovePx) _midMoved = true;
                    }
                    break;
                case WM_MBUTTONUP:
                    Release(lParam);
                    break;
            }
        }
        catch { _midDown = false; }
    }

    private static void Press(IntPtr lParam)
    {
        _midDown = false;
        if (!IsInstalled) return;
        AcMouseOver.Sample s = AcMouseOver.Read();
        uint id;
        if (s.Target == AcMouseTarget.AcWindow)
        {
            // One of AC's windows: the item whose icon is under the cursor (a pack, a corpse, a vendor's
            // list, the paper doll), as AC identifies an icon for its tooltip. Live 2026-11-28: middle-
            // clicks in the pack read AcWindow, and the pack is where it matters most.
            // An item's own icon (UIElement_UIItem, type 0x10000032): its object id at +0x5FC
            // (Init_UIItem 0x004E1DA0; a spell shortcut's icon has 0 there and its spell at +0x600).
            // Live 2026-11-28 19:30: every pack press landed on one, and InqDropIconInfo had no answer
            // for it. AC's own SmartBoxWrapper::FindObject reads the same field off the same type.
            id = 0;
            if (s.TypeKnown && s.Type == UIItemType && ClientObjectHooks.IsReadableSpan(s.Element + UIItemObjectOffset, 4))
                id = unchecked((uint)Marshal.ReadInt32(s.Element + UIItemObjectOffset));
            if (id == 0 && (!UiElementHooks.TryIdentifyElement(s.Element, out id, out _) || id == 0))
            {
                LogClick($"press on AC's window element 0x{s.ElementId:X8} (type 0x{s.Type:X8}): no item under the cursor");
                return;
            }
            _midSource = "window";
        }
        else if (s.Target == AcMouseTarget.Nothing)
        {
            LogClick("press on nothing of AC's");
            return;
        }
        else
        {
            // The 3D view (or AC's UI state unreadable): the object its hover find has under the cursor.
            IntPtr w = _wrapper;
            if (w == IntPtr.Zero) { LogClick("press: AC's 3D view not seen yet"); return; }
            id = Hovered(w);
            _midSource = "world";
        }
        _midDown = true;
        _midMoved = false;
        _midId = id;
        _midX = (short)((long)lParam & 0xFFFF);
        _midY = (short)(((long)lParam >> 16) & 0xFFFF);
        _midAtMs = Environment.TickCount64;
    }

    private static void Release(IntPtr lParam)
    {
        if (!_midDown) return;
        _midDown = false;
        long held = Environment.TickCount64 - _midAtMs;
        int x = (short)((long)lParam & 0xFFFF), y = (short)(((long)lParam >> 16) & 0xFFFF);
        bool moved = _midMoved || Math.Abs(x - _midX) > ClickMaxMovePx || Math.Abs(y - _midY) > ClickMaxMovePx;
        if (held > ClickMaxMs || moved) { LogClick($"a middle drag ({held} ms{(moved ? ", moved" : "")}): mouse look, no pick"); return; }
        uint id = _midId != 0 || _midSource != "world" ? _midId : Hovered(_wrapper);
        if (id == 0) { LogClick("click on nothing"); return; }
        if (!ClientObjectHooks.TryGetWeenieObjectPtr(id, out _)) { LogClick($"click on 0x{id:X8}, gone"); return; }
        PlayerPicks.Record(id, PlayerPicks.Kind.MiddleClick, $"middle-click in the {_midSource}, held {held} ms");
    }

    private static void LogClick(string what)
    {
        if (Interlocked.Increment(ref _clicksLogged) <= 20)
            RynthLog.Compat($"SmartBoxMouseHooks: middle {what}");
    }

    /// <summary>The first actions the view gets, with the hover id: the action numbers AC sends it.</summary>
    private static void LogAction(string edge, IntPtr self, int x, int y, int action)
    {
        if (Interlocked.Increment(ref _actionsLogged) > 24) return;
        uint hovered = Hovered(self);
        string name = hovered != 0 && ClientObjectHooks.TryGetObjectName(hovered, out string n) ? n : "";
        RynthLog.Compat($"SmartBoxMouseHooks: {edge} action={action} at {x},{y} hovered=0x{hovered:X8} {name}");
    }
}
