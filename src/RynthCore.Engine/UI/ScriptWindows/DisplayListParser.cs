// ============================================================================
//  RynthCore.Engine - UI/ScriptWindows/DisplayListParser.cs
//  Script windows (API v71): validates a UiSubmit buffer and turns each window
//  body into an immutable DisplayList the replay walks every frame.
//  Design: RynthSuite Docs/RYNTHLUA_WINDOWS_DESIGN.md §4.2 (format 1), §6.3.
//
//  Runs on the plugin pump thread inside UiSubmit. It reads the plugin's
//  buffer only during the call and copies everything it keeps: strings go
//  into one pinned, NUL-terminated UTF-8 pool per list, so the replay hands
//  cimgui byte pointers with no per-frame encoding or allocation.
//
//  Format 1 ops (Phase 1 MVP):
//    0x01 Text  0x02 TextColored  0x03 TextWrapped  0x04 TextDisabled
//    0x05 BulletText  0x06 SeparatorText  0x07 LabelText
//    0x10 Separator  0x11 SameLine  0x12 NewLine  0x13 Spacing  0x14 Dummy
//    0x15 Indent  0x16 Unindent
//    0x20 Button  0x21 Checkbox  0x22 SliderInt  0x23 SliderFloat
//    0x24 InputText  0x25 Combo  0x26 Selectable  0x27 ProgressBar
//  Op level 2 (2026-09-30, still format 1: older engines skip these ops):
//    0x28 Image  0x29 ImageButton  0x2A InputInt  0x2B InputFloat
//    0x2C DragInt  0x2D DragFloat
//    0x30 PushID  0x31 PopID  0x32 PushStyleColor  0x33 PopStyleColor
//    0x38 SetItemTooltip
//    0x40 Child (block)  0x41 CollapsingHeader (plain op)  0x42 TreeNode (block)
//    0x00 End (root body only)
//  Op level 3 (2026-11-25, still format 1; RynthSuite RYNTHLUA_WINDOWS_DESIGN.md §10):
//    0x2E RadioButton  0x2F Plot (lines / histogram)
//    0x34 PushStyleVar  0x35 PopStyleVar  0x36 PushFont  0x37 PopFont  0x39 SetNextItemWidth
//    0x43 Disabled (block)  0x44 Canvas (block: CanvasShape / CanvasText only)
//    0x50 Table (block: TableSetupColumn first, then rows)  0x51 TableSetupColumn  0x52 TableHeadersRow
//    0x53 TableNextRow  0x54 TableNextColumn  0x55 TableSetColumnIndex
//    0x56 TabBar (block: TabItem only)  0x57 TabItem (block)  0x58 CanvasShape  0x59 CanvasText
//  Op level 4 (2026-11-26, still format 1; RYNTHLUA_WINDOWS_DESIGN.md §11):
//    0x45 ItemTooltip (block: display ops only)
//    0x46 Popup (block: context item / context window / plain / modal)
//    0x49 Combo2 (block: BeginCombo's content)  0x4A Menu (block: only in a popup, combo or menu)
//    0x4B MenuItem
//    op header flag bit1 (OpWantsItem): report the item's hover and clicks (EvItem); bit2: the hover the
//    script knows, so only a change is reported
//  Op level 5 (2026-11-26, still format 1; RYNTHLUA_WINDOWS_DESIGN.md §12):
//    0x3A InvisibleButton  0x47 ItemOverlay (block: canvas ops drawn on the item before it)
//    0x48 DragSource (block: one DragPayload, then the preview)  0x4C DragPayload
//    0x4D DropTarget (block: DropAccept only)  0x4E DropAccept
//    0x4F Animate (folded into DisplayList.Anims, attached to the next op of its scope)
//    0x5A CanvasImage  0x5B CanvasGroup (block: canvas ops, optionally clipped)
//    CanvasShape kinds 6 gradient, 7 polyline, 8 convex fill, 9 arc; rect corner flags and frame
//    rectangles; CanvasText alignment (trailing fields an older engine ignores)
//  An op that only belongs in one kind of block (a table's rows, a tab bar's items, a canvas's
//  shapes) is dropped anywhere else, and a block of that kind keeps nothing else, so the replay
//  never makes a call ImGui would assert on (TableNextRow outside a table, a widget before a
//  table's first cell, a TableSetupColumn after its first row or past its column count).
//  An op this engine doesn't know is skipped by its PayloadLength (and its
//  block), so newer recorders still draw what this engine can. A known op
//  that carries a block it can't have, or a block op without one, refuses the
//  list. Every flag field is masked to a whitelist, every f32 must be finite,
//  and no script text can reach cimgui as a format string (LabelText's text
//  is stored with '%' doubled; slider, drag and InputFloat formats are
//  validated). Icons are ids the engine resolves (ScriptIcons), never pointers.
// ============================================================================

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Numerics;
using System.Text;
using System.Text.Unicode;
using ImGuiNET;

namespace RynthCore.Engine.UI.ScriptWindows;

internal enum ScriptOp : byte
{
    End = 0x00,
    Text = 0x01,
    TextColored = 0x02,
    TextWrapped = 0x03,
    TextDisabled = 0x04,
    BulletText = 0x05,
    SeparatorText = 0x06,
    LabelText = 0x07,
    Separator = 0x10,
    SameLine = 0x11,
    NewLine = 0x12,
    Spacing = 0x13,
    Dummy = 0x14,
    Indent = 0x15,
    Unindent = 0x16,
    Button = 0x20,
    Checkbox = 0x21,
    SliderInt = 0x22,
    SliderFloat = 0x23,
    InputText = 0x24,
    Combo = 0x25,
    Selectable = 0x26,
    ProgressBar = 0x27,
    Image = 0x28,
    ImageButton = 0x29,
    InputInt = 0x2A,
    InputFloat = 0x2B,
    DragInt = 0x2C,
    DragFloat = 0x2D,
    PushID = 0x30,
    PopID = 0x31,
    PushStyleColor = 0x32,
    PopStyleColor = 0x33,
    SetItemTooltip = 0x38,
    Child = 0x40,
    CollapsingHeader = 0x41,
    TreeNode = 0x42,
    // Op level 3
    RadioButton = 0x2E,
    Plot = 0x2F,
    PushStyleVar = 0x34,
    PopStyleVar = 0x35,
    PushFont = 0x36,
    PopFont = 0x37,
    SetNextItemWidth = 0x39,
    Disabled = 0x43,
    Canvas = 0x44,
    Table = 0x50,
    TableSetupColumn = 0x51,
    TableHeadersRow = 0x52,
    TableNextRow = 0x53,
    TableNextColumn = 0x54,
    TableSetColumnIndex = 0x55,
    TabBar = 0x56,
    TabItem = 0x57,
    CanvasShape = 0x58,
    CanvasText = 0x59,
    // Op level 4
    ItemTooltip = 0x45,
    Popup = 0x46,
    Combo2 = 0x49,
    Menu = 0x4A,
    MenuItem = 0x4B,
    /// <summary>Only in a world list (WindowFlags.World): a label in the 3D world (ScriptWorldLabels).</summary>
    WorldLabel = 0x60,
    // Op level 5
    InvisibleButton = 0x3A,
    ItemOverlay = 0x47,
    DragSource = 0x48,
    DragPayload = 0x4C,
    DropTarget = 0x4D,
    DropAccept = 0x4E,
    /// <summary>Never in a parsed list: folded into DisplayList.Anims and attached to the op after it.</summary>
    Animate = 0x4F,
    CanvasImage = 0x5A,
    CanvasGroup = 0x5B,
}

/// <summary>An Animate op's kind (op level 5).</summary>
internal enum AnimKind : byte
{
    Pulse = 0, Lift = 1, FadeIn = 2, Spin = 3, Progress = 4, Blend = 5,
}

/// <summary>
/// One animation (op level 5), immutable in its list. The engine evaluates it every frame from the time
/// and the window's animation state for <see cref="Key"/> (ScriptLocals.Anims).
///   Pulse    Time period; P1 the lowest alpha (1 = no fade); P2 the scale amplitude (0 = none).
///   Lift     Time period; P1 the height (canvas units).
///   FadeIn   Time duration; P1 the starting alpha; P2 the starting scale.
///   Spin     Time seconds a turn; P1 the direction (1 clockwise, -1 counter-clockwise).
///   Progress Time duration; P1 the target (0..1); P2 where it starts (less than 0: where it is now).
///   Blend    Time period (or the duration with BlendOnce); P1 the strength (0..1); Color the colour;
///            StyleColor the ImGuiCol it blends on a widget (0xFFFF: none).
/// </summary>
internal struct AnimSpec
{
    public uint Key;
    public uint Start;
    public AnimKind Kind;
    public byte Flags;
    public ushort StyleColor;
    public float Time, P1, P2;
    public uint Color;

    /// <summary>Flags bit0: a blend runs once (to the colour) instead of looping.</summary>
    public const byte BlendOnce = 1;
    public const ushort NoStyleColor = 0xFFFF;
}

/// <summary>A Popup op's kind (op level 4): which ImGui Begin opens it.</summary>
internal enum PopupKind : byte
{
    /// <summary>BeginPopupContextItem: right-click (by default) the item before it.</summary>
    ContextItem = 0,
    /// <summary>BeginPopupContextWindow: right-click the window.</summary>
    ContextWindow = 1,
    /// <summary>BeginPopup: opened from code (OpenPopup).</summary>
    Plain = 2,
    /// <summary>BeginPopupModal: opened from code, blocks the other windows until closed.</summary>
    Modal = 3,
}

/// <summary>The kind of block a scope is: what may be in it (op level 3).</summary>
internal enum ScriptScope : byte
{
    Root, Child, Tree, Table, TabBar, TabItem, Disabled, Canvas,
    // Op level 4
    Tooltip, Popup, Combo, Menu,
    /// <summary>A world list's body: WorldLabel ops only.</summary>
    World,
    // Op level 5: an overlay and a group hold canvas ops (as a canvas does); a drag source its payload and
    // preview; a drop target its accepts.
    Overlay, Group, DragSource, DropTarget,
}

/// <summary>A CanvasShape op's shape (its Flag).</summary>
internal enum CanvasShapeKind : byte
{
    Line = 0, Rect = 1, RectFilled = 2, Circle = 3, CircleFilled = 4, TriangleFilled = 5,
    // Op level 5 (an older engine drops these kinds)
    RectGradient = 6, Polyline = 7, ConvexFilled = 8, Arc = 9,
}

/// <summary>The fonts PushFont names (op level 3): the engine's baked faces, by a fixed number.</summary>
internal enum ScriptFont : byte
{
    Small = 0, Normal = 1, Medium = 2, Large = 3, Bold = 4, BoldLarge = 5, Mono = 6, Narrow = 7, NarrowBold = 8, Huge = 9,
    Count = 10,
}

/// <summary>What an Image / ImageButton op's id is (op level 2).</summary>
internal enum ScriptIconKind : byte
{
    /// <summary>An icon (0x06 texture) id; below 0x06000000, 0x06000000 is added (UtilityBelt's rule).</summary>
    Icon = 0,
    /// <summary>An object id: the item's icon with its underlay and overlay.</summary>
    Object = 1,
    /// <summary>A spell id: the spell's icon.</summary>
    Spell = 2,
    /// <summary>A kind this engine doesn't know: drawn as the missing-icon placeholder.</summary>
    Unknown = 0xFF,
}

