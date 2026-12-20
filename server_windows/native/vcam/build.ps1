<#
.SYNOPSIS
    Compila el filtro DirectShow "PC Control Hub Camera" (camara virtual, 64 bits) con MinGW-w64 (MSYS2 UCRT64).
    El resultado se copia a ..\PcControlHubCam64.dll, que el servidor incrusta como recurso.
#>
$ErrorActionPreference = "Stop"
$here = Split-Path -Parent $MyInvocation.MyCommand.Definition
$gpp = "C:\msys64\ucrt64\bin\g++.exe"
if (-not (Test-Path $gpp)) {
    Write-Host "[ERROR] No se encontro g++ en C:\msys64\ucrt64\bin (instala MSYS2 + mingw-w64-ucrt-x86_64-gcc)." -ForegroundColor Red
    exit 1
}
$env:PATH = "C:\msys64\ucrt64\bin;$env:PATH"

$out = Join-Path $here "PcControlHubCam64.dll"
& $gpp -std=c++17 -O2 -s -shared -static -static-libgcc -static-libstdc++ `
    -fno-exceptions -fno-rtti -Wall -Wno-unused-function `
    -o $out (Join-Path $here "pchubcam.cpp") `
    -lstrmiids -luuid -lole32 -loleaut32 -lgdi32 -luser32 -ladvapi32 -lwinmm
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Copy-Item $out (Join-Path $here "..\PcControlHubCam64.dll") -Force
Write-Host ("[OK] DLL generada: " + [Math]::Round((Get-Item $out).Length / 1KB, 1) + " KB") -ForegroundColor Green
