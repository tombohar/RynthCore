// Pictures of the Monsters panel (see the csproj). The window is drawn as the panel host draws it
// at that panel size: the 24 px header, the face's body, and the strip under it for the grip unless
// the panel's spec puts the grip in the body. The header is a likeness; the body is the engine's.
// No mouse button does more than open a picker or a menu, so no edit is sent anywhere.

using System.Collections;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using ImGuiNET;

namespace MonsterPanelShots;

internal static unsafe class Program
{
    private const float HeaderH = 24, GripStrip = 18;

    private static Engine _engine = null!;
    private static ImFontAtlasPtr _atlas;
    private static byte* _pixels;
    private static int _atlasW, _atlasH;
    private static ImFontPtr _font;
    private static (Vector2 DefaultSize, bool GripInBody) _spec;
    private static delegate* unmanaged[Cdecl]<int> _asserts;
    private static string _out = "";

    private static int Main(string[] args)
    {
        if (args.Length != 2)
        {
            Console.WriteLine("usage: MonsterPanelShots <engine bin folder> <output folder>");
            return 2;
        }
        string bin = Path.GetFullPath(args[0]);
        _out = Path.GetFullPath(args[1]);
        if (!File.Exists(Path.Combine(bin, "RynthCore.Engine.dll")))
        {
            Console.WriteLine("no RynthCore.Engine.dll in " + bin);
            return 2;
        }
        // Whatever the engine would write (a log line) goes to a folder of its own, never an install.
        string scratch = Path.Combine(Path.GetTempPath(), "MonsterPanelShots-" + Environment.ProcessId);
        Environment.SetEnvironmentVariable("RYNTHCORE_DIR", scratch);
        Environment.SetEnvironmentVariable("RYNTHSUITE_DIR", scratch);
        Directory.CreateDirectory(_out);

        IntPtr cimgui = NativeLibrary.Load(Path.Combine(bin, "cimgui.dll"));
        NativeLibrary.SetDllImportResolver(typeof(ImGui).Assembly, (name, _, _) => name == "cimgui" ? cimgui : IntPtr.Zero);
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            string path = Path.Combine(bin, name.Name + ".dll");
            return File.Exists(path) ? context.LoadFromAssemblyPath(path) : null;
        };
        if (NativeLibrary.TryGetExport(cimgui, "RynthImGui_GetAssertCount", out IntPtr count))
            _asserts = (delegate* unmanaged[Cdecl]<int>)count;
        Run(bin);
        Console.WriteLine("ImGui asserts: " + (_asserts == null ? "not counted" : _asserts().ToString()));
        if (Directory.Exists(scratch)) Console.WriteLine("the engine wrote to " + scratch);
        return 0;
    }

    private static void Run(string bin)
    {
        _engine = new Engine(bin);

        // The atlas belongs to no context: each picture gets a context of its own, sharing it.
        _atlas = new ImFontAtlasPtr(ImGuiNative.ImFontAtlas_ImFontAtlas());
        _font = _engine.BuildFonts(_atlas);
        _atlas.GetTexDataAsRGBA32(out _pixels, out _atlasW, out _atlasH, out int _);
        _atlas.SetTexID(1);

        _engine.PublishRules(Sample.RulesJson());
        _engine.PublishDamage(Sample.RowsJson(), Sample.ItemsJson(), Sample.Pets());
        _engine.PublishDetail(Sample.DetailWcid, Sample.DetailJson());
        _engine.PublishSettings(Sample.SettingsJson());
        _engine.PublishDecision(Sample.DetailWcid, Sample.DetailName, Sample.DecisionJson());
        _spec = _engine.PanelSpec();
        Console.WriteLine($"panel spec: default {_spec.DefaultSize.X}x{_spec.DefaultSize.Y}, grip in body {_spec.GripInBody}");
        Shots.All();
    }

    /// <summary>From here on the pictures show the rules a RynthAi with inheritance sends.</summary>
    public static void UseInheritingRules()
    {
        _engine.PublishRules(Sample.InheritingRulesJson());
        _engine.PublishDamage(Sample.RowsJson(inheriting: true), Sample.ItemsJson(), Sample.Pets());
    }

    /// <summary>From here on the pictures show a server that scales its monsters by difficulty tier.</summary>
    public static void UseTiers() =>
        _engine.PublishDamage(Sample.RowsJson(), Sample.ItemsJson(), Sample.Pets(), Sample.TierJson());

    /// <summary>One picture: a fresh context and face, the given view, then <paramref name="act"/>.</summary>
    public static void Shot(string name, int width, int height, bool simple, Action<Stage> act)
    {
        IntPtr context = NewContext(width, height);
        object face = _engine.NewFace();
        Engine.Set(face, "_simple", simple);
        Draw(name, new Stage(_engine, face, width, height, "Monsters", _spec.GripInBody), act, context);
    }

    private static IntPtr NewContext(int width, int height)
    {
        IntPtr context = ImGui.CreateContext(_atlas);
        ImGui.SetCurrentContext(context);
        ImGuiIOPtr io = ImGui.GetIO();
        io.NativePtr->IniFilename = null;
        io.BackendFlags |= ImGuiBackendFlags.RendererHasVtxOffset;
        io.DisplaySize = new Vector2(width, height);
        io.DeltaTime = 1f / 60f;
        io.NativePtr->FontDefault = _font.NativePtr;
        _engine.ApplyTheme();
        return context;
    }

    /// <summary>One picture of Monster Detail on the sample monster, in a context of its own.</summary>
    public static void DetailShot(string name, int width, int height, Action<Stage> act)
    {
        IntPtr context = NewContext(width, height);
        object face = _engine.NewDetailFace(Sample.DetailWcid, Sample.DetailName);
        Draw(name, new Stage(_engine, face, width, height, "Monster Detail", gripInBody: false), act, context);
    }

    /// <summary>One picture of the Classic look's Monsters tab, in a context of its own. A tab is no panel
    /// face: it is drawn into the body at its retail width.</summary>
    public static void ClassicShot(string name, int width, int height, Action<Stage> act)
    {
        IntPtr context = NewContext(width, height);
        object tab = _engine.New("ImGuiBackend.Panels.Classic.ClassicMonstersTab");
        object ctx = _engine.New("ImGuiBackend.Panels.Classic.ClassicContext");
        Engine.Call(tab, "Shown");
        var stage = new Stage(_engine, tab, width, height, "Classic: Monsters", gripInBody: false)
        {
            Body = () => Engine.Call(tab, "Draw", ctx, ImGui.GetCursorScreenPos() + new Vector2(8, 8), width - 16f),
        };
        Draw(name, stage, act, context);
    }

    /// <summary>One picture of Monster Detail on a rule alone (wcid 0): a name rule's page, or Default's.</summary>
    public static void RuleShot(string name, int width, int height, string rule, Action<Stage> act)
    {
        IntPtr context = NewContext(width, height);
        object face = _engine.NewDetailFace(0, rule);
        Draw(name, new Stage(_engine, face, width, height, "Monster Detail", gripInBody: false), act, context);
    }

    private static void Draw(string name, Stage stage, Action<Stage> act, IntPtr context)
    {
        int width = stage.Width, height = stage.Height;
        stage.Frames(5);
        act(stage);

        var raster = new SoftRaster(width, height, 0x1E, 0x24, 0x2A);
        raster.SetAtlas(_pixels, _atlasW, _atlasH);
        raster.Draw(ImGui.GetDrawData());
        string path = Path.Combine(_out, name + ".png");
        raster.SavePng(path);
        Console.WriteLine(path);
        ImGui.DestroyContext(context);
    }

    internal sealed class Stage
    {
        public readonly Engine Engine;
        public readonly object Face;
        public readonly int Width, Height;
        private readonly string _title;
        private readonly bool _gripInBody;
        /// <summary>Draws the body instead of the face's own Draw.</summary>
        public Action? Body { get; init; }

        public Stage(Engine engine, object face, int width, int height, string title, bool gripInBody)
        {
            Engine = engine;
            Face = face;
            Width = width;
            Height = height;
            _title = title;
            _gripInBody = gripInBody;
        }

        public void Frames(int n)
        {
            for (int i = 0; i < n; i++) Frame();
        }

        private void Frame()
        {
            ImGui.NewFrame();
            ImGui.SetNextWindowPos(Vector2.Zero);
            ImGui.SetNextWindowSize(new Vector2(Width, Height));
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 4f);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 1f);
            ImGui.PushStyleColor(ImGuiCol.WindowBg, Engine.Colour("PanelGlass"));
            ImGui.PushStyleColor(ImGuiCol.Border, Engine.Colour("PanelBorder"));
            ImGui.Begin("Damage##rc_panel", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoSavedSettings
                | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoMove);
            ImGui.PopStyleVar(3);
            Header();

            float grip = _gripInBody ? 0 : GripStrip;
            ImGui.SetCursorPos(new Vector2(0, HeaderH));
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
            ImGui.BeginChild("##body", new Vector2(Width, Height - HeaderH - grip), ImGuiChildFlags.AlwaysUseWindowPadding,
                ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
            ImGui.PopStyleVar();
            PropertyInfo reserve = Engine.T("ImGuiBackend.ImGuiPanelHost").GetProperty("BodyGripReserve",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
            reserve.SetValue(null, _gripInBody ? 17f : 0f);
            if (Body != null) Body();
            else Engine.Call(Face, "Draw");
            reserve.SetValue(null, 0f);
            var dl = ImGui.GetWindowDrawList();
            var corner = new Vector2(Width, Height);
            for (int i = 1; i <= 3; i++)
                dl.AddLine(corner - new Vector2(i * 4 + 1, 2), corner - new Vector2(2, i * 4 + 1), Engine.Colour("PanelBorder"));
            ImGui.EndChild();
            ImGui.End();
            ImGui.PopStyleColor(2);
            ImGui.Render();
        }

        private void Header()
        {
            var dl = ImGui.GetWindowDrawList();
            dl.AddRectFilled(Vector2.Zero, new Vector2(Width, HeaderH), Engine.Colour("PanelHeader"), 4, ImDrawFlags.RoundCornersTop);
            var drag = (string)Engine.Get(Engine.T("ImGuiBackend.ImGuiPanelHost"), "DragLabel")!;
            ImGui.PushFont(Engine.Font("Ui9"));
            dl.AddText(new Vector2(6, (HeaderH - ImGui.GetTextLineHeight()) * 0.5f), Engine.Colour("DragLabel"), drag);
            float dragW = ImGui.CalcTextSize(drag).X - 2;
            ImGui.PopFont();
            ImGui.PushFont(Engine.Font("Ui10"));
            dl.AddText(new Vector2(14 + dragW, (HeaderH - ImGui.GetTextLineHeight()) * 0.5f), ImGui.GetColorU32(ImGuiCol.Text), _title);
            ImGui.PopFont();
            // Text size, pop out, close.
            ImFontPtr icons = Engine.Font("Ui11");
            string[] buttons = { Engine.Icon("X"), Engine.Icon("ArrowSquareOut"), Engine.Icon("TextAa") };
            for (int i = 0; i < buttons.Length; i++)
                dl.AddText(icons, icons.FontSize, new Vector2(Width - 20 - i * 22, 5), Engine.Colour("Text"), buttons[i]);
        }

        public void Hover(float x, float y, int frames = 3)
        {
            ImGuiIOPtr io = ImGui.GetIO();
            io.MouseDrawCursor = true;
            io.AddMousePosEvent(x, y);
            Frames(frames);
        }

        private void Press(float x, float y, int button)
        {
            ImGuiIOPtr io = ImGui.GetIO();
            io.AddMousePosEvent(x, y);
            Frames(2);
            io.AddMouseButtonEvent(button, true);
            Frames(2);
            io.AddMouseButtonEvent(button, false);
            Frames(3);
        }

        public void Click(float x, float y) => Press(x, y, 0);

        public void RightClick(float x, float y) => Press(x, y, 1);

        public int PickerItems => ((ICollection)Engine.Get(Face, "_pickItems")!).Count;

        /// <summary>The left edge of a Full table column, from the panel's left, when not scrolled sideways.</summary>
        public float Column(int column) => ((float[])Engine.Get(Face.GetType(), "ColX")!)[column];
    }
}
