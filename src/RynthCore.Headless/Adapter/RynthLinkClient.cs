// ============================================================================
//  RynthLinkClient.cs - the RynthLink protocol, and the client side of it.
//
//  This one file needs nothing but .NET, so a C# client can copy it as it is.
//  Implement IRynthClient, connect before the character enters the world, call
//  the methods on LinkClient as things happen and Poll() once a frame, all on
//  the thread that owns your session. Rynth's server side uses Frames and
//  LinkChannel from here too, so the two cannot drift apart.
// ============================================================================

#nullable enable

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace RynthLink;

/// <summary>Frame types. A frame is u32 length (type + body), u8 type, body; little-endian.</summary>
public static class Frames
{
    public const int Protocol = 1;
    public const int MaxLength = 16 * 1024 * 1024;

    // client to Rynth
    public const byte Hello = 0x01, ServerMessage = 0x02, Pose = 0x03, ServerTime = 0x04, Command = 0x05,
        OwnAction = 0x06, Selection = 0x07, UiView = 0x08, UiInput = 0x09,
        ReplayBegin = 0x0A, ReplayEnd = 0x0B, ActionResult = 0x0C, Camera = 0x0D,
        // Mattekar's coordinate_click (not in the 12-13 spec): a click on coordinates in its chat, f64 north (south < 0)
        // then f64 east (west < 0), little-endian. Seen 2026-12-18: 43.0N 66.9W = 0x0F, 43.0, -66.9.
        CoordinateClick = 0x0F;

    // Rynth to client
    public const byte HelloAck = 0x81, SendAction = 0x82, Print = 0x83, SendActionTracked = 0x84,
        Key = 0x90, AutoRun = 0x91, Stop = 0x92, Face = 0x93, Jump = 0x94, Select = 0xA0,
        UiTexture = 0xB0, UiFrame = 0xB1, Draw3D = 0xC0;

    /// <summary>DRAW3D shape kinds (proposed 0.5, capability "draw3d").</summary>
    public const byte ShapeLine = 1, ShapeRing = 2, ShapeTriangle = 3;

    /// <summary>Optional things Rynth can do, listed in HELLO_ACK's "features".</summary>
    public const string FeatureReplay = "replay", FeatureActionResults = "action_results";

    /// <summary>UI_INPUT event kinds.</summary>
    public const byte InputMousePos = 1, InputMouseButton = 2, InputWheel = 3, InputKey = 4, InputChar = 5, InputFocusLost = 6;

    /// <summary>u32 cell, f32 x y z, f32 qw qx qy qz, u8 onGround.</summary>
    public const int PoseLength = 4 + 7 * 4 + 1;

    /// <summary>Where a running Rynth writes its port and token.</summary>
    public static string DefaultDiscoveryPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RynthCore", "link.json");
}

/// <summary>One framed, non-blocking TCP connection.</summary>
public sealed class LinkChannel : IDisposable
{
    private const int MaxBacklog = 32 * 1024 * 1024;

    private readonly Socket _socket;
    private byte[] _in = new byte[64 * 1024];
    private int _inStart, _inEnd;
    private byte[] _out = new byte[16 * 1024];
    private int _outStart, _outEnd;

    public LinkChannel(Socket socket)
    {
        _socket = socket;
        socket.NoDelay = true;
        socket.Blocking = false;
    }

    public Socket Socket => _socket;

    /// <summary>Bytes queued to send that the other side has not taken yet.</summary>
    public int Pending => _outEnd - _outStart;

    public bool Closed { get; private set; }
    public string CloseReason { get; private set; } = "";

    /// <summary>Largest inbound frame accepted; a server keeps this small until the token is checked.</summary>
    public int InboundLimit { get; set; } = Frames.MaxLength;

    public void Send(byte type, ReadOnlySpan<byte> body)
    {
        if (Closed) return;
        if (body.Length >= Frames.MaxLength) throw new ArgumentException("frame too large", nameof(body));
        int need = 5 + body.Length;
        if (_outEnd - _outStart + need > MaxBacklog)
        {
            Close("the other side stopped reading");
            return;
        }
        if (_outEnd + need > _out.Length) Make(ref _out, ref _outStart, ref _outEnd, need);
        BinaryPrimitives.WriteUInt32LittleEndian(_out.AsSpan(_outEnd), (uint)(body.Length + 1));
        _out[_outEnd + 4] = type;
        body.CopyTo(_out.AsSpan(_outEnd + 5));
        _outEnd += need;
        Flush();
    }