/// <summary>
/// One validated op, ready to replay. Strings are offsets into the list's pool (-1 = none).
/// Field use per op (see <see cref="DisplayListParser"/>):
///   Str/StrLen   the text, label, PushID string, tooltip or child id.
///   Str2/Str2Len LabelText's escaped text, a slider's format, InputText's value,
///                Combo's NUL-separated items, ProgressBar's overlay.
///   Flag         Button small; Checkbox value; Selectable selected; Child border;
///                CollapsingHeader/TreeNode recordedOpen; PushID kind; Image/ImageButton
///                icon kind (ScriptIconKind).
///   Aux          PushStyleColor ImGuiCol; PopStyleColor count; InputText maxLen; Combo count.
///   Flags        the op's masked ImGui flags.
///   Color        TextColored / PushStyleColor colour (0xAABBGGRR); Image tint;
///                ImageButton background.
///   Color2       Image border; ImageButton tint.
///   I0..I2       SliderInt v/min/max; Combo index; PushID integer; InputInt v/step/stepFast;
///                DragInt v/min/max; Image/ImageButton id (I0, as u32).
///   A..F         sizes and offsets (logical, UI scale 1); SliderFloat v/min/max;
///                ProgressBar fraction (A) and size (B, C); Image size (A, B), uv0 (C, D)
///                and uv1 (E, F); InputFloat v/step/stepFast; DragFloat v/min/max (A..C);
///                DragInt/DragFloat speed (D).
///   EndIndex     the index just past the op (a block op: past its last child).
/// Op level 3:
///   RadioButton  Key, Str label, Flag active.
///   Plot         Flag kind (0 lines, 1 histogram), Str label, Str2 overlay (-1 none), A/B scale min/max
///                (float.MaxValue = automatic), C/D size, I0 the values' pool offset (f32, 4-aligned), I1 count.
///   PushStyleVar Aux ImGuiStyleVar, Flag 1 = a Vector2 var (A, B), else a float (A). PopStyleVar: Aux count.
///   PushFont     Aux ScriptFont. PopFont: Aux count.   SetNextItemWidth A.
///   Disabled     Flag disabled.   Canvas A/B size; op level 4: Key (0 = none) and Flag (CanvasClicks,
///                CanvasHover); E/F and LastOpen the hover last reported (AC thread).
///   Table        Key, Str id, I0 columns, Flags ImGuiTableFlags, A/B outer size, C inner width,
///                I1 the sort the script knows (column * 4 + direction; -1 none, -2 unknown; the replay
///                updates it when it reports a new one).
///   TableSetupColumn Str label, Flags ImGuiTableColumnFlags, A width or weight.
///   TableNextRow A min height.   TableSetColumnIndex I0.
///   TabBar       Str id, Flags.   TabItem Key, Str label, Flags, Flag (and LastOpen) recorded selected.
///   CanvasShape  Flag CanvasShapeKind, Color, A..F the points (x0, y0, x1, y1, x2, y2; a circle: x, y, r),
///                I0 rounding and I1 thickness (as float bits).
///   CanvasText   A/B position, Color, Str text.
/// Op level 4:
///   ItemTooltip  Flag 0 = the tooltip of the item before it (shown while it is hovered), 1 = shown now.
///   Popup        Aux PopupKind, Key, Str id (a modal's title), Flags (ImGuiPopupFlags for the context kinds,
///                ImGuiWindowFlags otherwise), Flag (and LastOpen) recorded open, I0 open request, I1 close
///                request (0 = none; the replay acts on each new number once).
///   Combo2       Key, Str label, Str2 preview (-1 none), Flags ImGuiComboFlags.
///   Menu         Key, Str label, Flag enabled.
///   MenuItem     Key, Str label, Str2 shortcut (-1 none), Flag selected, Aux enabled.
///   WorldLabel   Flag 0 an object (I0 its id) / 1 a place (I0 its landblock 0xXXYY, A/B/C landblock-local
///                x, y, z), Color, Str text, D metres above the anchor, E the farthest it shows (metres),
///                Aux flags (ScriptWorldLabels.Background, NoZ: a place at the player's height).
///   Item         (an op that can report its state) bit0 report the item's hover and clicks, bit1 the
///                hover last reported (AC thread; starts as the script knows it).
/// Op level 5:
///   CanvasShape  RectGradient: Color top-left, Color2 top-right, I2 bottom-right, Key bottom-left (as u32).
///                Polyline / ConvexFilled: I2 the points' pool offset (f32 pairs, 4-aligned), Aux the count.
///                Arc: A/B centre, C radius, D/E start and end angle (radians). Rect kinds: Flags the
///                ImDrawFlags corners (and a polyline's Closed); Aux bit0 (rect kinds) a frame rectangle:
///                A/B from the frame's top-left, C/D from its bottom-right.
///   CanvasText   Aux the alignment (CanvasTextAlign bits).
///   CanvasImage  Flag icon kind, I0 id, A..D the rectangle, Color tint, E rounding.
///   CanvasGroup  A..D the rectangle (its centre is the pivot an animation scales about), Flag 1 = clip to it.
///   ItemOverlay  Flag anchor (0..8), Aux layer (0 item, 1 front), A pad.
///   InvisibleButton Key, Str id, A/B size, Flags ImGuiButtonFlags (mouse buttons).
///   DragSource   Key, Flags ImGuiDragDropFlags, Flag (and LastOpen) recorded dragging, Aux bit0 it has a preview.
///   DragPayload  Str type, Str2 data (-1 none).
///   DropTarget   Key, Flag kind (0 the item before it, 1 a rectangle A..D in canvas units), Color highlight
///                (0 = ImGui's), Color2 fill, E rounding.
///   DropAccept   Str type, Flags ImGuiDragDropFlags.
///   AnimFirst/AnimCount  the op's animations in DisplayList.Anims (count 0: none).
/// </summary>
internal struct ReplayOp
{
    public ScriptOp Code;
    public byte Flag;
    /// <summary>AC thread only: the open state last reported for this list (CollapsingHeader, TreeNode).</summary>
    public byte LastOpen;
    public ushort Aux;
    public int Str;
    public int StrLen;
    public int Str2;
    public int Str2Len;
    public uint Key;
    public uint Flags;
    public uint Color;
    public uint Color2;
    public int I0, I1, I2;
    public float A, B, C, D, E, F;
    public int EndIndex;
    /// <summary>Op level 4: bit0 report the item's state (EvItem), bit1 hovered as last reported (AC thread).</summary>
    public byte Item;
    /// <summary>Op level 5: the op's animations, DisplayList.Anims[AnimFirst .. AnimFirst + AnimCount).</summary>
    public byte AnimCount;
    public short AnimFirst;
}

/// <summary>An immutable parsed window body. Published to AC's thread with Volatile.Write.</summary>
internal sealed class DisplayList
{
    public static readonly DisplayList Empty = new(Array.Empty<ReplayOp>(), 0, GC.AllocateArray<byte>(1, pinned: true), 0, 0);

    public readonly ReplayOp[] Ops;
    public readonly int OpCount;
    /// <summary>Pinned (pinned-object heap), NUL-terminated UTF-8 strings.</summary>
    public readonly byte[] Pool;
    public readonly uint ListSeq;
    /// <summary>The last event seq the plugin had applied when it recorded this list.</summary>
    public readonly uint AckSeq;
    /// <summary>Op level 5: the animations the ops refer to (ReplayOp.AnimFirst / AnimCount).</summary>
    public readonly AnimSpec[] Anims;

    public DisplayList(ReplayOp[] ops, int opCount, byte[] pool, uint listSeq, uint ackSeq, AnimSpec[]? anims = null)
    {
        Ops = ops;
        OpCount = opCount;
        Pool = pool;
        ListSeq = listSeq;
        AckSeq = ackSeq;
        Anims = anims ?? Array.Empty<AnimSpec>();
    }
}

/// <summary>One window of a submit, validated.</summary>
internal sealed class ParsedWindow
{
    public required string Key;
    public required uint Hash;
    public required string Title;
    public required uint Flags;
    /// <summary>Panel logical units. RequestSize/RequestPos: NaN = none.</summary>
    public Vector2 DefaultSize, MinSize, RequestSize, RequestPos;
    /// <summary>Flags bit10: RequestPos is a FirstUseEver default position, not a request.</summary>
    public bool PosIsDefault;
    /// <summary>The script's error (Flags bit9 HasError), control characters made spaces; null = none.</summary>
    public string? ErrorText;
    public uint ListSeq;
    /// <summary>Null: unchanged since the last submit (no body sent).</summary>
    public DisplayList? List;
    /// <summary>Op level 4: the owner's world list (labels in the 3D world), not a panel.</summary>
    public bool IsWorld => (Flags & WindowFlags.World) != 0;
}

internal static class WindowFlags
{
    public const uint Visible = 1u << 0;
    public const uint ShowInBar = 1u << 1;
    public const uint ChromeNone = 1u << 2;
    public const uint ClickThrough = 1u << 3;
    public const uint NoBackground = 1u << 4;
    public const uint NoScrollbar = 1u << 5;
    public const uint NoScrollWithMouse = 1u << 6;
    /// <summary>Phase 2: parsed, ignored.</summary>
    public const uint AutoSize = 1u << 7;
    /// <summary>Phase 2: parsed, ignored.</summary>
    public const uint NoPopOut = 1u << 8;
    /// <summary>An ErrorText field follows RequestPos; the window draws it above the list.</summary>
    public const uint HasError = 1u << 9;
    /// <summary>RequestPos is a FirstUseEver default position (used only when nothing is saved).</summary>
    public const uint PosIsDefault = 1u << 10;
    /// <summary>
    /// With ShowInBar: the window gets a button of its own on the bar (icon, tooltip = title)
    /// instead of a line in the Scripts menu. For plugin windows; engines before 2026-10-11
    /// mask it off and list the window in the Scripts menu as before.
    /// </summary>
    public const uint BarButton = 1u << 11;
    /// <summary>
    /// Op level 4: not a window but the owner's world list, labels over objects and places drawn in the
    /// 3D world (WorldLabel ops only). One per owner, on top of its windows. Engines before 2026-11-26
    /// mask it off; RynthLua sends one only to an engine at op level 4.
    /// </summary>
    public const uint World = 1u << 12;
    public const uint Known = (1u << 13) - 1;
}

internal static class DisplayListParser
{
    public const uint Magic = 0x31575352;          // 'RSW1'
    public const ushort FormatVersion = 1;
    /// <summary>
    /// The ops this engine replays within format 1 (UiGetInfo OpLevel): 1 = Phase 1; 2 = + Image,
    /// ImageButton, InputInt, InputFloat, DragInt, DragFloat. Older engines report 0 (the field
    /// was reserved) and skip level-2 ops; RynthLua refuses to record them there.
    /// </summary>
    public const ushort OpLevel = 5;
    public const int HeaderSize = 16;
    public const int MaxString = 4096;
    public const int MaxStr8 = 128;
    public const int MaxErrorText = 1024;
    /// <summary>Blocks plus the PushID depth (§6.1).</summary>
    public const int MaxDepth = 32;
    public const int MaxComboItems = 512;
    private const uint BodyUnchanged = 0xFFFFFFFF;
    private const byte OpHasBlock = 1;
    /// <summary>Op level 4: the script asked for the item's state (IsItemHovered / IsItemClicked).</summary>
    private const byte OpWantsItem = 2;
    /// <summary>Op level 4: the script knows the item as hovered (with OpWantsItem).</summary>
    private const byte OpKnownHovered = 4;

    /// <summary>A canvas's reports (op level 4): its clicks; where the mouse is over it.</summary>
    internal const byte CanvasClicks = 1, CanvasHover = 2;

    // What a scope's blocks inherit (op level 4): inside a tooltip (display ops only); inside a popup,
    // combo or menu (where BeginMenu goes; a child window in between ends it).
    internal const byte InTooltip = 1, InMenuHost = 2;

    /// <summary>The ops that can report their item state: keyed widgets and headers (op level 4).</summary>
    internal static bool CanReportItem(ScriptOp c) => c is ScriptOp.Button or ScriptOp.Checkbox or ScriptOp.SliderInt
        or ScriptOp.SliderFloat or ScriptOp.InputText or ScriptOp.Combo or ScriptOp.Selectable or ScriptOp.ImageButton
        or ScriptOp.InputInt or ScriptOp.InputFloat or ScriptOp.DragInt or ScriptOp.DragFloat or ScriptOp.RadioButton
        or ScriptOp.TreeNode or ScriptOp.CollapsingHeader or ScriptOp.TabItem
        or ScriptOp.Combo2 or ScriptOp.Menu or ScriptOp.MenuItem or ScriptOp.InvisibleButton;

    // ── Op level 5 limits ───────────────────────────────────────────────

    /// <summary>Most polygon points (polylines and convex fills together) a window keeps; past it the shapes are dropped.</summary>
    public const int MaxCanvasPoints = 2048;
    /// <summary>Most points one polyline or convex fill has.</summary>
    public const int MaxShapePoints = 64;
    /// <summary>Canvas groups nest at most this deep (in a canvas or an overlay).</summary>
    public const int MaxGroupDepth = 8;
    /// <summary>Most animations a window keeps, and on one op.</summary>
    public const int MaxAnimations = 64, MaxAnimsPerOp = 4;
    /// <summary>A drag payload's type (ImGui keeps 32 characters) and data, in bytes.</summary>
    public const int MaxDragType = 32, MaxDragData = 256;
    /// <summary>Most types one drop target accepts.</summary>
    public const int MaxAcceptTypes = 8;
    /// <summary>How far outside its item an overlay may draw (units).</summary>
    public const float MaxOverlayPad = 64f;
    /// <summary>An animation's period or duration, seconds.</summary>
    public const float MinAnimTime = 0.05f, MaxAnimTime = 600f;

    /// <summary>The ImGuiDragDropFlags a source may set (the engine adds SourceAllowNullID and, without a preview, SourceNoPreviewTooltip).</summary>
    internal const uint DragSourceMask = (uint)(ImGuiDragDropFlags.SourceNoDisableHover | ImGuiDragDropFlags.SourceNoHoldToOpenOthers);
    /// <summary>The ImGuiDragDropFlags an accept may set (the engine adds AcceptBeforeDelivery).</summary>
    internal const uint DropAcceptMask = (uint)(ImGuiDragDropFlags.AcceptNoDrawDefaultRect | ImGuiDragDropFlags.AcceptNoPreviewTooltip);
    /// <summary>ImDrawFlags a rect's corners take (and a polyline's Closed).</summary>
    internal const uint CornerMask = (uint)ImDrawFlags.RoundCornersMask, PolylineMask = (uint)ImDrawFlags.Closed;
    /// <summary>ImGuiButtonFlags an InvisibleButton takes: its mouse buttons.</summary>
    internal const uint InvisibleButtonMask = (uint)ImGuiButtonFlags.MouseButtonMask;

    /// <summary>CanvasText's alignment bits (op level 5).</summary>
    internal const byte AlignCenterX = 1, AlignRight = 2, AlignCenterY = 4, AlignBottom = 8;

    /// <summary>Ops that draw into a canvas, an overlay or a group (op level 5 adds images, groups and region targets).</summary>
    internal static bool IsCanvasOp(ScriptOp c) => c is ScriptOp.CanvasShape or ScriptOp.CanvasText or ScriptOp.CanvasImage or ScriptOp.CanvasGroup;

    /// <summary>Scopes that hold canvas ops: a canvas, an overlay and a group.</summary>
    internal static bool IsCanvasScope(ScriptScope k) => k is ScriptScope.Canvas or ScriptScope.Overlay or ScriptScope.Group;

    /// <summary>
    /// What an animation can be attached to (op level 5): a widget or text (alpha, a style colour, a
    /// ProgressBar's fraction) or drawn content (a canvas, an overlay, a group, a shape, text, an image).
    /// </summary>
    internal static bool IsAnimTarget(ScriptOp c) => c is >= ScriptOp.Text and <= ScriptOp.LabelText
        or >= ScriptOp.Button and <= ScriptOp.Plot or ScriptOp.InvisibleButton or ScriptOp.MenuItem
        or ScriptOp.Canvas or ScriptOp.ItemOverlay or ScriptOp.CanvasShape or ScriptOp.CanvasText
        or ScriptOp.CanvasImage or ScriptOp.CanvasGroup;

