# BudsSwitch

Auto switch for Galaxy Buds on a Windows PC that is not a Samsung one, with battery, status and the earbuds'
own settings in the tray.

[Türkçe](README.tr.md)

<p align="center">
  <img src="docs/images/settings-noise-dark.png" width="760" alt="The settings window: the earbuds with their battery levels on the left, the noise control modes and their settings on the right">
</p>

## Why

Samsung turns on Auto switch only for its own phones, tablets and PCs. The earbuds keep a flag for each device
that connects to them; without that flag they drop the first device when a second one connects. BudsSwitch
writes the flag on the PC's behalf every time the earbuds connect, so sound moves between the phone and the PC
without reconnecting by hand.

It started as that one message and grew into a small tray app, because once the PC is a first-class device you
also want to see the battery and change noise control from it.

## What it does

- **Auto switch.** Writes the auto switch flag on every connection (the earbuds do not keep it).
- **Notifications that stay out of the way.** A card when the earbuds connect, a strip when sound moves to this
  PC, a warning when an earbud drops below 15%. They never take keyboard focus, do not appear over full-screen
  apps and are excluded from screen capture.
- **Tray panel.** Battery of each earbud and the case, what is charging, where each earbud is (in ear, out,
  in the case), who has the sound, and noise control.
- **Earbud settings.** Noise control, ambient sound, equalizer, balance, touch controls, call options, find my
  earbuds and the fit test, in a window of their own. A value you pick shows at once with a small spinner; it
  turns into a check mark when the earbuds confirm it and goes back if they do not answer within three seconds.
- **History.** Connections, drops and switches by day, read from the app's own log.
- **Small.** One native executable of about 2 MB, no runtime to install, no UI framework, no packages. Nothing
  is polled: Windows wakes the app when a Bluetooth device connects or disconnects.
- **Turkish and English.**

<p align="center">
  <img src="docs/images/panel-dark.png" width="300" alt="The tray panel with both earbuds charging in their case">
  &nbsp;&nbsp;
  <img src="docs/images/card-connected-dark.png" width="300" alt="The card that appears when the earbuds connect">
</p>

<p align="center">
  <img src="docs/images/settings-touch-light.png" width="760" alt="The touch controls page in the light theme">
</p>

## Status

This is a personal project that has been used and measured on exactly one setup:

| | |
|---|---|
| Earbuds | Galaxy Buds2 Pro |
| Phone | Galaxy S24 FE |
| PC | Windows 11, one Realtek RTL8852AE Bluetooth adapter |

Nothing else has been tried. The app finds the earbuds by the word "Buds" in their paired name, so other models
will be picked up, but settings are offered only when the status message has the Buds2 Pro layout.
Reports from other models are welcome.

Not everything was verified on the real earbuds. [docs/PROTOCOL.md](docs/PROTOCOL.md) lists, message by message,
what was changed on them and seen to come back, and what only ran in tests.

## Install

