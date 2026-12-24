# Changelog

What changed in each release, for someone who uses the program. The section of a version is also the
text of its release on GitHub.

## 1.3.0

- **AirPods and Beats on Windows, experimental.** When a pair that is paired with the PC connects, the connect
  card and the panel show the levels of both earbuds and of the case, which of them charges and whether an
  earbud is in an ear. The numbers are read from what AirPods broadcast, in steps of 10%, and nothing is sent
  to them. When they come out of their case near the PC and are connected to nothing, a card offers to
  connect them; "Connect AirPods when worn" in the panel, off at first, connects them without the card,
  and brings them over when this PC starts to play media while they are worn nearby and not in use elsewhere.
  Noise control is not offered: Windows gives a program no way to that channel without a driver.
  Written after what others published and never tried with real AirPods; the README says what that means,
  and that another pair of the same model nearby can be mistaken for yours.
- **AirPods on Linux, experimental.** Linux lets a program open the channel AirPods keep for their own
  devices, so there the panel shows exact battery levels of both earbuds and of the case, where each earbud
  is, and the noise control: Off, Transparency, Noise cancelling, and Adaptive on the models that have it.
  Four messages go to the AirPods and no others. The card, "Connect AirPods when worn" and bringing them
  over for this PC's media work as on Windows; to hear AirPods that are away, the Linux program has the
  system look for Bluetooth devices four seconds out of every fifteen. AirPods do not move between your
  devices by themselves. Never tried with real AirPods either.

## 1.2.0 (2026-12-15)

- **A Linux program, experimental.** The release has a `.deb` for Ubuntu and Debian and a `.tar.gz` for
  other distributions, both for 64-bit Intel and AMD computers. It was written for BlueZ and has run
  against stand-in earbuds only, never with real Galaxy Buds; the README says what was tried and where.
  If you try it, please open an issue and say whether it worked.
- The Windows program is the same as in 1.1.0: its windows draw byte for byte what they drew before.
- Every file of a release is listed in `SHA256SUMS.txt` and has a build attestation, not only the Windows program.
- **A macOS app, experimental.** One app for Apple silicon and Intel Macs, in a disk image. It talks to the
  earbuds through macOS's own Bluetooth, and like the Linux program it has never met real Galaxy Buds: the
  machines that build it have no Bluetooth. `BudsSwitch-macos.dmg` is signed with a Developer ID certificate
  and notarized by Apple. [BudsSwitchMac](https://github.com/onurakbas/BudsSwitchMac), a native port by
  onurakbas, has run on real earbuds and is the one to use on a Mac today.

## 1.1.0 (2026-12-11)

- A card with a Connect button appears when your earbuds come out of their case near a PC they did not connect to.
- Two computers stay connected together and sound moves between them.
- "Bring earbuds to this PC" in the panel asks Windows to connect them.
- The earbuds are told again who this PC is after every trip to the case.

## 1.0.0 (2026-12-10)

The first release.

- Writes the auto switch flag on every connection, so that sound moves between a phone and a Windows PC that is not a Samsung one.
- Shows battery, case, charging and where each earbud is, in a tray panel and in notification cards.
- Changes noise control and the earbuds' other settings from a window of their own.
- Keeps a history of connections, drops and switches.
