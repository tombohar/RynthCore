// ============================================================================
//  RynthCore.Headless - Adapter/RemoteSession.cs
//  The GameSession of a character played in somebody else's client. The client
//  owns the server connection: it copies the server's messages to us (they feed
//  the same world model a headless character has), tells us where the player is
//  and what time the server says, and does what we ask: send a game action,
//  press a movement key, print a line.
//
//  Login state is read off the messages: CharacterList = at character select,
//  PlayerCreate = in the world, CharacterLogOff = back out. One RemoteSession is
//  one login; AdapterServer makes a new one after a logout.
// ============================================================================

using System.Buffers.Binary;
using System.Text;
using RynthLink;
using RynthCore.Headless.Messages;
using RynthCore.Headless.Session;
using RynthCore.Headless.World;
using RynthCore.PluginSdk.Net;

namespace RynthCore.Headless.Adapter;

public sealed class RemoteSession : GameSession
{
    /// <summary>A client may skip results for actions it doesn't track; only this many of the latest are remembered.</summary>
    private const uint PendingWindow = 256;

    private readonly Action<byte, byte[]> _send;
    private readonly bool _move, _jump, _select, _tracked;
    private readonly Dictionary<uint, uint> _pending = new();   // action id -> action type
    private uint _nextActionId;
    private double _serverTime;
    private long _serverTimeAt;
    private WorldPosition? _pose;
    private bool _selectionFromClient;

    public RemoteSession(Action<byte, byte[]> send, IReadOnlyCollection<string> capabilities, Func<long> nowMs)
        : base(nowMs)
    {
        _send = send;
        _move = capabilities.Contains("move");
        _jump = capabilities.Contains("jump");
        _select = capabilities.Contains("select");
        _tracked = capabilities.Contains("action_results");
    }

    /// <summary>
    /// True between REPLAY_BEGIN and REPLAY_END: what arrives is history the client kept, not what is happening
    /// now, so an action the player took then is not one we are waiting on.
    /// </summary>
    internal bool Replaying { get; set; }

    public override bool CanMove => _move;
    public override bool CanJump => _jump;

    public override double ServerTimeNow => _serverTime <= 0 ? 0 : _serverTime + (NowMs - _serverTimeAt) / 1000.0;

    /// <summary>What survives a logout: the world's name and the clock.</summary>
    internal void CarryOver(RemoteSession from)
    {
        WorldName = from.WorldName;
        _serverTime = from._serverTime;
        _serverTimeAt = from._serverTimeAt;
    }

    internal void Disconnected() => SetState(SessionState.Closed);

    // ── a client that remembers another stance ──────────────────────────────

    // DreamWeave Web keeps its own stance over a relog (2026-12-27): after a logout in melee it still said melee while
    // the server and we had peace, took every "change to melee" as done and sent nothing, and Rynth never fought again.
    // So a change the server says nothing about is followed by the stance the server last gave: that one differs from
    // what such a client remembers, so it sends it, and the plugin's next change goes through.
    private const uint CombatModeKey = 40;
    private const long StanceAnswerMs = 3_000, StanceRepairGapMs = 10_000;
    private long _stanceAskedAt = -1, _stanceRepairedAt = -StanceRepairGapMs;
    private bool _repairingStance;

    /// <summary>The stance the server last gave the player; peace until it says.</summary>
    private uint ServerStance => World.PlayerObject is { } me && me.TryGetInt(CombatModeKey, out int m) && m > 0 ? (uint)m : 1u;

    /// <summary>Once per pass of the connection, while the character's events are live.</summary>
    internal void Tick()
    {
        if (_stanceAskedAt < 0 || State != SessionState.InWorld) return;
        long now = NowMs;
        if (now - _stanceAskedAt < StanceAnswerMs || now - _stanceRepairedAt < StanceRepairGapMs) return;
        _stanceAskedAt = -1;
        _stanceRepairedAt = now;
        _repairingStance = true;
        try { SetCombatMode(ServerStance); }
        finally { _repairingStance = false; }
    }

    private void StanceAsked(ReadOnlySpan<byte> payload)
    {
        if (_repairingStance || payload.Length < 4) return;
        if (BinaryPrimitives.ReadUInt32LittleEndian(payload) == ServerStance) _stanceAskedAt = -1;
        else if (_stanceAskedAt < 0) _stanceAskedAt = NowMs;   // asked again: the wait is from the first time
    }

    /// <summary>Any word from the server about the player's stance answers the change, a refusal (peace) too.</summary>
    private static bool IsStanceUpdate(byte[] m) => m.Length >= 13
        && BinaryPrimitives.ReadUInt32LittleEndian(m) == PrivateUpdateInt
        && BinaryPrimitives.ReadUInt32LittleEndian(m.AsSpan(5)) == CombatModeKey;   // after the opcode and a sequence byte

    private const uint PrivateUpdateInt = 0x02CD;

    // ── from the client ─────────────────────────────────────────────────────

    /// <summary>Handles the frames that concern the session; the host takes Command and Selection.</summary>
    internal void Receive(byte type, byte[] body)
    {
        switch (type)
        {
            case Frames.ServerMessage:
                OnServerMessage(body);
                break;
            case Frames.Pose when body.Length >= Frames.PoseLength:
                OnPose(body);
                break;
            case Frames.ServerTime when body.Length >= 8:
                _serverTime = BinaryPrimitives.ReadDoubleLittleEndian(body);
                _serverTimeAt = NowMs;
                break;
            case Frames.OwnAction when body.Length >= 4:
                if (!Replaying) RaiseOwnAction(BinaryPrimitives.ReadUInt32LittleEndian(body));
                break;
            case Frames.ActionResult when body.Length >= 9:
                OnActionResult(body);
                break;
        }
    }

