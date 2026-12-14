#!/usr/bin/env python3
"""A stand-in for BlueZ and for a pair of earbuds, for "--hostcheck <folder> bluetooth".

It owns the name org.bluez on whatever bus DBUS_SYSTEM_BUS_ADDRESS points to (run it on a private
bus, never on a real system bus), offers one adapter and one paired device named like Galaxy Buds,
and, when the app asks BlueZ to connect a profile, hands the app one end of a socket pair and plays
the earbuds on the other end. Everything the app writes is appended to the file given as the first
argument, one line per write: "<channel> <hex>".

The frames follow docs/PROTOCOL.md. The addresses are the made-up ones of the self-test: this PC
ends in 11 AA. Nothing here was captured from real earbuds.

Needs python3-dbus and python3-gi.
"""
import os
import socket
import sys

import dbus
import dbus.mainloop.glib
import dbus.service
from gi.repository import GLib

OM = "org.freedesktop.DBus.ObjectManager"
PROPS = "org.freedesktop.DBus.Properties"
SMEP = "f8620674-a1ed-41ab-a8b9-de9ad655729d"
SETTINGS = "2e73a4ad-332d-41fc-90e2-16bef06523f2"
ADAPTER_PATH = "/org/bluez/hci0"
DEVICE_PATH = ADAPTER_PATH + "/dev_AA_BB_CC_00_22_BB"
SET_FLAG = bytes.fromhex("FC0B0001430403040000")
LINK_DELAY_MS, DROP_DELAY_MS, LIFETIME_MS = 300, 2500, 60000


def crc16(data):
    crc = 0
    for byte in data:
        crc ^= byte << 8
        for _ in range(8):
            crc = ((crc << 1) ^ 0x1021) & 0xFFFF if crc & 0x8000 else (crc << 1) & 0xFFFF
    return crc


def frame(kind, payload):
    body = bytes([0x01, kind]) + bytes(payload)
    length = len(body) + 2
    crc = crc16(body)
    return bytes([0xFC, length & 0xFF, length >> 8]) + body + bytes([crc & 0xFF, crc >> 8, 0xCC])


def state(flag, this_pc_has_audio):
    """A state frame with one record: this PC (address ending 11 AA), index 1."""
    record = bytes([0xFF, 0xFF, 0xFF, 0xFF, 0x11, 0xAA, 1, flag]) + bytes(22)
    return frame(0x45, bytes([0x02, 0x05, 0x4C, 0x0B, 0, 0, flag, 1 if this_pc_has_audio else 0]) + bytes(6) + record)


# Battery left 95 and right 24, both earbuds in an ear, one device connected.
PROPERTIES = frame(0x45, [0x08, 0x02, 1, 95, 0x09, 0x02, 1, 24, 0x06, 0x02, 1, 1, 0x07, 0x02, 1, 1, 0x1F, 0x02, 1, 1])


class Root(dbus.service.Object):
    def __init__(self, bus, fake):
        super().__init__(bus, "/")
        self.fake = fake

    @dbus.service.method(OM, out_signature="a{oa{sa{sv}}}")
    def GetManagedObjects(self):
        return {
            dbus.ObjectPath(ADAPTER_PATH): {"org.bluez.Adapter1": {"Address": "00:1A:7D:DA:11:AA", "Powered": True}},
            dbus.ObjectPath(DEVICE_PATH): {"org.bluez.Device1": self.fake.device.properties()},
        }


class Manager(dbus.service.Object):
    def __init__(self, bus, fake):
        super().__init__(bus, "/org/bluez")
        self.fake = fake

    @dbus.service.method("org.bluez.ProfileManager1", in_signature="osa{sv}", sender_keyword="sender")
    def RegisterProfile(self, path, uuid, options, sender=None):
        if uuid in self.fake.profiles:
            raise dbus.exceptions.DBusException("already registered", name="org.bluez.Error.AlreadyExists")
        self.fake.profiles[str(uuid)] = (sender, str(path))
        self.fake.note("bluez", "profile %s role=%s autoconnect=%s" % (uuid, options.get("Role"), bool(options.get("AutoConnect"))))


