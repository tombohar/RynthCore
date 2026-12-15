// ============================================================================
//  RynthCore.Engine - ImGui/ScriptWindowReplay.cs
//  Script windows (API v71): the op interpreter. Replays a window's latest
//  DisplayList with real ImGui calls every frame and turns what ImGui did
//  into events for the owner (clicks, new values, text, open states).
//  Design: RynthSuite Docs/RYNTHLUA_WINDOWS_DESIGN.md §2.5-2.7, §4.2, §6.3.
//
//  AC's thread only, inside the panel host's window and try/catch. No
//  allocation on a frame without input: ops are pre-parsed, strings are pinned
//  NUL-terminated UTF-8 handed to cimgui as byte pointers.
//
//  Safety:
//    - Script text never reaches cimgui as a format string: TextUnformatted
//      for every text op (colour / wrap / bullet done with pushes around it),
//      LabelText's text was stored with '%' doubled, SeparatorText takes a
//      label, slider formats were validated by the parser.
//    - The engine owns every Begin/End and Push/Pop. Scopes are an explicit
//      stack (no recursion): leftover PushIDs / PushStyleColors are popped at
//      the end of their scope, then TreePop / EndChild. An exception mid-list
//      unwinds every open scope in a finally before it propagates to
//      ImGuiPanelHost.DrawBody, so ImGui's stacks stay balanced.
//    - Icons (Image / ImageButton, op level 2) are ids: ScriptIcons turns them
//      into cached D3D9 textures; until one is ready, or when it is missing,
//      a dim placeholder square of the same size draws (the font atlas's white
//      pixel), so a bad id never throws.
//    - Sizes and offsets in ops are logical at UI scale 1: multiplied by
//      S = EngineFrameController.FontScale here (the sign is kept, so 0 = auto
//      and -1 = fill still work), and by the window's text size
//      (ImGuiFonts.StepRatio, 2026-11-25): its text is drawn from a bigger baked
//      font, so offsets, widths and the canvas grow with it, and a script's
//      measurements (UiGetInfo's normal-size metrics) stay right at any size.
//
//    - Op level 5 (2026-11-26): canvases, item overlays and canvas groups go through one walker
//      (DrawCanvasOps) with a transform per scope (origin, units per canvas unit, alpha, a colour
//      blend), so an animation moves, scales or fades a whole group. Front-layer overlays wait in a
//      fixed array and draw just before their window ends (only on a normal close). Drag sources
//      and drop targets: Begin/End from the block, EndDragDropSource only after a true Begin. A
//      payload carries the owner's DragToken; a drop with any other is ignored. Animations are
//      evaluated from the time (one dictionary lookup each); their pushes on a widget (Alpha, a style
//      colour) are counted in the scope, so an exception still pops them.
//
//  Measurements (Phase 0): replay cost per frame and the input -> reaction
//  latency are logged every ~10 s while a script window is open
//  ("ScriptWindows replay:" lines, UI tag).
// ============================================================================

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ImGuiNET;
using RynthCore.Engine.Plugins;
using RynthCore.Engine.UI;
using RynthCore.Engine.UI.ScriptWindows;

namespace RynthCore.Engine.ImGuiBackend;

internal static unsafe class ScriptWindowReplay
{
    private const byte ScopeRoot = 0, ScopeChild = 1, ScopeTree = 2;
    // Op level 3 (2026-11-25)
    // (7 was the canvas's scope until op level 5: a canvas now draws through DrawCanvasOps, without one.)
    private const byte ScopeTable = 3, ScopeTabBar = 4, ScopeTabItem = 5, ScopeDisabled = 6;
    // Op level 4 (2026-11-26)
    private const byte ScopeTooltip = 8, ScopePopup = 9, ScopeCombo = 10, ScopeMenu = 11;
    // Op level 5 (2026-11-26): a drag source's payload and preview (ImGui's drag tooltip).
    private const byte ScopeDragSource = 12;

    /// <summary>One open scope: the root body, a Child, an open TreeNode, or (op level 3) a table, tab bar, tab, disabled block or canvas.</summary>
    private struct Scope
    {
        public byte Kind;
        /// <summary>A CollapsingHeader the player just closed: drawing ops are skipped until the next header.</summary>
        public bool Skip;
        /// <summary>The op index just past the scope's last child.</summary>
        public int End;
        public int Ids;
        public int Colors;
        /// <summary>PushStyleVars and PushFonts open in this scope (op level 3).</summary>
        public int Vars, Fonts;
        /// <summary>A table's key (its sort comes back as an Int event on it) and its op's index.</summary>
        public uint Key;
        public int Op;
        /// <summary>Op level 5, window-like scopes: the front overlays from here on are this window's.</summary>
        public int DeferBase;
    }

    /// <summary>
    /// Op level 5: how a canvas-like scope maps canvas units to the screen: O + p * F (F = the UI scale
    /// times K, the animations' scale), an alpha multiplier and a colour blend for everything in it, and
    /// its frame rectangle in canvas units (the canvas, the overlay's item, the group's rectangle).
    /// </summary>
    private struct Xform
    {
        public Vector2 O;
        public float F, K, Alpha;
        public uint BlendCol;
        public float BlendT;
        public Vector2 FrameMin, FrameMax;

        public readonly Vector2 Map(float u, float v) => O + new Vector2(u, v) * F;
        public readonly Vector2 Unmap(Vector2 p) => (p - O) / F;
    }

    /// <summary>Op level 5: what an op's animations do this frame.</summary>
    private struct AnimFx
    {
        public float Alpha, Scale, Dy, Angle, Progress;
        public uint BlendCol;
        public float BlendT;
        public ushort StyleColor;
    }

    /// <summary>A front-layer overlay (op level 5) waiting for its window's end: its op and its item's rectangle.</summary>
    private struct Deferred
    {
        public int Op;
        public Vector2 Min, Max;
    }

    private const int MaxDeferred = 32;
    private static readonly Deferred[] DeferredOverlays = new Deferred[MaxDeferred];
    private static int _deferredCount;
    /// <summary>True while an exception or the budget unwinds the scopes: front overlays are dropped, not drawn.</summary>
    private static bool _unwinding;
    private static DisplayList? _replayList;
    private static byte* _replayPool;
    private static float _replayScale = 1f;
    private static double _now;
    private static bool _motion = true;
    /// <summary>A polygon's points on screen (AC thread; at most MaxShapePoints).</summary>
    private static readonly Vector2[] PointBuf = new Vector2[DisplayListParser.MaxShapePoints];
    /// <summary>A drag payload as ImGui gets it: the owner's token, the window hash, the source key, the data.</summary>
    private static readonly byte[] DragBuf = GC.AllocateArray<byte>(12 + DisplayListParser.MaxDragData, pinned: true);

    /// <summary>The fonts PushFont names (ScriptFont), as the engine's baked faces.</summary>
    private static readonly UiFont[] ScriptFonts =
    {
        UiFont.Ui9, UiFont.Ui10, UiFont.Ui11, UiFont.Ui14, UiFont.UiBold11, UiFont.UiBold14,
        UiFont.Mono10, UiFont.Narrow10, UiFont.NarrowBold11, UiFont.Ui18,
    };

    // The window and frame being replayed (CloseScope reports a table's sort on them).
    private static ScriptWindow? _replayWindow;
    private static int _replayFrame;
    private static ReplayOp[]? _replayOps;

    // AC thread only. Root + at most MaxDepth nested blocks.
    private static readonly Scope[] Scopes = new Scope[DisplayListParser.MaxDepth + 1];
    private static int _frame = int.MinValue;
    private static int _frameOps;

    private static readonly Vector4 ErrorColor = new(1f, 0.4f, 0.3f, 1f);

    /// <summary>Draws <paramref name="w"/>'s latest list into the current window. AC thread.</summary>
    public static void Draw(ScriptWindow w)
    {
        // The main context's frame number, also in a pop-out (whose context counts from 0):
        // the locals' ages, the budget and the latency stay in one count when a window moves.
        int frame = ImGuiPopOuts.FrameNumber;
        if (frame != _frame)
        {
            _frame = frame;
            _frameOps = 0;
        }

        DisplayList list = w.List;
        long t0 = Stopwatch.GetTimestamp();
        DrawError(w);

        int ops = 0;
        bool over = false;
        int budget = ScriptWindowRegistry.MaxReplayOpsPerFrame - _frameOps;
        if (list.OpCount > 0 && budget <= 0)
            over = true;
        else if (list.OpCount > 0)
        {
            ops = Replay(w, list, frame, budget, out over);
            _frameOps += ops;
        }
        if (over)
        {
            // Over the per-frame budget for all script windows together.
            ReadOnlySpan<byte> msg = "Too large to draw this frame."u8;
            fixed (byte* m = msg) ImGuiNative.igTextUnformatted(m, m + msg.Length);
        }
        long elapsed = Stopwatch.GetTimestamp() - t0;

        // First frame this list is on screen: if it was recorded after the owner applied the
        // pending input, that input has had its reaction.
        if (!ReferenceEquals(list, w.LastReplayed))
        {
            w.LastReplayed = list;
            w.Locals.PruneIfLarge(frame);
            if (w.PendingInputSeq != 0 && list.AckSeq >= w.PendingInputSeq)
            {
                ScriptWindowStats.Reaction(w, frame - w.PendingInputFrame, Stopwatch.GetTimestamp() - w.PendingInputTicks);
                w.PendingInputSeq = 0;
            }
        }
        ScriptWindowStats.Replay(frame, elapsed, ops);
    }

    /// <summary>The script's error (HasError) in red, wrapped at the window edge, above the list.</summary>
    private static void DrawError(ScriptWindow w)
    {
        if ((w.Flags & WindowFlags.HasError) == 0) return;
        byte[]? err = w.ErrorUtf8;
        if (err == null || err.Length < 1) return;
        ImGuiNative.igPushStyleColor_Vec4(ImGuiCol.Text, ErrorColor);
        ImGuiNative.igPushTextWrapPos(0f);
        try
        {
            fixed (byte* e = err) ImGuiNative.igTextUnformatted(e, e + err.Length - 1);
        }
        finally
        {
            ImGuiNative.igPopTextWrapPos();
            ImGuiNative.igPopStyleColor(1);
        }
        ImGuiNative.igSeparator();
    }