    /// <summary>A drag type ImGui takes: 1..32 bytes, none of them NUL, not one of ImGui's own (they start with '_').</summary>
    internal static bool IsValidDragType(ReadOnlySpan<byte> t) =>
        t.Length is > 0 and <= MaxDragType && t[0] != (byte)'_' && t.IndexOf((byte)0) < 0;

    /// <summary>The ImGuiPopupFlags a context popup may have: the mouse button (0 left, 1 right, 2 middle) and two opening rules.</summary>
    private const uint ContextPopupMask = 0x1F | (uint)(ImGuiPopupFlags.NoOpenOverExistingPopup | ImGuiPopupFlags.NoOpenOverItems);

    /// <summary>The window flags a plain popup or a modal may have.</summary>
    private const uint PopupWindowMask = (uint)(ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoMove
        | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.AlwaysAutoResize
        | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.HorizontalScrollbar);

    private const uint ComboMask = (uint)(ImGuiComboFlags.PopupAlignLeft | ImGuiComboFlags.HeightMask | ImGuiComboFlags.NoArrowButton
        | ImGuiComboFlags.NoPreview | ImGuiComboFlags.WidthFitPreview);

    /// <summary>
    /// BeginCombo's flags as ImGui accepts them (it asserts otherwise): one height at most (the smallest
    /// wins), not both NoArrowButton and NoPreview (the preview stays), no WidthFitPreview without a preview.
    /// </summary>
    internal static uint SaneComboFlags(uint f)
    {
        f &= ComboMask;
        uint height = f & (uint)ImGuiComboFlags.HeightMask;
        if (height != 0) f = (f & ~(uint)ImGuiComboFlags.HeightMask) | (height & (~height + 1));
        if ((f & (uint)ImGuiComboFlags.NoArrowButton) != 0) f &= ~(uint)ImGuiComboFlags.NoPreview;
        if ((f & (uint)ImGuiComboFlags.NoPreview) != 0) f &= ~(uint)ImGuiComboFlags.WidthFitPreview;
        return f;
    }

    /// <summary>
    /// What a tooltip may hold (op level 4): text, icons, layout, style, plots, a table, a disabled block and
    /// the canvas. No input (a tooltip takes none), no child window, header, tab, popup or second tooltip.
    /// </summary>
    internal static bool AllowedInTooltip(ScriptOp c) => c is ScriptOp.Text or ScriptOp.TextColored or ScriptOp.TextWrapped
        or ScriptOp.TextDisabled or ScriptOp.BulletText or ScriptOp.SeparatorText or ScriptOp.LabelText
        or ScriptOp.Separator or ScriptOp.SameLine or ScriptOp.NewLine or ScriptOp.Spacing or ScriptOp.Dummy
        or ScriptOp.Indent or ScriptOp.Unindent or ScriptOp.ProgressBar or ScriptOp.Image
        or ScriptOp.PushID or ScriptOp.PopID or ScriptOp.PushStyleColor or ScriptOp.PopStyleColor
        or ScriptOp.PushStyleVar or ScriptOp.PopStyleVar or ScriptOp.PushFont or ScriptOp.PopFont
        or ScriptOp.SetNextItemWidth or ScriptOp.Plot or ScriptOp.Disabled or ScriptOp.Canvas
        or ScriptOp.CanvasShape or ScriptOp.CanvasText or ScriptOp.Table or ScriptOp.TableSetupColumn
        or ScriptOp.TableHeadersRow or ScriptOp.TableNextRow or ScriptOp.TableNextColumn or ScriptOp.TableSetColumnIndex
        // Op level 5: drawing on an item, canvas images and groups, animations
        or ScriptOp.ItemOverlay or ScriptOp.CanvasImage or ScriptOp.CanvasGroup or ScriptOp.Animate;

    // ── Whitelists (ImGui.NET 1.91.6.1) ─────────────────────────────────

    private const uint InputTextMask = (uint)(ImGuiInputTextFlags.CharsDecimal | ImGuiInputTextFlags.CharsHexadecimal
        | ImGuiInputTextFlags.CharsUppercase | ImGuiInputTextFlags.CharsNoBlank | ImGuiInputTextFlags.EnterReturnsTrue
        | ImGuiInputTextFlags.ReadOnly | ImGuiInputTextFlags.Password | ImGuiInputTextFlags.AutoSelectAll);

    private const uint SelectableMask = (uint)(ImGuiSelectableFlags.AllowDoubleClick | ImGuiSelectableFlags.Disabled
        | ImGuiSelectableFlags.AllowOverlap);

    /// <summary>TreeNode / CollapsingHeader. NoTreePushOnOpen is never allowed (the engine owns TreePop).</summary>
    private const uint TreeNodeMask = (uint)(ImGuiTreeNodeFlags.Selected | ImGuiTreeNodeFlags.Framed
        | ImGuiTreeNodeFlags.AllowOverlap | ImGuiTreeNodeFlags.DefaultOpen | ImGuiTreeNodeFlags.OpenOnDoubleClick
        | ImGuiTreeNodeFlags.OpenOnArrow | ImGuiTreeNodeFlags.Leaf | ImGuiTreeNodeFlags.Bullet
        | ImGuiTreeNodeFlags.FramePadding | ImGuiTreeNodeFlags.SpanAvailWidth | ImGuiTreeNodeFlags.SpanFullWidth
        | ImGuiTreeNodeFlags.SpanTextWidth) & ~(uint)ImGuiTreeNodeFlags.NoTreePushOnOpen;

    /// <summary>InputInt / InputFloat (ImGui's InputScalar picks its own character filter).</summary>
    private const uint NumberInputMask = (uint)(ImGuiInputTextFlags.EnterReturnsTrue | ImGuiInputTextFlags.ReadOnly
        | ImGuiInputTextFlags.AutoSelectAll | ImGuiInputTextFlags.ParseEmptyRefVal | ImGuiInputTextFlags.DisplayEmptyRefVal);

    /// <summary>DragInt / DragFloat (ImGuiSliderFlags; AlwaysClamp = ClampOnInput | ClampZeroRange).</summary>
    private const uint DragMask = (uint)(ImGuiSliderFlags.Logarithmic | ImGuiSliderFlags.NoRoundToFormat
        | ImGuiSliderFlags.NoInput | ImGuiSliderFlags.WrapAround | ImGuiSliderFlags.AlwaysClamp);

    /// <summary>Image uv coordinates are clamped to this (the texture repeats or clamps beyond 0..1).</summary>
    private const float UvLimit = 16f;
    /// <summary>Drag speed per pixel of mouse movement, clamped to this either way.</summary>
    private const float DragSpeedLimit = 1_000_000f;

    private const uint ChildWindowMask = (uint)(ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse
        | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.HorizontalScrollbar
        | ImGuiWindowFlags.AlwaysVerticalScrollbar | ImGuiWindowFlags.AlwaysHorizontalScrollbar);

    /// <summary>The style colours a script may push; any other id drops the push (and its pop).</summary>
    public static bool IsAllowedColor(int col) => (ImGuiCol)col switch
    {
        ImGuiCol.Text or ImGuiCol.TextDisabled or ImGuiCol.ChildBg or ImGuiCol.Border or ImGuiCol.FrameBg
            or ImGuiCol.CheckMark or ImGuiCol.SliderGrab or ImGuiCol.Button or ImGuiCol.ButtonHovered
            or ImGuiCol.ButtonActive or ImGuiCol.Header or ImGuiCol.HeaderHovered or ImGuiCol.PlotHistogram => true,
        // Op level 3
        ImGuiCol.FrameBgHovered or ImGuiCol.FrameBgActive or ImGuiCol.SliderGrabActive or ImGuiCol.HeaderActive
            or ImGuiCol.Separator or ImGuiCol.Tab or ImGuiCol.TabHovered or ImGuiCol.TabSelected
            or ImGuiCol.PlotLines or ImGuiCol.PlotLinesHovered or ImGuiCol.PlotHistogramHovered
            or ImGuiCol.TableHeaderBg or ImGuiCol.TableBorderStrong or ImGuiCol.TableBorderLight
            or ImGuiCol.TableRowBg or ImGuiCol.TableRowBgAlt => true,
        // Op level 5: the drop target's highlight
        ImGuiCol.DragDropTarget => true,
        _ => false,
    };

    // ── Op level 3 whitelists ──────────────────────────────────────────

    /// <summary>Most columns a table may have.</summary>
    public const int MaxTableColumns = 32;
    /// <summary>Most values a plot keeps (the last ones).</summary>
    public const int MaxPlotValues = 512;
    /// <summary>Most labels a world list keeps (op level 4); past it they are dropped.</summary>
    public const int MaxWorldLabels = 256;

    private const uint TableMask = (uint)(ImGuiTableFlags.Resizable | ImGuiTableFlags.Reorderable | ImGuiTableFlags.Hideable
        | ImGuiTableFlags.Sortable | ImGuiTableFlags.RowBg | ImGuiTableFlags.Borders | ImGuiTableFlags.NoBordersInBody
        | ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.SizingFixedSame | ImGuiTableFlags.SizingStretchProp
        | ImGuiTableFlags.SizingStretchSame | ImGuiTableFlags.NoHostExtendX | ImGuiTableFlags.NoHostExtendY
        | ImGuiTableFlags.PadOuterX | ImGuiTableFlags.NoPadOuterX | ImGuiTableFlags.NoPadInnerX
        | ImGuiTableFlags.ScrollX | ImGuiTableFlags.ScrollY | ImGuiTableFlags.HighlightHoveredColumn
        | ImGuiTableFlags.SortTristate | ImGuiTableFlags.PreciseWidths);

    private const uint TableColumnMask = (uint)(ImGuiTableColumnFlags.DefaultHide | ImGuiTableColumnFlags.DefaultSort
        | ImGuiTableColumnFlags.WidthStretch | ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.NoResize
        | ImGuiTableColumnFlags.NoReorder | ImGuiTableColumnFlags.NoHide | ImGuiTableColumnFlags.NoClip
        | ImGuiTableColumnFlags.NoSort | ImGuiTableColumnFlags.NoSortAscending | ImGuiTableColumnFlags.NoSortDescending
        | ImGuiTableColumnFlags.NoHeaderLabel | ImGuiTableColumnFlags.NoHeaderWidth | ImGuiTableColumnFlags.PreferSortAscending
        | ImGuiTableColumnFlags.PreferSortDescending);

    private const uint TabBarMask = (uint)(ImGuiTabBarFlags.Reorderable | ImGuiTabBarFlags.TabListPopupButton
        | ImGuiTabBarFlags.NoCloseWithMiddleMouseButton | ImGuiTabBarFlags.NoTabListScrollingButtons | ImGuiTabBarFlags.NoTooltip
        | ImGuiTabBarFlags.DrawSelectedOverline | ImGuiTabBarFlags.FittingPolicyResizeDown | ImGuiTabBarFlags.FittingPolicyScroll);

    /// <summary>No close-button flags: a tab can't be closed (no p_open is passed).</summary>
    private const uint TabItemMask = (uint)(ImGuiTabItemFlags.SetSelected | ImGuiTabItemFlags.NoTooltip
        | ImGuiTabItemFlags.NoReorder | ImGuiTabItemFlags.Leading | ImGuiTabItemFlags.Trailing);

    /// <summary>
    /// The style vars a script may push, and whether each is a Vector2 (else a float); any other
    /// drops the push (and its pop). Values are clamped by <see cref="ClampStyleVar"/>.
    /// </summary>
    public static bool IsAllowedStyleVar(int v, out bool isVec2)
    {
        isVec2 = false;
        switch ((ImGuiStyleVar)v)
        {
            case ImGuiStyleVar.Alpha:
            case ImGuiStyleVar.FrameRounding:
            case ImGuiStyleVar.ChildRounding:
            case ImGuiStyleVar.GrabRounding:
            case ImGuiStyleVar.TabRounding:
            case ImGuiStyleVar.IndentSpacing:
            case ImGuiStyleVar.FrameBorderSize:
                return true;
            case ImGuiStyleVar.FramePadding:
            case ImGuiStyleVar.ItemSpacing:
            case ImGuiStyleVar.ItemInnerSpacing:
            case ImGuiStyleVar.CellPadding:
            case ImGuiStyleVar.SeparatorTextAlign:
            case ImGuiStyleVar.ButtonTextAlign:
                isVec2 = true;
                return true;
            default:
                return false;
        }
    }

    /// <summary>A style var's value within sane bounds: alpha and alignments 0..1, borders 0..4, the rest 0..40 (logical units).</summary>
    internal static float ClampStyleVar(int v, float x) => (ImGuiStyleVar)v switch
    {
        ImGuiStyleVar.Alpha or ImGuiStyleVar.SeparatorTextAlign or ImGuiStyleVar.ButtonTextAlign => Math.Clamp(x, 0f, 1f),
        ImGuiStyleVar.FrameBorderSize => Math.Clamp(x, 0f, 4f),
        _ => Math.Clamp(x, 0f, 40f),
    };

    /// <summary>Is the style var a size the replay multiplies by the UI scale (not alpha, an alignment or a border)?</summary>
    internal static bool StyleVarScales(int v) => (ImGuiStyleVar)v is not (ImGuiStyleVar.Alpha
        or ImGuiStyleVar.SeparatorTextAlign or ImGuiStyleVar.ButtonTextAlign or ImGuiStyleVar.FrameBorderSize);

