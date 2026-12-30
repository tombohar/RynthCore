// ============================================================================
//  RynthCore.HostUi - HostDashboard.cs
//  What rynth-host (RynthCore.Headless) calls to give the plugins' windows the
//  engine's look, from the engine's own code (linked):
//    - the font atlas the engine bakes (ImGuiFonts: Segoe UI, Cascadia Mono,
//      Barlow, the Phosphor icons, a set per text size in use), and its re-bake
//      when a text size changes;
//    - the player's theme on ImGui's style (RynthTheme), kept in step with
//      theme.txt;
//    - the plugin API's UI slots: GetUiColor, GetUiFont, RenderSettingsDrawer,
//      PanelTextSize and PanelScale (Plugins/UiKit.cs and the panel host's rules);
//    - the data hub the Settings drawers read (UiDataHub.Step after each tick).
//  Everything runs on rynth-host's one plugin thread; between BeginFrame and
//  EndFrame that thread is "AC's render thread" (MainThreadGuard).
// ============================================================================

using System;
using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using ImGuiNET;
using RynthCore.Engine;
using RynthCore.Engine.ImGuiBackend;
using RynthCore.Engine.Plugins;
using RynthCore.Engine.UI;
using RynthCore.Engine.UI.Data;

namespace RynthCore.HostUi;

internal static unsafe class HostDashboard
{
    private static float _fontScale = -1f;
    private static int _themeApplied = -1;
    private static long _fpsStart;
    private static int _fpsFrames;

    /// <summary>True while a frame is being drawn (the engine's "AC's render thread").</summary>
    internal static bool InFrame { get; private set; }