    /// <summary>
    /// Walks the ops with an explicit scope stack. Returns the ops visited; <paramref name="over"/>
    /// is set when the per-frame budget ran out before the list ended (the rest isn't drawn).
    /// </summary>
    private static int Replay(ScriptWindow w, DisplayList list, int frame, int budget, out bool over)
    {
        over = false;
        int n = list.OpCount;
        ReplayOp[] ops = list.Ops;
        float s = EngineFrameController.FontScale;
        if (!(s > 0f) || !float.IsFinite(s)) s = 1f;
        s *= ImGuiFonts.StepRatio(UiFont.Ui11);   // the window's text size (the face pushed Ui11 at it)
        uint ack = list.AckSeq;
        ScriptLocals locals = w.Locals;
        ScriptEventQueue events = w.Owner.Events;
        _replayWindow = w;
        _replayFrame = frame;
        _replayOps = ops;
        _replayList = list;
        _replayScale = s;
        _now = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
        _motion = EngineSettings.ScriptWindowMotion;
        _deferredCount = 0;
        _unwinding = false;
        int visited = 0;
        int open = 0;   // scopes whose closing calls are still owed

        fixed (byte* pool = list.Pool)
        {
            _replayPool = pool;
            try
            {
                Scopes[0] = new Scope { Kind = ScopeRoot, End = n, DeferBase = 0 };
                open = 1;
                int i = 0;
                while (open > 0)
                {
                    ref Scope sc = ref Scopes[open - 1];
                    if (i >= sc.End)
                    {
                        open--;
                        CloseScope(ref sc);
                        continue;
                    }
                    if (visited >= budget) { over = true; break; }
                    visited++;

                    ref ReplayOp op = ref ops[i];
                    if (sc.Skip)
                    {
                        if (op.Code == ScriptOp.CollapsingHeader) sc.Skip = false;
                        else if (op.Code is not (ScriptOp.PushID or ScriptOp.PopID or ScriptOp.PushStyleColor or ScriptOp.PopStyleColor
                                 or ScriptOp.PushStyleVar or ScriptOp.PopStyleVar or ScriptOp.PushFont or ScriptOp.PopFont))
                        {
                            // IDs and colours still run, so the ID stack after the next header is right.
                            i = op.EndIndex;
                            continue;
                        }
                    }

                    int next = i + 1;
                    byte* str = op.Str >= 0 ? pool + op.Str : null;
                    // Op level 5: a widget's animations (alpha, a style colour, a ProgressBar's fraction),
                    // pushed in this scope so an exception still pops them. Drawn content (a canvas, an
                    // overlay) takes its animations as a transform in its case below.
                    int fxVars = 0, fxColors = 0;
                    float fxProgress = float.NaN;
                    if (op.AnimCount > 0 && op.Code is not (ScriptOp.Canvas or ScriptOp.ItemOverlay))
                    {
                        AnimFx fx = EvalAnims(list, ref op);
                        if (fx.Alpha < 0.999f)
                        {
                            ImGuiNative.igPushStyleVar_Float(ImGuiStyleVar.Alpha, ImGuiNative.igGetStyle()->Alpha * fx.Alpha);
                            sc.Vars++;
                            fxVars = 1;
                        }
                        if (fx.BlendT > 0f && fx.StyleColor != AnimSpec.NoStyleColor)
                        {
                            Vector4 cur = *ImGuiNative.igGetStyleColorVec4((ImGuiCol)fx.StyleColor);
                            ImGuiNative.igPushStyleColor_Vec4((ImGuiCol)fx.StyleColor, Vector4.Lerp(cur, Rgba(fx.BlendCol), fx.BlendT));
                            sc.Colors++;
                            fxColors = 1;
                        }
                        fxProgress = fx.Progress;
                    }
                    switch (op.Code)
                    {
                        // ── Text ──────────────────────────────────────────
                        case ScriptOp.Text:
                            ImGuiNative.igTextUnformatted(str, str + op.StrLen);
                            break;
                        case ScriptOp.TextColored:
                            ImGuiNative.igPushStyleColor_U32(ImGuiCol.Text, op.Color);
                            try { ImGuiNative.igTextUnformatted(str, str + op.StrLen); }
                            finally { ImGuiNative.igPopStyleColor(1); }
                            break;
                        case ScriptOp.TextWrapped:
                            ImGuiNative.igPushTextWrapPos(0f);
                            try { ImGuiNative.igTextUnformatted(str, str + op.StrLen); }
                            finally { ImGuiNative.igPopTextWrapPos(); }
                            break;
                        case ScriptOp.TextDisabled:
                        {
                            Vector4 disabled = *ImGuiNative.igGetStyleColorVec4(ImGuiCol.TextDisabled);
                            ImGuiNative.igPushStyleColor_Vec4(ImGuiCol.Text, disabled);
                            try { ImGuiNative.igTextUnformatted(str, str + op.StrLen); }
                            finally { ImGuiNative.igPopStyleColor(1); }
                            break;
                        }
                        case ScriptOp.BulletText:
                            ImGuiNative.igBullet();
                            ImGuiNative.igTextUnformatted(str, str + op.StrLen);
                            break;
                        case ScriptOp.SeparatorText:
                            ImGuiNative.igSeparatorText(str);   // a label, not a format
                            break;
                        case ScriptOp.LabelText:
                            ImGuiNative.igLabelText(str, pool + op.Str2);   // text stored with '%' doubled
                            break;

                        // ── Layout ────────────────────────────────────────
                        case ScriptOp.Separator:
                            ImGuiNative.igSeparator();
                            break;
                        case ScriptOp.SameLine:
                            ImGuiNative.igSameLine(op.A * s, op.B < 0f ? -1f : op.B * s);
                            break;
                        case ScriptOp.NewLine:
                            ImGuiNative.igNewLine();
                            break;
                        case ScriptOp.Spacing:
                            ImGuiNative.igSpacing();
                            break;
                        case ScriptOp.Dummy:
                            ImGuiNative.igDummy(new Vector2(op.A * s, op.B * s));
                            break;
                        case ScriptOp.Indent:
                            ImGuiNative.igIndent(op.A * s);
                            break;
                        case ScriptOp.Unindent:
                            ImGuiNative.igUnindent(op.A * s);
                            break;

                        // ── Widgets ───────────────────────────────────────
                        case ScriptOp.Button:
                        {
                            byte clicked = op.Flag != 0
                                ? ImGuiNative.igSmallButton(str)
                                : ImGuiNative.igButton(str, new Vector2(op.A * s, op.B * s));
                            if (clicked != 0)
                                w.NoteInput(events.Click(w.Hash, op.Key), frame);
                            break;
                        }
                        case ScriptOp.Checkbox:
                        {
                            bool had = locals.Bools.TryGet(op.Key, ack, out bool local);
                            byte v = had ? (local ? (byte)1 : (byte)0) : op.Flag;
                            bool changed = ImGuiNative.igCheckbox(str, &v) != 0;
                            bool active = ImGuiNative.igIsItemActive() != 0;
                            uint seq = 0;
                            if (changed)
                            {
                                seq = events.Bool(w.Hash, op.Key, v != 0);
                                w.NoteInput(seq, frame);
                            }
                            locals.Bools.After(op.Key, had, changed, v != 0, seq, active, frame);
                            break;
                        }
                        case ScriptOp.SliderInt:
                        {
                            bool had = locals.Ints.TryGet(op.Key, ack, out int local);
                            int v = had ? local : op.I0;
                            bool changed = ImGuiNative.igSliderInt(str, &v, op.I1, op.I2, pool + op.Str2, ImGuiSliderFlags.AlwaysClamp) != 0;
                            bool active = ImGuiNative.igIsItemActive() != 0;
                            uint seq = 0;
                            if (changed)
                            {
                                seq = events.Int(w.Hash, op.Key, v);
                                w.NoteInput(seq, frame);
                            }
                            locals.Ints.After(op.Key, had, changed, v, seq, active, frame);
                            break;
                        }
                        case ScriptOp.SliderFloat:
                        {
                            bool had = locals.Floats.TryGet(op.Key, ack, out float local);
                            float v = had ? local : op.A;
                            bool changed = ImGuiNative.igSliderFloat(str, &v, op.B, op.C, pool + op.Str2, ImGuiSliderFlags.AlwaysClamp) != 0;
                            bool active = ImGuiNative.igIsItemActive() != 0;
                            uint seq = 0;
                            if (changed && float.IsFinite(v))
                            {
                                seq = events.Float(w.Hash, op.Key, v);
                                w.NoteInput(seq, frame);
                            }
                            else changed = false;
                            locals.Floats.After(op.Key, had, changed, v, seq, active, frame);
                            break;
                        }
                        case ScriptOp.Combo:
                        {
                            bool had = locals.Ints.TryGet(op.Key, ack, out int local);
                            int v = had ? local : op.I0;
                            bool changed = ImGuiNative.igCombo_Str(str, &v, pool + op.Str2, -1) != 0;
                            bool active = ImGuiNative.igIsItemActive() != 0;
                            uint seq = 0;
                            if (changed)
                            {
                                seq = events.Int(w.Hash, op.Key, v);
                                w.NoteInput(seq, frame);
                            }
                            locals.Ints.After(op.Key, had, changed, v, seq, active, frame);
                            break;
                        }
                        case ScriptOp.InputText:
                            ReplayInputText(w, ref op, str, pool, ack, frame);
                            break;
                        case ScriptOp.Selectable:
                            if (ImGuiNative.igSelectable_Bool(str, op.Flag, (ImGuiSelectableFlags)op.Flags, new Vector2(op.A * s, op.B * s)) != 0)
                                w.NoteInput(events.Click(w.Hash, op.Key), frame);
                            break;
                        case ScriptOp.ProgressBar:
                            ImGuiNative.igProgressBar(float.IsNaN(fxProgress) ? op.A : fxProgress, new Vector2(op.B * s, op.C * s), op.Str2 >= 0 ? pool + op.Str2 : null);
                            break;

                        // ── Icons and number inputs (op level 2) ──────────
                        case ScriptOp.Image:
                        {
                            var size = new Vector2(op.A * s, op.B * s);
                            if (ScriptIcons.TryGet((ScriptIconKind)op.Flag, unchecked((uint)op.I0), out IntPtr tex))
                                ImGuiNative.igImage(tex, size, new Vector2(op.C, op.D), new Vector2(op.E, op.F), Rgba(op.Color), Rgba(op.Color2));
                            else
                                Placeholder(size, Rgba(op.Color2));
                            break;
                        }
                        case ScriptOp.ImageButton:
                        {
                            var size = new Vector2(op.A * s, op.B * s);
                            byte clicked;
                            if (ScriptIcons.TryGet((ScriptIconKind)op.Flag, unchecked((uint)op.I0), out IntPtr tex))
                                clicked = ImGuiNative.igImageButton(str, tex, size, new Vector2(op.C, op.D), new Vector2(op.E, op.F), Rgba(op.Color), Rgba(op.Color2));
                            else
                            {
                                // The same button (same ID, size and frame) with the placeholder inside.
                                WhitePixel(out IntPtr white, out Vector2 uv);
                                clicked = ImGuiNative.igImageButton(str, white, size, uv, uv, Rgba(op.Color), PlaceholderFill);
                            }
                            if (clicked != 0)
                                w.NoteInput(events.Click(w.Hash, op.Key), frame);
                            break;
                        }
                        case ScriptOp.InputInt:
                        {
                            bool had = locals.Ints.TryGet(op.Key, ack, out int local);
                            int v = had ? local : op.I0;
                            bool changed = ImGuiNative.igInputInt(str, &v, op.I1, op.I2, (ImGuiInputTextFlags)op.Flags) != 0;
                            bool active = ImGuiNative.igIsItemActive() != 0;
                            if (active) ImGuiTextFocus.NoteActive("number box");
                            uint seq = 0;
                            if (changed)
                            {
                                seq = events.Int(w.Hash, op.Key, v);
                                w.NoteInput(seq, frame);
                            }
                            locals.Ints.After(op.Key, had, changed, v, seq, active, frame);
                            break;
                        }
                        case ScriptOp.InputFloat:
                        {
                            bool had = locals.Floats.TryGet(op.Key, ack, out float local);
                            float v = had ? local : op.A;
                            bool changed = ImGuiNative.igInputFloat(str, &v, op.B, op.C, pool + op.Str2, (ImGuiInputTextFlags)op.Flags) != 0;
                            bool active = ImGuiNative.igIsItemActive() != 0;
                            if (active) ImGuiTextFocus.NoteActive("number box");
                            uint seq = 0;
                            if (changed && float.IsFinite(v))
                            {
                                seq = events.Float(w.Hash, op.Key, v);
                                w.NoteInput(seq, frame);
                            }
                            else changed = false;
                            locals.Floats.After(op.Key, had, changed, v, seq, active, frame);
                            break;
                        }
                        case ScriptOp.DragInt:
                        {
                            bool had = locals.Ints.TryGet(op.Key, ack, out int local);
                            int v = had ? local : op.I0;
                            bool changed = ImGuiNative.igDragInt(str, &v, op.D, op.I1, op.I2, pool + op.Str2, (ImGuiSliderFlags)op.Flags) != 0;
                            bool active = ImGuiNative.igIsItemActive() != 0;
                            uint seq = 0;
                            if (changed)
                            {
                                seq = events.Int(w.Hash, op.Key, v);
                                w.NoteInput(seq, frame);
                            }
                            locals.Ints.After(op.Key, had, changed, v, seq, active, frame);
                            break;
                        }
                        case ScriptOp.DragFloat:
                        {
                            bool had = locals.Floats.TryGet(op.Key, ack, out float local);
                            float v = had ? local : op.A;
                            bool changed = ImGuiNative.igDragFloat(str, &v, op.D, op.B, op.C, pool + op.Str2, (ImGuiSliderFlags)op.Flags) != 0;
                            bool active = ImGuiNative.igIsItemActive() != 0;
                            uint seq = 0;
                            if (changed && float.IsFinite(v))
                            {
                                seq = events.Float(w.Hash, op.Key, v);
                                w.NoteInput(seq, frame);
                            }
                            else changed = false;
                            locals.Floats.After(op.Key, had, changed, v, seq, active, frame);
                            break;
                        }

                        // ── IDs, style, tooltips ──────────────────────────
                        case ScriptOp.PushID:
                            if (op.Flag == 0) ImGuiNative.igPushID_Str(str);
                            else ImGuiNative.igPushID_Int(op.I0);
                            sc.Ids++;
                            break;
                        case ScriptOp.PopID:
                            if (sc.Ids > 0)
                            {
                                sc.Ids--;
                                ImGuiNative.igPopID();
                            }
                            break;
                        case ScriptOp.PushStyleColor:
                            ImGuiNative.igPushStyleColor_U32((ImGuiCol)op.Aux, op.Color);
                            sc.Colors++;
                            break;
                        case ScriptOp.PopStyleColor:
                        {
                            int count = Math.Min((int)op.Aux, sc.Colors);
                            if (count > 0)
                            {
                                sc.Colors -= count;
                                ImGuiNative.igPopStyleColor(count);
                            }
                            break;
                        }
                        case ScriptOp.SetItemTooltip:
                            if (ImGuiNative.igIsItemHovered(ImGuiHoveredFlags.ForTooltip) != 0 && ImGuiNative.igBeginTooltip() != 0)
                            {
                                try { ImGuiNative.igTextUnformatted(str, str + op.StrLen); }
                                finally { ImGuiNative.igEndTooltip(); }
                            }
                            break;

                        // ── Containers ────────────────────────────────────
                        case ScriptOp.Child:
                        {
                            ImGuiChildFlags childFlags = op.Flag != 0 ? ImGuiChildFlags.Borders : ImGuiChildFlags.None;
                            bool visible = ImGuiNative.igBeginChild_Str(str, new Vector2(op.A * s, op.B * s), childFlags, (ImGuiWindowFlags)op.Flags) != 0;
                            if (visible && open < Scopes.Length)
                                Scopes[open++] = new Scope { Kind = ScopeChild, End = op.EndIndex, DeferBase = _deferredCount };
                            else
                            {
                                ImGuiNative.igEndChild();   // always paired, drawn or not
                                next = op.EndIndex;
                            }
                            break;
                        }
                        case ScriptOp.TreeNode:
                        {
                            // Open state lives in the ImGui context: a window drawn in a new one (popped
                            // out, or back in) starts as the script recorded it, not closed. Once = only
                            // where this context has no state for the node; elsewhere the player's wins.
                            ImGuiNative.igSetNextItemOpen(op.Flag != 0 ? (byte)1 : (byte)0, ImGuiCond.Once);
                            byte live = ImGuiNative.igTreeNodeEx_Str(str, (ImGuiTreeNodeFlags)op.Flags);
                            ReportOpen(w, ref op, live, frame);
                            if (op.Item != 0) ReportItem(w, ref op, frame);   // the node, before its children
                            if (live != 0 && op.Flag != 0 && open < Scopes.Length)
                                Scopes[open++] = new Scope { Kind = ScopeTree, End = op.EndIndex };
                            else
                            {
                                // Closed, or just opened by the player (recorded closed: no children yet).
                                if (live != 0) ImGuiNative.igTreePop();
                                next = op.EndIndex;
                            }
                            break;
                        }
                        case ScriptOp.CollapsingHeader:
                        {
                            ImGuiNative.igSetNextItemOpen(op.Flag != 0 ? (byte)1 : (byte)0, ImGuiCond.Once);   // as TreeNode
                            byte live = ImGuiNative.igCollapsingHeader_TreeNodeFlags(str, (ImGuiTreeNodeFlags)op.Flags);
                            ReportOpen(w, ref op, live, frame);
                            // Just closed by the player: the recorded contents follow; hide them until the
                            // next header or the scope's end (one tick, until the next list arrives).
                            if (live == 0 && op.Flag != 0) sc.Skip = true;
                            break;
                        }

                        // ── Op level 3: widgets, style, fonts ────────────
                        case ScriptOp.RadioButton:
                            if (ImGuiNative.igRadioButton_Bool(str, op.Flag) != 0)
                                w.NoteInput(events.Click(w.Hash, op.Key), frame);
                            break;
                        case ScriptOp.Plot:
                        {
                            float* values = (float*)(pool + op.I0);
                            byte* overlay = op.Str2 >= 0 ? pool + op.Str2 : null;
                            var size = new Vector2(op.C * s, op.D * s);
                            if (op.Flag == 0)
                                ImGuiNative.igPlotLines_FloatPtr(str, values, op.I1, 0, overlay, op.A, op.B, size, sizeof(float));
                            else
                                ImGuiNative.igPlotHistogram_FloatPtr(str, values, op.I1, 0, overlay, op.A, op.B, size, sizeof(float));
                            break;
                        }
                        case ScriptOp.PushStyleVar:
                        {
                            float k = DisplayListParser.StyleVarScales(op.Aux) ? s : 1f;
                            if (op.Flag != 0) ImGuiNative.igPushStyleVar_Vec2((ImGuiStyleVar)op.Aux, new Vector2(op.A * k, op.B * k));
                            else ImGuiNative.igPushStyleVar_Float((ImGuiStyleVar)op.Aux, op.A * k);
                            sc.Vars++;
                            break;
                        }
                        case ScriptOp.PopStyleVar:
                        {
                            int count = Math.Min((int)op.Aux, sc.Vars);
                            if (count > 0)
                            {
                                sc.Vars -= count;
                                ImGuiNative.igPopStyleVar(count);
                            }
                            break;
                        }
                        case ScriptOp.PushFont:
                            ImGuiNative.igPushFont(ImGuiFonts.Get(ScriptFonts[op.Aux]).NativePtr);
                            sc.Fonts++;
                            break;
                        case ScriptOp.PopFont:
                            for (int k = Math.Min((int)op.Aux, sc.Fonts); k > 0; k--)
                            {
                                sc.Fonts--;
                                ImGuiNative.igPopFont();
                            }
                            break;
                        case ScriptOp.SetNextItemWidth:
                            ImGuiNative.igSetNextItemWidth(op.A * s);
                            break;

                        // ── Op level 3: blocks ────────────────────────────
                        case ScriptOp.Disabled:
                            ImGuiNative.igBeginDisabled(op.Flag);
                            if (open < Scopes.Length) Scopes[open++] = new Scope { Kind = ScopeDisabled, End = op.EndIndex };
                            else
                            {
                                ImGuiNative.igEndDisabled();
                                next = op.EndIndex;
                            }
                            break;
                        case ScriptOp.Canvas:
                        {
                            Vector2 origin;
                            ImGuiNative.igGetCursorScreenPos(&origin);
                            var size = new Vector2(op.A * s, op.B * s);
                            ImGuiNative.igDummy(size);   // the canvas takes its room in the layout
                            if (op.Key != 0 && op.Flag != 0) ReportCanvas(w, ref op, origin, s, frame);   // op level 4
                            next = op.EndIndex;
                            ImDrawList* dl = ImGuiNative.igGetWindowDrawList();
                            if (dl == null || op.EndIndex == i + 1) break;
                            // Op level 5: the shapes go through the walker; the canvas's animations move what is
                            // in it about its centre (the clip stays the canvas's rectangle).
                            var x = new Xform { O = origin, F = s, K = 1f, Alpha = 1f, FrameMin = Vector2.Zero, FrameMax = new Vector2(op.A, op.B) };
                            if (op.AnimCount > 0) ApplyFx(ref x, new Vector2(op.A, op.B) * 0.5f, EvalAnims(list, ref op));
                            ImGuiNative.ImDrawList_PushClipRect(dl, origin, origin + size, 1);
                            try { DrawCanvasOps(dl, ops, i + 1, op.EndIndex, in x, 0, ref visited, budget, ref over); }
                            finally { ImGuiNative.ImDrawList_PopClipRect(dl); }
                            break;
                        }

                        // ── Op level 5: drawing on an item, input, drag and drop ──
                        case ScriptOp.InvisibleButton:
                            if (ImGuiNative.igInvisibleButton(str, new Vector2(op.A * s, op.B * s), (ImGuiButtonFlags)op.Flags) != 0)
                                w.NoteInput(events.Click(w.Hash, op.Key), frame);
                            break;
                        case ScriptOp.ItemOverlay:
                        {
                            next = op.EndIndex;
                            if (op.EndIndex == i + 1 || ImGuiNative.igIsItemVisible() == 0) break;   // nothing to draw, or scrolled away
                            Vector2 min, max;
                            ImGuiNative.igGetItemRectMin(&min);
                            ImGuiNative.igGetItemRectMax(&max);
                            if (op.Aux == 1 && _deferredCount < MaxDeferred)
                            {
                                // Front: over everything in this window, drawn just before it ends.
                                DeferredOverlays[_deferredCount++] = new Deferred { Op = i, Min = min, Max = max };
                                break;
                            }
                            DrawOverlay(ops, i, min, max, ref visited, budget, ref over);
                            break;
                        }
                        case ScriptOp.DragSource:
                        {
                            // An item without an ID (an image, a canvas) gets ImGui's ID from its rectangle.
                            var flags = (ImGuiDragDropFlags)op.Flags | ImGuiDragDropFlags.SourceAllowNullID;
                            if ((op.Aux & 1) == 0) flags |= ImGuiDragDropFlags.SourceNoPreviewTooltip;
                            byte active = ImGuiNative.igBeginDragDropSource(flags);
                            ReportDrag(w, ref op, active, frame);
                            if (active != 0 && open < Scopes.Length)
                                Scopes[open++] = new Scope { Kind = ScopeDragSource, End = op.EndIndex, Key = op.Key, DeferBase = _deferredCount };
                            else
                            {
                                if (active != 0) ImGuiNative.igEndDragDropSource();   // EndDragDropSource only after a true Begin
                                next = op.EndIndex;
                            }
                            break;
                        }
                        case ScriptOp.DragPayload:
                            if (sc.Kind == ScopeDragSource) SetPayload(w, sc.Key, ref op, pool);
                            break;
                        case ScriptOp.DropTarget:
                            next = op.EndIndex;
                            if (op.Flag == 0) ReplayDropTarget(ops, i, null, ref visited);   // a rectangle target is only ever in a canvas
                            break;
                        case ScriptOp.Table:
                        {
                            byte visible = ImGuiNative.igBeginTable(str, op.I0, (ImGuiTableFlags)op.Flags, new Vector2(op.A * s, op.B * s), op.C * s);
                            if (visible != 0 && open < Scopes.Length)
                                Scopes[open++] = new Scope { Kind = ScopeTable, End = op.EndIndex, Key = op.Key, Op = i };
                            else
                            {
                                if (visible != 0) ImGuiNative.igEndTable();   // EndTable only after a true BeginTable
                                next = op.EndIndex;
                            }
                            break;
                        }
                        case ScriptOp.TableSetupColumn:
                        {
                            // A fixed width is pixels (scaled); a stretch weight isn't.
                            float width = (op.Flags & (uint)ImGuiTableColumnFlags.WidthStretch) != 0 ? op.A : op.A * s;
                            ImGuiNative.igTableSetupColumn(str, (ImGuiTableColumnFlags)op.Flags, width, 0);
                            break;
                        }
                        case ScriptOp.TableHeadersRow:
                            ImGuiNative.igTableHeadersRow();
                            break;
                        case ScriptOp.TableNextRow:
                            ImGuiNative.igTableNextRow(ImGuiTableRowFlags.None, op.A * s);
                            break;
                        case ScriptOp.TableNextColumn:
                            ImGuiNative.igTableNextColumn();
                            break;
                        case ScriptOp.TableSetColumnIndex:
                            ImGuiNative.igTableSetColumnIndex(op.I0);
                            break;
                        case ScriptOp.TabBar:
                        {
                            byte visible = ImGuiNative.igBeginTabBar(str, (ImGuiTabBarFlags)op.Flags);
                            if (visible != 0 && open < Scopes.Length)
                                Scopes[open++] = new Scope { Kind = ScopeTabBar, End = op.EndIndex };
                            else
                            {
                                if (visible != 0) ImGuiNative.igEndTabBar();
                                next = op.EndIndex;
                            }
                            break;
                        }
                        case ScriptOp.TabItem:
                        {
                            // As TreeNode: the selected tab is ImGui's; one just picked (recorded unselected) draws
                            // empty until the next list, which records its content.
                            byte live = ImGuiNative.igBeginTabItem(str, null, (ImGuiTabItemFlags)op.Flags);
                            ReportOpen(w, ref op, live, frame);
                            if (op.Item != 0) ReportItem(w, ref op, frame);   // the tab, before its content
                            if (live != 0 && op.Flag != 0 && open < Scopes.Length)
                                Scopes[open++] = new Scope { Kind = ScopeTabItem, End = op.EndIndex };
                            else
                            {
                                if (live != 0) ImGuiNative.igEndTabItem();
                                next = op.EndIndex;
                            }
                            break;
                        }

                        // ── Op level 4: tooltips ──────────────────────────
                        case ScriptOp.ItemTooltip:
                        {
                            // 0: the item before it, while hovered (BeginItemTooltip); 1: now (BeginTooltip).
                            byte shown = op.Flag == 0 ? ImGuiNative.igBeginItemTooltip() : ImGuiNative.igBeginTooltip();
                            if (shown != 0 && open < Scopes.Length)
                                Scopes[open++] = new Scope { Kind = ScopeTooltip, End = op.EndIndex, DeferBase = _deferredCount };
                            else
                            {
                                if (shown != 0) ImGuiNative.igEndTooltip();   // EndTooltip only after a true Begin
                                next = op.EndIndex;
                            }
                            break;
                        }

                        // ── Op level 4: popups, combos, menus ─────────────
                        case ScriptOp.Popup:
                        {
                            // OpenPopup from the script: once per new request number, right here at the
                            // popup's own ID level (ImGui's rule for OpenPopup).
                            if (op.I0 != 0 && locals.TakePopupRequest(op.Key, (ushort)op.I0, close: false))
                                ImGuiNative.igOpenPopup_Str(str, ImGuiPopupFlags.None);
                            byte shown = (PopupKind)op.Aux switch
                            {
                                PopupKind.ContextItem => ImGuiNative.igBeginPopupContextItem(str, (ImGuiPopupFlags)op.Flags),
                                PopupKind.ContextWindow => ImGuiNative.igBeginPopupContextWindow(str, (ImGuiPopupFlags)op.Flags),
                                PopupKind.Plain => ImGuiNative.igBeginPopup(str, (ImGuiWindowFlags)op.Flags),
                                _ => ImGuiNative.igBeginPopupModal(str, null, (ImGuiWindowFlags)op.Flags),
                            };
                            ReportOpen(w, ref op, shown, frame);
                            // CloseCurrentPopup from the script: the popup closes (it still ends this frame).
                            if (shown != 0 && op.I1 != 0 && locals.TakePopupRequest(op.Key, (ushort)op.I1, close: true))
                                ImGuiNative.igCloseCurrentPopup();
                            if (shown != 0 && open < Scopes.Length)
                                Scopes[open++] = new Scope { Kind = ScopePopup, End = op.EndIndex, DeferBase = _deferredCount };
                            else
                            {
                                if (shown != 0) ImGuiNative.igEndPopup();   // EndPopup only after a true Begin
                                next = op.EndIndex;
                            }
                            break;
                        }
                        case ScriptOp.Combo2:
                        {
                            byte shown = ImGuiNative.igBeginCombo(str, op.Str2 >= 0 ? pool + op.Str2 : null, (ImGuiComboFlags)op.Flags);
                            if (op.Item != 0) ReportItem(w, ref op, frame);   // the combo, before its list
                            if (shown != 0 && open < Scopes.Length)
                                Scopes[open++] = new Scope { Kind = ScopeCombo, End = op.EndIndex, DeferBase = _deferredCount };
                            else
                            {
                                if (shown != 0) ImGuiNative.igEndCombo();
                                next = op.EndIndex;
                            }
                            break;
                        }
                        case ScriptOp.Menu:
                        {
                            byte shown = ImGuiNative.igBeginMenu(str, op.Flag);
                            if (op.Item != 0) ReportItem(w, ref op, frame);   // the menu's entry, before its items
                            if (shown != 0 && open < Scopes.Length)
                                Scopes[open++] = new Scope { Kind = ScopeMenu, End = op.EndIndex, DeferBase = _deferredCount };
                            else
                            {
                                if (shown != 0) ImGuiNative.igEndMenu();
                                next = op.EndIndex;
                            }
                            break;
                        }
                        case ScriptOp.MenuItem:
                            if (ImGuiNative.igMenuItem_Bool(str, op.Str2 >= 0 ? pool + op.Str2 : null, op.Flag, (byte)op.Aux) != 0)
                                w.NoteInput(events.Click(w.Hash, op.Key), frame);
                            break;
                    }
                    // Op level 4: the item's hover and clicks, right after it (a header that opens a
                    // block reported itself before its children).
                    if (op.Item != 0 && op.Code is not (ScriptOp.TreeNode or ScriptOp.TabItem or ScriptOp.Combo2 or ScriptOp.Menu))
                        ReportItem(w, ref op, frame);
                    // Op level 5: the widget's animation pushes end with it.
                    if (fxColors > 0)
                    {
                        sc.Colors -= fxColors;
                        ImGuiNative.igPopStyleColor(fxColors);
                    }
                    if (fxVars > 0)
                    {
                        sc.Vars -= fxVars;
                        ImGuiNative.igPopStyleVar(fxVars);
                    }
                    i = next;
                }
            }
            finally
            {
                // Normal end: nothing is open. Over budget or an exception: close every open scope
                // (colours, IDs, TreePop, EndChild) so ImGui's stacks stay balanced; front overlays
                // still waiting are dropped, not drawn.
                _unwinding = open > 0;
                while (open > 0)
                {
                    open--;
                    CloseScope(ref Scopes[open]);
                }
                _unwinding = false;
                _deferredCount = 0;
                _replayPool = null;
            }
        }
        return visited;
    }

