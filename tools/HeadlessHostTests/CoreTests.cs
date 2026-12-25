// ============================================================================
//  CoreTests - the host's core slots (version, player id, names, screen mode).
// ============================================================================

using System.Runtime.InteropServices;

namespace HeadlessHostTests;

internal static unsafe class CoreTests
{
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void Register() => Suites.Add("core", Run, order: 0);

    private static void Run()
    {
        Fixture f = Fixture.Shared;
        using var _ = f.Context.Enter();
        T.Eq(f.Api->Version, 105u, "API version");
        T.Check(f.Api->GetObjectBodyFn == IntPtr.Zero && f.Api->GetCharacterOptionsFn == IntPtr.Zero, "v105's two: empty here, so the SDK says it has neither");
        T.Check(f.Api->ImGuiContext == IntPtr.Zero && f.Api->GameHwnd == IntPtr.Zero, "no ImGui, no window");
        T.Eq(((delegate* unmanaged[Cdecl]<uint>)f.Api->GetPlayerIdFn)(), 0x50000001u, "GetPlayerId while in the world");
        T.Eq(Marshal.PtrToStringAnsi(((delegate* unmanaged[Cdecl]<IntPtr>)f.Api->GetAccountNameFn)()), Fixture.Account, "account name");
        T.Eq(Marshal.PtrToStringAnsi(((delegate* unmanaged[Cdecl]<IntPtr>)f.Api->GetWorldNameFn)()), "RynthAce", "world name");
        int mode = 0;
        T.Check(((delegate* unmanaged[Cdecl]<int*, int>)f.Api->GetScreenModeFn)(&mode) == 1 && mode == 0x10000008, "screen mode: in world");
        T.Eq(((delegate* unmanaged[Cdecl]<uint>)f.Api->GetClientHookFlagsFn)(), 0x1FFFFu, "client hook flags");

        // v104: a plugin's own pixels as a texture id, kept until released (RynthAi's ACMAPS map tiles).
        byte[] rgba = { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 };
        IntPtr tex;
        fixed (byte* px = rgba) tex = ((delegate* unmanaged[Cdecl]<byte*, int, int, IntPtr>)f.Api->CreateTextureFn)(px, 2, 2);
        ulong id = (ulong)(long)tex;
        T.Check(id >= RynthCore.HostUi.HostIcons.FirstId, "CreateTexture gives an icon-range id");
        T.Check(RynthCore.HostUi.HostIcons.TryRgba(id, out int w, out int h, out byte[] back) && w == 2 && h == 2 && back.AsSpan().SequenceEqual(rgba),
            "its pixels are there for RemoteUi to send");
        int read = RynthCore.HostUi.HostIcons.CopyReleased(0, new List<ulong>());
        ((delegate* unmanaged[Cdecl]<IntPtr, void>)f.Api->ReleaseTextureFn)(tex);
        var released = new List<ulong>();
        RynthCore.HostUi.HostIcons.CopyReleased(read, released);
        T.Check(!RynthCore.HostUi.HostIcons.TryRgba(id, out int w2, out int h2, out byte[] gone2) && released.Contains(id), "ReleaseTexture drops it and lists it for the clients");
        fixed (byte* px = rgba) tex = ((delegate* unmanaged[Cdecl]<byte*, int, int, IntPtr>)f.Api->CreateTextureFn)(px, 0, 2);
        T.Eq(tex, IntPtr.Zero, "no picture for a zero width");
    }
}
