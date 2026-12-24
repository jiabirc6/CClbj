#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"
APP_DIR="$SCRIPT_DIR/CClbj.app"
CONTENTS="$APP_DIR/Contents"
MACOS_DIR="$CONTENTS/MacOS"
RES_DIR="$CONTENTS/Resources"

echo "[1/3] Creating CClbj.app bundle structure..."
rm -rf "$APP_DIR"
mkdir -p "$MACOS_DIR" "$RES_DIR"

cat > "$CONTENTS/Info.plist" << 'EOF'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>CFBundleName</key>
    <string>CClbj</string>
    <key>CFBundleDisplayName</key>
    <string>CClbj</string>
    <key>CFBundleIdentifier</key>
    <string>com.jiabirc6.CClbj</string>
    <key>CFBundleVersion</key>
    <string>1.2.1</string>
    <key>CFBundleShortVersionString</key>
    <string>1.2.1</string>
    <key>CFBundleExecutable</key>
    <string>CClbj</string>
    <key>CFBundleIconFile</key>
    <string>AppIcon</string>
    <key>CFBundlePackageType</key>
    <string>APPL</string>
    <key>LSMinimumSystemVersion</key>
    <string>13.0</string>
    <key>LSUIElement</key>
    <true/>
    <key>NSHighResolutionCapable</key>
    <true/>
</dict>
</plist>
EOF

echo "[2/3] Generating AppIcon.icns from assets/icon.png..."
if [[ -f "$REPO_ROOT/assets/icon.png" ]] && command -v sips >/dev/null 2>&1 && command -v iconutil >/dev/null 2>&1; then
    ICONSET="$SCRIPT_DIR/AppIcon.iconset"
    rm -rf "$ICONSET"
    mkdir -p "$ICONSET"
    for sz in 16 32 128 256 512; do
        sips -z "$sz" "$sz" "$REPO_ROOT/assets/icon.png" --out "$ICONSET/icon_${sz}x${sz}.png" >/dev/null
        sips -z "$((sz * 2))" "$((sz * 2))" "$REPO_ROOT/assets/icon.png" --out "$ICONSET/icon_${sz}x${sz}@2x.png" >/dev/null
    done
    iconutil -c icns "$ICONSET" -o "$RES_DIR/AppIcon.icns"
    rm -rf "$ICONSET"
else
    echo "  (Skipping icns generation - sips/iconutil or assets/icon.png missing)"
fi

echo "[3/3] Compiling CClbjMac.swift..."
swiftc -O \
    -target "$(uname -m)-apple-macos13.0" \
    "$SCRIPT_DIR/CClbjMac.swift" \
    -o "$MACOS_DIR/CClbj"

chmod +x "$MACOS_DIR/CClbj"
echo "[OK] Built $APP_DIR"