    /// <summary>The missing-icon placeholder's fill (a dim grey square).</summary>
    private static readonly Vector4 PlaceholderFill = new(0.5f, 0.5f, 0.5f, 0.35f);

    /// <summary>0xAABBGGRR as ImGui's Vector4 colour.</summary>
    private static Vector4 Rgba(uint c) =>
        new((c & 0xFF) / 255f, ((c >> 8) & 0xFF) / 255f, ((c >> 16) & 0xFF) / 255f, (c >> 24) / 255f);

    /// <summary>The font atlas's white pixel: a plain-colour "image" that needs no texture of its own.</summary>
    private static void WhitePixel(out IntPtr texture, out Vector2 uv)
    {
        ImFontAtlas* atlas = ImGuiNative.igGetIO()->Fonts;
        texture = atlas->TexID;
        uv = atlas->TexUvWhitePixel;
    }

    /// <summary>An icon that isn't ready, is missing or didn't decode: a dim square of the same size (and border).</summary>
    private static void Placeholder(Vector2 size, Vector4 border)
    {
        WhitePixel(out IntPtr white, out Vector2 uv);
        ImGuiNative.igImage(white, size, uv, uv, PlaceholderFill, border);
    }

    private static void CloseScope(ref Scope sc)
    {
        // Op level 5: a window's front overlays, just before it ends (its draw list is still the current
        // one), over everything in it; an unwind drops them.
        if (sc.Kind is ScopeRoot or ScopeChild or ScopeTooltip or ScopePopup or ScopeCombo or ScopeMenu or ScopeDragSource
            && _deferredCount > sc.DeferBase)
        {
            int from = sc.DeferBase;
            if (!_unwinding) DrawDeferred(from);
            _deferredCount = from;
        }
        if (sc.Colors > 0)
        {
            int c = sc.Colors;
            sc.Colors = 0;
            ImGuiNative.igPopStyleColor(c);
        }
        if (sc.Vars > 0)
        {
            int v = sc.Vars;
            sc.Vars = 0;
            ImGuiNative.igPopStyleVar(v);
        }
        while (sc.Fonts > 0)
        {
            sc.Fonts--;
            ImGuiNative.igPopFont();
        }
        while (sc.Ids > 0)
        {
            sc.Ids--;
            ImGuiNative.igPopID();
        }
        byte kind = sc.Kind;
        sc.Kind = ScopeRoot;
        switch (kind)
        {
            case ScopeTree: ImGuiNative.igTreePop(); break;
            case ScopeChild: ImGuiNative.igEndChild(); break;
            case ScopeTable:
                ReportSort(sc.Key, sc.Op);
                ImGuiNative.igEndTable();
                break;
            case ScopeTabBar: ImGuiNative.igEndTabBar(); break;
            case ScopeTabItem: ImGuiNative.igEndTabItem(); break;
            case ScopeDisabled: ImGuiNative.igEndDisabled(); break;

            case ScopeTooltip: ImGuiNative.igEndTooltip(); break;
            case ScopePopup: ImGuiNative.igEndPopup(); break;
            case ScopeCombo: ImGuiNative.igEndCombo(); break;
            case ScopeMenu: ImGuiNative.igEndMenu(); break;
            case ScopeDragSource: ImGuiNative.igEndDragDropSource(); break;
        }
    }

