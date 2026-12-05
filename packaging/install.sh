#!/usr/bin/env bash
# Installa VMail per l'utente corrente su Linux (nessun privilegio di root richiesto).
#
#  - dai sorgenti (richiede .NET SDK 10):   ./packaging/install.sh
#  - dall'archivio della release (.tar.gz):  ./install.sh   (nessun .NET richiesto)
#
# Variabili: PREFIX (predefinito ~/.local).
set -euo pipefail

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PREFIX="${PREFIX:-$HOME/.local}"
APP_DIR="$PREFIX/opt/vmail"
ICONS="$PREFIX/share/icons/hicolor"

if [[ -x "$HERE/app/VMail" ]]; then
  echo "→ Copia di VMail in $APP_DIR"
  rm -rf "$APP_DIR"
  mkdir -p "$APP_DIR"
  cp -a "$HERE/app/." "$APP_DIR/"
else
  command -v dotnet >/dev/null || { echo "✗ Serve il .NET SDK 10 (https://dot.net) oppure usa l'archivio della release." >&2; exit 1; }
  echo "→ Compilazione di VMail in $APP_DIR"
  rm -rf "$APP_DIR"
  dotnet publish "$HERE/../src/VMail/VMail.csproj" -c Release -r "linux-$(uname -m | sed 's/x86_64/x64/;s/aarch64/arm64/')" \
    --self-contained false -p:DebugType=none -o "$APP_DIR" --nologo -v quiet
fi

mkdir -p "$PREFIX/bin"
ln -sf "$APP_DIR/VMail" "$PREFIX/bin/vmail"

echo "→ Installazione icone"
install -Dm644 "$HERE/vmail.svg" "$ICONS/scalable/apps/vmail.svg"
for size in 16 32 48 64 128 256 512; do
  install -Dm644 "$HERE/vmail-$size.png" "$ICONS/${size}x${size}/apps/vmail.png"
done

echo "→ Voce di menu"
install -Dm644 "$HERE/vmail.desktop" "$PREFIX/share/applications/vmail.desktop"
sed -i "s|^Exec=.*|Exec=$APP_DIR/VMail|" "$PREFIX/share/applications/vmail.desktop"

command -v update-desktop-database >/dev/null && update-desktop-database -q "$PREFIX/share/applications" || true
command -v gtk-update-icon-cache >/dev/null && gtk-update-icon-cache -q -t -f "$ICONS" 2>/dev/null || true
command -v kbuildsycoca6 >/dev/null && kbuildsycoca6 --noincremental >/dev/null 2>&1 || true

echo "✓ VMail installato: lo trovi nel menu delle applicazioni (Internet → VMail) o lanciando 'vmail'."
