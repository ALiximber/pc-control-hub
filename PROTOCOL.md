# PC Control Hub — Contrato Formal de Comunicación (`PROTOCOL.md`)

**Versión del Protocolo:** `1.2.0`  
**Arquitectura:** Cliente-Servidor en Red de Área Local (Wi-Fi / LAN, sin intermediarios en la nube)  
**Cliente:** Android Nativo (Samsung Galaxy S21 / S25+, Android 11+ / API 30+)  
**Servidor:** Windows 10 Pro (.NET 8, DXGI + H.264 / GDI) y macOS (.NET 8, CoreGraphics + ImageIO)

---

## 1. Transporte, Red y Autenticación

### 1.1 Dirección y Puertos
- El servidor escucha en `http://0.0.0.0:<port>` (puerto por defecto: `5050`, configurable en `config.json`).
- Tráfico en red privada LAN (`http://` para REST y `ws://` para WebSockets).
- Endpoint base REST: `http://<IP_SERVIDOR>:<PUERTO>/api`
- Endpoint WebSocket de control/telemetría: `ws://<IP_SERVIDOR>:<PUERTO>/ws`
- Endpoint WebSocket binario de pantalla en vivo: `ws://<IP_SERVIDOR>:<PUERTO>/ws/screen`

### 1.2 Autenticación por Token Secreto (`Bearer`)
- El servidor almacena un token secreto precompartido (`authToken`) en `config.json`.
- **Peticiones HTTP REST (`/api/*`):** Deben incluir obligatoriamente el encabezado:
  ```http
  Authorization: Bearer <TOKEN>
  ```
- **Conexiones WebSocket (`/ws` y `/ws/screen`):** Deben autenticarse durante el handshake HTTP inicial mediante:
  1. Encabezado estándar (método principal):
     ```http
     Authorization: Bearer <TOKEN>
     ```
  2. Query parameter (fallback opcional):
     ```text
     ws://<IP_SERVIDOR>:<PUERTO>/ws?token=<TOKEN>
     ws://<IP_SERVIDOR>:<PUERTO>/ws/screen?token=<TOKEN>&monitor=0&fps=20&quality=60&maxWidth=1280
     ```
- **Rechazo de tráfico no autorizado:** Si el token falta, está vacío o no coincide exactamente (comparación en tiempo constante) con el configurado en `config.json`, el servidor rechaza inmediatamente la solicitud HTTP o el handshake WebSocket con estado **`401 Unauthorized`** y cuerpo JSON:
  ```json
  {
    "error": "UNAUTHORIZED",
    "message": "Invalid or missing bearer token."
  }
  ```

---

## 2. Protocolo WebSocket de Control (`/ws`)

- Todos los mensajes en `/ws` son tramas de texto (`WebSocketMessageType.Text`) codificadas en **UTF-8** con formato **JSON**.
- Cada mensaje contiene obligatoriamente la propiedad discriminadora `"type"` (`string`, `snake_case`).
- Al establecerse una conexión WebSocket autenticada en `/ws`, el servidor envía inmediatamente al cliente:
  1. El estado actual de audio (`volume_state`).
  2. El contenido de texto actual del portapapeles (`clipboard_update`).

---

### 2.1 Mensajes Cliente -> Servidor (`/ws`)

#### 1. `mouse_move` — Movimiento relativo del cursor (Modo Trackpad)
```json
{
  "type": "mouse_move",
  "dx": 14.5,
  "dy": -6.25
}
```

#### 2. `mouse_click` — Clic y pulsación de botones del ratón
```json
{
  "type": "mouse_click",
  "button": "left",
  "action": "click"
}
```
- `button`: `"left"` | `"right"` | `"middle"`
- `action`: `"click"` | `"down"` | `"up"`

#### 3. `mouse_scroll` — Desplazamiento vertical y horizontal relativo
```json
{
  "type": "mouse_scroll",
  "dx": 0,
  "dy": 120
}
```

#### 4. `key_text` — Escritura directa de texto Unicode
```json
{
  "type": "key_text",
  "text": "Hola Windows 10 Pro!"
}
```