    public void Flush()
    {
        while (!Closed && _outStart < _outEnd)
        {
            int n = _socket.Send(_out.AsSpan(_outStart, _outEnd - _outStart), SocketFlags.None, out SocketError error);
            if (error == SocketError.WouldBlock) return;
            if (error != SocketError.Success)
            {
                Close($"send failed: {error}");
                return;
            }
            _outStart += n;
        }
        if (_outStart == _outEnd) _outStart = _outEnd = 0;
    }

    /// <summary>The next whole frame, if one has arrived. Frames received before a close are still returned.</summary>
    public bool TryReceive(out byte type, out byte[] body)
    {
        type = 0;
        body = Array.Empty<byte>();
        while (true)
        {
            int have = _inEnd - _inStart;
            if (have >= 4)
            {
                uint length = BinaryPrimitives.ReadUInt32LittleEndian(_in.AsSpan(_inStart));
                if (length == 0 || length > (uint)InboundLimit)
                {
                    _inStart = _inEnd = 0;
                    Close($"bad frame length {length}");
                    return false;
                }
                int whole = 4 + (int)length;
                if (have >= whole)
                {
                    type = _in[_inStart + 4];
                    body = _in.AsSpan(_inStart + 5, (int)length - 1).ToArray();
                    _inStart += whole;
                    if (_inStart == _inEnd) _inStart = _inEnd = 0;
                    return true;
                }
                if (_inStart + whole > _in.Length) Make(ref _in, ref _inStart, ref _inEnd, whole - have);
            }
            if (!Fill()) return false;
        }
    }

    private bool Fill()
    {
        if (Closed) return false;
        if (_inEnd == _in.Length) Make(ref _in, ref _inStart, ref _inEnd, 4096);
        int n = _socket.Receive(_in.AsSpan(_inEnd), SocketFlags.None, out SocketError error);
        if (error == SocketError.WouldBlock) return false;
        if (error != SocketError.Success)
        {
            Close($"receive failed: {error}");
            return false;
        }
        if (n == 0)
        {
            Close("closed by the other side");
            return false;
        }
        _inEnd += n;
        return true;
    }

    /// <summary>Moves the unread bytes to the front, growing until <paramref name="more"/> bytes fit after them.</summary>
    private static void Make(ref byte[] buffer, ref int start, ref int end, int more)
    {
        int used = end - start;
        int size = buffer.Length;
        while (size < used + more) size *= 2;
        byte[] into = size == buffer.Length ? buffer : new byte[size];
        Buffer.BlockCopy(buffer, start, into, 0, used);
        buffer = into;
        start = 0;
        end = used;
    }

    public void Close(string why)
    {
        if (Closed) return;
        Closed = true;
        CloseReason = why;
        _socket.Close();
    }

    public void Dispose() => Close("disposed");
}

/// <summary>One ImGui draw command: ElemCount indices from IdxOffset, vertex indices offset by VtxOffset, scissored to the clip rectangle.</summary>
public readonly record struct UiCommand(float ClipX0, float ClipY0, float ClipX1, float ClipY1, ulong Texture,
    uint VtxOffset, uint IdxOffset, uint ElemCount);

/// <summary>
/// One ImGui draw list. A vertex is 20 bytes: f32 x, f32 y, f32 u, f32 v, then four colour bytes
/// R, G, B, A (straight alpha). An index is a u16; add the command's VtxOffset to it.
/// </summary>
public sealed class UiDrawList
{
    public const int VertexSize = 20, CommandSize = 36;
    public int VertexCount, IndexCount;
    public ReadOnlyMemory<byte> Vertices, Indices;
    public UiCommand[] Commands = Array.Empty<UiCommand>();
}

