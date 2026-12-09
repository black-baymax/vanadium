#!/usr/bin/env bash
set -euo pipefail

if [ "$#" -lt 3 ]; then
  echo "Usage: $0 <stage_dir> <version> <output_dmg>" >&2
  exit 2
fi

STAGE_DIR="$1"
VERSION="${2#v}"
OUTPUT_DMG="$3"
SHORT_VERSION="${VERSION%%-*}"
SHORT_VERSION="${SHORT_VERSION%%+*}"

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
WORK_DIR="$(mktemp -d)"
trap 'rm -rf "$WORK_DIR"' EXIT

DMG_STAGE="$WORK_DIR/dmg-root"
APP_BUNDLE="$DMG_STAGE/Vanadium.app"
mkdir -p "$APP_BUNDLE/Contents/MacOS" "$APP_BUNDLE/Contents/Resources"

sed \
  -e "s|@VERSION@|${VERSION}|g" \
  -e "s|@SHORT_VERSION@|${SHORT_VERSION}|g" \
  "$SCRIPT_DIR/Info.plist.template" > "$APP_BUNDLE/Contents/Info.plist"

cp "$SCRIPT_DIR/vanadium.icns" "$APP_BUNDLE/Contents/Resources/vanadium.icns"

cp -R "${STAGE_DIR%/}/." "$APP_BUNDLE/Contents/MacOS/"
chmod +x "$APP_BUNDLE/Contents/MacOS/Vanadium" 2>/dev/null || true
chmod +x "$APP_BUNDLE/Contents/MacOS/Vanadium.Updater" 2>/dev/null || true

if [ -d "$APP_BUNDLE/Contents/MacOS/bin" ]; then
  while IFS= read -r -d '' file; do
    case "$file" in
      *.dat|*.mmdb|*.metadb|*.srs|*.json|*.txt|*.yaml|*.yml|*.exe|*.dll|*.so|*.dylib)
        chmod 0644 "$file"
        ;;
      *)
        chmod +x "$file"
        ;;
    esac
  done < <(find "$APP_BUNDLE/Contents/MacOS/bin" -type f -print0)
fi

if command -v codesign >/dev/null 2>&1; then
  codesign --force --deep --sign - "$APP_BUNDLE" || true
fi

ln -s /Applications "$DMG_STAGE/Applications"

mkdir -p "$(dirname "$OUTPUT_DMG")"
rm -f "$OUTPUT_DMG"
hdiutil create \
  -volname "Vanadium" \
  -srcfolder "$DMG_STAGE" \
  -ov \
  -format UDZO \
  "$OUTPUT_DMG"

echo "Built macOS DMG: $OUTPUT_DMG"
