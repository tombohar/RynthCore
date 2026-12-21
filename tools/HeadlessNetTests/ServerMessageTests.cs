// ============================================================================
//  ServerMessageTests - v78 SetServerMessageInterest on RynthHost (Host/PluginHost.cs): a plugin gets
//  the whole server messages it asked for, and only those. The plugin is this assembly, loaded a
//  second time in its own context; it tells the test what it got through AppContext.
// ============================================================================

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using RynthCore.Headless.Host;
using RynthCore.Headless.Session;
using RynthCore.PluginSdk;

namespace HeadlessNetTests;

internal static class ServerMessageTests
{
    internal const string Got = "HeadlessNetTests.Got", Answer = "HeadlessNetTests.Answer";
    private const uint GameEvent = 0xF7B0, FellowshipFullUpdate = 0x02BE, PopupString = 0x0004, ServerName = 0xF7E1;

    private sealed class Session() : GameSession(() => 1000)
    {
        public override double ServerTimeNow => 0;
        public override void SetAutoRun(bool on) { }
        public override bool SetDriveMotion(uint motion, bool on, bool run = true) => false;
        public override void StopCompletely() { }
        public override void FaceHeading(float headingDegrees) { }
        public override void Jump(float extent, float vx, float vy, float vz) { }
        protected override void SendAction(uint type, ReadOnlySpan<byte> payload) { }
        public void Receive(uint opcode, params uint[] body)
            => RaiseRawMessage(opcode, new[] { opcode }.Concat(body).SelectMany(BitConverter.GetBytes).ToArray());
    }

    internal static void Run(Action<bool, string> check)
    {
        var got = new List<string>();
        AppContext.SetData(Got, (Action<string>)got.Add);
        var session = new Session();
        var log = new List<string>();
        var host = new PluginHost(new HostContext(session, "testaccount", null, null));
        bool loaded = host.Load(typeof(ServerMessageTests).Assembly.Location);
        check(loaded, "the test plugin loads");
        check(AppContext.GetData(Answer) is 1, $"SetServerMessageInterest answers 1, streaming ({AppContext.GetData(Answer)})");

        host.LoginComplete();   // events go out once the character is in the world
        session.Receive(GameEvent, 0x50000001, 7, FellowshipFullUpdate, 42);
        session.Receive(GameEvent, 0x50000001, 8, PopupString, 43);   // not asked for
        session.Receive(ServerName, 44);                              // nor this
        check(got.Count == 0, "nothing in the middle of the network's work: on the host's tick");
        host.Tick();
        check(got.SequenceEqual(new[] { "F7B0:50000001,7,2BE,2A" }), $"the fellowship event, whole, and nothing else ({string.Join(" ", got)})");
        host.Dispose();
        session.Receive(GameEvent, 0x50000001, 9, FellowshipFullUpdate, 45);
        check(got.Count == 1, "none once the host is gone");
    }
}

/// <summary>The plugin under test: asks for one game event type when it starts, and says what it gets.</summary>
public static unsafe class ServerMessagePlugin
{
    [UnmanagedCallersOnly(EntryPoint = "RynthPluginInit", CallConvs = new[] { typeof(CallConvCdecl) })]
    public static int Init(RynthCoreApiNative* api)
    {
        var host = new RynthCoreHost(*api);
        AppContext.SetData(ServerMessageTests.Answer, host.SetServerMessageInterest(ReadOnlySpan<uint>.Empty, new uint[] { 0x02BE }));
        return 0;
    }

    [UnmanagedCallersOnly(EntryPoint = "RynthPluginShutdown", CallConvs = new[] { typeof(CallConvCdecl) })]
    public static void Shutdown() { }

    [UnmanagedCallersOnly(EntryPoint = "RynthPluginOnServerMessage", CallConvs = new[] { typeof(CallConvCdecl) })]
    public static void OnServerMessage(uint opcode, byte* data, int length)
        => ((Action<string>)AppContext.GetData(ServerMessageTests.Got)!)($"{opcode:X}:{string.Join(",", MemoryMarshal.Cast<byte, uint>(new ReadOnlySpan<byte>(data, length)).ToArray().Select(v => v.ToString("X")))}");
}
