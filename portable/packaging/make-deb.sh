#!/usr/bin/env bash
# Packs the published Linux program as a .deb: the program and its libraries in /opt/budsswitch, the
# command "budsswitch", an entry in the applications menu and the icon. Removing the package removes
# all of it; what the program wrote in the user's folders (log, settings, autostart) stays, as with any package.
#
# usage: make-deb.sh <publish folder> <version> <output folder>
# needs: dpkg-deb, ldd, objdump, python3. Run it on the system the program was published on: the
# packages it asks for are read from that system.
set -euo pipefail
publish=$(cd "$1" && pwd)
version=$2
out=$3
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../.." && pwd)
stage=$(mktemp -d)
trap 'rm -rf "$stage"' EXIT
chmod 755 "$stage"

install -Dm755 "$publish/BudsSwitch" "$stage/opt/budsswitch/BudsSwitch"
install -m644 "$publish"/*.so "$stage/opt/budsswitch/"
mkdir -p "$stage/usr/bin"
ln -s /opt/budsswitch/BudsSwitch "$stage/usr/bin/budsswitch"
install -Dm644 "$here/budsswitch.desktop" "$stage/usr/share/applications/budsswitch.desktop"
install -Dm644 "$root/LICENSE" "$stage/usr/share/doc/budsswitch/copyright"
install -m644 "$root"/portable/fonts/*-LICENSE.txt "$stage/usr/share/doc/budsswitch/"

# The icon: every picture in app.ico is a PNG, so each goes to the folder of its size as it is.
python3 - "$root/app.ico" "$stage/usr/share/icons/hicolor" <<'PY'
import os, struct, sys
data = open(sys.argv[1], "rb").read()
count = struct.unpack_from("<H", data, 4)[0]
for i in range(count):
    width, _, _, _, _, _, size, offset = struct.unpack_from("<BBBBHHII", data, 6 + 16 * i)
    picture = data[offset:offset + size]
    assert picture[:8] == b"\x89PNG\r\n\x1a\n", "app.ico holds a picture that is not a PNG"
    width = width or 256
    folder = os.path.join(sys.argv[2], "%dx%d" % (width, width), "apps")
    os.makedirs(folder, exist_ok=True)
    open(os.path.join(folder, "budsswitch.png"), "wb").write(picture)
PY

# What it needs: the packages of the libraries it is linked to, at least the C library it was built
# against, and the libraries Avalonia opens by name when it runs, which no linker lists.
linked=$(cd "$publish" && ldd BudsSwitch ./*.so | awk '$2 == "=>" && $3 ~ /^\// { print $3 }' | sort -u)
packages=$(for library in $linked; do
  dpkg -S "$(readlink -f "$library")" 2>/dev/null || dpkg -S "*/$(basename "$library")" 2>/dev/null || true
done | cut -d: -f1 | sort -u)
glibc=$(objdump -T "$publish/BudsSwitch" "$publish"/*.so | grep -o 'GLIBC_[0-9.]*' | sed 's/GLIBC_//' | sort -V | tail -1)
depends="libc6 (>= $glibc)"
for package in $packages libx11-6 libice6 libsm6 libfontconfig1; do
  [ "$package" = libc6 ] || depends="$depends, $package"
done
depends=$(echo "$depends" | tr ',' '\n' | sed 's/^ //' | awk '!seen[$0]++' | paste -sd, | sed 's/,/, /g')

mkdir "$stage/DEBIAN"
cat > "$stage/DEBIAN/control" <<EOF
Package: budsswitch
Version: $version
Architecture: amd64
Maintainer: Furkan Isikay <furkanisikay@users.noreply.github.com>
Installed-Size: $(du -sk "$stage" | cut -f1)
Depends: $depends
Recommends: bluez
Section: sound
Priority: optional
Homepage: https://github.com/furkanisikay/BudsSwitch
Description: Auto switch, status and earbud settings for Galaxy Buds
 Keeps Galaxy Buds connected to this computer next to a phone, so that sound
 moves between them, and shows battery, noise control and the earbuds' other
 settings from an icon in the tray. Experimental on Linux: it was written for
 BlueZ and has run against stand-in earbuds only.
EOF

mkdir -p "$out"
dpkg-deb --build --root-owner-group "$stage" "$out/budsswitch_${version}_amd64.deb"