    /// <summary>
    /// A canvas just placed (op level 4, BeginCanvas with an id): each click on it (left, right, middle) at
    /// the mouse, in canvas units from its top-left; with CanvasHover, where the mouse is over it whenever
    /// that moves half a unit or more, and once when it leaves.
    /// </summary>
    private static void ReportCanvas(ScriptWindow w, ref ReplayOp op, Vector2 origin, float s, int frame)
    {
        bool hovered = ImGuiNative.igIsItemHovered(ImGuiHoveredFlags.None) != 0;
        bool wasHovered = op.LastOpen != 0;
        if (!hovered && !wasHovered) return;
        Vector2 mouse = ImGuiNative.igGetIO()->MousePos;
        float x = (mouse.X - origin.X) / s, y = (mouse.Y - origin.Y) / s;
        if (!float.IsFinite(x) || !float.IsFinite(y)) return;
        ScriptEventQueue events = w.Owner.Events;
        if (hovered && (op.Flag & DisplayListParser.CanvasClicks) != 0)
        {
            for (int b = 0; b < 3; b++)
                if (ImGuiNative.igIsMouseClicked_Bool((ImGuiMouseButton)b, 0) != 0)
                    w.NoteInput(events.Canvas(w.Hash, op.Key, x, y, (byte)b, true), frame);
        }
        if ((op.Flag & DisplayListParser.CanvasHover) != 0
            && (hovered != wasHovered || (hovered && (MathF.Abs(x - op.E) >= 0.5f || MathF.Abs(y - op.F) >= 0.5f))))
        {
            op.E = x;
            op.F = y;
            w.NoteInput(events.Canvas(w.Hash, op.Key, x, y, ScriptEventType.CanvasHoverOnly, hovered), frame);
        }
        op.LastOpen = hovered ? (byte)1 : (byte)0;
    }

