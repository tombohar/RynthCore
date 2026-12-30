// ============================================================================
//  RynthCore.Headless - Adapter/RemoteUi.cs
//  The panels for a client that offers "ui". RynthAi and the other plugins draw
//  with ImGui; here that happens in this process (RemoteUi owns the ImGui context
//  the plugins get as Host.ImGuiContext), and what comes out, the draw lists, goes
//  to the client as UI_FRAME. The client draws the triangles and sends the player's
//  mouse and keys back as UI_INPUT. Nothing here knows how a client draws.
//
//  Runs on the thread that ticks the plugins (AdapterConnection.Tick), a frame every
//  FrameMs while the client says the panels are visible. A frame identical to the last
//  one is not sent; a client that is slow to read is skipped, not queued behind.
// ============================================================================

using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using ImGuiNET;
using RynthCore.HostUi;
using RynthLink;
using RynthCore.Headless.Host;

namespace RynthCore.Headless.Adapter;

internal sealed unsafe class RemoteUi : IDisposable
{
    public const ulong FontTexture = 1;
    private const int FrameMs = 33, MaxPendingBytes = 512 * 1024, MaxQueuedEvents = 4096;
    /// <summary>The largest font atlas that goes in one UI_TEXTURE, which has 13 bytes before the pixels.</summary>
    internal const int MaxFontBytes = Frames.MaxLength - 14;
    /// <summary>The picture of the font atlas: the player's own Windows font if there is one, else ImGui's.</summary>
    private const string PreferredFont = @"C:\Windows\Fonts\segoeui.ttf";
    private const float FontPixels = 16f;

    private readonly LinkChannel _link;
    private readonly IntPtr _context;
    private readonly List<InputEvent> _events = new();
    private PluginHost? _plugins;
    // This client's snapped windows (HostSnap.Current while its frame draws).
    private readonly RynthCore.HostUi.HostSnap _snap = new();
    private float _width, _height, _scale = 1f;
    private bool _visible, _fontSent;
    private long _lastFrameMs = -1;
    private uint _sequence;
    private byte[] _font = Array.Empty<byte>();
    private int _fontWidth, _fontHeight;
    private byte[] _buffer = new byte[256 * 1024];
    private byte[] _previous = Array.Empty<byte>();
    private int _length, _previousLength;
    private bool _disposed;

    /// <summary>What a client last said about the area the panels cover.</summary>
    public readonly record struct View(float Width, float Height, float Scale, bool Visible);

