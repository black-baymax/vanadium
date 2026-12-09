#!/usr/bin/env bash
set -euo pipefail

if [ "$#" -lt 4 ]; then
  echo "Usage: $0 <stage_dir> <version> <arch: x64|arm64> <output_deb>" >&2
  exit 2
fi

STAGE_DIR="$1"
RAW_VERSION="${2#v}"
ARCH_IN="$3"
OUTPUT_DEB="$4"

case "$ARCH_IN" in
  x64|amd64)
    DEB_ARCH="amd64"
    ;;
  arm64|aarch64)
    DEB_ARCH="arm64"
    ;;
  *)
    echo "Unsupported architecture for .deb: $ARCH_IN" >&2
    exit 1
    ;;
esac

# Debian version sorting treats '~' as pre-release (< base release)
DEB_VERSION="${RAW_VERSION//-/\~}"
DEB_VERSION="${DEB_VERSION%%+*}"

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
WORK_DIR="$(mktemp -d)"
trap 'rm -rf "$WORK_DIR"' EXIT

PKG_ROOT="$WORK_DIR/pkg"
mkdir -p \
  "$PKG_ROOT/DEBIAN" \
  "$PKG_ROOT/opt/vanadium" \
  "$PKG_ROOT/usr/bin" \
  "$PKG_ROOT/usr/share/applications" \
  "$PKG_ROOT/usr/share/icons/hicolor/scalable/apps"

cp -R "${STAGE_DIR%/}/." "$PKG_ROOT/opt/vanadium/"
chmod 0755 "$PKG_ROOT/opt/vanadium/Vanadium" 2>/dev/null || true
chmod 0755 "$PKG_ROOT/opt/vanadium/Vanadium.Updater" 2>/dev/null || true

if [ -d "$PKG_ROOT/opt/vanadium/bin" ]; then
  while IFS= read -r -d '' file; do
    case "$file" in
      *.dat|*.mmdb|*.metadb|*.srs|*.json|*.txt|*.yaml|*.yml|*.exe|*.dll|*.so|*.dylib)
        chmod 0644 "$file"
        ;;
      *)
        chmod 0755 "$file"
        ;;
    esac
  done < <(find "$PKG_ROOT/opt/vanadium/bin" -type f -print0)
fi

ln -sf /opt/vanadium/Vanadium "$PKG_ROOT/usr/bin/vanadium"
install -m 0644 "$SCRIPT_DIR/vanadium.desktop" "$PKG_ROOT/usr/share/applications/vanadium.desktop"
install -m 0644 "$SCRIPT_DIR/vanadium.svg" "$PKG_ROOT/usr/share/icons/hicolor/scalable/apps/vanadium.svg"

INSTALLED_SIZE="$(du -ks "$PKG_ROOT" | awk '{print $1}')"

cat > "$PKG_ROOT/DEBIAN/control" <<EOF
Package: vanadium
Version: $DEB_VERSION
Section: net
Priority: optional
Architecture: $DEB_ARCH
Maintainer: black-baymax <https://github.com/black-baymax/vanadium>
Installed-Size: $INSTALLED_SIZE
Depends: libc6, libstdc++6, libx11-6, libfontconfig1
Recommends: desktop-file-utils
Homepage: https://black-baymax.github.io/vanadium/
Description: Native CUI desktop proxy client powered by v2rayN ServiceLib
 Vanadium delivers a clean single-window workspace over v2rayN ServiceLib
 with OKLab themes, glass cards, live logs, connections, and routing studio.
EOF

cat > "$PKG_ROOT/DEBIAN/postinst" <<'EOF'
#!/bin/sh
set -e
if command -v update-desktop-database >/dev/null 2>&1; then
  update-desktop-database -q /usr/share/applications || true
fi
if command -v gtk-update-icon-cache >/dev/null 2>&1; then
  gtk-update-icon-cache -q -t -f /usr/share/icons/hicolor || true
fi
EOF
chmod 0755 "$PKG_ROOT/DEBIAN/postinst"

cat > "$PKG_ROOT/DEBIAN/postrm" <<'EOF'
#!/bin/sh
set -e
if command -v update-desktop-database >/dev/null 2>&1; then
  update-desktop-database -q /usr/share/applications || true
fi
EOF
chmod 0755 "$PKG_ROOT/DEBIAN/postrm"

mkdir -p "$(dirname "$OUTPUT_DEB")"
dpkg-deb --build --root-owner-group "$PKG_ROOT" "$OUTPUT_DEB"
echo "Built Debian package: $OUTPUT_DEB"
