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
more font set in the atlas, and the atlas goes to the client in one frame (16 MiB at most; 4096x421 at 100 %). The
other engine panels the dashboard opens (Lua, Monsters, the maps, Items, Mini Remote, Report a problem, ...) are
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

Not there yet: the other engine panels themselves (chat, RynthNav's panels, Lua), the Classic look (it
needs the retail sprites), the engine's toolbar (the "Rynth" bar stands in), item and spell icons (`GetIconTexture`
stays empty), saved window places, pop-outs, and the engine's look for more than one client per process (HostUi is
static: the client that attached last has it).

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

## Tests

`tools/AdapterTests`: both ends in one process over the loopback address, offline. With
`RYNTH_ADAPTER_PLUGIN` set to a plugin dll it also runs that plugin over the socket against the
captured session (`RYNTH_ADAPTER_COMMANDS`, default `/ra help|/ra start`).

## Not there yet

- Panels need a client that offers `"ui"` and draws what it is sent (see below); headless draws nothing.
- The API functions the headless host leaves empty (vendor, trade, salvage panel, 3D navigation lines,
  server messages) are empty here too: about 34 that RynthAi calls (first count).
- RynthAi reads the retail client's memory directly for the fellowship and the game clock; those parts
  don't work here. (This list moved here from the RynthLink spec's open questions: it is Rynth's work,
  not the protocol's.)
- Connecting after the character is already in the world: a client that offers `replay` (above) can send its history;
  otherwise the login is missed and Rynth asks for a relog. No client does this against a live server yet.
