// ============================================================================
//  RynthCore.HostUi - HostCimgui.cs
//  rynth-host's cimgui.dll: RynthCore's x64 build (scripts\Build-Cimgui.ps1 -Arch x64), not ImGui.NET's.
//
//  ImGui.NET's prebuilt x64 cimgui has its asserts on: a failed IM_ASSERT opens a C runtime "Assertion
//  failed" message box, and rynth-host, with no window anyone looks at, hangs on it (2026-12-15: the
//  "Font Atlas not built" assert hung and crashed AdapterTests). Ours records a failed check in a ring
//  buffer and carries on; ImGuiAssertLog writes it to rynth-host.log after each frame.
// ============================================================================

using System;
using System.Runtime.InteropServices;
using RynthCore.Engine.ImGuiBackend;

namespace RynthCore.HostUi;

internal static class HostCimgui
{
    /// <summary>Every RynthCore cimgui build's tag starts so (then the text editor's part: textedit-... or no-textedit).</summary>
    internal const string TagPrefix = "rynth-cimgui 1.91.6dock ImTextureID=void* soft-assert layout-1 ";

    private static bool _checked;

    /// <summary>What was found: the build tag, or why there is none.</summary>
    internal static string Found { get; private set; } = "";

    /// <summary>True when the loaded cimgui.dll is RynthCore's build (soft asserts, logged).</summary>
    internal static bool Ours { get; private set; }

    /// <summary>
    /// Once, after the first ImGui call has loaded cimgui.dll: reads its build tag and binds the assert log.
    /// A stock cimgui is used anyway (the panels work), with a warning that a failed check would freeze the host.
    /// </summary>
    internal static void Check()
    {
        if (_checked) return;
        _checked = true;
        IntPtr module = OperatingSystem.IsWindows() ? GetModuleHandleW("cimgui.dll") : RynthCore.Engine.EntryPoint.ImGuiNativeHandle;
        if (module == IntPtr.Zero)
        {
            Found = "cimgui.dll is not loaded";
            HostBridge.Log("HostCimgui: " + Found + ".");
            return;
        }
        if (!NativeLibrary.TryGetExport(module, "RynthImGui_BuildTag", out IntPtr tagFn))
        {
            if (!OperatingSystem.IsWindows())
            {
                Found = "ImGui.NET's own cimgui";   // RynthCore's build is Windows only
                HostBridge.Log("HostCimgui: " + Found + "; failed ImGui checks aren't logged.");
                return;
            }
            Found = "no build tag (ImGui.NET's own cimgui.dll)";
            HostBridge.Log("HostCimgui: WARNING: cimgui.dll is not RynthCore's build (" + Found + "): a failed ImGui check opens a "
                + "message box and freezes rynth-host. Reinstall RynthCore, or build it with scripts\\Build-Cimgui.ps1 -Arch x64.");
            return;
        }
        string tag;
        unsafe { tag = Marshal.PtrToStringAnsi((IntPtr)((delegate* unmanaged[Cdecl]<byte*>)tagFn)()) ?? ""; }
        Found = tag;
        Ours = tag.StartsWith(TagPrefix, StringComparison.Ordinal);
        if (!Ours)
        {
            HostBridge.Log($"HostCimgui: WARNING: cimgui.dll's build tag is '{tag}', not one rynth-host knows; failed ImGui checks aren't logged.");
            return;
        }
        ImGuiAssertLog.Bind(module);
        HostBridge.Log($"HostCimgui: {tag}; failed ImGui checks go to this log.");
    }

    /// <summary>After each frame: failed ImGui checks since the last one, to the log.</summary>
    internal static void Poll()
    {
        if (Ours) ImGuiAssertLog.Poll();
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string name);
}
