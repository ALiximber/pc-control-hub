#!/bin/bash
set -e

REPO_DIR="$(cd "$(dirname "$0")" && pwd)"
cd "$REPO_DIR"

ARCH="$(uname -m)"
if [ "$ARCH" = "arm64" ]; then
    ARCHIVE="releases/mac_apple_silicon_arm64.tar.gz"
    FOLDER="publish_osx-arm64"
    echo "[INFO] Mac con Apple Silicon ($ARCH) detectada."
else
    ARCHIVE="releases/mac_intel_x64.tar.gz"
    FOLDER="publish_osx-x64"
    echo "[INFO] Mac con procesador Intel ($ARCH) detectada."
fi

mkdir -p "$REPO_DIR/mac_runtime"
if [ ! -f "$REPO_DIR/mac_runtime/$FOLDER/MacControlServer" ]; then
    echo "[INFO] Extrayendo servidor precompilado ($ARCHIVE)..."
    tar -xzf "$REPO_DIR/$ARCHIVE" -C "$REPO_DIR/mac_runtime"
fi

cd "$REPO_DIR/mac_runtime/$FOLDER"
xattr -cr . 2>/dev/null || true
chmod +x MacControlServer install-autostart-mac.sh
chmod +x scripts/*.sh 2>/dev/null || true

echo "[OK] Iniciando MacControlServer..."
./MacControlServer
