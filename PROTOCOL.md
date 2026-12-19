# PC Control Hub — Contrato Formal de Comunicación (`PROTOCOL.md`)

**Versión del Protocolo:** `2.1.0`  
**Arquitectura:** Cliente-Servidor 100% en Red de Área Local (Wi-Fi / LAN, cero nube)  
**Cliente:** Android Nativo (Samsung Galaxy S25+ / S21, Android 11+ / API 30+)  
**Servidor:** Windows 10 Pro (.NET 8, DXGI + H.264 GPU + WASAPI + Webcam/Mic) y macOS (.NET 8, CoreGraphics + CoreAudio)

---

## 1. Seguridad, Transporte TLS, Emparejamiento QR y Aprobación de Dispositivos

### 1.1 Transporte Cifrado (HTTPS / WSS) con Certificate Fingerprint Pinning
- El servidor escucha en `0.0.0.0:<port>` (puerto por defecto: `5050`, configurable en `config.json`).
- **TLS habilitado por defecto (`useTls: true`):**
  - Al primer arranque, el servidor genera automáticamente un certificado X.509 autofirmado persistente (`server-cert.pfx`, ECDSA P-256, validez de 10 años, ignorado por Git) y calcula su huella digital **SHA-256** (`certFingerprint`, formato hexadecimal `AA:BB:CC:...` o continuo sin separadores).
  - Endpoints REST: `https://<IP_SERVIDOR>:<PUERTO>/api/*` (o `http://` si `useTls: false`).
  - WebSocket de control: `wss://<IP_SERVIDOR>:<PUERTO>/ws`
  - WebSocket de video en vivo (PC -> Celular): `wss://<IP_SERVIDOR>:<PUERTO>/ws/screen`
  - WebSocket de audio del PC en vivo (PC -> Celular): `wss://<IP_SERVIDOR>:<PUERTO>/ws/audio`
  - WebSocket de cámara del celular (Celular -> PC): `wss://<IP_SERVIDOR>:<PUERTO>/ws/camera`
  - WebSocket de micrófono del celular (Celular -> PC): `wss://<IP_SERVIDOR>:<PUERTO>/ws/mic`
- **Verificación en Android (Pinning):** El cliente Android construye un `X509TrustManager` dedicado que valida criptográficamente que el `SHA-256` del certificado presentado por el servidor coincida exactamente con el `certFingerprint` fijado durante el escaneo del código QR (o mediante *Trust-On-First-Use* al aprobar el emparejamiento).

### 1.2 Generación Aleatoria de Secretos y Dispositivos Confiables
- El servidor **no utiliza tokens estáticos públicos**. Genera automáticamente un secreto maestro criptográfico aleatorio de 256 bits almacenado localmente en `server_secret.json` (excluido de Git) y emite tokens individuales por dispositivo aprobado en `trusted_devices.json` (excluido de Git).
- **Autenticación Bearer:** Todas las rutas bajo `/api/*` (excepto `/api/pair/request`) y todos los WebSockets (`/ws`, `/ws/screen`, `/ws/audio`) requieren:
  ```http
  Authorization: Bearer <DEVICE_OR_MASTER_TOKEN>
  ```
  *(Con fallback opcional `?token=<TOKEN>` únicamente durante el handshake de WebSockets).*
- Tráfico sin token válido recibe inmediatamente **`401 Unauthorized`**:
  ```json
  {
    "error": "UNAUTHORIZED",
    "message": "Invalid or missing bearer token."
  }
  ```

### 1.3 Formato del Código QR de Emparejamiento
El servidor muestra un código QR (en la ventana de bandeja del sistema en Windows y en la Terminal en macOS) que codifica el siguiente objeto JSON compacto:
```json
{
  "v": 2,
  "name": "DESKTOP-DM0PJKR",
  "ips": ["192.168.1.46"],
  "port": 5050,
  "tls": true,
  "fp": "9F86D081884C7D659A2FEAA0C55AD015A3BF4F1B2B0B822CD15D6C15B0F00A08",
  "code": "k8P2mX9vQ4nR7wL1"
}
```

