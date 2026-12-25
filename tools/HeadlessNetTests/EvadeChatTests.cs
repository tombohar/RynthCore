// ============================================================================
//  HeadlessNetTests - EvadeChatTests.cs
//  The evasion notices (0x01B3, 0x01B4) reach the plugins as the chat lines the
//  retail client writes for them (HostBridge): RynthAi takes "X evaded your
//  attack." as a swing that reached the monster, so three evades in a row don't
//  skip it as three swings that did nothing.
// ============================================================================

using System.Buffers.Binary;
using System.Text;
using RynthCore.Headless.Host;
using RynthCore.Headless.Session;

namespace HeadlessNetTests;

internal static class EvadeChatTests
{
    private sealed class Session() : GameSession(() => 1000)
    {
        public override double ServerTimeNow => 0;
        public override void SetAutoRun(bool on) { }
        public override bool SetDriveMotion(uint motion, bool on, bool run = true) => false;
        public override void StopCompletely() { }
        public override void FaceHeading(float headingDegrees) { }
        public override void Jump(float extent, float vx, float vy, float vz) { }
        protected override void SendAction(uint type, ReadOnlySpan<byte> payload) { }
    }

    internal static void Run(Action<bool, string> check)
    {
        var session = new Session();
        var ctx = new HostContext(session, "testaccount", null, null);
        _ = new HostBridge(ctx, new PluginHost(ctx));

        Notice(session, 0x01B3, "Drudge Slinker");   // EvasionAttacker: it evaded our attack
        Notice(session, 0x01B4, "Drudge Slinker");   // EvasionDefender: we evaded its attack
        Notice(session, 0x01B3, "");                 // no name: no line
        var lines = ctx.Events.Drain().OfType<PluginEvent.ChatWindowText>().ToList();
        check(lines.Count == 2, $"one line per named evade ({lines.Count})");
        check(lines.Count > 0 && lines[0].Text == "Drudge Slinker evaded your attack." && lines[0].ChatType == 0x16,
            "its evade: \"Drudge Slinker evaded your attack.\", CombatSelf");
        check(lines.Count > 1 && lines[1].Text == "You evaded Drudge Slinker!" && lines[1].ChatType == 0x15,
            "ours: \"You evaded Drudge Slinker!\", CombatEnemy");
    }

    /// <summary>A game event carrying one String16L name, as ACE sends the evasion notices.</summary>
    private static void Notice(Session s, uint eventType, string name)
    {
        byte[] n = Encoding.Latin1.GetBytes(name);
        int pad = (4 - ((2 + n.Length) & 3)) & 3;
        var b = new byte[16 + 2 + n.Length + pad];
        BinaryPrimitives.WriteUInt32LittleEndian(b, 0xF7B0);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(4), 0x50000001);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(8), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(12), eventType);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(16), (ushort)n.Length);
        n.CopyTo(b, 18);
        if (RynthCore.PluginSdk.Net.ServerMessage.TryFromWire(b, out var msg)) s.World.Apply(msg);
    }
}
