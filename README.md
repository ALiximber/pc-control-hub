# PC Control Hub (Windows 10 + macOS + Android Nativo)

Sistema cliente-servidor 100% en red local (Wi-Fi / LAN, sin nube) para controlar equipos **Windows 10 Pro** y **macOS (Intel & Apple Silicon)** desde un smartphone Android (**Samsung Galaxy S21 / S25+**).

---

## Ejecución Rápida en macOS (iMac / MacBook — sin instalar .NET)

En la **Terminal** de tu Mac pega estos 3 comandos:

```bash
git clone https://github.com/ALiximber/pc-control-hub.git
cd pc-control-hub
bash run-mac.sh
```

`run-mac.sh` detecta automáticamente si tu Mac es **Intel (`x86_64`)** o **Apple Silicon (`arm64`)**, descomprime el binario autónomo desde `releases/` y levanta el servidor mostrando la **IP Local** y el **Token**.

> **Permisos en macOS (primera vez):** Ve a *Ajustes del Sistema → Privacidad y seguridad* y activa **Terminal** en **Accesibilidad** (ratón/teclado) y **Grabación de pantalla** (modo pantalla completa).

---

## Estructura del Proyecto

- `PROTOCOL.md`: Contrato formal HTTP REST + WebSocket (`/ws` y `/ws/screen` H.264 / JPEG).
- `server_windows/`: Servidor nativo Windows 10 (.NET 8, System Tray, Win32 `SendInput`, `NAudio`, captura GPU `DXGI` + `Media Foundation H.264` a 60 FPS).
- `server_macos/`: Servidor nativo macOS (.NET 8, CoreGraphics Quartz, ImageIO JPEG, catálogo `.app`, telemetría Mach).
- `app_android/`: Cliente nativo Android (Kotlin, Jetpack Compose Material 3, decodificador hardware `MediaCodec` H.264 Low-Latency, selector 1-toque entre equipos guardados).
- `releases/`: Paquetes precompilados listos para ejecutar en macOS (`mac_intel_x64.tar.gz` y `mac_apple_silicon_arm64.tar.gz`).