### 1.4 Handshake de Emparejamiento y Aprobación en PC (`POST /api/pair/request`)
Endpoint público utilizado por la app Android inmediatamente después de escanear el código QR (o al solicitar vinculación de un celular nuevo):
- **Solicitud (`POST /api/pair/request`):**
  ```json
  {
    "deviceId": "8f14e45f-ceea-467a-a124-99b23c10e8a1",
    "deviceName": "Samsung Galaxy S25+",
    "pairCode": "k8P2mX9vQ4nR7wL1"
  }
  ```
- **Flujo de seguridad en el Servidor:**
  1. Verifica que `pairCode` coincida con el código de emparejamiento activo del servidor.
  2. Si `deviceId` no figura aún en `trusted_devices.json`, el servidor muestra un diálogo nativo en primer plano en la PC/Mac:
     > *"¿Permitir que 'Samsung Galaxy S25+' controle este equipo?"* **[Permitir]** / **[Bloquear]**
  3. Si el usuario aprueba en la PC, el servidor genera un `authToken` único de 256 bits para ese dispositivo, lo persiste en `trusted_devices.json` y responde `200 OK`:
     ```json
     {
       "approved": true,
       "hostname": "DESKTOP-DM0PJKR",
       "authToken": "dG9rZW5fY3JpcHRvZ3JhZmljb191bmljb18yNTZiaXRz...",
       "certFingerprint": "9F86D081884C7D659A2FEAA0C55AD015A3BF4F1B2B0B822CD15D6C15B0F00A08",
       "message": "Dispositivo vinculado correctamente."
     }
     ```
  4. Si el usuario rechaza o el código es inválido, responde `403 Forbidden`:
     ```json
     {
       "approved": false,
       "hostname": "DESKTOP-DM0PJKR",
       "authToken": "",
       "certFingerprint": "",
       "message": "Solicitud de vinculación rechazada en el equipo."
     }
     ```

---

## 2. Protocolo WebSocket de Control (`/ws`)

Todas las tramas en `/ws` son mensajes JSON UTF-8 (`WebSocketMessageType.Text`) con campo discriminador `"type"`.  
Al conectarse, el servidor envía el estado inicial `volume_state` y `clipboard_update`.

### 2.1 Mensajes Cliente -> Servidor (`/ws`)

1. **`mouse_move`**: `{ "type": "mouse_move", "dx": 14.5, "dy": -6.25 }`
2. **`mouse_click`**: `{ "type": "mouse_click", "button": "left"|"right"|"middle", "action": "click"|"down"|"up" }`
3. **`mouse_scroll`**: `{ "type": "mouse_scroll", "dx": 0, "dy": 120 }`
4. **`key_text`**: `{ "type": "key_text", "text": "Texto Unicode directo" }`
5. **`key_combo`**: `{ "type": "key_combo", "keys": ["CTRL", "SHIFT", "ESC"] }`
   - Teclas soportadas:
     - Modificadores: `CTRL`, `LCTRL`, `RCTRL`, `ALT`, `LALT`, `RALT`, `SHIFT`, `LSHIFT`, `RSHIFT`, `WIN`, `LWIN`, `RWIN`, `CMD`
     - Función: `F1`–`F12`
     - Control/Edición: `ESC`, `TAB`, `CAPSLOCK`, `ENTER`, `SPACE`, `BACKSPACE`, `INSERT`, `DELETE`, `PRTSC`
     - Navegación: `UP`, `DOWN`, `LEFT`, `RIGHT`, `HOME`, `END`, `PGUP`, `PGDN`
     - Símbolos / OEM: `GRAVE`, `MINUS`, `EQUALS`, `LBRACKET`, `RBRACKET`, `BACKSLASH`, `SEMICOLON`, `QUOTE`, `COMMA`, `PERIOD`, `SLASH`
     - Alfanuméricas: `A`–`Z`, `0`–`9`
6. **`key_event`** *(Nuevo — Teclado PC Completo y teclas mantenidas)*:
   Permite presionar, mantener o soltar cualquier tecla individual del teclado completo.
   ```json
   {
     "type": "key_event",
     "key": "LSHIFT",
     "action": "down"
   }
   ```
   - `action`: `"down"` | `"up"` | `"press"`
