# TRAZA Estación · instala los controladores de los equipos (NECESITA ADMINISTRADOR; lo llama Instalar.cmd con UAC,
# o TI con «Instalar controladores (TI).cmd»). Son los paquetes firmados por cada fabricante, tal como quedaron en la PC
# del laboratorio; se instalan con la herramienta de Windows (pnputil), sin asistentes.
#   - Fluke 753/754: cable USB (Fluke, usbser)
#   - Pozo Fluke 9143: cable USB-serie FTDI US232R (FTDI: bus + puerto)
#   - Impresora de etiquetas Brady M511
# Instalar con los equipos DESCONECTADOS; al conectarlos, Windows los reconoce solo.
param([switch]$Pausa)
$ErrorActionPreference = 'Continue'
$carpeta = Join-Path (Split-Path $PSScriptRoot -Parent) 'controladores'
$esAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $esAdmin) { Write-Host 'Este paso necesita permisos de administrador.' -ForegroundColor Red; exit 5 }

$lista = @(
    @{ Nombre = 'Fluke 754 (cable USB)';        Inf = 'fluke-754\fluke-753_754-usb.inf' }
    @{ Nombre = 'Pozo 9143 (FTDI, bus)';        Inf = 'ftdi-bus\ftdibus.inf' }
    @{ Nombre = 'Pozo 9143 (FTDI, puerto COM)'; Inf = 'ftdi-puerto\ftdiport.inf' }
    @{ Nombre = 'Brady M511';                   Inf = 'brady-m511\BradyM511.INF' }
)
$fallas = 0
foreach ($c in $lista) {
    $inf = Join-Path $carpeta $c.Inf
    Write-Host "Instalando controlador: $($c.Nombre)…"
    $salida = & pnputil.exe /add-driver "$inf" /install 2>&1
    # 0 = instalado; 259 = ya estaba / nada que hacer; 3010 = instalado, pide reiniciar
    if ($LASTEXITCODE -in 0, 259, 3010) { Write-Host "  listo" -ForegroundColor Green }
    else { $fallas++; Write-Host "  NO se pudo (código $LASTEXITCODE)" -ForegroundColor Red; $salida | Select-Object -Last 4 | ForEach-Object { Write-Host "  $_" } }
}
if ($Pausa) { Read-Host "`nPresione Enter para cerrar" | Out-Null }
if ($fallas) { exit 1 } else { exit 0 }
