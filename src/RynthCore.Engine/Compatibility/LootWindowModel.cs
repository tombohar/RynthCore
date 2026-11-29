// ============================================================================
//  RynthCore.Engine - Compatibility/LootWindowModel.cs
//
//  The data and the takes behind the Rynth loot window (ImGui/Panels/
//  LootWindowFace.cs), the replacement for AC's loot window
//  (gmExternalContainerUI, shown when a corpse or chest is opened). Engine
//  only, like the Inventory panel's InventoryModel; the pure decisions are in
//  LootWindowLogic.cs (tools/LootWindowTests).
//
//  Off by default (LootWindowSettings.Enabled): then MainThreadTick returns
//  after a flag read and nothing changes.
//
//  What it follows: the client's open ground container
//  (ClientHelperHooks.GetGroundContainerId, kept by ViewObjectContentsHooks). The
//  window opens with it and closes with it (LootWindowState). This never opens,
//  closes or re-opens a container by itself: the window's close button sends
//  what AC's own close does (NoLongerViewingContents, ClientHelperHooks.
//  CloseContainer), and nothing else here touches the container. RynthAi's
//  looting keeps working from the same open container.
//
//  Takes: one at a time, as a looter's pickups go (AC keeps one pending item
//  request, ClientActionGates). A take is MoveItemExternal(item, main pack), the
//  same call RynthAi's looter makes; the client refuses a take from a corpse
//  straight into a side pack, so a drop on a side pack takes the item into the
//  main pack and then moves it there through the Inventory panel's model.
//  "Loot all" is LootAllPlan: the window's order, each item only if it fits.
//
//  "Hide AC's loot window" (LootWindowSettings.HideRetail): AC's window is never
//  hidden, closed or moved. Hiding it would call gmExternalContainerUI's
//  SetVisible override, which uses the container it holds, and a use of a
//  container you are viewing closes it on the server (LootWindowCloseProbe);
//  closing its panel from the game tick also re-enters AC's panel container
//  (AcPanels / PanelSwapPolicy). So this only READS where AC's window is
//  (AcPanels.ReadLootWindow) and the face places the Rynth window over it,
//  opaque, taking the mouse there. AC's window stays open and visible to AC.
//
//  Threads: MainThreadTick on AC's main thread (MainThreadSnapshots). The face
//  reads the published immutable objects and posts requests (any thread).
// ============================================================================

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using RynthCore.Engine.ImGuiBackend;

namespace RynthCore.Engine.Compatibility;

/// <summary>One item in the open container, as the loot window shows it. Immutable.</summary>
internal sealed class LootItem
{
    public required InventoryItem Item;
    /// <summary>It stacks, and a stack of the same kind you carry has room: taking it needs no free slot.</summary>
    public bool JoinsStack;
    /// <summary>A side pack or a foci: it takes one of the main pack's pack slots.</summary>
    public bool NeedsPackSlot => Item.IsPack || Item.RequiresPackSlot;
}

/// <summary>A pack the loot window offers as a drop target. Immutable.</summary>
internal sealed class LootPack
{
    public uint Id;
    public string Name = string.Empty;
    public string FillText = string.Empty;
    public bool IsMain, Full;
}

/// <summary>Everything the loot window draws about the container, captured at once. Immutable.</summary>
internal sealed class LootView
{
    public static readonly LootView Empty = new();

    public uint ContainerId;
    public string ContainerName = string.Empty;
    public LootItem[] Items = Array.Empty<LootItem>();
    public string CountText = string.Empty;
    public LootPack[] Packs = Array.Empty<LootPack>();
    /// <summary>The main pack's free item slots and pack slots (when <see cref="RoomKnown"/>).</summary>
    public int MainFree, PackSlotsFree;
    public bool RoomKnown;
}

/// <summary>The loot window's status line. Immutable.</summary>
internal sealed class LootStatus
{
    public string Text = string.Empty;
    public bool Ok = true;
    /// <summary>A take is waiting or "Loot all" is running (Stop shows).</summary>
    public bool Busy;
    public long AtMs;
}

/// <summary>Where AC's own loot window is (client pixels). Immutable.</summary>
internal sealed class LootCoverBox
{
    public static readonly LootCoverBox None = new();
    public AcPanels.LootWindowSeen Seen;
    public int X0, Y0, X1, Y1;
    /// <summary>AC's window shows at a box the Rynth window can cover.</summary>
    public bool Valid;
}

