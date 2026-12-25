using System;
using System.Runtime.InteropServices;
using System.Threading;
using RynthCore.Engine.Hooking;

namespace RynthCore.Engine.Compatibility;

/// <summary>
/// Reads the current account name via Client::GetInstance() + Client::GetAccountName().
/// Captures the world/server name by hooking ECM_Login::SendNotice_WorldName (cdecl),
/// or reads the client's own copy (ClientWorldName) when it was announced before that,
/// with a fallback to the launcher's per-process JSON context file.
///
/// Client::GetInstance() — static cdecl, Map: 000104C0 → live VA: 0x004114C0
/// Client::GetAccountName() — thiscall, Map: 00000D90 → live VA: 0x00401D90
///   Returns accountID* where first field is PStringBase&lt;char&gt; (4-byte ptr to PSRefBuffer&lt;char&gt;).
///
/// ECM_Login::SendNotice_WorldName — cdecl, Map: 00292A60 → live VA: 0x00693A60
///   Called once during login when the server announces the world name.
///   Parameter: AC1Legacy::PStringBase&lt;char&gt; const& — same PSRefBuffer layout as account name.
///
/// PSRefBuffer&lt;char&gt; layout (confirmed from ClientObjectHooks InqString):
///   +0:  Turbine_RefCount { vfptr(4), m_cRef(4) } = 8 bytes
///   +8:  m_len (Int32, includes null terminator)
///   +20: m_data[] (ANSI string)
/// </summary>
internal static class AccountHooks
{
    private const int ReferenceClientGetInstance    = 0x004114C0;
    private const int ReferenceClientGetAccountName = 0x00401D90;
    private const int SendNoticeWorldNameFallbackVa = 0x00693A60;
    private const int PStringBufferLenOffset        = 8;
    private const int PStringBufferDataOffset       = 20;

    // ECM_Login::SendNotice_WorldName(AC1Legacy::PStringBase<char> const&) — bool (cdecl)
    // Distinctive: vftable-call via push 0x186A2 (UI message ID for world-name notice).
    private static readonly byte?[] SendNoticeWorldNamePattern =
    [
        0xE8, null, null, null, null,         // call rel32
        0x8B, 0x10, 0x68, 0xA2, 0x86, 0x01, 0x00,   // mov edx,[eax]; push 0x186A2
        0x8B, 0xC8, 0xFF, 0x52, 0x10,         // mov ecx,eax; call [edx+0x10]
        0x85, 0xC0, 0x74, 0x22, 0x56, 0x8B, 0x70, 0x04
    ];

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr ClientGetInstanceDelegate();

