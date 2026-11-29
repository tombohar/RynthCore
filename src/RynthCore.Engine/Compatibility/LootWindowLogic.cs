// ============================================================================
//  RynthCore.Engine - Compatibility/LootWindowLogic.cs
//
//  The pure decisions behind the Rynth loot window (LootWindowModel, the
//  LootWindowFace panel): no AC memory, no ImGui, no engine state.
//  tools/LootWindowTests runs them offline.
//
//    LootWindowState   when the window opens and closes: it follows the
//                      client's open ground container (a corpse or chest).
//    LootList          the container's items in the server's order.
//    LootRoom          whether an item fits (the main pack's item slots, its
//                      pack slots, a stack it joins).
//    LootAllPlan       what "Loot all" takes and in what order.
//    LootTakeJudge     how one take ended (taken, refused, gone, timed out).
//    LootCover         where the window goes to cover AC's own loot window
//                      ("Hide AC's loot window").
// ============================================================================

using System;
using System.Collections.Generic;

namespace RynthCore.Engine.Compatibility;

/// <summary>What the loot window's state asks the panel host to do this tick.</summary>
internal enum LootWindowAction : byte { None, Open, Close }

/// <summary>
/// The open/close state of the loot window. It shows while the client has a ground container open
/// (ClientHelperHooks.GetGroundContainerId) and the option is on. The player closing it (its close
/// button, which also closes the container, or any other way) keeps it closed for that container
/// until the container closes or another one opens. One instance, AC's main thread.
/// </summary>
internal sealed class LootWindowState
{
    /// <summary>The container the window shows (0 = none).</summary>
    public uint Shown { get; private set; }

    /// <summary>The container the player closed the window for (0 = none).</summary>
    public uint Dismissed { get; private set; }

    /// <summary>The shown container changed on the last <see cref="Update"/> (a new list is due).</summary>
    public bool Changed { get; private set; }

    // The window was seen open for Shown: closed after that is the player's doing.
    private bool _seenOpen;
    // An open was asked for Shown and the host hasn't shown it yet.
    private bool _askedOpen;

    /// <param name="enabled">The loot window option is on, and the character is in the world.</param>
    /// <param name="ground">The client's open ground container, 0 for none.</param>
    /// <param name="panelOpen">The loot window panel is open now.</param>
    public LootWindowAction Update(bool enabled, uint ground, bool panelOpen)
    {
        Changed = false;
        if (ground == 0) Dismissed = 0;
        else if (Dismissed != 0 && ground != Dismissed) Dismissed = 0;   // another container: the close was for the last one

        if (!enabled || ground == 0 || ground == Dismissed)
        {
            if (Shown != 0) Changed = true;
            Shown = 0;
            _seenOpen = _askedOpen = false;
            return panelOpen ? LootWindowAction.Close : LootWindowAction.None;
        }

        if (ground != Shown)
        {
            Shown = ground;
            Changed = true;
            // Already open (one container straight after another): it stays, with the new contents.
            _seenOpen = panelOpen;
            _askedOpen = false;
        }

        if (panelOpen)
        {
            _seenOpen = true;
            _askedOpen = false;
            return LootWindowAction.None;
        }
        if (_seenOpen)
        {
            // It was open for this container and isn't now: the player closed it some other way
            // (/rc ui close). Not opened again for this container.
            Dismissed = ground;
            Shown = 0;
            Changed = true;
            _seenOpen = false;
            return LootWindowAction.None;
        }
        if (_askedOpen) return LootWindowAction.None;   // the host opens it on its next frame
        _askedOpen = true;
        return LootWindowAction.Open;
    }

    /// <summary>The player closed the window for <paramref name="container"/> (its close button).</summary>
    public void Dismiss(uint container)
    {
        if (container == 0) return;
        Dismissed = container;
        if (Shown == container)
        {
            Shown = 0;
            Changed = true;
        }
        _seenOpen = _askedOpen = false;
    }

    public void Reset()
    {
        Shown = Dismissed = 0;
        Changed = false;
        _seenOpen = _askedOpen = false;
    }
}

/// <summary>The order of a container's items.</summary>
internal static class LootList
{
    /// <summary>
    /// <paramref name="present"/> (the ids the client has in the container, any order) in the server's
    /// order: its list of ordinary items, then its list of pack-slot things (side packs, foci), then
    /// any the server's lists don't name, by id. An id is listed once; ids not present are left out.
    /// </summary>
    public static uint[] Order(IReadOnlyList<uint> present, IReadOnlyList<uint>? itemOrder, IReadOnlyList<uint>? slotOrder)
    {
        var have = new HashSet<uint>();
        foreach (uint id in present)
            if (id != 0) have.Add(id);
        var result = new List<uint>(have.Count);
        var placed = new HashSet<uint>();
        void Take(IReadOnlyList<uint>? list)
        {
            if (list == null) return;
            foreach (uint id in list)
                if (have.Contains(id) && placed.Add(id)) result.Add(id);
        }
        Take(itemOrder);
        Take(slotOrder);
        if (placed.Count < have.Count)
        {
            var rest = new List<uint>();
            foreach (uint id in have)
                if (!placed.Contains(id)) rest.Add(id);
            rest.Sort();
            result.AddRange(rest);
        }
        return result.ToArray();
    }
}