internal static class LootWindowModel
{
    public const string Title = "Loot Window";

    private const long CaptureMs = 250, CoverMs = 200, TakeTimeoutMs = 10_000, GateWaitMs = 10_000,
        AnsweredGraceMs = 1_500, MoveFollowUpMs = 6_000, BusyRetryMs = 700;
    private const int MaxIds = 512, MaxBusyRetries = 3;
    private const uint YoureTooBusy = 0x1D, InventoryServerSaveFailed = 0x00A0;

    // ── Published (any thread reads) ────────────────────────────────────
    private static LootView _view = LootView.Empty;
    private static LootStatus? _status;
    private static LootCoverBox _cover = LootCoverBox.None;
    private static InventoryTooltip? _tooltip;

    public static LootView View => Volatile.Read(ref _view);
    public static LootStatus? Status => Volatile.Read(ref _status);
    public static LootCoverBox Cover => Volatile.Read(ref _cover);
    public static InventoryTooltip? Tooltip => Volatile.Read(ref _tooltip);

    // ── Requests (any thread) ───────────────────────────────────────────
    private enum RequestKind : byte { Take, LootAll, Stop, Close }
    private readonly record struct Request(RequestKind Kind, uint ItemId, uint PackId, string PackName);
    private static readonly ConcurrentQueue<Request> Requests = new();
    private static uint _hoverId;
    private static long _hoverSince;

    /// <summary>Take one item: into the main pack (<paramref name="packId"/> 0 or the character), or into that side pack.</summary>
    public static void Take(uint itemId, uint packId = 0, string packName = "") =>
        Post(new Request(RequestKind.Take, itemId, packId, packName ?? string.Empty));

    /// <summary>"Loot all": every item that fits, in the window's order.</summary>
    public static void LootAll() => Post(new Request(RequestKind.LootAll, 0, 0, string.Empty));

    /// <summary>Stops "Loot all" (a take already sent finishes).</summary>
    public static void Stop() => Post(new Request(RequestKind.Stop, 0, 0, string.Empty));

    /// <summary>The close button: closes the container (as AC's own close does) and the window.</summary>
    public static void Close() => Post(new Request(RequestKind.Close, 0, 0, string.Empty));

    private static void Post(Request r)
    {
        if (Requests.Count < 32) Requests.Enqueue(r);
    }

    /// <summary>The item under the mouse (0 = none). Any thread.</summary>
    public static void Hover(uint itemId)
    {
        if (Volatile.Read(ref _hoverId) == itemId) return;
        Volatile.Write(ref _hoverSince, Environment.TickCount64);
        Volatile.Write(ref _hoverId, itemId);
    }

    // ── Main-thread state ───────────────────────────────────────────────
    private static readonly LootWindowState _state = new();
    private static readonly uint[] _ids = new uint[MaxIds];
    private static readonly List<uint> _present = new(64);
    private static readonly Dictionary<uint, InventoryItem> _items = new();
    private static readonly Dictionary<uint, ClientObjectHooks.ItemPwdFields> _fields = new();
    private static long _lastCapture, _lastCover, _lastIdentify;
    private static ulong _lastSignature;
    private static uint _nameFor;
    private static string _containerName = string.Empty;
    private static readonly Dictionary<uint, long> _identified = new();

    private sealed class Step
    {
        public uint Item;
        public string Name = string.Empty;
        /// <summary>A side pack the item goes on to after it lands in the main pack (0 = the main pack).</summary>
        public uint FinalPack;
        public string FinalName = string.Empty;
        public long QueuedAt, SentAt, NotBefore, MoveSince, AnsweredAt;
        public uint SlotType, SlotObject;
        public bool Sent, SlotTracked, Moving;
        public int ErrSeq, BusyRetries;
    }

    private static readonly Queue<Step> _queue = new();
    private static Step? _step;
    private static bool _runAll;
    private static int _runTotal, _runTaken, _runFailed, _runNoRoom;

