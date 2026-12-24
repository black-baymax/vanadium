#!/usr/bin/env bash
set -euo pipefail

if [ "$#" -lt 2 ]; then
  echo "Usage: $0 <rid> <stage_dir>" >&2
  exit 2
fi

RID="$1"
STAGE_DIR="$2"

case "$RID" in
  win-x64)
    ARCHIVE="v2rayN-windows-64.zip"
    IS_WINDOWS=1
    ;;
  win-arm64)
    ARCHIVE="v2rayN-windows-arm64.zip"
    IS_WINDOWS=1
    ;;
  linux-x64)
    ARCHIVE="v2rayN-linux-64.zip"
    IS_WINDOWS=0
    ;;
  linux-arm64)
    ARCHIVE="v2rayN-linux-arm64.zip"
    IS_WINDOWS=0
    ;;
  osx-arm64)
    ARCHIVE="v2rayN-macos-arm64.zip"
    IS_WINDOWS=0
    ;;
  *)
    echo "Unsupported RID for core bundle: $RID" >&2
    exit 1
    ;;
esac

URL="https://github.com/2dust/v2rayN-core-bin/raw/master/${ARCHIVE}"
TMP_DIR="$(mktemp -d)"
trap 'rm -rf "$TMP_DIR"' EXIT

echo "Downloading $URL..."
curl -fsSL --retry 3 --retry-delay 2 "$URL" -o "$TMP_DIR/$ARCHIVE"

mkdir -p "$TMP_DIR/extracted"
if command -v unzip >/dev/null 2>&1; then
  unzip -q "$TMP_DIR/$ARCHIVE" -d "$TMP_DIR/extracted"
elif command -v 7z >/dev/null 2>&1; then
  7z x -y -o"$TMP_DIR/extracted" "$TMP_DIR/$ARCHIVE" >/dev/null
elif command -v python3 >/dev/null 2>&1; then
  python3 -m zipfile -e "$TMP_DIR/$ARCHIVE" "$TMP_DIR/extracted"
elif command -v powershell.exe >/dev/null 2>&1; then
  WIN_SRC="$(cygpath -w "$TMP_DIR/$ARCHIVE" 2>/dev/null || echo "$TMP_DIR/$ARCHIVE")"
  WIN_DST="$(cygpath -w "$TMP_DIR/extracted" 2>/dev/null || echo "$TMP_DIR/extracted")"
  powershell.exe -NoProfile -NonInteractive -Command "Expand-Archive -LiteralPath '$WIN_SRC' -DestinationPath '$WIN_DST' -Force"
else
  echo "Error: no zip extractor found (tried unzip, 7z, python3, powershell.exe)" >&2
  exit 1
fi

SRC_BIN="$(find "$TMP_DIR/extracted" -type d -name bin | head -n 1)"
if [ -z "$SRC_BIN" ] || [ ! -d "$SRC_BIN" ]; then
  echo "Error: bin directory not found inside $ARCHIVE" >&2
  exit 1
fi

DEST_BIN="${STAGE_DIR%/}/bin"
mkdir -p "$DEST_BIN"
cp -R "$SRC_BIN"/. "$DEST_BIN"/

if [ "$IS_WINDOWS" -eq 0 ]; then
  while IFS= read -r -d '' file; do
    case "$file" in
      *.dat|*.mmdb|*.metadb|*.srs|*.json|*.txt|*.yaml|*.yml|*.exe|*.dll|*.so|*.dylib)
        chmod 0644 "$file"
        ;;
      *)
        chmod +x "$file"
        ;;
    esac
  done < <(find "$DEST_BIN" -type f -print0)
fi

echo "Core binaries bundled into $DEST_BIN"