    /// <summary>
    /// The item just drawn (op level 4, IsItemHovered / IsItemClicked): an Item event when its hover
    /// differs from the one last reported for this list (at first, the one the script knows) or it was
    /// clicked this frame (left, right, middle; a double click as its own bit).
    /// </summary>
    private static void ReportItem(ScriptWindow w, ref ReplayOp op, int frame)
    {
        bool hovered = ImGuiNative.igIsItemHovered(ImGuiHoveredFlags.None) != 0;
        byte flags = hovered ? ScriptItemFlags.Hovered : (byte)0;
        if (hovered)
        {
            if (ImGuiNative.igIsMouseClicked_Bool(ImGuiMouseButton.Left, 0) != 0) flags |= ScriptItemFlags.Left;
            if (ImGuiNative.igIsMouseClicked_Bool(ImGuiMouseButton.Right, 0) != 0) flags |= ScriptItemFlags.Right;
            if (ImGuiNative.igIsMouseClicked_Bool(ImGuiMouseButton.Middle, 0) != 0) flags |= ScriptItemFlags.Middle;
            if (ImGuiNative.igIsMouseDoubleClicked_Nil(ImGuiMouseButton.Left) != 0) flags |= ScriptItemFlags.Double;
        }
        bool was = (op.Item & 2) != 0;
        if (hovered == was && (flags & ScriptItemFlags.Clicks) == 0) return;
        op.Item = (byte)((op.Item & 1) | (hovered ? 2 : 0));
        w.NoteInput(w.Owner.Events.ItemState(w.Hash, op.Key, flags), frame);
    }

    /// <summary>
    /// A sortable table whose sort isn't the one the script recorded (the player clicked a header, or
    /// the script doesn't know it yet: a new table, a restarted script): an Int event on its key,
    /// column * 4 + direction (1 ascending, 2 descending; -1 no sort), once per list, as ReportOpen.
    /// Inside the table, before EndTable.
    /// </summary>
    private static void ReportSort(uint key, int opIndex)
    {
        ScriptWindow? w = _replayWindow;
        ReplayOp[]? ops = _replayOps;
        if (w == null || ops == null || (uint)opIndex >= (uint)ops.Length) return;
        ImGuiTableSortSpecs* specs = ImGuiNative.igTableGetSortSpecs();
        if (specs == null) return;
        int v = specs->SpecsCount > 0 && specs->Specs != null
            ? specs->Specs[0].ColumnIndex * 4 + (int)specs->Specs[0].SortDirection
            : -1;
        specs->SpecsDirty = 0;
        ref ReplayOp op = ref ops[opIndex];
        if (v == op.I1) return;
        op.I1 = v;
        w.NoteInput(w.Owner.Events.Int(w.Hash, key, v), _replayFrame);
    }

    // ── Op level 5: the canvas walker ───────────────────────────────────────

    /// <summary>
    /// Draws the canvas ops [<paramref name="from"/>, <paramref name="to"/>) through <paramref name="x"/>:
    /// shapes, text, images, groups (recursively, at most MaxGroupDepth deep, as the parser allows) and
    /// region drop targets. Counts every op into the frame's budget and stops when it runs out.
    /// Used by canvases, item overlays (both layers) and groups.
    /// </summary>
    private static void DrawCanvasOps(ImDrawList* dl, ReplayOp[] ops, int from, int to, in Xform x, int depth,
        ref int visited, int budget, ref bool over)
    {
        DisplayList list = _replayList!;
        byte* pool = _replayPool;
        int end = Math.Min(to, ops.Length);
        for (int j = from; j < end;)
        {
            if (visited >= budget) { over = true; return; }
            visited++;
            ref ReplayOp c = ref ops[j];
            int next = Math.Max(j + 1, c.EndIndex);
            switch (c.Code)
            {
                case ScriptOp.CanvasShape:
                    DrawShape(dl, in x, ref c, pool, list);
                    break;
                case ScriptOp.CanvasText:
                    DrawText(dl, in x, ref c, pool, list);
                    break;
                case ScriptOp.CanvasImage:
                    DrawImage(dl, in x, ref c, list);
                    break;
                case ScriptOp.CanvasGroup:
                {
                    if (depth >= DisplayListParser.MaxGroupDepth || c.EndIndex <= j + 1) break;
                    Xform g = x;
                    g.FrameMin = new Vector2(Math.Min(c.A, c.C), Math.Min(c.B, c.D));
                    g.FrameMax = new Vector2(Math.Max(c.A, c.C), Math.Max(c.B, c.D));
                    if (c.AnimCount > 0) ApplyFx(ref g, (g.FrameMin + g.FrameMax) * 0.5f, EvalAnims(list, ref c));
                    bool clip = c.Flag != 0;
                    if (clip) ImGuiNative.ImDrawList_PushClipRect(dl, g.Map(g.FrameMin.X, g.FrameMin.Y), g.Map(g.FrameMax.X, g.FrameMax.Y), 1);
                    try { DrawCanvasOps(dl, ops, j + 1, c.EndIndex, in g, depth + 1, ref visited, budget, ref over); }
                    finally { if (clip) ImGuiNative.ImDrawList_PopClipRect(dl); }
                    break;
                }
                case ScriptOp.DropTarget:
                    ReplayDropTarget(ops, j, c.Flag == 1 ? (Xform?)x : null, ref visited);
                    break;
            }
            if (over) return;
            j = next;
        }
    }

    /// <summary>
    /// Moves <paramref name="x"/> by an animation: lifted by Dy and scaled by Scale about
    /// <paramref name="pivot"/> (canvas units), faded by Alpha, and (a blend) every colour in it blended.
    /// </summary>
    private static void ApplyFx(ref Xform x, Vector2 pivot, in AnimFx fx)
    {
        float k = fx.Scale;
        x.O += (pivot + new Vector2(0f, fx.Dy)) * x.F - pivot * (x.F * k);
        x.F *= k;
        x.K *= k;
        x.Alpha *= fx.Alpha;
        if (fx.BlendT > 0f)
        {
            x.BlendCol = fx.BlendCol;
            x.BlendT = fx.BlendT;
        }
    }

    /// <summary>A colour (0xAABBGGRR) through a transform's blend and alpha.</summary>
    private static uint Tint(uint c, in Xform x)
    {
        if (x.BlendT > 0f) c = LerpColor(c, x.BlendCol, x.BlendT);
        if (x.Alpha < 1f)
        {
            uint a = (uint)((c >> 24) * Math.Clamp(x.Alpha, 0f, 1f) + 0.5f);
            c = (c & 0x00FFFFFFu) | (a << 24);
        }
        return c;
    }

    private static uint LerpColor(uint a, uint b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        uint r = 0;
        for (int sh = 0; sh < 32; sh += 8)
        {
            float ca = (a >> sh) & 0xFF, cb = (b >> sh) & 0xFF;
            r |= (uint)(ca + (cb - ca) * t + 0.5f) << sh;
        }
        return r;
    }

    /// <summary>A shape's own animations (about <paramref name="pivot"/>), or the transform as it is.</summary>
    private static Xform ShapeXform(in Xform x, ref ReplayOp op, DisplayList list, Vector2 pivot, out AnimFx fx)
    {
        Xform sx = x;
        fx = default;
        fx.Progress = float.NaN;
        if (op.AnimCount > 0)
        {
            fx = EvalAnims(list, ref op);
            ApplyFx(ref sx, pivot, fx);
        }
        return sx;
    }

