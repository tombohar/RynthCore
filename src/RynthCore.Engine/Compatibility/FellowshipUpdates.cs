// ============================================================================
//  RynthCore.Engine - Compatibility/FellowshipUpdates.cs
//  Asking the server for the fellowship members' vitals (game action 0x00A6
//  FellowshipUpdateRequest), as AC's Fellowship panel does when it opens
//  (gmFellowshipUI::OnVisibilityChanged -> CM_Fellowship::Event_UpdateRequest(1);
//  0 when it closes). The server sends a member's vitals (0x02C0) only to a
//  player whose last request said 1, so without the panel open RynthAi's Heal
//  Others worked from old numbers. API v106 RequestFellowshipUpdates (2026-12-28).
//
//  Only "on" is ever sent from here: "off" is the panel's own (a player looking
//  at the panel must not lose it). The server answers with the whole fellowship
//  (0x02BE), which the client takes as it does when the panel opens.
//
//  The sender, read off acclient.exe 2026-12-28: 0x006A72E0,
//    bool __cdecl CM_Fellowship::Event_UpdateRequest(int on)
//  prologue 83 EC 0C 53 56 57 E8, and at +0x5A "mov dword ptr [edx], 0xA6"
//  (C7 02 A6 00 00 00; the only 0xA6 store in the client), then the flag. The
//  address is used only when those bytes are there; otherwise the store is
//  looked for with the same prologue before it, and used only when exactly one fits.
//
//  A game-action send (AC blob + send queue): AC's main thread only, so a call
//  from another thread goes through AcMainThreadQueue.
// ============================================================================

using System;
using System.Runtime.InteropServices;

namespace RynthCore.Engine.Compatibility;

internal static class FellowshipUpdates
{
    private const int KnownVa = 0x006A72E0;
    private const int StoreOffset = 0x5A;
    private static readonly byte[] Prologue = [0x83, 0xEC, 0x0C, 0x53, 0x56, 0x57, 0xE8];
    private static readonly byte[] UpdateRequestStore = [0xC7, 0x02, 0xA6, 0x00, 0x00, 0x00];

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate byte EventUpdateRequestDelegate(int on);

    private static EventUpdateRequestDelegate? _eventFellowshipUpdateRequest;
    private static bool _probed;
    private static string _status = "not looked for yet";

    public static string Status => _status;

    /// <summary>The sender's offset in the client's code, or -1 with the reason.</summary>
    internal static int Find(byte[] code, int codeBaseVa, out string why)
    {
        why = "";
        int known = KnownVa - codeBaseVa;
        if (known >= 0 && known + StoreOffset + UpdateRequestStore.Length <= code.Length
            && PatternScanner.VerifyBytes(code, known, Prologue)
            && PatternScanner.VerifyBytes(code, known + StoreOffset, UpdateRequestStore))
            return known;

        // Another client build: every 0xA6 store with this prologue close before it; exactly one.
        int found = -1, count = 0;
        for (int at = PatternScanner.FindPattern(code, UpdateRequestStore); at >= 0;
             at = PatternScanner.FindPatternInRegion(code, UpdateRequestStore, at + 1, code.Length))
        {
            int p = PatternScanner.FindPrologueBefore(code, at, Prologue, 0x80);
            if (p >= 0 && at - p == StoreOffset) { found = p; count++; }
        }
        if (count == 1) return found;
        why = count == 0 ? "the fellowship update sender (0xA6) wasn't found in this client" : $"{count} candidates for the fellowship update sender; none used";
        return -1;
    }

    private static void Probe()
    {
        if (_probed) return;
        if (!AcClientModule.TryReadTextSection(out AcClientTextSection text))
        {
            _status = "acclient.exe not available";
            _probed = true;
            return;
        }
        int func = Find(text.Bytes, text.TextBaseVa, out string why);
        if (func < 0) _status = why;
        else
        {
            int va = text.TextBaseVa + func;
            _eventFellowshipUpdateRequest = Marshal.GetDelegateForFunctionPointer<EventUpdateRequestDelegate>(new IntPtr(va));
            _status = $"CM_Fellowship::Event_UpdateRequest at 0x{va:X8}";
        }
        _probed = true;
        RynthLog.Compat("FellowshipUpdates: " + _status);
    }

    /// <summary>Ask the server for the members' vitals from now on. True when sent or queued. Any thread.</summary>
    public static bool Request()
    {
        if (AcMainThreadQueue.MustQueue(teardown: false))
            return AcMainThreadQueue.EnqueueFellowshipUpdateRequest();

        Probe();
        if (_eventFellowshipUpdateRequest == null) return false;
        try
        {
            byte rv = _eventFellowshipUpdateRequest(1);
            RynthLog.Verbose($"Compat: fellowship update request sent rv={rv}");
            return rv != 0;
        }
        catch (Exception ex)
        {
            RynthLog.Compat($"Compat: fellowship update request threw - {ex.Message}");
            return false;
        }
    }
}
