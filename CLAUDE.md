# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What this is

BudsSwitch is a Windows tray app that gives Galaxy Buds auto switch, battery, settings and a "Connect" card on a
PC that is not a Samsung one. The Windows program is one Native AOT executable (.NET 10, `win-x64`), written
straight against Win32 and GDI+ with no UI framework. It has been used on one pair of earbuds, one phone and two PCs, which is why
the documentation is strict about what was measured and what was only read.

The folder `portable/` builds the same sources for Linux and macOS as a second program, an experiment that has
never met real earbuds. The Windows program does not use anything in it.

## Commands

Run these from PowerShell in the repository root.

```powershell
$env:PATH += ';C:\Program Files (x86)\Microsoft Visual Studio\Installer'   # the Native AOT linker is found through vswhere
dotnet run -c Debug -- --selftest                                          # every check; the exit code is the number of failures
dotnet publish -c Release -o publish                                       # the executable that is released
dotnet run -c Debug -- --render nearby dark english out.png                # a picture of a card, the panel or a settings page
```

- There is no test framework. `SelfTest.cs` holds every check as `Check("Method_Scenario_Expected", condition)`
  and they all run together; there is no way to run one alone.
- The app is a `WinExe`, so a console shows nothing. To read the lines, pipe them:
  `cmd /c "bin\Debug\net10.0-windows10.0.19041.0\win-x64\BudsSwitch.exe --selftest 2>&1 | findstr FAIL"`.
- `--selftest` and `--render` exist only in a Debug build (`#if DEBUG`). Keep it that way: the released program
  carries no test or demo mode. The usage of `--render` is in the summary of `Preview.Render`.
- Only one copy runs at a time (a named mutex), so exit the installed app before starting a build by hand.
- Run the self-test before proposing a commit, and publish Release as well when `Native.cs`, the project file or
  anything touching the Windows Runtime changed: the checks run on the JIT build, the release is AOT.

## Architecture

- **One window thread.** `Program.cs` owns a hidden window that receives tray, timer and Bluetooth messages.
  Every window and all state shown to the user live on that thread.
- **Background threads only post.** `BudsWatcher` runs one thread per connection for the auto switch channel and
  one for the settings channel; `Nearby` is called on a Windows thread pool thread. None of them touches UI
  state: each packs what it knows into a window message (`MSG_*`, `WM_APP + 1..5`) and posts it.
- **Two Bluetooth channels and one advertisement.** `Smep.cs` builds and parses the auto switch channel's
  frames, `Settings.cs` models the settings channel and decides what may be sent (`SettingsChannel.MaySend`),
  `Nearby.cs` reads the Bluetooth LE advertisement behind the Connect card, and `BtAudio.cs` asks Windows' own
  audio drivers to connect. The parsers are pure functions so the self-test can feed them captured frames.