#### 5. `key_combo` — Teclas especiales y combinaciones de atajos
```json
{
  "type": "key_combo",
  "keys": ["ALT", "TAB"]
}
```
- **Modificadores:** `CTRL`, `LCTRL`, `RCTRL`, `ALT`, `LALT`, `RALT`, `SHIFT`, `LSHIFT`, `RSHIFT`, `WIN`, `LWIN`, `RWIN`
- **Control y edición:** `ESC`, `TAB`, `ENTER`, `SPACE`, `BACKSPACE`, `DELETE`, `INSERT`, `CAPSLOCK`, `PRTSC`
- **Navegación:** `UP`, `DOWN`, `LEFT`, `RIGHT`, `HOME`, `END`, `PGUP`, `PGDN`
- **Función:** `F1` a `F12`
- **Alfanuméricas:** `A`–`Z`, `0`–`9`

#### 6. `media_control` — Controles multimedia y silencio
```json
{
  "type": "media_control",
  "action": "play_pause"
}
```
- `action`: `"play_pause"` | `"next"` | `"prev"` | `"mute"`

#### 7. `volume_set` — Ajuste de volumen maestro
```json
{
  "type": "volume_set",
  "level": 75
}
```

#### 8. `power_action` — Gestión de sesión y energía
```json
{
  "type": "power_action",
  "action": "lock"
}
```
- `action`: `"lock"` | `"sleep"` | `"restart"` | `"shutdown"`

#### 9. `macro_run` — Ejecución segura de macro preconfigurada
```json
{
  "type": "macro_run",
  "macroId": "calc"
}
```

#### 10. `clipboard_set` y `clipboard_get` — Portapapeles en tiempo real
```json
{ "type": "clipboard_set", "text": "Texto enviado desde Galaxy" }
```
```json
{ "type": "clipboard_get" }
```

#### 11. `touch_tap` — Toque directo absoluto sobre monitor (Modo Pantalla Completa)
Posiciona instantáneamente el cursor en las coordenadas normalizadas `(x, y)` del monitor indicado (`MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK`) y ejecuta clic simple o doble clic.
```json
{
  "type": "touch_tap",
  "x": 0.425,
  "y": 0.618,
  "monitorIndex": 0,
  "button": "left",
  "doubleTap": false
}
```
| Campo | Tipo | Requerido | Descripción |
| :--- | :--- | :---: | :--- |
| `type` | `string` | Sí | `"touch_tap"` |
| `x` | `number` | Sí | Coordenada horizontal normalizada en el monitor (`0.0` a `1.0`). |
| `y` | `number` | Sí | Coordenada vertical normalizada en el monitor (`0.0` a `1.0`). |
| `monitorIndex` | `integer` | No | Índice del monitor (`0` por defecto). |
| `button` | `string` | No | `"left"` (default) o `"right"`. |
| `doubleTap` | `boolean` | No | `true` para ejecutar doble clic en `(x, y)`. |

#### 12. `touch_down`, `touch_move`, `touch_up` — Arrastre táctil absoluto continuo
Permite arrastrar ventanas, seleccionar texto y mover barras de desplazamiento como una pantalla táctil directa.
```json
{
  "type": "touch_down",
  "x": 0.25,
  "y": 0.15,
  "monitorIndex": 0,
  "button": "left"
}
```
```json
{
  "type": "touch_move",
  "x": 0.48,
  "y": 0.30,
  "monitorIndex": 0,
  "button": "left"
}
```
```json
{
  "type": "touch_up",
  "x": 0.50,
  "y": 0.31,
  "monitorIndex": 0,
  "button": "left"
}
```

#### 13. `touch_scroll` — Scroll posicionado en coordenadas absolutas
Posiciona el cursor en `(x, y)` del monitor seleccionado e inyecta desplazamiento vertical/horizontal.
```json
{
  "type": "touch_scroll",
  "x": 0.5,
  "y": 0.5,
  "monitorIndex": 0,
  "dx": 0,
  "dy": -120
}
```

---

### 2.2 Mensajes Servidor -> Cliente (`/ws`)

1. `telemetry`: `{ "type": "telemetry", "cpuPercent": 14.8, "ramUsedGb": 9.42, "ramTotalGb": 15.89, "ramPercent": 59.3, "netDownKbps": 512.4, "netUpKbps": 46.1 }`
2. `volume_state`: `{ "type": "volume_state", "level": 75, "isMuted": false }`
3. `clipboard_update`: `{ "type": "clipboard_update", "text": "Texto copiado en Windows 10" }`
4. `macro_result`: `{ "type": "macro_result", "macroId": "calc", "success": true, "message": "Macro 'Calculadora' ejecutada correctamente." }`
5. `error`: `{ "type": "error", "code": "INVALID_PAYLOAD", "message": "Detalle legible del error." }`

---

## 3. Protocolo WebSocket Binario de Pantalla en Vivo (`/ws/screen`)

