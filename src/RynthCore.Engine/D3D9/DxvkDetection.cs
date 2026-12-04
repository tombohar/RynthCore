//  RynthCore.Engine - D3D9/DxvkDetection.cs
//  Detects a drop-in DXVK (or other non-system) d3d9.dll so overlay / texture
//  paths that need D3D9Ex shared HANDLEs can stay on CreateTexture+LockRect.
//  AC is 32-bit: only an x86 DXVK d3d9.dll next to acclient.exe is relevant.
//
//  From Silentkelpie's RynthCore PR #6 (DxvkDetection). Changes: nothing in here can throw
//  into the caller (it runs on the D3D9 bootstrap thread and the overlay thread, which sit
//  next to the render path), the probe is serialised, a failing probe gives up after a few
//  tries instead of retrying every call, and DXVK produces ONE clear Milestone log line.
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using RynthCore.Engine.UI;

namespace RynthCore.Engine.D3D9;

/// <summary>
/// One-shot probe of the loaded <c>d3d9.dll</c>. Safe to call before or after
/// EndScene install and from any thread; never throws.
/// </summary>
internal static class DxvkDetection
{
    private const int MaxProbeFailures = 3;

    private static readonly object Gate = new();
    private static bool _probed;
    private static int _failures;
    private static bool _isDxvk;
    private static bool _isNonSystemD3d9;
    private static string _modulePath = "";
    private static string _productHint = "";
    private static bool _policyApplied;

    /// <summary>True when the in-process d3d9 looks like DXVK (version resource / product name).</summary>
    public static bool IsDxvk
    {
        get { EnsureProbed(); return _isDxvk; }
    }

    /// <summary>True when d3d9.dll is not the Windows System32/SysWOW64 copy (DXVK, dgVoodoo, etc.).</summary>
    public static bool IsNonSystemD3d9
    {
        get { EnsureProbed(); return _isNonSystemD3d9; }
    }

    public static string ModulePath
    {
        get { EnsureProbed(); return _modulePath; }
    }

    public static string ProductHint
    {
        get { EnsureProbed(); return _productHint; }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)]
    private static extern IntPtr GetModuleHandleA(string? lpModuleName);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetModuleFileNameW(IntPtr hModule, char[] lpFilename, uint nSize);

    /// <summary>
    /// Probe once and, when DXVK (or any non-system d3d9) is present, force the
    /// software Avalonia overlay path so shared-HANDLE uploads are never attempted.
    /// Idempotent; never throws.
    /// </summary>
    public static void ApplyOverlayPolicy()
    {
        try
        {
            EnsureProbed();
            lock (Gate)
            {
                if (_policyApplied || (!_isDxvk && !_isNonSystemD3d9))
                    return;
                _policyApplied = true;
            }

            // Shared D3D9Ex HANDLEs are not reliable under translation layers; LockRect is.
            OverlaySurfaceBridge.UseSoftwareFallback();
            OverlaySurfaceBridge.NotifySharedTextureUnavailable();
            Log(false, "DxvkDetection: software overlay textures forced (CreateTexture + LockRect, no shared HANDLEs).");
        }
        catch (Exception ex)
        {
            Log(false, $"DxvkDetection: ApplyOverlayPolicy threw {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>Idempotent probe; returns whether DXVK was identified. Never throws.</summary>
    public static bool EnsureProbed()
    {
        try
        {
            lock (Gate)
            {
                if (_probed)
                    return _isDxvk;
                if (_failures >= MaxProbeFailures)
                    return false;
                return Probe();
            }
        }
        catch (Exception ex)
        {
            Log(false, $"DxvkDetection: probe threw {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    // Caller holds Gate.
    private static bool Probe()
    {
        try
        {
            IntPtr hMod = GetModuleHandleA("d3d9.dll");
            if (hMod == IntPtr.Zero)
            {
                Log(false, "DxvkDetection: d3d9.dll not loaded yet - probe deferred.");
                return false;   // not a failure: try again when the module is there
            }

            char[] buf = new char[1040];
            uint n = GetModuleFileNameW(hMod, buf, (uint)buf.Length);
            string modulePath = n > 0 && n < buf.Length ? new string(buf, 0, (int)n) : "";

            string dir = "";
            try { dir = Path.GetDirectoryName(modulePath) ?? ""; } catch { /* odd path: treated as unknown */ }
            string dirLower = dir.ToLowerInvariant();
            bool inSystem =
                dirLower.Contains("\\windows\\system32") ||
                dirLower.Contains("\\windows\\syswow64") ||
                dirLower.EndsWith("\\system32") ||
                dirLower.EndsWith("\\syswow64");
            bool nonSystem = !inSystem && !string.IsNullOrEmpty(modulePath);

            string product = "";
            string company = "";
            string fileDesc = "";
            string fileVer = "";
            try
            {
                if (!string.IsNullOrEmpty(modulePath) && File.Exists(modulePath))
                {
                    FileVersionInfo vi = FileVersionInfo.GetVersionInfo(modulePath);
                    product = vi.ProductName ?? "";
                    company = vi.CompanyName ?? "";
                    fileDesc = vi.FileDescription ?? "";
                    fileVer = vi.FileVersion ?? vi.ProductVersion ?? "";
                }
            }
            catch (Exception ex)
            {
                Log(false, $"DxvkDetection: FileVersionInfo failed: {ex.GetType().Name}: {ex.Message}");
            }

            bool confBeside = false;
            try
            {
                confBeside = dir.Length > 0 &&
                    (File.Exists(Path.Combine(dir, "dxvk.conf")) || File.Exists(Path.Combine(dir, "d3d9.dll.conf")));
            }
            catch { /* unreadable folder: no conf */ }

            string blob = $"{product}|{company}|{fileDesc}|{fileVer}|{modulePath}";
            bool isDxvk = blob.Contains("dxvk", StringComparison.OrdinalIgnoreCase) || confBeside;

            string hint = string.IsNullOrWhiteSpace(product)
                ? (string.IsNullOrWhiteSpace(fileDesc) ? (fileVer.Length > 0 ? fileVer : "unknown") : fileDesc)
                : product;
            if (!string.IsNullOrWhiteSpace(fileVer) && !hint.Contains(fileVer, StringComparison.Ordinal))
                hint = $"{hint} {fileVer}".Trim();

            _modulePath = modulePath;
            _isNonSystemD3d9 = nonSystem;
            _isDxvk = isDxvk;
            _productHint = hint;
            _probed = true;

            if (isDxvk)
                Log(true, $"DxvkDetection: DXVK detected - {hint} @ {modulePath}");
            else if (nonSystem)
                Log(true, $"DxvkDetection: non-system d3d9.dll detected (not DXVK by name) - {hint} @ {modulePath}");
            else
                Log(false, $"DxvkDetection: stock system d3d9.dll - {hint} @ {modulePath}");

            return _isDxvk;
        }
        catch (Exception ex)
        {
            _failures++;
            Log(false, $"DxvkDetection: probe threw {ex.GetType().Name}: {ex.Message} (attempt {_failures}/{MaxProbeFailures})");
            return false;
        }
    }

    private static void Log(bool milestone, string message)
    {
        try
        {
            if (milestone) RynthLog.Milestone(message);
            else RynthLog.D3D9(message);
        }
        catch
        {
            // Logging must never take the render thread down.
        }
    }
}
