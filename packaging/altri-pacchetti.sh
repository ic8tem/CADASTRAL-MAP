#!/usr/bin/env bash
# Pacchetti .rpm (Fedora, openSUSE), .txz (Slackware) e AppImage ricavati dal .deb della stessa architettura: stessi file.
# I dati del programma stanno in packaging/pacchetto.conf. Servono dpkg-deb, rpmbuild e curl.
# Uso: altri-pacchetti.sh <amd64|arm64|armhf> <versione> <file .deb> <cartella di uscita>
set -euo pipefail
DA="$1"; VERSION="$2"; DEB="$3"; OUT="$4"
. "$(dirname "$0")/pacchetto.conf"      # NOME PKG EXE LICENZA URL SOMMARIO RICHIEDE COPIA_IN_HOME
case "$DA" in
  amd64) RA=x86_64; SA=x86_64 ;;
  arm64) RA=aarch64; SA=aarch64 ;;
  armhf) RA=armv7hl; SA="" ;;
  *) echo "architettura non gestita: $DA"; exit 1 ;;
esac
mkdir -p "$OUT"; OUT="$(cd "$OUT" && pwd)"
V="${VERSION//-/_}"
W="$(mktemp -d)"; T="$W/albero"
mkdir -p "$T" "$W/SPECS"
dpkg-deb -x "$DEB" "$T"
dpkg-deb -e "$DEB" "$W/DEBIAN"
# librerie richieste dal .rpm: con il nome della libreria, uguale in Fedora e openSUSE (i nomi dei pacchetti sono diversi)
REQ="$RICHIEDE"
for L in ${LIBRERIE:-}; do if [ "$DA" = armhf ]; then REQ="$REQ, $L"; else REQ="$REQ, $L()(64bit)"; fi; done
POST="$(sed -e '1{/^#!/d}' -e '/^exit 0$/d' -e '/^set -e$/d' "$W/DEBIAN/postinst" 2>/dev/null || true)"

# ---- .rpm
{
  cat <<EOR
Name:           $PKG
Version:        $V
Release:        1
Summary:        $SOMMARIO
License:        $LICENZA
URL:            $URL
Packager:       IC8TEM
AutoReqProv:    no
Requires:       $REQ
%global debug_package %{nil}
%global __strip /bin/true
%global __os_install_post %{nil}
%global _build_id_links none
%description
$SOMMARIO
%install
mkdir -p %{buildroot}
cp -a $T/. %{buildroot}/
%post
$POST
exit 0
%files
%defattr(-,root,root,-)
EOR
  (cd "$T" && echo '"/usr/lib/cadastral-map"' && find usr ! -type d ! -path 'usr/lib/cadastral-map/*' -printf '"/%p"\n')
} > "$W/SPECS/p.spec"
rpmbuild --define "_topdir $W" --target "$RA" -bb "$W/SPECS/p.spec" > "$W/rpm.log" 2>&1 || { cat "$W/rpm.log"; exit 1; }
cp "$W"/RPMS/*/*.rpm "$OUT/$PKG-$VERSION.$RA.rpm"

# ---- .txz di Slackware
if [ -n "$SA" ]; then
  S="$W/slack"; cp -a "$T" "$S"; mkdir -p "$S/install"
  {
    echo "$PKG: $PKG ($NOME)"; echo "$PKG:"
    echo "$PKG: $SOMMARIO" | cut -c1-78
    for _ in 1 2 3 4; do echo "$PKG:"; done
    echo "$PKG: $URL"
    for _ in 1 2 3; do echo "$PKG:"; done
  } > "$S/install/slack-desc"
  # i collegamenti simbolici si creano in doinst.sh, come fa makepkg di Slackware
  (cd "$S" && find usr -type l | while read -r l; do
     printf '( cd %s ; rm -rf %s ; ln -sf %s %s )\n' "$(dirname "$l")" "$(basename "$l")" "$(readlink "$l")" "$(basename "$l")"; rm "$l"; done) > "$S/install/doinst.sh"
  printf '%s\n' "$POST" >> "$S/install/doinst.sh"
  tar -C "$S" --owner=0 --group=0 -cJf "$OUT/$PKG-$V-$SA-1_ic8tem.txz" install usr
fi

# ---- AppImage
if [ "$DA" != armhf ]; then
  A="$W/$NOME.AppDir"; mkdir -p "$A/opt"
  cp -a "$T/usr/lib/cadastral-map" "$A/opt/"; B="$(basename "$(find "$A/opt" -mindepth 1 -maxdepth 1)")"
  rm -f "$A/opt/$B/installato-da-pacchetto"
  echo "$VERSION" > "$A/opt/$B/VERSIONE_PACCHETTO"
  I="$(find "$T/usr/share/icons" -path '*256x256*' -name "$PKG.png" | head -1)"
  cp "$I" "$A/$PKG.png"; cp "$I" "$A/.DirIcon"
  sed 's/^Exec=.*/Exec=AppRun/' "$T/usr/share/applications/$PKG.desktop" > "$A/$PKG.desktop"
  if [ "${COPIA_IN_HOME:-no}" = si ]; then
    # l'AppImage e' in sola lettura: il programma si copia in ~/NOME (la prima volta o con una versione nuova), con i dati accanto
    cat > "$A/AppRun" <<EOA
