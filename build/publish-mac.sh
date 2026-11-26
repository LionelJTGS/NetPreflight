#!/usr/bin/env bash
set -euo pipefail

RID="${1:-osx-arm64}"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
export DOTNET_CLI_TELEMETRY_OPTOUT=1

VERSION=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$ROOT/Directory.Build.props" | head -n 1 | tr -d '[:space:]')
VERSION="${VERSION:-1.0.0}"

PUB_DIR="$ROOT/artifacts/$RID/publish"
APP_BUNDLE="$ROOT/artifacts/$RID/NetPreflight.app"
DMG_STAGING="$ROOT/artifacts/$RID/dmg-staging"
DMG_OUT="$ROOT/artifacts/NetPreflight-${VERSION}-${RID}.dmg"

rm -rf "$PUB_DIR" "$APP_BUNDLE" "$DMG_STAGING" "$DMG_OUT"

dotnet publish "$ROOT/src/NetPreflight.App/NetPreflight.App.csproj" \
  -c Release \
  -r "$RID" \
  --self-contained \
  -p:DebugType=none \
  -o "$PUB_DIR"

mkdir -p "$APP_BUNDLE/Contents/MacOS" "$APP_BUNDLE/Contents/Resources"
cp -R "$PUB_DIR/"* "$APP_BUNDLE/Contents/MacOS/"
chmod +x "$APP_BUNDLE/Contents/MacOS/NetPreflight.App"

sed "s/<string>1.0.0<\/string>/<string>${VERSION}<\/string>/g" \
  "$ROOT/packaging/macos/Info.plist" > "$APP_BUNDLE/Contents/Info.plist"

# Generate .icns from assets/icon.png using sips + iconutil
ICONSET="$ROOT/artifacts/$RID/app.iconset"
rm -rf "$ICONSET"
mkdir -p "$ICONSET"
SRC_ICON="$ROOT/assets/icon.png"
sips -z 16 16     "$SRC_ICON" --out "$ICONSET/icon_16x16.png"      >/dev/null
sips -z 32 32     "$SRC_ICON" --out "$ICONSET/icon_16x16@2x.png"   >/dev/null
sips -z 32 32     "$SRC_ICON" --out "$ICONSET/icon_32x32.png"      >/dev/null
sips -z 64 64     "$SRC_ICON" --out "$ICONSET/icon_32x32@2x.png"   >/dev/null
sips -z 128 128   "$SRC_ICON" --out "$ICONSET/icon_128x128.png"    >/dev/null
sips -z 256 256   "$SRC_ICON" --out "$ICONSET/icon_128x128@2x.png" >/dev/null
sips -z 256 256   "$SRC_ICON" --out "$ICONSET/icon_256x256.png"    >/dev/null
sips -z 512 512   "$SRC_ICON" --out "$ICONSET/icon_256x256@2x.png" >/dev/null
sips -z 512 512   "$SRC_ICON" --out "$ICONSET/icon_512x512.png"    >/dev/null
cp "$SRC_ICON" "$ICONSET/icon_512x512@2x.png"
iconutil -c icns "$ICONSET" -o "$APP_BUNDLE/Contents/Resources/app.icns"
rm -rf "$ICONSET"

codesign --force --deep -s - "$APP_BUNDLE"

mkdir -p "$DMG_STAGING"
cp -R "$APP_BUNDLE" "$DMG_STAGING/"
ln -s /Applications "$DMG_STAGING/Applications"
hdiutil create -volname "AI 网络环境自检" -srcfolder "$DMG_STAGING" -ov -format UDZO "$DMG_OUT"
rm -rf "$DMG_STAGING"

echo "DMG created: $DMG_OUT"