class Device(dbus.service.Object):
    def __init__(self, bus, fake):
        super().__init__(bus, DEVICE_PATH)
        self.bus, self.fake, self.connected, self.sockets = bus, fake, False, {}

    def properties(self):
        return {"Address": "AA:BB:CC:00:22:BB", "Name": "Galaxy Buds2 Pro", "Alias": "Galaxy Buds2 Pro",
                "Paired": True, "Connected": dbus.Boolean(self.connected)}

    @dbus.service.signal(PROPS, signature="sa{sv}as")
    def PropertiesChanged(self, interface, changed, invalidated):
        pass

    def link(self, up):
        self.connected = up
        if not up:
            for peer in self.sockets.values():
                peer.close()
            self.sockets = {}
        self.PropertiesChanged("org.bluez.Device1", {"Connected": dbus.Boolean(up)}, [])
        return False

    @dbus.service.method("org.bluez.Device1")
    def Connect(self):
        self.fake.note("bluez", "connect asked")
        GLib.timeout_add(LINK_DELAY_MS, self.link, True)

    @dbus.service.method("org.bluez.Device1", in_signature="s")
    def ConnectProfile(self, uuid):
        uuid = str(uuid)
        if not self.connected or uuid not in self.fake.profiles:
            raise dbus.exceptions.DBusException("no link or no such profile", name="org.bluez.Error.NotAvailable")
        ours, theirs = socket.socketpair(socket.AF_UNIX, socket.SOCK_STREAM)
        # BlueZ's own sockets are non-blocking; the app has to cope with that.
        theirs.setblocking(False)
        channel = "smep" if uuid == SMEP else "settings"
        self.sockets[channel] = ours
        GLib.io_add_watch(ours.fileno(), GLib.IO_IN | GLib.IO_HUP, self.readable, channel)
        sender, path = self.fake.profiles[uuid]
        # Called with its signature spelled out, as BlueZ does: the app's profile object answers no introspection.
        self.bus.call_async(sender, path, "org.bluez.Profile1", "NewConnection", "oha{sv}",
                            (dbus.ObjectPath(DEVICE_PATH), dbus.types.UnixFd(theirs.fileno()), dbus.Dictionary({}, signature="sv")),
                            lambda: None, lambda error: self.fake.note("bluez", "profile refused: %s" % error))
        theirs.close()
        if channel == "smep":
            # What earbuds say by themselves once the channel is up: no flag yet, the audio is elsewhere.
            ours.sendall(state(0, False) + PROPERTIES)

    def readable(self, fd, condition, channel):
        peer = self.sockets.get(channel)
        if peer is None:
            return False
        data = peer.recv(1024) if condition & GLib.IO_IN else b""
        if not data:
            self.fake.note(channel, "closed")
            return False
        self.fake.note(channel, data.hex().upper())
        if channel == "smep" and data.startswith(SET_FLAG):
            # The flag is taken and the audio moves to this PC.
            peer.sendall(state(2, True))
        if channel == "settings":
            # The earbuds go away a moment after the first setting; the app must notice.
            GLib.timeout_add(DROP_DELAY_MS, self.link, False)
        return True


class Fake:
    def __init__(self, out):
        self.out, self.profiles = out, {}
        dbus.mainloop.glib.DBusGMainLoop(set_as_default=True)
        bus = dbus.SystemBus()
        self.name = dbus.service.BusName("org.bluez", bus, do_not_queue=True)
        self.device = Device(bus, self)
        self.root, self.manager = Root(bus, self), Manager(bus, self)

    def note(self, channel, text):
        with open(self.out, "a", encoding="ascii") as log:
            log.write("%s %s\n" % (channel, text))


if __name__ == "__main__":
    if "DBUS_SYSTEM_BUS_ADDRESS" not in os.environ:
        sys.exit("fake-bluez.py: set DBUS_SYSTEM_BUS_ADDRESS to a private bus; this must never take a real system's org.bluez")
    Fake(sys.argv[1])
    loop = GLib.MainLoop()
    GLib.timeout_add(LIFETIME_MS, loop.quit)
    loop.run()