#!/bin/sh
QUI="\$(dirname "\$(readlink -f "\$0")")/opt/$B"; DEST="\$HOME/$NOME"
if [ ! -x "\$DEST/$EXE" ] || [ "\$(cat "\$QUI/VERSIONE_PACCHETTO")" != "\$(cat "\$DEST/VERSIONE_PACCHETTO" 2>/dev/null)" ]; then
  mkdir -p "\$DEST"
  [ -f "\$DEST/CALL3.TXT" ] && mv -f "\$DEST/CALL3.TXT" "\$DEST/CALL3.TXT.tuo"
  cp -R "\$QUI/." "\$DEST/"
  [ -f "\$DEST/CALL3.TXT.tuo" ] && mv -f "\$DEST/CALL3.TXT.tuo" "\$DEST/CALL3.TXT"
  chmod +x "\$DEST/$EXE"
fi
cd "\$DEST" && exec "\$DEST/$EXE" "\$@"
EOA
  else
    printf '#!/bin/sh\nexec "$(dirname "$(readlink -f "$0")")/opt/%s/%s" "$@"\n' "$B" "$EXE" > "$A/AppRun"
  fi
  chmod 755 "$A/AppRun"
  curl -fsSL --retry 3 -o "$W/appimagetool" "https://github.com/AppImage/appimagetool/releases/download/continuous/appimagetool-$(uname -m).AppImage"
  chmod +x "$W/appimagetool"
  ARCH=$RA "$W/appimagetool" --appimage-extract-and-run "$A" "$OUT/$NOME-$VERSION-$RA.AppImage" > "$W/app.log" 2>&1 || { cat "$W/app.log"; exit 1; }
fi
# ---- .pkg.tar.zst di Arch Linux (solo se FAI_ARCH=si; negli altri programmi lo fa make-arch.sh)
if [ "${FAI_ARCH:-no}" = si ] && [ "$DA" != armhf ]; then
  P="$W/arch"; mkdir -p "$P"; cp -a "$T" "$P/albero"
  printf 'post_install() {\n%s\n}\npost_upgrade() { post_install; }\n' "${POST:-  true}" > "$P/$PKG.install"
  cat > "$P/PKGBUILD" <<EOP
pkgname=$PKG
pkgver=$V
pkgrel=1
pkgdesc="$SOMMARIO"
arch=('$RA')
url="$URL"
license=('custom')
depends=($DIPENDE_ARCH)
install=$PKG.install
options=('!strip' '!debug')
package() { cp -a "\$startdir/albero/." "\$pkgdir/"; }
EOP
  [ "$(uname -m)" = x86_64 ] || docker run --privileged --rm tonistiigi/binfmt --install amd64 > /dev/null
  docker run --rm --platform linux/amd64 -v "$P:/w" archlinux:base-devel bash -c "
    set -e
    sed -i 's/^CARCH=.*/CARCH=\"$RA\"/' /etc/makepkg.conf
    useradd -m b && chown -R b /w
    su b -c 'cd /w && makepkg --nodeps --skipinteg -f'
    chmod -R a+rwX /w"
  cp "$P"/*.pkg.tar.zst "$OUT/"
fi
sudo rm -rf "$W"
ls -la "$OUT"
