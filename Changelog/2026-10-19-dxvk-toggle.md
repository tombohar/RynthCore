# Opt-in DXVK in the launcher: pinned to 3.1.1, hash-verified

Branch `feature/dxvk-toggle`, from `integration/pr-fixes-2026-10-18`. Not deployed, not released, not in any installer.

Silentkelpie's launcher DXVK toggle (RynthCore PR #6, commit 7), reworked so the launcher can only ever
install one DXVK build and only on request. His engine half (`DxvkDetection` + the software-overlay
preference) is here too.

## What

- **Launch Behavior -> Enable DXVK (Vulkan D3D9)**, off by default (`AppSettings.EnableDxvk`), plus a
  **Fetch DXVK 3.1.1** button and a status line. When on, each launch puts DXVK's x32 `d3d9.dll` next to
  `acclient.exe`; unticking removes it. Takes effect on the next AC launch.
- **Pinned.** DXVK 3.1.1, `dxvk-3.1.1.tar.gz` from github.com/doitsujin/dxvk, size 18041512, SHA-256
  `40565b4a...54e608`. No "latest" lookup. HTTPS only, redirects only to GitHub's release hosts
  (github.com, objects/release-assets/github-releases.githubusercontent.com), 5 minute timeout, 40 MB cap.
- **Verified before use.** Size and SHA-256 are checked before anything is extracted; a mismatch deletes
  the download and installs nothing (the launcher says so). Only `x32/d3d9.dll` is read out of the
  archive (entry names never become paths; a traversal-style name rejects the archive). The extracted
  DLL's SHA-256 goes into `Runtime\dxvk\manifest.json` and is checked again before every apply, so a
  tampered cache copy is never copied into a game folder.
- **Downloads only when asked:** the Fetch button, or ticking Enable with no verified cached copy. Never at
  launch, never at install time, never in the installer (`Build-Installer.ps1` untouched).
- **Apply / remove.** A marker (`d3d9.dll.rynthcore-dxvk.json`, holds the hash written) says what is ours;
  only that copy is ever removed. A `d3d9.dll` the user had is renamed `d3d9.dll.rynthcore-preexisting` and
  restored on untick; if that name is taken or a foreign DLL changed after ours, nothing is touched.
  Locked / read-only files and unwritable folders are skipped with a message; launches in several
  launcher threads or processes are serialised (in-process lock + a named mutex per game folder).
  No `dxvk.conf` is written (Silentkelpie's wrote one with `presentInterval`; a conf stays a manual choice).
- **Engine.** `DxvkDetection` probes the loaded `d3d9.dll`; for DXVK or any non-system copy the Avalonia
  overlay stays on CreateTexture + LockRect. Nothing in it can throw into the render path, and DXVK logs
  one line: `DxvkDetection: DXVK detected - <product> @ <path>`.
- `scripts\Fetch-Dxvk.ps1` does the same pinned, verified fetch from a shell (same cache layout).
  `docs\DXVK_TEXTURE_SMOKE.md` is the short smoke checklist.

## Tests

`tools\LauncherSettingsTests` (`DxvkTests.cs`, offline: synthetic tiny tar.gz archives, a fake HTTP handler,
temp folders): good archive accepted; wrong hash, wrong size, oversize, path traversal, missing
`x32/d3d9.dll`, symlink, empty and corrupt archives rejected with nothing installed; redirects to foreign
hosts / http refused; apply places the DLL and marker and nothing else; remove deletes only our copy; a
pre-existing `d3d9.dll` is parked and restored; a tampered cache is refused; locked, read-only and
unwritable cases; 16 concurrent applies in one process and 6 across processes.