    /// <summary>One canvas shape through the scope's transform (op level 3; level 5 adds kinds 6..9, corners and frames).</summary>
    private static void DrawShape(ImDrawList* dl, in Xform x, ref ReplayOp op, byte* pool, DisplayList list)
    {
        var kind = (CanvasShapeKind)op.Flag;
        bool rectKind = kind is CanvasShapeKind.Rect or CanvasShapeKind.RectFilled or CanvasShapeKind.RectGradient;
        bool frame = rectKind && (op.Aux & 1) != 0;
        // The shape in canvas units (a frame rectangle: from the frame's corners).
        Vector2 a = frame ? x.FrameMin + new Vector2(op.A, op.B) : new Vector2(op.A, op.B);
        Vector2 b = frame ? x.FrameMax + new Vector2(op.C, op.D) : new Vector2(op.C, op.D);
        Vector2 pivot = kind switch
        {
            CanvasShapeKind.Circle or CanvasShapeKind.CircleFilled or CanvasShapeKind.Arc => a,
            CanvasShapeKind.TriangleFilled => (a + b + new Vector2(op.E, op.F)) / 3f,
            CanvasShapeKind.Polyline or CanvasShapeKind.ConvexFilled => PointsCentre(pool, op.I2, op.Aux),
            _ => (a + b) * 0.5f,
        };
        Xform sx = ShapeXform(in x, ref op, list, pivot, out AnimFx fx);
        uint col = Tint(op.Color, in sx);
        float rounding = BitConverter.Int32BitsToSingle(op.I0) * sx.F;
        float thickness = BitConverter.Int32BitsToSingle(op.I1) * sx.F;
        if (!(thickness > 0f)) thickness = 1f;
        Vector2 p0 = sx.Map(a.X, a.Y), p1 = sx.Map(b.X, b.Y);
        // A progress animation fills a rectangle from its left edge.
        if (rectKind && !float.IsNaN(fx.Progress)) p1.X = p0.X + (p1.X - p0.X) * fx.Progress;
        var corners = (ImDrawFlags)(op.Flags & DisplayListParser.CornerMask);
        switch (kind)
        {
            case CanvasShapeKind.Line:
                ImGuiNative.ImDrawList_AddLine(dl, p0, p1, col, thickness);
                break;
            case CanvasShapeKind.Rect:
                ImGuiNative.ImDrawList_AddRect(dl, p0, p1, col, rounding, corners, thickness);
                break;
            case CanvasShapeKind.RectFilled:
                ImGuiNative.ImDrawList_AddRectFilled(dl, p0, p1, col, rounding, corners);
                break;
            case CanvasShapeKind.RectGradient:
                ImGuiNative.ImDrawList_AddRectFilledMultiColor(dl, p0, p1, col, Tint(op.Color2, in sx), Tint(unchecked((uint)op.I2), in sx), Tint(op.Key, in sx));
                break;
            case CanvasShapeKind.Circle:
                ImGuiNative.ImDrawList_AddCircle(dl, p0, op.C * sx.F, col, 0, thickness);
                break;
            case CanvasShapeKind.CircleFilled:
                ImGuiNative.ImDrawList_AddCircleFilled(dl, p0, op.C * sx.F, col, 0);
                break;
            case CanvasShapeKind.TriangleFilled:
                ImGuiNative.ImDrawList_AddTriangleFilled(dl, p0, p1, sx.Map(op.E, op.F), col);
                break;
            case CanvasShapeKind.Polyline:
            case CanvasShapeKind.ConvexFilled:
            {
                int n = Math.Min((int)op.Aux, PointBuf.Length);
                if (n < 2) break;
                float* src = (float*)(pool + op.I2);
                for (int k = 0; k < n; k++) PointBuf[k] = sx.Map(src[k * 2], src[k * 2 + 1]);
                fixed (Vector2* pts = PointBuf)
                {
                    if (kind == CanvasShapeKind.Polyline)
                        ImGuiNative.ImDrawList_AddPolyline(dl, pts, n, col, (ImDrawFlags)(op.Flags & DisplayListParser.PolylineMask), thickness);
                    else if (n >= 3)
                        ImGuiNative.ImDrawList_AddConvexPolyFilled(dl, pts, n, col);
                }
                break;
            }
            case CanvasShapeKind.Arc:
            {
                float a0 = op.D + fx.Angle, a1 = op.E + fx.Angle;
                if (!float.IsNaN(fx.Progress)) a1 = a0 + (a1 - a0) * fx.Progress;
                ImGuiNative.ImDrawList_PathClear(dl);
                ImGuiNative.ImDrawList_PathArcTo(dl, p0, op.C * sx.F, a0, a1, 0);
                ImGuiNative.ImDrawList_PathStroke(dl, col, ImDrawFlags.None, thickness);
                break;
            }
        }
    }

    /// <summary>The middle of a polygon's points' bounding box (canvas units).</summary>
    private static Vector2 PointsCentre(byte* pool, int offset, int count)
    {
        if (count <= 0) return Vector2.Zero;
        float* p = (float*)(pool + offset);
        Vector2 min = new(p[0], p[1]), max = min;
        for (int k = 1; k < count; k++)
        {
            var v = new Vector2(p[k * 2], p[k * 2 + 1]);
            min = Vector2.Min(min, v);
            max = Vector2.Max(max, v);
        }
        return (min + max) * 0.5f;
    }

    /// <summary>CanvasText through the transform: the window font at the animation's scale, aligned (op level 5).</summary>
    private static void DrawText(ImDrawList* dl, in Xform x, ref ReplayOp op, byte* pool, DisplayList list)
    {
        if (op.Str < 0) return;
        byte* str = pool + op.Str;
        Xform sx = ShapeXform(in x, ref op, list, new Vector2(op.A, op.B), out _);
        Vector2 pos = sx.Map(op.A, op.B);
        if (op.Aux != 0)
        {
            Vector2 size;
            ImGuiNative.igCalcTextSize(&size, str, str + op.StrLen, 0, -1f);
            size *= sx.K;
            if ((op.Aux & DisplayListParser.AlignCenterX) != 0) pos.X -= size.X * 0.5f;
            else if ((op.Aux & DisplayListParser.AlignRight) != 0) pos.X -= size.X;
            if ((op.Aux & DisplayListParser.AlignCenterY) != 0) pos.Y -= size.Y * 0.5f;
            else if ((op.Aux & DisplayListParser.AlignBottom) != 0) pos.Y -= size.Y;
        }
        ImGuiNative.ImDrawList_AddText_FontPtr(dl, ImGuiNative.igGetFont(), ImGuiNative.igGetFontSize() * sx.K, pos, Tint(op.Color, in sx),
            str, str + op.StrLen, 0f, null);
    }

    /// <summary>An icon on a canvas (op level 5): the cached texture, or the dim placeholder until it is ready.</summary>
    private static void DrawImage(ImDrawList* dl, in Xform x, ref ReplayOp op, DisplayList list)
    {
        var a = new Vector2(op.A, op.B);
        var b = new Vector2(op.C, op.D);
        Xform sx = ShapeXform(in x, ref op, list, (a + b) * 0.5f, out _);
        Vector2 p0 = sx.Map(a.X, a.Y), p1 = sx.Map(b.X, b.Y);
        float rounding = op.E * sx.F;
        if (ScriptIcons.TryGet((ScriptIconKind)op.Flag, unchecked((uint)op.I0), out IntPtr tex))
            ImGuiNative.ImDrawList_AddImageRounded(dl, tex, p0, p1, Vector2.Zero, Vector2.One, Tint(op.Color, in sx), rounding, ImDrawFlags.None);
        else
            ImGuiNative.ImDrawList_AddRectFilled(dl, p0, p1, Tint(PlaceholderU32, in sx), rounding, ImDrawFlags.None);
    }

    /// <summary>PlaceholderFill as a draw-list colour.</summary>
    private const uint PlaceholderU32 = 0x59808080;

    // ── Op level 5: overlays on an item ─────────────────────────────────────

    /// <summary>
    /// An item overlay: its canvas ops from the anchor of the item's rectangle (canvas units, scaled),
    /// clipped to the rectangle grown by the overlay's pad (and to the window), on the current window's
    /// draw list. Its animations move it about the item's centre.
    /// </summary>
    private static void DrawOverlay(ReplayOp[] ops, int index, Vector2 min, Vector2 max, ref int visited, int budget, ref bool over)
    {
        ref ReplayOp op = ref ops[index];
        ImDrawList* dl = ImGuiNative.igGetWindowDrawList();
        if (dl == null) return;
        float s = _replayScale;
        int anchor = Math.Min((int)op.Flag, 8);
        Vector2 at = min + (max - min) * new Vector2(anchor % 3 * 0.5f, anchor / 3 * 0.5f);
        var x = new Xform { O = at, F = s, K = 1f, Alpha = 1f, FrameMin = (min - at) / s, FrameMax = (max - at) / s };
        if (op.AnimCount > 0) ApplyFx(ref x, (x.FrameMin + x.FrameMax) * 0.5f, EvalAnims(_replayList!, ref op));
        var pad = new Vector2(op.A * s);
        ImGuiNative.ImDrawList_PushClipRect(dl, min - pad, max + pad, 1);
        try { DrawCanvasOps(dl, ops, index + 1, op.EndIndex, in x, 0, ref visited, budget, ref over); }
        finally { ImGuiNative.ImDrawList_PopClipRect(dl); }
    }

    /// <summary>The front overlays from <paramref name="from"/> on, at their window's end (CloseScope).</summary>
    private static void DrawDeferred(int from)
    {
        ReplayOp[]? ops = _replayOps;
        if (ops == null || _replayList == null || _replayPool == null) return;
        int visited = 0;
        bool over = false;
        for (int k = from; k < _deferredCount && k < MaxDeferred; k++)
        {
            Deferred d = DeferredOverlays[k];
            if ((uint)d.Op >= (uint)ops.Length) continue;
            DrawOverlay(ops, d.Op, d.Min, d.Max, ref visited, int.MaxValue, ref over);
        }
        _frameOps += visited;
    }

    // ── Op level 5: drag and drop ────────────────────────────────────────────

    /// <summary>
    /// SetDragDropPayload inside an active source: the type, and the owner's token, the window's hash, the
    /// source's key and the data, so a drop can say where it came from and ignore anything else. ImGui copies
    /// it (Once: the first frame of the drag).
    /// </summary>
    private static void SetPayload(ScriptWindow w, uint sourceKey, ref ReplayOp op, byte* pool)
    {
        if (op.Str < 0) return;
        int n = op.Str2 >= 0 ? Math.Min(op.Str2Len, DisplayListParser.MaxDragData) : 0;
        Span<byte> buf = DragBuf;
        BinaryPrimitives.WriteUInt32LittleEndian(buf, w.Owner.DragToken);
        BinaryPrimitives.WriteUInt32LittleEndian(buf[4..], w.Hash);
        BinaryPrimitives.WriteUInt32LittleEndian(buf[8..], sourceKey);
        if (n > 0) new ReadOnlySpan<byte>(pool + op.Str2, n).CopyTo(buf[12..]);
        fixed (byte* data = DragBuf)
            ImGuiNative.igSetDragDropPayload(pool + op.Str, data, (uint)(12 + n), ImGuiCond.Once);
    }