### 3.1 Conexión y Parámetros de Query
```text
ws://<IP_SERVIDOR>:<PUERTO>/ws/screen?codec=h264&monitor=0&fps=60&bitrateKbps=6000&quality=62&maxWidth=1920
```
- **Autenticación:** Header `Authorization: Bearer <TOKEN>` (o fallback `?token=<TOKEN>`).
- **Parámetros opcionales:**
  - `codec` (`string`, default `"h264"` en Windows, `"jpeg"` fallback): `"h264"` selecciona captura **DXGI Desktop Duplication + H.264 Low-Latency** acelerado por GPU; `"jpeg"` fuerza fotogramas MJPEG individuales.
  - `monitor` (`int`, default `0`): Índice del monitor retornado por `GET /api/monitors`.
  - `fps` (`int`, rango `1..60`, default `60` en H.264 / `20` en JPEG): Tasa objetivo de fotogramas por segundo.
  - `bitrateKbps` (`int`, rango `800..20000`, default `6000`): Bitrate objetivo de video H.264 en kbps.
  - `quality` (`int`, rango `20..90`, default `60`): Calidad de compresión cuando se usa `codec=jpeg`.
  - `maxWidth` (`int`, rango `480..2560`, default `1920`): Ancho máximo en píxeles (redondeado a múltiplo par para YUV 4:2:0 en H.264).

### 3.2 Negociación, Formato de Tramas y Solicitud de Keyframe
1. **Mensaje inicial de sesión (`WebSocketMessageType.Text`, enviado por servidores v1.2+):**
   ```json
   {
     "type": "stream_init",
     "codec": "h264",
     "width": 1920,
     "height": 1200,
     "fps": 60,
     "encoder": "Hardware H.264 (DXGI)"
   }
   ```
   *(Retrocompatibilidad con `server_macos`: si el servidor omite `stream_init` y envía tramas binarias con cabecera JPEG `0xFF 0xD8`, el cliente Android conmuta automáticamente al decodificador JPEG).*
2. **Tramas de video Servidor -> Cliente (`WebSocketMessageType.Binary`, `endOfMessage: true`):**
   - En modo **`h264`**: Cada mensaje binario contiene un *Access Unit* H.264 en formato **Annex-B** (`0x00 0x00 0x00 0x01 ...`, perfil Baseline/Main sin B-frames para decodificación inmediata con `MediaCodec` `KEY_LOW_LATENCY`). El primer paquete tras `stream_init` incluye siempre `SPS + PPS + IDR`.
   - En modo **`jpeg`**: Cada mensaje binario contiene una imagen JPEG completa.
3. **Mensajes de control Cliente -> Servidor sobre `/ws/screen` (`WebSocketMessageType.Text`):**
   - `{"type": "request_idr"}`: Solicita al codificador H.264 del servidor emitir un fotograma clave `SPS + PPS + IDR` inmediato (usado al recrear el `Surface` en Android o tras pérdida de red).
4. **0% CPU/GPU en reposo:** El bucle DXGI y el codificador Media Foundation solo existen durante una sesión activa en `/ws/screen` y liberan todos los recursos COM/VRAM inmediatamente al desconectarse el cliente.

---

## 4. Especificación de Endpoints HTTP REST (`/api/*`)

Todos los endpoints bajo `/api/*` requieren `Authorization: Bearer <TOKEN>`.

### 4.1 Salud, Macros, Portapapeles y Subida de Archivos
- **`GET /api/health`** -> `{ "status": "ok", "hostname": "WIN10-PC", "version": "1.1.0", "uptimeSeconds": 1842 }`
- **`GET /api/macros`** -> `[ { "id": "calc", "label": "Calculadora", "icon": "calculate", "colorHex": "#00E5FF" } ]`
- **`GET /api/clipboard`** -> `{ "text": "..." }`
- **`POST /api/clipboard`** -> Body `{ "text": "..." }` -> `{ "success": true, "text": "..." }`
- **`POST /api/files/upload`** -> `multipart/form-data` (campo `file`) -> `{ "success": true, "fileName": "...", "sizeBytes": 12345, "savedPath": "..." }`

---

### 4.2 Aplicaciones Instaladas en Windows (`/api/apps`)