    /// <summary>Called once per connection, before its first frame: the theme file, the font files, the hub's sources.</summary>
    public static void Start()
    {
        // This connection's atlas is empty, even when the allocator put it where the last one's was (FontsDue
        // compares addresses): ImGui stops the process on a frame with no fonts built.
        _fontAtlas = IntPtr.Zero;
        // rynth-host's own text sizes (the engine's PanelTextScale reads this before its first use):
        // the game's file names a size for each of the player's panels, and each size is a font set
        // more in the atlas, which goes to the client in one frame.
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("RYNTHCORE_PANEL_TEXT_SIZE")))
            Environment.SetEnvironmentVariable("RYNTHCORE_PANEL_TEXT_SIZE", Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RynthCore", "rynth-host", "panel_text_size.txt"));
        // Item Count's lists and the Inventory's look are rynth-host's own: writing the engine's files from a second
        // process could put an older copy over a change made in game.
        string own = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RynthCore", "rynth-host");
        Directory.CreateDirectory(own);
        Engine.UI.Data.ItemHudStore.FolderOverride ??= own;
        Engine.ImGuiBackend.Panels.InventorySettingsStore.FolderOverride ??= own;
        // Sense's watch list too; until it is changed here it is the game's own list.
        if (SenseStore.FolderOverride == null)
        {
            SenseStore.SeedFile = SenseStore.DefaultPath;
            SenseStore.FolderOverride = own;
        }
        EntryPoint.InitStartedUtc = DateTime.UtcNow;
        // Settings leaves out the tabs that only mean something inside acclient.exe (before its first use).
        SettingsHostTabs.Hidden = new[] { "Game Client", "Hotkeys" };
        try { RynthTheme.EnsureLoaded(); }
        catch (Exception ex) { HostBridge.Log($"HostUi: theme not loaded ({ex.GetType().Name}: {ex.Message}); the default theme is used."); }
        ImGuiFonts.Preload();
        UiSources.EnsureRegistered();
        // The engine's own faces that work here: Settings (RynthAi's Advanced Settings and the look), Items,
        // Monsters (the Damage panel and its Monster Detail), Skills (also drawn in Oracle's window), Inventory,
        // Item Count, Item Tool, the Spell Bar, Lua and Sense.
        Engine.ImGuiBackend.Panels.SettingsFace.Register();
        Engine.ImGuiBackend.Panels.ItemsFace.Register();
        Engine.ImGuiBackend.Panels.DamageFace.Register();
        Engine.ImGuiBackend.Panels.DamageDetailFace.Register();
        Engine.ImGuiBackend.Panels.SkillsFace.Register();
        Engine.ImGuiBackend.Panels.InventoryFace.Register();
        Engine.ImGuiBackend.Panels.InventoryFace.RegisterChest();   // the Chest window: what an open container holds
        Engine.ImGuiBackend.Panels.ItemCountFace.Register();
        Engine.ImGuiBackend.Panels.ItemToolFace.Register();
        Engine.ImGuiBackend.Panels.SpellBarFace.Register();
        Engine.ImGuiBackend.Panels.LuaFace.Register();
        Engine.ImGuiBackend.Panels.RynthNavFace.Register();   // and its arrow (RynthNavArrowFace)
        Engine.ImGuiBackend.Panels.SenseFace.Register();
        // The Mini Remote: its own window with RynthAi's remote in it (HostMiniRemote.cs), not the stand-in below.
        Engine.ImGuiBackend.Panels.HostMiniRemoteFace.Register();
        // The Tracker, RynthTracker's session numbers (the engine's spec, P1Faces.Register); its bar button shows
        // while RynthTracker runs for the client (HostBar.EnginePanels).
        ImGuiPanelHost.Register(Engine.ImGuiBackend.Panels.TrackerFace.Title,
            new PanelSpec(new Vector2(165, 190), new Vector2(60, 20), Background: 0, GripInBody: true),
            () => new Engine.ImGuiBackend.Panels.TrackerFace());
        // RynthAi's dashboard face, the engine's (and with it the Loot Editor and Dungeon Map stand-ins): it
        // draws the Classic look in place of RynthAi's window while the look is Classic (StandsIn).
        Engine.ImGuiBackend.Panels.RynthAiFace.Register();
        Engine.ImGuiBackend.Panels.RadarMapFace.Register(Engine.ImGuiBackend.Panels.WorldMapFace.Title);   // the radar is the map here
        foreach (string title in EnginePanels)
            if (!ImGuiPanelHost.HasFace(title)) Engine.ImGuiBackend.Panels.PlaceholderFace.Register(title);
    }

    /// <summary>
    /// The engine panels the dashboard's launchers, keys and menus open. They aren't in rynth-host
    /// yet: each is a window with the engine's title, so the buttons open, close and light up.
    /// </summary>
    private static readonly string[] EnginePanels =
    {
        "Damage", "Settings", "Dungeon Map", "World Map", "Items", "Nav", "Loot Editor", "Meta",
        "Mini Remote", "Report a problem",
        "Monster Detail",
    };

    /// <summary>
    /// The engine's /rc commands the dashboard sends (its Report tab, right-clicks and menus), for the panels
    /// rynth-host has. Returns the reply for chat ("" for none), or null when it isn't one of them (the caller
    /// refuses it as before).
    /// </summary>
    public static string? EngineCommand(string line)
    {
        string[] words = line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0 || !words[0].Equals("/rc", StringComparison.OrdinalIgnoreCase)) return null;
        string verb = words.Length > 1 ? words[1].ToLowerInvariant() : string.Empty;
        string? panel = verb switch
        {
            "settings" or "set" => "Settings",
            "report" => "Report a problem",
            "miniremote" or "remote" => "Mini Remote",
            "itemcount" or "itemhud" => "Item Count",
            "itemtool" => "Item Tool",
            "tracker" => Engine.ImGuiBackend.Panels.TrackerFace.Title,
            "inventory" or "inv" when words.Length == 2 => "Inventory",
            "spellbar" => "Spell Bar",
            "sense" when words.Length == 2 => Engine.ImGuiBackend.Panels.SenseFace.Title,
            "map" or "worldmap" => "World Map",
            "dungeonmap" => "Dungeon Map",
            "lua" => "Lua",
            "monsters" or "damage" => "Damage",
            "items" => "Items",
            "nav" => "Nav",
            "meta" => "Meta",
            "loot" or "looteditor" => "Loot Editor",
            _ => null,
        };
        if (SkillsCommand(verb, words) is { } skills) return skills;
        if (verb == "sense" && words.Length > 2)
            return SenseCommand(line.Trim().Split((char[]?)null, 3, StringSplitOptions.RemoveEmptyEntries)[2]);
        if (verb == "spellbar" && words.Length > 2 && words[2].Equals("status", StringComparison.OrdinalIgnoreCase))
        {
            uint[][]? tabs = Engine.Compatibility.AcSpellFavorites.Tabs;
            string open = ImGuiPanelHost.IsOpen(Engine.ImGuiBackend.Panels.SpellBarFace.Title) ? "open" : "closed";
            return $"Spell bar window is {open}. " + (tabs == null
                ? "Log in first to read the spell bar."
                : Engine.UI.Data.SpellBarModel.DescribeTabs(tabs) + " (as the server sent them at login).");
        }
        if (verb is "inv" or "inventory" && words.Length > 2)
            return Engine.ImGuiBackend.Panels.InventoryFace.UseAcBags().Message;   // "/rc inv ac": AC's own bags
        if (panel != null)
        {
            // "/rc settings Buffing", "/rc miniremote tab pets": the panel opens (its tabs aren't here yet).
            bool toggle = words.Length == 2;
            OpenPanel(panel, toggle ? 2 : 1);
            return string.Empty;
        }
        if (verb == "dashboard")
            return DashboardCommand(words);
        return verb.Length == 0
            ? "RynthHost answers /rc for its windows (settings, report, miniremote, skills, ...)."
            : $"/rc {verb} isn't in RynthHost yet.";
    }

    /// <summary>
    /// "/rc dashboard [classic|modern|tab &lt;name&gt;]", as the engine's (RynthCoreChatCommands.DashboardCommand,
    /// with its replies): the RynthAi dashboard's look and the Classic look's tab, then the dashboard opens.
    /// RynthAi's "Classic look" menu item sends "/rc dashboard classic".
    /// </summary>
    private static string DashboardCommand(string[] words)
    {
        string title = Engine.ImGuiBackend.Panels.RynthAiFace.Title;
        string usage = Engine.Compatibility.ChatCommandReplies.Usage("dashboard");
        if (words.Length == 2)
            return "The RynthAi dashboard's look is " + (RynthAiDashboardState.Classic ? "Classic" : "Modern") + ". " + usage;
        bool classic;
        string? tabName = null;
        string arg = words[2];
        if (arg.Equals("tab", StringComparison.OrdinalIgnoreCase))
        {
            int i = words.Length > 3 ? Engine.Compatibility.ChatCommandReplies.ClassicTab(words[3]) : -1;
            if (i < 0) return usage;
            RynthAiDashboardState.SetClassicTab(i);
            Engine.ImGuiBackend.Panels.RynthAiFace.SwitchLook(classic: true);
            classic = true;
            tabName = Engine.Compatibility.ChatCommandReplies.ClassicTabNames[i];
        }
        else if (arg.Equals("classic", StringComparison.OrdinalIgnoreCase)) { Engine.ImGuiBackend.Panels.RynthAiFace.SwitchLook(classic: true); classic = true; }
        else if (arg.Equals("modern", StringComparison.OrdinalIgnoreCase)) { Engine.ImGuiBackend.Panels.RynthAiFace.SwitchLook(classic: false); classic = false; }
        else return usage;
        bool hasDashboard = ImGuiPanelHost.HasFace(title);
        // RynthAi's window, or this face while the look is Classic (StandsIn): whichever shows now.
        if (hasDashboard) OpenPanel(title, 1);
        return Engine.Compatibility.ChatCommandReplies.DashboardReply(classic, tabName, hasDashboard);
    }

    /// <summary>
    /// An engine face drawn in place of the plugin window of the same title: the engine's TakeOver the
    /// other way round. RynthAi's dashboard window takes the "RynthAi" panel's place, as in the engine;
    /// while the dashboard's look is Classic (the engine's RynthAiDashboardState, the file the player's
    /// in-game clients share) the engine's own face draws it, as it does in the game.
    /// </summary>
    public static bool StandsIn(string title) =>
        title.Equals(Engine.ImGuiBackend.Panels.RynthAiFace.Title, StringComparison.OrdinalIgnoreCase)
        && ImGuiPanelHost.HasFace(Engine.ImGuiBackend.Panels.RynthAiFace.Title)
        && RynthAiDashboardState.Classic;

    /// <summary>Whether the engine face <paramref name="title"/> is open.</summary>
    public static bool FaceOpen(string title) => ImGuiPanelHost.HasFace(title) && ImGuiPanelHost.IsOpen(title);

    /// <summary>Opens or closes the engine face <paramref name="title"/>.</summary>
    public static void SetFaceOpen(string title, bool open)
    {
        if (!ImGuiPanelHost.HasFace(title) || ImGuiPanelHost.IsOpen(title) == open) return;
        if (open) ImGuiPanelHost.Open(title); else ImGuiPanelHost.Close(title);
    }

    /// <summary>
    /// The engine's Skills commands (RynthCoreChatCommands): "/rc oracle-skills &lt;skills|attrs|progress|off&gt;"
    /// (RynthOracle says which Skills body its window embeds, and so that it has the tabs), "/rc skills
    /// [show|hide|toggle]" and "/rc progression" (Oracle's tabs when it has them, else the Skills panel).
    /// The reply, or null when the verb isn't one of them.
    /// </summary>
    private static string? SkillsCommand(string verb, string[] words)
    {
        string args = string.Join(' ', words, Math.Min(2, words.Length), Math.Max(0, words.Length - 2)).Trim().ToLowerInvariant();
        switch (verb)
        {
            case "oracle-skills":
                int tab = args switch
                {
                    "off" or "clear" or "none" or "-1" => -1,
                    "0" or "skills" or "skill" => 0,
                    "1" or "attrs" or "attributes" or "vitals" => 1,
                    "2" or "progress" or "progression" => 2,
                    _ => -2,
                };
                if (tab == -2) return "Usage: /rc oracle-skills <skills|attrs|progress|off>";
                Engine.ImGuiBackend.Panels.OracleSkillsEmbed.Announce();
                if (tab < 0) Engine.ImGuiBackend.Panels.OracleSkillsEmbed.Clear();
                else Engine.ImGuiBackend.Panels.OracleSkillsEmbed.SetActiveTab(tab);
                return string.Empty;
            case "skills":
                bool? show;
                switch (args)
                {
                    case "": case "toggle": show = null; break;
                    case "show": case "on": case "open": show = true; break;
                    case "hide": case "off": case "close": show = false; break;
                    default: return "Usage: /rc skills [show|hide|toggle]";
                }
                Engine.ImGuiBackend.Panels.SkillsRouting.SetOpen(show);
                return string.Empty;
            case "progression" or "progress":
                Engine.ImGuiBackend.Panels.SkillsRouting.Open(2);
                return string.Empty;
            default:
                return null;
        }
    }

    /// <summary>
    /// "/rc sense compact on|off | collapse on|off | view ... | addselected [contains] | import [file]", as the
    /// engine's (RynthCoreChatCommands.SenseLayoutCommand, with its replies). The import's result comes as a second
    /// line, once the file has been read.
    /// </summary>
    private static string SenseCommand(string args)
    {
        if (!SenseStore.Loaded)
        {
            SenseStore.EnsureLoadQueued();
            return "Can't change the Sense list or view yet: its settings are still loading. Try again in a moment.";
        }
        if (SenseLayout.IsAddSelected(args, out bool exactName))
        {
            SenseStore.AddSelected(out string message, exactName);
            return "Sense: " + message;
        }
        if (SenseLayout.IsImport(args, out string importFile))
        {
            SenseStore.ImportVirindiSense(importFile, (text, ok) => Engine.Compatibility.AcMainThreadQueue.EnqueueWriteToChat(
                "[RynthHost] Sense: " + text,
                ok ? Engine.Compatibility.ChatCommandReplies.OkChatType : Engine.Compatibility.ChatCommandReplies.FailChatType));
            return "Sense: reading the Virindi Sense list...";
        }
        SenseLayoutAnswer a = SenseLayout.Apply(args, SenseStore.Layout, ImGuiPanelHost.IsOpen(Engine.ImGuiBackend.Panels.SenseFace.Title));
        if (a.Ok) SenseStore.SetLayout(a.Next);
        return a.Reply;
    }

    /// <summary>
    /// What /rc opens and closes panels with: the host's whole SetPanelOpen (a plugin's window of that
    /// title first, as RynthAi's Meta and Loot Editor windows), else <see cref="PanelOpen"/>.
    /// </summary>
    public static Func<string, int, int> OpenPanel { get; set; } = PanelOpen;

    /// <summary>
    /// v89 SetPanelOpen for the engine's panels (UiKit's rules): mode 1 open, 0 close, 2 toggle, -1 ask.
    /// 1 open / 0 closed afterwards, -1 for no such panel.
    /// </summary>
    public static int PanelOpen(string title, int mode)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(title) || title.Length > UiKit.MaxKeyLength) return -1;
            title = PanelRouter.Canonical(title.Trim());
            if (!ImGuiPanelHost.HasFace(title)) return -1;
            bool open = ImGuiPanelHost.IsOpen(title);
            switch (mode)
            {
                case -1: return open ? 1 : 0;
                case 0: if (open) ImGuiPanelHost.Close(title); return 0;
                case 1: if (!open) ImGuiPanelHost.Open(title); return 1;
                case 2: PanelRouter.Toggle(title); return open ? 0 : 1;
                default: return -1;
            }
        }
        catch { return -1; }
    }

    // ── fonts ───────────────────────────────────────────────────────────

    /// <summary>
    /// True when the atlas must be (re)built before the next frame: never built, built into another
    /// context's atlas (a client that connected after another, in the same process: the fonts are
    /// static, so the last client to draw has them), the client's scale changed, or a text size
    /// changed (ImGuiFonts.RequestRebuild).
    /// </summary>
    public static bool FontsDue(ImGuiIOPtr io, float scale) =>
        (IntPtr)io.Fonts.NativePtr != _fontAtlas || _fontScale < 0f || MathF.Abs(scale - _fontScale) > 0.001f
        || ImGuiFonts.TakeRebuildRequest();

    private static IntPtr _fontAtlas;

    /// <summary>
    /// A client's context (and its atlas) is about to be destroyed. If the fonts were built into that atlas,
    /// forget it: the next context's atlas is very likely allocated at the same address (ImGui frees and
    /// allocates the same size), and <see cref="FontsDue"/> would then take that atlas as built: the new one never
    /// got the fonts, and ImGui's "Font Atlas not built" assert stopped rynth-host on the next NewFrame (the stock
    /// cimgui asserts with a message box). Seen as AdapterTests crashing or hanging now and then (2026-12-15); a
    /// player who relogs reconnects as a new client the same way.
    /// </summary>
    public static void AtlasGone(IntPtr atlas)
    {
        if (atlas != IntPtr.Zero && atlas == _fontAtlas)
        {
            _fontAtlas = IntPtr.Zero;
            _fontScale = -1f;
        }
    }

    /// <summary>The text sizes besides normal in the atlas now (ImGuiFonts).</summary>
    public static int BakedTextSizes => ImGuiFonts.BakedStepCount;

    /// <summary>At most this many text sizes besides normal are baked; RynthHost lowers it when the atlas is too big to send.</summary>
    public static int MaxTextSizes { get => ImGuiFonts.MaxBakedSteps; set => ImGuiFonts.MaxBakedSteps = value; }

    /// <summary>
    /// Builds the engine's atlas into <paramref name="io"/> at <paramref name="scale"/> (its pixels: io.Fonts.GetTexDataAsRGBA32),
    /// in at most <paramref name="maxBytes"/> of RGBA. When it doesn't fit, the letters are rasterized with fewer pixels:
    /// their sizes and the windows' layout stay the same, the text is only softer.
    /// </summary>
    public static void BuildFonts(ImGuiIOPtr io, float scale, int maxBytes = int.MaxValue)
    {
        long t0 = Stopwatch.GetTimestamp();
        float density = 1f;
        bool oversample = true;
        while (true)
        {
            io.Fonts.Clear();
            io.Fonts.Flags |= ImFontAtlasFlags.NoPowerOfTwoHeight;
            io.Fonts.TexDesiredWidth = 4096;
            ImGuiFonts.Build(io, scale);
            ImVector configs = io.Fonts.NativePtr->ConfigData;
            for (int i = 0; i < configs.Size; i++)
            {
                ImFontConfig* config = (ImFontConfig*)configs.Data + i;
                config->RasterizerDensity = density;
                if (!oversample) config->OversampleH = 1;
            }
            io.Fonts.Build();
            long bytes = (long)io.Fonts.TexWidth * io.Fonts.TexHeight * 4;
            if (bytes <= maxBytes || density < 0.1f) break;
            // First the sideways oversampling goes (half the width, hardly seen at this size), then the density.
            if (oversample) oversample = false;
            else density *= MathF.Min(0.95f, MathF.Sqrt((float)maxBytes / bytes) * 0.98f);
        }
        _fontScale = scale;
        _fontAtlas = (IntPtr)io.Fonts.NativePtr;
        ImGuiPanelHost.Scale = scale;
        _themeApplied = -1;   // the style's sizes follow the scale
        double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
        io.Fonts.GetTexDataAsRGBA32(out byte* _, out int w, out int h, out _);
        HostBridge.Log($"HostUi: font atlas {w}x{h} at scale {scale:0.##} in {ms:0} ms{(density < 1f ? $" (rasterized at {density:P0} to fit one frame)" : "")}.");
    }

    // ── a frame ─────────────────────────────────────────────────────────

    /// <summary>The hub's step: the sources the open drawers read are polled, queued commands run. Outside a frame.</summary>
    public static void Step()
    {
        if (InFrame) return;
        UiDataHub.Step();
        Engine.Compatibility.AcMainThreadQueue.FlushChat();
    }

    /// <summary>After ImGui.NewFrame: the theme is (re)applied when it changed.</summary>
    public static void BeginFrame()
    {
        InFrame = true;
        // The Skills panel's numbers: read while it draws (it asks each frame), at most twice a second.
        Engine.Compatibility.PlayerProgressHooks.Prefetch();
        // The Inventory panel's capture and its one item action (the engine runs it on AC's main thread).
        Engine.Compatibility.InventoryModel.MainThreadTick();
        HostIcons.NewFrame();
        RynthTheme.RefreshStyle(ref _themeApplied);
        float scale = ImGuiPanelHost.PlacementScale();
        if (_themeApplied < 0)
        {
            RynthTheme.Apply(ImGui.GetStyle(), scale);
            _themeApplied = 0;
        }

        long now = Stopwatch.GetTimestamp();
        if (_fpsStart == 0) _fpsStart = now;
        _fpsFrames++;
        double secs = (now - _fpsStart) / (double)Stopwatch.Frequency;
        if (secs >= 1.0)
        {
            Engine.D3D9.EndSceneHook.MeasuredFps = (float)(_fpsFrames / secs);
            _fpsStart = now;
            _fpsFrames = 0;
        }
    }

    /// <summary>The engine's own panels (none open unless a launcher opened one), then the frame is over.</summary>
    public static void EndFrame()
    {
        try { ImGuiPanelHost.DrawAll(); }
        finally { InFrame = false; }
    }

    /// <summary>
    /// Around a plugin window's draw: the window is "the panel being drawn" (RenderSettingsDrawer
    /// and PanelDragWithLastItem need one) and its fonts come from its text size (GetUiFont).
    /// </summary>
    public static PanelScope Panel(string title) => new(title);

    internal readonly struct PanelScope : IDisposable
    {
        private readonly string? _previous;
        private readonly int _previousStep;

        public PanelScope(string title)
        {
            _previous = ImGuiPanelHost.DrawingTitle;
            _previousStep = ImGuiFonts.CurrentStep;
            ImGuiPanelHost.DrawingTitle = title;
            ImGuiFonts.CurrentStep = ImGuiFonts.BakedStepNear(PanelTextScale.Get(title));
        }

        public void Dispose()
        {
            ImGuiPanelHost.DrawingTitle = _previous;
            ImGuiFonts.CurrentStep = _previousStep;
        }
    }

    // ── the plugin API's UI slots ───────────────────────────────────────

    /// <summary>v89 GetUiColor.</summary>
    public static uint UiColor(int token) => UiKit.GetUiColor(token);

    /// <summary>v89 GetUiFont: the font at the text size of the window being drawn, null outside a frame.</summary>
    public static IntPtr UiFont(int font) => UiKit.GetUiFont(font);

    /// <summary>v90 RenderSettingsDrawer: -1 outside a window's draw or for an unknown key.</summary>
    public static float SettingsDrawer(byte* key, float width, float room, int flags) =>
        UiKit.RenderSettingsDrawer(key, width, room, flags);

    /// <summary>v90 PanelTextSize: steps a window's text size by <paramref name="delta"/>; the size in % of normal.</summary>
    public static int TextSize(string title, int delta)
    {
        try
        {
            int step = PanelTextScale.Get(title);
            if (delta != 0)
            {
                step = Math.Clamp(step + Math.Clamp(delta, -10, 10), 0, PanelTextScale.SizeNames.Length - 1);
                PanelTextScale.SetForWindow(title, step);
            }
            return (int)MathF.Round(PanelTextScale.Factor(step) * 100f);
        }
        catch { return -1; }
    }

    /// <summary>v90 PanelScale: 0 asks, -1 follows the text size again, 30-250 sets the window's draw size.</summary>
    public static int DrawScale(string title, int percent)
    {
        try
        {
            if (percent == -1) PanelDrawScale.Set(title, 0);
            else if (percent > 0) PanelDrawScale.Set(title, percent);
            return PanelDrawScale.Get(title);
        }
        catch { return -1; }
    }
}
