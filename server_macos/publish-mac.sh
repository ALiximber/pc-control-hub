#!/bin/bash
set -e

SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
cd "$SCRIPT_DIR"

ARCH="$(uname -m)"
if [ "$ARCH" = "arm64" ]; then
    RID="osx-arm64"
else
    RID="osx-x64"
fi

OUT_DIR="$SCRIPT_DIR/publish_$RID"
rm -rf "$OUT_DIR"

echo "[1/2] Compilando MacControlServer para $RID..."
dotnet publish "./MacControlServer.csproj" \
    -c Release \
    -r "$RID" \
    --self-contained true \
    -p:PublishSingleFile=true \
    -p:DebugType=None \
    -p:DebugSymbols=false \
    -o "$OUT_DIR"

cp "$SCRIPT_DIR/install-autostart-mac.sh" "$OUT_DIR/install-autostart-mac.sh"
chmod +x "$OUT_DIR/MacControlServer" "$OUT_DIR/install-autostart-mac.sh"
chmod +x "$OUT_DIR/scripts/"*.sh 2>/dev/null || true
xattr -cr "$OUT_DIR" 2>/dev/null || true

echo ""
echo "[2/2] Compilación lista en: $OUT_DIR"
echo "Ejecuta: cd \"$OUT_DIR\" && ./MacControlServer"
