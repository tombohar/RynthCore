# RynthHost: Rynth for other clients

`rynth-host` (RynthHost) runs RynthCore plugins as a separate program for a character that somebody else's
client is playing. The client keeps its server connection, movement and drawing; a small RynthLink client in it
copies the server's messages to Rynth and does what Rynth asks (send a game action, press a movement
key, print a line). Protocol and guide for client makers: the `RynthLink` repository (SPEC.md).

It is the headless client's plugin host on a different session:

| Part | File |
|---|---|
| What the host needs from a session | `src/RynthCore.Headless/Session/GameSession.cs` |
| A session fed by a connected client | `src/RynthCore.Headless/Adapter/RemoteSession.cs` |
| Listener, token, one host per client | `src/RynthCore.Headless/Adapter/AdapterServer.cs` |
| Protocol and the client side (stand-alone, copied to `RynthLink`) | `src/RynthCore.Headless/Adapter/RynthLinkClient.cs` |
| The headless client as a client of it | `src/RynthCore.Headless/Adapter/HeadlessRelay.cs` |
| Panels: the plugins' ImGui windows as draw data for the client | `src/RynthCore.Headless/Adapter/RemoteUi.cs` |
| The program | `src/RynthCore.Adapter.Cli` |

Plugins are the same managed x64 builds the headless client loads (see HEADLESS.md).

## Run it

```powershell
dotnet run -c Release --project src\RynthCore.Adapter.Cli -- --plugin <plugins>\RynthAi\RynthCore.Plugin.RynthAi.dll
```

It listens on 127.0.0.1 only and writes its port and a random token to
`%LOCALAPPDATA%\RynthCore\link.json` (`--discovery` to change it). Plugin files go to
`%LOCALAPPDATA%\RynthCore\link` (`--suite-dir`).