    public RemoteUi(LinkChannel link)
    {
        _link = link;
        _context = ImGui.CreateContext();
        ImGui.SetCurrentContext(_context);
        HostCimgui.Check();   // RynthCore's cimgui (soft asserts, logged), not ImGui.NET's (a message box)
        ImGuiIOPtr io = ImGui.GetIO();
        io.NativePtr->IniFilename = null;
        // ImGui.NET's own cimgui (Linux) ends the process at a failed check: the ones ImGui recovers from only show a tooltip then.
        if (!OperatingSystem.IsWindows()) io.ConfigErrorRecoveryEnableAssert = false;
        io.NativePtr->LogFilename = null;
        io.BackendFlags |= ImGuiBackendFlags.RendererHasVtxOffset;
        io.ConfigFlags |= ImGuiConfigFlags.NoMouseCursorChange;
        // A small game window can crop a window's title bar; let it be dragged by its body then.
        io.ConfigWindowsMoveFromTitleBarOnly = false;
        if (sizeof(ImDrawVert) != UiDrawList.VertexSize)
            throw new InvalidOperationException($"ImDrawVert is {sizeof(ImDrawVert)} bytes, the protocol says {UiDrawList.VertexSize}");

        // The engine's fonts and theme (RynthCore.HostUi): the atlas is baked on the first frame, at the
        // client's scale, and again when the scale or a window's text size changes.
        try
        {
            HostDashboard.Start();
            _engineFonts = true;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"rynth-host: the engine's fonts aren't available ({ex.GetType().Name}: {ex.Message}); using a plain font.");
            ImFontPtr font = default;
            if (File.Exists(PreferredFont))
                font = io.Fonts.AddFontFromFileTTF(PreferredFont, FontPixels);
            if (font.NativePtr == null) io.Fonts.AddFontDefault();
            TakeFontPixels(io);
        }
    }

    private readonly bool _engineFonts;

    /// <summary>The atlas as it is now, for the next UI_TEXTURE.</summary>
    private void TakeFontPixels(ImGuiIOPtr io)
    {
        io.Fonts.GetTexDataAsRGBA32(out byte* pixels, out _fontWidth, out _fontHeight, out _);
        _font = new ReadOnlySpan<byte>(pixels, _fontWidth * _fontHeight * 4).ToArray();
        io.Fonts.SetTexID((IntPtr)(long)FontTexture);
        io.Fonts.ClearTexData();
        _fontSent = false;
    }

    /// <summary>Bakes the engine's atlas when it is due (first frame, a new scale, a text size change).</summary>
    private void BakeFontsIfDue(ImGuiIOPtr io)
    {
        if (!_engineFonts || !HostDashboard.FontsDue(io, _scale)) return;
        io.Fonts.Flags |= ImFontAtlasFlags.NoPowerOfTwoHeight;
        io.Fonts.TexDesiredWidth = 4096;
        HostDashboard.MaxTextSizes = int.MaxValue;
        HostDashboard.BuildFonts(io, _scale);
        TakeFontPixels(io);
        // Each text size in use bakes another set of fonts. Three sizes made the atlas 4096x1456, more than one frame
        // holds, and every connect failed ("frame too large") until panel_text_size.txt was edited (2026-12-21). Fewer
        // sizes instead: the panels whose size is left out draw at the nearest one that is baked.
        int wanted = HostDashboard.BakedTextSizes;
        while (_font.Length > MaxFontBytes && HostDashboard.BakedTextSizes > 0)
        {
            HostDashboard.MaxTextSizes = HostDashboard.BakedTextSizes - 1;
            HostDashboard.BuildFonts(io, _scale);
            TakeFontPixels(io);
        }
        // A sharp display (scale 2.42 in a browser): even the normal size alone is too big. Fewer pixels a letter then.
        if (_font.Length > MaxFontBytes)
        {
            HostDashboard.BuildFonts(io, _scale, MaxFontBytes);
            TakeFontPixels(io);
        }
        if (HostDashboard.BakedTextSizes < wanted)
            Console.Error.WriteLine($"rynth-host: {wanted} text sizes made the font atlas too big to send; baked {HostDashboard.BakedTextSizes}, and the other panels use the nearest of those.");
        if (_font.Length > MaxFontBytes)
            Console.Error.WriteLine($"rynth-host: the font atlas is {_fontWidth}x{_fontHeight}, more than a client takes in one frame.");
    }

    /// <summary>What plugins get as Host.ImGuiContext. Create the plugin host with it before it loads anything.</summary>
    public IntPtr Context => _context;

    public View CurrentView => new(_width, _height, _scale, _visible);

    public void Attach(PluginHost plugins)
    {
        _plugins = plugins;
        Windows = new RemoteWindows(plugins);
        RemoteWindows windows = Windows;
        // A plugin's window first, then the engine's panels (RynthCore.HostUi, while they are placeholders).
        plugins.Context.PanelOpen = (title, mode) =>
        {
            int r = windows.PanelOpen(title, mode);
            return r != -1 || !_engineFonts ? r : HostDashboard.PanelOpen(title, mode);
        };
        HostDashboard.OpenPanel = plugins.Context.PanelOpen;
        HostUiLink.Attach(plugins);
        if (_engineFonts) plugins.Context.EngineCommand = HostDashboard.EngineCommand;
    }

    /// <summary>The windows plugins list in their manifests (RynthAi's dashboard and so on), once plugins are attached.</summary>
    internal RemoteWindows? Windows { get; private set; }

    public void Restore(View view) => SetView(view.Width, view.Height, view.Scale, view.Visible);

    // ── what the client sends ───────────────────────────────────────────────

    /// <summary>UI_VIEW: f32 width, f32 height, f32 scale, u8 visible.</summary>
    public void SetView(ReadOnlySpan<byte> body)
    {
        if (body.Length < 13) return;
        SetView(BinaryPrimitives.ReadSingleLittleEndian(body), BinaryPrimitives.ReadSingleLittleEndian(body.Slice(4)),
            BinaryPrimitives.ReadSingleLittleEndian(body.Slice(8)), body[12] != 0);
    }

    private void SetView(float width, float height, float scale, bool visible)
    {
        if (!(width >= 64 && width <= 16384 && height >= 64 && height <= 16384)) visible = false;
        _width = width;
        _height = height;
        _scale = scale >= 0.5f && scale <= 4f ? scale : 1f;
        if (visible && !_visible)
        {
            _previousLength = 0;   // the client may have dropped the picture while hidden
            _fontSent = false;
            _lastFrameMs = -1;
        }
        _visible = visible;
    }

    /// <summary>UI_INPUT: events back to back, each a kind byte and its payload (see Frames.Input*).</summary>
    public void Input(ReadOnlySpan<byte> body)
    {
        if (!_visible) return;
        int at = 0;
        while (at < body.Length && _events.Count < MaxQueuedEvents)
        {
            byte kind = body[at++];
            switch (kind)
            {
                case Frames.InputMousePos when body.Length - at >= 8:
                    _events.Add(new InputEvent(kind, BinaryPrimitives.ReadSingleLittleEndian(body.Slice(at)), BinaryPrimitives.ReadSingleLittleEndian(body.Slice(at + 4)), 0));
                    at += 8;
                    break;
                case Frames.InputMouseButton when body.Length - at >= 2:
                    _events.Add(new InputEvent(kind, body[at], body[at + 1], 0));
                    at += 2;
                    break;
                case Frames.InputWheel when body.Length - at >= 8:
                    _events.Add(new InputEvent(kind, BinaryPrimitives.ReadSingleLittleEndian(body.Slice(at)), BinaryPrimitives.ReadSingleLittleEndian(body.Slice(at + 4)), 0));
                    at += 8;
                    break;
                case Frames.InputKey when body.Length - at >= 3:
                    _events.Add(new InputEvent(kind, BinaryPrimitives.ReadUInt16LittleEndian(body.Slice(at)), body[at + 2], 0));
                    at += 3;
                    break;
                case Frames.InputChar when body.Length - at >= 4:
                    _events.Add(new InputEvent(kind, 0, 0, BinaryPrimitives.ReadUInt32LittleEndian(body.Slice(at))));
                    at += 4;
                    break;
                case Frames.InputFocusLost:
                    _events.Add(new InputEvent(kind, 0, 0, 0));
                    break;
                default:
                    return;   // an event we don't know: the rest can't be told apart
            }
        }
    }

    private readonly record struct InputEvent(byte Kind, float A, float B, uint Char);

    // ── a frame ─────────────────────────────────────────────────────────────

    /// <summary>Draws one frame if the panels are visible and it is time; sends it if it changed.</summary>
    public void Frame(long nowMs)
    {
        if (!_visible || _plugins == null || _link.Closed) return;
        if (_lastFrameMs >= 0 && nowMs - _lastFrameMs < FrameMs) return;
        if (_link.Pending > MaxPendingBytes) return;   // the client is behind: skip, don't pile up
        float delta = _lastFrameMs < 0 ? 1f / 30f : Math.Clamp((nowMs - _lastFrameMs) / 1000f, 0.001f, 0.1f);
        _lastFrameMs = nowMs;

        ImGui.SetCurrentContext(_context);
        ImGuiIOPtr io = ImGui.GetIO();
        io.DisplaySize = new Vector2(_width, _height);
        io.DisplayFramebufferScale = Vector2.One;
        io.DeltaTime = delta;
        // The engine's atlas is baked at the client's scale; the plain fallback font is scaled up.
        io.FontGlobalScale = _engineFonts ? 1f : _scale;
        ApplyInput(io);
        BakeFontsIfDue(io);
        if (!_fontSent) SendFontTexture();
        if (_engineFonts) HostDashboard.Step();

        ImGui.NewFrame();
        _snap.BeginFrame(_scale);
        if (_engineFonts) HostDashboard.BeginFrame();
        try
        {
            Windows?.Draw(io.DisplaySize, _scale, nowMs);
            _plugins.RenderOverlay();
        }
        finally
        {
            if (_engineFonts) HostDashboard.EndFrame();
            _snap.EndFrame();
            ImGui.Render();
        }
        HostCimgui.Poll();
        Send(ImGui.GetDrawData(), io);
    }

    private void ApplyInput(ImGuiIOPtr io)
    {
        foreach (InputEvent e in _events)
        {
            switch (e.Kind)
            {
                case Frames.InputMousePos: io.AddMousePosEvent(e.A, e.B); break;
                case Frames.InputMouseButton: io.AddMouseButtonEvent((int)e.A, e.B != 0); break;
                case Frames.InputWheel: io.AddMouseWheelEvent(e.A, e.B); break;
                case Frames.InputKey: Key(io, (int)e.A, e.B != 0); break;
                case Frames.InputChar: if (e.Char != 0) io.AddInputCharacter(e.Char); break;
                case Frames.InputFocusLost:
                    io.AddFocusEvent(false);
                    io.AddFocusEvent(true);
                    break;
            }
        }
        _events.Clear();
    }

    private static void Key(ImGuiIOPtr io, int vk, bool down)
    {
        switch (vk)
        {
            case 0x10: io.AddKeyEvent(ImGuiKey.ModShift, down); return;
            case 0xA0: io.AddKeyEvent(ImGuiKey.LeftShift, down); io.AddKeyEvent(ImGuiKey.ModShift, down); return;
            case 0xA1: io.AddKeyEvent(ImGuiKey.RightShift, down); io.AddKeyEvent(ImGuiKey.ModShift, down); return;
            case 0x11: io.AddKeyEvent(ImGuiKey.ModCtrl, down); return;
            case 0xA2: io.AddKeyEvent(ImGuiKey.LeftCtrl, down); io.AddKeyEvent(ImGuiKey.ModCtrl, down); return;
            case 0xA3: io.AddKeyEvent(ImGuiKey.RightCtrl, down); io.AddKeyEvent(ImGuiKey.ModCtrl, down); return;
            case 0x12: io.AddKeyEvent(ImGuiKey.ModAlt, down); return;
            case 0xA4: io.AddKeyEvent(ImGuiKey.LeftAlt, down); io.AddKeyEvent(ImGuiKey.ModAlt, down); return;
            case 0xA5: io.AddKeyEvent(ImGuiKey.RightAlt, down); io.AddKeyEvent(ImGuiKey.ModAlt, down); return;
            case 0x5B: case 0x5C: io.AddKeyEvent(ImGuiKey.ModSuper, down); return;
        }
        ImGuiKey key = MapKey(vk);
        if (key != ImGuiKey.None) io.AddKeyEvent(key, down);
    }

    /// <summary>A Windows virtual-key code as ImGui's key; None for what ImGui has no use for.</summary>
    internal static ImGuiKey MapKey(int vk)
    {
        if (vk >= 0x30 && vk <= 0x39) return ImGuiKey._0 + (vk - 0x30);
        if (vk >= 0x41 && vk <= 0x5A) return ImGuiKey.A + (vk - 0x41);
        if (vk >= 0x60 && vk <= 0x69) return ImGuiKey.Keypad0 + (vk - 0x60);
        if (vk >= 0x70 && vk <= 0x7B) return ImGuiKey.F1 + (vk - 0x70);
        return vk switch
        {
            0x08 => ImGuiKey.Backspace,
            0x09 => ImGuiKey.Tab,
            0x0D => ImGuiKey.Enter,
            0x1B => ImGuiKey.Escape,
            0x20 => ImGuiKey.Space,
            0x21 => ImGuiKey.PageUp,
            0x22 => ImGuiKey.PageDown,
            0x23 => ImGuiKey.End,
            0x24 => ImGuiKey.Home,
            0x25 => ImGuiKey.LeftArrow,
            0x26 => ImGuiKey.UpArrow,
            0x27 => ImGuiKey.RightArrow,
            0x28 => ImGuiKey.DownArrow,
            0x2D => ImGuiKey.Insert,
            0x2E => ImGuiKey.Delete,
            0x6A => ImGuiKey.KeypadMultiply,
            0x6B => ImGuiKey.KeypadAdd,
            0x6D => ImGuiKey.KeypadSubtract,
            0x6E => ImGuiKey.KeypadDecimal,
            0x6F => ImGuiKey.KeypadDivide,
            0xBA => ImGuiKey.Semicolon,
            0xBB => ImGuiKey.Equal,
            0xBC => ImGuiKey.Comma,
            0xBD => ImGuiKey.Minus,
            0xBE => ImGuiKey.Period,
            0xBF => ImGuiKey.Slash,
            0xC0 => ImGuiKey.GraveAccent,
            0xDB => ImGuiKey.LeftBracket,
            0xDC => ImGuiKey.Backslash,
            0xDD => ImGuiKey.RightBracket,
            0xDE => ImGuiKey.Apostrophe,
            _ => ImGuiKey.None,
        };
    }

    // ── what is sent ────────────────────────────────────────────────────────

    private void SendFontTexture()
    {
        _fontSent = true;
        var body = new byte[13 + _font.Length];
        BinaryPrimitives.WriteUInt64LittleEndian(body, FontTexture);
        body[8] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(9), (ushort)_fontWidth);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(11), (ushort)_fontHeight);
        _font.CopyTo(body.AsSpan(13));
        _link.Send(Frames.UiTexture, body);
    }

    private void Send(ImDrawDataPtr data, ImGuiIOPtr io)
    {
        // seq (4, filled in last), flags, list count, then the lists.
        _length = 4;
        byte flags = (byte)((io.WantCaptureMouse ? 1 : 0) | (io.WantCaptureKeyboard ? 2 : 0) | (io.WantTextInput ? 4 : 0));
        Put(flags);
        int listsAt = _length;
        Put(0u);
        uint lists = 0;
        for (int n = 0; n < data.CmdListsCount; n++)
        {
            ImDrawListPtr list = data.CmdLists[n];
            int vertices = list.VtxBuffer.Size, indices = list.IdxBuffer.Size;
            if (vertices == 0 || indices == 0) continue;
            Put((uint)vertices);
            Put((uint)indices);
            int commandCountAt = _length;
            Put(0u);
            Put(new ReadOnlySpan<byte>((void*)list.VtxBuffer.Data, vertices * UiDrawList.VertexSize));
            Put(new ReadOnlySpan<byte>((void*)list.IdxBuffer.Data, indices * 2));
            uint commands = 0;
            for (int c = 0; c < list.CmdBuffer.Size; c++)
            {
                ImDrawCmdPtr cmd = list.CmdBuffer[c];
                if (cmd.UserCallback != IntPtr.Zero || cmd.ElemCount == 0) continue;   // callbacks (a backend's own drawing) have no picture here
                Put(cmd.ClipRect.X);
                Put(cmd.ClipRect.Y);
                Put(cmd.ClipRect.Z);
                Put(cmd.ClipRect.W);
                ulong texture = (ulong)(long)cmd.TextureId;
                if (texture >= RynthCore.HostUi.HostIcons.FirstId && !_iconsSent.Contains(texture)) _iconsDue.Add(texture);
                Put(texture);
                Put(cmd.VtxOffset);
                Put(cmd.IdxOffset);
                Put(cmd.ElemCount);
                commands++;
            }
            BinaryPrimitives.WriteUInt32LittleEndian(_buffer.AsSpan(commandCountAt), commands);
            lists++;
        }
        BinaryPrimitives.WriteUInt32LittleEndian(_buffer.AsSpan(listsAt), lists);
        SendIcons();

        // Same picture and same wants as the last one: nothing to say.
        ReadOnlySpan<byte> body = _buffer.AsSpan(4, _length - 4);
        if (_previousLength == _length - 4 && body.SequenceEqual(_previous.AsSpan(0, _previousLength))) return;
        if (_previous.Length < body.Length) _previous = new byte[Math.Max(body.Length, _previous.Length * 2)];
        body.CopyTo(_previous);
        _previousLength = body.Length;
        BinaryPrimitives.WriteUInt32LittleEndian(_buffer, ++_sequence);
        _link.Send(Frames.UiFrame, _buffer.AsSpan(0, _length));
    }

    // Icons (HostIcons) this client has been sent, and those the frame being built uses for the first time.
    private readonly HashSet<ulong> _iconsSent = new();
    private readonly List<ulong> _iconsDue = new();
    // Plugin pictures released (HostIcons.CopyReleased): how far this client has read, and the ids read.
    private int _releasedRead;
    private readonly List<ulong> _released = new();

    /// <summary>Each icon the frame uses for the first time goes to the client before the frame (UI_TEXTURE, op 1).</summary>
    private void SendIcons()
    {
        // Plugin pictures let go (ReleaseTexture): the client drops each one it was sent (UI_TEXTURE, op 0).
        _released.Clear();
        _releasedRead = RynthCore.HostUi.HostIcons.CopyReleased(_releasedRead, _released);
        foreach (ulong gone in _released)
        {
            if (!_iconsSent.Remove(gone)) continue;
            var drop = new byte[9];
            BinaryPrimitives.WriteUInt64LittleEndian(drop, gone);
            drop[8] = 0;
            _link.Send(Frames.UiTexture, drop);
        }
        foreach (ulong id in _iconsDue)
        {
            if (!_iconsSent.Add(id)) continue;
            if (!RynthCore.HostUi.HostIcons.TryRgba(id, out int w, out int h, out byte[] rgba) || rgba.Length != w * h * 4) continue;
            var body = new byte[13 + rgba.Length];
            BinaryPrimitives.WriteUInt64LittleEndian(body, id);
            body[8] = 1;
            BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(9), (ushort)w);
            BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(11), (ushort)h);
            rgba.CopyTo(body.AsSpan(13));
            _link.Send(Frames.UiTexture, body);
        }
        _iconsDue.Clear();
    }

    private void Ensure(int more)
    {
        if (_length + more <= _buffer.Length) return;
        int size = _buffer.Length;
        while (size < _length + more) size *= 2;
        Array.Resize(ref _buffer, size);
    }

    private void Put(byte v) { Ensure(1); _buffer[_length++] = v; }
    private void Put(uint v) { Ensure(4); BinaryPrimitives.WriteUInt32LittleEndian(_buffer.AsSpan(_length), v); _length += 4; }
    private void Put(ulong v) { Ensure(8); BinaryPrimitives.WriteUInt64LittleEndian(_buffer.AsSpan(_length), v); _length += 8; }
    private void Put(float v) { Ensure(4); BinaryPrimitives.WriteSingleLittleEndian(_buffer.AsSpan(_length), v); _length += 4; }
    private void Put(ReadOnlySpan<byte> v) { Ensure(v.Length); v.CopyTo(_buffer.AsSpan(_length)); _length += v.Length; }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_engineFonts)
        {
            // The engine's fonts are static: if they live in this context's atlas, they go with it.
            ImGui.SetCurrentContext(_context);
            HostDashboard.AtlasGone((IntPtr)ImGui.GetIO().Fonts.NativePtr);
        }
        ImGui.SetCurrentContext(IntPtr.Zero);
        ImGui.DestroyContext(_context);
    }
}