/// <summary>A whole panel picture, and what Rynth wants the player's input for.</summary>
public sealed class UiFrameData
{
    public uint Sequence;
    /// <summary>The pointer is over a Rynth window: it, not the game, should have the click.</summary>
    public bool WantMouse;
    /// <summary>A Rynth window has the keyboard (a text box is active): don't also pass keys to the game.</summary>
    public bool WantKeyboard;
    /// <summary>Typed characters are wanted (a text box is active).</summary>
    public bool WantText;
    public List<UiDrawList> Lists = new();
}

/// <summary>
/// One shape in the world (DRAW3D). Points are in <see cref="Draw3DData.Landblock"/>'s frame: X east, Y up,
/// Z north, metres from the landblock's south-west corner.
/// Line: x1 y1 z1 x2 y2 z2 thickness. Ring: x y z radius thickness height (a flat band with a wall of that
/// height). Triangle: x1 y1 z1 x2 y2 z2 x3 y3 z3, filled.
/// </summary>
public readonly record struct Shape3D(byte Kind, uint Argb, float[] Values);

/// <summary>Everything Rynth wants drawn in the world now; it replaces the last set (an empty one clears it).</summary>
public sealed class Draw3DData
{
    /// <summary>The landblock the points are relative to (0xXXYY0000: XX east-west, YY north-south); 0 when empty.</summary>
    public uint Landblock;
    public List<Shape3D> Shapes = new();
}

/// <summary>What became of an action Rynth asked the client to send (ACTION_RESULT's status).</summary>
public enum ActionStatus : byte
{
    /// <summary>It was sent to the server.</summary>
    Accepted = 0,
    /// <summary>The client won't start it now.</summary>
    Busy = 1,
    /// <summary>It can't be done: no such item, out of range and the like.</summary>
    Refused = 2,
    /// <summary>The client tried and couldn't send it.</summary>
    FailedToSend = 3,
}

/// <summary>
/// What a client does when Rynth asks. Movement is only asked for if the client offered
/// "move" (and "jump"), selection only with "select".
/// </summary>
public interface IRynthClient
{
    /// <summary>Send as a game action (0xF7B1) with the client's OWN sequence number.</summary>
    void SendAction(uint actionType, ReadOnlySpan<byte> payload);

    /// <summary>
    /// Only with the "action_results" capability: like <see cref="SendAction"/>, but say what became
    /// of it. <paramref name="code"/> is an AC error code if one fits, otherwise 0. The default sends
    /// it and reports it accepted; override it to turn the action into your own operation and
    /// report a refusal.
    /// </summary>
    ActionStatus SendActionTracked(uint actionType, ReadOnlySpan<byte> payload, out uint code)
    {
        SendAction(actionType, payload);
        code = 0;
        return ActionStatus.Accepted;
    }

    /// <summary>Show a line in the chat window (not sent to the server).</summary>
    void Print(uint chatType, string text);

    /// <summary>Hold or release a movement key; <paramref name="motion"/> is AC's motion command.</summary>
    void Key(uint motion, bool down, bool run);

    void AutoRun(bool on);

    /// <summary>Release every movement key.</summary>
    void Stop();

    /// <summary>Face a compass heading at once (degrees, 0 = north, clockwise).</summary>
    void Face(float headingDegrees);

    void Jump(float extent, float vx, float vy, float vz);

    void Select(uint objectId);

    /// <summary>Only with the "ui" capability: make or replace texture <paramref name="id"/> (RGBA, 8 bits each, straight alpha).</summary>
    void UiTexture(ulong id, int width, int height, ReadOnlySpan<byte> rgba) { }

    void UiTextureDestroy(ulong id) { }

    /// <summary>Only with the "ui" capability: draw this on top of the game. Keep drawing the last one until the next arrives.</summary>
    void UiFrame(UiFrameData frame) { }

    /// <summary>Only with the "draw3d" capability: draw these shapes in the world, in place of the last set.</summary>
    void Draw3D(Draw3DData shapes) { }
}

/// <summary>A client's connection to Rynth.</summary>
public sealed class LinkClient : IDisposable
{
    private readonly LinkChannel _link;
    private readonly IRynthClient _client;
    private readonly HashSet<uint> _held = new();
    private readonly MemoryStream _input = new();
    private readonly HashSet<string> _capabilities = new(StringComparer.Ordinal);
    private readonly HashSet<string> _features = new(StringComparer.Ordinal);
    private bool _autoRun, _replaying;