#### `GET /api/apps?refresh=false`
Enumera aplicaciones Win32 (menú Inicio global y de usuario) y aplicaciones modernas UWP / Microsoft Store (`shell:AppsFolder`), filtrando desinstaladores/documentación y eliminando duplicados.
- **Query opcional:** `refresh=true` fuerza el re-escaneo completo del sistema y actualiza la caché en memoria.
- **Respuesta `200 OK`:**
  ```json
  [
    {
      "id": "a3f9c1048b2d7e11",
      "name": "Google Chrome",
      "category": "Aplicaciones",
      "hasIcon": true
    },
    {
      "id": "7d12e8804f9a33c2",
      "name": "Calculadora",
      "category": "Windows App",
      "hasIcon": true
    }
  ]
  ```

#### `GET /api/apps/{id}/icon`
Devuelve el ícono real extraído de la aplicación en formato PNG (`64x64`, `image/png`) con encabezado `Cache-Control: public, max-age=86400`.
- **Respuestas:**
  - `200 OK` (`Content-Type: image/png`): Bytes PNG del ícono.
  - `404 Not Found`: Si el `id` no existe o la aplicación no posee ícono extraíble.

#### `POST /api/apps/launch`
Inicia de forma segura una aplicación previamente indexada por su `appId` (nunca acepta rutas ni comandos arbitrarios).
- **Cuerpo (`application/json`):**
  ```json
  {
    "appId": "a3f9c1048b2d7e11"
  }
  ```
- **Respuesta `200 OK`:**
  ```json
  {
    "success": true,
    "message": "Aplicación 'Google Chrome' iniciada."
  }
  ```
- **Respuesta `404 Not Found`:** `{ "success": false, "message": "Aplicación no encontrada en el catálogo." }`

---

### 4.3 Monitores Conectados (`/api/monitors`)

#### `GET /api/monitors`
Lista todas las pantallas activas detectadas en Windows 10 Pro.
- **Respuesta `200 OK`:**
  ```json
  [
    {
      "index": 0,
      "name": "Pantalla 1 (Principal)",
      "width": 1920,
      "height": 1080,
      "isPrimary": true
    }
  ]
  ```

---

### 4.4 Explorador y Descarga de Archivos del PC (`/api/files/*`)

Controlado por `allowAllDrives` (default `true`) y `allowedBrowseRoots` (`string[]`) en `config.json`.

#### `GET /api/files/roots`
Devuelve las carpetas rápidas del perfil de usuario (`Escritorio`, `Descargas`, `Documentos`, `Imágenes`, `Videos`) y las unidades de disco listas (`C:\`, `D:\`, etc.).
- **Respuesta `200 OK`:**
  ```json
  [
    {
      "name": "Escritorio",
      "fullPath": "C:\\Users\\Usuario\\Desktop",
      "kind": "folder",
      "freeBytes": 0,
      "totalBytes": 0
    },
    {
      "name": "Disco local (C:)",
      "fullPath": "C:\\",
      "kind": "drive",
      "freeBytes": 128450129920,
      "totalBytes": 511302856704
    }
  ]
  ```

#### `GET /api/files/list?path=<rutaUrlEncoded>`
Lista subcarpetas primero y archivos después, ordenados alfabéticamente.
- **Respuesta `200 OK`:**
  ```json
  {
    "currentPath": "C:\\Users\\Usuario\\Downloads",
    "parentPath": "C:\\Users\\Usuario",
    "entries": [
      {
        "name": "PCControlHub",
        "fullPath": "C:\\Users\\Usuario\\Downloads\\PCControlHub",
        "isDirectory": true,
        "sizeBytes": 0,
        "lastModifiedUtc": "2026-12-19T05:19:00Z",
        "extension": ""
      },
      {
        "name": "reporte.pdf",
        "fullPath": "C:\\Users\\Usuario\\Downloads\\reporte.pdf",
        "isDirectory": false,
        "sizeBytes": 2458120,
        "lastModifiedUtc": "2026-12-18T19:40:12Z",
        "extension": ".pdf"
      }
    ]
  }
  ```
- **Errores controlados:** `400 Bad Request` (ruta inválida), `403 Forbidden` (`ACCESS_DENIED` por permisos de Windows o fuera de `allowedBrowseRoots`), `404 Not Found` (directorio inexistente).

#### `GET /api/files/download?path=<rutaUrlEncoded>`
Transmite el archivo solicitado desde Windows hacia Android en **streaming directo** (`enableRangeProcessing: true`, `Content-Length`, `Content-Disposition: attachment`) sin cargarlo completo en RAM.
- **Respuestas:** `200 OK` / `206 Partial Content` (stream binario), `403 Forbidden`, `404 Not Found`.
