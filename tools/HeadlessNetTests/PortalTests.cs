// ============================================================================
//  PortalTests - who a teleport drops and who comes back (World/WorldState.cs: _aside).
//  The server sends no CreateObject for what it counts as known to the client (25 s after it left
//  sight), only its moves: whoever took the same portal has to come back with its name, and what
//  was left behind must not.
// ============================================================================

using RynthCore.Headless.World;
using RynthCore.PluginSdk.Net;

namespace HeadlessNetTests;

internal static class PortalTests
{
    private const uint Me = 0x50000001, Leader = 0x50000002, Fellow = 0x50000003, Monster = 0x80000004, Dead = 0x80000005;
    private const uint Town = 0xA9B40021, NextTown = 0xAAB40011, Cave = 0x01B60105, NextCave = 0x01B70105;
    private static readonly uint[] Others = { Leader, Fellow, Monster, Dead };

    /// <summary>The character in town among four others, all created by the server.</summary>
    private sealed class World
    {
        public long Now = 1_000_000;
        public readonly WorldState W;
        public readonly List<uint> Created = new();
        private ushort _tele = 1;

        public World()
        {
            W = new WorldState(() => Now);
            W.Player.Id = Me;
            Create(Me, "Follower");
            foreach (uint id in Others) Create(id, $"Name {id & 0xF}");
            W.ObjectCreated += o => Created.Add(o.Id);
            Now += 60_000;
        }

        public string? Name(uint id) => W.Get(id)?.Name;
        public void Teleport() => Send(0xF751, w => w.Write(0));
        public void Arrive(uint cell) => Move(Me, cell, ++_tele);
        public void Delete(uint id) => Send(0xF747, w => { w.Write(id); w.Write(0); });

        /// <summary>UpdatePosition: id, flags (no rotation), cell, x, y, z, then the four sequences.</summary>
        public void Move(uint id, uint cell, ushort tele = 1) => Send(0xF748, w =>
        {
            w.Write(id); w.Write(0x78u); w.Write(cell); w.Write(10f); w.Write(20f); w.Write(0f);
            w.Write((ushort)0); w.Write((ushort)1); w.Write(tele); w.Write((ushort)0);
        });

        /// <summary>UpdateMotion: id, three sequences, autonomous, pad, type 0, flags, stance, no interpreted state.</summary>
        public void Motion(uint id) => Send(0xF74C, w =>
        {
            w.Write(id); w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)1);
            w.Write((byte)0); w.Write((byte)0); w.Write((byte)0); w.Write((byte)0); w.Write((ushort)0x3D); w.Write(0u); w.Write((ushort)0);
        });

        /// <summary>CreateObject with a position in town and a name, nothing else.</summary>
        public void Create(uint id, string name) => Send(0xF745, w =>
        {
            w.Write(id);
            w.Write(0x00000011u);                                                  // model data: no palettes, textures, parts
            w.Write(0x8000u); w.Write(0u);                                         // physics: a position
            w.Write(Town); w.Write(10f); w.Write(20f); w.Write(0f); w.Write(1f); w.Write(0f); w.Write(0f); w.Write(0f);
            w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)0); w.Write((ushort)0); w.Write((ushort)1);
            for (int i = 0; i < 5; i++) w.Write((ushort)0);                        // nine sequences + pad
            w.Write(0u); w.Write((ushort)name.Length);
            foreach (char c in name) w.Write((byte)c);
            while (w.BaseStream.Position % 4 != 0) w.Write((byte)0);
            w.Write((ushort)1); w.Write((ushort)1); w.Write(0x10u); w.Write(0x10u); // wcid, icon, creature, attackable
        });

        private void Send(uint opcode, Action<BinaryWriter> body)
        {
            var m = new MemoryStream();
            body(new BinaryWriter(m));
            W.Apply(new ServerMessage(opcode, m.ToArray()));
        }
    }

    internal static void Run(Action<bool, string> check)
    {
        var t = new World();
        check(Others.All(id => t.Name(id) == $"Name {id & 0xF}") && t.W.PlayerObject?.Position?.Cell == Town, "the town: everyone by name, with a position");

        // The leader goes first, we follow 3 s later, a fellow right behind us.
        t.Move(Leader, Cave, 2);
        t.Now += 3_000;
        t.Teleport();
        check(Others.All(id => t.W.Get(id) == null), "a teleport drops what was around");
        t.Move(Fellow, Cave, 2);
        check(t.W.Get(Fellow) == null, "nothing is back before our own new position is in");
        t.Arrive(Cave);
        check(t.Name(Leader) == "Name 2" && t.W.Get(Leader)!.Position?.Cell == Cave, "the leader is back: name and position, with no CreateObject");
        check(t.Name(Fellow) == "Name 3", "and the fellow");
        check(t.Created.SequenceEqual(new[] { Leader, Fellow }) || t.Created.SequenceEqual(new[] { Fellow, Leader }), "plugins hear of both, once");

        // What was left behind: the server still reports its moves for 25 s.
        t.Motion(Monster);
        t.Move(Monster, Town);
        t.Motion(Monster);
        check(t.W.Get(Monster) == null, "a monster moving in town stays gone (no ghost)");
        t.Move(Monster, NextCave, 2);
        check(t.W.Get(Monster) == null, "nor one in the dungeon next to this one on the map");
        t.Delete(Dead);
        t.Move(Dead, Cave, 2);
        check(t.W.Get(Dead) == null, "what the server deleted is not brought back");

        // Standing still on arrival, or coming later: the first move here brings it back.
        t.Now += 60_000;
        t.Move(Monster, Cave, 3);
        check(t.Name(Monster) == "Name 4", "a minute later it moves here: back");

        // A CreateObject always wins, and a second portal starts over.
        t.Teleport();
        t.Arrive(NextTown);
        check(Others.All(id => t.W.Get(id) == null), "the next portal, alone: dropped again, and nobody is back");
        t.Create(Leader, "Renamed");
        check(t.Name(Leader) == "Renamed" && t.Created[^1] == Leader, "a CreateObject is a new object");
        t.Motion(Monster);
        check(t.W.Get(Monster) == null, "a motion alone doesn't bring back what was last seen in the cave");
        t.Now += 400_000;
        t.Move(Fellow, NextTown, 4);
        check(t.Name(Fellow) == "Name 3", "however long ago: the server only reports what it counts as known");

        // Outdoors the next landblock is in sight: a short teleport leaves the surroundings known to the server.
        var o = new World();
        o.Teleport();
        o.Arrive(NextTown);
        check(Others.All(id => o.Name(id) == $"Name {id & 0xF}"), "a death with the lifestone nearby: all that stood around is back at once, standing still");
        check(o.Created.Count == 4, "plugins hear of each once");
        o.Teleport();
        o.Delete(Dead);
        o.Arrive(Town);
        check(o.W.Get(Dead) == null && o.Name(Leader) == "Name 2", "and again at the next one, but for what the server deleted on the way");

        // Far away and back later: the server has dropped them and creates anew what is still there.
        o.Teleport();
        o.Arrive(Cave);
        check(Others.All(id => o.W.Get(id) == null), "a far portal drops them");
        o.Now += 60_000;
        o.Teleport();
        o.Arrive(Town);
        check(Others.All(id => o.W.Get(id) == null), "back a minute later: nobody until the server says so (no ghosts)");
    }
}