    // Slider range limits ImGui asserts on (SliderBehavior).
    private const int SliderIntLimit = int.MaxValue / 2;
    private const float SliderFloatLimit = float.MaxValue / 2;

    /// <summary>FNV-1a, the hash both sides use for window keys (and the recorder for widget keys).</summary>
    public static uint Fnv1a(ReadOnlySpan<byte> bytes, uint hash = 2166136261)
    {
        foreach (byte b in bytes)
        {
            hash ^= b;
            hash *= 16777619;
        }
        return hash;
    }

    /// <summary>
    /// Validates a whole submit. Returns 0 with <paramref name="windows"/> set, or
    /// -1 malformed / -3 over a limit / -4 unsupported version, with <paramref name="error"/>.
    /// Nothing is applied on failure.
    /// </summary>
    public static unsafe int Parse(byte* data, int length, float displayMax,
        out uint ackSeq, out List<ParsedWindow> windows, out string error)
    {
        ackSeq = 0;
        windows = new List<ParsedWindow>();
        error = string.Empty;
        if (data == null || length < HeaderSize) { error = "submit shorter than its header"; return -1; }
        if (length > ScriptWindowRegistry.MaxBytesPerSubmit)
        {
            error = $"submit of {length} bytes is over the {ScriptWindowRegistry.MaxBytesPerSubmit}-byte limit";
            return -3;
        }

        var span = new ReadOnlySpan<byte>(data, length);
        if (BinaryPrimitives.ReadUInt32LittleEndian(span) != Magic) { error = "bad magic"; return -1; }
        ushort version = BinaryPrimitives.ReadUInt16LittleEndian(span[4..]);
        if (version == 0 || version > FormatVersion) { error = $"format {version} isn't supported (max {FormatVersion})"; return -4; }
        int windowCount = BinaryPrimitives.ReadUInt16LittleEndian(span[6..]);
        ackSeq = BinaryPrimitives.ReadUInt32LittleEndian(span[8..]);
        uint total = BinaryPrimitives.ReadUInt32LittleEndian(span[12..]);
        if (total != (uint)length) { error = "TotalLength doesn't match the length"; return -1; }
        // The windows, plus one world list (op level 4) on top of them.
        if (windowCount > ScriptWindowRegistry.MaxWindowsPerOwner + 1)
        {
            error = $"{windowCount} windows is over the {ScriptWindowRegistry.MaxWindowsPerOwner}-window limit";
            return -3;
        }

        var r = new Reader(span, HeaderSize);
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var ctx = new BodyContext(displayMax);
        int panels = 0, worlds = 0;
        for (int w = 0; w < windowCount; w++)
        {
            if (!r.Str8(out string key, out ReadOnlySpan<byte> keyBytes) || key.Length == 0)
            { error = $"window {w}: bad key"; return -1; }
            if (!keys.Add(key)) { error = $"window '{key}' appears twice"; return -1; }
            if (!r.Str8(out string title, out _)) { error = $"window '{key}': bad title"; return -1; }
            if (!r.U32(out uint flags)) { error = $"window '{key}': truncated"; return -1; }
            flags &= WindowFlags.Known;
            var pw = new ParsedWindow
            {
                Key = key,
                Hash = Fnv1a(keyBytes),
                Title = title.Length > 0 ? title : key,
                Flags = flags,
                PosIsDefault = (flags & WindowFlags.PosIsDefault) != 0,
            };
            if (pw.IsWorld ? ++worlds > 1 : ++panels > ScriptWindowRegistry.MaxWindowsPerOwner)
            {
                error = pw.IsWorld ? "more than one world list" : $"{panels} windows is over the {ScriptWindowRegistry.MaxWindowsPerOwner}-window limit";
                return pw.IsWorld ? -1 : -3;
            }
            if (!r.Vec2(out pw.DefaultSize, allowNaN: false) || !r.Vec2(out pw.MinSize, allowNaN: false)
                || !r.Vec2(out pw.RequestSize, allowNaN: true) || !r.Vec2(out pw.RequestPos, allowNaN: true))
            { error = $"window '{key}': bad sizes (not finite)"; return -1; }
            pw.DefaultSize = ClampSize(pw.DefaultSize, displayMax);
            pw.MinSize = ClampSize(pw.MinSize, displayMax);
            if (!float.IsNaN(pw.RequestSize.X)) pw.RequestSize = ClampSize(pw.RequestSize, displayMax);
            if (!float.IsNaN(pw.RequestPos.X))
                pw.RequestPos = new Vector2(Math.Clamp(pw.RequestPos.X, -displayMax, displayMax), Math.Clamp(pw.RequestPos.Y, -displayMax, displayMax));
            if ((flags & WindowFlags.HasError) != 0)
            {
                if (!r.U16(out ushort errLen) || errLen > MaxErrorText || !r.Take(errLen, out ReadOnlySpan<byte> errBytes))
                { error = $"window '{key}': bad error text"; return -1; }
                pw.ErrorText = Sanitize(Encoding.UTF8.GetString(errBytes));
            }
            if (!r.U32(out pw.ListSeq) || !r.U32(out uint bodyLength)) { error = $"window '{key}': truncated"; return -1; }
            if (bodyLength != BodyUnchanged)
            {
                if (bodyLength > ScriptWindowRegistry.MaxBytesPerWindow)
                { error = $"window '{key}' is {bodyLength} bytes, over the {ScriptWindowRegistry.MaxBytesPerWindow}-byte limit"; return -3; }
                if (!r.Take((int)bodyLength, out ReadOnlySpan<byte> body)) { error = $"window '{key}': body runs past the end"; return -1; }
                ctx.Reset(key);
                int rc = ParseRoot(body, ctx, pw.IsWorld);
                if (rc != 0) { error = ctx.Error; return rc; }
                pw.List = new DisplayList(ctx.Ops.ToArray(), ctx.Ops.Count, ctx.Pool.ToPinned(), pw.ListSeq, ackSeq,
                    ctx.Anims.Count > 0 ? ctx.Anims.ToArray() : null);
            }
            windows.Add(pw);
        }
        if (r.Pos != span.Length) { error = "bytes after the last window"; return -1; }
        return 0;
    }

    private static Vector2 ClampSize(Vector2 v, float max) =>
        new(Math.Clamp(v.X, 0, max), Math.Clamp(v.Y, 0, max));

    /// <summary>Per-body parse state, reused across the windows of one submit.</summary>
    private sealed class BodyContext
    {
        public readonly float DisplayMax;
        public readonly List<ReplayOp> Ops = new();
        public readonly PoolBuilder Pool = new();
        /// <summary>PushStyleColor stack across scopes: true = a real push, false = a dropped one.</summary>
        public readonly List<bool> Colors = new();
        /// <summary>PushStyleVar and PushFont stacks, the same way (op level 3).</summary>
        public readonly List<bool> Vars = new();
        public readonly List<bool> Fonts = new();
        public string Key = string.Empty;
        public string Error = string.Empty;
        /// <summary>Every op read (known, unknown or dropped), children included.</summary>
        public int OpsRead;
        /// <summary>A world list's labels kept so far (op level 4).</summary>
        public int Labels;
        public int DefaultIntFmt = -1, DefaultIntFmtLen, DefaultFloatFmt = -1, DefaultFloatFmtLen;
        /// <summary>Op level 5: the list's animations; polygon points kept so far; canvas groups open.</summary>
        public readonly List<AnimSpec> Anims = new();
        public int Points;
        public int GroupDepth;

        public BodyContext(float displayMax) => DisplayMax = displayMax;

        public void Reset(string key)
        {
            Ops.Clear();
            Pool.Clear();
            Colors.Clear();
            Vars.Clear();
            Fonts.Clear();
            Anims.Clear();
            Key = key;
            Error = string.Empty;
            OpsRead = 0;
            Labels = 0;
            Points = 0;
            GroupDepth = 0;
            DefaultIntFmt = DefaultFloatFmt = -1;
        }

        /// <summary>Drops the animations from <paramref name="first"/> on (ones whose op never came).</summary>
        public void DropAnims(int first)
        {
            if (first >= 0 && first < Anims.Count) Anims.RemoveRange(first, Anims.Count - first);
        }

        public int Fail(int rc, string message)
        {
            Error = $"window '{Key}': {message}";
            return rc;
        }
    }

    private static int ParseRoot(ReadOnlySpan<byte> body, BodyContext ctx, bool world)
    {
        if (body.Length == 0) return 0;   // empty list
        var r = new Reader(body, 0);
        int rc = ParseScope(ref r, ctx, depth: 0, root: true, world ? ScriptScope.World : ScriptScope.Root, 0, inherit: 0);
        if (rc != 0) return rc;
        if (r.Pos != body.Length) return ctx.Fail(-1, "bytes after End");
        return 0;
    }

