# Protocol notes

What BudsSwitch says to the earbuds, what it reads from them, and how much of that was seen on real hardware.

Everything here was observed on one pair of Galaxy Buds2 Pro in December 2026. Message numbers, property numbers
and byte positions come from the source of [GalaxyBudsClient](https://github.com/timschneeb/GalaxyBudsClient);
the "seen" columns are this project's own measurements. Dates such as `12-10` in the source comments are from
the same month.

## Two channels

The earbuds offer two serial (RFCOMM) services. BudsSwitch opens both.

| | Auto switch channel (SMEP) | Settings channel |
|---|---|---|
| Service UUID | `f8620674-a1ed-41ab-a8b9-de9ad655729d` | `2e73a4ad-332d-41fc-90e2-16bef06523f2` |
| Frame markers | `FC` … `CC` | `FD` … `DD` |
| Used for | the auto switch flag, places, battery, who has the sound | settings, case battery, charging, find, fit test |
| If it does not open | nothing works | auto switch and notifications still work |

Only one program can hold the settings channel. While Samsung's "Galaxy Buds" app for Windows ran, opening it
failed with Winsock error 10048; it opened once that app's background processes were closed.

Both channels use the same frame:

```
start | length (2 bytes, little endian) | head | payload | CRC16 (little endian) | end
```

The length counts the head, the payload and the CRC. The CRC is CRC-16 with polynomial `0x1021` and initial
value 0, over the head and the payload. On the auto switch channel the head is `01` and a message type; on the
settings channel it is the message number alone.

## Auto switch channel

BudsSwitch sends exactly two frames here.

```
FC 0B 00 01 43 04 03 04 00 00 0B 02 1E AF CC    write MDE_VERSION with the flag set to 2
FC 06 00 01 44 00 02 9B 97 CC                    read the current values
```

- The first is the whole trick: with the flag at 2 the earbuds keep this device connected next to a phone. The
  app writes it when a connection reports another value, or reports nothing for four seconds. On 12-11 the
  earbuds reported 2 before the app had written anything on 5 reconnects, also after another PC had taken them.
  According to
  [galaxy-buds-multipoint](https://github.com/id6917824/galaxy-buds-multipoint) the value lives in the earbuds'
  memory and is gone when they power down; that was not measured here.
- The second changes nothing. The earbuds report values only when they change, so an app that starts while they
  are already connected has to ask once. The answer came as one message of 258 bytes.

The earbuds send their state as property notifications (type `45`). Seen so far:

| Property | Values seen | Meaning |
|---|---|---|
| `0206` / `0207` left / right place | 1, 2, 3, 4 | 1 in ear, 2 out, 3 in the open case, 4 in the closed case. 4 was only seen in the second before the lid closed; an earbud laid in the open case once reported 2 for 38 seconds |
| `0208` / `0209` left / right battery | 0–100 | Percent. 0 is treated as "no earbud" |
| `020A` case battery | 255 | Always 255 here; the case level does not come on this channel |
| `020C` noise cancelling | 0, 1 | Changes within a second when the mode is changed on the phone |
| `020D` ambient sound | 0, 1 | The earbuds set it to 0 themselves when one earbud leaves the ear |
| `020E` touch lock | 1 | 1 while "block touches" was off on the phone. One observation, not used |
| `021F` connected devices | 1, 2 | Logged only |

Noise control cannot be changed on this channel: one write of `020C`/`020D` in the form the earbuds report them
went unanswered and changed nothing.

## Settings channel

### Status

| Message | What it carries |
|---|---|
| 96 | Short status: places in payload byte 5, case battery in byte 6, charging bits in byte 7 |
| 97 | Long status: every setting. The earbuds send it when they see fit, not on request |
| 66 | Acknowledgement of a setting: the message number and the bytes that were sent |

Charging bits: `0x10` left, `0x04` right, `0x01` case. All three charging at once read `0x15`.

The case battery is only valid while an earbud is in the case. With both earbuds worn, that byte came as 0 in
one message and 1 in the other, so the value is taken only when the same message says an earbud is in the case
and is kept for the rest of the connection. It rose from 6 to 35 over 52 minutes of charging; it was not compared
with the percentage the phone shows.

Layout of the long status message (payload byte positions) for Buds2 Pro, status revision 13 or later:

| Byte | Content |
|---|---|
| 0 | Revision |
| 6 | Places, one nibble per earbud |
| 7 | Case battery |
| 9 | Equalizer |
| 10 | Touch bits: `0x80` unlocked, `0x08` single, `0x04` double, `0x02` triple, `0x01` hold, `0x10` double in calls, `0x20` hold in calls |
| 11 | Touch and hold action, left in the high nibble, right in the low |
| 12 | Noise control mode |
| 13 | Voice wake-up |
| 14–15 | Color; 325 to 328 are Buds2 Pro |
| 21 | Modes that touch and hold switches between, three bits per side |
| 23 | Ambient sound level |
| 25 | Sound balance, 0 (left) to 32 (right) |
| 26, 27 | Detect conversations, and the seconds step after one ends |
| 28 | Noise control with one earbud |
| 29, 30, 31 | Customized ambient sound: on, levels (left high nibble, right low), tone |
| 32 | Volume by double tap on the edge |
| 33 | Ambient sound during calls |
| 34 | Call path (in-ear detection for calls, inverted) |
| 36–37 | Two more values of the customized ambient sound, kept as they are |
| 43 | Charging bits (revision 11 or later) |
| 44 | Sharpen call sound |
| 45 | Extra high ambient sound |

Any other model, or a Buds2 Pro whose message is shorter, gets no settings: the window says the model's settings
are not known rather than guess.

### Settings

"Seen" means the byte changed in the next status message and was then put back. The audible effect was not
listened to; nearly all of it was done with the earbuds in their case.

| Setting | Message | Payload | On the real earbuds |
|---|---|---|---|
| Noise control | 120 | 1 byte: 0 off, 1 noise cancelling, 2 ambient | All three modes seen |
| Ambient sound level | 132 | 1 byte | Seen |
| Extra high ambient sound | 150 | 1 byte | Seen. Answered with message 150 itself, not with 66 |
| Noise control with one earbud | 111 | 1 byte | Seen, also from the settings window with the earbuds worn |
| Detect conversations / seconds | 122 / 123 | 1 byte each | Seen |
| Equalizer | 134 | 1 byte, 0–5 | Seen |
| Sound balance | 143 | 1 byte, 0–32 | Seen for the values tried; the app offers 8, 12, 16, 20, 24 |
| Customize ambient sound | 130 | 6 bytes: on, left, right, tone, two kept values | Seen |
| Block touches, six gestures | 144 | 7 bytes, one per bit of the touch byte | Lock seen; single tap and hold in calls switched off together and seen; the other four not switched one by one |
| Touch and hold action | 146 | 2 bytes: left, right | Seen for the right side. Never acknowledged |
| Modes touch and hold switches | 121 | 6 bytes | Seen, a different value on each side |
| Volume by double tap on the edge | 149 | 1 byte | Seen |
| Ambient sound during calls | 139 | 1 byte | Seen |
| In-ear detection for calls | 110 | 1 byte, inverted | Seen |
| Sharpen call sound | 72 | 1 byte | Seen |
| Bixby voice wake-up | 151 | 1 byte | Seen |
| Find my earbuds | 160 start, 161 stop | none | Both acknowledged with the earbuds in the case; the sound itself was not heard |
| Fit test | 157 (1 start, 0 end), result 158 | 1 byte; result is 2 bytes, left and right | Run twice from the window with the earbuds worn; results came after 5 and 4 seconds |

Fit results: 0 loose, 1 good, 2 failed.

### Things the measurements showed

- **Send the full length.** GalaxyBudsClient sends the customized ambient sound as 4 bytes. Sent like that, the
  earbuds filled in the two missing bytes themselves (status bytes 36–37 became `54 B7`); the 6-byte form put
  them back. So the app sends each setting only in the length the earbuds read (`BudsSetting.Sets`).
- **Extra high ambient sound has side effects.** Turning it on also turns the customized ambient sound on and
  puts both sides on the highest step; turning it off does not undo that. When the app turns it off it lowers the
  level and the steps to what exists without it, and leaves customizing on.
- **Touch and hold is silent.** Message 146 is never acknowledged but works: the change showed in the next status
  message. The app counts it as taken once sent.
- **Answers are quick.** Of 32 settings sent in one session, 25 were answered within the same second and 7 in
  the next; the slowest second answer took 2 seconds. That is where the 3-second timeout comes from.

### How the window uses this

The settings window keeps no values of its own. What it shows is the last confirmed status message plus what
was sent and not yet answered.

| Event | The window shows |
|---|---|
| A setting is clicked and sent | The new value with a spinner |
| The earbuds acknowledge it | The spinner becomes a check mark and fades |
| No answer within 3 seconds | The old value again, and "The earbuds did not answer" |
| A status message arrives while waiting | Still the value that was sent; the message may have been on its way |

The unanswered case was never seen on the real earbuds, only in tests.

### Never sent

Factory reset, restart and power off, pairing mode, firmware update, debug, factory and trace commands, and the
variant of the search sound that rings an earbud that is being worn. `SettingsChannel.MaySend` allows the
settings in the table above, 157, 160 and 161, each in its exact length, and nothing else.

Not offered at all: renaming the earbuds (needs the connection dropped), game mode (only works with Samsung's
own audio codec, which Windows does not use), 360 audio, head tracking and the Bixby language.

## Two PCs

Measured on 12-11 with two Windows 11 PCs, both paired with the earbuds and both running the app.

- **Why two PCs get separated, and what keeps them together.** Read from firmware R510XXU0AZD1 (the version
  these earbuds run): when a second device's audio comes up, the earbuds compare the two devices. A device counts
  as "special" when its Bluetooth major class is Computer. Two special devices are never kept together; a special
  one next to an ordinary one is kept when the ordinary one holds a non-zero account selector; two ordinary ones
  need the same account value. A phone is ordinary, which is why phone + PC works. Message 113 on the settings
  channel with one byte sets the sender's major class (low five bits; 2 is Phone) for the connection; the same
  message is the request for the sound, so BudsSwitch sends it only while it is the one connected device. With
  the Lenovo PC declared a phone and holding the phone's account value, the other PC connected at 11:24:14 and
  both stayed; a sound played on either PC moved the audio there four times (11:25:22, 11:25:50, 11:35:27,
  11:35:47) with both still connected, and again between 13:34 and 15:36. Not measured: what message 113 does
  to a device that is playing.
- **The class does not survive the case.** After the earbuds had been in the closed case, a PC that connected
  without sending message 113 again was dropped when the other PC's link came up (13:12). The app therefore
  writes the account value about four seconds into every connection, without waiting for the earbuds to report
  anything, and sends the class after it while this PC is the one connected device.
- **Out of the case the earbuds returned to one PC only.** Three times with both PCs connected before the lid
  closed (13:23, 16:06, 16:34), each time to the same PC; the other one was not paged within five minutes
  (16:06). The firmware's reconnect routine was read but does not explain which device it picks. Asked over
  with the request described below, the second PC joined and both stayed (13:20:59, 13:28:54, 16:33:25,
  16:34:33).
- **A phone next to a phone-class PC stayed.** The phone connected at 16:31:34 and both remained until the
  phone's Bluetooth was turned off 57 seconds later. Sound moving between them was not tried.
- **The short flag frame clears the account value.** After the app wrote the short frame, both records read
  zeros again; the app therefore writes the long form after it, with the value it last saw on a device alongside.
- **Without help they never stayed connected together.** In 9 tries with the phone's Bluetooth off or the phone not connected,
  the PC that had the earbuds was told "connected devices: 2" and lost its link within about two seconds of the
  other PC's link coming up. In the 6 tries where the earbuds' raw state messages were captured, the flag read 2
  for both PCs, so the flag is not what decides it.
- **With the phone connected as well** (one observation) the new PC took the other PC's place. That the phone
  stayed is read from the count of connected devices, which was 2 before and after.
- **An account value alone did not help.** The phone's record in the state message holds a two-byte account value at
  bytes 19–20; a PC's record has zeros there. Writing the phone's value into both PCs' records, with the long
  form of MDE_VERSION that galaxy-buds-multipoint documents (`04 03 07 | 00 00 | 0B | version | selector | two
  bytes`), showed up in both records and changed nothing: the earbuds still left the first PC. The earbuds store
  the two bytes in the opposite order to the frame. Writing selector 0 and `00 00` put the records back, checked
  in the state messages. Both PCs were still of the Computer class then, which the rule above never accepts.
- **What the phone's record has and a PC's does not:** besides the account value, two more bytes at 16–17. They
  are the id the earbuds broadcast, see [Nearby](#nearby); a PC's record keeps zeros there even after it was
  given the phone's account value. Which message sets them is not known.
- **Bringing the earbuds over works.** `KSPROPERTY_ONESHOT_RECONNECT` in `KSPROPSETID_BtAudio`, sent through
  `IKsControl` to the audio drivers behind the earbuds' endpoints (found by the device name in the endpoint
  names; the endpoints of a device that is not connected are in the "unplugged" state). Both drivers, A2DP and
  hands-free, took it every time; that is what was seen on these two PCs, not something the documentation promises
  for every driver. In 8 requests the link came up within 5 seconds, twice in under one.

## Nearby

Out of their case the earbuds broadcast a Bluetooth LE advertisement that a Samsung phone turns into its
"connect" popup. While paired earbuds are not connected to the PC, BudsSwitch has Windows listen for it and
shows a card with a Connect button when the user's own pair turns up. The listening is passive: nothing is
sent, and the scan response the advertisement offers (where the battery levels are) is never asked for.

The manufacturer data (company 0x0075, 24 bytes), as heard on 12-11 and matched against what firmware
R510XXU0AZD1 does when it builds it:

| Bytes | Meaning |
|---|---|
| 0–1 | `42 09`: this kind of advertisement. Windows filters on these two bytes, so no other Samsung advertisement wakes the app |
| 9 | top two bits: 1 = connected to something, 3 = in the closed case. From the firmware only: 2 = not connected, 0 = pairing mode |
| 15 | top bit clear (`3C`): a popup is invited. Set (`BC`): it is not |
| 16–17 | an id: the same two bytes a phone's record has at 16–17 in the state message |

The app reads nothing else. The firmware has one routine that allows the popup and another that takes it back
60 seconds after a profile connects. The first is called when Bluetooth comes on and from the handlers for a
device's audio or hands-free profile disconnecting (under a condition that was not read), not from anything
about the case or its lid.

- **What was heard** in one four-minute capture (110 advertisements of this kind, all from the one pair, at −40
  to −74 dBm, never more than 11 seconds apart while the earbuds could be heard): `BC` while worn and connected
  and while being put into the open case; three more as the lid closed, then silence; `3C` from the first
  advertisement after the lid opened 24 seconds later, for 57 seconds; `BC` after that.
- **The rule.** A card when `3C` is heard and the earbuds have not been offered since they last said `BC`, or
  after 20 seconds without an advertisement. A PC the earbuds have just left counts them as offered, so it needs
  the silence: a lid closed for less than 20 seconds gets no card there.
- **Seen on the real earbuds** (12-11, three cards on the PC that was not connected): at 16:33:18 and 16:34:29,
  after the lid had been closed for about 30 seconds, in the same second as the other PC's link came up or the
  one after; the button was pressed, the link came up one second later each time, the other PC stayed connected
  and the app drew the connected card in the same place (read from the log; nobody reported what the screen
  showed). And at 16:32:42, eleven seconds after a phone connected alongside had turned its Bluetooth off and
  four seconds before the lid closed on the earbuds, which were on their way into the case. The firmware reading
  above says it was the phone letting go, not the case; one observation, and the two were not told apart by a
  measurement. Every button press so far happened with the phone's Bluetooth off: with a phone and another PC
  connected, the press adds a third device, and which one the earbuds then drop was not measured. What the card
  shows when the earbuds do not answer was only rendered.
- **Whose earbuds.** The id is learned from a phone's record in a state message (only from a record that also
  has an account value) and kept in a file named `owner-id` next to the log; one PC learned it this way at
  16:31:35, the other was given the value by hand for the test. A PC that was never connected next to the phone
  shows no card. Earbuds that are not registered to a Samsung account presumably broadcast zeros there, which
  the app treats as "not known"; not tried.
- **Cost**, measured on one PC: the executable grew from 1.8 to 3.9 MB with Microsoft's Windows Runtime bindings.
  Private memory about twenty seconds after start was 4.7 MB without listening and 5.7 MB with it; twenty minutes
  and three cards later the same process held 9.7 MB, where the build before this feature held 7.3 MB after three
  hours. How much of that difference is the listening was not separated. Over 30 seconds of listening with
  advertisements arriving, the process used 0.05 seconds of processor time (one sample). Listening that Windows
  ends (the adapter going away) is taken up again at the next resync; that path never ran on real hardware.

## AirPods

Nothing in this section was seen on a device: no AirPods were at hand. It is what others published, and
`AirPods.cs` is written after it and checked against advertisements they captured.

**Why only the advertisement on Windows.** AirPods take settings (noise control, among others) on an L2CAP channel,
PSM 0x1001. Windows gives a program RFCOMM sockets only; L2CAP belongs to kernel drivers
([Bluetooth and sockets](https://learn.microsoft.com/windows/win32/bluetooth/bluetooth-and-socket),
[profile drivers](https://learn.microsoft.com/windows-hardware/drivers/bluetooth/bluetooth-profile-drivers-overview)).
On this PC on 12-15 a socket for `BTHPROTO_L2CAP` could be made, and its `connect` to an address that does
not exist failed at once with 10050 where an RFCOMM socket paged for five seconds and timed out: Windows did
not try. The programs that reach the channel on Windows bring a driver that needs test mode, or take the
adapter away from Windows. BudsSwitch does neither, so on Windows it reads what AirPods broadcast and sends
them nothing.

**The headset's own channel, on Linux.** The Linux kernel gives a program an L2CAP socket to a connected
device (`AF_BLUETOOTH`, `SOCK_SEQPACKET`, `sockaddr_l2` with the PSM; no root, the link is the one BlueZ
holds). `Bluez.OpenL2cap` opens PSM 0x1001, and `Aap.cs` speaks what LibrePods' authors worked out
(docs/AAP Definitions.md there, and their Linux and Android sources). Each read is one message. After the
greeting every message starts `04 00 04 00`, then a kind (two bytes, low first), then its body.

Sent, and nothing else (`Aap.MaySend`):

| | |
|---|---|
| `00 00 04 00 01 00 02 00` and eight zeros | the greeting; before it the headset answers nothing |
| `04 00 04 00 4D 00 D7` and seven zeros | what the host can do, as LibrePods sends it; without it AirPods Pro 2 do not take the adaptive mode |
| `04 00 04 00 0F 00 FF FF FF FF` | asks to be told of battery, ears and settings, now and on changes; sent once more when no level came within two seconds, as LibrePods does |
| `04 00 04 00 09 00 0D mm 00 00 00` | the listening mode: 1 off, 2 noise cancelling, 3 transparency, 4 adaptive |

Read:

| Kind | Body | |
|---|---|---|
| `04` | count, then per battery `cc 01 level status 01` | cc: 01 a headset in one piece, 02 right, 04 left, 08 case. Status: 01 charging, 02 not, 04 not there (no level). The earbud named first holds the microphone |
| `06` | two bytes | the earbud with the microphone, then the other: 00 in an ear, 01 out, 02 in the case |
| `09` | `0D mm` | the listening mode, also the headset's answer to the fourth message above: the mode it took |

The ears are told by microphone and not by side, so the side comes from the battery message that came last;
after the microphone moves both messages come again, and until both have, the sides can be shown the wrong
way round. The channel does not say whether the lid is open. Every other kind is left unread and logged by
kind and length: `1D` carries the name and serial numbers, `0E`, `2E` and `11` the addresses of the
wearer's other devices.

Not sent, though LibrePods documents them: the request for the keys that decrypt the advertisement's end
and tell the wearer's own pair from others (`30`; LibrePods' Linux program sends it, and the keys would then
have to be kept on disk), the setting that claims the connection (`09 00 06`) and the messages that take
the headset from another device (`10`). LibrePods sends the last two only where the host shows Apple's maker
number in its Device ID record, and its Linux program not at all; on Linux that number is `DeviceID` in
`/etc/bluetooth/main.conf`, which changes what the computer tells every device, and LibrePods' Linux notes
say AirPods may then drop the connection.

When the channel does not open, the session goes on as on Windows, heard only. When it closes while the
headset stays connected, what it said is taken down at once and the headset is heard again. The channel is
tried again at the next resync, three times a connection at most. While it is open nothing listens.

**Listening on Linux.** BlueZ has a passive listener for a pattern (`AdvertisementMonitor1`), which is what
Windows gives this app, but its documentation marks it experimental and a system as installed does not
offer it. What every BlueZ offers is looking for devices: `Adapter1.SetDiscoveryFilter` with `Transport`
`le` and `DuplicateData`, then `StartDiscovery`. BlueZ then tells of each advertisement as a change of the
sender's `ManufacturerData` and `RSSI` (doc/org.bluez.Adapter.rst), and `Bluez.ListenForApple` passes on
what stands under Apple's number. It is an active scan that the whole system takes part in, so for a
headset that is away it runs 4 seconds out of every 15; a stretch for a connected headset runs until the
watcher ends it. Neither time was measured. Everything after the frame is read is the Windows program's
code, unchanged.

**This computer's media on Linux.** `Mpris.cs` reads `PlaybackStatus` of the players on the session bus
(MPRIS 2.2): asked once of each player that is there, then told by their `PropertiesChanged`, and a player
whose bus name loses its owner counts as silent.

**Which device.** BlueZ keeps the maker and product a device gave as its `Modalias`,
`bluetooth:v004Cp200Ed...` (doc/org.bluez.Device.rst); `PodsEar.ReadModalias` reads it. Windows names the keys of a paired device's services after the maker and product it gave,
`...\Enum\BTHENUM\{service}_VID&0001004c_PID&200e\...&<address>_C00000000`. Here that was seen with Samsung's
0075 for the Galaxy Buds; for AirPods others report the same shape with Apple's 004C
([a write-up of AirPods Pro on Windows 7](https://www.johnwillis.com/2022/12/setting-up-airpods-pro-on-windows-7.html),
and [a battery monitor](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/pull/133) that tells
AirPods Pro 3 by `PID&2027`). `PodsEar.Paired` reads these names, so a headset is known by its maker and not
by its name, which is its owner's. Apple's product numbers are listed in
[The Apple Wiki](https://theapplewiki.com/wiki/Bluetooth_PIDs).

**The advertisement** ("proximity pairing"), manufacturer data of company 0x004C, 27 bytes:

| Offset | | |
|---|---|---|
| 0, 1 | `07 19` | kind, and the length of the rest |
| 2 | `01` | a status. Other values are other layouts: AirPods 4 send `07` here while they connect |
| 3, 4 | `0E 20` | product number, low byte first: 0x200E is AirPods Pro. The same number is in the key above |
| 5 | bits | 1 the earbud that speaks is in an ear, 2 both are in the case, 3 the other one is in an ear, 4 one is in the case, 5 the left one speaks, 6 the one that speaks is in the case. In the case bits 1 and 3 change places |
| 6 | two halves | the levels in tenths, 15 for unknown: the low half is the earbud that speaks |
| 7 | two halves | high: charging, bit 0 the earbud that speaks, 1 the other, 2 the case. Low: the case's level |
| 8 | bits | 3 the lid is closed; stale when the earbud that speaks is out of the case |
| 9 | | color |
| 10 | | 0 not connected, 4 idle, 5 music, 6 call, 7 ringing; other values occur |
| 11 to 26 | | encrypted; needs a key only the L2CAP channel gives. Not read |

The same frame comes from anyone's AirPods, and its sender's address changes. BudsSwitch listens only while
a paired Apple headset is connected (product numbers 0x20xx; Apple's phones and computers have others), in
stretches: every two minutes and when the panel opens, for up to 20 seconds, ending 4 seconds after the
first frame of the connected headset's product number that is louder than -80 dBm. Of the senders of such
frames in a stretch the loudest is believed. A pair of the same model that lies nearer to the computer than
the user's is therefore mistaken for it, and so is the only pair of that model in the room while the user's
own is silent in its closed case. Levels nobody confirmed for ten minutes are taken off the panel.

**Connecting.** While a paired Apple headset is not connected, BudsSwitch listens all the time, with the
product number in the filter Windows applies, as it does for Galaxy Buds. What a frame says is reduced to
four things: an earbud is in an ear, the lid is open, offset 10 is 0, the signal is at least -65 dBm. Out of
the case or in an ear with offset 10 at 0, the pair is offered once on the Connect card. With "Connect
AirPods when worn" on, a pair in an ear at -65 dBm or louder with offset 10 at 0 is asked over without the
card, through the same request to Windows' audio drivers as for Galaxy Buds
([AirPodsDesktop](https://github.com/SpriteOvO/AirPodsDesktop) connects AirPods with that request). Without
media on this PC every other value of offset 10 counts as busy, 4 (idle on another device) included. A pair that has just left the
PC is neither offered nor asked until it was silent for 20 seconds or stopped being out and free, the rule
[CAPod](https://github.com/d4rken-org/capod/pull/789) came to after pairs were pulled back from another
device within seconds. The request goes to the user's own paired headset whatever was heard, so a stranger's
frame can at worst bring the user's own pair over. What the last frame before the connection said is shown
until the pair is heard again: other programs report that connected AirPods are often not heard at all.

**This PC's media.** With the same switch on, the app has Windows' media controls tell it when a session
starts or stops playing (`GlobalSystemMediaTransportControlsSessionManager`; a native build that is not
packaged got the manager and an empty list of sessions here on 12-15, and no event was seen because nothing
played). While one plays, a pair that was heard in the last 15 seconds, in an ear at -65 dBm or louder, with
offset 10 at 0 or 4, is asked over: when the media starts and on every later frame, at most three times
until the media starts anew, the pair is put away or it connects, and not in the first 5 seconds after it
left this PC. That is the order [NTPods](https://github.com/arctumn/ntpods) keeps on real AirPods through its
driver: a call before media someone started, media before a sound in the background; it found that a phone's
notification takes the pair anyway and asks it back only while its own host plays. Here the pair's own word
at offset 10 stands for the phone's side of that order, which NTPods does not read.

None of this met a device. In particular nobody here saw what offset 10 says while a computer that is not
Apple's has the pair (one report says it looks like "not connected", which would make a pair in use on a
Windows PC look free to a second one), and two iCloud devices are reported to give values 8 to 11.

Sources, all read and none copied: [furiousMAC/continuity](https://github.com/furiousMAC/continuity) and
Celosia and Cunche's paper for the layout, [CAPod](https://github.com/d4rken-org/capod) for the bits of
offsets 5, 8 and 10 and for the captured frames in the self-test,
[AirPodsDesktop](https://github.com/SpriteOvO/AirPodsDesktop) and
[OpenPods](https://github.com/adolfintel/OpenPods) for a second reading of each field,
[LibrePods](https://github.com/librepods-org/librepods) for the L2CAP protocol, of which the Linux program
speaks the part above.
They disagree on levels 11 to 14 (full, or unknown); BudsSwitch shows nothing for them.

## What was not measured

- Anything about AirPods: whether Windows files them under Apple's maker number, whether a connected pair
  broadcasts at all and how often, how long the listening takes to hear one, what it costs sound and Wi-Fi on
  a shared radio, whether a request brings over a pair that an iPhone has, whether the iPhone takes it back,
  what a pair says at offset 10 in each of those states, whether Windows moves the sound that plays to the
  pair once it is connected (if it does not, the pair was taken off a phone for nothing), whether Windows'
  media controls raise their events in this program (they were asked here while nothing played), and every
  number in the section above.
- The headset's own channel on Linux. What ran: on 12-24, on a Linux kernel without a radio (6.18 under
  WSL), the program's call to open channel 0x1001 to an address nobody has came back with error 113, no
  route to the device, the same answer Python's own L2CAP socket got there. That shows the kernel takes the
  call, the size of the address it is handed and the channel's number in that byte order (the other order
  is an even number, which the kernel refuses as invalid). Without a radio it never reads the device's
  address: the order of those six bytes rests on the kernel's header and on the self-test. What did not: whether the socket opens to real AirPods next to BlueZ's own
  profiles, whether they answer the three messages sent in a row (LibrePods' Linux program waits for an answer
  between them, its Android program does not), every byte of what they then say, whether a mode they are asked
  for is taken, which models name a mode at all, whether Beats have the channel, and what BlueZ writes as the
  `Modalias` of AirPods. It ran against a stand-in inside the program (`portable/FakePods.cs`) that answers
  after the same notes the reader was written from, so it shows the app's side and nothing of a headset.
- Listening and media on Linux. What ran, on 12-24 under WSL on a private bus: against
  `portable/checks/fake-bluez.py pods` the program knew the pair by its `Modalias`, set the filter, started
  and stopped the looking, read the frame from `ManufacturerData`, showed the card, connected, was refused
  the channel by the kernel (error 113) and showed what it heard; against `portable/checks/fake-player.py`
  it was told of a player that played, paused, played and vanished. What did not: whether a real BlueZ
  reports the frame AirPods broadcast that way and on every advertisement, how it treats a sender whose
  address keeps changing, what four seconds of looking out of fifteen cost the radio and how often they
  miss a pair, how looking sits with sound that plays over another Bluetooth device, and any real player.

- Which of three devices the earbuds drop when a PC asks for them while the phone has the sound.
- A request for earbuds that are off, in the closed case or out of range.
- The Connect card with someone else's Galaxy Buds nearby, over a full-screen app, on Windows 10, and what the
  listening costs Wi-Fi on an adapter that shares its radio.

- Anything on Linux or macOS with real earbuds. The Linux program (`portable/`) was run only against a stand-in
  for BlueZ and for the earbuds (`portable/checks/fake-bluez.py`, on 12-14): there it found the paired earbuds,
  opened both channels through BlueZ's profile interface and wrote the two frames above byte for byte. That
  shows the app's side. Whether a real BlueZ finds the two services' channels on real earbuds (it looks them up
  itself when a client profile names no channel; read from BlueZ's `src/profile.c`), and whether the earbuds
  take the flag from a Linux computer, was not tried. The macOS program's Bluetooth code (`portable/mac/budsbt.m`)
  ran only on GitHub's machine, which has no radio: no channel was ever opened against a device there.

- Sound moving to the phone and back, calls and meetings while both channels are open.
- What happens when Samsung's app is started while BudsSwitch holds the settings channel.
- Any model other than Buds2 Pro.