    private LinkClient(LinkChannel link, IRynthClient client)
    {
        _link = link;
        _client = client;
    }

    public bool Connected => !_link.Closed;
    public string CloseReason => _link.CloseReason;

    /// <summary>True once Rynth has accepted the token.</summary>
    public bool Ready { get; private set; }

    /// <summary>Chat lines starting with one of these are Rynth's.</summary>
    public IReadOnlyList<string> CommandPrefixes { get; private set; } = Array.Empty<string>();

    /// <summary>What this Rynth can do beyond the basics (HELLO_ACK's "features"); empty until <see cref="Ready"/>.</summary>
    public IReadOnlyCollection<string> Features => _features;

    /// <summary>The plugins Rynth runs for this client (HELLO_ACK's "plugins", 0.5); empty until <see cref="Ready"/> or from an older Rynth.</summary>
    public IReadOnlyList<string> Plugins { get; private set; } = Array.Empty<string>();

    /// <summary>The plugins this Rynth would also run if asked for them by name (HELLO_ACK's "optionalPlugins", 0.5).</summary>
    public IReadOnlyList<string> OptionalPlugins { get; private set; } = Array.Empty<string>();

    /// <summary>True when this client announced "replay" and this Rynth accepts replays: see <see cref="ReplayBegin"/>.</summary>
    public bool CanReplay => Ready && _capabilities.Contains(Frames.FeatureReplay) && _features.Contains(Frames.FeatureReplay);

