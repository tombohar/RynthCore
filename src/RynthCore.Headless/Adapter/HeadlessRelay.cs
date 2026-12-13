// ============================================================================
//  RynthCore.Headless - Adapter/HeadlessRelay.cs
//  Our own headless client as a client of Rynth, through the adapter protocol.
//  It is the worked example of IRynthClient, and it gives a whole loop against a
//  real server without touching anyone else's client:
//
//    ACE <-> ClientSession (this process) <-> socket <-> rynth-host (RynthAi)
//
//  Create it before the session starts, so no server message is missed, and call
//  Tick() after each session.Tick().
// ============================================================================

using RynthLink;
using RynthCore.Headless.Session;

namespace RynthCore.Headless.Adapter;

public sealed class HeadlessRelay : IRynthClient, IDisposable
{
    private const long PoseEveryMs = 100, TimeEveryMs = 1000;

    private readonly ClientSession _session;
    private readonly Action<string> _log;
    private long _nextPose, _nextTime;

    public LinkClient Rynth { get; }

    /// <summary>With the "ui" capability: what Rynth draws (this client draws nothing itself; a test reads these).</summary>
    public event Action<UiFrameData>? UiFrameReceived;
    public event Action<ulong, int, int, byte[]>? UiTextureReceived;

    public HeadlessRelay(ClientSession session, string account, string datFolder, string? discoveryPath, Action<string> log,
        IEnumerable<string>? capabilities = null, IEnumerable<string>? plugins = null)
    {
        _session = session;
        _log = log;
        Rynth = LinkClient.Connect(this, "rynth-headless", account, datFolder, capabilities ?? new[] { "move", "jump" }, discoveryPath, plugins);
        _session.RawMessage += Forward;
    }

    private void Forward(uint opcode, ReadOnlyMemory<byte> message) => Rynth.ServerMessage(message.Span);

    public void Tick()
    {
        long now = _session.NowMs;
        if (_session.State == SessionState.InWorld && now >= _nextPose && _session.World.PlayerObject?.Position is { } p)
        {
            Rynth.Pose(p.Cell, p.X, p.Y, p.Z, p.Qw, p.Qx, p.Qy, p.Qz, onGround: true);
            _nextPose = now + PoseEveryMs;
        }
        if (now >= _nextTime && _session.ServerTimeNow > 0)
        {
            Rynth.ServerTime(_session.ServerTimeNow);
            _nextTime = now + TimeEveryMs;
        }
        Rynth.Poll();
    }

    void IRynthClient.SendAction(uint actionType, ReadOnlySpan<byte> payload)
    {
        if (_session.State == SessionState.InWorld) _session.SendGameAction(actionType, payload);
    }

    void IRynthClient.Print(uint chatType, string text) => _log($"[rynth] {text}");
    void IRynthClient.Key(uint motion, bool down, bool run) => _session.SetDriveMotion(motion, down, run);
    void IRynthClient.AutoRun(bool on) => _session.SetAutoRun(on);
    void IRynthClient.Stop() => _session.StopCompletely();
    void IRynthClient.Face(float headingDegrees) => _session.FaceHeading(headingDegrees);
    void IRynthClient.Jump(float extent, float vx, float vy, float vz) => _session.Jump(extent, vx, vy, vz);
    void IRynthClient.Select(uint objectId) { }   // no screen to select on
    void IRynthClient.UiFrame(UiFrameData frame) => UiFrameReceived?.Invoke(frame);
    void IRynthClient.UiTexture(ulong id, int width, int height, ReadOnlySpan<byte> rgba) => UiTextureReceived?.Invoke(id, width, height, rgba.ToArray());

    public void Dispose()
    {
        _session.RawMessage -= Forward;
        Rynth.Dispose();
    }
}