- **AirPods are heard on Windows and read on their own channel on Linux.** `AirPods.cs` reads the advertisement
  AirPods and Beats broadcast and finds paired Apple headsets by the maker number (Windows' registry, BlueZ's
  `Modalias`); `BudsWatcher` gives such a headset a session (`Session.Model`) and fills the same `BudsStatus`
  from what is heard, marked `Settings.Heard`. Where the system opens an L2CAP channel for a program
  (`IBluetooth.OpenL2cap`: BlueZ yes, Windows and macOS no), `RunPods` holds the headset's channel and `Aap.cs`
  reads exact levels, places and the listening mode from it; the stretches of listening stop while it is open.
  `Aap.MaySend` lists the four messages that may go to an Apple headset. Adding a fifth is the owner's decision,
  like a new message to Galaxy Buds, and the messages that claim a headset from another device are left out on
  purpose (see "AirPods" in `docs/PROTOCOL.md`). Never log a headset message's bytes: some carry serial
  numbers and other devices' addresses (`Aap.Describe`).
  While the headset is away the watcher listens all the time and offers it on the Connect card, or asks it over
  by itself when `BudsWatcher.PodsAuto` is on; only a headset that says it is connected to nothing is touched.
  With that switch on, `PcMedia` (Windows' media controls, or `portable/Mpris.cs` on Linux; events only) says
  when this PC plays, and a pair that is worn nearby and not in use elsewhere is asked over (`BringForMedia`).
  The Linux program hears through BlueZ's device discovery in short stretches (`Bluez.ListenForApple`);
  `PodsEar.CanListen` is false where nothing can hear (macOS), and everything that hangs on hearing asks it.
  `portable/checks/fake-bluez.py pods` and `fake-player.py` play BlueZ with AirPods and a media player.
  `portable/FakePods.cs` plays a pair, the air around it and its channel for `--hostcheck <folder> pods`.
  The Windows program sends them nothing: their channel (L2CAP) cannot be opened from a Windows program. None of
  it has met real AirPods: keep "AirPods" in `docs/PROTOCOL.md` and the README's section honest about that,
  and draw them with `--render connected pods` or `airpods`, and `--render panel channel` for the Linux view.
- **Drawing.** `Scene.cs` draws cards onto a `Canvas` (GDI+, per-pixel alpha) and holds the layout numbers;
  `Card`, `Panel`, `SettingsWindow` and `History` are layered windows that show such a canvas. `Preview.cs`
  renders the same code to a PNG, which is how the pictures in the README are made.
- **`docs/PROTOCOL.md` is the source of truth** for the wire formats and for what was measured on real
  earbuds. Read the relevant section before changing a parser, and update it in the same change.

## The Linux and macOS program

- **Same sources, other ground.** `portable/BudsSwitch.Portable.csproj` compiles the root's `Program`, `Card`,
  `Panel`, `SettingsWindow`, `History`, `BudsWatcher`, `Scene`, `Texts`, `Settings`, `Smep`, `Log`, `Nearby` and
  the constants and structures of `Native.cs` as they are. What Windows does for them is done there by
  `portable/Canvas.cs` (the same members as the GDI+ canvas, on Skia), `portable/Native.Avalonia.cs` (the Win32
  calls the windows make, carried out by Avalonia) and `portable/Native.Bluetooth.cs` (the Bluetooth and socket
  calls, carried out by `Bluez.cs` on Linux and `MacBluetooth.cs` on macOS). A window therefore has one source
  for every system.
- **macOS's Bluetooth is Objective-C.** `portable/mac/budsbt.m` puts IOBluetooth behind a few C functions and
  `MacBluetooth.cs` only declares them; the project builds the library with the system's clang, so it exists
  only in a build made on a Mac. IOBluetooth is used on the main thread alone, and the permission question goes
  through Core Bluetooth so that nothing waits on the main thread for the user's answer. No machine here has a
  Mac's radio: a change to that file is proven by `bs_check` (run by `--hostcheck`) and by the app's start on
  GitHub's machine, and by nothing else until someone runs it with earbuds.
- **`portable/packaging/make-mac.sh`** joins the arm64 and x64 programs into `BudsSwitch.app` and packs the
  disk image; the comments at its top say how it signs.
- **`#if WINDOWS` marks what only Windows has**: the imports in `Native.cs`, the registry, the Windows Runtime
  in `Nearby.cs`. A root file that gains a new Win32 call needs a body for it in `portable/Native.*.cs`, or the
  portable build stops compiling; build both before proposing a commit.
- **Commands**, from the repository root (PowerShell or a shell):
  `dotnet run --project portable -c Debug -- --selftest`, `-- --render ...` as above, and
  `-- --hostcheck <folder>` with `BUDSSWITCH_CHECK_DATA` set to a folder for that run's log. The host check opens
  the real windows in memory (Avalonia's headless platform), clicks and types, and saves what they showed; look
  at those pictures after changing `portable/Native.Avalonia.cs`. On Windows the portable build shares the
  installed app's log folder and its "only one copy" mutex, so run it there for `--selftest`, `--render` and
  `--hostcheck` only, never as the app.
- **`--hostcheck <folder> bluetooth` writes to whatever answers as BlueZ.** It refuses to run without
  `DBUS_SYSTEM_BUS_ADDRESS` pointing at a private bus, where `portable/checks/fake-bluez.py` plays BlueZ and the
  earbuds (`.github/workflows/ci.yml` shows the three lines). Never point it at a real system bus.
- **The Windows pictures must not change.** A change to a shared file is done when `--render` on the Windows
  build gives the same files as before it (render a set before and after and compare the hashes) and the
  self-test passes on both builds.
- The evidence rule covers this program too: the README's table says what ran where. Nothing about Linux or
  macOS is "works" until it ran there, and "ran against the stand-in" is said in those words.

## Rules of this project

### Anything sent to the earbuds

- The app sends only what "What it sends to your earbuds" in `README.md` lists, and `SettingsChannel.MaySend`
  refuses the rest in code. A new kind of frame is a write to someone's hardware: describe the frame and what it
  could do, and get the owner's go-ahead before it is sent even once.
- Factory reset, restart, pairing mode, firmware, debug and trace commands stay out of the code entirely.
- Tests on the real earbuds interrupt someone's audio. Ask before anything that connects, disconnects or moves
  them, say which windows open and which processes restart, and read the outcome from the log
  (`%LOCALAPPDATA%\BudsSwitch\budsswitch.log`; lines that start with `DIAG ` are diagnostics).

### Private values

- The log and any capture hold the earbuds' name, Bluetooth address ends, a serial number, an account value and
  an owner id. Mask them when printing log lines, and keep them out of the repository, commit messages and
  replies. The log itself is never committed.
- Captured frames used in `SelfTest.cs` are sanitized first: addresses end in `11 AA` (PC) and `22 BB` (phone),
  the phone's two values are `33 CC` and `44 DD`, and the checksum is recomputed.
- The app logs values longer than two bytes by length only and logs nothing of an advertisement. New log lines
  follow the same rule, because users attach this log to public issues.

### Evidence

- A sentence about behaviour says where it comes from: measured on real earbuds (with the date and how many
  times), read from a source or from firmware, or only rendered. One observation is written as one observation.
- When something was not tried, add it to "What was not measured" in `docs/PROTOCOL.md` or to "Known limits" in
  the README instead of leaving it out.
- A constant that came from a measurement carries a one-line comment with the numbers and the date, as the
  timeouts in `BudsWatcher.cs` do.

### Sources

- GalaxyBudsClient is GPL-3.0 and this project is AGPL-3.0: learn what a message means from it, write the code
  yourself, and credit the source in "Acknowledgements".
- Firmware files and disassembly stay out of the repository. Describe a finding in your own words.
- Use documented Windows APIs only, and name the Microsoft Learn page in the type's summary, as `BtAudio.cs`
  does. Declarations go in `Native.cs` with `LibraryImport`; the self-test checks structure sizes against the
  SDK headers.

### Interface

- After changing anything that is drawn, render it and look at the picture before calling it done: light, dark
  and `contrast`, Turkish and `english`. The cards are excluded from screen capture, so a screenshot shows
  nothing; `--render` is the only way to see one.
- Every text the user reads goes into `Texts.cs` in both languages. The self-test checks the contrast of each
  palette's colors (the `Palette_*` and `Readable_*` checks: 4.5 for text, 3 for graphics), so a new color pair
  needs a check there.
- The app does nothing while idle: no polling, no repeating timer, no animation that outlives its event, and no
  drawing resources held while nothing is on screen. A change that adds background work states its cost in
  memory and processor time, measured on the published executable.

### Code

- Constants are `UPPER_SNAKE`, private fields `_camelCase`, and every type and member has the narrowest access
  that works. XML doc summaries are one plain sentence about what the thing is for.
- Comments are ASCII English and exist for reasons the code cannot show: why this number, why this order, which
  failure made it necessary. Match the tone of the neighbouring comments.
- Prefer the smallest change: an expression, then a local function, then a private method on an existing type.
  A new type or file needs a reason that exists today.
- A deliberate shortcut is marked with a `ponytail:` comment that names its ceiling and what to do when it is
  reached.

### Documentation

- `README.md` and `README.tr.md` say the same thing; change both together. `docs/PROTOCOL.md` is English only.
- Size, memory and timing claims in the documentation are measured numbers. Re-measure them when a change could
  move them.

### Commits and releases

- Commit headers are Conventional Commits in English and describe the effect for someone using the app, for
  example `fix: the connect card no longer appears twice`. Show the header and body to the owner and wait for
  approval before committing.
- Stage files by name. Untracked files such as new sources and pictures under `docs/images` are easy to miss.
- Every push to `main` runs `.github/workflows/ci.yml`. If `<Version>` in `BudsSwitch.csproj` names a version
  with no release yet, that same run publishes a public release. Change the version only in the commit that is
  meant to be released, and say so when asking for approval.
- A release is the Windows program, the Linux `.deb` and `.tar.gz`, the macOS `.dmg` once Apple notarized it,
  and `SHA256SUMS.txt`; when the Linux or the macOS job failed, nothing is released. Its text is the version's section of `CHANGELOG.md` followed by the download table; the run
  fails when that section is missing, so write it in the commit that changes the version. Every run, on any
  branch, makes the same files and text as its `release` artifact: look at that before a release.
- The macOS app is released only signed and notarized. The workflow signs it when the repository has the
  secrets `DEVELOPER_ID_P12`, `DEVELOPER_ID_P12_PASSWORD` (a Developer ID Application certificate), `NOTARY_KEY`,
  `NOTARY_KEY_ID` and `NOTARY_ISSUER_ID` (an App Store Connect API key); without them the disk image has an ad
  hoc signature, its artifact is named "not for release" and the release leaves it out. A run that lacks a
  promised file stops at "Assemble the release" and publishes nothing: re-run the failed jobs.
- Tags and releases are made by the workflow. Force pushes and hand-made tags need the owner's explicit request.
- The repository's local git identity is a GitHub noreply address. Commit from the command line with it, not
  through GitHub's web editor, which would publish the account's real address.
