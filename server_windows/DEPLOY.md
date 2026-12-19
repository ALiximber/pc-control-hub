# Guía de Despliegue — PC Control Hub (Windows 10 Pro + Samsung Galaxy S21)

Esta guía describe los pasos exactos para desplegar el servidor autónomo en **Windows 10 Pro** y la aplicación nativa en tu **Samsung Galaxy S21** dentro de la misma red local Wi-Fi / LAN.

---

## 1. Preparar Red Privada y Firewall en Windows 10 Pro

1. Verifica que tu conexión Wi-Fi o Ethernet en Windows 10 esté marcada como **Red privada**:
   - Ve a **Configuración → Red e Internet → Estado → Propiedades** y selecciona **Privado** en *Perfil de red*.
2. (Opcional) Edita `server_windows/config.json` para personalizar `port` (por defecto `5050`), `authToken` o `uploadDirectory`.
3. Abre **Windows PowerShell como Administrador** y ejecuta el script de firewall:
   ```powershell
   cd "C:\Users\Aliximber\Desktop\PERSONALES\windows controler\server_windows"
   powershell -ExecutionPolicy Bypass -File .\setup-firewall.ps1
   ```
   Esto habilita únicamente tráfico entrante TCP en el puerto configurado (`5050`) bajo el perfil **Private** (bloqueando redes públicas).

---

## 2. Publicar y Ejecutar el Servidor Windows (`.exe` Único Autónomo)

1. En una terminal PowerShell normal (requiere .NET 8 SDK para compilar, pero el `.exe` resultante **no** requiere .NET instalado):
   ```powershell
   cd "C:\Users\Aliximber\Desktop\PERSONALES\windows controler\server_windows"
   powershell -ExecutionPolicy Bypass -File .\publish-server.ps1
   ```
2. Se generará la carpeta `server_windows\publish\` con:
   - `PcControlServer.exe` (ejecutable autónomo sin ventana de consola)
   - `config.json`
   - `macros.json`
   - `scripts\test-macro.ps1`
3. Haz doble clic en **`PcControlServer.exe`**:
   - Aparecerá el ícono circular cian de **PC Control Hub** en la bandeja del sistema (junto al reloj de Windows).
   - Haz **clic derecho** en el ícono de bandeja y marca **"Iniciar automáticamente con Windows"** para registrarlo en `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`.
   - Haz clic en **"Ver IP local y Token"** para visualizar la dirección IPv4 LAN de tu PC (ej. `192.168.1.50`), el puerto (`5050`) y el token secreto.

---

## 3. Compilar e Instalar la App en el Samsung Galaxy S21

### Opción A — Desde Android Studio
1. Abre **Android Studio** y selecciona **Open** sobre la carpeta:
   `windows controler/app_android`
2. En tu **Samsung Galaxy S21**:
   - Activa **Opciones de desarrollador → Depuración por USB** (o *Depuración inalámbrica*).
   - Conéctalo al PC y acepta la huella RSA.
3. Selecciona tu dispositivo `SM-G991...` (Galaxy S21) en la barra superior y pulsa **Run ('app')** (`Shift + F10`).

### Opción B — Desde línea de comandos (APK Debug)
```powershell
cd "C:\Users\Aliximber\Desktop\PERSONALES\windows controler\app_android"
.\gradlew.bat assembleDebug
```
El APK quedará listo para instalar en:
`app_android\app\build\outputs\apk\debug\app-debug.apk`
Si el Galaxy S21 está conectado por ADB:
```powershell
.\gradlew.bat installDebug
```

---

## 4. Emparejar y Verificar la Conexión LAN

1. Asegúrate de que el **Galaxy S21** esté conectado a la misma red Wi-Fi / LAN que el PC (sin aislamiento de clientes/guest Wi-Fi).
2. Abre **PC Control Hub** en el Galaxy S21 y ve a la pestaña **Monitor** (abajo a la derecha).
3. Introduce los datos mostrados en *"Ver IP local y Token"* del servidor Windows:
   - **IP del Servidor:** ej. `192.168.1.50`
   - **Puerto:** `5050`
   - **Token:** `pccontrol-s21-secret-2026` (o el que hayas definido en `config.json`)
   - **Sensibilidad Trackpad:** `1.8x` (ajustable en cualquier momento)
4. Pulsa **Guardar y Conectar**:
   - El indicador superior pasará a **Conectado** en verde y comenzarás a recibir métricas en vivo de **CPU, RAM y Red** cada segundo.
   - Prueba las pestañas **Control** (trackpad multitáctil y teclado), **Media** (volumen sincronizado y energía), **Macros** (cuadrícula Stream Deck) y **Archivos** (portapapeles bidireccional y envío de archivos con barra de progreso).