    /// <summary>A source's drag started or stopped (as ReportOpen: once per change for this list).</summary>
    private static void ReportDrag(ScriptWindow w, ref ReplayOp op, byte active, int frame)
    {
        byte v = active != 0 ? (byte)1 : (byte)0;
        if (v == op.LastOpen) return;
        op.LastOpen = v;
        w.NoteInput(w.Owner.Events.DragState(w.Hash, op.Key, v != 0), frame);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ImRectNative
    {
        public Vector2 Min, Max;
    }

    private static delegate* unmanaged[Cdecl]<ImRectNative, uint, byte> _beginTargetCustom;
    private static bool _beginTargetCustomBound;

    /// <summary>
    /// BeginDragDropTargetCustom (imgui_internal, not in ImGui.NET), bound from the engine's cimgui by name.
    /// False without the export: a rectangle target is then inert.
    /// </summary>
    private static bool BeginTargetRect(Vector2 min, Vector2 max, uint id)
    {
        if (!_beginTargetCustomBound)
        {
            _beginTargetCustomBound = true;
            IntPtr module = EntryPoint.ImGuiNativeHandle;
            if (module != IntPtr.Zero && NativeLibrary.TryGetExport(module, "igBeginDragDropTargetCustom", out IntPtr fn))
                _beginTargetCustom = (delegate* unmanaged[Cdecl]<ImRectNative, uint, byte>)fn;
        }
        if (_beginTargetCustom == null || !(max.X > min.X) || !(max.Y > min.Y)) return false;
        return _beginTargetCustom(new ImRectNative { Min = min, Max = max }, id == 0 ? 1u : id) != 0;
    }

    /// <summary>
    /// A drop target (op level 5): the item before it (<paramref name="x"/> null) or a rectangle in canvas
    /// units. While a drag of an accepted type hovers it, the engine draws the highlight (the script's
    /// colour, fill and rounding, or ImGui's own); a drop from one of this owner's windows becomes a Drop
    /// event (its position from the target's top-left, logical units; a rectangle: canvas units).
    /// </summary>
    private static void ReplayDropTarget(ReplayOp[] ops, int index, Xform? x, ref int visited)
    {
        ScriptWindow? w = _replayWindow;
        byte* pool = _replayPool;
        if (w == null || pool == null) return;
        ref ReplayOp op = ref ops[index];
        float s = _replayScale;
        Vector2 min, max;
        bool open;
        if (x is Xform t)
        {
            min = t.Map(Math.Min(op.A, op.C), Math.Min(op.B, op.D));
            max = t.Map(Math.Max(op.A, op.C), Math.Max(op.B, op.D));
            open = BeginTargetRect(min, max, ImGuiNative.igGetID_Int(unchecked((int)op.Key)));
        }
        else
        {
            ImGuiNative.igGetItemRectMin(&min);
            ImGuiNative.igGetItemRectMax(&max);
            open = ImGuiNative.igBeginDragDropTarget() != 0;
        }
        if (!open) return;
        try
        {
            bool custom = op.Color != 0 || op.Color2 != 0;
            bool highlighted = false;
            int end = Math.Min(op.EndIndex, ops.Length);
            for (int k = index + 1; k < end; k++)
            {
                ref ReplayOp acc = ref ops[k];
                visited++;
                if (acc.Code != ScriptOp.DropAccept || acc.Str < 0) continue;
                var flags = (ImGuiDragDropFlags)acc.Flags | ImGuiDragDropFlags.AcceptBeforeDelivery;
                if (custom) flags |= ImGuiDragDropFlags.AcceptNoDrawDefaultRect;
                ImGuiPayload* p = ImGuiNative.igAcceptDragDropPayload(pool + acc.Str, flags);
                if (p == null) continue;
                if (custom && p->Preview != 0 && !highlighted)
                {
                    highlighted = true;
                    DrawDropHighlight(ref op, min, max, x is Xform tx ? tx.F : s);
                }
                if (p->Delivery == 0 || p->DataSize < 12 || p->Data == null) continue;
                var data = new ReadOnlySpan<byte>(p->Data, p->DataSize);
                if (BinaryPrimitives.ReadUInt32LittleEndian(data) != w.Owner.DragToken) continue;   // not one of this owner's
                Vector2 mouse = ImGuiNative.igGetIO()->MousePos;
                Vector2 at = x is Xform ux ? ux.Unmap(mouse) : (mouse - min) / s;
                if (!float.IsFinite(at.X) || !float.IsFinite(at.Y)) at = Vector2.Zero;
                w.NoteInput(w.Owner.Events.Drop(w.Hash, op.Key, BinaryPrimitives.ReadUInt32LittleEndian(data[4..]),
                    BinaryPrimitives.ReadUInt32LittleEndian(data[8..]), at.X, at.Y,
                    new ReadOnlySpan<byte>(pool + acc.Str, acc.StrLen), data[12..]), _replayFrame);
            }
        }
        finally
        {
            ImGuiNative.igEndDragDropTarget();
        }
    }

    /// <summary>The script's own drop highlight: a fill and a 2-unit border, rounded, just outside the target.</summary>
    private static void DrawDropHighlight(ref ReplayOp op, Vector2 min, Vector2 max, float f)
    {
        ImDrawList* dl = ImGuiNative.igGetWindowDrawList();
        if (dl == null) return;
        var grow = new Vector2(1.5f * f);
        float rounding = op.E * f;
        if (op.Color2 != 0) ImGuiNative.ImDrawList_AddRectFilled(dl, min - grow, max + grow, op.Color2, rounding, ImDrawFlags.None);
        if (op.Color != 0) ImGuiNative.ImDrawList_AddRect(dl, min - grow, max + grow, op.Color, rounding, ImDrawFlags.None, 2f * f);
    }

    // ── Op level 5: animation ───────────────────────────────────────────────

    /// <summary>
    /// An op's animations this frame, from the time and the window's state for each one's key: a new key, a
    /// different start value or kind (or, for progress, a new target) restarts it at this frame (progress from
    /// the value last shown). With ScriptWindowMotion off each shows its resting or end state.
    /// </summary>
    private static AnimFx EvalAnims(DisplayList list, ref ReplayOp op)
    {
        var fx = new AnimFx { Alpha = 1f, Scale = 1f, Progress = float.NaN, StyleColor = AnimSpec.NoStyleColor };
        AnimSpec[] anims = list.Anims;
        ScriptWindow? w = _replayWindow;
        int first = op.AnimFirst, end = first + op.AnimCount;
        if (w == null || first < 0 || end > anims.Length) return fx;
        int frame = _replayFrame;
        for (int k = first; k < end; k++)
        {
            ref AnimSpec a = ref anims[k];
            ref ScriptLocals.AnimState st = ref w.Locals.Anim(a.Key, frame, out bool isNew);
            bool restart = isNew || st.Start != a.Start || st.Kind != (byte)a.Kind;
            if (a.Kind == AnimKind.Progress && (restart || st.To != a.P1))
            {
                // From the given start; else from where it is (the first time: no animation, it is there).
                st.From = isNew ? (a.P2 >= 0f ? a.P2 : a.P1)
                    : restart && a.P2 >= 0f ? a.P2 : st.Value;
                st.To = a.P1;
                restart = true;
            }
            if (restart)
            {
                st.Begin = _now;
                st.Start = a.Start;
                st.Kind = (byte)a.Kind;
            }
            float t = (float)Math.Max(0.0, _now - st.Begin);
            float T = a.Time > 0f ? a.Time : 1f;
            float wave = 0.5f - 0.5f * MathF.Cos(2f * MathF.PI * (t / T));   // 0 at the start, 1 half a period on
            float u = Math.Clamp(t / T, 0f, 1f);
            float ease = 1f - (1f - u) * (1f - u) * (1f - u);                  // cubic ease out
            switch (a.Kind)
            {
                case AnimKind.Pulse:
                    if (!_motion) break;
                    fx.Alpha *= 1f - (1f - a.P1) * wave;
                    fx.Scale *= 1f + a.P2 * wave;
                    break;
                case AnimKind.Lift:
                    if (_motion) fx.Dy -= a.P1 * wave;
                    break;
                case AnimKind.FadeIn:
                {
                    float e = _motion ? ease : 1f;
                    fx.Alpha *= a.P1 + (1f - a.P1) * e;
                    fx.Scale *= a.P2 + (1f - a.P2) * e;
                    break;
                }
                case AnimKind.Spin:
                    if (_motion) fx.Angle += a.P1 * 2f * MathF.PI * (t / T - MathF.Floor(t / T));
                    break;
                case AnimKind.Progress:
                    st.Value = _motion ? st.From + (st.To - st.From) * ease : st.To;
                    fx.Progress = Math.Clamp(st.Value, 0f, 1f);
                    break;
                case AnimKind.Blend:
                {
                    bool once = (a.Flags & AnimSpec.BlendOnce) != 0;
                    float amount = once ? (_motion ? ease : 1f) : (_motion ? wave : 0f);
                    fx.BlendCol = a.Color;
                    fx.BlendT = a.P1 * amount;
                    if (a.StyleColor != AnimSpec.NoStyleColor) fx.StyleColor = a.StyleColor;
                    break;
                }
            }
        }
        return fx;
    }

    /// <summary>
    /// A tree node / header whose live state differs from what was last reported for this list
    /// (at first, the recorded state) queues an Open event (coalesced per widget).
    /// </summary>
    private static void ReportOpen(ScriptWindow w, ref ReplayOp op, byte live, int frame)
    {
        byte v = live != 0 ? (byte)1 : (byte)0;
        if (v == op.LastOpen) return;
        op.LastOpen = v;
        w.NoteInput(w.Owner.Events.Open(w.Hash, op.Key, v != 0), frame);
    }

    private static void ReplayInputText(ScriptWindow w, ref ReplayOp op, byte* label, byte* pool, uint ack, int frame)
    {
        int maxLen = op.Aux;
        ScriptLocals.TextLocal t = w.Locals.Text(op.Key, maxLen, frame);
        byte[] buf = t.Buf;
        // No newer local text and not being typed in: show the list's value (copied only when it differs).
        if (!(t.Seq > ack || t.Active))
        {
            t.Seq = 0;
            var value = new ReadOnlySpan<byte>(pool + op.Str2, op.Str2Len);
            int cur = Array.IndexOf(buf, (byte)0);
            if (cur < 0) cur = buf.Length - 1;
            if (!value.SequenceEqual(buf.AsSpan(0, cur)))
            {
                value.CopyTo(buf);
                buf[value.Length] = 0;
            }
        }

        var flags = (ImGuiInputTextFlags)op.Flags;
        byte ret;
        bool edited;
        fixed (byte* b = buf)
        {
            ret = ImGuiNative.igInputText(label, b, (uint)(maxLen + 1), flags, null, null);
            edited = ImGuiNative.igIsItemEdited() != 0;
        }
        t.Active = ImGuiNative.igIsItemActive() != 0;
        if (t.Active) ImGuiTextFocus.NoteActive("text box");   // keys stay out of AC from this frame on

        // EnterReturnsTrue: true = Enter pressed (submitted); edits still send the text, unsubmitted.
        // Otherwise true = edited.
        bool enterMode = (flags & ImGuiInputTextFlags.EnterReturnsTrue) != 0;
        bool submitted = enterMode && ret != 0;
        if (submitted || edited || (!enterMode && ret != 0))
        {
            buf[maxLen] = 0;
            int len = Array.IndexOf(buf, (byte)0);
            uint seq = w.Owner.Events.Text(w.Hash, op.Key, buf.AsSpan(0, len), submitted);
            t.Seq = seq;
            w.NoteInput(seq, frame);
        }
    }
}

/// <summary>
/// A window's local widget values (no snap-back, §2.5). AC thread only. A local value shows
/// while its event seq is newer than the list's AckSeq, or while ImGui reported the item
/// active last frame; otherwise it is dropped and the list's value shows.
/// </summary>
internal sealed class ScriptLocals
{
    private const int PruneAbove = 64;
    private const int StaleFrames = 600;

