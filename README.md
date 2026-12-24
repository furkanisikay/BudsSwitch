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

- **Auto switch.** Writes the auto switch flag whenever a connection does not report it (the earbuds are said to
  lose it when they power down).
- **A Connect card when the earbuds turn up.** Take them out of the case next to a PC they did not connect to,
  and a card with both earbuds and one button appears, like the popup on a Samsung phone. The button connects
  them; the card then turns into the one that shows the battery levels.
- **Bring the earbuds over.** While the earbuds are with another computer, the panel's first row asks Windows to
  connect them here. They arrive in a few seconds; the other computer stays connected when the earbuds allow
  it (see [Known limits](#known-limits)).
- **Notifications that stay out of the way.** A card when the earbuds connect, a strip when sound moves to this
  PC, a warning when an earbud drops below 15%. They never take keyboard focus, do not appear over full-screen
  apps and are excluded from screen capture.
- **Tray panel.** Battery of each earbud and the case, what is charging, where each earbud is (in ear, out,
  in the case), who has the sound, and noise control.
- **Earbud settings.** Noise control, ambient sound, equalizer, balance, touch controls, call options, find my
  earbuds and the fit test, in a window of their own. A value you pick shows at once with a small spinner; it
  turns into a check mark when the earbuds confirm it and goes back if they do not answer within three seconds.
- **History.** Connections, drops and switches by day, read from the app's own log.
- **Small.** One native executable of about 4 MB, no runtime to install, no UI framework; the only package is
  Microsoft's own bindings for the Windows Runtime. Nothing is polled: Windows wakes the app when a Bluetooth
  device connects or disconnects and, while the earbuds are away, when it hears their advertisement.
- **Turkish and English.**

<p align="center">
  <img src="docs/images/panel-dark.png" width="300" alt="The tray panel with both earbuds charging in their case">
  &nbsp;&nbsp;
  <img src="docs/images/card-connected-dark.gif" width="300" alt="The card that appears when the earbuds connect: the earbuds settle and their battery levels fill">
  &nbsp;&nbsp;
  <img src="docs/images/card-nearby-dark.gif" width="300" alt="The card that offers to connect earbuds that turned up nearby">
</p>

<p align="center">
  <img src="docs/images/card-switched-dark.gif" width="300" alt="The strip that says the sound moved to this PC">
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
| PC | Two with Windows 11; most of it on one with a Realtek RTL8852AE Bluetooth adapter |

Nothing else has been tried. The app finds the earbuds by the word "Buds" in their paired name, so other models
will be picked up, but settings are offered only when the status message has the Buds2 Pro layout.
Reports from other models are welcome.

Not everything was verified on the real earbuds. [docs/PROTOCOL.md](docs/PROTOCOL.md) lists, message by message,
what was changed on them and seen to come back, and what only ran in tests.

## Install

1. Pair the earbuds with the PC in the Windows Bluetooth settings. The app is built for Windows 10 version 2004
   or later and was only ever run on Windows 11.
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
| The earbuds come out of their case near a PC they did not connect to | The same card with a **Connect** button in place of the levels; it leaves by itself after about 15 seconds |
| Sound moves from the phone to the PC | A short strip in the same place |
| An earbud drops below 15% | The same strip in red, once per connection |
| You click the tray icon | The panel: batteries, case, charging, where each earbud is, noise control, and the rows that open settings and history |
| You click the tray icon while the earbuds are connected elsewhere | The same panel with "Bring earbuds to this PC" as its first row |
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

Once a device connected alongside has shown an account value, two more, so that two computers can stay connected
together: the long form of the first message, which also carries that value, and message 113 on the settings
channel with the one byte `02` ("this device is of the phone class"), sent only while this PC is the one
connected device. [docs/PROTOCOL.md](docs/PROTOCOL.md) has the reasons.

"Bring earbuds to this PC" and the Connect card send the earbuds nothing from the app: they ask Windows' own
Bluetooth audio drivers to connect, with a request Microsoft documents. To know when to show the card the app
only listens: it never answers the advertisement and does not ask the earbuds for the extra data it offers.

On the settings channel, only the setting you click, the search sound and the fit test, each in the length the
earbuds read. Everything else is refused in code (`SettingsChannel.MaySend`). The app never sends a factory
reset, a restart, pairing mode, a firmware update or any debug command, and it starts the search sound only when
both earbuds have said they are not in an ear.

To AirPods the Windows program sends nothing at all. The Linux program sends them four messages on their own
channel and refuses every other one in code (`Aap.MaySend`): a greeting, what the computer can do, the request
to be told of changes, and the listening mode you click. See [AirPods](#airpods).

## Privacy

The app has no network code; it talks to Windows and, over Bluetooth, to the earbuds. Its log is a local text
file, `%LOCALAPPDATA%\BudsSwitch\budsswitch.log`, cut in half when it passes 1 MB. It holds connection times, the
name the earbuds have in Windows, battery levels, the earbuds' status messages, and the last two bytes of the
Bluetooth address of this PC and of every device Windows reports a connection for. Values the earbuds send on the
auto switch channel that are longer than two bytes (names, addresses, serial numbers) are logged by length only.
Look through the log before you attach it to an issue.

Two small files sit next to the log: `account` and `owner-id`, each a two-byte number the earbuds showed for a
phone connected alongside (see Known limits). While paired earbuds are not connected, the app has Windows listen
for the advertisement Galaxy Buds broadcast. Other people's earbuds nearby send the same kind; the app compares
two bytes of each with `owner-id`, and keeps and logs nothing of an advertisement, its own earbuds' included.

For AirPods the app reads, in the registry, which paired devices name Apple as their maker; that goes over no
radio. Only Apple's headsets count, not its phones or computers. While such a headset is paired and not
connected, the app has Windows listen for the broadcast AirPods of that model make, all the time, as it does
for Galaxy Buds; while it is connected, for up to twenty seconds every two minutes and when the panel opens.
Everyone's AirPods nearby make that broadcast. The app looks at the model and the signal
strength of each, keeps the levels of the one it believes to be yours until the next one, logs those levels
when they change, and does not read the encrypted part. Nothing of another pair is kept or logged. Whether
"Connect AirPods when worn" is on is kept in a third small file next to the log, `pods-auto`. While it is on,
the app has Windows tell it when a media session starts or stops playing; it learns that one plays, not what.

On Linux the app knows Apple's headsets from the maker and product numbers the system's Bluetooth service keeps
for each paired device. While one is connected it holds the headset's own channel and logs the battery levels,
where each earbud is and the listening mode. Every other message of the headset, the one with its serial
numbers and those with the addresses of your other devices among them, is logged by its kind and length only.
While paired AirPods are away, the app has the system look for Bluetooth devices in short stretches and reads
what Apple devices broadcast, as on Windows; the system's own list of devices nearby fills while it looks.
With "Connect AirPods when worn" on, the app is told by the desktop's media players when one starts or stops
playing; it learns that one plays, not what.

## Code signing policy

The macOS app is signed and notarized from 1.2.0 on. The app and its disk image carry the maintainer's Developer
ID certificate, `Developer ID Application: FURKAN ISIKAY (5486BAC22V)`, and the disk image has Apple's
notarization ticket stapled to it. `codesign --display --verbose=2 BudsSwitch.app` names the certificate, and
`spctl --assess --type open --context context:primary-signature --verbose=2 BudsSwitch-macos.dmg` answered
"accepted, source=Notarized Developer ID" on GitHub's machine. Nobody has opened a downloaded copy on a Mac.

The Windows program is not code-signed yet. On 15 December 2026 the project applied to the
[SignPath Foundation](https://signpath.org)'s program for open source projects and has no answer so far. If it is
accepted, the Windows program will be signed from the next release on: free code signing provided by
[SignPath.io](https://signpath.io), certificate by SignPath Foundation. This section will say which releases are
signed. The Linux files are not signed; like every file of a release they are listed in `SHA256SUMS.txt` and
carry a build attestation.

- **Committers, reviewers and approvers:** [furkanisikay](https://github.com/furkanisikay), who owns this
  repository and is its only maintainer. Changes from anyone else arrive as pull requests and are reviewed before
  they are merged, and the same person approves each signing request.
- **Where the files come from:** every release is built by GitHub Actions from the source in this repository
  ([ci.yml](.github/workflows/ci.yml)), never on a developer's machine, and carries a build attestation.
- **Privacy:** this program will not transfer any information to other networked systems unless specifically
  requested by the user or the person installing or operating it. It has no network code; [Privacy](#privacy)
  says what it keeps on the computer.

## Known limits

- The earbuds are recognized by name only. Rename them in Windows to something without "Buds" and they are not found.
- When the phone leaves range and comes back it may not reconnect to the earbuds by itself.
- Two computers stay connected together, and sound switches between them, only once the app has seen a phone
  (or another PC that has) connected alongside: the earbuds drop one of two "computer" class devices, so the app
  tells them this PC is of the "phone" class, and that only holds with the account value such a device carries.
  The app keeps that two-byte value in a file named `account` next to its log. Measured on 12-11 with two PCs:
  sound moved between them over two and a half hours with both connected, and a phone stayed next to one of
  them for the minute it was tried. Without the value, a second computer still takes the first one's place. The
  earbuds were never seen holding more than two connections, so a phone and two computers cannot all stay; one
  computer cannot see what the other is doing.
- Out of the case the earbuds went back to one of the two computers only, each of the three times it was tried.
  The other one shows the Connect card, or has "Bring earbuds to this PC" in its panel.
- The Connect card needs earbuds that are registered to a Samsung account, and a PC learns whose earbuds they are
  the first time it is connected next to the phone; until then it shows no card. It appears when the earbuds
  themselves invite a connection: for about a minute after they come out of the case, and (seen once) when a
  device connected alongside lets go. A PC the earbuds have just left shows no card if the case was closed for
  less than 20 seconds. The button was only ever pressed with the phone's Bluetooth off: with a phone and
  another computer connected it adds a third device, and which one the earbuds then drop was not measured.
  What the card shows when the earbuds do not answer was only rendered. Listening shares the Bluetooth
  adapter's radio time; what that costs Wi-Fi on the same chip was not measured, and there is no switch to turn
  the card off yet.
- What the row shows when the earbuds are off or out of range ("No answer, try again" after 15 seconds) was not
  tried on real earbuds.
- If the Bluetooth adapter does not tell Windows about a drop, the app cannot notice it either: it sends the
  earbuds no keep-alive. Seen once; turning Bluetooth off and on fixed it.
- Settings are sent and confirmed, but how each one sounds in the ear was not checked.
- Switching to the phone, calls and meetings were not measured while the settings channel is open.
- The windows are drawn by the app itself, so a screen reader cannot read them. Every choice is also in the
  keyboard menu of the tray icon, which is a standard Windows menu. Not tried with Narrator.
- Sliders are clicked or stepped with the arrow keys; they cannot be dragged.
- Colors for high contrast themes were checked on rendered pictures, not with a contrast theme switched on.
- Renaming the earbuds, game mode, 360 audio and head tracking are not offered.

## AirPods

**Experimental, and never tried with real AirPods:** none were at hand. This part is written after what other
people found out and published. Windows and Linux reach AirPods in different ways, so it comes in two parts.

### On Windows

When AirPods or Beats that are paired with the PC connect to it, BudsSwitch shows its connect card and, in the
panel, the levels of both earbuds and of the case, which of them is charging and whether an earbud is in an ear.
It sends them nothing. The numbers come from the short broadcast AirPods make for Apple devices nearby, so:

- **Levels come in steps of 10%,** and the case's is not in every broadcast.
- **It can show someone else's AirPods.** The broadcast does not say whose earbuds they are. BudsSwitch
  listens only while your own are connected, for a few seconds at a time, and believes the pair of the same
  model it hears loudest. A pair of that model that lies nearer to the PC than yours is mistaken for yours.
- **No noise control and no settings.** AirPods take those on a kind of Bluetooth channel that Windows gives
  to drivers only. The programs that offer them on Windows install a driver that needs Windows' test mode;
  BudsSwitch does not. Switch modes on the earbuds themselves.
- **Connecting is the PC's doing, not the earbuds'.** Galaxy Buds move to the PC by themselves once they hold
  the auto switch flag. AirPods move by themselves between devices that speak their own protocol to them, on
  the channel Windows gives to drivers only. It takes no Apple account:
  [LibrePods](https://github.com/librepods-org/librepods) joins in from a rooted Android phone that shows
  Apple's maker number. A Windows program cannot, so here the PC asks Windows to connect them, in three ways:
  - **A card.** When your AirPods come out of their case or go into an ear near the PC, and say they are
    connected to nothing, a card offers them with a Connect button.
  - **By themselves, if you turn it on.** "Connect AirPods when worn" in the panel is off until you turn it
    on. With it on:
    - AirPods that go into an ear close to the PC and say they are connected to nothing are connected
      without the card.
    - While this PC plays media, AirPods that are worn close by and are not in use elsewhere are asked over:
      when the media starts, and again when a phone took them for a moment, up to three times. "Media" is
      what browsers and players report to Windows' media controls; a notification's sound is not.
  - **"Bring earbuds to this PC"** in the panel, at any time.

  AirPods that say they play or are in a call on another device are never asked. Without media on this PC,
  AirPods that are connected to anything are left alone, and AirPods that have just left the PC are not asked
  back until they were put away or silent for a while. This follows the order Apple's own devices keep (a
  call before media, media before a background sound) as [NTPods](https://github.com/arctumn/ntpods) worked it
  out on real AirPods; that program reports that an iPhone takes AirPods back even for a notification.
  Here none of it met a device: whether AirPods that an iPhone has come over when asked, and what they say
  about their connection while a computer that is not Apple's has them, was not tried.
- AirPods Max and Beats are drawn as a pair of AirPods, with their one level shown twice.

### On Linux

Linux lets a program open the channel AirPods keep for the device they are connected to, without a driver and
without root. When paired AirPods connect, the Linux program opens it and shows what they say there:

- **Exact levels** of both earbuds and of the case, in single percent, and which of them is charging.
- **Where each earbud is:** in an ear, out, or in the case.
- **Noise control.** The panel's first row shows the mode AirPods are in and switches it: Off, Transparency,
  Noise cancelling, and Adaptive on the models that have it (AirPods Pro 2 and 3, AirPods 4 with noise
  cancelling). The row appears once the AirPods have named their mode; AirPods without noise control never do.
  It changes when the AirPods report the new mode, so a mode they refuse leaves the row as it was.

It sends four messages and no others: a greeting, what the computer can do, the request to be told of changes,
and the mode you click. If the channel does not open or closes, the AirPods are heard as on Windows, with
levels in steps of 10% and no noise row; opening the panel tries the channel once more, up to three times.

**Connecting** follows the same rules as on Windows, above: the card, "Connect AirPods when worn", and this
PC's media. Two things differ:

- **Listening costs more.** Linux offers a program one way to hear a broadcast that works on a system as
  installed: having the system look for Bluetooth devices, which is an active scan. So while paired AirPods
  are away the Linux program listens for four seconds out of every fifteen, and a pair that turns up is
  noticed up to eleven seconds later. While their channel is open it does not listen at all.
- **"Media" is what players report to the desktop** (MPRIS, the interface behind the media keys). A browser
  or player that does not report there is not noticed.

Not on Linux either:

- **Moving between your devices by themselves, as between an iPhone and a Mac.** AirPods do that only with a
  host that shows Apple's maker number. On Linux that is a line in the system's Bluetooth configuration that
  changes what the computer tells every device; [LibrePods](https://github.com/librepods-org/librepods), where
  it was found, warns that AirPods may then drop the connection. BudsSwitch does not change that file and does
  not send the messages that claim the AirPods from another device.

If you have AirPods, please try it and open an [issue](https://github.com/furkanisikay/BudsSwitch/issues) with
the model, what the panel showed and what the iPhone showed at the same moment. [docs/PROTOCOL.md](docs/PROTOCOL.md)
has the layout of the broadcast and of the channel's messages, and where each part was read. On a Mac AirPods
need none of this. [LibrePods](https://github.com/librepods-org/librepods) does far more with AirPods on Linux
and Android.

## Linux and macOS

**The Linux and macOS programs are experimental.** Everything above, except [AirPods on Linux](#on-linux), is about the Windows program, the only one
that has been used with real earbuds. Both are in each release from 1.2.0 on, and the macOS app is signed and
notarized by Apple. Nobody has tried either with real earbuds.

To try it on Linux (64-bit Intel or AMD):

1. Pair the earbuds in the system's Bluetooth settings, and keep **Auto switch** and **Seamless earbud
   connection** on in the earbuds' settings on the phone, as for Windows.
2. On Ubuntu or Debian, download
   [BudsSwitch-linux-x64.deb](https://github.com/furkanisikay/BudsSwitch/releases/latest/download/BudsSwitch-linux-x64.deb),
   run `sudo apt install ./BudsSwitch-linux-x64.deb` and start BudsSwitch from the applications menu;
   `sudo apt remove budsswitch` removes it. On another distribution, unpack
   [BudsSwitch-linux-x64.tar.gz](https://github.com/furkanisikay/BudsSwitch/releases/latest/download/BudsSwitch-linux-x64.tar.gz)
   into a folder of its own and run `./BudsSwitch`. Both are built on Ubuntu 24.04 and need a C library at
   least as new as that system's; the package says so and apt refuses it on an older one.
3. Whether it worked or not, please open an [issue](https://github.com/furkanisikay/BudsSwitch/issues) and say
   which earbuds, which phone and which Linux. The log is `~/.local/share/BudsSwitch/budsswitch.log`; look
   through it before you attach it, as [Privacy](#privacy) says.

The package was installed on a bare Ubuntu 24.04 by GitHub's machine, started there and removed again. It was
not installed on any other distribution or version.

To try it on a Mac (Apple silicon or Intel):

1. Pair the earbuds in System Settings, Bluetooth, and keep the same two settings on in the phone.
2. Open `BudsSwitch-macos.dmg` from the
   [latest release](https://github.com/furkanisikay/BudsSwitch/releases/latest), drag BudsSwitch onto
   Applications and start it. macOS asks once whether BudsSwitch may use Bluetooth; until you allow it the app
   behaves as on a Mac without Bluetooth. Its icon is on the menu bar, not in the Dock.
3. To remove it: turn "Start at login" off, quit it from its menu, and delete the app and
   `~/Library/Application Support/BudsSwitch`.
4. Please open an [issue](https://github.com/furkanisikay/BudsSwitch/issues) with what happened. The log is
   `~/Library/Application Support/BudsSwitch/budsswitch.log`.

[BudsSwitchMac](https://github.com/onurakbas/BudsSwitchMac) by onurakbas is a native macOS port of this program
that has run on real earbuds. Until someone reports that this one works, that is the better choice on a Mac.

What has been run so far, and where:

| | Linux | macOS |
|---|---|---|
| Builds, passes the self-test, draws every window | On one Ubuntu 24.04 (under WSL) and on GitHub's Ubuntu machine | On GitHub's macOS machine |
| Windows opened and used (clicks, keys, timers) | In memory. On a screen (WSLg, and an X server with openbox on GitHub's machine) opened only | In memory. On that machine's desktop opened only |
| Started the plain way, and a second time | The published program on GitHub's machine, without Bluetooth, still running five seconds later. A second time under WSL only | The app, taken out of its disk image on GitHub's machine: the Apple silicon half and, through Rosetta, the Intel half, each still running five seconds later; its icon on the menu bar and none in the Dock in the one picture looked at. Never a second time |
| Talks to the earbuds | Written for BlueZ; run only against a stand-in for BlueZ and for the earbuds | Written for IOBluetooth. GitHub's machine has no radio: there the app asked macOS, was allowed and was told that no radio is on, and the library's own check passed (what the system would deliver reaches a reader). Started the way Finder starts it, macOS put up its question about Bluetooth and the app kept running while nobody answered. The code both systems share ran against stand-in earbuds played inside the program |
| Run with real Galaxy Buds | Never | Never |

In the run against the stand-in the app found the paired earbuds, asked for them, opened both channels, read
the levels and, four seconds later, wrote exactly the two frames listed under
[What it sends to your earbuds](#what-it-sends-to-your-earbuds). That run cannot show that a real BlueZ finds
the channels of real earbuds, or that real earbuds take the flag from a Linux computer. On macOS nothing of
this is shown at all for the system's own Bluetooth: no call that opens a channel there has ever been made
against a device.

The folder [portable](portable) builds the same windows, the same drawing and the same protocol code as the
Windows program. What is different from Windows:

- **No Connect card for Galaxy Buds.** The program does not listen for their advertisement. "Bring earbuds to
  this PC" is there and asks the system to connect them. For AirPods the Linux program does listen, and has
  the card: see [AirPods on Linux](#on-linux).
- **The tray icon depends on the desktop.** GNOME shows none without the AppIndicator extension; on macOS a
  click opens a menu, not the panel. Starting the program again while it runs opens the panel everywhere, and
  the icon's menu has "Open panel".
- **Cards show in screen sharing and recordings** and appear over full-screen apps too. On two of the
  three desktops a card was opened on (WSLg and GitHub's macOS machine) it took the keyboard focus, which it
  never does on Windows; under openbox it did not. Nobody has looked at a card on a Linux screen yet. Under
  the X server without a compositor the window reported no transparency, so the card's corners would not be
  see-through there.
- Nothing starts the program again after a crash, the system's "reduce motion" setting is not read, and waking
  from sleep does not make the program look again by itself; opening the panel does.
- The interface font is [Inter](portable/fonts/Inter-LICENSE.txt) and the icons are from
  [Fluent System Icons](portable/fonts/FluentSystemIcons-LICENSE.txt); Windows' own fonts cannot be shipped.
- It is not one small file: it carries Avalonia and Skia, which do there what Windows itself does for the
  Windows program. Published on GitHub's machines it came to 28.9 MB in three files for Linux, and to a disk
  image of 20.9 MB for macOS, which holds the app for both kinds of Mac.
- The macOS app is signed with a Developer ID certificate and notarized only by this repository's own
  workflow. Built anywhere else (a fork, a pull request from one, your own Mac) its signature is an ad hoc
  one, and another Mac refuses to open it until its owner allows that by hand. The signed app, with the
  hardened runtime on, was started on GitHub's machine the same three ways as the unsigned one.
- On macOS the app has no icon in the Dock and no menu of its own at the top of the screen; everything is
  reached from its icon on the menu bar.

Where things are kept: the log, `account`, `owner-id` and `language` in `~/.local/share/BudsSwitch` on Linux and
`~/Library/Application Support/BudsSwitch` on macOS; "Start at login" writes
`~/.config/autostart/budsswitch.desktop` or `~/Library/LaunchAgents/budsswitch.plist`.

For working on it (macOS needs Xcode's command line tools in place of `clang` and `zlib1g-dev`):

```sh
dotnet run --project portable -c Debug -- --selftest
BUDSSWITCH_CHECK_DATA=/tmp/budsswitch-check dotnet run --project portable -c Debug -- --hostcheck /tmp/budsswitch-pictures
dotnet publish portable -c Release -r linux-x64 -o publish      # or osx-arm64, osx-x64
bash portable/packaging/make-mac.sh publish publish-x64 1.2.0 mac    # on a Mac: the app and its disk image
```

`--hostcheck` opens the real windows in memory, uses them the way a user would and saves what they showed. It
never touches Bluetooth unless it is given `bluetooth`, and then it runs only against
[the stand-in](portable/checks/fake-bluez.py) on a bus of its own.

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
the pictures in this file were made. The moving ones are one picture for every 33 ms of a card's first 1.3
seconds, joined with ffmpeg.

```powershell
dotnet run -c Debug -- --render settings dark english page 3 out.png
```

Both modes exist only in a Debug build. The published program, `publish\BudsSwitch.exe`, has neither.

### Releases

Every push to `main` runs the self-test on GitHub, builds the program and starts it once
([ci.yml](.github/workflows/ci.yml)). When that passes and `<Version>` in `BudsSwitch.csproj` names a version
that has no release yet, the same run publishes the release: the Windows program, the Linux packages when the
Linux checks passed, and `SHA256SUMS.txt`. Its text is that version's section of [CHANGELOG.md](CHANGELOG.md).

## How it works

[docs/PROTOCOL.md](docs/PROTOCOL.md) has the two channels, the messages, the layout of the status message and
what was measured on real earbuds.

## Acknowledgements

What the auto switch flag is and which message writes it comes from
[GalaxyBudsClient #729](https://github.com/timschneeb/GalaxyBudsClient/pull/729). The property numbers, the
settings messages and the layout of the status message were read from the source of
[GalaxyBudsClient](https://github.com/timschneeb/GalaxyBudsClient). No code was taken from it; BudsSwitch is
written from scratch against the protocol it documents.

How long the earbuds keep the flag, and the layout of the message that also carries an account value, come from
[galaxy-buds-multipoint](https://github.com/id6917824/galaxy-buds-multipoint). Asking Windows to connect a paired
audio device is documented by Microsoft as
[KSPROPERTY_ONESHOT_RECONNECT](https://learn.microsoft.com/windows-hardware/drivers/audio/ksproperty-oneshot-reconnect).

On macOS, the order of the IOBluetooth calls that open a channel, and two things that framework gets wrong
there, come from [BudsSwitchMac](https://github.com/onurakbas/BudsSwitchMac) by onurakbas, a port of this
program to a native menu bar app that has run on real earbuds. If you have a Mac, that is the one to use today.

What AirPods broadcast and how to read it comes from [furiousMAC/continuity](https://github.com/furiousMAC/continuity),
[CAPod](https://github.com/d4rken-org/capod), [AirPodsDesktop](https://github.com/SpriteOvO/AirPodsDesktop),
[OpenPods](https://github.com/adolfintel/OpenPods) and [LibrePods](https://github.com/librepods-org/librepods).
They were read, and no code was taken from them; the advertisements in the self-test are ones CAPod's authors
captured.

Samsung and Galaxy Buds are trademarks of Samsung Electronics; AirPods and Beats are trademarks of Apple Inc.
This project is not affiliated with or endorsed by either. It talks to Galaxy Buds in ways their maker does not
support; use it at your own risk.

## License

Copyright (C) 2026 Furkan IŞIKAY

BudsSwitch is free software under the [GNU Affero General Public License, version 3](LICENSE). It comes with no
warranty.
