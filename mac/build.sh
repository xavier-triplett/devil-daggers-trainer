#!/bin/zsh
# Builds "Devil Daggers Trainer.app" and a zip of it in mac/publish. Needs the .NET 10 SDK.
# Usage: mac/build.sh [osx-arm64|osx-x64]. Without one it builds for this Mac.
set -euo pipefail
here=${0:A:h}
if [[ $(uname -m) == arm64 ]]; then own=osx-arm64; else own=osx-x64; fi
kind=${1:-$own}
app="$here/publish/$kind/Devil Daggers Trainer.app"
rm -rf "$here/publish/$kind"
mkdir -p "$app/Contents/Resources"
dotnet publish "$here/src" -c Release -r $kind --self-contained true -p:PublishSingleFile=true -o "$app/Contents/MacOS"
# Only programs can be next to the program, or the signature breaks when the app is copied.
mv "$app/Contents/MacOS/"{arenas,art,coach.html,practice.html} "$app/Contents/Resources/"
cp "$here/Info.plist" "$app/Contents/Info.plist"

icons=$(mktemp -d)/trainer.iconset
mkdir "$icons"
sips -s format png "$here/../overlay/src/dagger.ico" --out "$icons/source.png" >/dev/null
for size in 16 32 128 256; do
  sips -z $size $size "$icons/source.png" --out "$icons/icon_${size}x${size}.png" >/dev/null
  sips -z $((size * 2)) $((size * 2)) "$icons/source.png" --out "$icons/icon_${size}x${size}@2x.png" >/dev/null
done
rm "$icons/source.png"
iconutil -c icns "$icons" -o "$app/Contents/Resources/trainer.icns"
rm -r "$icons:h"

# Signed for this purpose only, not by a known developer. Without the entitlement macOS never lets it read the game.
codesign --force --deep --sign - "$app"
codesign --force --sign - --entitlements "$here/trainer.entitlements" "$app"
codesign --verify --deep --strict "$app"
ditto -c -k --keepParent "$app" "$here/publish/DevilDaggersTrainer-$kind.zip"
echo "$app"