    public struct Local<T> where T : struct
    {
        public T Value;
        public uint Seq;
        public bool Active;
        public int Frame;
    }

    public sealed class LocalMap<T> where T : struct
    {
        private readonly Dictionary<uint, Local<T>> _map = new();

        public int Count => _map.Count;

        /// <summary>The local value to show instead of the list's, if any (a stale one is dropped).</summary>
        public bool TryGet(uint key, uint ack, out T value)
        {
            value = default;
            if (_map.Count == 0) return false;
            ref Local<T> l = ref CollectionsMarshal.GetValueRefOrNullRef(_map, key);
            if (Unsafe.IsNullRef(ref l)) return false;
            if (l.Seq > ack || l.Active)
            {
                value = l.Value;
                return true;
            }
            _map.Remove(key);
            return false;
        }

        /// <summary>After the widget call: record a change, or the item's active state.</summary>
        public void After(uint key, bool had, bool changed, T value, uint seq, bool active, int frame)
        {
            if (changed)
            {
                _map[key] = new Local<T> { Value = value, Seq = seq, Active = active, Frame = frame };
                return;
            }
            if (had)
            {
                ref Local<T> l = ref CollectionsMarshal.GetValueRefOrNullRef(_map, key);
                if (!Unsafe.IsNullRef(ref l))
                {
                    l.Active = active;
                    l.Frame = frame;
                }
            }
            else if (active)
            {
                // Grabbed without a change yet: hold the shown value while it is held.
                _map[key] = new Local<T> { Value = value, Seq = 0, Active = true, Frame = frame };
            }
        }

        public void Prune(int frame)
        {
            foreach (var kv in _map)
                if (!kv.Value.Active && frame - kv.Value.Frame > StaleFrames)
                    _map.Remove(kv.Key);
        }
    }

    /// <summary>One InputText's pinned buffer (maxLen + 1 bytes) and its local state.</summary>
    public sealed class TextLocal
    {
        public byte[] Buf;
        public int MaxLen;
        public uint Seq;
        public bool Active;
        public int Frame;

        public TextLocal(int maxLen)
        {
            MaxLen = maxLen;
            Buf = GC.AllocateArray<byte>(maxLen + 1, pinned: true);
        }
    }

    /// <summary>
    /// Op level 5: one animation's running state, by its key: when it (re)started, the start value and kind
    /// it started with, and for a progress where it runs from and to and the value last shown.
    /// </summary>
    public struct AnimState
    {
        public double Begin;
        public uint Start;
        public byte Kind;
        public float From, To, Value;
        public int Frame;
    }

    /// <summary>Most animation states a window keeps (past it the ones not drawn in the last frames go).</summary>
    public const int MaxAnimStates = 256;
    private readonly Dictionary<uint, AnimState> _anims = new();

    /// <summary>The state for an animation key (made on first use: <paramref name="isNew"/>). Bounded by MaxAnimStates.</summary>
    public ref AnimState Anim(uint key, int frame, out bool isNew)
    {
        if (_anims.Count >= MaxAnimStates && !_anims.ContainsKey(key))
        {
            foreach (var kv in _anims)
                if (frame - kv.Value.Frame > 2) _anims.Remove(kv.Key);
            if (_anims.Count >= MaxAnimStates) _anims.Clear();
        }
        ref AnimState st = ref CollectionsMarshal.GetValueRefOrAddDefault(_anims, key, out bool exists);
        isNew = !exists;
        st.Frame = frame;
        return ref st;
    }

    public readonly LocalMap<bool> Bools = new();
    public readonly LocalMap<int> Ints = new();
    public readonly LocalMap<float> Floats = new();
    private readonly Dictionary<uint, TextLocal> _texts = new();
    /// <summary>Op level 4: the open and close request numbers last acted on, per popup key.</summary>
    private readonly Dictionary<uint, (ushort Open, ushort Close)> _popupRequests = new();

    /// <summary>
    /// A popup's open (or close) request: true the first time this number is seen for the popup, so a
    /// request carried by several lists acts once. Bounded: past 256 popups the oldest numbers are forgotten.
    /// </summary>
    public bool TakePopupRequest(uint key, ushort request, bool close)
    {
        _popupRequests.TryGetValue(key, out var r);
        if ((close ? r.Close : r.Open) == request) return false;
        if (close) r.Close = request;
        else r.Open = request;
        if (_popupRequests.Count >= 256 && !_popupRequests.ContainsKey(key)) _popupRequests.Clear();
        _popupRequests[key] = r;
        return true;
    }

    /// <summary>
    /// The InputText buffer for a widget, holding at most <paramref name="maxLen"/> bytes of text
    /// (NUL-terminated within maxLen + 1). Allocated when first seen and only ever grown: two
    /// InputTexts sharing a key (a duplicate ID the recorder only warns about) with different
    /// maxLens would otherwise swap a new pinned buffer in for each of them on every frame.
    /// A smaller maxLen cuts the text in place instead.
    /// </summary>
    public TextLocal Text(uint key, int maxLen, int frame)
    {
        if (!_texts.TryGetValue(key, out TextLocal? t))
        {
            t = new TextLocal(maxLen);
            _texts[key] = t;
        }
        else if (t.MaxLen < maxLen)
        {
            var bigger = new TextLocal(maxLen) { Seq = t.Seq, Active = t.Active };
            int len = Array.IndexOf(t.Buf, (byte)0);
            if (len < 0) len = t.MaxLen;
            t.Buf.AsSpan(0, len).CopyTo(bigger.Buf);
            t = bigger;
            _texts[key] = t;
        }
        if (t.MaxLen > maxLen && t.Buf[maxLen] != 0)
        {
            // ImGui copies strlen(buf) bytes into a buffer of the size it's given: the text must fit.
            int len = Array.IndexOf(t.Buf, (byte)0);
            if (len < 0 || len > maxLen)
            {
                len = maxLen;
                while (len > 0 && (t.Buf[len] & 0xC0) == 0x80) len--;   // don't split a character
                t.Buf[len] = 0;
            }
        }
        t.Frame = frame;
        return t;
    }

    /// <summary>On a new list: drop entries for widgets not drawn for a while, once there are many.</summary>
    public void PruneIfLarge(int frame)
    {
        if (Bools.Count > PruneAbove) Bools.Prune(frame);
        if (Ints.Count > PruneAbove) Ints.Prune(frame);
        if (Floats.Count > PruneAbove) Floats.Prune(frame);
        if (_texts.Count > PruneAbove)
            foreach (var kv in _texts)
                if (!kv.Value.Active && frame - kv.Value.Frame > StaleFrames)
                    _texts.Remove(kv.Key);
        if (_anims.Count > PruneAbove)
            foreach (var kv in _anims)
                if (frame - kv.Value.Frame > StaleFrames)
                    _anims.Remove(kv.Key);
    }
}

/// <summary>
/// Phase 0 measurements, AC thread: replay cost per frame (all script windows
/// together) and input -> reaction latency, logged about every 10 s while a
/// script window draws. Lines are written off AC's thread (UiBackgroundWriter).
/// </summary>
internal static class ScriptWindowStats
{
    private const double LogEverySeconds = 10.0;

    // The frame being summed.
    private static int _curFrame = int.MinValue;
    private static long _curTicks;
    private static int _curOps, _curWindows;

    // The current ~10 s period.
    private static long _periodStart;
    private static int _frames, _maxWindows, _maxOps;
    private static long _sumTicks, _maxTicks, _sumOps;
    private static int _reactions, _reactionFramesSum, _reactionFramesMax;
    private static long _reactionTicksSum, _reactionTicksMax;

    public static void Replay(int frame, long ticks, int ops)
    {
        if (frame != _curFrame)
        {
            FlushFrame();
            _curFrame = frame;
        }
        _curTicks += ticks;
        _curOps += ops;
        _curWindows++;

        long now = Stopwatch.GetTimestamp();
        if (_periodStart == 0) _periodStart = now;
        if (now - _periodStart >= (long)(Stopwatch.Frequency * LogEverySeconds))
        {
            LogPeriod(now);
            _periodStart = now;
        }
    }

    public static void Reaction(ScriptWindow w, int frames, long ticks)
    {
        _reactions++;
        _reactionFramesSum += frames;
        _reactionFramesMax = Math.Max(_reactionFramesMax, frames);
        _reactionTicksSum += ticks;
        _reactionTicksMax = Math.Max(_reactionTicksMax, ticks);
        string line = $"ScriptWindows input->reaction: {w.PanelKey} {frames} frame(s), {Ms(ticks):0.0} ms";
        UiBackgroundWriter.Enqueue("script window latency", () => RynthLog.UI(line));
    }

    private static void FlushFrame()
    {
        if (_curWindows == 0) return;
        _frames++;
        _sumTicks += _curTicks;
        _maxTicks = Math.Max(_maxTicks, _curTicks);
        _sumOps += _curOps;
        _maxOps = Math.Max(_maxOps, _curOps);
        _maxWindows = Math.Max(_maxWindows, _curWindows);
        _curTicks = 0;
        _curOps = 0;
        _curWindows = 0;
    }

    private static void LogPeriod(long now)
    {
        FlushFrame();
        if (_frames > 0)
        {
            double seconds = (now - _periodStart) / (double)Stopwatch.Frequency;
            double avgUs = Ms(_sumTicks) * 1000.0 / _frames;
            double maxUs = Ms(_maxTicks) * 1000.0;
            double avgOps = _sumOps / (double)_frames;
            double usPerOp = _sumOps > 0 ? Ms(_sumTicks) * 1000.0 / _sumOps : 0;
            string reaction = _reactions == 0 ? "none"
                : $"n={_reactions} avg={_reactionFramesSum / (double)_reactions:0.0} frames/{Ms(_reactionTicksSum) / _reactions:0.0} ms max={_reactionFramesMax} frames/{Ms(_reactionTicksMax):0.0} ms";
            string line = $"ScriptWindows replay: {seconds:0.0}s frames={_frames} windows<={_maxWindows} ops/frame avg={avgOps:0} max={_maxOps} "
                + $"us/frame avg={avgUs:0.0} max={maxUs:0.0} us/op={usPerOp:0.000} | input->reaction {reaction}";
            UiBackgroundWriter.Enqueue("script window stats", () => RynthLog.UI(line));
        }
        _frames = _maxWindows = _maxOps = 0;
        _sumTicks = _maxTicks = _sumOps = 0;
        _reactions = _reactionFramesSum = _reactionFramesMax = 0;
        _reactionTicksSum = _reactionTicksMax = 0;
    }

    private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
}