**Optional plugins** (2026-12-13, RynthLink draft 0.5). `--plugin` names a plugin every client gets (RynthAi,
RynthNav). `--optional-plugin` names one a client gets only when its HELLO asks for it by name (`"plugins":
["RynthSort"]`; the name is the file's without `RynthCore.Plugin.` and `.dll`). So the rest of the suite can ship
with rynth-host without any client or server getting it unasked: whoever makes the client decides. HELLO_ACK says
what runs (`plugins`) and what could be asked for (`optionalPlugins`). A plugin whose needs the client doesn't offer
isn't started (`AdapterPlugins.Needs`: RynthVision needs `draw3d`, which no client offers yet); the log says why.
The choice is made once per connection. Logic: `src/RynthCore.Headless/Adapter/AdapterPlugins.cs` (pure); tests:
AdapterTests "optional plugins" (no captured session needed).

**The player's switch.** `/rynth` lists this client's plugins, on or off; `/rynth off NAME` stops one for that account
at once and at every later connection, `/rynth on NAME` starts it again. Every client is told `/rynth` is Rynth's
(`commandPrefixes`). The client still decides what is offered; the player can only take away. Saved per account
(the HELLO's account name) in `plugins-off.json` in the suite folder (`Adapter/PluginSwitches.cs`); HELLO_ACK's
`plugins` leaves out what is off. Test: AdapterTests "the player's plugin switch".

Each plugin's own chat words go to the client in HELLO_ACK's `commandPrefixes` when it runs (`AdapterPlugins.Prefixes`:
`/rsort`, `/lua`, `/ro`, `/rn`, `/rdef`, `/ginv`, `/rv`). The headless client asks with `--link-plugin NAME`. Every
RynthSuite plugin builds for rynth-host unchanged (x64, managed: the same `dotnet publish` switches as RynthAi's).

A whole loop against a real server, with our headless client standing in for a third-party one
(start `rynth-host` first):

```powershell
dotnet run -c Release --project src\RynthCore.Headless.Cli -- --host <host> --port 9000 --launcher-account <name> --link --command "/ra start" --stay 120
```

## Panels

A client that offers `"ui"` gets the plugins' own ImGui windows (RynthAi's Mini Remote and HUDs, whatever a plugin
draws in `RynthPluginRenderOverlay`) as UI_FRAME draw data, 30 frames a second while it says they are visible, and
sends its mouse and keys back as UI_INPUT. `RemoteUi` owns one ImGui context per client and hands it to the plugins as
`Host.ImGuiContext`; it runs on the thread that ticks the plugins. A frame equal to the last is not sent, and a client
that is behind is skipped. Show the Mini Remote with `/ra remote show`.

**Plugin windows.** A plugin that lists windows in its sections manifest (`RynthPluginGetSectionsJson`, `"windows"`)
gets them hosted too: `RemoteWindows` reads each running plugin's manifest every 2 s with the engine's own parser
(`UI/Sections/SectionManifest.cs`, linked in), puts a window on screen for each entry that names no game server, and
calls the plugin's `RynthPluginRenderEmbed(surface, w, h, &wantW, &wantH)` inside it, as the engine's panel host does.

**Script windows** (API v71, 2026-12-13). The windows RynthSort, RynthDefective, RynthInventory (Global Inventory),
RynthOracle and RynthLua build as display lists (`UiSubmit`/`UiPollEvents`/`UiGetInfo`) are replayed by the engine's
own code, linked into HostUi (`ScriptWindowRegistry`, `DisplayListParser`, `ScriptWindowReplay`, `ScriptWindowFace`);
`HostScripts` (`Shims/ScriptWindows.cs`) keeps one owner per plugin name, and `PluginHost` says which plugin is being
called, as the engine's dispatch does. Those the engine puts on its bar (its Scripts menu and its own buttons) are
buttons on the host's bar. A plugin that fails or stops loses its windows. Oracle's Skills, Attributes and Progress
tabs embed the engine's Skills body, as in the engine (see Skills below).

**Icons** (2026-12-13). Script windows' pictures and `GetIconTexture` (v90: icon, object, spell, UI picture, font
sheet) are decoded from the client's `client_portal.dat` with the engine's own decoder (`HostIcons.cs`); a texture is
an id in the draw data, and RemoteUi sends its RGBA (UI_TEXTURE, op 1) to each client the first time a frame uses it.
At most 16 decodes a frame (a grey box meanwhile), 512 pictures kept, ids never reused. Without a portal dat that
rynth-host can read (the HELLO's dat folder, `--ac-folder`, or the default install) the boxes stay grey. The registry is
static, so two clients running the same plugin share its windows (the last one to draw has them).
That is how RynthAi's dashboard (`window:dashboard`) draws. It keeps the manifest's `takeOver` (open to begin with,
and once the player closes it, it stays closed), `chrome: "none"`, `fitHeight`, `edgeToEdge` and `corner`; a window
whose plugin fails is asked again every 5 s. A small bar at the top left ("Rynth") has a button for each window the
manifest puts on the bar, so the player opens and closes windows with a click, no client change and no typing.
For this the host fills the slots a plugin checks before it lists such windows: `SetPanelOpen` (by window title),
`PanelDragWithLastItem` (the window follows a drag of its own title row), `SetPanelPopOut` as "no separate window",
and `PanelTextSize` (`RynthCoreHost.HasFramelessWindows` needs all three).

**The engine's look** (2026-12-10, `src/RynthCore.HostUi`). The engine's dashboard code, fonts and theme are compiled
into rynth-host as source (linked engine files plus stand-ins under `Shims\`, which keep the engine's namespaces), and
`Adapter/HostUiLink.cs` points them at the host's plugins. So the host fills `GetUiColor` (the player's `theme.txt`),
`GetUiFont` (the engine's atlas: Segoe UI, Cascadia Mono, Barlow, the Phosphor icons, baked at the client's scale and
sent as UI_TEXTURE 1), `RenderSettingsDrawer` (the dashboard's Ranges, Patrol and My settings drawers, which read
RynthAi's settings through its exports as in the engine), `PanelTextSize` and `PanelScale`. Each plugin window is drawn
as "the panel being drawn" (`HostDashboard.Panel`), so its text size picks its fonts. Text sizes are rynth-host's own
(`%LOCALAPPDATA%\RynthCore\rynth-host\panel_text_size.txt`) and draw sizes last for the run only: every size is one
more font set in the atlas, and the atlas goes to the client in one frame (16 MiB at most; 4096x421 at 100 %). An atlas that would be bigger
(a sharp display, large text sizes) is rasterized with fewer pixels until it fits (`HostDashboard.BuildFonts`): sizes and
layout don't change, the text is softer. The
other engine panels the dashboard opens (Lua, the maps, Mini Remote, Report a problem, ...) are
placeholder windows with the engine's titles, and the `/rc` commands it sends for them (`/rc report`,
`/rc miniremote ...`) open them (`HostDashboard.EngineCommand`; a plugin window of the same title comes first,
`HostDashboard.OpenPanel`).

**Settings** is the engine's own face (`SettingsFace`, RynthAi's Advanced Settings with the search box), linked like the
dashboard; it reads and writes RynthAi's settings through its exports, as in the engine. The Game Client and Hotkeys
tabs only mean something inside acclient.exe, so rynth-host leaves them out (`SettingsHostTabs.Hidden`, set before
the schema's first use; the engine never sets it). The Interface tab's theme and text sizes work; its rows for the
engine's toolbar, the retail UI and pop-outs change stand-ins.

**Items and Monsters** are the engine's own faces too (`ItemsFace`; `DamageFace` and `DamageDetailFace`, which the
"Monsters" button opens), linked the same way and reading RynthAi through its exports.

**Skills** (`SkillsFace`, its Progression tab and `OracleSkillsEmbed`, linked unchanged; 2026-12-13) shows the
character's skills, attributes, vitals and progression from the headless world (`HostContext.ReadProgress`: ranks, XP
spent, base and buffed as the character sheet has them, level, credits, XP) and its stat buffs. The skill names,
icons, train prices and XP tables come from the client's portal dat through rynth-host's own dat reader
(`Dat/SkillTable.cs`, the 0x0E000018 XpTable; the engine's `SkillsData.cs` isn't linked because it looks for the dat
next to acclient.exe, `Shims/Skills.cs` stands in). Raising and training go out as the client's game actions
(0x0045 attribute, 0x0044 vital maximum, 0x0046 skill, 0x0047 train, each u32 stat + u32 amount) through the same
`HostContext.SendTraining` the plugin API's v79 slots use (`GetTrainingInfo`, `Raise`, `TrainSkill`,
`Host/HostApi.Training.cs`), with the engine `TrainingApi`'s checks (in the world, today's cost, enough XP or credits,
one in flight until the XP or credits move, 5 s at most). Unlike the engine the numbers are read when asked (never
stale) and there is no portal-space hold. Aelrynth mastery rows never show (never Aelrynth here). `/rc skills
[show|hide|toggle]`, `/rc progression`, and RynthOracle's `/rc oracle-skills skills|attrs|progress|off`.

**Inventory** (`InventoryFace` and its parts, `InventoryModel`, `InventoryOrder`, the attribute filter and the
loot-rule dialog, linked unchanged; 2026-12-13). The model reads the character's items through the client hooks it
calls, which `Shims/Inventory.cs` answers from the headless world (`HostContext.Inventory.cs`: main pack, side packs,
worn; each item's header through `ObjectProps`; burden, pyreals and Strength for the capacity), and the server's
order of each pack comes from this client's messages (`InventoryOrder.Observe`, as the engine reads them). Its item
actions go out through the Act* methods the plugin API uses (use, move or put at a slot, split, wield, give, select;
drop is `ActDrop`, 0x001B), one at a time, ending on the effect, the server's refusal or the timeout, as in the
engine without AC's pending-request gate (there is none here). Item icons are the portal dat's (`HostIcons`). Not
here: AC's own bags (`/rc inv ac` says so), drags to and from AC's windows and pop-outs, buying from a vendor
through the panel, the Aelrynth vault, and the retail sprites of the Classic look (it draws without them). The look,
size and attribute filter are kept as the engine keeps them, in rynth-host's own copy
(`%LOCALAPPDATA%\RynthCore\rynth-host\inventory_settings.txt`, so a second process never writes over the game's). `/rc inv` / `/rc inventory` opens and closes it.

**Item Count, Item Tool and the Spell Bar** (2026-12-13; the engine's faces, linked unchanged). Item Count's lists are
kept as the engine keeps them, in rynth-host's own `rynth-host\item_huds.txt` (per character: `<world>/<character>`, the world name the server reports, where the engine
uses the launcher's server name) and its counts are the Inventory model's view. Item Tool is RynthAi's chest looter
and Quick give through its exports (`RynthPluginGetItemToolJson` / `RynthPluginItemToolCommand`), as in the engine.
The Spell Bar shows the eight tabs of spell favourites as the server's PlayerDescription sent them at login (the
engine reads AC's own lists live, so a change made in AC's bar shows here at the next login), and a click casts as
AC's bar does (`HostContext.CastFromBar`: a spell cast on yourself on you, any other on the selected target, none
selected: AC's "You must select a suitable target" and nothing sent). AC's own bar (its open tab, hiding it) isn't
here; the tab shown lasts for the run. `/rc itemcount`, `/rc itemtool`, `/rc spellbar [status]`.

**Lua** (`LuaFace`, linked unchanged): RynthLua's scripts through its exports (`RynthPluginGetLuaJson`,
`RynthPluginSendLuaCommand`; live reload through its remote command): the Scripts tab (run, stop, restart, autostart,
each script's console and a line run inside it) works. The Editor tab's coloured editor is our x86 cimgui's
(`RynthTE_*`); ImGui.NET's x64 cimgui has none, so the tab says the editor is unavailable, as on an engine without it.
`/rc lua`.

**The Meta, Loot Editor and Nav** windows are RynthAi's since 2026-12-10 (RynthSuite `Editors/`, `RynthAiPlugin.Editors.cs`):
the engine's faces moved into the plugin, declared with the engine panels' titles and `"takeOver"`. Here they are
ordinary plugin windows, closed to begin with (`RemoteWindows` opens a takeover window at start only when it has a bar
button, as the dashboard has). The text editor of the Meta's Source view is the engine's cimgui build's (`RynthTE_*`);
ImGui.NET's x64 cimgui has none, so Source falls back as it does on an engine without it. The Nav window (Route,
Follow, Patrol, Hunt tabs) reads RynthAi's nav JSON and the settings its tabs show, and saves only the fields it
changed (`Editors/NavSettings.cs`), as the engine's face saved through `SettingsCommands`.

**Patrol and Hunt** need RynthNav loaded beside RynthAi (an x64 managed build, as for RynthAi): the hunt plans its
walks through RynthNav's path interface, and both walk through the client's `move`. The dungeon patrol reads the cell
data from the AC folder RynthAi finds itself (default `C:\Turbine\Asheron's Call`); RynthNav's tiles come from
`C:\Games\RynthCore\NavData` unless `RYNTHNAV_NAVDATA` or `%APPDATA%\RynthCore\rynthnav.json` says otherwise.

Chat stays a placeholder: the engine's face is ~4,000 lines over six more data files, and it doesn't link alone. Its
input line is Win32Backend's keystroke capture in AC's window (none here), it hides AC's own chat box (ChatHooks), and
its settings menu carries the Discord relay (`UI/Data/Discord`, a webhook/bot client that would post from rynth-host
with the player's shared `rynthchat_settings.json`). Bringing it in means a host input path and a relay that stays off,
not shims.

Not there yet: the other engine panels themselves (chat, RynthNav's panels), the engine's toolbar (the "Rynth" bar stands in), saved window places, pop-outs, and the engine's look for more than one client per process (HostUi is
static: the client that attached last has it).

## The client's data folder (API v103, 2026-12-14)

Plugins that read the game's .dat files themselves (RynthVision's terrain for slopes and water, RynthAi's line of
sight and spell components) used to look in the running program's folder: acclient.exe's in the game, but
rynth-host.exe's here. `GetClientDataFolder` (v103; it was v102 until this branch met the release line, where v102 is
SetMotionSpeed; the SDK's `HasClientDataFolder` / `GetClientDataFolder()`) answers
the folder instead: the engine acclient.exe's, rynth-host the one it also uses for icons (`HostContext.DatFolder`:
`--ac-folder` if given, else the client's HELLO `datDir`, else the default install; taken only if it has a
client_portal.dat). A plugin falls back to its own search on an older host or an empty answer. rynth-host reports
API 103: the slots it leaves empty between 92 and 103 (v102's SetMotionSpeed among them) are zero, and the SDK's checks look at the slot as well.

## Shapes in the world (capability `draw3d`, draft 0.5)

The Nav3D slots (RynthAi's and RynthNav's route lines and rings, RynthVision's slopes and water) and the camera
slots (WorldToScreen, GetViewportSize) are filled (`Host/HostContext.Draw3D.cs`). PluginHost clears the shapes
before the plugins tick, as the engine's pump does; after the tick a client that offers `draw3d` is sent DRAW3D
(0xC0) when they changed: the player's landblock, then the shapes in its frame (D3D axes, metres from its
south-west corner). An empty set clears them. The client's CAMERA (0x0D: its landblock, view-projection for row
vectors, view size) is what WorldToScreen projects with, shifted by the landblocks between. Without `draw3d` the
shapes go nowhere and WorldToScreen answers 0. Test: AdapterTests "shapes in the world (draw3d)".

## Late attach and action results (protocol draft 0.4)

Two optional features, listed in `HELLO_ACK`'s `features`; a client uses one by offering the capability of the same name.

**`replay`.** A client that connects after the character is in the world sends its kept history between
`REPLAY_BEGIN` and `REPLAY_END`. `AdapterConnection` builds the world from it with `HostEvents.Suppressed` set, so the
plugins hear nothing for old chat or objects, and holds the `HostBridge` back; at the end the bridge sees a character
in the world and delivers the login once, which announces every known object (`PluginHost.DeliverLogin`), as for a
plugin loaded into a running client. A replay on a connection that is already in the world starts that character
over. One that is never ended is ended after `AdapterServerOptions.ReplayTimeoutMs` (30 s).

**`action_results`.** `RemoteSession.SendAction` sends `SEND_ACTION_TRACKED` with an id and remembers the type of the
last 256. A busy, refused or failed `ACTION_RESULT` raises `GameSession.ActionFailed`; `HostContext.OnActFailed` takes
back the busy count a use or cast added (no use-done will come) and records the code as the last weenie error, busy with
no code as `YoureTooBusy` (0x1D). Plugins already returned from the call by then; they see it as an error and a busy
decrement.

## Trade, vendors and the salvage panel (2026-12-13)

rynth-host keeps what the engine reads from the client, from the server's messages, and sends the game actions
itself (`Host/HostContext.Trade.cs`, `.Vendor.cs`, `.Salvage.cs`), answering the plugin API as the engine does:
- **Trade** (v72): the window's state from the trade events 0x01FD..0x0208; Open 0x01F6, Add 0x01F8, Accept
  0x01FA (with the client's packed Trade object, as Trade::Pack writes it), Decline 0x01FB, Reset 0x0204, Close 0x01F7.
- **Vendors** (v67): the vendor and its list from ApproachVendor 0x0062; Buy 0x005F and Sell 0x0060 after the
  engine's checks (funds, room, burden). A vendor closes on teleport, logout, or 10 m away (our guess).
- **Salvage panel**: using a carried UST opens it; AddItem keeps carried items; Execute sends one Salvage 0x027D.
Layouts were checked against the AC client; none has been tried on a live server yet. Tests: HeadlessHostTests
"trade", "vendor", "salvage panel".

## Tests

`tools/AdapterTests`: both ends in one process over the loopback address, offline. With
`RYNTH_ADAPTER_PLUGIN` set to a plugin dll it also runs that plugin over the socket against the
captured session (`RYNTH_ADAPTER_COMMANDS`, default `/ra help|/ra start`). With `RYNTH_ADAPTER_SUITE` set to a
folder of x64 plugins (`<folder>\<Name>\RynthCore.Plugin.<Name>.dll`) a client asks for all of them as optional plugins:
each must start, survive its commands and draw its script windows. `RYNTH_ADAPTER_UI_PNG` saves what was drawn.

## Not there yet

- Panels need a client that offers `"ui"` and draws what it is sent (see below); headless draws nothing.
- The API functions the headless host still leaves empty are empty here too: server messages, the radar
  rectangle, keymap and camera actions, monster health plates, ambient light, the web panel. Vendor, trade, the
  salvage panel, training, icons and the 3D slots are filled (2026-12-13).
- RynthAi reads the retail client's memory directly for the fellowship and the game clock; those parts
  don't work here. (This list moved here from the RynthLink spec's open questions: it is Rynth's work,
  not the protocol's.)
- Connecting after the character is already in the world: a client that offers `replay` (above) can send its history;
  otherwise the login is missed and Rynth asks for a relog. No client does this against a live server yet.