    /// <summary>The client's own outcome of an action we asked for; the server's answer still comes as a message.</summary>
    private void OnActionResult(byte[] b)
    {
        uint id = BinaryPrimitives.ReadUInt32LittleEndian(b);
        int status = b[4];
        if (!_pending.Remove(id, out uint type)) return;   // not tracked, already answered, or too old
        if (status != 0 && type == ActionType.ChangeCombatMode) _stanceAskedAt = -1;   // the client said no: it knows better
        if (status != 0) RaiseActionFailed(type, status, BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(5)));
    }

    private void OnServerMessage(byte[] m)
    {
        if (!ServerMessage.TryFromWire(m, out ServerMessage msg)) return;
        RaiseRawMessage(msg.Opcode, m);
        World.Apply(msg);
        if (IsStanceUpdate(m)) _stanceAskedAt = -1;
        ReadChat(msg);
        switch (msg.Opcode)
        {
            case Opcode.CharacterList:
            case Opcode.CharacterLogOff:
                SetState(SessionState.CharacterSelect);
                break;
            case Opcode.ServerName:
                if (LoginMessages.TryParseServerName(msg.Body, out _, out _, out string world)) WorldName = world;
                break;
            case Opcode.PlayerCreate:
                SetState(SessionState.InWorld);
                break;
        }
        // A position that arrived before the player's object did.
        ApplyPose();
    }

    private void OnPose(byte[] b)
    {
        float F(int i) => BinaryPrimitives.ReadSingleLittleEndian(b.AsSpan(4 + 4 * i));
        var p = new WorldPosition(BinaryPrimitives.ReadUInt32LittleEndian(b), F(0), F(1), F(2), F(3), F(4), F(5), F(6));
        if (!float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z) || !float.IsFinite(p.Qw) || !float.IsFinite(p.Qz))
            return;
        _pose = p;
        ApplyPose();
    }

    private void ApplyPose()
    {
        if (_pose is not { } p || World.PlayerObject is not { } me) return;
        me.Position = p;
        _pose = null;
    }

    /// <summary>The player picked something in the client; don't ask the client to select it again.</summary>
    internal void ClientSelected(Action select)
    {
        _selectionFromClient = true;
        try { select(); }
        finally { _selectionFromClient = false; }
    }

    // ── to the client ───────────────────────────────────────────────────────

    protected override void SendAction(uint type, ReadOnlySpan<byte> payload)
    {
        if (type == ActionType.ChangeCombatMode) StanceAsked(payload);
        if (_tracked)
        {
            uint id = ++_nextActionId;
            _pending[id] = type;
            _pending.Remove(id - PendingWindow);
            var t = new byte[8 + payload.Length];
            BinaryPrimitives.WriteUInt32LittleEndian(t, id);
            BinaryPrimitives.WriteUInt32LittleEndian(t.AsSpan(4), type);
            payload.CopyTo(t.AsSpan(8));
            _send(Frames.SendActionTracked, t);
            return;
        }
        var b = new byte[4 + payload.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(b, type);
        payload.CopyTo(b.AsSpan(4));
        _send(Frames.SendAction, b);
    }

    internal override bool HasChatWindow => true;

    internal override void ShowChat(string text, int chatType)
    {
        var b = new byte[4 + Encoding.UTF8.GetByteCount(text)];
        BinaryPrimitives.WriteUInt32LittleEndian(b, (uint)chatType);
        Encoding.UTF8.GetBytes(text, b.AsSpan(4));
        _send(Frames.Print, b);
    }

    internal override void ShowSelection(uint objectId)
    {
        if (!_select || _selectionFromClient) return;
        var b = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(b, objectId);
        _send(Frames.Select, b);
    }

    public override void SetAutoRun(bool on)
    {
        if (_move) _send(Frames.AutoRun, new[] { on ? (byte)1 : (byte)0 });
    }

    public override bool SetDriveMotion(uint motion, bool on, bool run = true)
    {
        if (!_move || motion is not (MotionCommand.WalkForward or MotionCommand.RunForward or MotionCommand.WalkBackwards
                or MotionCommand.TurnRight or MotionCommand.TurnLeft or MotionCommand.SideStepRight
                or MotionCommand.SideStepLeft or MotionCommand.Ready))
            return false;
        var b = new byte[6];
        BinaryPrimitives.WriteUInt32LittleEndian(b, motion);
        b[4] = on ? (byte)1 : (byte)0;
        b[5] = run ? (byte)1 : (byte)0;
        _send(Frames.Key, b);
        return true;
    }

    public override void StopCompletely()
    {
        if (_move) _send(Frames.Stop, Array.Empty<byte>());
    }

    public override void FaceHeading(float headingDegrees)
    {
        if (!_move || !float.IsFinite(headingDegrees)) return;
        var b = new byte[4];
        BinaryPrimitives.WriteSingleLittleEndian(b, headingDegrees);
        _send(Frames.Face, b);
        // Plugins read the heading straight back (the engine writes it directly); the client's
        // next position report replaces this.
        if (World.PlayerObject is { Position: { } p } me)
            me.Position = ClientSession.WithHeading(p, headingDegrees * MathF.PI / 180f);
    }

    public override void Jump(float extent, float vx, float vy, float vz)
    {
        if (!_jump) return;
        var b = new byte[16];
        BinaryPrimitives.WriteSingleLittleEndian(b, extent);
        BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(4), vx);
        BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(8), vy);
        BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(12), vz);
        _send(Frames.Jump, b);
    }
}