7. **`media_control`**: `{ "type": "media_control", "action": "play_pause"|"next"|"prev"|"mute" }`
8. **`volume_set`**: `{ "type": "volume_set", "level": 75 }`
9. **`power_action`**: `{ "type": "power_action", "action": "lock"|"sleep"|"restart"|"shutdown" }`
10. **`clipboard_set`** / **`clipboard_get`**: `{ "type": "clipboard_set", "text": "..." }` / `{ "type": "clipboard_get" }`
11. **`touch_tap`**, **`touch_down`**, **`touch_move`**, **`touch_up`**, **`touch_scroll`**: Navegación táctil absoluta multimonitor (`x`, `y` en `0.0..1.0`, `monitorIndex`).

### 2.2 Mensajes Servidor -> Cliente (`/ws`)
1. **`telemetry`**: `{ "type": "telemetry", "cpuPercent": 14.8, "ramUsedGb": 9.42, "ramTotalGb": 15.89, "ramPercent": 59.3, "netDownKbps": 512.4, "netUpKbps": 46.1 }`
2. **`volume_state`**: `{ "type": "volume_state", "level": 75, "isMuted": false }`
3. **`clipboard_update`**: `{ "type": "clipboard_update", "text": "..." }`
4. **`error`**: `{ "type": "error", "code": "INVALID_PAYLOAD", "message": "..." }`

---

## 3. Protocolo WebSocket Binario de Pantalla en Vivo (`/ws/screen`)

```text
wss://<IP_SERVIDOR>:<PUERTO>/ws/screen?codec=h264&monitor=0&fps=60&bitrateKbps=6000&quality=62&maxWidth=1920
```
- Trama inicial JSON (`Text`): `{ "type": "stream_init", "codec": "h264", "width": 1920, "height": 1200, "fps": 60, "encoder": "Hardware H.264 (DXGI GPU)" }`.
- Tramas `Binary`: Unidades H.264 Annex-B de baja latencia (0 B-frames) o imágenes JPEG completas.
- Solicitud de keyframe Cliente -> Servidor (`Text`): `{"type": "request_idr"}`.
- **0% CPU/GPU en reposo:** Solo captura mientras existe un cliente activo en `/ws/screen`.

---

## 4. Protocolo WebSocket Binario de Audio del PC en Vivo (`/ws/audio`)

Transmite la salida de audio maestro del PC (`WASAPI LoopbackCapture` en Windows) hacia el celular con latencia ultrabaja.
```text
wss://<IP_SERVIDOR>:<PUERTO>/ws/audio
```
1. **Mensaje inicial de formato (`WebSocketMessageType.Text`):**
   ```json
   {
     "type": "audio_init",
     "sampleRate": 48000,
     "channels": 2,
     "bitsPerSample": 16,
     "encoding": "pcm_s16le",
     "supported": true,
     "message": "WASAPI Loopback activo"
   }
   ```
   *(Si el sistema operativo no dispone de captura loopback activa, envía `"supported": false` con un `message` descriptivo y cierra limpiamente).*
2. **Tramas de audio Servidor -> Cliente (`WebSocketMessageType.Binary`):**
   - Bloques PCM estéreo de 16 bits Little-Endian (`pcm_s16le`) de ~20 ms enviados con descarte de *backpressure* si la red se congestiona para evitar acumulación de retraso.
3. **0% CPU en reposo:** `WasapiLoopbackCapture` se inicia únicamente al conectarse un cliente a `/ws/audio` y se libera inmediatamente al desconectarse.

---

## 5. Protocolo WebSocket de Cámara y Micrófono del Celular (`Celular -> PC`)

### 5.1 Cámara del Celular (`/ws/camera`)
Permite utilizar la cámara trasera o frontal del teléfono como cámara en vivo de la PC Windows.
```text
wss://<IP_SERVIDOR>:<PUERTO>/ws/camera
```
1. **Mensaje inicial Cliente -> Servidor (`Text` JSON):**
   ```json
   {
     "type": "camera_init",
     "width": 1280,
     "height": 720,
     "fps": 30,
     "facing": "back"
   }
   ```
