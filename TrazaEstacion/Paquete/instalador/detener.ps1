# TRAZA Estación · detiene las tres piezas de ESTA instalación (portal, agente del pozo y agente del 754).
# No la use durante una prueba: la prueba en curso se perdería.
param([switch]$SinPreguntar)
$raiz = $PSScriptRoot
$app = (Join-Path $raiz 'app').TrimEnd('\') + '\'
$procs = Get-CimInstance Win32_Process -Filter "Name LIKE 'TrazaEstacion.%'" | Where-Object { $_.ExecutablePath -and $_.ExecutablePath.StartsWith($app, [StringComparison]::OrdinalIgnoreCase) }
if (-not $procs) { Write-Host 'TRAZA Estación no está corriendo.'; exit 0 }
if (-not $SinPreguntar) {
    $r = Read-Host 'Se va a detener TRAZA Estación. Si hay una prueba en curso se pierde. ¿Continuar? (s/n)'
    if ($r -notmatch '^[sS]') { Write-Host 'No se detuvo nada.'; exit 0 }
}
foreach ($p in $procs) { Write-Host "Deteniendo $($p.Name) (PID $($p.ProcessId))"; Stop-Process -Id $p.ProcessId -Force -ErrorAction SilentlyContinue }
Write-Host 'Listo.'