    /// <summary>
    /// Parses one scope: the root body (ends with End) or a block's children (end with the block).
    /// <paramref name="depth"/> is the enclosing blocks plus PushIDs still open outside this scope.
    /// <paramref name="kind"/> says what may be in it; <paramref name="columns"/> is a table's column count;
    /// <paramref name="inherit"/> what the enclosing blocks make of it (InTooltip, InMenuHost).
    /// </summary>
    private static int ParseScope(ref Reader r, BodyContext ctx, int depth, bool root, ScriptScope kind, int columns, byte inherit)
    {
        int ids = 0;                        // PushIDs open in this scope
        int colorBase = ctx.Colors.Count;   // this scope's part of the colour stack starts here
        int varBase = ctx.Vars.Count, fontBase = ctx.Fonts.Count;
        int setups = 0;                     // a table's TableSetupColumns so far
        bool cell = false;                  // a table: a row or cell has begun (content may follow)
        // Op level 5: animations waiting for the op after them (ctx.Anims' tail), ones whose op was
        // dropped (removed before anything else is added), a drop target's accepts, a source's payloads.
        int pendingFirst = -1, pendingCount = 0, orphanFirst = -1;
        int accepts = 0, payloads = 0;
        try
        {
            while (true)
            {
                if (orphanFirst >= 0) { ctx.DropAnims(orphanFirst); orphanFirst = -1; }
                if (!root && r.AtEnd) return 0;
                if (!r.U8(out byte code) || !r.U8(out byte opFlags) || !r.U16(out ushort payloadLength))
                    return ctx.Fail(-1, "op header runs past the end");
                if (code == (byte)ScriptOp.End)
                {
                    if (!root) return ctx.Fail(-1, "End inside a block");
                    return 0;
                }
                if (++ctx.OpsRead > ScriptWindowRegistry.MaxOpsPerWindow)
                    return ctx.Fail(-3, $"more than {ScriptWindowRegistry.MaxOpsPerWindow} items");
                if (!r.Take(payloadLength, out ReadOnlySpan<byte> payload))
                    return ctx.Fail(-1, $"op 0x{code:X2} runs past the end");
                bool hasBlock = (opFlags & OpHasBlock) != 0;
                ReadOnlySpan<byte> block = default;
                if (hasBlock)
                {
                    if (!r.U32(out uint blockLength) || blockLength > int.MaxValue || !r.Take((int)blockLength, out block))
                        return ctx.Fail(-1, $"op 0x{code:X2} block runs past the end");
                }

                // What belongs where (op level 3): a tab bar keeps only its items, a canvas only its
                // shapes, a table's row ops only in the table itself, nothing in a table before its
                // first row or cell. The rest is dropped with its block, as an unknown op would be.
                ScriptOp c = (ScriptOp)code;
                // Op level 5: the animations just before this op are its own (if it's kept and can take
                // them); dropped with it otherwise.
                int animFirst = -1, animCount = 0;
                if (c != ScriptOp.Animate && pendingCount > 0)
                {
                    animFirst = orphanFirst = pendingFirst;
                    animCount = pendingCount;
                    pendingCount = 0;
                }
                bool tableOp = c is ScriptOp.TableSetupColumn or ScriptOp.TableHeadersRow or ScriptOp.TableNextRow
                    or ScriptOp.TableNextColumn or ScriptOp.TableSetColumnIndex;
                // A canvas, an overlay or a group holds canvas ops (and their animations and region drop
                // targets) only; canvas ops go nowhere else.
                bool canvasOk = IsCanvasOp(c) || c is ScriptOp.Animate or ScriptOp.DropTarget;
                if (kind == ScriptScope.TabBar ? c != ScriptOp.TabItem : c == ScriptOp.TabItem) continue;
                if (IsCanvasScope(kind) ? !canvasOk : IsCanvasOp(c)) continue;
                if (tableOp && kind != ScriptScope.Table) continue;
                if (kind == ScriptScope.Table && !tableOp && !cell) continue;
                // Op level 5: a drop target holds its accepts only; a payload goes only directly in a source.
                if (kind == ScriptScope.DropTarget ? c != ScriptOp.DropAccept : c == ScriptOp.DropAccept) continue;
                if (c == ScriptOp.DragPayload && kind != ScriptScope.DragSource) continue;
                // Op level 4: a tooltip (and op level 5: a drag preview) holds display ops only, at any depth;
                // a menu goes only in a popup, a combo or another menu.
                if ((inherit & InTooltip) != 0 && !AllowedInTooltip(c) && c != ScriptOp.DragPayload) continue;
                if (c == ScriptOp.Menu && (inherit & InMenuHost) == 0) continue;
                // A world list holds labels only; a label anywhere else is dropped.
                if (kind == ScriptScope.World ? c != ScriptOp.WorldLabel : c == ScriptOp.WorldLabel) continue;

                var op = new ReplayOp { Code = (ScriptOp)code, Str = -1, Str2 = -1 };
                var p = new Reader(payload, 0);
                bool ok;
                bool keep = true;
                bool isBlockOp = false;
                float max = ctx.DisplayMax;
                switch ((ScriptOp)code)
                {
                    case ScriptOp.Text:
                    case ScriptOp.TextWrapped:
                    case ScriptOp.TextDisabled:
                    case ScriptOp.BulletText:
                    case ScriptOp.SeparatorText:
                    case ScriptOp.SetItemTooltip:
                        ok = p.Str(ctx.Pool, out op.Str, out op.StrLen);
                        break;
                    case ScriptOp.TextColored:
                        ok = p.U32(out op.Color) && p.Str(ctx.Pool, out op.Str, out op.StrLen);
                        break;
                    case ScriptOp.LabelText:
                        ok = p.Str(ctx.Pool, out op.Str, out op.StrLen) && p.StrEscaped(ctx.Pool, out op.Str2, out op.Str2Len);
                        break;
                    case ScriptOp.Separator:
                    case ScriptOp.NewLine:
                    case ScriptOp.Spacing:
                        ok = true;
                        break;
                    case ScriptOp.SameLine:
                        ok = p.F32(out op.A) && p.F32(out op.B);
                        op.A = Math.Clamp(op.A, 0f, max);
                        op.B = op.B < 0f ? -1f : Math.Min(op.B, max);
                        break;
                    case ScriptOp.Dummy:
                        ok = p.F32(out op.A) && p.F32(out op.B);
                        op.A = Math.Clamp(op.A, 0f, max);
                        op.B = Math.Clamp(op.B, 0f, max);
                        break;
                    case ScriptOp.Indent:
                    case ScriptOp.Unindent:
                        ok = p.F32(out op.A);
                        op.A = Math.Clamp(op.A, 0f, max);
                        break;
                    case ScriptOp.Button:
                        ok = p.U32(out op.Key) && p.Str(ctx.Pool, out op.Str, out op.StrLen)
                             && p.F32(out op.A) && p.F32(out op.B) && p.U8(out op.Flag);
                        op.A = Math.Clamp(op.A, -max, max);
                        op.B = Math.Clamp(op.B, -max, max);
                        op.Flag = op.Flag != 0 ? (byte)1 : (byte)0;
                        break;
                    case ScriptOp.Checkbox:
                        ok = p.U32(out op.Key) && p.Str(ctx.Pool, out op.Str, out op.StrLen) && p.U8(out op.Flag);
                        op.Flag = op.Flag != 0 ? (byte)1 : (byte)0;
                        break;
                    case ScriptOp.SliderInt:
                        ok = p.U32(out op.Key) && p.Str(ctx.Pool, out op.Str, out op.StrLen)
                             && p.I32(out op.I0) && p.I32(out op.I1) && p.I32(out op.I2)
                             && p.SliderFormat(ctx, isInt: true, out op.Str2, out op.Str2Len);
                        if (ok)
                        {
                            op.I1 = Math.Clamp(op.I1, -SliderIntLimit, SliderIntLimit);
                            op.I2 = Math.Clamp(op.I2, -SliderIntLimit, SliderIntLimit);
                            if (op.I1 > op.I2) (op.I1, op.I2) = (op.I2, op.I1);
                            op.I0 = Math.Clamp(op.I0, op.I1, op.I2);
                        }
                        break;
                    case ScriptOp.SliderFloat:
                        ok = p.U32(out op.Key) && p.Str(ctx.Pool, out op.Str, out op.StrLen)
                             && p.F32(out op.A) && p.F32(out op.B) && p.F32(out op.C)
                             && p.SliderFormat(ctx, isInt: false, out op.Str2, out op.Str2Len);
                        if (ok)
                        {
                            op.B = Math.Clamp(op.B, -SliderFloatLimit, SliderFloatLimit);
                            op.C = Math.Clamp(op.C, -SliderFloatLimit, SliderFloatLimit);
                            if (op.B > op.C) (op.B, op.C) = (op.C, op.B);
                            op.A = Math.Clamp(op.A, op.B, op.C);
                        }
                        break;
                    case ScriptOp.InputText:
                    {
                        ReadOnlySpan<byte> value = default;
                        ok = p.U32(out op.Key) && p.Str(ctx.Pool, out op.Str, out op.StrLen)
                             && p.StrRaw(out value) && p.U16(out op.Aux) && p.U32(out op.Flags);
                        if (ok)
                        {
                            op.Aux = (ushort)Math.Clamp((int)op.Aux, 1, MaxString);
                            op.Flags &= InputTextMask;   // no Callback* flag ever: no callback is passed
                            (op.Str2, op.Str2Len) = ctx.Pool.Add(value, op.Aux);
                        }
                        break;
                    }
                    case ScriptOp.Combo:
                    {
                        ok = p.U32(out op.Key) && p.Str(ctx.Pool, out op.Str, out op.StrLen)
                             && p.I32(out op.I0) && p.U16(out op.Aux) && op.Aux <= MaxComboItems;
                        if (ok)
                        {
                            op.Str2 = ctx.Pool.BeginItems();
                            for (int k = 0; k < op.Aux && ok; k++)
                            {
                                ok = p.StrRaw(out ReadOnlySpan<byte> item);
                                if (ok) ctx.Pool.AddItem(item);
                            }
                            op.Str2Len = ctx.Pool.EndItems(op.Str2);
                            op.I0 = Math.Clamp(op.I0, -1, op.Aux - 1);
                        }
                        break;
                    }
                    case ScriptOp.Selectable:
                        ok = p.U32(out op.Key) && p.Str(ctx.Pool, out op.Str, out op.StrLen) && p.U8(out op.Flag)
                             && p.U32(out op.Flags) && p.F32(out op.A) && p.F32(out op.B);
                        op.Flag = op.Flag != 0 ? (byte)1 : (byte)0;
                        op.Flags &= SelectableMask;
                        op.A = Math.Clamp(op.A, -max, max);
                        op.B = Math.Clamp(op.B, -max, max);
                        break;
                    case ScriptOp.ProgressBar:
                    {
                        ReadOnlySpan<byte> overlay = default;
                        ok = p.F32(out op.A) && p.F32(out op.B) && p.F32(out op.C) && p.StrRaw(out overlay);
                        if (ok)
                        {
                            op.A = Math.Clamp(op.A, 0f, 1f);
                            op.B = Math.Clamp(op.B, -max, max);
                            op.C = Math.Clamp(op.C, -max, max);
                            if (overlay.Length > 0) (op.Str2, op.Str2Len) = ctx.Pool.Add(overlay);   // empty: ImGui's percentage
                        }
                        break;
                    }
                    case ScriptOp.Image:
                        ok = IconRef(ref p, ref op) && p.F32(out op.A) && p.F32(out op.B)
                             && p.F32(out op.C) && p.F32(out op.D) && p.F32(out op.E) && p.F32(out op.F)
                             && p.U32(out op.Color) && p.U32(out op.Color2);
                        if (ok) ClampImage(ref op, max);
                        break;
                    case ScriptOp.ImageButton:
                        ok = p.U32(out op.Key) && p.Str(ctx.Pool, out op.Str, out op.StrLen) && IconRef(ref p, ref op)
                             && p.F32(out op.A) && p.F32(out op.B)
                             && p.F32(out op.C) && p.F32(out op.D) && p.F32(out op.E) && p.F32(out op.F)
                             && p.U32(out op.Color) && p.U32(out op.Color2);
                        if (ok) ClampImage(ref op, max);
                        break;
                    case ScriptOp.InputInt:
                        ok = p.U32(out op.Key) && p.Str(ctx.Pool, out op.Str, out op.StrLen)
                             && p.I32(out op.I0) && p.I32(out op.I1) && p.I32(out op.I2) && p.U32(out op.Flags);
                        op.Flags &= NumberInputMask;
                        break;
                    case ScriptOp.InputFloat:
                        ok = p.U32(out op.Key) && p.Str(ctx.Pool, out op.Str, out op.StrLen)
                             && p.F32(out op.A) && p.F32(out op.B) && p.F32(out op.C)
                             && p.SliderFormat(ctx, isInt: false, out op.Str2, out op.Str2Len) && p.U32(out op.Flags);
                        if (ok)
                        {
                            op.B = Math.Clamp(op.B, -SliderFloatLimit, SliderFloatLimit);
                            op.C = Math.Clamp(op.C, -SliderFloatLimit, SliderFloatLimit);
                        }
                        op.Flags &= NumberInputMask;
                        break;
                    case ScriptOp.DragInt:
                        ok = p.U32(out op.Key) && p.Str(ctx.Pool, out op.Str, out op.StrLen)
                             && p.I32(out op.I0) && p.F32(out op.D) && p.I32(out op.I1) && p.I32(out op.I2)
                             && p.SliderFormat(ctx, isInt: true, out op.Str2, out op.Str2Len) && p.U32(out op.Flags);
                        if (ok)
                        {
                            // min == max (0, 0 by default) is ImGui's "no bounds".
                            op.D = Math.Clamp(op.D, -DragSpeedLimit, DragSpeedLimit);
                            op.I1 = Math.Clamp(op.I1, -SliderIntLimit, SliderIntLimit);
                            op.I2 = Math.Clamp(op.I2, -SliderIntLimit, SliderIntLimit);
                            if (op.I1 > op.I2) (op.I1, op.I2) = (op.I2, op.I1);
                        }
                        op.Flags &= DragMask;
                        break;
                    case ScriptOp.DragFloat:
                        ok = p.U32(out op.Key) && p.Str(ctx.Pool, out op.Str, out op.StrLen)
                             && p.F32(out op.A) && p.F32(out op.D) && p.F32(out op.B) && p.F32(out op.C)
                             && p.SliderFormat(ctx, isInt: false, out op.Str2, out op.Str2Len) && p.U32(out op.Flags);
                        if (ok)
                        {
                            op.D = Math.Clamp(op.D, -DragSpeedLimit, DragSpeedLimit);
                            op.B = Math.Clamp(op.B, -SliderFloatLimit, SliderFloatLimit);
                            op.C = Math.Clamp(op.C, -SliderFloatLimit, SliderFloatLimit);
                            if (op.B > op.C) (op.B, op.C) = (op.C, op.B);
                        }
                        op.Flags &= DragMask;
                        break;
                    case ScriptOp.PushID:
                        ok = p.U8(out op.Flag);
                        if (ok)
                        {
                            if (op.Flag == 0) ok = p.Str(ctx.Pool, out op.Str, out op.StrLen);
                            else if (op.Flag == 1) ok = p.I32(out op.I0);
                            else ok = false;
                        }
                        if (ok)
                        {
                            if (depth + ids + 1 > MaxDepth) return ctx.Fail(-3, $"nesting deeper than {MaxDepth}");
                            ids++;
                        }
                        break;
                    case ScriptOp.PopID:
                        ok = true;
                        if (ids > 0) ids--;
                        else keep = false;   // unmatched in its scope: dropped
                        break;
                    case ScriptOp.PushStyleColor:
                        ok = p.U16(out op.Aux) && p.U32(out op.Color);
                        if (ok)
                        {
                            bool allowed = IsAllowedColor(op.Aux);
                            ctx.Colors.Add(allowed);
                            keep = allowed;   // not whitelisted: dropped, and its pop won't pop
                        }
                        break;
                    case ScriptOp.PopStyleColor:
                    {
                        ok = p.U8(out byte count);
                        if (ok)
                        {
                            // Pop up to count entries of this scope's stack; only real pushes pop.
                            int real = 0;
                            for (int k = 0; k < count && ctx.Colors.Count > colorBase; k++)
                            {
                                if (ctx.Colors[^1]) real++;
                                ctx.Colors.RemoveAt(ctx.Colors.Count - 1);
                            }
                            op.Aux = (ushort)real;
                            keep = real > 0;
                        }
                        break;
                    }
                    case ScriptOp.Child:
                        isBlockOp = true;
                        ok = p.U32(out op.Key) && p.Str(ctx.Pool, out op.Str, out op.StrLen)
                             && p.F32(out op.A) && p.F32(out op.B) && p.U8(out op.Flag) && p.U32(out op.Flags);
                        op.A = Math.Clamp(op.A, -max, max);
                        op.B = Math.Clamp(op.B, -max, max);
                        op.Flag = op.Flag != 0 ? (byte)1 : (byte)0;
                        op.Flags &= ChildWindowMask;
                        break;
                    case ScriptOp.CollapsingHeader:
                    case ScriptOp.TreeNode:
                        isBlockOp = (ScriptOp)code == ScriptOp.TreeNode;
                        ok = p.U32(out op.Key) && p.Str(ctx.Pool, out op.Str, out op.StrLen)
                             && p.U32(out op.Flags) && p.U8(out op.Flag);
                        op.Flags &= TreeNodeMask;
                        op.Flag = op.Flag != 0 ? (byte)1 : (byte)0;
                        op.LastOpen = op.Flag;
                        break;
                    // ── Op level 3 ────────────────────────────────────────
                    case ScriptOp.RadioButton:
                        ok = p.U32(out op.Key) && p.Str(ctx.Pool, out op.Str, out op.StrLen) && p.U8(out op.Flag);
                        op.Flag = op.Flag != 0 ? (byte)1 : (byte)0;
                        break;
                    case ScriptOp.Plot:
                    {
                        ReadOnlySpan<byte> overlay = default, values = default;
                        byte auto = 0;
                        ushort count = 0;
                        ok = p.U8(out op.Flag) && p.Str(ctx.Pool, out op.Str, out op.StrLen) && p.StrRaw(out overlay)
                             && p.U8(out auto) && p.F32(out op.A) && p.F32(out op.B) && p.F32(out op.C) && p.F32(out op.D)
                             && p.U16(out count) && count <= MaxPlotValues && p.Take(count * 4, out values);
                        if (ok)
                        {
                            op.Flag = op.Flag != 0 ? (byte)1 : (byte)0;
                            if (overlay.Length > 0) (op.Str2, op.Str2Len) = ctx.Pool.Add(overlay);
                            if ((auto & 1) != 0) op.A = float.MaxValue;
                            else op.A = Math.Clamp(op.A, -SliderFloatLimit, SliderFloatLimit);
                            if ((auto & 2) != 0) op.B = float.MaxValue;
                            else op.B = Math.Clamp(op.B, -SliderFloatLimit, SliderFloatLimit);
                            op.C = Math.Clamp(op.C, -max, max);   // ImGui's item width: less than 0 fills to the right edge less that
                            op.D = Math.Clamp(op.D, 0f, max);
                            ok = ctx.Pool.AddFloats(values, out op.I0);
                            op.I1 = count;
                        }
                        break;
                    }
                    case ScriptOp.PushStyleVar:
                        ok = p.U16(out op.Aux) && p.F32(out op.A) && p.F32(out op.B);
                        if (ok)
                        {
                            bool allowed = IsAllowedStyleVar(op.Aux, out bool isVec2);
                            op.Flag = isVec2 ? (byte)1 : (byte)0;
                            op.A = ClampStyleVar(op.Aux, op.A);
                            op.B = ClampStyleVar(op.Aux, op.B);
                            ctx.Vars.Add(allowed);
                            keep = allowed;   // not whitelisted: dropped, and its pop won't pop
                        }
                        break;
                    case ScriptOp.PopStyleVar:
                    case ScriptOp.PopFont:
                    {
                        ok = p.U8(out byte count);
                        if (ok)
                        {
                            List<bool> stack = c == ScriptOp.PopStyleVar ? ctx.Vars : ctx.Fonts;
                            int stackBase = c == ScriptOp.PopStyleVar ? varBase : fontBase;
                            int real = 0;
                            for (int k = 0; k < count && stack.Count > stackBase; k++)
                            {
                                if (stack[^1]) real++;
                                stack.RemoveAt(stack.Count - 1);
                            }
                            op.Aux = (ushort)real;
                            keep = real > 0;
                        }
                        break;
                    }
                    case ScriptOp.PushFont:
                        ok = p.U8(out byte font);
                        if (ok)
                        {
                            bool allowed = font < (byte)ScriptFont.Count;
                            op.Aux = font;
                            ctx.Fonts.Add(allowed);
                            keep = allowed;
                        }
                        break;
                    case ScriptOp.SetNextItemWidth:
                        ok = p.F32(out op.A);
                        op.A = Math.Clamp(op.A, -max, max);
                        break;
                    case ScriptOp.Disabled:
                        isBlockOp = true;
                        ok = p.U8(out op.Flag);
                        op.Flag = op.Flag != 0 ? (byte)1 : (byte)0;
                        break;
                    case ScriptOp.Canvas:
                        isBlockOp = true;
                        ok = p.F32(out op.A) && p.F32(out op.B);
                        op.A = Math.Clamp(op.A, 0f, max);
                        op.B = Math.Clamp(op.B, 0f, max);
                        // Op level 4: a key and what to report (CanvasClicks, CanvasHover); a level-3 canvas
                        // has neither. In a tooltip a canvas takes no input.
                        if (ok && !p.AtEnd)
                        {
                            byte canvasFlags = 0;
                            ok = p.U32(out op.Key) && p.U8(out canvasFlags);
                            op.Flag = (byte)(canvasFlags & (CanvasClicks | CanvasHover));
                            if (op.Key == 0 || (inherit & InTooltip) != 0) { op.Key = 0; op.Flag = 0; }
                        }
                        break;
                    case ScriptOp.CanvasShape:
                    {
                        float rounding = 0f, thickness = 0f;
                        ok = p.U8(out op.Flag) && p.U32(out op.Color) && p.F32(out op.A) && p.F32(out op.B) && p.F32(out op.C)
                             && p.F32(out op.D) && p.F32(out op.E) && p.F32(out op.F)
                             && p.F32(out rounding) && p.F32(out thickness);
                        if (ok)
                        {
                            if (op.Flag > (byte)CanvasShapeKind.Arc) keep = false;   // a newer shape
                            op.A = Math.Clamp(op.A, -max, max); op.B = Math.Clamp(op.B, -max, max);
                            op.C = Math.Clamp(op.C, -max, max); op.D = Math.Clamp(op.D, -max, max);
                            op.E = Math.Clamp(op.E, -max, max); op.F = Math.Clamp(op.F, -max, max);
                            if (op.Flag is (byte)CanvasShapeKind.Circle or (byte)CanvasShapeKind.CircleFilled or (byte)CanvasShapeKind.Arc)
                                op.C = Math.Clamp(op.C, 0f, max);   // the radius
                            op.I0 = BitConverter.SingleToInt32Bits(Math.Clamp(rounding, 0f, max));
                            op.I1 = BitConverter.SingleToInt32Bits(Math.Clamp(thickness, 0f, 64f));
                            if (keep) ok = ShapeExtras(ref p, ref op, ctx, ref keep);   // op level 5
                        }
                        break;
                    }
                    case ScriptOp.CanvasText:
                        ok = p.F32(out op.A) && p.F32(out op.B) && p.U32(out op.Color) && p.Str(ctx.Pool, out op.Str, out op.StrLen);
                        op.A = Math.Clamp(op.A, -max, max);
                        op.B = Math.Clamp(op.B, -max, max);
                        // Op level 5: an alignment (absent: from the top-left, as at level 3).
                        if (ok && !p.AtEnd)
                        {
                            ok = p.U8(out byte align);
                            op.Aux = SaneAlign(align);
                        }
                        break;
                    case ScriptOp.Table:
                    {
                        isBlockOp = true;
                        byte cols = 0;
                        ok = p.U32(out op.Key) && p.Str(ctx.Pool, out op.Str, out op.StrLen) && p.U8(out cols)
                             && p.U32(out op.Flags) && p.F32(out op.A) && p.F32(out op.B) && p.F32(out op.C)
                             && p.I32(out op.I1);
                        if (ok)
                        {
                            op.I0 = cols;
                            if (cols < 1 || cols > MaxTableColumns) keep = false;   // ImGui asserts on these
                            op.Flags &= TableMask;
                            // The sizing policy is a 3-bit field (1..4); anything else is no policy.
                            uint sizing = op.Flags & (uint)ImGuiTableFlags.SizingMask;
                            if (sizing > (uint)ImGuiTableFlags.SizingStretchSame) op.Flags &= ~(uint)ImGuiTableFlags.SizingMask;
                            op.A = Math.Clamp(op.A, 0f, max);
                            op.B = Math.Clamp(op.B, 0f, max);
                            op.C = Math.Clamp(op.C, 0f, max);
                        }
                        break;
                    }
                    case ScriptOp.TableSetupColumn:
                        ok = p.Str(ctx.Pool, out op.Str, out op.StrLen) && p.U32(out op.Flags) && p.F32(out op.A);
                        if (ok)
                        {
                            // Before the first row, and no more than the table's columns (ImGui asserts on both).
                            if (cell || setups >= columns) keep = false;
                            else setups++;
                            op.Flags &= TableColumnMask;
                            // One width policy at most: stretch wins.
                            if ((op.Flags & (uint)ImGuiTableColumnFlags.WidthStretch) != 0) op.Flags &= ~(uint)ImGuiTableColumnFlags.WidthFixed;
                            op.A = Math.Clamp(op.A, 0f, max);
                        }
                        break;
                    case ScriptOp.TableHeadersRow:
                    case ScriptOp.TableNextColumn:
                        ok = true;
                        cell = true;
                        break;
                    case ScriptOp.TableNextRow:
                        ok = p.F32(out op.A);
                        op.A = Math.Clamp(op.A, 0f, max);
                        cell = true;
                        break;
                    case ScriptOp.TableSetColumnIndex:
                        // Within the columns, and inside a row (after TableNextRow, TableHeadersRow or
                        // TableNextColumn): ImGui begins a cell there, never a row.
                        ok = p.U8(out byte col);
                        op.I0 = col;
                        if (ok && (col >= columns || !cell)) keep = false;
                        break;
                    case ScriptOp.TabBar:
                        isBlockOp = true;
                        ok = p.Str(ctx.Pool, out op.Str, out op.StrLen) && p.U32(out op.Flags);
                        op.Flags &= TabBarMask;
                        // One fitting policy at most.
                        if ((op.Flags & (uint)ImGuiTabBarFlags.FittingPolicyResizeDown) != 0) op.Flags &= ~(uint)ImGuiTabBarFlags.FittingPolicyScroll;
                        break;
                    case ScriptOp.TabItem:
                        isBlockOp = true;
                        ok = p.U32(out op.Key) && p.Str(ctx.Pool, out op.Str, out op.StrLen) && p.U32(out op.Flags) && p.U8(out op.Flag);
                        op.Flags &= TabItemMask;
                        if ((op.Flags & (uint)ImGuiTabItemFlags.Leading) != 0) op.Flags &= ~(uint)ImGuiTabItemFlags.Trailing;
                        op.Flag = op.Flag != 0 ? (byte)1 : (byte)0;
                        op.LastOpen = op.Flag;
                        break;
                    // ── Op level 4 ────────────────────────────────────────
                    case ScriptOp.ItemTooltip:
                        isBlockOp = true;
                        ok = p.U8(out op.Flag);
                        op.Flag = op.Flag != 0 ? (byte)1 : (byte)0;
                        break;
                    case ScriptOp.Popup:
                    {
                        isBlockOp = true;
                        byte popupKind = 0;
                        ushort openReq = 0, closeReq = 0;
                        ok = p.U8(out popupKind) && p.U32(out op.Key) && p.Str(ctx.Pool, out op.Str, out op.StrLen)
                             && p.U32(out op.Flags) && p.U8(out op.Flag) && p.U16(out openReq) && p.U16(out closeReq);
                        if (ok)
                        {
                            op.Aux = popupKind;
                            op.Flag = op.Flag != 0 ? (byte)1 : (byte)0;
                            op.LastOpen = op.Flag;
                            op.I0 = openReq;
                            op.I1 = closeReq;
                            bool context = popupKind <= (byte)PopupKind.ContextWindow;
                            op.Flags &= context ? ContextPopupMask : PopupWindowMask;
                            if (context && (op.Flags & 0x1F) > 2) op.Flags = (op.Flags & ~0x1Fu) | 1;   // a mouse button ImGui knows (right)
                            // A kind this engine doesn't know, or no id (ImGui asserts on an empty window name): dropped.
                            if (popupKind > (byte)PopupKind.Modal || op.StrLen == 0) keep = false;
                        }
                        break;
                    }
                    case ScriptOp.Combo2:
                        isBlockOp = true;
                        ok = p.U32(out op.Key) && p.Str(ctx.Pool, out op.Str, out op.StrLen) && p.Str(ctx.Pool, out op.Str2, out op.Str2Len)
                             && p.U32(out op.Flags);
                        op.Flags = SaneComboFlags(op.Flags);
                        break;
                    case ScriptOp.Menu:
                        isBlockOp = true;
                        ok = p.U32(out op.Key) && p.Str(ctx.Pool, out op.Str, out op.StrLen) && p.U8(out op.Flag);
                        op.Flag = op.Flag != 0 ? (byte)1 : (byte)0;
                        break;
                    case ScriptOp.WorldLabel:
                    {
                        uint id = 0;
                        byte labelFlags = 0;
                        ok = p.U8(out op.Flag) && p.U32(out id) && p.F32(out op.A) && p.F32(out op.B) && p.F32(out op.C)
                             && p.U32(out op.Color) && p.Str(ctx.Pool, out op.Str, out op.StrLen) && p.F32(out op.D) && p.F32(out op.E)
                             && p.U8(out labelFlags);
                        if (ok)
                        {
                            op.I0 = unchecked((int)id);
                            op.Aux = (ushort)(labelFlags & 3);
                            // Landblock-local metres (a place may sit a little past its landblock's edge), heights
                            // and distances within sane bounds.
                            op.A = Math.Clamp(op.A, -400f, 600f);
                            op.B = Math.Clamp(op.B, -400f, 600f);
                            op.C = Math.Clamp(op.C, -10000f, 10000f);
                            op.D = Math.Clamp(op.D, -50f, 100f);
                            op.E = Math.Clamp(op.E, 1f, 1000f);
                            bool target = op.Flag == 0 ? id != 0 : op.Flag == 1 && id is > 0 and <= 0xFFFF;
                            if (!target || op.StrLen == 0 || ++ctx.Labels > MaxWorldLabels) keep = false;
                        }
                        break;
                    }
                    case ScriptOp.MenuItem:
                    {
                        ReadOnlySpan<byte> shortcut = default;
                        byte enabled = 0;
                        ok = p.U32(out op.Key) && p.Str(ctx.Pool, out op.Str, out op.StrLen) && p.StrRaw(out shortcut)
                             && p.U8(out op.Flag) && p.U8(out enabled);
                        if (ok)
                        {
                            op.Flag = op.Flag != 0 ? (byte)1 : (byte)0;
                            op.Aux = enabled != 0 ? (ushort)1 : (ushort)0;
                            if (shortcut.Length > 0) (op.Str2, op.Str2Len) = ctx.Pool.Add(shortcut);
                        }
                        break;
                    }
                    // ── Op level 5 ────────────────────────────────────────
                    case ScriptOp.Animate:
                    {
                        var a = new AnimSpec();
                        byte animKind = 0;
                        ok = p.U32(out a.Key) && p.U32(out a.Start) && p.U8(out animKind) && p.U8(out a.Flags) && p.U16(out a.StyleColor)
                             && p.F32(out a.Time) && p.F32(out a.P1) && p.F32(out a.P2) && p.U32(out a.Color);
                        if (!ok) return ctx.Fail(-1, $"op 0x{code:X2} payload is short or has a bad value");
                        if (hasBlock) return ctx.Fail(-1, $"op 0x{code:X2} can't have a block");
                        // A newer kind, or over a budget: dropped (the op after it draws still).
                        if (animKind > (byte)AnimKind.Blend || pendingCount >= MaxAnimsPerOp || ctx.Anims.Count >= MaxAnimations) continue;
                        a.Kind = (AnimKind)animKind;
                        SaneAnim(ref a);
                        if (pendingCount == 0) pendingFirst = ctx.Anims.Count;
                        ctx.Anims.Add(a);
                        pendingCount++;
                        continue;   // not an op of its own: the next op takes it
                    }
                    case ScriptOp.InvisibleButton:
                        ok = p.U32(out op.Key) && p.Str(ctx.Pool, out op.Str, out op.StrLen) && p.F32(out op.A) && p.F32(out op.B)
                             && p.U32(out op.Flags);
                        // ImGui asserts on a zero size (negative fills, as for a button).
                        op.A = Math.Clamp(op.A, -max, max);
                        op.B = Math.Clamp(op.B, -max, max);
                        if (op.A == 0f) op.A = 1f;
                        if (op.B == 0f) op.B = 1f;
                        op.Flags &= InvisibleButtonMask;
                        break;
                    case ScriptOp.ItemOverlay:
                    {
                        isBlockOp = true;
                        byte layer = 0;
                        ok = p.U8(out op.Flag) && p.U8(out layer) && p.F32(out op.A);
                        if (op.Flag > 8) op.Flag = 0;   // an anchor this engine doesn't know: the top-left
                        op.Aux = layer == 1 ? (ushort)1 : (ushort)0;
                        op.A = Math.Clamp(op.A, 0f, MaxOverlayPad);
                        break;
                    }
                    case ScriptOp.CanvasImage:
                        ok = IconRef(ref p, ref op) && p.F32(out op.A) && p.F32(out op.B) && p.F32(out op.C) && p.F32(out op.D)
                             && p.U32(out op.Color) && p.F32(out op.E);
                        op.A = Math.Clamp(op.A, -max, max); op.B = Math.Clamp(op.B, -max, max);
                        op.C = Math.Clamp(op.C, -max, max); op.D = Math.Clamp(op.D, -max, max);
                        op.E = Math.Clamp(op.E, 0f, max);
                        break;
                    case ScriptOp.CanvasGroup:
                    {
                        isBlockOp = true;
                        byte groupFlags = 0;
                        ok = p.F32(out op.A) && p.F32(out op.B) && p.F32(out op.C) && p.F32(out op.D) && p.U8(out groupFlags);
                        op.A = Math.Clamp(op.A, -max, max); op.B = Math.Clamp(op.B, -max, max);
                        op.C = Math.Clamp(op.C, -max, max); op.D = Math.Clamp(op.D, -max, max);
                        op.Flag = (byte)(groupFlags & 1);
                        if (ctx.GroupDepth >= MaxGroupDepth) keep = false;   // too deep: dropped with its shapes
                        break;
                    }
                    case ScriptOp.DragSource:
                        isBlockOp = true;
                        ok = p.U32(out op.Key) && p.U32(out op.Flags) && p.U8(out op.Flag);
                        op.Flags &= DragSourceMask;
                        op.Flag = op.Flag != 0 ? (byte)1 : (byte)0;
                        op.LastOpen = op.Flag;
                        break;
                    case ScriptOp.DragPayload:
                    {
                        ReadOnlySpan<byte> type = default, data = default;
                        ok = p.StrRaw(out type) && p.StrRaw(out data);
                        // The first valid one only (ImGui keeps one payload a drag).
                        if (ok && (payloads > 0 || !IsValidDragType(type))) keep = false;
                        else if (ok)
                        {
                            (op.Str, op.StrLen) = ctx.Pool.Add(type);
                            if (op.StrLen > MaxDragType) keep = false;   // invalid UTF-8 made it longer
                            if (data.Length > 0) (op.Str2, op.Str2Len) = ctx.Pool.Add(data, MaxDragData);
                            if (keep) payloads++;
                        }
                        break;
                    }
                    case ScriptOp.DropTarget:
                    {
                        isBlockOp = true;
                        ok = p.U32(out op.Key) && p.U8(out op.Flag) && p.F32(out op.A) && p.F32(out op.B) && p.F32(out op.C) && p.F32(out op.D)
                             && p.U32(out op.Color) && p.U32(out op.Color2) && p.F32(out op.E);
                        op.A = Math.Clamp(op.A, -max, max); op.B = Math.Clamp(op.B, -max, max);
                        op.C = Math.Clamp(op.C, -max, max); op.D = Math.Clamp(op.D, -max, max);
                        op.E = Math.Clamp(op.E, 0f, max);
                        // A kind this engine doesn't know, or a rectangle outside a canvas (it is in canvas units): dropped.
                        if (op.Flag > 1 || (op.Flag == 1 && !IsCanvasScope(kind))) keep = false;
                        break;
                    }
                    case ScriptOp.DropAccept:
                    {
                        ReadOnlySpan<byte> type = default;
                        ok = p.StrRaw(out type) && p.U32(out op.Flags);
                        op.Flags &= DropAcceptMask;
                        if (ok && (accepts >= MaxAcceptTypes || !IsValidDragType(type))) keep = false;
                        else if (ok)
                        {
                            (op.Str, op.StrLen) = ctx.Pool.Add(type);
                            if (op.StrLen > MaxDragType) keep = false;
                            else accepts++;
                        }
                        break;
                    }
                    default:
                        continue;   // unknown op (a newer recorder): skipped with its block
                }
                if (!ok) return ctx.Fail(-1, $"op 0x{code:X2} payload is short or has a bad value");
                if (isBlockOp != hasBlock)
                    return ctx.Fail(-1, isBlockOp ? $"op 0x{code:X2} needs a block" : $"op 0x{code:X2} can't have a block");
                if (!keep) continue;
                // Op level 4: the script asked for this item's hover and clicks.
                if ((opFlags & OpWantsItem) != 0 && CanReportItem(c))
                    op.Item = (byte)(1 | ((opFlags & OpKnownHovered) != 0 ? 2 : 0));
                // Op level 5: its animations, when it can take them (else they go now, before its block
                // adds any of its own).
                if (animCount > 0)
                {
                    if (IsAnimTarget(c))
                    {
                        op.AnimFirst = (short)animFirst;
                        op.AnimCount = (byte)animCount;
                    }
                    else ctx.DropAnims(animFirst);
                    orphanFirst = -1;
                }

                int index = ctx.Ops.Count;
                op.EndIndex = index + 1;
                ctx.Ops.Add(op);
                if (isBlockOp)
                {
                    if (depth + ids + 1 > MaxDepth) return ctx.Fail(-3, $"nesting deeper than {MaxDepth}");
                    var br = new Reader(block, 0);
                    ScriptScope childKind = c switch
                    {
                        ScriptOp.Child => ScriptScope.Child,
                        ScriptOp.TreeNode => ScriptScope.Tree,
                        ScriptOp.Table => ScriptScope.Table,
                        ScriptOp.TabBar => ScriptScope.TabBar,
                        ScriptOp.TabItem => ScriptScope.TabItem,
                        ScriptOp.Disabled => ScriptScope.Disabled,
                        ScriptOp.Canvas => ScriptScope.Canvas,
                        ScriptOp.ItemTooltip => ScriptScope.Tooltip,
                        ScriptOp.Popup => ScriptScope.Popup,
                        ScriptOp.Combo2 => ScriptScope.Combo,
                        ScriptOp.Menu => ScriptScope.Menu,
                        ScriptOp.ItemOverlay => ScriptScope.Overlay,
                        ScriptOp.CanvasGroup => ScriptScope.Group,
                        ScriptOp.DragSource => ScriptScope.DragSource,
                        ScriptOp.DropTarget => ScriptScope.DropTarget,
                        _ => ScriptScope.Child,
                    };
                    byte childInherit = inherit;
                    if (c is ScriptOp.Child or ScriptOp.DragSource) childInherit &= unchecked((byte)~InMenuHost);   // a child window (or a drag's tooltip) isn't the menu's window
                    if (c is ScriptOp.ItemTooltip or ScriptOp.DragSource) childInherit |= InTooltip;   // a drag's preview is a tooltip
                    if (c is ScriptOp.Popup or ScriptOp.Combo2 or ScriptOp.Menu) childInherit |= InMenuHost;
                    if (c == ScriptOp.CanvasGroup) ctx.GroupDepth++;
                    int rc;
                    try { rc = ParseScope(ref br, ctx, depth + ids + 1, root: false, childKind, c == ScriptOp.Table ? op.I0 : 0, childInherit); }
                    finally { if (c == ScriptOp.CanvasGroup) ctx.GroupDepth--; }
                    if (rc != 0) return rc;
                    ReplayOp done = ctx.Ops[index];
                    done.EndIndex = ctx.Ops.Count;
                    if (c == ScriptOp.DragSource)
                    {
                        // Op level 5: a source without a payload can deliver nothing: it goes, with its preview.
                        // With anything but the payload in it, ImGui shows that as the preview.
                        bool hasPayload = false, hasPreview = false;
                        for (int k = index + 1; k < done.EndIndex; k++)
                        {
                            if (ctx.Ops[k].Code == ScriptOp.DragPayload) hasPayload = true;
                            else hasPreview = true;
                        }
                        if (!hasPayload)
                        {
                            ctx.Ops.RemoveRange(index, ctx.Ops.Count - index);
                            continue;
                        }
                        done.Aux = hasPreview ? (ushort)1 : (ushort)0;
                    }
                    ctx.Ops[index] = done;
                }
            }
        }
        finally
        {
            // Animations with no op after them in this scope (or whose op was dropped) go.
            if (orphanFirst >= 0) ctx.DropAnims(orphanFirst);
            if (pendingCount > 0) ctx.DropAnims(pendingFirst);
            // Pushes left in this scope are the replay's to pop; the enclosing scope never sees them.
            if (ctx.Colors.Count > colorBase) ctx.Colors.RemoveRange(colorBase, ctx.Colors.Count - colorBase);
            if (ctx.Vars.Count > varBase) ctx.Vars.RemoveRange(varBase, ctx.Vars.Count - varBase);
            if (ctx.Fonts.Count > fontBase) ctx.Fonts.RemoveRange(fontBase, ctx.Fonts.Count - fontBase);
        }
    }

