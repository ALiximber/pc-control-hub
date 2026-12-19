<#
.SYNOPSIS
    Configura la red Wi-Fi como Privada y crea al instante la regla de entrada en el Firewall de Windows 10 Pro para PC Control Hub.
#>
param(
    [int]$Port = 0,
    [switch]$Elevated
)

$ErrorActionPreference = "Stop"

# 1. Verificar permisos de Administrador (y auto-elevar con UAC si hace falta)
$currentIdentity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = New-Object Security.Principal.WindowsPrincipal($currentIdentity)
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Write-Host "Solicitando permisos de Administrador (pulsa 'Si' en la ventana de Windows)..." -ForegroundColor Cyan
    $argList = "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`" -Elevated"
    if ($Port -gt 0) {
        $argList += " -Port $Port"
    }
    Start-Process -FilePath "powershell.exe" -Verb RunAs -ArgumentList $argList -Wait
    exit 0
}

# 2. Resolver puerto desde config.json
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Definition
$configPath = Join-Path $scriptDir "config.json"

if ($Port -le 0) {
    if (Test-Path $configPath) {
        try {
            $cfg = Get-Content $configPath -Raw | ConvertFrom-Json
            if ($cfg.port -gt 0 -and $cfg.port -le 65535) {
                $Port = [int]$cfg.port
            }
        }
        catch {
            $Port = 5050
        }
    }
    if ($Port -le 0) {
        $Port = 5050
    }
}

# 3. Asegurar que las interfaces activas LAN/Wi-Fi estén en perfil Privado
$profiles = Get-NetConnectionProfile -ErrorAction SilentlyContinue
foreach ($netProfile in $profiles) {
    if ($netProfile.NetworkCategory -eq "Public") {
        Write-Host "[INFO] Cambiando red '$($netProfile.Name)' a Privada..." -ForegroundColor Cyan
        Set-NetConnectionProfile -InterfaceIndex $netProfile.InterfaceIndex -NetworkCategory Private -ErrorAction SilentlyContinue
    }
}

# 4. Crear regla instantánea con netsh (restringida a profile=private)
$ruleName = "PC Control Hub (TCP $Port - Red Privada)"
& netsh advfirewall firewall delete rule name="$ruleName" | Out-Null
& netsh advfirewall firewall add rule name="$ruleName" dir=in action=allow protocol=TCP localport=$Port profile=private description="PC Control Hub LAN Inbound" | Out-Null

$ips = (Get-NetIPAddress -AddressFamily IPv4 -ErrorAction SilentlyContinue |
    Where-Object { $_.IPAddress -notlike "127.*" -and $_.IPAddress -notlike "169.254.*" -and $_.InterfaceAlias -notlike "*vEthernet*" }).IPAddress -join ", "

Write-Host ""
Write-Host "=========================================================" -ForegroundColor Green
Write-Host " [OK] FIREWALL ABIERTO EN PUERTO TCP $Port (RED PRIVADA)" -ForegroundColor Green
Write-Host "=========================================================" -ForegroundColor Green
Write-Host " Regla    : $ruleName"
Write-Host " IP actual: $ips"
Write-Host ""

if ($Elevated) {
    Read-Host "Listo. Presiona ENTER para cerrar"
}
