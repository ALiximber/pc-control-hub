#!/bin/bash
set -e

SERVER_DIR="$(cd "$(dirname "$0")" && pwd)"
SERVER_BIN="$SERVER_DIR/MacControlServer"
PLIST_PATH="$HOME/Library/LaunchAgents/com.pccontrolhub.macserver.plist"

if [ "$1" = "--uninstall" ]; then
    launchctl unload "$PLIST_PATH" 2>/dev/null || true
    rm -f "$PLIST_PATH"
    echo "[OK] Inicio automático de PC Control Hub eliminado en macOS."
    exit 0
fi

if [ ! -f "$SERVER_BIN" ]; then
    echo "[ERROR] No se encontró el binario '$SERVER_BIN' en esta carpeta."
    exit 1
fi

# Quitar cuarentena de Gatekeeper y asegurar permisos de ejecución
xattr -cr "$SERVER_DIR" 2>/dev/null || true
chmod +x "$SERVER_BIN"
chmod +x "$SERVER_DIR/scripts/"*.sh 2>/dev/null || true

mkdir -p "$HOME/Library/LaunchAgents"

cat > "$PLIST_PATH" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>Label</key>
    <string>com.pccontrolhub.macserver</string>
    <key>ProgramArguments</key>
    <array>
        <string>$SERVER_BIN</string>
    </array>
    <key>WorkingDirectory</key>
    <string>$SERVER_DIR</string>
    <key>RunAtLoad</key>
    <true/>
    <key>KeepAlive</key>
    <true/>
    <key>StandardOutPath</key>
    <string>$SERVER_DIR/macserver.log</string>
    <key>StandardErrorPath</key>
    <string>$SERVER_DIR/macserver.err.log</string>
</dict>
</plist>
EOF

launchctl unload "$PLIST_PATH" 2>/dev/null || true
launchctl load -w "$PLIST_PATH"

WIFI_IP=$(ipconfig getifaddr en0 2>/dev/null || ipconfig getifaddr en1 2>/dev/null || echo "Revisa Ajustes -> Wi-Fi")

echo "========================================================="
echo " [OK] MacControlServer activo y configurado al inicio"
echo "========================================================="
echo " IP Wi-Fi de tu Mac : $WIFI_IP"
echo " Puerto             : 5050"
echo " Config             : $SERVER_DIR/config.json"
echo " Para desinstalar   : ./install-autostart-mac.sh --uninstall"
echo "========================================================="