    /// <summary>
    /// Op level 5: what follows a shape's level-3 fields. A gradient's three other corner colours; a
    /// polyline's or convex fill's points (u16 count, f32 pairs: too few, too many or over the window's
    /// budget drops the shape; a non-finite one refuses the list) and a polyline's ImDrawFlags (Closed);
    /// a rect kind's optional ImDrawFlags corners and frame byte. Absent fields keep the level-3 meaning.
    /// </summary>
    private static bool ShapeExtras(ref Reader p, ref ReplayOp op, BodyContext ctx, ref bool keep)
    {
        var shape = (CanvasShapeKind)op.Flag;
        bool ok = true;
        if (shape == CanvasShapeKind.RectGradient)
        {
            uint br = 0;
            ok = p.U32(out op.Color2) && p.U32(out br) && p.U32(out op.Key);
            op.I2 = unchecked((int)br);
        }
        if (shape == CanvasShapeKind.Arc)
        {
            // Angles in radians; a sweep of at most two turns (ImGui's segment count follows the sweep).
            op.D = Math.Clamp(op.D, -1000f, 1000f);
            op.E = Math.Clamp(op.E, op.D - 4f * MathF.PI, op.D + 4f * MathF.PI);
        }
        if (shape is CanvasShapeKind.Polyline or CanvasShapeKind.ConvexFilled)
        {
            ushort n = 0;
            ReadOnlySpan<byte> pts = default;
            ok = p.U16(out n) && p.Take(n * 8, out pts);
            if (!ok) return false;
            int min = shape == CanvasShapeKind.Polyline ? 2 : 3;
            if (n < min || n > MaxShapePoints || ctx.Points + n > MaxCanvasPoints) keep = false;
            else
            {
                ok = ctx.Pool.AddPoints(pts, ctx.DisplayMax, out op.I2);
                op.Aux = n;
                ctx.Points += n;
            }
            if (ok && shape == CanvasShapeKind.Polyline && !p.AtEnd)
            {
                ok = p.U32(out op.Flags);
                op.Flags &= PolylineMask;
            }
            return ok;
        }
        if (ok && shape is CanvasShapeKind.Rect or CanvasShapeKind.RectFilled or CanvasShapeKind.RectGradient && !p.AtEnd)
        {
            byte frame = 0;
            ok = p.U32(out op.Flags) && p.U8(out frame);
            op.Flags &= CornerMask;
            op.Aux = frame != 0 ? (ushort)1 : (ushort)0;
        }
        return ok;
    }

