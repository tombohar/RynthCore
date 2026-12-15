// ============================================================================
//  RynthCore.Engine - Compatibility/LootWindowCloseProbe.cs
//
//  A probe: it changes nothing. It says when AC's own loot window closes a
//  container, and which client code hid the window.
//
//  Why (2026-11-12). In the flight recordings of 7-11 Nov a container the
//  server had open for the character was closed 700 times by a Use the client
//  sent on its own path: no engine call near it (657 of the 700 had none within
//  60 ms), always a whole number of seconds after the open. The looter reopens
//  a corpse it was still on; it does not reopen a chest, which is the "it opens
//  a chest and closes it right away, and loots it when I open it again" report.
//
//  The sender, read from the client: gmExternalContainerUI (element class
//  0x1000000D) overrides SetVisible (0x004CCB40). Hidden while it still holds
//  a container (+0x610), it calls the routine hooked here (0x004CC8A0, its only
//  caller), which uses that container through the client's use routine
//  (0x005898B0) and clears the field. A Use of a container this character is
//  viewing closes it on the server.
//
//  What hides the window is the open question. The recordings show it follows
//  the character moving (12.2% of opens that needed a walk-up against 1.9% of
//  the rest; never in 434 opens with an ordinary bend-down pickup), which reads
//  like a once-a-second range check in the client. Each line carries what
//  settles that: the container, how long it had been open, how far the
//  character stands from it, and the acclient return addresses on the stack
//  (the code that hid the window; LogoffOriginProbe's sweep).
//
//  Output: one "LootWindowProbe: #n ..." line in the client's log per event (at
//  most LootWindowCloseReport.MaxLines a session) and a note in the flight
//  recorder, so a dump shows it right above the Use it explains.
//
//  Hooked only on a pattern match, never at the fallback address: on another
//  client build the probe stays off. To remove it: this file,
//  LootWindowCloseReport.cs, tools/LootWindowProbeTests, its step in EntryPoint
//  and the NoteContainerOpened call in ViewObjectContentsHooks.
// ============================================================================

using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using RynthCore.Engine.Hooking;

namespace RynthCore.Engine.Compatibility;

internal static class LootWindowCloseProbe
{
    private const int UseHeldContainerVa = 0x004CC8A0;
    // Unique, and lands at 0x004CC8A0, over the window AcClientModule reads (checked offline 2026-11-12):
    // push esi; mov esi,ecx; mov eax,[esi+610h]; test eax,eax; jz +4Dh; push 0; push 0; push eax;
    // call <use>; mov eax,[esi+610h].
    private static readonly byte?[] UseHeldContainerPattern =
    [
        0x56, 0x8B, 0xF1, 0x8B, 0x86, 0x10, 0x06, 0x00, 0x00, 0x85, 0xC0, 0x74, 0x4D,
        0x6A, 0x00, 0x6A, 0x00, 0x50, 0xE8, null, null, null, null, 0x8B, 0x86, 0x10, 0x06, 0x00, 0x00
    ];

    /// <summary>gmExternalContainerUI: the container the window shows (0 = none).</summary>
    private const int HeldContainerOffset = 0x610;

    [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
    private delegate void UseHeldContainerDelegate(IntPtr thisPtr);

    private static UseHeldContainerDelegate? _original;
    private static UseHeldContainerDelegate? _detour;
    private static IntPtr _target;
    private static string _statusMessage = "Not probed yet.";
    private static int _events;

    // The last container the client opened and when (AC's main thread, like the detour).
    private static uint _openedId;
    private static long _openedAtMs;

    public static bool IsInstalled { get; private set; }
    public static string StatusMessage => _statusMessage;

    /// <summary>Times the loot window used the container it held, this session.</summary>
    public static int Events => Volatile.Read(ref _events);

    public static void Initialize()
    {
        if (IsInstalled)
            return;

        if (!AcClientModule.TryReadTextSection(out AcClientTextSection textSection))
        {
            _statusMessage = "acclient.exe not available.";
            return;
        }

        HookResolver.ResolveResult resolved = HookResolver.Resolve(
            textSection, "LootWindowProbe.UseHeldContainer", UseHeldContainerPattern, UseHeldContainerVa);
        if (!resolved.Success || resolved.Source != HookResolver.ResolveSource.PatternScan)
        {
            _statusMessage = "gmExternalContainerUI's use-on-hide routine wasn't found by pattern; the probe is off.";
            RynthLog.Compat($"LootWindowProbe: {_statusMessage}");
            return;
        }

        try
        {
            _target = resolved.Address;
            _detour = Detour;
            IntPtr detourPtr = Marshal.GetFunctionPointerForDelegate(_detour);
            _original = Marshal.GetDelegateForFunctionPointer<UseHeldContainerDelegate>(MinHook.HookCreate(_target, detourPtr));

            Thread.MemoryBarrier();
            MinHook.Enable(_target);

            IsInstalled = true;
            _statusMessage = $"Watching the loot window's use-on-hide @ 0x{_target.ToInt32():X8}.";
            RynthLog.Compat($"LootWindowProbe: {_statusMessage}");
        }
        catch (Exception ex)
        {
            _statusMessage = ex.Message;
            RynthLog.Compat($"LootWindowProbe: hook failed - {ex.Message}");
        }
    }

    /// <summary>ViewObjectContentsHooks: the client opened a container (AC's main thread).</summary>
    public static void NoteContainerOpened(uint objectId)
    {
        _openedId = objectId;
        _openedAtMs = Environment.TickCount64;
    }

    private static void Detour(IntPtr thisPtr)
    {
        // Before the original: it clears the field this reads.
        try { Report(thisPtr); }
        catch { /* never in AC's way */ }

        _original!(thisPtr);
    }

    private static void Report(IntPtr thisPtr)
    {
        if (thisPtr == IntPtr.Zero || !ClientObjectHooks.IsReadableSpan(thisPtr + HeldContainerOffset, 4))
            return;
        uint container = unchecked((uint)Marshal.ReadInt32(thisPtr + HeldContainerOffset));
        if (container == 0)
            return;   // nothing held: the client sends nothing

        int number = Interlocked.Increment(ref _events);
        long openMs = container == _openedId ? Environment.TickCount64 - _openedAtMs : -1;

        bool known = false;
        float ground = 0f, up = 0f;
        try
        {
            if (PlayerPhysicsHooks.TryGetPlayerPose(out uint playerCell, out float px, out float py, out float pz,
                    out _, out _, out _, out _)
                && ClientObjectHooks.TryGetObjectPosition(container, out uint cell, out float x, out float y, out float z))
                known = LootWindowCloseReport.Distance(playerCell, px, py, pz, cell, x, y, z, out ground, out up);
        }
        catch { known = false; }

        try { Net.FlightRecorder.Mark(Net.FlightMark.Note, text: LootWindowCloseReport.FlightNote(number, container, openMs, known, ground, up)); }
        catch { }

        if (!LootWindowCloseReport.Writes(number))
        {
            string? cap = LootWindowCloseReport.CapLine(number);
            if (cap != null) RynthLog.Compat(cap);
            return;
        }

        string name = ClientObjectHooks.TryGetObjectName(container, out string n) && !string.IsNullOrWhiteSpace(n) ? n : "?";
        var callers = new StringBuilder();
        LogoffOriginProbe.AppendStackSweep(callers);

        RynthLog.Compat(LootWindowCloseReport.Line(
            number, container, name, openMs, known, ground, up,
            ClientHelperHooks.GetGroundContainerId(), BusyCountHooks.CaptureRealBusyForCast(),
            ClientHelperHooks.GetSelectedItemId(), callers.ToString()));
    }
}
