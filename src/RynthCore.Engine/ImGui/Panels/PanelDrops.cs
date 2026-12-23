// ============================================================================
//  RynthCore.Engine - ImGui/Panels/PanelDrops.cs
//  Drags between the Inventory window and its Chest copy: each one offers its
//  packs (and the grid, as the pack it shows) as places for an item dragged out
//  of the other. A window replaces its own places every frame it draws (Begin,
//  then Add); a drag let go outside its window asks for the place under the
//  mouse among the others' (TryHit). Dragging lights the other window's packs.
//  The panels' thread only.
// ============================================================================

using System.Collections.Generic;
using System.Numerics;

namespace RynthCore.Engine.ImGuiBackend.Panels;

internal static class PanelDrops
{
    internal readonly record struct Spot(Vector2 Min, Vector2 Max, uint Id, string Name);

    private static readonly Dictionary<string, List<Spot>> Spots = new();

    /// <summary>The item being dragged out of a window (0 when none), and that window.</summary>
    public static uint Dragging { get; private set; }
    public static string DragOwner { get; private set; } = string.Empty;

    /// <summary>A window's drag this frame: its item, or 0 (only that window's own drag is cleared).</summary>
    public static void NoteDrag(string owner, uint item)
    {
        if (item != 0) { Dragging = item; DragOwner = owner; }
        else if (DragOwner == owner) { Dragging = 0; DragOwner = string.Empty; }
    }

    /// <summary>Starts <paramref name="owner"/>'s places for this frame (the last frame's are dropped).</summary>
    public static void Begin(string owner)
    {
        if (Spots.TryGetValue(owner, out List<Spot>? list)) list.Clear();
        else Spots[owner] = new List<Spot>();
    }

    public static void Add(string owner, Vector2 min, Vector2 max, uint id, string name)
    {
        if (!Spots.TryGetValue(owner, out List<Spot>? list)) Spots[owner] = list = new List<Spot>();
        list.Add(new Spot(min, max, id, name));
    }

    /// <summary>Drops every place of <paramref name="owner"/>, and its drag (its window closed).</summary>
    public static void Clear(string owner)
    {
        if (Spots.TryGetValue(owner, out List<Spot>? list)) list.Clear();
        NoteDrag(owner, 0);
    }

    /// <summary>The place under <paramref name="mouse"/> that another window than <paramref name="except"/> offers.</summary>
    public static bool TryHit(Vector2 mouse, string except, out Spot spot)
    {
        foreach (KeyValuePair<string, List<Spot>> kv in Spots)
        {
            if (kv.Key == except) continue;
            foreach (Spot s in kv.Value)
                if (mouse.X >= s.Min.X && mouse.Y >= s.Min.Y && mouse.X < s.Max.X && mouse.Y < s.Max.Y)
                {
                    spot = s;
                    return true;
                }
        }
        spot = default;
        return false;
    }
}
