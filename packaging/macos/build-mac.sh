#!/usr/bin/env bash
# Builds SpaceManage.app and a .dmg for one Mac architecture.
# Usage: packaging/macos/build-mac.sh <osx-arm64|osx-x64> <version> [output-dir]
# The .app is assembled on any OS; signing and the .dmg need macOS (codesign, hdiutil).
set -euo pipefail

RID="${1:?runtime id, e.g. osx-arm64}"
VERSION="${2:?version, e.g. 1.1.0}"
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
OUT="${3:-$ROOT/publish}"
case "$RID" in
  osx-arm64) ARCH=apple-silicon ;;
  osx-x64)   ARCH=intel ;;
  *) echo "Unknown runtime id: $RID" >&2; exit 1 ;;
esac

WORK="$OUT/mac-$RID"
APP="$WORK/SpaceManage.app"
rm -rf "$WORK"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"

dotnet publish "$ROOT/src/SpaceManage/SpaceManage.csproj" -c Release -r "$RID" \
  -p:Version="$VERSION" -o "$APP/Contents/MacOS"

sed "s/__VERSION__/$VERSION/g" "$ROOT/packaging/macos/Info.plist" > "$APP/Contents/Info.plist"
cp "$ROOT/packaging/macos/SpaceManage.icns" "$APP/Contents/Resources/"
chmod +x "$APP/Contents/MacOS/SpaceManage"

if [[ "$(uname)" == "Darwin" ]]; then
  # Ad-hoc signature: Apple Silicon refuses to run unsigned code. This is not a
  # Developer ID signature, so Gatekeeper still asks the first time (see README).
  codesign --force --deep --sign - "$APP"
  codesign --verify --deep --strict "$APP"

  STAGE="$WORK/dmg"
  mkdir -p "$STAGE"
  cp -R "$APP" "$STAGE/"
  ln -s /Applications "$STAGE/Applications"
  DMG="$OUT/SpaceManage-mac-$ARCH.dmg"
  rm -f "$DMG"
  hdiutil create -volname "SpaceManage" -srcfolder "$STAGE" -ov -format UDZO "$DMG"
  echo "Built $DMG"
else
  echo "Built $APP (run on macOS to sign it and make the .dmg)"
fi
