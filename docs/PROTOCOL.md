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

- The first is the whole trick: with the flag at 2 the earbuds keep this device connected next to a phone. They
  do not keep the value, so it is checked and written on every connection.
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

The unanswered case was never seen on the real earbuds, only in tests and in `--demo settings unanswered`.

### Never sent

Factory reset, restart and power off, pairing mode, firmware update, debug, factory and trace commands, and the
variant of the search sound that rings an earbud that is being worn. `SettingsChannel.MaySend` allows the
settings in the table above, 157, 160 and 161, each in its exact length, and nothing else.

Not offered at all: renaming the earbuds (needs the connection dropped), game mode (only works with Samsung's
own audio codec, which Windows does not use), 360 audio, head tracking and the Bixby language.

## What was not measured

- Sound moving to the phone and back, calls and meetings while both channels are open.
- What happens when Samsung's app is started while BudsSwitch holds the settings channel.
- Any model other than Buds2 Pro.
