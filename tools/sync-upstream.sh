#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
TMP_DIR="$(mktemp -d)"
trap 'rm -rf "$TMP_DIR"' EXIT

V2RAYN_REPO="${V2RAYN_REPO:-https://github.com/2dust/v2rayN.git}"
V2RAYN_REF="${V2RAYN_REF:-master}"
HOTKEYS_REPO="${HOTKEYS_REPO:-https://github.com/2dust/GlobalHotKeys.git}"
HOTKEYS_REF="${HOTKEYS_REF:-main}"

echo "Cloning $V2RAYN_REPO ($V2RAYN_REF)..."
git clone --depth 1 --branch "$V2RAYN_REF" "$V2RAYN_REPO" "$TMP_DIR/v2rayN"
echo "Cloning $HOTKEYS_REPO ($HOTKEYS_REF)..."
git clone --depth 1 --branch "$HOTKEYS_REF" "$HOTKEYS_REPO" "$TMP_DIR/GlobalHotKeys"

V2RAYN_SHA="$(git -C "$TMP_DIR/v2rayN" rev-parse HEAD)"
HOTKEYS_SHA="$(git -C "$TMP_DIR/GlobalHotKeys" rev-parse HEAD)"

rm -rf "$ROOT_DIR/upstream/ServiceLib" "$ROOT_DIR/upstream/ServiceLib.UdpTest" "$ROOT_DIR/upstream/ServiceLib.Tests" "$ROOT_DIR/upstream/GlobalHotKeys"
cp -a "$TMP_DIR/v2rayN/v2rayN/ServiceLib" "$ROOT_DIR/upstream/ServiceLib"
cp -a "$TMP_DIR/v2rayN/v2rayN/ServiceLib.UdpTest" "$ROOT_DIR/upstream/ServiceLib.UdpTest"
cp -a "$TMP_DIR/v2rayN/v2rayN/ServiceLib.Tests" "$ROOT_DIR/upstream/ServiceLib.Tests"
cp -a "$TMP_DIR/GlobalHotKeys/src/GlobalHotKeys" "$ROOT_DIR/upstream/GlobalHotKeys"

# Guard PublishAot in ServiceLib.Tests so standard dotnet build/run stays fast
python3 - "$ROOT_DIR/upstream/ServiceLib.Tests/ServiceLib.Tests.csproj" <<'PY'
import sys
from pathlib import Path
p = Path(sys.argv[1])
text = p.read_text(encoding="utf-8")
text = text.replace("<PublishAot>true</PublishAot>", "<PublishAot Condition=\"'$(IsAot)' == 'true'\">true</PublishAot>")
p.write_text(text, encoding="utf-8")
PY

cat > "$ROOT_DIR/upstream/UPSTREAM.md" <<EOF
# Upstream Backend Provenance

\`Vanadium\` vendors only the pure .NET core/backend libraries from \`2dust/v2rayN\` and \`2dust/GlobalHotKeys\` (zero WPF/Avalonia/XAML dependencies).

- **2dust/v2rayN**: \`$V2RAYN_SHA\`
  - \`v2rayN/ServiceLib\` -> \`upstream/ServiceLib\`
  - \`v2rayN/ServiceLib.UdpTest\` -> \`upstream/ServiceLib.UdpTest\`
  - \`v2rayN/ServiceLib.Tests\` -> \`upstream/ServiceLib.Tests\` (with \`PublishAot\` guarded by \`\$(IsAot) == 'true'\`)
- **2dust/GlobalHotKeys**: \`$HOTKEYS_SHA\`
  - \`src/GlobalHotKeys\` -> \`upstream/GlobalHotKeys\`

To resync from upstream, run \`./tools/sync-upstream.sh\`.
EOF

echo "Synced upstream ServiceLib ($V2RAYN_SHA) and GlobalHotKeys ($HOTKEYS_SHA)."
