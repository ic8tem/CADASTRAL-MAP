#!/usr/bin/env bash
# Crea il pacchetto .deb e l'archivio .tar.gz per Linux x64.
# Uso: packaging/linux.sh VERSIONE
set -euo pipefail
VER="$1"; RID=linux-x64
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="$ROOT/dist"; PUB="$ROOT/publish-$RID"
rm -rf "$PUB"; mkdir -p "$OUT"
dotnet publish "$ROOT/src/CadastralMap.App/CadastralMap.App.csproj" -c Release -r "$RID" --self-contained true -p:Version="$VER" -o "$PUB"
chmod +x "$PUB/CADASTRAL-MAP"

# icona PNG dall'.ico (ImageMagick)
ICO="$ROOT/src/CadastralMap.App/Assets/cadastral-map.ico"
PNG="$OUT/cadastral-map.png"
(convert "$ICO[0]" -resize 256x256 "$PNG" 2>/dev/null || magick "$ICO[0]" -resize 256x256 "$PNG") || true

# archivio portatile
TGZ="$OUT/CADASTRAL-MAP-$VER-linux-x64.tar.gz"
tar -C "$ROOT" -czf "$TGZ" --transform "s,^publish-$RID,CADASTRAL-MAP-$VER," "publish-$RID"

# pacchetto .deb
PKG="$OUT/deb"; rm -rf "$PKG"
mkdir -p "$PKG/DEBIAN" "$PKG/opt/cadastral-map" "$PKG/usr/bin" "$PKG/usr/share/applications" "$PKG/usr/share/icons/hicolor/256x256/apps"
cp -R "$PUB/." "$PKG/opt/cadastral-map/"
ln -s /opt/cadastral-map/CADASTRAL-MAP "$PKG/usr/bin/cadastral-map"
[ -f "$PNG" ] && cp "$PNG" "$PKG/usr/share/icons/hicolor/256x256/apps/cadastral-map.png"
cat > "$PKG/usr/share/applications/cadastral-map.desktop" <<DESK
[Desktop Entry]
Type=Application
Name=CADASTRAL-MAP
Comment=Mappa catastale italiana con export PDF e DXF in scala
Exec=/opt/cadastral-map/CADASTRAL-MAP
Icon=cadastral-map
Terminal=false
Categories=Graphics;Engineering;
DESK
SIZE=$(du -sk "$PKG/opt" | cut -f1)
cat > "$PKG/DEBIAN/control" <<CTRL
Package: cadastral-map
Version: $VER
Section: graphics
Priority: optional
Architecture: amd64
Installed-Size: $SIZE
Depends: libc6, libgcc-s1, libstdc++6, libicu-dev | libicu74 | libicu72 | libicu70, libfontconfig1, libx11-6, libice6, libsm6
Maintainer: Costantino Cerrotta <ccerrotta@gmail.com>
Description: Mappa catastale italiana
 Ricerca per comune, foglio e particella sulla cartografia dell'Agenzia delle Entrate,
 con foto aerea di fondo, export PDF in scala e DXF per AutoCAD.
CTRL
dpkg-deb --root-owner-group --build "$PKG" "$OUT/cadastral-map_${VER}_amd64.deb"
rm -rf "$PKG"
echo "Creati $TGZ e cadastral-map_${VER}_amd64.deb"
