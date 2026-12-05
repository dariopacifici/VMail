#!/usr/bin/env bash
# Rimuove VMail installato con install.sh (impostazioni e password in KDE Wallet restano).
set -euo pipefail
PREFIX="${PREFIX:-$HOME/.local}"
rm -rf "$PREFIX/opt/vmail"
rm -f "$PREFIX/bin/vmail" "$PREFIX/share/applications/vmail.desktop"
find "$PREFIX/share/icons/hicolor" -name 'vmail.*' -delete 2>/dev/null || true
command -v kbuildsycoca6 >/dev/null && kbuildsycoca6 >/dev/null 2>&1 || true
echo "✓ VMail rimosso."
