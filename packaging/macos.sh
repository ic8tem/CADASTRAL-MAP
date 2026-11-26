#!/usr/bin/env bash
# Crea CADASTRAL-MAP.app e il .dmg per macOS (Apple Silicon e Intel).
# Uso: packaging/macos.sh VERSIONE RUNTIME   (RUNTIME = osx-arm64 | osx-x64)
set -euo pipefail
VER="$1"; RID="$2"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="$ROOT/dist"; PUB="$ROOT/publish-$RID"
APP="$OUT/CADASTRAL-MAP.app"
rm -rf "$PUB" "$APP"; mkdir -p "$OUT"
dotnet publish "$ROOT/src/CadastralMap.App/CadastralMap.App.csproj" -c Release -r "$RID" --self-contained true -p:Version="$VER" -o "$PUB"

mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp -R "$PUB/." "$APP/Contents/MacOS/"
chmod +x "$APP/Contents/MacOS/CADASTRAL-MAP"

# icona: dall'.ico ricava un PNG 256 px e poi l'.icns
ICO="$ROOT/src/CadastralMap.App/Assets/cadastral-map.ico"
ICONSET="$OUT/icona.iconset"; rm -rf "$ICONSET"; mkdir -p "$ICONSET"
if sips -s format png "$ICO" --out "$OUT/icona.png" >/dev/null 2>&1; then
  for s in 16 32 128 256 512; do
    sips -z $s $s "$OUT/icona.png" --out "$ICONSET/icon_${s}x${s}.png" >/dev/null
    d=$((s*2)); sips -z $d $d "$OUT/icona.png" --out "$ICONSET/icon_${s}x${s}@2x.png" >/dev/null
  done
  iconutil -c icns "$ICONSET" -o "$APP/Contents/Resources/cadastral-map.icns" || true
fi

cat > "$APP/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key><string>CADASTRAL-MAP</string>
  <key>CFBundleDisplayName</key><string>CADASTRAL-MAP</string>
  <key>CFBundleIdentifier</key><string>it.cerrotta.cadastralmap</string>
  <key>CFBundleVersion</key><string>$VER</string>
  <key>CFBundleShortVersionString</key><string>$VER</string>
  <key>CFBundleExecutable</key><string>CADASTRAL-MAP</string>
  <key>CFBundleIconFile</key><string>cadastral-map.icns</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>LSMinimumSystemVersion</key><string>12.0</string>
  <key>NSHighResolutionCapable</key><true/>
  <key>CFBundleDevelopmentRegion</key><string>it</string>
</dict>
</plist>
PLIST

# firma locale (ad hoc): senza, sui Mac Apple Silicon il programma non parte
codesign --force --deep --sign - "$APP" || true

ARCH=$([ "$RID" = "osx-arm64" ] && echo "AppleSilicon" || echo "Intel")
DMG="$OUT/CADASTRAL-MAP-$VER-macOS-$ARCH.dmg"
STAGE="$OUT/dmg-$RID"; rm -rf "$STAGE"; mkdir -p "$STAGE"
cp -R "$APP" "$STAGE/"; ln -s /Applications "$STAGE/Applicazioni"
hdiutil create -volname "CADASTRAL-MAP $VER" -srcfolder "$STAGE" -ov -format UDZO "$DMG"
rm -rf "$STAGE" "$APP" "$ICONSET"
echo "Creato $DMG"
