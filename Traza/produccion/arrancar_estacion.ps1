# Arranca la Estación de calibración (puerto 5081) en una ventana propia, con sus datos de siempre.
# La usa la tarea programada «TRAZA · Estación 5081» al iniciar sesión (ver instalar_arranque.ps1); también sirve a mano.
# Si la Estación ya está corriendo (puerto 5081 ocupado) no hace nada: nunca interrumpe una prueba.
# Uso:  powershell -ExecutionPolicy Bypass -File Traza\produccion\arrancar_estacion.ps1 [-Datos <carpeta>]
param([string]$Datos = 'C:\Users\asossa\Documents\Proyectos\GestorCT\Estacion\datos')
$ErrorActionPreference = 'Stop'
if (Get-NetTCPConnection -State Listen -LocalPort 5081 -ErrorAction SilentlyContinue) {
    Write-Host 'La Estación ya está corriendo en el puerto 5081: no se hace nada.'
    exit
}
$host.UI.RawUI.WindowTitle = 'Estacion 5081 (TRAZA) - no cerrar durante una prueba'
$env:Pozo__Datos = $Datos
& (Join-Path $PSScriptRoot '..\..\GestorCT\Estacion\iniciar.ps1')