    /// <summary>
    /// AC's main thread (MainThreadSnapshots). <paramref name="playerLive"/>: the character is in the world;
    /// <paramref name="canSend"/>: no world transition (takes and identifies wait it out).
    /// </summary>
    public static void MainThreadTick(bool playerLive, bool canSend)
    {
        bool enabled = LootWindowSettings.Enabled;
        bool panelOpen = ImGuiPanelHost.IsOpen(Title);
        if (!enabled && !panelOpen && _state.Shown == 0 && _step == null && Requests.IsEmpty
            && ReferenceEquals(Volatile.Read(ref _view), LootView.Empty))
            return;
        if (!MainThreadGuard.IsOnMainThread())
            return;

        long now = Environment.TickCount64;
        try
        {
            uint ground = playerLive ? ExternalGround() : 0;
            DrainRequests(ground, now, canSend);

            LootWindowAction action = _state.Update(enabled && playerLive && ImGuiPanelHost.HasFace(Title), ground, panelOpen);
            if (action == LootWindowAction.Open) ImGuiPanelHost.Open(Title);
            else if (action == LootWindowAction.Close) ImGuiPanelHost.Close(Title);

            uint shown = _state.Shown;
            if (_state.Changed)
            {
                _lastCapture = long.MinValue / 2;
                _items.Clear();
                if (_step != null || _queue.Count > 0) EndRun(shown == 0 ? "The container closed." : "Another container opened.", false, now);
            }
            if (shown == 0)
            {
                if (!ReferenceEquals(_view, LootView.Empty)) Volatile.Write(ref _view, LootView.Empty);
                if (!ReferenceEquals(_cover, LootCoverBox.None)) Volatile.Write(ref _cover, LootCoverBox.None);
                if (_tooltip != null) Volatile.Write(ref _tooltip, null);
                _lastSignature = 0;
                return;
            }

            if (now - _lastCapture >= CaptureMs)
            {
                _lastCapture = now;
                Capture(shown);
            }
            if (canSend) StepTick(shown, ground, now);
            if (LootWindowSettings.HideRetail)
            {
                if (now - _lastCover >= CoverMs)
                {
                    _lastCover = now;
                    ReadCover();
                }
            }
            else if (!ReferenceEquals(_cover, LootCoverBox.None)) Volatile.Write(ref _cover, LootCoverBox.None);
            HoverTick(now, canSend);
        }
        catch (Exception ex)
        {
            // Never into AC: a managed failure here only costs this tick.
            RynthLog.Compat($"LootWindow: tick failed - {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static uint _groundSeen, _groundExternal;

    /// <summary>
    /// The client's open ground container when it is a corpse or chest, else 0. The client also notes a
    /// side pack of yours as "viewed" when its contents come (ViewContents is sent for an opened pack too),
    /// and that is not a loot window's business. Worked out once per container. Main thread.
    /// </summary>
    private static uint ExternalGround()
    {
        uint g = ClientHelperHooks.GetGroundContainerId();
        if (g == _groundSeen) return _groundExternal;
        _groundSeen = g;
        uint player = ClientHelperHooks.GetPlayerId();
        bool own = g == 0 || g == player
                   || ClientObjectHooks.TryReadItemFields(g, out ClientObjectHooks.ItemPwdFields f) && (f.Container == player || f.Wielder == player
                       || f.Container != 0 && OwnedPack(f.Container, player));
        _groundExternal = own ? 0 : g;
        return _groundExternal;
    }

    // ── Requests ────────────────────────────────────────────────────────

    private static void DrainRequests(uint ground, long now, bool canSend)
    {
        while (Requests.TryDequeue(out Request r))
        {
            uint shown = _state.Shown;
            switch (r.Kind)
            {
                case RequestKind.Close:
                {
                    uint container = shown != 0 ? shown : ground;
                    if (_step != null || _queue.Count > 0) EndRun("Closed.", true, now);
                    // What AC's own close button sends (the server closes it and AC tears its window down).
                    bool sent = container != 0 && ground == container && ClientHelperHooks.CloseContainer(container);
                    _state.Dismiss(container);
                    ImGuiPanelHost.Close(Title);
                    RynthLog.Compat($"LootWindow: closed 0x{container:X8} from the loot window (close {(sent ? "sent" : "not sent")}).");
                    break;
                }
                case RequestKind.Stop:
                    if (_step != null || _queue.Count > 0)
                    {
                        _queue.Clear();
                        if (_step != null && !_step.Sent) _step = null;
                        SetStatus(_step != null ? "Stopping after this item..." : "Stopped.", true, _step != null, now);
                        _runAll = _step != null && _runAll;
                    }
                    break;
                case RequestKind.Take:
                    QueueTake(r.ItemId, r.PackId, r.PackName, now);
                    break;
                case RequestKind.LootAll:
                    QueueLootAll(now);
                    break;
            }
        }
    }

    private static LootItem? Find(uint id)
    {
        foreach (LootItem it in _view.Items)
            if (it.Item.Id == id) return it;
        return null;
    }

    private static bool Queued(uint id)
    {
        if (_step != null && _step.Item == id) return true;
        foreach (Step s in _queue)
            if (s.Item == id) return true;
        return false;
    }

    private static void QueueTake(uint itemId, uint packId, string packName, long now)
    {
        LootView view = _view;
        LootItem? it = Find(itemId);
        if (it == null || view.ContainerId == 0) { SetStatus("That item is no longer in the container.", false, Busy, now); return; }
        if (Queued(itemId)) return;
        if (view.RoomKnown && !LootRoom.Fits(it.NeedsPackSlot, it.JoinsStack, view.MainFree, view.PackSlotsFree))
        {
            SetStatus(it.NeedsPackSlot
                ? $"No free pack slot for {it.Item.Name}."
                : $"Your main pack is full: {it.Item.Name} needs a free slot there.", false, Busy, now);
            return;
        }
        uint player = ClientHelperHooks.GetPlayerId();
        uint final = packId != 0 && packId != player && !it.NeedsPackSlot ? packId : 0;
        _queue.Enqueue(new Step { Item = itemId, Name = it.Item.Name, FinalPack = final, FinalName = final != 0 ? packName : string.Empty, QueuedAt = now });
        if (_step == null && _queue.Count == 1 && !_runAll) _runTotal = _runTaken = _runFailed = _runNoRoom = 0;
        _runTotal++;
        SetStatus("Taking " + it.Item.Name + "...", true, true, now);
    }

    private static void QueueLootAll(long now)
    {
        LootView view = _view;
        if (view.ContainerId == 0 || view.Items.Length == 0) { SetStatus("Nothing to take.", true, Busy, now); return; }
        var candidates = new List<LootCandidate>(view.Items.Length);
        foreach (LootItem it in view.Items) candidates.Add(new LootCandidate(it.Item.Id, it.NeedsPackSlot, it.JoinsStack));
        var skip = new HashSet<uint>();
        if (_step != null) skip.Add(_step.Item);
        foreach (Step s in _queue) skip.Add(s.Item);
        LootPlan plan = view.RoomKnown
            ? LootAllPlan.Plan(candidates, view.MainFree, view.PackSlotsFree, skip)
            : LootAllPlan.Plan(candidates, int.MaxValue / 2, int.MaxValue / 2, skip);
        if (plan.Take.Length == 0)
        {
            SetStatus(plan.NoRoom > 0 ? $"No room for any of the {plan.NoRoom} item(s): your main pack is full." : "Nothing more to take.",
                plan.NoRoom == 0, Busy, now);
            return;
        }
        if (_step == null && _queue.Count == 0) _runTotal = _runTaken = _runFailed = _runNoRoom = 0;
        _runAll = true;
        _runNoRoom += plan.NoRoom;
        foreach (uint id in plan.Take)
        {
            LootItem? it = Find(id);
            _queue.Enqueue(new Step { Item = id, Name = it?.Item.Name ?? "item", QueuedAt = now });
            _runTotal++;
        }
        RynthLog.Compat($"LootWindow: Loot all on 0x{view.ContainerId:X8}: {plan.Take.Length} to take, {plan.NoRoom} with no room.");
        SetStatus(RunText(), true, true, now);
    }

    private static bool Busy => _step != null || _queue.Count > 0;

    private static string RunText() =>
        $"Loot all: {_runTaken + _runFailed} of {_runTotal}" + (_runFailed > 0 ? $" ({_runFailed} not taken)" : string.Empty) + "...";

    private static void SetStatus(string text, bool ok, bool busy, long now) =>
        Volatile.Write(ref _status, new LootStatus { Text = text, Ok = ok, Busy = busy, AtMs = now });

    // ── Takes (one at a time) ───────────────────────────────────────────

    private static void StepTick(uint container, uint ground, long now)
    {
        if (_step == null)
        {
            if (_queue.Count == 0) return;
            _step = _queue.Dequeue();
            _step.QueuedAt = now;
        }
        Step s = _step;
        if (now < s.NotBefore) return;
        uint player = ClientHelperHooks.GetPlayerId();
        if (player == 0) { EndRun("Not in the world.", false, now); return; }

        if (s.Moving)
        {
            // Into the main pack: on to the side pack it was dropped on (the client takes nothing from a
            // corpse straight into a side pack). The Inventory panel's model sends and watches that move.
            var move = new InventoryRequest
            {
                Kind = InventoryActionKind.Move, ItemId = s.Item, TargetId = s.FinalPack, ItemName = s.Name, TargetName = s.FinalName,
            };
            if (InventoryModel.Request(move, out string why))
                Finish($"Took {s.Name}; moving it to {s.FinalName} (the Inventory window shows how that went).", true, now);
            else if (now - s.MoveSince > MoveFollowUpMs)
                Finish($"Took {s.Name} into your main pack, but couldn't move it to {s.FinalName}: {why}", false, now);
            return;
        }

        if (!s.Sent)
        {
            if (!ClientObjectHooks.TryReadItemFields(s.Item, out ClientObjectHooks.ItemPwdFields f) || f.Container != container)
            {
                Finish($"{s.Name} is no longer in the container.", false, now);
                return;
            }
            long busy = GateBusyKey();
            if (busy != 0)
            {
                if (now - s.QueuedAt > GateWaitMs) Finish($"Not sent: the game stayed busy ({BusyText(busy)}). Try again.", false, now);
                return;   // held until AC's one pending item request is answered (the looter's, a drag)
            }
            SmartBoxHooks.TryGetLastWeenieError(out int errSeq, out _, out _, out _);
            if (!ClientHelperHooks.MoveItemExternal(s.Item, player, 0))
            {
                Finish($"Couldn't take {s.Name}: your main pack is full, or the game can't take it now.", false, now);
                return;
            }
            s.Sent = true;
            s.SentAt = now;
            s.ErrSeq = errSeq;
            // AC records the take in its one pending-request slot; the slot emptying is the server's answer.
            s.AnsweredAt = 0;
            s.SlotTracked = ClientActionGates.IsRequestGateAvailable
                            && ClientActionGates.TryReadPending(out s.SlotType, out s.SlotObject, out _) && s.SlotType != 0;
            _lastCapture = long.MinValue / 2;
            InventoryModel.MarkDirty();
            if (!_runAll) SetStatus("Taking " + s.Name + "...", true, true, now);
            return;
        }

        bool exists = ClientObjectHooks.TryReadItemFields(s.Item, out ClientObjectHooks.ItemPwdFields g);
        bool carried = exists && g.Wielder == 0 && (g.Container == player || OwnedPack(g.Container, player));
        bool inContainer = exists && g.Container == container;
        SmartBoxHooks.TryGetLastWeenieError(out int seq, out uint err, out uint evt, out uint obj);
        bool refused = seq != s.ErrSeq && evt == InventoryServerSaveFailed && obj == s.Item;
        LootTakeOutcome outcome = LootTakeJudge.Judge(exists, carried, inContainer, refused, ground == container, now - s.SentAt, TakeTimeoutMs);
        if (s.SlotTracked && s.AnsweredAt == 0)
        {
            ClientActionGates.TryReadPending(out uint slotType, out uint slotObj, out _);
            if (slotType != s.SlotType || slotObj != s.SlotObject) s.AnsweredAt = now;
        }
        if (outcome == LootTakeOutcome.Waiting && s.AnsweredAt != 0 && inContainer && now - s.AnsweredAt >= AnsweredGraceMs)
        {
            // The server answered and the item stayed: a refusal with no InventoryServerSaveFailed for it.
            Finish($"The server didn't hand over {s.Name}; it is still in the container.", false, now);
            return;
        }
        switch (outcome)
        {
            case LootTakeOutcome.Waiting:
                return;
            case LootTakeOutcome.Taken:
                MarkDirtyAll();
                if (s.FinalPack != 0 && g.Container == player)
                {
                    s.Moving = true;
                    s.MoveSince = now;
                    if (!_runAll) SetStatus($"Took {s.Name}; moving it to {s.FinalName}...", true, true, now);
                    return;
                }
                Finish("Took " + s.Name + ".", true, now);
                return;
            case LootTakeOutcome.Merged:
                MarkDirtyAll();
                Finish($"{s.Name} left the container (onto a stack you carry, or someone else took it).", true, now);
                return;
            case LootTakeOutcome.Refused:
                // ACE answers "too busy" while a cast or use is unanswered: a moment later it takes it.
                if (err == YoureTooBusy && s.BusyRetries < MaxBusyRetries)
                {
                    s.BusyRetries++;
                    s.Sent = false;
                    s.NotBefore = now + BusyRetryMs;
                    s.QueuedAt = now;
                    return;
                }
                Finish($"The server refused {s.Name} (error 0x{err:X}).", false, now);
                return;
            case LootTakeOutcome.ContainerClosed:
                EndRun("The container closed.", false, now);
                return;
            case LootTakeOutcome.TimedOut:
                Finish($"No answer for {s.Name}; it is still in the container.", false, now);
                return;
        }
    }

    private static void MarkDirtyAll()
    {
        _lastCapture = long.MinValue / 2;
        InventoryModel.MarkDirty();
    }

    /// <summary>One take ended: the next one goes on the next tick.</summary>
    private static void Finish(string text, bool ok, long now)
    {
        _step = null;
        if (ok) _runTaken++; else _runFailed++;
        if (_runAll)
        {
            if (_queue.Count > 0) { SetStatus(RunText(), true, true, now); return; }
            string summary = $"Loot all done: took {_runTaken} of {_runTotal}"
                             + (_runFailed > 0 ? $", {_runFailed} not taken (last: {text})" : string.Empty)
                             + (_runNoRoom > 0 ? $"; {_runNoRoom} left for want of room" : string.Empty) + ".";
            _runAll = false;
            SetStatus(summary, _runFailed == 0 && _runNoRoom == 0, false, now);
            RynthLog.Compat("LootWindow: " + summary);
            return;
        }
        SetStatus(text, ok, _queue.Count > 0, now);
    }

    /// <summary>Everything queued is dropped (the container closed, another opened, the window closed).</summary>
    private static void EndRun(string why, bool ok, long now)
    {
        bool had = _step != null || _queue.Count > 0;
        _queue.Clear();
        _step = null;
        _runAll = false;
        if (had) SetStatus(why, ok, false, now);
    }

    /// <summary>AC's item gate: 0 when open, else what it is busy with (as InventoryModel reads it).</summary>
    private static long GateBusyKey()
    {
        if (!ClientActionGates.IsRequestGateAvailable) return 0;
        if (ClientActionGates.TryReadPending(out uint type, out uint obj, out _) && type != 0)
            return ((long)type << 32) | obj;
        if (ClientActionGates.TryReadAttacking(out bool attacking) && attacking) return -1;
        return 0;
    }

    private static string BusyText(long key)
    {
        if (key == -1) return "an attack";
        uint type = (uint)(key >> 32), obj = (uint)key;
        string what = ClientActionGates.RequestTypeName(type);
        if (obj != 0 && (ClientObjectHooks.TryGetSnapshotName(obj, out string name) && name.Length > 0
                         || ClientObjectHooks.TryGetObjectName(obj, out name) && name.Length > 0))
            return what + " of " + name;
        return what;
    }

    /// <summary>A side pack the player carries. Main thread.</summary>
    private static bool OwnedPack(uint containerId, uint player)
    {
        if (containerId == 0 || containerId == player) return false;
        return ClientObjectHooks.TryReadItemFields(containerId, out ClientObjectHooks.ItemPwdFields p)
               && p.Container == player && p.Wielder == 0 && p.ItemsCapacity > 0;
    }

    // ── Capture ─────────────────────────────────────────────────────────

    private static void Capture(uint container)
    {
        if (_nameFor != container)
        {
            _nameFor = container;
            if (!ClientObjectHooks.TryGetSnapshotName(container, out string n) || n.Length == 0)
                if (!ClientObjectHooks.TryGetObjectName(container, out n) || n.Length == 0) n = "Container";
            _containerName = n;
        }
        else if (_containerName == "Container"
                 && (ClientObjectHooks.TryGetSnapshotName(container, out string later) && later.Length > 0
                     || ClientObjectHooks.TryGetObjectName(container, out later) && later.Length > 0))
            _containerName = later;

        // The PWD snapshot's children of the container, each read live (it may have left since).
        int n2 = ClientObjectHooks.CollectOwnedIdsFromSnapshot(container, _ids);
        _present.Clear();
        ulong sig = 1469598103934665603UL ^ container;
        Dictionary<uint, ClientObjectHooks.ItemPwdFields> fields = _fields;
        fields.Clear();
        for (int i = 0; i < n2; i++)
        {
            uint id = _ids[i];
            if (id == 0 || fields.ContainsKey(id)) continue;
            if (!ClientObjectHooks.TryReadItemFields(id, out ClientObjectHooks.ItemPwdFields f) || f.Container != container || f.Wielder != 0) continue;
            fields[id] = f;
            _present.Add(id);
        }
        Net.InventoryOrder.TryGetOrder(container, false, out uint[] itemOrder);
        Net.InventoryOrder.TryGetOrder(container, true, out uint[] slotOrder);
        uint[] ordered = LootList.Order(_present, itemOrder, slotOrder);

        // The character's packs, from the Inventory panel's capture (the face subscribes it while it shows).
        InventoryView inv = InventoryModel.Current;
        uint player = ClientHelperHooks.GetPlayerId();
        bool roomKnown = inv.PlayerId != 0 && inv.PlayerId == player && inv.Packs.Length > 0;
        var stackRoom = new HashSet<uint>();
        if (roomKnown)
        {
            foreach (InventoryPack p in inv.Packs)
                foreach (InventoryItem c in p.Items)
                    if (c.MaxStack > 1 && c.Stack < c.MaxStack && c.Wcid != 0) stackRoom.Add(c.Wcid);
        }

        var items = new LootItem[ordered.Length];
        for (int i = 0; i < ordered.Length; i++)
        {
            uint id = ordered[i];
            ClientObjectHooks.ItemPwdFields f = fields[id];
            if (!_items.TryGetValue(id, out InventoryItem? item) || !item.SameFields(f))
            {
                item = InventoryModel.MakeItem(id, f, item);
                _items[id] = item;
            }
            items[i] = new LootItem { Item = item, JoinsStack = item.MaxStack > 1 && stackRoom.Contains(item.Wcid) };
            sig = Mix(sig, id, f.StackSize, f.Icon, (uint)item.Name.Length, (uint)i, items[i].JoinsStack ? 1u : 0u);
        }
        if (_items.Count > fields.Count + 64) _items.Clear();

        int mainFree = 0, packFree = 0;
        LootPack[] packs = Array.Empty<LootPack>();
        if (roomKnown)
        {
            InventoryPack main = inv.Packs[0];
            mainFree = Math.Max(0, main.Capacity - main.Used);
            packFree = Math.Max(0, inv.ContainerSlots - (inv.Packs.Length - 1) - inv.SlotItems.Length);
            packs = new LootPack[inv.Packs.Length];
            for (int p = 0; p < inv.Packs.Length; p++)
            {
                InventoryPack ip = inv.Packs[p];
                packs[p] = new LootPack { Id = ip.Id, Name = ip.Name, FillText = ip.FillText, IsMain = ip.IsMain, Full = ip.Used >= ip.Capacity };
                sig = Mix(sig, ip.Id, (uint)ip.Used, (uint)ip.Capacity, 0, 0, 0);
            }
        }
        sig = Mix(sig, (uint)mainFree, (uint)packFree, roomKnown ? 1u : 0u, (uint)_containerName.Length, (uint)items.Length, 0);

        if (sig == _lastSignature && _view.ContainerId == container) return;
        _lastSignature = sig;
        Volatile.Write(ref _view, new LootView
        {
            ContainerId = container, ContainerName = _containerName, Items = items,
            CountText = items.Length == 1 ? "1 item" : items.Length.ToString(CultureInfo.InvariantCulture) + " items",
            Packs = packs, MainFree = mainFree, PackSlotsFree = packFree, RoomKnown = roomKnown,
        });
    }

    private static ulong Mix(ulong h, uint a, uint b, uint c, uint d, uint e, uint f)
    {
        const ulong P = 1099511628211UL;
        h = (h ^ a) * P; h = (h ^ b) * P; h = (h ^ c) * P; h = (h ^ d) * P; h = (h ^ e) * P; h = (h ^ f) * P;
        return h;
    }

    // ── AC's loot window (read only) ────────────────────────────────────

    private static AcPanels.LootWindowSeen _lastSeen = AcPanels.LootWindowSeen.NotFound;

    private static void ReadCover()
    {
        AcPanels.LootWindowSeen seen = AcPanels.ReadLootWindow(out int x0, out int y0, out int x1, out int y1);
        bool valid = seen == AcPanels.LootWindowSeen.Shown && LootCover.Plausible(x0, y0, x1, y1);
        if (seen != _lastSeen)
        {
            _lastSeen = seen;
            RynthLog.Compat($"LootWindow: AC's loot window {seen}{(valid ? $" at {x0},{y0}-{x1},{y1}" : string.Empty)}.");
        }
        LootCoverBox cur = _cover;
        if (cur.Seen == seen && cur.Valid == valid && cur.X0 == x0 && cur.Y0 == y0 && cur.X1 == x1 && cur.Y1 == y1) return;
        Volatile.Write(ref _cover, new LootCoverBox { Seen = seen, Valid = valid, X0 = x0, Y0 = y0, X1 = x1, Y1 = y1 });
    }

    // ── Tooltip and identify ────────────────────────────────────────────

    private static void HoverTick(long now, bool canSend)
    {
        uint id = Volatile.Read(ref _hoverId);
        InventoryTooltip? tip = _tooltip;
        if (id == 0 || Find(id) is not LootItem it)
        {
            if (tip != null) Volatile.Write(ref _tooltip, null);
            return;
        }
        bool appraised = AppraisalHooks.HasAppraisalData(id);
        bool sentRecently = _identified.TryGetValue(id, out long sentAt) && now - sentAt < 60_000;
        if (canSend && !appraised && !sentRecently && now - Volatile.Read(ref _hoverSince) >= 300 && now - _lastIdentify >= 1_000)
        {
            if (_identified.Count > 512) _identified.Clear();
            _identified[id] = now;
            _lastIdentify = now;
            sentRecently = true;
            using (Net.EngineSendMarker.Enter(Net.IdRequester.Ui))
                ClientActionHooks.RequestId(id);
            tip = null;
        }
        if (tip != null && tip.Id == id && now - _lastTooltipAt < 1_000) return;
        _lastTooltipAt = now;
        Volatile.Write(ref _tooltip, InventoryModel.BuildItemTooltip(id, it.Item.SpellId, appraised, !appraised && sentRecently));
    }

    private static long _lastTooltipAt;

    // ── /rc ui lootwindow and /rc ui retailloot ─────────────────────────

    /// <summary>One line for /rc ui lootwindow.</summary>
    public static string Describe()
    {
        bool on = LootWindowSettings.Enabled;
        LootView v = View;
        string state = !ImGuiPanelHost.HasFace(Title)
            ? "the ImGui panels are off, so it can't show"
            : v.ContainerId != 0 ? $"showing {v.ContainerName} ({v.CountText})"
            : on ? "it opens when you open a corpse or chest" : "AC's own loot window is used";
        return $"Rynth loot window is {(on ? "ON" : "OFF")} - {state}. Settings > Interface > Hide The Game's Own, or the Inventory window's menu.";
    }

    /// <summary>One line for /rc ui retailloot.</summary>
    public static string DescribeHide()
    {
        bool hide = LootWindowSettings.HideRetail;
        string state;
        if (!LootWindowSettings.Enabled)
            state = "it acts only while the Rynth loot window is on (/rc ui lootwindow on)";
        else if (!AcPanels.CanReadBoxes)
            state = "AC's loot window can't be located on this client, so it stays in view";
        else
        {
            LootCoverBox c = Cover;
            state = c.Valid ? $"the Rynth loot window covers AC's at {c.X0},{c.Y0}"
                : c.Seen == AcPanels.LootWindowSeen.Hidden ? "AC's loot window isn't showing now"
                : View.ContainerId != 0 && hide ? "AC's loot window wasn't found yet"
                : "it covers AC's loot window while one is open";
        }
        return $"Hide AC's loot window is {(hide ? "ON" : "OFF")} - {state}. AC's window stays open underneath (never closed or hidden), so the container stays open.";
    }
}