1. Pair the earbuds with the PC in the Windows Bluetooth settings.
2. On the phone, keep **Auto switch** and **Seamless earbud connection** on in the earbuds' settings.
3. Download `BudsSwitch.exe` from the [latest release](https://github.com/furkanisikay/BudsSwitch/releases/latest),
   put it in a folder where it can stay, and run it. It is one file and needs no .NET installation. The first run
   asks whether it should start with Windows.
4. If Samsung's "Galaxy Buds" app for Windows is running, close it: it holds the channel the settings go
   through. Auto switch and the notifications work either way; without that channel the panel only shows the
   noise control mode and has no settings, case battery or charging marks.

The file is not code-signed, so Windows may warn the first time you run it ("Windows protected your PC"): choose
**More info**, then **Run anyway**. Each release is built on GitHub from the source in this repository; with the
[GitHub CLI](https://cli.github.com) you can check that before running it:

```powershell
gh attestation verify BudsSwitch.exe --repo furkanisikay/BudsSwitch
```

To remove it: turn "Start with Windows" off in the panel and choose Exit, then delete the executable,
`%LOCALAPPDATA%\BudsSwitch` and the registry key `HKCU\Software\BudsSwitch`.

## Using it

| When | What you see |
|---|---|
| The earbuds connect to the PC | A card at the bottom of the screen: name, both earbuds, battery levels |
| Sound moves from the phone to the PC | A short strip in the same place |
| An earbud drops below 15% | The same strip in red, once per connection |
| You click the tray icon | The panel: batteries, case, charging, where each earbud is, noise control, and the rows that open settings and history |
| You reach the tray icon with the keyboard | The same choices as a standard Windows menu, with every earbud setting in submenus |

The tray icon is a faint outline while the earbuds are away, an outline while they are connected and another
device has the sound, filled while this PC has it, and gets a red dot when an earbud is below 15% or a green
one while something charges.

In the settings window Tab and the arrow keys move between controls, Enter or Space presses, Esc closes.

## What it sends to your earbuds

Two messages on the auto switch channel: one writes the flag, the other asks the earbuds for their current
values and changes nothing.

```
FC 0B 00 01 43 04 03 04 00 00 0B 02 1E AF CC
FC 06 00 01 44 00 02 9B 97 CC
```

On the settings channel, only the setting you click, the search sound and the fit test, each in the length the
earbuds read. Everything else is refused in code (`SettingsChannel.MaySend`). The app never sends a factory
reset, a restart, pairing mode, a firmware update or any debug command, and it starts the search sound only when
both earbuds have said they are not in an ear.

## Privacy

The app has no network code; it talks to Windows and, over Bluetooth, to the earbuds. Its log is a local text
file, `%LOCALAPPDATA%\BudsSwitch\budsswitch.log`, cut in half when it passes 1 MB. It holds connection times, the
name the earbuds have in Windows, battery levels, the earbuds' status messages, and the last two bytes of the
Bluetooth address of this PC and of every device Windows reports a connection for. Values the earbuds send on the
auto switch channel that are longer than two bytes (names, addresses, serial numbers) are logged by length only.
Look through the log before you attach it to an issue.

## Known limits

- The earbuds are recognized by name only. Rename them in Windows to something without "Buds" and they are not found.
- When the phone leaves range and comes back it may not reconnect to the earbuds by itself.
- If the Bluetooth adapter does not tell Windows about a drop, the app cannot notice it either: it sends the
  earbuds no keep-alive. Seen once; turning Bluetooth off and on fixed it.
- Settings are sent and confirmed, but how each one sounds in the ear was not checked.
- Switching to the phone, calls and meetings were not measured while the settings channel is open.
- The windows are drawn by the app itself, so a screen reader cannot read them. Every choice is also in the
  keyboard menu of the tray icon, which is a standard Windows menu. Not tried with Narrator.
- Sliders are clicked or stepped with the arrow keys; they cannot be dragged.
- Colors for high contrast themes were checked on rendered pictures, not with a contrast theme switched on.
- Renaming the earbuds, game mode, 360 audio and head tracking are not offered.

## Build

You need the .NET 10 SDK and the "Desktop development with C++" workload of Visual Studio (Native AOT takes its
linker from there).

```powershell
dotnet run -c Debug -- --selftest
dotnet publish -c Release -o publish
```

If linking fails with a `vswhere.exe` error, add `C:\Program Files (x86)\Microsoft Visual Studio\Installer` to
`PATH` first.

`--selftest` checks the frame parsers against messages captured from real earbuds, the sizes of the Windows
structures against their headers, the settings model, the layout of every settings page, the motion curves and
the contrast ratios of the colors.

`--render` helps when working on the interface: it saves a picture of a card, the panel or a settings page with
sample earbuds, and sends nothing to real ones. The cards are excluded from screen capture, so this is also how
the pictures in this file were made.

```powershell
dotnet run -c Debug -- --render settings dark english page 3 out.png
```

Both modes exist only in a Debug build. The published program, `publish\BudsSwitch.exe`, has neither.

### Releases

Every push to `main` runs the self-test on GitHub, builds the program and starts it once
([ci.yml](.github/workflows/ci.yml)). When that passes and `<Version>` in `BudsSwitch.csproj` names a version
that has no release yet, the same run publishes the release with the executable. So a new release is a change of
that one number.

## How it works

[docs/PROTOCOL.md](docs/PROTOCOL.md) has the two channels, the messages, the layout of the status message and
what was measured on real earbuds.

## Acknowledgements

What the auto switch flag is and which message writes it comes from
[GalaxyBudsClient #729](https://github.com/timschneeb/GalaxyBudsClient/pull/729). The property numbers, the
settings messages and the layout of the status message were read from the source of
[GalaxyBudsClient](https://github.com/timschneeb/GalaxyBudsClient). No code was taken from it; BudsSwitch is
written from scratch against the protocol it documents.

Samsung and Galaxy Buds are trademarks of Samsung Electronics. This project is not affiliated with or endorsed by
Samsung. It talks to your earbuds in ways their maker does not support; use it at your own risk.

## License

Copyright (C) 2026 Furkan IŞIKAY

BudsSwitch is free software under the [GNU Affero General Public License, version 3](LICENSE). It comes with no
warranty.