    /// <summary>
    /// Connects to the Rynth that wrote <paramref name="discoveryPath"/> (null = the usual place)
    /// and says hello. Throws if there is none. <paramref name="plugins"/>: the optional plugins to run
    /// for this client, by name (0.5; see <see cref="OptionalPlugins"/>); null or empty = only the ones
    /// Rynth always runs.
    /// </summary>
    public static LinkClient Connect(IRynthClient client, string clientName, string account, string datFolder,
        IEnumerable<string> capabilities, string? discoveryPath = null, IEnumerable<string>? plugins = null)
    {
        using JsonDocument found = JsonDocument.Parse(File.ReadAllText(discoveryPath ?? Frames.DefaultDiscoveryPath));
        int port = found.RootElement.GetProperty("port").GetInt32();
        string token = found.RootElement.GetProperty("token").GetString() ?? "";

        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            // A port file left by a Rynth that was killed must not stall the game: Windows spends
            // two seconds on a closed port, so wait only a quarter of one.
            IAsyncResult pending = socket.BeginConnect(IPAddress.Loopback, port, null, null);
            if (!pending.AsyncWaitHandle.WaitOne(250)) throw new SocketException((int)SocketError.TimedOut);
            socket.EndConnect(pending);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
        var connection = new LinkClient(new LinkChannel(socket), client);

        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            json.WriteNumber("protocol", Frames.Protocol);
            json.WriteString("token", token);
            json.WriteString("client", clientName);
            json.WriteString("account", account);
            json.WriteString("datDir", datFolder);
            json.WriteStartArray("capabilities");
            foreach (string capability in capabilities)
            {
                connection._capabilities.Add(capability);
                json.WriteStringValue(capability);
            }
            json.WriteEndArray();
            string[] wanted = plugins?.Where(p => !string.IsNullOrWhiteSpace(p)).ToArray() ?? Array.Empty<string>();
            if (wanted.Length > 0)
            {
                json.WriteStartArray("plugins");
                foreach (string plugin in wanted) json.WriteStringValue(plugin);
                json.WriteEndArray();
            }
            json.WriteEndObject();
        }
        connection._link.Send(Frames.Hello, buffer.ToArray());
        return connection;
    }

    private static string[] Names(JsonElement o, string name)
        => o.TryGetProperty(name, out JsonElement list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Select(e => e.ValueKind == JsonValueKind.String ? e.GetString() ?? "" : "").Where(n => n.Length > 0).ToArray()
            : Array.Empty<string>();

    // ── client to Rynth ─────────────────────────────────────────────────────

    /// <summary>A whole server game message, opcode first, copied before the client handles it.</summary>
    public void ServerMessage(ReadOnlySpan<byte> message) => _link.Send(Frames.ServerMessage, message);

    /// <summary>Where the player is, as the client reports it to the server.</summary>
    public void Pose(uint cell, float x, float y, float z, float qw, float qx, float qy, float qz, bool onGround)
    {
        Span<byte> b = stackalloc byte[Frames.PoseLength];
        BinaryPrimitives.WriteUInt32LittleEndian(b, cell);
        ReadOnlySpan<float> values = stackalloc float[] { x, y, z, qw, qx, qy, qz };
        for (int i = 0; i < values.Length; i++)
            BinaryPrimitives.WriteSingleLittleEndian(b.Slice(4 + 4 * i), values[i]);
        b[Frames.PoseLength - 1] = onGround ? (byte)1 : (byte)0;
        _link.Send(Frames.Pose, b);
    }

    /// <summary>The player clicked coordinates in the client's chat: north (south below 0) and east (west below 0).</summary>
    public void CoordinateClick(double north, double east)
    {
        Span<byte> b = stackalloc byte[16];
        BinaryPrimitives.WriteDoubleLittleEndian(b, north);
        BinaryPrimitives.WriteDoubleLittleEndian(b[8..], east);
        _link.Send(Frames.CoordinateClick, b);
    }

    public void ServerTime(double time)
    {
        Span<byte> b = stackalloc byte[8];
        BinaryPrimitives.WriteDoubleLittleEndian(b, time);
        _link.Send(Frames.ServerTime, b);
    }

    /// <summary>True when the typed line is Rynth's: it has been passed on, don't send it to the server.</summary>
    public bool TryCommand(string line)
    {
        foreach (string prefix in CommandPrefixes)
        {
            if (!line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            if (line.Length > prefix.Length && line[prefix.Length] != ' ') continue;
            _link.Send(Frames.Command, Encoding.UTF8.GetBytes(line));
            return true;
        }
        return false;
    }

    /// <summary>A game action the client sent for the player, not one Rynth asked for.</summary>
    public void OwnAction(uint actionType, ReadOnlySpan<byte> payload)
    {
        var b = new byte[4 + payload.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(b, actionType);
        payload.CopyTo(b.AsSpan(4));
        _link.Send(Frames.OwnAction, b);
    }

    public void Selection(uint objectId) => SendU32(Frames.Selection, objectId);

    // ── late attach (capability "replay") ───────────────────────────────────

    /// <summary>
    /// Starts a replay: the history the client kept follows as ordinary <see cref="ServerMessage"/>
    /// (and Pose and ServerTime) calls, in order, then <see cref="ReplayEnd"/>. Between the two Rynth
    /// builds its world without telling its plugins; at the end it treats the character as just
    /// logged in. Returns false, and sends nothing, unless <see cref="CanReplay"/>: wait for
    /// <see cref="Ready"/> before asking.
    /// </summary>
    public bool ReplayBegin()
    {
        if (!CanReplay || _replaying) return false;
        _replaying = true;
        _link.Send(Frames.ReplayBegin, ReadOnlySpan<byte>.Empty);
        return true;
    }

    /// <summary>Ends a replay: live traffic follows. Does nothing if none was begun.</summary>
    public void ReplayEnd()
    {
        if (!_replaying) return;
        _replaying = false;
        _link.Send(Frames.ReplayEnd, ReadOnlySpan<byte>.Empty);
    }

    private void SendU32(byte type, uint value)
    {
        Span<byte> b = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(b, value);
        _link.Send(type, b);
    }

    // ── shapes in the world (capability "draw3d") ───────────────────────────

    /// <summary>
    /// The camera, so Rynth can put its windows' markers over things in the world (WorldToScreen): the landblock
    /// the matrix is relative to (0xXXYY0000, or the camera's cell), the view-projection matrix for row vectors
    /// (clip = [x y z 1] x M, 16 floats row by row, D3D axes: X east, Y up, Z north, metres from that landblock's
    /// south-west corner, clip depth 0..w) and the view's size in pixels. Send it when it changes.
    /// </summary>
    public void Camera(uint landblock, ReadOnlySpan<float> viewProjection, float width, float height)
    {
        if (viewProjection.Length != 16) throw new ArgumentException("16 floats", nameof(viewProjection));
        Span<byte> b = stackalloc byte[4 + 64 + 8];
        BinaryPrimitives.WriteUInt32LittleEndian(b, landblock);
        for (int i = 0; i < 16; i++) BinaryPrimitives.WriteSingleLittleEndian(b.Slice(4 + 4 * i), viewProjection[i]);
        BinaryPrimitives.WriteSingleLittleEndian(b.Slice(68), width);
        BinaryPrimitives.WriteSingleLittleEndian(b.Slice(72), height);
        _link.Send(Frames.Camera, b);
    }

    // ── panels (capability "ui") ────────────────────────────────────────────

    /// <summary>
    /// Where Rynth's panels go: the size of the area they cover in pixels, the player's interface
    /// scale (1 = normal) and whether to draw them at all. Send it when it changes; no frames come
    /// until it says visible.
    /// </summary>
    public void UiView(float width, float height, float scale, bool visible)
    {
        Span<byte> b = stackalloc byte[13];
        BinaryPrimitives.WriteSingleLittleEndian(b, width);
        BinaryPrimitives.WriteSingleLittleEndian(b.Slice(4), height);
        BinaryPrimitives.WriteSingleLittleEndian(b.Slice(8), scale);
        b[12] = visible ? (byte)1 : (byte)0;
        _link.Send(Frames.UiView, b);
    }

    /// <summary>The pointer, in pixels from the top left of the area given to <see cref="UiView"/>. Send it while panels are visible, over them or not.</summary>
    public void UiMouseMove(float x, float y)
    {
        Span<byte> b = stackalloc byte[9];
        b[0] = Frames.InputMousePos;
        BinaryPrimitives.WriteSingleLittleEndian(b.Slice(1), x);
        BinaryPrimitives.WriteSingleLittleEndian(b.Slice(5), y);
        _input.Write(b);
    }

    /// <summary>
    /// The pointer is over the client's own UI (a window of its own on top of Rynth's), or off the view: Rynth's
    /// panels hover nothing and stop wanting the mouse. Send this, and no button, while the client's UI has the
    /// pointer; a client that sent the plain position there had Rynth's window underneath take the click
    /// (2026-12-15). It is ImGui's "no mouse" position, (-FLT_MAX, -FLT_MAX).
    /// </summary>
    public void UiMouseAway() => UiMouseMove(-float.MaxValue, -float.MaxValue);

    /// <summary>Button 0 left, 1 right, 2 middle.</summary>
    public void UiMouseButton(int button, bool down) => _input.Write(new byte[] { Frames.InputMouseButton, (byte)button, down ? (byte)1 : (byte)0 });

    /// <summary>Wheel notches: positive y is up, positive x is right.</summary>
    public void UiWheel(float dx, float dy)
    {
        Span<byte> b = stackalloc byte[9];
        b[0] = Frames.InputWheel;
        BinaryPrimitives.WriteSingleLittleEndian(b.Slice(1), dx);
        BinaryPrimitives.WriteSingleLittleEndian(b.Slice(5), dy);
        _input.Write(b);
    }

    /// <summary>A key as a Windows virtual-key code (VK_RETURN 0x0D, VK_LEFT 0x25, 'A' 0x41, ...), including the modifiers.</summary>
    public void UiKey(int virtualKey, bool down)
    {
        Span<byte> b = stackalloc byte[4];
        b[0] = Frames.InputKey;
        BinaryPrimitives.WriteUInt16LittleEndian(b.Slice(1), (ushort)virtualKey);
        b[3] = down ? (byte)1 : (byte)0;
        _input.Write(b);
    }

    /// <summary>A typed character (a Unicode code point), only while <see cref="UiFrameData.WantText"/> is set.</summary>
    public void UiChar(uint codePoint)
    {
        Span<byte> b = stackalloc byte[5];
        b[0] = Frames.InputChar;
        BinaryPrimitives.WriteUInt32LittleEndian(b.Slice(1), codePoint);
        _input.Write(b);
    }

    /// <summary>The window lost focus: every key and button is up.</summary>
    public void UiFocusLost() => _input.WriteByte(Frames.InputFocusLost);

    private void FlushInput()
    {
        if (_input.Length == 0) return;
        _link.Send(Frames.UiInput, _input.GetBuffer().AsSpan(0, (int)_input.Length));
        _input.SetLength(0);
    }

    // ── Rynth to client ─────────────────────────────────────────────────────

    /// <summary>
    /// Does what Rynth has asked since the last call. If the connection has dropped, releases
    /// any key Rynth was holding, once.
    /// </summary>
    public void Poll()
    {
        FlushInput();
        _link.Flush();
        while (_link.TryReceive(out byte type, out byte[] body))
            Dispatch(type, body);
        if (_link.Closed && (_autoRun || _held.Count > 0))
        {
            ForgetKeys();
            _client.Stop();
        }
    }

    private void ForgetKeys()
    {
        _autoRun = false;
        _held.Clear();
    }

    private void Dispatch(byte type, byte[] body)
    {
        ReadOnlySpan<byte> b = body;
        switch (type)
        {
            case Frames.HelloAck:
                using (JsonDocument ack = JsonDocument.Parse(body))
                {
                    var prefixes = new List<string>();
                    foreach (JsonElement p in ack.RootElement.GetProperty("commandPrefixes").EnumerateArray())
                        prefixes.Add(p.GetString() ?? "");
                    CommandPrefixes = prefixes;
                    // "features" is optional: a Rynth from before 0.4 doesn't send it.
                    if (ack.RootElement.TryGetProperty("features", out JsonElement features) && features.ValueKind == JsonValueKind.Array)
                        foreach (JsonElement f in features.EnumerateArray())
                            if (f.GetString() is { Length: > 0 } feature) _features.Add(feature);
                    // "plugins" and "optionalPlugins" are optional too: a Rynth from before 0.5 doesn't send them.
                    Plugins = Names(ack.RootElement, "plugins");
                    OptionalPlugins = Names(ack.RootElement, "optionalPlugins");
                    Ready = true;
                }
                break;
            case Frames.SendAction when b.Length >= 4:
                _client.SendAction(BinaryPrimitives.ReadUInt32LittleEndian(b), b.Slice(4));
                break;
            case Frames.SendActionTracked when b.Length >= 8:
            {
                uint id = BinaryPrimitives.ReadUInt32LittleEndian(b);
                ActionStatus status = _client.SendActionTracked(BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(4)), b.Slice(8), out uint code);
                Span<byte> result = stackalloc byte[9];
                BinaryPrimitives.WriteUInt32LittleEndian(result, id);
                result[4] = (byte)status;
                BinaryPrimitives.WriteUInt32LittleEndian(result.Slice(5), code);
                _link.Send(Frames.ActionResult, result);
                break;
            }
            case Frames.Print when b.Length >= 4:
                _client.Print(BinaryPrimitives.ReadUInt32LittleEndian(b), Encoding.UTF8.GetString(b.Slice(4)));
                break;
            case Frames.Key when b.Length >= 6:
            {
                uint motion = BinaryPrimitives.ReadUInt32LittleEndian(b);
                if (b[4] != 0) _held.Add(motion);
                else _held.Remove(motion);
                _client.Key(motion, b[4] != 0, b[5] != 0);
                break;
            }
            case Frames.AutoRun when b.Length >= 1:
                _autoRun = b[0] != 0;
                _client.AutoRun(_autoRun);
                break;
            case Frames.Stop:
                ForgetKeys();
                _client.Stop();
                break;
            case Frames.Face when b.Length >= 4:
                _client.Face(BinaryPrimitives.ReadSingleLittleEndian(b));
                break;
            case Frames.Jump when b.Length >= 16:
                _client.Jump(BinaryPrimitives.ReadSingleLittleEndian(b), BinaryPrimitives.ReadSingleLittleEndian(b.Slice(4)),
                    BinaryPrimitives.ReadSingleLittleEndian(b.Slice(8)), BinaryPrimitives.ReadSingleLittleEndian(b.Slice(12)));
                break;
            case Frames.Select when b.Length >= 4:
                _client.Select(BinaryPrimitives.ReadUInt32LittleEndian(b));
                break;
            case Frames.UiTexture when b.Length >= 9:
                ParseTexture(b);
                break;
            case Frames.UiFrame when b.Length >= 9:
                ParseFrame(b);
                break;
            case Frames.Draw3D when b.Length >= 8:
                ParseDraw3D(b);
                break;
        }
    }

    private void ParseTexture(ReadOnlySpan<byte> b)
    {
        ulong id = BinaryPrimitives.ReadUInt64LittleEndian(b);
        if (b[8] == 0)
        {
            _client.UiTextureDestroy(id);
            return;
        }
        if (b.Length < 13) return;
        int width = BinaryPrimitives.ReadUInt16LittleEndian(b.Slice(9)), height = BinaryPrimitives.ReadUInt16LittleEndian(b.Slice(11));
        if (width == 0 || height == 0 || b.Length - 13 < (long)width * height * 4) return;
        _client.UiTexture(id, width, height, b.Slice(13, width * height * 4));
    }

    private void ParseDraw3D(ReadOnlySpan<byte> b)
    {
        var d = new Draw3DData { Landblock = BinaryPrimitives.ReadUInt32LittleEndian(b) };
        uint count = BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(4));
        int at = 8;
        for (uint i = 0; i < count && at + 5 <= b.Length; i++)
        {
            byte kind = b[at];
            int values = kind switch { Frames.ShapeLine => 7, Frames.ShapeRing => 6, Frames.ShapeTriangle => 9, _ => -1 };
            if (values < 0 || at + 5 + 4 * values > b.Length) break;   // a kind this client doesn't know: the rest can't be read
            uint argb = BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(at + 1));
            var v = new float[values];
            for (int k = 0; k < values; k++) v[k] = BinaryPrimitives.ReadSingleLittleEndian(b.Slice(at + 5 + 4 * k));
            d.Shapes.Add(new Shape3D(kind, argb, v));
            at += 5 + 4 * values;
        }
        _client.Draw3D(d);
    }

    private void ParseFrame(ReadOnlySpan<byte> b)
    {
        var frame = new UiFrameData
        {
            Sequence = BinaryPrimitives.ReadUInt32LittleEndian(b),
            WantMouse = (b[4] & 1) != 0,
            WantKeyboard = (b[4] & 2) != 0,
            WantText = (b[4] & 4) != 0,
        };
        uint lists = BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(5));
        int at = 9;
        for (uint i = 0; i < lists; i++)
        {
            if (b.Length - at < 12) return;
            long vertices = BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(at)), indices = BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(at + 4)),
                commands = BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(at + 8));
            at += 12;
            long need = vertices * UiDrawList.VertexSize + indices * 2 + commands * UiDrawList.CommandSize;
            if (need > b.Length - at) return;
            var list = new UiDrawList
            {
                VertexCount = (int)vertices,
                IndexCount = (int)indices,
                Vertices = b.Slice(at, (int)vertices * UiDrawList.VertexSize).ToArray(),
                Indices = b.Slice(at + (int)vertices * UiDrawList.VertexSize, (int)indices * 2).ToArray(),
                Commands = new UiCommand[commands],
            };
            at += (int)vertices * UiDrawList.VertexSize + (int)indices * 2;
            for (int c = 0; c < commands; c++, at += UiDrawList.CommandSize)
            {
                ReadOnlySpan<byte> m = b.Slice(at, UiDrawList.CommandSize);
                list.Commands[c] = new UiCommand(
                    BinaryPrimitives.ReadSingleLittleEndian(m), BinaryPrimitives.ReadSingleLittleEndian(m.Slice(4)),
                    BinaryPrimitives.ReadSingleLittleEndian(m.Slice(8)), BinaryPrimitives.ReadSingleLittleEndian(m.Slice(12)),
                    BinaryPrimitives.ReadUInt64LittleEndian(m.Slice(16)),
                    BinaryPrimitives.ReadUInt32LittleEndian(m.Slice(24)), BinaryPrimitives.ReadUInt32LittleEndian(m.Slice(28)),
                    BinaryPrimitives.ReadUInt32LittleEndian(m.Slice(32)));
            }
            frame.Lists.Add(list);
        }
        _client.UiFrame(frame);
    }

    public void Dispose() => _link.Dispose();
}
