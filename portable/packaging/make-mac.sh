#!/usr/bin/env bash
# Makes BudsSwitch.app and BudsSwitch-macos.dmg from two published programs, one for each kind of Mac.
#
# usage: make-mac.sh <arm64 publish folder> <x64 publish folder> <version> <output folder>
#
# How it is signed depends on what the environment holds:
#   nothing          an ad hoc signature. The app runs where it was built; elsewhere macOS refuses it
#                    until its owner allows it by hand. Such an image is not for release.
#   SIGN_IDENTITY    the name of a "Developer ID Application" certificate in a keychain: every file is
#                    signed with it, with the hardened runtime and a timestamp, as Apple's notary asks.
#   NOTARY_KEY_PATH, NOTARY_KEY_ID, NOTARY_ISSUER_ID
#                    an App Store Connect API key: the image is also sent to the notary and the ticket
#                    stapled to it. Only then the file "notarized" appears beside the image.
set -euo pipefail
arm=$1
intel=$2
version=$3
out=$4
root=$(cd "$(dirname "$0")/../.." && pwd)
app="$out/BudsSwitch.app"
image="$out/BudsSwitch-macos.dmg"
mkdir -p "$out"
rm -rf "$app" "$image" "$out/notarized"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"

# One file for both kinds of Mac out of each pair. The libraries that come for both already are copied.
for file in "$arm"/*; do
  name=$(basename "$file")
  case "$name" in *.dSYM) continue ;; esac
  if ! file -b "$file" | grep -q "Mach-O"; then
    echo "make-mac: $name is not a program or a library; nothing says where it belongs in the app"
    exit 1
  fi
  if lipo -archs "$file" | grep -q x86_64; then
    cp "$file" "$app/Contents/MacOS/$name"
  else
    lipo -create "$file" "$intel/$name" -output "$app/Contents/MacOS/$name"
  fi
  echo "$name: $(lipo -archs "$app/Contents/MacOS/$name")"
done

# The oldest macOS the program itself says it runs on.
oldest=$(xcrun vtool -show-build "$arm/BudsSwitch" | awk '$1 == "minos" { print $2; exit }')

cat > "$app/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
	<key>CFBundleDevelopmentRegion</key>
	<string>en</string>
	<key>CFBundleExecutable</key>
	<string>BudsSwitch</string>
	<key>CFBundleIconFile</key>
	<string>BudsSwitch</string>
	<key>CFBundleIdentifier</key>
	<string>io.github.furkanisikay.BudsSwitch</string>
	<key>CFBundleInfoDictionaryVersion</key>
	<string>6.0</string>
	<key>CFBundleName</key>
	<string>BudsSwitch</string>
	<key>CFBundleDisplayName</key>
	<string>BudsSwitch</string>
	<key>CFBundlePackageType</key>
	<string>APPL</string>
	<key>CFBundleShortVersionString</key>
	<string>$version</string>
	<key>CFBundleVersion</key>
	<string>$version</string>
	<key>LSMinimumSystemVersion</key>
	<string>${oldest:-12.0}</string>
	<key>LSUIElement</key>
	<true/>
	<key>NSHighResolutionCapable</key>
	<true/>
	<key>NSBluetoothAlwaysUsageDescription</key>
	<string>BudsSwitch talks to your Galaxy Buds over Bluetooth: it keeps this Mac connected next to your phone and shows their battery and settings.</string>
	<key>NSHumanReadableCopyright</key>
	<string>Copyright © 2026 Furkan IŞIKAY. AGPL-3.0.</string>
</dict>
</plist>
PLIST
printf 'APPL????' > "$app/Contents/PkgInfo"
plutil -lint "$app/Contents/Info.plist"
cp "$root/LICENSE" "$root"/portable/fonts/*-LICENSE.txt "$app/Contents/Resources/"

# The icon: the largest picture of app.ico (256 pixels), in the sizes macOS asks for up to that one.
# ponytail: the Windows icon as it is, without the margin and the rounded plate macOS icons have; draw a
# macOS one when someone minds.
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
python3 - "$root/app.ico" "$work/icon.png" <<'PY'
import struct, sys
data = open(sys.argv[1], "rb").read()
best = (0, b"")
for i in range(struct.unpack_from("<H", data, 4)[0]):
    width, _, _, _, _, _, size, offset = struct.unpack_from("<BBBBHHII", data, 6 + 16 * i)
    picture = data[offset:offset + size]
    assert picture[:8] == b"\x89PNG\r\n\x1a\n", "app.ico holds a picture that is not a PNG"
    best = max(best, (width or 256, picture))
open(sys.argv[2], "wb").write(best[1])
PY
mkdir "$work/BudsSwitch.iconset"
for entry in 16:16x16 32:16x16@2x 32:32x32 64:32x32@2x 128:128x128 256:128x128@2x 256:256x256; do
  sips -z "${entry%%:*}" "${entry%%:*}" "$work/icon.png" --out "$work/BudsSwitch.iconset/icon_${entry#*:}.png" > /dev/null
done
iconutil -c icns "$work/BudsSwitch.iconset" -o "$app/Contents/Resources/BudsSwitch.icns"

# Inside out: the libraries, then the app, which seals the program and everything else in it.
sign() {
  if [ -n "${SIGN_IDENTITY:-}" ]; then
    codesign --force --options runtime --timestamp --sign "$SIGN_IDENTITY" "$@"
  else
    codesign --force --sign - "$@"
  fi
}
for library in "$app"/Contents/MacOS/*.dylib; do sign "$library"; done
sign "$app"
codesign --verify --strict --verbose=2 "$app"

# The image: the app next to a link to Applications, to drag it onto.
mkdir "$work/image"
cp -R "$app" "$work/image/"
ln -s /Applications "$work/image/Applications"
made=
for _ in 1 2 3; do
  # A build machine sometimes still holds the folder: "Resource busy".
  if hdiutil create -quiet -volname BudsSwitch -srcfolder "$work/image" -fs HFS+ -format UDZO -ov "$image"; then made=yes; break; fi
  sleep 5
done
[ -n "$made" ] || { echo "make-mac: the disk image could not be made"; exit 1; }

if [ -n "${SIGN_IDENTITY:-}" ]; then
  codesign --force --timestamp --sign "$SIGN_IDENTITY" "$image"
fi
if [ -n "${SIGN_IDENTITY:-}" ] && [ -n "${NOTARY_KEY_PATH:-}" ] && [ -n "${NOTARY_KEY_ID:-}" ] && [ -n "${NOTARY_ISSUER_ID:-}" ]; then
  xcrun notarytool submit "$image" --key "$NOTARY_KEY_PATH" --key-id "$NOTARY_KEY_ID" --issuer "$NOTARY_ISSUER_ID" --wait
  xcrun stapler staple "$image"
  xcrun stapler validate "$image"
  # What Gatekeeper will say on someone else's Mac.
  spctl --assess --type open --context context:primary-signature --verbose=2 "$image"
  touch "$out/notarized"
  echo "made: $image, signed and notarized"
else
  echo "made: $image, $([ -n "${SIGN_IDENTITY:-}" ] && echo "signed but not notarized" || echo "with an ad hoc signature"); not for release"
fi
