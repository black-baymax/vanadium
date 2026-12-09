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

APP_ID="io.github.black_baymax.vanadium"
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
WORK_DIR="$(mktemp -d)"
trap 'rm -rf "$WORK_DIR"' EXIT

APPDIR="$WORK_DIR/Vanadium.AppDir"
mkdir -p \
  "$APPDIR/usr/bin" \
  "$APPDIR/usr/share/applications" \
  "$APPDIR/usr/share/icons/hicolor/256x256/apps" \
  "$APPDIR/usr/share/icons/hicolor/scalable/apps" \
  "$APPDIR/usr/share/metainfo"
chmod 0755 "$APPDIR"

cp -R "${STAGE_DIR%/}/." "$APPDIR/usr/bin/"
find "$APPDIR/usr/bin" -type d -exec chmod 0755 {} +
while IFS= read -r -d '' file; do
  case "$file" in
    *.dll|*.pdb|*.json|*.xml|*.a|*.dat|*.mmdb|*.metadb|*.srs|*.txt|*.yaml|*.yml|*.exe|*.dylib|*.config|*.deps|*.png|*.svg|*.ico|*.icns)
      chmod 0644 "$file"
      ;;
    *.so|*.so.*)
      chmod 0755 "$file"
      ;;
    "$APPDIR/usr/bin/Vanadium"|"$APPDIR/usr/bin/Vanadium.Updater"|"$APPDIR/usr/bin/createdump")
      chmod 0755 "$file"
      ;;
    "$APPDIR/usr/bin/bin/"*)
      chmod 0755 "$file"
      ;;
    *)
      chmod a+rX "$file"
      ;;
  esac
done < <(find "$APPDIR/usr/bin" -type f -print0)

sed 's|^Exec=.*|Exec=Vanadium %U|' "$SCRIPT_DIR/${APP_ID}.desktop" > "$APPDIR/${APP_ID}.desktop"
chmod 0644 "$APPDIR/${APP_ID}.desktop"
install -m 0644 "$APPDIR/${APP_ID}.desktop" "$APPDIR/usr/share/applications/${APP_ID}.desktop"
install -m 0644 "$SCRIPT_DIR/vanadium.png" "$APPDIR/vanadium.png"
install -m 0644 "$SCRIPT_DIR/vanadium.png" "$APPDIR/usr/share/icons/hicolor/256x256/apps/vanadium.png"
install -m 0644 "$SCRIPT_DIR/vanadium.svg" "$APPDIR/usr/share/icons/hicolor/scalable/apps/vanadium.svg"
ln -sf vanadium.png "$APPDIR/.DirIcon"

APPSTREAM_VERSION="$VERSION"
RELEASE_TYPE="stable"
if [[ "$VERSION" == *-* ]]; then
  RELEASE_TYPE="development"
  APPSTREAM_VERSION="${VERSION//-/\~}"
fi
RELEASE_DATE="$(date -u +%Y-%m-%d)"
python3 - "$SCRIPT_DIR/${APP_ID}.appdata.xml" "$APPDIR/usr/share/metainfo/${APP_ID}.appdata.xml" "$APPSTREAM_VERSION" "$RELEASE_DATE" "$RELEASE_TYPE" <<'PY'
import re, sys
from pathlib import Path

src, dst, ver, dt, rtype = sys.argv[1:6]
text = Path(src).read_text(encoding="utf-8")
text = re.sub(
    r"<release\b[^>]*/>",
    f'<release version="{ver}" type="{rtype}" date="{dt}" />',
    text,
    count=1,
)
Path(dst).write_text(text, encoding="utf-8")
PY
chmod 0644 "$APPDIR/usr/share/metainfo/${APP_ID}.appdata.xml"

cat > "$APPDIR/AppRun" <<'EOF'
#!/usr/bin/env sh
HERE="$(dirname "$(readlink -f "$0")")"
export PATH="${HERE}/usr/bin:${PATH}"
export LD_LIBRARY_PATH="${HERE}/usr/bin:${LD_LIBRARY_PATH:-}"
exec "${HERE}/usr/bin/Vanadium" "$@"
EOF
chmod 0755 "$APPDIR/AppRun"

chmod -R a+rX "$APPDIR"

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
