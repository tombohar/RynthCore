using System;
using System.Runtime.InteropServices;

namespace RynthCore.Engine.Compatibility;

/// <summary>
/// Reads the client's chat target ("talk focus") from its gmCCommunicationSystem: +0x14 the
/// current target (1 = everyone), +0x18 the enabled ones as bits. Read only: RynthChat keeps its
/// own target (ChatModel.TalkTarget) and never sets the client's. AC's main thread only.
/// </summary>
internal static class ClientTalkFocus
{
    // gmCCommunicationSystem::GetTalkFocus (0x00589E90): mov eax,[instance]; test eax,eax; jnz;
    // mov eax,1; ret; mov eax,[eax+14h]; ret. Unique in .text of the 2015 client.
    private static readonly byte?[] PatXrefInstance =
    [
        0xA1, null, null, null, null, 0x85, 0xC0, 0x75, 0x06, 0xB8, 0x01, 0x00, 0x00, 0x00, 0xC3,
        0x8B, 0x40, 0x14, 0xC3
    ];
    private const int InstanceFallbackVa = 0x00870BE4;
    private const int FocusOffset = 0x14;   // the enabled bits follow at +0x18

    private static bool _resolved;
    private static IntPtr _instanceGlobal;

    /// <summary>False when not in the world, not found or unreadable.</summary>
    public static bool TryRead(out uint mask, out uint focus)
    {
        mask = focus = 0;
        if (!MainThreadGuard.IsOnMainThread() || !LoginLifecycleHooks.HasObservedLoginComplete) return false;
        try
        {
            if (!_resolved)
            {
                if (!AcClientModule.TryReadTextSection(out AcClientTextSection text)) return false;
                _resolved = true;
                var r = HookResolver.ResolveData(text, "ClientTalkFocus.Instance", PatXrefInstance, 1, InstanceFallbackVa);
                // A guessed address is never read: without the pattern the targets just stay off.
                _instanceGlobal = r.Source == HookResolver.ResolveSource.PatternScan ? r.Address : IntPtr.Zero;
            }
            if (_instanceGlobal == IntPtr.Zero || !MemoryProbe.IsReadable(_instanceGlobal, 4)) return false;
            IntPtr self = Marshal.ReadIntPtr(_instanceGlobal);
            if (self == IntPtr.Zero || !MemoryProbe.IsReadable(self + FocusOffset, 8)) return false;
            focus = unchecked((uint)Marshal.ReadInt32(self, FocusOffset));
            mask = unchecked((uint)Marshal.ReadInt32(self, FocusOffset + 4));
            return focus is >= 1 and <= 13;
        }
        catch { return false; }
    }
}
