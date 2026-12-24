#!/usr/bin/env python3
"""A stand-in for a media player, for "--hostcheck <folder> media".

It takes a player's name on the session bus (run it on a private bus) and answers as players do
over MPRIS: it is asked how it is, and it tells when that changes. It starts paused, plays after
two seconds, pauses two seconds later, plays again two seconds after that, and one second later
leaves the bus without a word, as a player that crashed would.

Needs python3-dbus and python3-gi.
"""
import dbus
import dbus.mainloop.glib
import dbus.service
from gi.repository import GLib

PROPS = "org.freedesktop.DBus.Properties"
PLAYER = "org.mpris.MediaPlayer2.Player"
STEP_MS = 2000


class Player(dbus.service.Object):
    def __init__(self, bus):
        super().__init__(bus, "/org/mpris/MediaPlayer2")
        self.status = "Paused"

    @dbus.service.method(PROPS, in_signature="ss", out_signature="v")
    def Get(self, interface, name):
        return self.status

    @dbus.service.signal(PROPS, signature="sa{sv}as")
    def PropertiesChanged(self, interface, changed, invalidated):
        pass

    def become(self, status):
        self.status = status
        # Players send other properties in the same signal; the position, for one.
        self.PropertiesChanged(PLAYER, {"Position": dbus.Int64(0), "PlaybackStatus": status}, [])
        return False


if __name__ == "__main__":
    dbus.mainloop.glib.DBusGMainLoop(set_as_default=True)
    bus = dbus.SessionBus()
    name = dbus.service.BusName("org.mpris.MediaPlayer2.budsswitchcheck", bus, do_not_queue=True)
    player = Player(bus)
    loop = GLib.MainLoop()
    GLib.timeout_add(STEP_MS, player.become, "Playing")
    GLib.timeout_add(2 * STEP_MS, player.become, "Paused")
    GLib.timeout_add(3 * STEP_MS, player.become, "Playing")
    GLib.timeout_add(3 * STEP_MS + 1000, loop.quit)
    loop.run()
