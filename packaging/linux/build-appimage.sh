#!/usr/bin/env bash
set -euo pipefail

if [ "$#" -lt 4 ]; then
  echo "Usage: $0 <stage_dir> <version> <arch: x64|arm64> <output_appimage>" >&2
  exit 2
fi

STAGE_DIR="$1"
VERSION="${2#v}"
ARCH_IN="$3"
OUTPUT_APPIMAGE="$4"

case "$ARCH_IN" in
  x64|amd64|x86_64)
    APPIMAGE_ARCH="x86_64"
    ;;
  arm64|aarch64)
    APPIMAGE_ARCH="aarch64"
    ;;
  *)
    echo "Unsupported architecture for AppImage: $ARCH_IN" >&2
    exit 1
    ;;
esac

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
WORK_DIR="$(mktemp -d)"
trap 'rm -rf "$WORK_DIR"' EXIT

APPDIR="$WORK_DIR/Vanadium.AppDir"
mkdir -p \
  "$APPDIR/usr/bin" \
  "$APPDIR/usr/share/applications" \
  "$APPDIR/usr/share/icons/hicolor/scalable/apps"

cp -R "${STAGE_DIR%/}/." "$APPDIR/usr/bin/"
chmod 0755 "$APPDIR/usr/bin/Vanadium" 2>/dev/null || true
chmod 0755 "$APPDIR/usr/bin/Vanadium.Updater" 2>/dev/null || true

if [ -d "$APPDIR/usr/bin/bin" ]; then
  while IFS= read -r -d '' file; do
    case "$file" in
      *.dat|*.mmdb|*.metadb|*.srs|*.json|*.txt|*.yaml|*.yml|*.exe|*.dll|*.so|*.dylib)
        chmod 0644 "$file"
        ;;
      *)
        chmod 0755 "$file"
        ;;
    esac
  done < <(find "$APPDIR/usr/bin/bin" -type f -print0)
fi

sed 's|^Exec=.*|Exec=Vanadium %U|' "$SCRIPT_DIR/vanadium.desktop" > "$APPDIR/vanadium.desktop"
cp "$APPDIR/vanadium.desktop" "$APPDIR/usr/share/applications/vanadium.desktop"
cp "$SCRIPT_DIR/vanadium.svg" "$APPDIR/vanadium.svg"
cp "$SCRIPT_DIR/vanadium.svg" "$APPDIR/usr/share/icons/hicolor/scalable/apps/vanadium.svg"
ln -sf vanadium.svg "$APPDIR/.DirIcon"

cat > "$APPDIR/AppRun" <<'EOF'
#!/usr/bin/env sh
HERE="$(dirname "$(readlink -f "$0")")"
export PATH="${HERE}/usr/bin:${PATH}"
export LD_LIBRARY_PATH="${HERE}/usr/bin:${LD_LIBRARY_PATH:-}"
exec "${HERE}/usr/bin/Vanadium" "$@"
EOF
chmod 0755 "$APPDIR/AppRun"

TOOL_BIN="$(command -v appimagetool || true)"
if [ -z "$TOOL_BIN" ]; then
  HOST_ARCH="$(uname -m)"
  TOOL_BIN="$WORK_DIR/appimagetool-${HOST_ARCH}.AppImage"
  TOOL_URL="https://github.com/AppImage/appimagetool/releases/download/continuous/appimagetool-${HOST_ARCH}.AppImage"
  echo "Downloading appimagetool from $TOOL_URL..."
  curl -fsSL --retry 3 --retry-delay 2 "$TOOL_URL" -o "$TOOL_BIN"
  chmod +x "$TOOL_BIN"
fi

EXTRA_ARGS=()
if [ "$APPIMAGE_ARCH" = "aarch64" ] && [ "$(uname -m)" != "aarch64" ]; then
  RUNTIME_FILE="$WORK_DIR/runtime-aarch64"
  echo "Downloading aarch64 AppImage type2 runtime..."
  curl -fsSL --retry 3 --retry-delay 2 \
    "https://github.com/AppImage/type2-runtime/releases/download/continuous/runtime-aarch64" \
    -o "$RUNTIME_FILE"
  EXTRA_ARGS+=(--runtime-file "$RUNTIME_FILE")
fi

mkdir -p "$(dirname "$OUTPUT_APPIMAGE")"
VERSION="$VERSION" ARCH="$APPIMAGE_ARCH" \
  "$TOOL_BIN" --appimage-extract-and-run "${EXTRA_ARGS[@]}" "$APPDIR" "$OUTPUT_APPIMAGE"

chmod +x "$OUTPUT_APPIMAGE"
echo "Built AppImage: $OUTPUT_APPIMAGE"
