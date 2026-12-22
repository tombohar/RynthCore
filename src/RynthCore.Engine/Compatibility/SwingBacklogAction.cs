using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace RynthCore.Engine.Compatibility;

/// <summary>
/// "/rc clearswings": CPhysicsObj::RemoveLinkAnimations on the player, which the client itself calls
/// on death, landing and leaving the ground. It drops the queued link animations and reports every
/// pending motion done, so a backlog of swings ends at once. The swing playing is cut short, and
/// nothing already accepted by the server is cancelled. Run by hand only.
/// </summary>
internal static class SwingBacklogAction
{
    private const int KnownVa = 0x005108F0;

    // mov ecx,[ecx+10h] / test ecx,ecx / jz +5 / jmp CPartArray::HandleEnterWorld / ret
    private static readonly byte[] Code = [0x8B, 0x49, 0x10, 0x85, 0xC9, 0x74, 0x05, 0xE9, 0xA4, 0x7F, 0x00, 0x00, 0xC3];

    [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
    private delegate void RemoveLinkAnimationsDelegate(IntPtr physicsObj);

    private static RemoveLinkAnimationsDelegate? _call;
    private static bool _probed;
    private static int _requested;

    /// <summary>Any thread: the next main-thread look runs it.</summary>
    public static void Request() => Interlocked.Exchange(ref _requested, 1);

    public static bool TakeRequest() => Interlocked.Exchange(ref _requested, 0) == 1;

    /// <summary>AC's main thread. What happened, for the log and the chat reply.</summary>
    public static string Run()
    {
        if (!MainThreadGuard.IsOnMainThread()) return "not on AC's thread";
        if (!_probed) Probe();
        if (_call == null) return "this client build is not the one the call is known for";
        if (!PlayerPhysicsHooks.TryGetPlayerPhysicsObj(out IntPtr player)) return "no player object";
        bool had = PlayerPhysicsHooks.TryReadAnimQueue(out var before);
        try { _call(player); }
        catch (Exception ex) { return $"{ex.GetType().Name}: {ex.Message}"; }
        if (!had || !PlayerPhysicsHooks.TryReadAnimQueue(out var after)) return "done (queues not readable)";
        return $"done: motions {before.Motions} -> {after.Motions} (actions {before.MotionActions} -> {after.MotionActions}), " +
               $"animations {before.Anims} -> {after.Anims}.";
    }

    private static void Probe()
    {
        _probed = true;
        if (!AcClientModule.TryReadTextSection(out AcClientTextSection text)) return;
        int at = KnownVa - text.TextBaseVa;
        if (at < 0 || at + Code.Length > text.Bytes.Length || !PatternScanner.VerifyBytes(text.Bytes, at, Code))
        {
            RynthLog.Compat("SwingBacklogAction: RemoveLinkAnimations is not at its known address; /rc clearswings is off.");
            return;
        }
        _call = Marshal.GetDelegateForFunctionPointer<RemoveLinkAnimationsDelegate>(new IntPtr(KnownVa));
    }
}
