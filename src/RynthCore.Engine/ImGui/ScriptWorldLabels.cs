// ============================================================================
//  RynthCore.Engine - ImGui/ScriptWorldLabels.cs
//  Script windows op level 4 (2026-11-26; RynthSuite Docs/RYNTHLUA_WINDOWS_DESIGN.md
//  §11.1 item 2): the labels a plugin puts over objects and places in the 3D world
//  (RynthLua's views.World.Label). They come in the plugin's world list (a window
//  with WindowFlags.World on the usual UiSubmit, WorldLabel ops only) and are
//  drawn here every frame, in MonsterHud's pass: projected with the frame's camera
//  and painted into the under-UI layer with the nameplates, so AC's windows cover
//  them and a label stays on a moving monster while the camera turns (a script's
//  pass is 50-250 ms apart; projected there it would swim).
//
//  AC's render thread, inside the ImGui frame. No allocation per frame: the lists
//  are immutable, their text pinned NUL-terminated UTF-8 (the parser's pool).
// ============================================================================

using System;
using System.Numerics;
using System.Threading;
using ImGuiNET;
using RynthCore.Engine.Compatibility;
using RynthCore.Engine.ImGuiBackend.Hud;
using RynthCore.Engine.UI.ScriptWindows;

namespace RynthCore.Engine.ImGuiBackend;

internal static unsafe class ScriptWorldLabels
{
    /// <summary>Most labels drawn a frame, across every plugin's list.</summary>
    public const int MaxLabelsPerFrame = 256;

    /// <summary>WorldLabel flags (op Aux).</summary>
    public const byte Background = 1, NoZ = 2;

    private static DisplayList[] _lists = Array.Empty<DisplayList>();

    /// <summary>The plate behind a label's text (ABGR): dark, mostly opaque.</summary>
    private const uint PlateColor = 0xB4141414;
    private const uint OutlineColor = 0xC8000000;

    /// <summary>Any plugin has labels to draw. Any thread.</summary>
    public static bool HasAny => Volatile.Read(ref _lists).Length > 0;

    /// <summary>The registry, under its lock, after a submit or an owner going: every owner's world list.</summary>
    public static void Publish(DisplayList[] lists) => Volatile.Write(ref _lists, lists);

    /// <summary>
    /// Paints every label that is in reach and on screen into the frame's draw list. A label on an
    /// object follows it (the client's live position); one on a place without a height takes the
    /// player's. Off screen, behind the camera, past its distance or more than two landblocks off: not
    /// drawn.
    /// </summary>
    public static void Draw(ref MonsterHud.Frame f)
    {
        DisplayList[] lists = Volatile.Read(ref _lists);
        if (lists.Length == 0) return;
        ImDrawList* dl = f.Dl.NativePtr;
        if (dl == null) return;
        float size = MathF.Round(ImGuiFonts.Get(UiFont.UiBold11).FontSize);
        ImFont* font = ImGuiFonts.Sharp(size, bold: true).NativePtr;
        if (font == null) return;
        float padX = MathF.Round(4f * f.UiScale), padY = MathF.Round(2f * f.UiScale);
        float rounding = 3f * f.UiScale;
        int drawn = 0;
        foreach (DisplayList l in lists)
        {
            fixed (byte* pool = l.Pool)
            {
                for (int i = 0; i < l.OpCount; i++)
                {
                    ref ReplayOp op = ref l.Ops[i];
                    if (op.Code != ScriptOp.WorldLabel || op.StrLen <= 0) continue;
                    if (drawn >= MaxLabelsPerFrame) return;

                    uint cell;
                    float x, y, z;
                    if (op.Flag == 0)
                    {
                        if (!ClientObjectHooks.TryGetObjectPosition(unchecked((uint)op.I0), out cell, out x, out y, out z)) continue;
                        if (!float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(z)) continue;
                    }
                    else
                    {
                        cell = unchecked((uint)op.I0) << 16;
                        x = op.A;
                        y = op.B;
                        z = (op.Aux & NoZ) != 0 ? f.Pz : op.C;
                    }
                    if (!MonsterHud.TryOffset(f.PlayerCell, cell, out float ox, out float oy)) continue;
                    float dx = x + ox - f.Px, dy = y + oy - f.Py, dz = z - f.Pz;
                    if (dx * dx + dy * dy + dz * dz > op.E * op.E) continue;
                    if (!MonsterHud.Project(ref f, cell, x, y, z + op.D, out Vector2 at)) continue;

                    byte* text = pool + op.Str;
                    byte* end = text + op.StrLen;
                    Vector2 ts;
                    ImGuiNative.ImFont_CalcTextSizeA(&ts, font, size, float.MaxValue, 0f, text, end, null);
                    var pos = new Vector2(MathF.Round(at.X - ts.X * 0.5f), MathF.Round(at.Y - ts.Y));
                    if ((op.Aux & Background) != 0)
                    {
                        ImGuiNative.ImDrawList_AddRectFilled(dl, pos - new Vector2(padX, padY), pos + ts + new Vector2(padX, padY),
                            PlateColor, rounding, ImDrawFlags.None);
                    }
                    else
                    {
                        // No plate: a 1 px outline keeps the text readable on any ground.
                        ImGuiNative.ImDrawList_AddText_FontPtr(dl, font, size, pos + new Vector2(-1, 0), OutlineColor, text, end, 0f, null);
                        ImGuiNative.ImDrawList_AddText_FontPtr(dl, font, size, pos + new Vector2(1, 0), OutlineColor, text, end, 0f, null);
                        ImGuiNative.ImDrawList_AddText_FontPtr(dl, font, size, pos + new Vector2(0, -1), OutlineColor, text, end, 0f, null);
                        ImGuiNative.ImDrawList_AddText_FontPtr(dl, font, size, pos + new Vector2(0, 1), OutlineColor, text, end, 0f, null);
                    }
                    ImGuiNative.ImDrawList_AddText_FontPtr(dl, font, size, pos, op.Color, text, end, 0f, null);
                    drawn++;
                }
            }
        }
    }
}
