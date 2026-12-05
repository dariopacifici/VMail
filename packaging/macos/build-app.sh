#!/usr/bin/env bash
# Crea VMail.app e l'immagine disco per macOS 12 o successivo:
#   dist/VMail.app
#   dist/VMail-<versione>-macos-<arch>.dmg   (solo se eseguito su macOS: usa hdiutil)
# Uso: packaging/macos/build-app.sh [osx-arm64|osx-x64] [versione]
# Firma: ad-hoc per impostazione predefinita; con CODESIGN_IDENTITY="Developer ID Application: …"
# usa il tuo certificato (poi si può notarizzare con xcrun notarytool).
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
RID="${1:-osx-arm64}"
VERSION="${2:-$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$ROOT/src/VMail/VMail.csproj")}"
ARCH="${RID#osx-}"
DIST="$ROOT/dist"
APP="$DIST/VMail.app"

rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"

echo "→ dotnet publish ($RID, $VERSION)"
dotnet publish "$ROOT/src/VMail/VMail.csproj" -c Release -r "$RID" --self-contained true \
  -p:Version="$VERSION" -p:DebugType=none -p:UseAppHost=true -o "$APP/Contents/MacOS" --nologo -v quiet

cp "$ROOT/packaging/vmail.icns" "$APP/Contents/Resources/vmail.icns"
sed "s/@VERSION@/$VERSION/g" "$ROOT/packaging/macos/Info.plist" > "$APP/Contents/Info.plist"
chmod +x "$APP/Contents/MacOS/VMail"

if command -v codesign >/dev/null; then
  echo "→ Firma del bundle (${CODESIGN_IDENTITY:-ad-hoc})"
  codesign --force --deep --options runtime --timestamp=none \
    --entitlements "$ROOT/packaging/macos/VMail.entitlements" \
    --sign "${CODESIGN_IDENTITY:--}" "$APP"
fi
echo "✓ $APP"

if command -v hdiutil >/dev/null; then
  STAGE="$(mktemp -d)"
  trap 'rm -rf "$STAGE"' EXIT
  cp -R "$APP" "$STAGE/"
  ln -s /Applications "$STAGE/Applications"
  DMG="$DIST/VMail-$VERSION-macos-$ARCH.dmg"
  rm -f "$DMG"
  hdiutil create -volname "VMail $VERSION" -srcfolder "$STAGE" -ov -format UDZO "$DMG" >/dev/null
  echo "✓ $DMG"
else
  (cd "$DIST" && tar -czf "VMail-$VERSION-macos-$ARCH.app.tar.gz" VMail.app)
  echo "✓ $DIST/VMail-$VERSION-macos-$ARCH.app.tar.gz (hdiutil non disponibile: niente .dmg)"
fi
