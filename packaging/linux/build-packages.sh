#!/usr/bin/env bash
# Crea i pacchetti Linux autonomi (non serve .NET sul PC di destinazione):
#   dist/vmail-<versione>-linux-<arch>.tar.gz   (installazione per utente con install.sh)
#   dist/vmail_<versione>_<arch>.deb            (Debian/Ubuntu: sudo apt install ./vmail_….deb)
# Uso: packaging/linux/build-packages.sh [linux-x64|linux-arm64] [versione]
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
RID="${1:-linux-x64}"
VERSION="${2:-$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$ROOT/src/VMail/VMail.csproj")}"
case "$RID" in
  linux-x64) DEB_ARCH=amd64 ;;
  linux-arm64) DEB_ARCH=arm64 ;;
  *) echo "RID non supportato: $RID" >&2; exit 1 ;;
esac

DIST="$ROOT/dist"
WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT
mkdir -p "$DIST"

echo "→ dotnet publish ($RID, $VERSION)"
dotnet publish "$ROOT/src/VMail/VMail.csproj" -c Release -r "$RID" --self-contained true \
  -p:Version="$VERSION" -p:DebugType=none -o "$WORK/app" --nologo -v quiet

# ── tar.gz ──
NAME="vmail-$VERSION-$RID"
mkdir -p "$WORK/$NAME"
cp -a "$WORK/app" "$WORK/$NAME/app"
cp "$ROOT/packaging/install.sh" "$ROOT/packaging/uninstall.sh" "$ROOT/packaging/vmail.desktop" \
   "$ROOT/packaging/vmail.svg" "$ROOT"/packaging/vmail-*.png "$WORK/$NAME/"
tar -C "$WORK" -czf "$DIST/$NAME.tar.gz" "$NAME"
echo "✓ $DIST/$NAME.tar.gz"

# ── .deb ──
PKG="$WORK/deb"
mkdir -p "$PKG/DEBIAN" "$PKG/opt" "$PKG/usr/bin" "$PKG/usr/share/applications"
cp -a "$WORK/app" "$PKG/opt/vmail"
ln -s /opt/vmail/VMail "$PKG/usr/bin/vmail"
sed "s|^Exec=.*|Exec=/opt/vmail/VMail|" "$ROOT/packaging/vmail.desktop" > "$PKG/usr/share/applications/vmail.desktop"
install -Dm644 "$ROOT/packaging/vmail.svg" "$PKG/usr/share/icons/hicolor/scalable/apps/vmail.svg"
for size in 16 32 48 64 128 256 512; do
  install -Dm644 "$ROOT/packaging/vmail-$size.png" "$PKG/usr/share/icons/hicolor/${size}x${size}/apps/vmail.png"
done
chmod -R u+rwX,go+rX,go-w "$PKG"
SIZE_KB="$(du -sk "$PKG" | cut -f1)"
cat > "$PKG/DEBIAN/control" <<CONTROL
Package: vmail
Version: $VERSION
Section: mail
Priority: optional
Architecture: $DEB_ARCH
Installed-Size: $SIZE_KB
Depends: libc6, libstdc++6, libfontconfig1, libx11-6, libice6, libsm6, libicu76 | libicu74 | libicu72 | libicu70
Recommends: libnotify-bin, libsecret-tools
Maintainer: _dpDev <noreply@users.noreply.github.com>
Homepage: https://github.com/dariopacifici/VMail
Description: VMail - client per Gmail
 Client di posta desktop dedicato a Gmail (IMAP/SMTP) con etichette ad albero,
 allegati, posticipa, invio programmato e password nel portachiavi di sistema.
CONTROL
cat > "$PKG/DEBIAN/postinst" <<'POST'
#!/bin/sh
set -e
command -v update-desktop-database >/dev/null && update-desktop-database -q /usr/share/applications || true
command -v gtk-update-icon-cache >/dev/null && gtk-update-icon-cache -q -t -f /usr/share/icons/hicolor || true
exit 0
POST
cp "$PKG/DEBIAN/postinst" "$PKG/DEBIAN/postrm"
chmod 755 "$PKG/DEBIAN/postinst" "$PKG/DEBIAN/postrm"
dpkg-deb --root-owner-group --build "$PKG" "$DIST/vmail_${VERSION}_${DEB_ARCH}.deb" >/dev/null
echo "✓ $DIST/vmail_${VERSION}_${DEB_ARCH}.deb"