2. **Tramas de video Cliente -> Servidor (`Binary`):** Cada mensaje binario contiene un fotograma JPEG completo capturado desde CameraX.
3. **Salida en Windows:**
   - Ventana nativa de monitor de cámara en vivo (con espejo horizontal y captura de foto).
   - Flujo local MJPEG en `http://127.0.0.1:<PUERTO+1>/camera.mjpg` (estrictamente en loopback local para OBS Studio / VLC / navegador).

### 5.2 Micrófono del Celular (`/ws/mic`)
Envía el micrófono del teléfono con cancelación de eco y supresión de ruido hacia Windows.
```text
wss://<IP_SERVIDOR>:<PUERTO>/ws/mic
```
1. **Mensaje inicial Cliente -> Servidor (`Text` JSON):**
   ```json
   {
     "type": "mic_init",
     "sampleRate": 48000,
     "channels": 1,
     "bitsPerSample": 16,
     "encoding": "pcm_s16le"
   }
   ```
2. **Tramas de audio Cliente -> Servidor (`Binary`):** Bloques PCM 16-bit Little-Endian de ~20 ms.
3. **Enrutamiento en Windows:** Si existe un cable de audio virtual (`CABLE Input` / `VB-Audio Virtual Cable` / `VoiceMeeter`), el servidor lo selecciona automáticamente para que el micrófono del celular aparezca como micrófono real del sistema en Zoom, Meet, Discord y Teams; también permite elegir cualquier salida y activar/desactivar el monitor local.

---

## 6. Especificación de Endpoints HTTP REST (`/api/*`)

Excepto `POST /api/pair/request`, todos requieren `Authorization: Bearer <TOKEN>`.

### 5.1 Emparejamiento, Salud y Acciones Rápidas (Widget / Quick Settings)
- **`POST /api/pair/request`** *(Público, protegido por `pairCode` + aprobación humana en PC)* -> Vincula un nuevo dispositivo y devuelve su token dedicado y huella TLS.
- **`GET /api/health`** -> `{ "status": "ok", "hostname": "WIN10-PC", "version": "2.0.0", "uptimeSeconds": 1842 }`
- **`POST /api/quick-action`** *(Para Widget de Inicio y Quick Settings Tiles de Android)*:
  - Body: `{ "action": "lock" | "mute" | "play_pause" | "next" | "prev" | "vol_up" | "vol_down" }`
  - Respuesta `200 OK`: `{ "success": true, "action": "mute", "volumeLevel": 65, "isMuted": true }`

### 5.2 Compartir Enlaces, Portapapeles y Subida de Archivos
- **`POST /api/open-url`** *(Abrir enlaces compartidos desde Chrome/YouTube/Apps en el navegador del PC)*:
  - Body: `{ "url": "https://..." }` (valida estrictamente esquemas `http://` o `https://`).
  - Respuesta `200 OK`: `{ "success": true, "message": "Enlace abierto en el PC." }`
- **`GET /api/clipboard`** -> `{ "text": "..." }`
- **`POST /api/clipboard`** -> Body `{ "text": "..." }` -> `{ "success": true, "text": "..." }`
- **`POST /api/files/upload`** -> `multipart/form-data` (campo `file`) en streaming hacia `Downloads/PCControlHub`.

### 5.3 Catálogo de Aplicaciones Instaladas (`/api/apps`)
- **`GET /api/apps?refresh=false`** -> `[ { "id": "...", "name": "...", "category": "...", "hasIcon": true } ]`
- **`GET /api/apps/{id}/icon`** -> `image/png` (`64x64`).
- **`POST /api/apps/launch`** -> Body `{ "appId": "..." }` -> `{ "success": true, "message": "..." }`

### 5.4 Monitores y Explorador de Archivos del PC
- **`GET /api/monitors`** -> Lista de pantallas conectadas.
- **`GET /api/files/roots`** -> Carpetas rápidas del usuario y unidades de disco.
- **`GET /api/files/list?path=<urlEncoded>`** -> Contenido del directorio.
- **`GET /api/files/download?path=<urlEncoded>`** -> Descarga en streaming con soporte `Range`.