    [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
    private delegate IntPtr ClientGetAccountNameDelegate(IntPtr clientPtr);

    // ECM_Login::SendNotice_WorldName(AC1Legacy::PStringBase<char> const& i_strName) → bool
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate byte SendNoticeWorldNameDelegate(IntPtr pstringPtr);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern int VirtualQuery(IntPtr lpAddress, out MEMORY_BASIC_INFORMATION lpBuffer, int dwLength);

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORY_BASIC_INFORMATION
    {
        public IntPtr BaseAddress;
        public IntPtr AllocationBase;
        public uint   AllocationProtect;
        public IntPtr RegionSize;
        public uint   State;
        public uint   Protect;
        public uint   Type;
    }
    private const uint MEM_COMMIT    = 0x1000;
    private const uint PAGE_NOACCESS = 0x01;
    private const uint PAGE_GUARD    = 0x100;

    private static ClientGetInstanceDelegate?    _getClientInstance;
    private static ClientGetAccountNameDelegate? _getAccountName;
    private static SendNoticeWorldNameDelegate?  _originalSendNoticeWorldName;
    private static SendNoticeWorldNameDelegate?  _sendNoticeWorldNameDetour;
    private static string? _cachedAccountName;
    // An engine hot reload starts these empty, and the server does not announce the world again:
    // the name the last generation captured is taken back from the process environment.
    private static string? _cachedWorldName = WorldNameCarry.Read();
    private static volatile string? _announcedWorldName = WorldNameCarry.Read();

    public static bool IsInitialized     { get; private set; }
    public static bool WorldHookInstalled { get; private set; }

    public static void Initialize()
    {
        try
        {
            _getClientInstance = Marshal.GetDelegateForFunctionPointer<ClientGetInstanceDelegate>(
                new IntPtr(ReferenceClientGetInstance));
            _getAccountName = Marshal.GetDelegateForFunctionPointer<ClientGetAccountNameDelegate>(
                new IntPtr(ReferenceClientGetAccountName));
            IsInitialized = true;
            RynthLog.Verbose("Compat: account hooks ready.");
        }
        catch (Exception ex)
        {
            RynthLog.Compat($"Compat: account hooks failed - {ex.Message}");
        }

        HookWorldName();
    }

    private static void HookWorldName()
    {
        try
        {
            if (!AcClientModule.TryReadTextSection(out AcClientTextSection textSection))
            {
                RynthLog.Compat("AccountHooks: world-name hook skipped - acclient.exe not available.");
                return;
            }

            var resolved = HookResolver.Resolve(textSection, "AccountHooks.SendNotice_WorldName",
                SendNoticeWorldNamePattern, SendNoticeWorldNameFallbackVa);
            if (!resolved.Success)
                return;

            _sendNoticeWorldNameDetour = SendNoticeWorldNameDetour;
            IntPtr detourPtr = Marshal.GetFunctionPointerForDelegate(_sendNoticeWorldNameDetour);
            _originalSendNoticeWorldName = Marshal.GetDelegateForFunctionPointer<SendNoticeWorldNameDelegate>(
                MinHook.HookCreate(resolved.Address, detourPtr));
            Thread.MemoryBarrier();
            MinHook.Enable(resolved.Address);

            WorldHookInstalled = true;
            RynthLog.Compat($"AccountHooks: world-name hook ready @ 0x{resolved.Address.ToInt32():X8}.");
        }
        catch (Exception ex)
        {
            RynthLog.Compat($"AccountHooks: world-name hook install threw {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static byte SendNoticeWorldNameDetour(IntPtr pstringPtr)
    {
        RecursionGuard.Tick("AccountHooks.SendNoticeWorldName");
        byte result = 0;
        try { result = _originalSendNoticeWorldName!(pstringPtr); } catch { }

        try
        {
            if (pstringPtr != IntPtr.Zero && IsReadable(pstringPtr))
            {
                // AC1Legacy::PStringBase<char>: first field is PSRefBuffer<char>*
                IntPtr bufferPtr = Marshal.ReadIntPtr(pstringPtr);
                if (bufferPtr != IntPtr.Zero && IsReadable(bufferPtr + PStringBufferDataOffset))
                {
                    int len = Marshal.ReadInt32(bufferPtr + PStringBufferLenOffset);
                    // Clamp + length-aware check (finding #29): len comes from
                    // AC's own heap, only floor-checked before — a corrupt/torn
                    // value could otherwise drive a copy past the committed page.
                    if (len > 1 && len <= 256 && IsReadable(bufferPtr + PStringBufferDataOffset, len - 1))
                    {
                        string? name = Marshal.PtrToStringAnsi(bufferPtr + PStringBufferDataOffset, len - 1);
                        if (!string.IsNullOrEmpty(name))
                        {
                            KeepWorldName(name);
                            RynthLog.Verbose($"Compat: world name captured - \"{name}\".");
                        }
                    }
                }
            }
        }
        catch { }

        // The account id is set by now (login): warm the account-name cache here
        // on the main thread so off-thread readers find it filled.
        try { WarmFromMainThread(); }
        catch { }

        return result;
    }

    private static void KeepWorldName(string name)
    {
        _cachedWorldName = name;
        _announcedWorldName = name;
        WorldNameCarry.Store(name);
    }

    private static long _nextWorldNameReadMs;

    /// <summary>
    /// Main thread only. The announcement came before the hook was in: the name is taken from the client, which
    /// keeps it (ClientWorldName). At most every 250 ms until there is one; a single null check after that.
    /// </summary>
    private static void ReadWorldNameFromClient()
    {
        if (_announcedWorldName != null || _getClientInstance == null || !MainThreadGuard.IsOnMainThread())
            return;
        long now = Environment.TickCount64;
        if (now < _nextWorldNameReadMs)
            return;
        _nextWorldNameReadMs = now + 250;
        string? name = ClientWorldName.Read(_getClientInstance(), IsReadable);
        if (name == null)
            return;
        KeepWorldName(name);
        RynthLog.Compat($"AccountHooks: the server had said its name (\"{name}\") before the world-name hook was in; read from the client.");
    }

    /// <summary>
    /// The world name the server itself announced at login (the SendNotice_WorldName hook,
    /// or the client's own copy when the hook was too late), or null. Unlike TryGetWorldName it never falls back to the launcher's profile name,
    /// which the player chose (ServerInfo's detection wants what the server said). Any thread.
    /// </summary>
    public static string? AnnouncedWorldName => _announcedWorldName;

    /// <summary>
    /// Returns the current account name. Result is cached after the first successful read.
    /// </summary>
    public static bool TryGetAccountName(out string name)
    {
        name = string.Empty;

        string? cached = Volatile.Read(ref _cachedAccountName);
        if (cached != null)
        {
            name = cached;
            return true;
        }

        // Cold cache off AC's main thread (host GetAccountNameFn on the plugin pump:
        // RynthNet identity push, meta expressions, RynthLua): report "not yet".
        // Client::GetInstance / Client::GetAccountName and the PSRefBuffer read run
        // on the main thread only (WarmFromMainThread), which fills the cache
        // during login, normally before any plugin asks.
        if (!MainThreadGuard.IsOnMainThread())
            return false;

        return TryReadAccountNameNative(out name);
    }

    private static long _nextAccountNameWarmMs;

    /// <summary>
    /// Main thread only (MainThreadSnapshots.Tick, and the end of the
    /// SendNotice_WorldName detour). Fills the account-name cache while it is cold,
    /// at most every 500 ms; a single null check once it is warm. The world name too,
    /// when its announcement was missed.
    /// </summary>
    internal static void WarmFromMainThread()
    {
        try { ReadWorldNameFromClient(); } catch { }
        if (Volatile.Read(ref _cachedAccountName) != null || !MainThreadGuard.IsOnMainThread())
            return;
        long now = Environment.TickCount64;
        if (now < _nextAccountNameWarmMs)
            return;
        _nextAccountNameWarmMs = now + 500;
        TryReadAccountNameNative(out _);
    }

    // The native read (body unchanged). MAIN THREAD ONLY.
    private static bool TryReadAccountNameNative(out string name)
    {
        name = string.Empty;

        if (!MainThreadGuard.IsOnMainThread())
            return false;

        if (_getClientInstance == null || _getAccountName == null)
            return false;

        try
        {
            IntPtr clientPtr = _getClientInstance();
            if (clientPtr == IntPtr.Zero || !IsReadable(clientPtr))
                return false;

            IntPtr accountIdPtr = _getAccountName(clientPtr);
            if (accountIdPtr == IntPtr.Zero || !IsReadable(accountIdPtr))
                return false;

            // accountID.name is PStringBase<char> — a 4-byte pointer to PSRefBuffer<char>
            IntPtr bufferPtr = Marshal.ReadIntPtr(accountIdPtr);
            if (bufferPtr == IntPtr.Zero || !IsReadable(bufferPtr + PStringBufferDataOffset))
                return false;

            int len = Marshal.ReadInt32(bufferPtr + PStringBufferLenOffset);
            // Clamp + length-aware check (finding #29): same rationale as
            // SendNoticeWorldNameDetour above.
            if (len <= 1 || len > 256 || !IsReadable(bufferPtr + PStringBufferDataOffset, len - 1))
                return false;

            string? str = Marshal.PtrToStringAnsi(bufferPtr + PStringBufferDataOffset, len - 1);
            if (string.IsNullOrEmpty(str))
                return false;

            Volatile.Write(ref _cachedAccountName, str);
            name = str;
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Returns the world/server name. Populated by the ECM_Login::SendNotice_WorldName hook
    /// when the server announces it during login (kept across an engine hot reload, see
    /// WorldNameCarry), or from the client's own copy when that was before the hook. Falls back to the RynthCore launcher's per-process JSON context file
    /// if the hook hasn't fired yet in this client.
    /// </summary>
    public static bool TryGetWorldName(out string name)
    {
        name = string.Empty;

        if (_cachedWorldName != null)
        {
            name = _cachedWorldName;
            return true;
        }

        // Fallback: read from launcher context file (only present if launched via RynthCore)
        try
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string path = System.IO.Path.Combine(appData, "RynthCore", "launch_contexts",
                $"launch_context_{Environment.ProcessId}.json");

            if (!System.IO.File.Exists(path))
                return false;

            string json = System.IO.File.ReadAllText(path);

            const string key = "\"ServerName\":\"";
            int idx = json.IndexOf(key, StringComparison.Ordinal);
            if (idx < 0)
                return false;

            int start = idx + key.Length;
            int end = json.IndexOf('"', start);
            if (end <= start)
                return false;

            string serverName = json.Substring(start, end - start);
            if (string.IsNullOrEmpty(serverName))
                return false;

            _cachedWorldName = serverName;
            name = serverName;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsReadable(IntPtr ptr)
    {
        if (ptr == IntPtr.Zero) return false;
        if (VirtualQuery(ptr, out var mbi, Marshal.SizeOf<MEMORY_BASIC_INFORMATION>()) == 0) return false;
        if (mbi.State != MEM_COMMIT) return false;
        if ((mbi.Protect & (PAGE_NOACCESS | PAGE_GUARD)) != 0) return false;
        return true;
    }

    // Deep-audit finding #29 (2026-06-18): the single-arg IsReadable above
    // only validates the START page. All three PtrToStringAnsi call sites in
    // this file then do a len-driven copy (len from AC's own heap, only
    // floor-checked at >1) that can cross into an uncommitted page if len is
    // corrupt or torn — a length-aware check (mirroring CrashLogger's
    // IsReadable(addr, bytes), which isn't accessible from here) is needed
    // for the actual byte span being copied, not just its first byte.
    private static bool IsReadable(IntPtr ptr, int bytes)
    {
        if (ptr == IntPtr.Zero || bytes <= 0) return false;
        if (VirtualQuery(ptr, out var mbi, Marshal.SizeOf<MEMORY_BASIC_INFORMATION>()) == 0) return false;
        if (mbi.State != MEM_COMMIT) return false;
        if ((mbi.Protect & (PAGE_NOACCESS | PAGE_GUARD)) != 0) return false;

        long endRequested = ptr.ToInt64() + bytes;
        long endRegion = mbi.BaseAddress.ToInt64() + mbi.RegionSize.ToInt64();
        return endRequested <= endRegion;
    }
}
