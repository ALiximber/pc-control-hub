# Guía de Despliegue en macOS — PC Control Hub (`server_macos/`)

Este proyecto es **100% independiente de `server_windows/`** e implementa el mismo contrato formal `PROTOCOL.md` (`v1.1.0`), permitiéndote controlar tanto tu **PC Windows 10** como tu **Mac** desde la **misma app de tu Samsung Galaxy S25+**.

---

## 1. Compilar el Servidor para tu Mac (sin instalar nada extra en la Mac)

Puedes generar el binario autónomo para **Mac con Apple Silicon (M1 / M2 / M3 / M4)** directamente desde tu PC Windows:

```powershell
cd "c:\Users\Aliximber\Desktop\PERSONALES\windows controler\server_macos"
powershell -ExecutionPolicy Bypass -File .\publish-mac-from-windows.ps1 -Runtime osx-arm64
```
*(Si tu Mac tiene procesador Intel, cambia `osx-arm64` por `osx-x64`).*

Esto creará la carpeta `server_macos\publish_osx-arm64\` lista para pasarla completa a tu Mac (por USB, Google Drive, iCloud o servidor local).

---

## 2. Ejecutar y Conceder Permisos en macOS (Primera vez)

1. Copia la carpeta `publish_osx-arm64` en tu Mac (por ejemplo en `~/PCControlHubMac`).
2. Abre **Terminal** en tu Mac y ejecuta:
   ```bash
   cd ~/PCControlHubMac
   xattr -cr .
   chmod +x MacControlServer install-autostart-mac.sh scripts/*.sh
   ./MacControlServer
   ```
3. **Permisos de Privacidad de macOS** (*Ajustes del Sistema → Privacidad y seguridad*):
   - **Accesibilidad:** Activa **Terminal** (o `MacControlServer`) para permitir el control del trackpad, teclado y toques táctiles (`CGEventPost`).
   - **Grabación de pantalla:** Se te pedirá automáticamente la primera vez que abras *Pantalla Completa (Modo Touch en Vivo)* desde tu Galaxy S25+; actívalo para transmitir el escritorio de la Mac.
4. La terminal mostrará la **IP Local de tu Mac** (ej. `192.168.1.55`), el **Puerto** (`5050`) y el **Token** (`pccontrol-s21-secret-2026`).

---

## 3. (Opcional) Activar Inicio Automático en Segundo Plano en macOS

Para que el servidor arranque solo en segundo plano cada vez que inicies sesión en tu Mac (mediante `LaunchAgents`):
```bash
cd ~/PCControlHubMac
./install-autostart-mac.sh
```
*(Para quitarlo del inicio automático en cualquier momento: `./install-autostart-mac.sh --uninstall`).*

---

## 4. Cambiar entre tu Windows y tu Mac en 1 Toque desde el Galaxy S25+

1. Abre **PC Control Hub** en tu Galaxy S25+ y entra en la pestaña **Monitor**.
2. En la sección **"Mis Equipos Guardados"**:
   - Guarda tu configuración actual con el nombre **`PC Windows`** (`192.168.1.46`).
   - Escribe la IP de tu Mac, ponle el nombre **`Mi Mac`** y pulsa **Guardar Equipo y Conectar**.
3. A partir de ese momento verás ambos botones arriba (`PC Windows` | `Mi Mac`) para alternar entre ambos sistemas con un solo toque.
