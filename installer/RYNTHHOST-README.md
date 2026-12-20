# RynthHost (experimental)

RynthHost runs Rynth for game clients other than the Asheron's Call client, such as Mattekar. A
client that speaks RynthLink connects to it, and its character gets RynthAi, RynthNav and the
rest of the suite: their windows, chat commands and drawing in the world.

It is experimental. One RynthHost serves every client on the PC, each with its own windows.

## Starting it

- **From the client.** A client with a RynthCore option (Mattekar's "Load RynthCore plugins")
  connects to RynthHost by itself, and tries again every few seconds until one is running.
- **From the Start menu:** "RynthHost for Mattekar". Start it before or after the client: the
  order doesn't matter. A second start does nothing while one is running.
- **By hand:** `rynth-host.exe --ensure` in this folder.

Started either way, RynthHost stops by itself 5 minutes after the last client leaves (10 minutes
if none comes). `rynth-host.exe --stop` stops it at once. RynthCore's updates and its uninstaller
stop it before they change its files.

## Which plugins run

The plugins in `plugins\` here: RynthNav and RynthAi for every client, the others for clients
that ask for them (the client decides what it offers). In the game, `/rynth` lists them and
`/rynth off NAME` turns one off for your account.

## Where its files are

- **The plugins' settings and profiles:** `%LOCALAPPDATA%\RynthCore\link\`
- **Its log:** `%LOCALAPPDATA%\RynthCore\link\rynth-host.log`
- **How clients find it:** `%LOCALAPPDATA%\RynthCore\link.json` (written while it runs)

It listens on this PC only (127.0.0.1), with a new random key each time it starts.