/// <summary>Whether an item from a container fits in the character's packs.</summary>
internal static class LootRoom
{
    /// <summary>
    /// A take into the main pack: an item that joins a stack the character carries needs no slot (the
    /// client puts it on that stack wherever it is); a pack-slot thing (a side pack, a foci) needs one
    /// of the main pack's pack slots; anything else one of its item slots. A take straight into a side
    /// pack is refused by the client, so items always come in through the main pack.
    /// </summary>
    public static bool Fits(bool needsPackSlot, bool joinsStack, int mainFree, int packSlotsFree) =>
        needsPackSlot ? packSlotsFree > 0 : joinsStack || mainFree > 0;
}

/// <summary>One item as "Loot all" sees it.</summary>
internal readonly record struct LootCandidate(uint Id, bool NeedsPackSlot, bool JoinsStack);

/// <summary>What "Loot all" takes: <see cref="Take"/> in order, and how many it leaves for want of room.</summary>
internal sealed record LootPlan(uint[] Take, int NoRoom, int Skipped);

internal static class LootAllPlan
{
    /// <summary>
    /// "Loot all": every item in the window's order (the server's), each only if it still fits after
    /// the ones before it. A pack-slot thing uses a pack slot; an item that joins a carried stack uses
    /// no slot, but once taken the next one of the same kind is counted again as its own (the stack
    /// may be full by then). Items in <paramref name="skip"/> (already taken or refused this run) are
    /// left out and counted in Skipped.
    /// </summary>
    public static LootPlan Plan(IReadOnlyList<LootCandidate> shown, int mainFree, int packSlotsFree, ISet<uint>? skip = null)
    {
        var take = new List<uint>(shown.Count);
        int noRoom = 0, skipped = 0;
        var seen = new HashSet<uint>();
        foreach (LootCandidate c in shown)
        {
            if (c.Id == 0 || !seen.Add(c.Id)) continue;
            if (skip != null && skip.Contains(c.Id)) { skipped++; continue; }
            if (!LootRoom.Fits(c.NeedsPackSlot, c.JoinsStack, mainFree, packSlotsFree)) { noRoom++; continue; }
            take.Add(c.Id);
            if (c.NeedsPackSlot) packSlotsFree--;
            else if (!c.JoinsStack) mainFree--;
        }
        return new LootPlan(take.ToArray(), noRoom, skipped);
    }
}

/// <summary>How one take is going.</summary>
internal enum LootTakeOutcome : byte { Waiting, Taken, Merged, Refused, ContainerClosed, TimedOut }

internal static class LootTakeJudge
{
    /// <summary>
    /// A take sent <paramref name="elapsedMs"/> ago. <paramref name="exists"/>: the client still has the
    /// item; <paramref name="carried"/>: it is in the main pack or a side pack now;
    /// <paramref name="stillInContainer"/>: it is still in the container; <paramref name="refused"/>: the
    /// server refused a move of it since the send (InventoryServerSaveFailed for this item);
    /// <paramref name="containerOpen"/>: the container is still the open one.
    /// </summary>
    public static LootTakeOutcome Judge(bool exists, bool carried, bool stillInContainer, bool refused, bool containerOpen,
        long elapsedMs, long timeoutMs)
    {
        if (exists && carried) return LootTakeOutcome.Taken;
        if (refused) return LootTakeOutcome.Refused;
        // Gone from the client while the container is open: it joined a stack the character carries
        // (the server deletes the looted stack). A closed container takes its items with it.
        if (!exists) return containerOpen ? LootTakeOutcome.Merged : LootTakeOutcome.ContainerClosed;
        if (!containerOpen && stillInContainer) return LootTakeOutcome.ContainerClosed;
        return elapsedMs >= timeoutMs ? LootTakeOutcome.TimedOut : LootTakeOutcome.Waiting;
    }
}

/// <summary>Placing the loot window over AC's own (all in client pixels).</summary>
internal static class LootCover
{
    /// <summary>A box AC gave that can be on screen (not empty, not absurd).</summary>
    public static bool Plausible(int x0, int y0, int x1, int y1) =>
        x1 > x0 && y1 > y0 && x1 - x0 <= 8000 && y1 - y0 <= 8000 && x0 > -4000 && y0 > -4000 && x1 < 12000 && y1 < 12000;

    /// <summary>
    /// The window at <paramref name="winX"/>,<paramref name="winY"/> sized <paramref name="winW"/> x
    /// <paramref name="winH"/> covers AC's box (within <paramref name="slack"/> px).
    /// </summary>
    public static bool Covers(float winX, float winY, float winW, float winH, int x0, int y0, int x1, int y1, float slack = 1f) =>
        winX <= x0 + slack && winY <= y0 + slack && winX + winW >= x1 - slack && winY + winH >= y1 - slack;

    /// <summary>
    /// Where the window goes to cover AC's box: at its top-left, at least its size and at least
    /// <paramref name="minW"/> x <paramref name="minH"/> (the window's own smallest size), and no
    /// smaller than it is now (<paramref name="curW"/> x <paramref name="curH"/>).
    /// </summary>
    public static (float X, float Y, float W, float H) Place(int x0, int y0, int x1, int y1, float minW, float minH, float curW, float curH) =>
        (x0, y0, Math.Max(Math.Max(x1 - x0, minW), curW), Math.Max(Math.Max(y1 - y0, minH), curH));
}
