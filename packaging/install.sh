#!/usr/bin/env bash
# Installa VMail per l'utente corrente (nessun privilegio di root richiesto).
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
PREFIX="${PREFIX:-$HOME/.local}"
APP_DIR="$PREFIX/opt/vmail"
ICONS="$PREFIX/share/icons/hicolor"

echo "→ Compilazione di VMail in $APP_DIR"
dotnet publish "$ROOT/src/VMail/VMail.csproj" -c Release -r linux-x64 --self-contained false \
  -p:DebugType=none -o "$APP_DIR" --nologo -v quiet

mkdir -p "$PREFIX/bin"
ln -sf "$APP_DIR/VMail" "$PREFIX/bin/vmail"

echo "→ Installazione icone"
install -Dm644 "$ROOT/packaging/vmail.svg" "$ICONS/scalable/apps/vmail.svg"
for size in 16 32 48 64 128 256 512; do
  install -Dm644 "$ROOT/packaging/vmail-$size.png" "$ICONS/${size}x${size}/apps/vmail.png"
done

echo "→ Voce di menu"
install -Dm644 "$ROOT/packaging/vmail.desktop" "$PREFIX/share/applications/vmail.desktop"
sed -i "s|^Exec=.*|Exec=$APP_DIR/VMail|" "$PREFIX/share/applications/vmail.desktop"

command -v update-desktop-database >/dev/null && update-desktop-database -q "$PREFIX/share/applications" || true
command -v gtk-update-icon-cache >/dev/null && gtk-update-icon-cache -q -t -f "$ICONS" 2>/dev/null || true
command -v kbuildsycoca6 >/dev/null && kbuildsycoca6 --noincremental >/dev/null 2>&1 || true

echo "✓ VMail installato: lo trovi nel menu di KDE (Internet → VMail) o lanciando 'vmail'."