    /// <summary>CanvasText's alignment: the four bits, one horizontal and one vertical choice at most (centre wins).</summary>
    internal static ushort SaneAlign(byte a)
    {
        a &= AlignCenterX | AlignRight | AlignCenterY | AlignBottom;
        if ((a & AlignCenterX) != 0) a &= unchecked((byte)~AlignRight);
        if ((a & AlignCenterY) != 0) a &= unchecked((byte)~AlignBottom);
        return a;
    }

    /// <summary>An animation's fields within sane bounds (op level 5); a style colour off the whitelist is none.</summary>
    internal static void SaneAnim(ref AnimSpec a)
    {
        a.Time = Math.Clamp(a.Time, MinAnimTime, MaxAnimTime);
        a.Flags &= AnimSpec.BlendOnce;
        if (a.StyleColor != AnimSpec.NoStyleColor && !IsAllowedColor(a.StyleColor)) a.StyleColor = AnimSpec.NoStyleColor;
        switch (a.Kind)
        {
            case AnimKind.Pulse:
                a.P1 = Math.Clamp(a.P1, 0f, 1f);
                a.P2 = Math.Clamp(a.P2, 0f, 1f);
                break;
            case AnimKind.Lift:
                a.P1 = Math.Clamp(a.P1, -64f, 64f);
                a.P2 = 0f;
                break;
            case AnimKind.FadeIn:
                a.P1 = Math.Clamp(a.P1, 0f, 1f);
                a.P2 = Math.Clamp(a.P2, 0.05f, 4f);
                break;
            case AnimKind.Spin:
                a.P1 = a.P1 < 0f ? -1f : 1f;
                a.P2 = 0f;
                break;
            case AnimKind.Progress:
                a.P1 = Math.Clamp(a.P1, 0f, 1f);
                a.P2 = a.P2 < 0f ? -1f : Math.Clamp(a.P2, 0f, 1f);
                break;
            default:   // Blend
                a.P1 = Math.Clamp(a.P1, 0f, 1f);
                a.P2 = 0f;
                break;
        }
    }

    /// <summary>An icon reference: u8 kind, u32 id. A kind this engine doesn't know becomes Unknown (a placeholder).</summary>
    private static bool IconRef(ref Reader p, ref ReplayOp op)
    {
        if (!p.U8(out byte kind) || !p.U32(out uint id)) return false;
        op.Flag = kind <= (byte)ScriptIconKind.Spell ? kind : (byte)ScriptIconKind.Unknown;
        op.I0 = unchecked((int)id);
        return true;
    }

    /// <summary>Image sizes 0..max (no auto or fill for images); uvs within UvLimit.</summary>
    private static void ClampImage(ref ReplayOp op, float max)
    {
        op.A = Math.Clamp(op.A, 0f, max);
        op.B = Math.Clamp(op.B, 0f, max);
        op.C = Math.Clamp(op.C, -UvLimit, UvLimit);
        op.D = Math.Clamp(op.D, -UvLimit, UvLimit);
        op.E = Math.Clamp(op.E, -UvLimit, UvLimit);
        op.F = Math.Clamp(op.F, -UvLimit, UvLimit);
    }

    /// <summary>
    /// A slider format: exactly one conversion %[-+ #0]*[0-9]{0,2}(\.[0-9]{1,2})? ending in d/i
    /// (int) or f/F/g/G/e/E (float); "%%" anywhere; nothing else.
    /// </summary>
    internal static bool IsValidSliderFormat(ReadOnlySpan<byte> f, bool isInt)
    {
        int conversions = 0;
        int i = 0;
        while (i < f.Length)
        {
            if (f[i] != (byte)'%') { i++; continue; }
            i++;
            if (i < f.Length && f[i] == (byte)'%') { i++; continue; }
            if (conversions == 1) return false;
            while (i < f.Length && f[i] is (byte)'-' or (byte)'+' or (byte)' ' or (byte)'#' or (byte)'0') i++;
            int digits = 0;
            while (i < f.Length && f[i] >= (byte)'0' && f[i] <= (byte)'9') { i++; digits++; }
            if (digits > 2) return false;
            if (i < f.Length && f[i] == (byte)'.')
            {
                i++;
                digits = 0;
                while (i < f.Length && f[i] >= (byte)'0' && f[i] <= (byte)'9') { i++; digits++; }
                if (digits is 0 or > 2) return false;
            }
            if (i >= f.Length) return false;
            byte c = f[i++];
            bool okConv = isInt ? c is (byte)'d' or (byte)'i'
                                : c is (byte)'f' or (byte)'F' or (byte)'g' or (byte)'G' or (byte)'e' or (byte)'E';
            if (!okConv) return false;
            conversions++;
        }
        return conversions == 1;
    }

    /// <summary>Little-endian reader with bounds checks; every read returns false instead of throwing.</summary>
    private ref struct Reader
    {
        private readonly ReadOnlySpan<byte> _s;
        public int Pos;

        public Reader(ReadOnlySpan<byte> s, int pos) { _s = s; Pos = pos; }

        public readonly bool AtEnd => Pos >= _s.Length;

        public bool Take(int n, out ReadOnlySpan<byte> bytes)
        {
            if (n < 0 || n > _s.Length - Pos) { bytes = default; return false; }
            bytes = _s.Slice(Pos, n);
            Pos += n;
            return true;
        }

        public bool U8(out byte v)
        {
            if (Pos >= _s.Length) { v = 0; return false; }
            v = _s[Pos++];
            return true;
        }

        public bool U16(out ushort v)
        {
            if (!Take(2, out var b)) { v = 0; return false; }
            v = BinaryPrimitives.ReadUInt16LittleEndian(b);
            return true;
        }

        public bool U32(out uint v)
        {
            if (!Take(4, out var b)) { v = 0; return false; }
            v = BinaryPrimitives.ReadUInt32LittleEndian(b);
            return true;
        }

        public bool I32(out int v)
        {
            if (!Take(4, out var b)) { v = 0; return false; }
            v = BinaryPrimitives.ReadInt32LittleEndian(b);
            return true;
        }

        /// <summary>A finite f32 (anything else is refused).</summary>
        public bool F32(out float v)
        {
            if (!Take(4, out var b)) { v = 0; return false; }
            v = BinaryPrimitives.ReadSingleLittleEndian(b);
            return float.IsFinite(v);
        }

        public bool Vec2(out Vector2 v, bool allowNaN)
        {
            v = default;
            if (!Take(8, out var b)) return false;
            float x = BinaryPrimitives.ReadSingleLittleEndian(b);
            float y = BinaryPrimitives.ReadSingleLittleEndian(b[4..]);
            v = new Vector2(x, y);
            if (allowNaN && float.IsNaN(x) && float.IsNaN(y)) return true;   // NaN = none
            return float.IsFinite(x) && float.IsFinite(y);
        }

        /// <summary>str8: u8 length + UTF-8, decoded to a managed string (keys, titles).</summary>
        public bool Str8(out string s, out ReadOnlySpan<byte> raw)
        {
            s = string.Empty;
            raw = default;
            if (!U8(out byte n) || !Take(n, out raw)) return false;
            s = Sanitize(Encoding.UTF8.GetString(raw));
            return true;
        }

        /// <summary>str: u16 length (≤ 4096) + UTF-8, not copied.</summary>
        public bool StrRaw(out ReadOnlySpan<byte> bytes)
        {
            bytes = default;
            return U16(out ushort n) && n <= MaxString && Take(n, out bytes);
        }

        /// <summary>str, copied into the pool.</summary>
        public bool Str(PoolBuilder pool, out int offset, out int length)
        {
            offset = -1;
            length = 0;
            if (!StrRaw(out var bytes)) return false;
            (offset, length) = pool.Add(bytes);
            return true;
        }

        /// <summary>str, copied into the pool with every '%' doubled (a cimgui format argument).</summary>
        public bool StrEscaped(PoolBuilder pool, out int offset, out int length)
        {
            offset = -1;
            length = 0;
            if (!StrRaw(out var bytes)) return false;
            (offset, length) = pool.AddEscaped(bytes);
            return true;
        }

        /// <summary>A slider's format: empty or invalid becomes the default ("%d" / "%.3f").</summary>
        public bool SliderFormat(BodyContext ctx, bool isInt, out int offset, out int length)
        {
            offset = -1;
            length = 0;
            if (!StrRaw(out var bytes)) return false;
            if (bytes.Length > 0 && IsValidSliderFormat(bytes, isInt))
            {
                (offset, length) = ctx.Pool.Add(bytes);
                return true;
            }
            if (isInt)
            {
                if (ctx.DefaultIntFmt < 0) (ctx.DefaultIntFmt, ctx.DefaultIntFmtLen) = ctx.Pool.Add("%d"u8);
                (offset, length) = (ctx.DefaultIntFmt, ctx.DefaultIntFmtLen);
            }
            else
            {
                if (ctx.DefaultFloatFmt < 0) (ctx.DefaultFloatFmt, ctx.DefaultFloatFmtLen) = ctx.Pool.Add("%.3f"u8);
                (offset, length) = (ctx.DefaultFloatFmt, ctx.DefaultFloatFmtLen);
            }
            return true;
        }
    }

    /// <summary>Control characters (NUL included) become spaces; keys, titles and error text.</summary>
    private static string Sanitize(string s)
    {
        foreach (char c in s)
        {
            if (char.IsControl(c))
            {
                var sb = new StringBuilder(s.Length);
                foreach (char d in s) sb.Append(char.IsControl(d) ? ' ' : d);
                return sb.ToString();
            }
        }
        return s;
    }

    /// <summary>
    /// Collects one list's strings; valid UTF-8 is copied as is, anything else re-encoded.
    /// Every string ends with a NUL; an embedded NUL becomes '?' (it would cut a label short).
    /// </summary>
    private sealed class PoolBuilder
    {
        private byte[] _buf = new byte[1024];
        private int _len;

        private static ReadOnlySpan<byte> Valid(ReadOnlySpan<byte> bytes) =>
            Utf8.IsValid(bytes) ? bytes : Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(bytes));   // invalid → U+FFFD

        /// <summary>Adds a string, cut to at most <paramref name="maxBytes"/> without splitting a character.</summary>
        public (int Offset, int Length) Add(ReadOnlySpan<byte> bytes, int maxBytes = int.MaxValue)
        {
            bytes = Valid(bytes);
            if (bytes.Length > maxBytes)
            {
                int n = maxBytes;
                while (n > 0 && (bytes[n] & 0xC0) == 0x80) n--;
                bytes = bytes[..n];
            }
            Ensure(bytes.Length + 1);
            int offset = _len;
            AppendNoNul(bytes);
            _buf[_len++] = 0;
            return (offset, bytes.Length);
        }

        /// <summary>Adds a string with every '%' doubled.</summary>
        public (int Offset, int Length) AddEscaped(ReadOnlySpan<byte> bytes)
        {
            bytes = Valid(bytes);
            Ensure(bytes.Length * 2 + 1);
            int offset = _len;
            foreach (byte b in bytes)
            {
                if (b == (byte)'%') { _buf[_len++] = (byte)'%'; _buf[_len++] = (byte)'%'; }
                else _buf[_len++] = b == 0 ? (byte)'?' : b;
            }
            int length = _len - offset;
            _buf[_len++] = 0;
            return (offset, length);
        }

        /// <summary>
        /// A plot's values (little-endian f32s), 4-aligned, so the replay hands cimgui a float pointer
        /// into the pinned pool. False when one isn't finite.
        /// </summary>
        public bool AddFloats(ReadOnlySpan<byte> values, out int offset)
        {
            int pad = (4 - (_len & 3)) & 3;
            Ensure(pad + values.Length + 4);
            _len += pad;
            offset = _len;
            for (int i = 0; i + 4 <= values.Length; i += 4)
            {
                float v = BinaryPrimitives.ReadSingleLittleEndian(values[i..]);
                if (!float.IsFinite(v)) return false;
                BinaryPrimitives.WriteSingleLittleEndian(_buf.AsSpan(_len), v);
                _len += 4;
            }
            return true;
        }

        /// <summary>
        /// Op level 5: a polygon's points (f32 pairs), 4-aligned like a plot's values, each clamped to
        /// ±<paramref name="max"/>. False when one isn't finite.
        /// </summary>
        public bool AddPoints(ReadOnlySpan<byte> values, float max, out int offset)
        {
            int pad = (4 - (_len & 3)) & 3;
            Ensure(pad + values.Length + 4);
            _len += pad;
            offset = _len;
            for (int i = 0; i + 4 <= values.Length; i += 4)
            {
                float v = BinaryPrimitives.ReadSingleLittleEndian(values[i..]);
                if (!float.IsFinite(v)) return false;
                BinaryPrimitives.WriteSingleLittleEndian(_buf.AsSpan(_len), Math.Clamp(v, -max, max));
                _len += 4;
            }
            return true;
        }

        /// <summary>Combo items: "a\0b\0c\0\0". Returns the offset.</summary>
        public int BeginItems() => _len;

        /// <summary>One item; an empty one becomes " " so it doesn't end the list early.</summary>
        public void AddItem(ReadOnlySpan<byte> bytes)
        {
            bytes = Valid(bytes);
            if (bytes.Length == 0) bytes = " "u8;
            Ensure(bytes.Length + 1);
            AppendNoNul(bytes);
            _buf[_len++] = 0;
        }

        /// <summary>Ends the items with the extra NUL; returns their length (without the final NUL).</summary>
        public int EndItems(int offset)
        {
            Ensure(1);
            int length = _len - offset;
            _buf[_len++] = 0;
            return length;
        }

        private void AppendNoNul(ReadOnlySpan<byte> bytes)
        {
            Span<byte> dst = _buf.AsSpan(_len, bytes.Length);
            bytes.CopyTo(dst);
            for (int i = 0; i < dst.Length; i++)
                if (dst[i] == 0) dst[i] = (byte)'?';
            _len += bytes.Length;
        }

        private void Ensure(int extra)
        {
            if (_len + extra <= _buf.Length) return;
            int size = _buf.Length;
            while (size < _len + extra) size *= 2;
            Array.Resize(ref _buf, size);
        }

        public byte[] ToPinned()
        {
            byte[] pinned = GC.AllocateArray<byte>(Math.Max(1, _len), pinned: true);
            _buf.AsSpan(0, _len).CopyTo(pinned);
            return pinned;
        }

        public void Clear() => _len = 0;
    }
}
