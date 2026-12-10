# Detiene los servidores del paso a producción, identificándolos por su ejecutable o su puerto (nunca por nombre solo).
# Uso:
#   powershell -File detener.ps1 -Que anteriores   -> el Gestor de Tags (5080) y el servidor del Gestor CT (5082) de antes
#   powershell -File detener.ps1 -Que traza        -> TRAZA en producción (puerto 5080)
#   powershell -File detener.ps1 -Que ensayo       -> TRAZA de ensayo (puerto 5079)
#   powershell -File detener.ps1 -Que presion      -> la Estación de presión (portal 5082 y agente del 754 en 5091); nunca durante una prueba
#   powershell -File detener.ps1 -Que estacion     -> la Estación única tras el corte R6 (portal 5081 y agente del pozo 5092); no toca el agente del 754. Nunca durante una prueba
# Antes del corte R6, la Estación anterior (5081, GestorCT.Estacion.exe) se detiene a mano y solo si no hay una calibración en curso.
param([Parameter(Mandatory)][ValidateSet('anteriores', 'traza', 'ensayo', 'presion', 'estacion')][string]$Que)
$ErrorActionPreference = 'Stop'
function Por-Puerto([int]$p) { Get-NetTCPConnection -State Listen -LocalPort $p -ErrorAction SilentlyContinue | Select-Object -ExpandProperty OwningProcess -Unique }
$procesos = switch ($Que) {
  'anteriores' { Get-CimInstance Win32_Process | Where-Object { $_.ExecutablePath -like '*\Tags_Historian\gestor\bin\*\GestorTags.exe' -or $_.ExecutablePath -like '*\GestorCT\Servidor\bin\*\GestorCT.Servidor.exe' } }
  'traza'      { Por-Puerto 5080 | ForEach-Object { Get-CimInstance Win32_Process -Filter "ProcessId=$_" } | Where-Object { $_.Name -eq 'Traza.exe' } }
  'ensayo'     { Por-Puerto 5079 | ForEach-Object { Get-CimInstance Win32_Process -Filter "ProcessId=$_" } | Where-Object { $_.Name -eq 'Traza.exe' } }
  'presion'    { @(Por-Puerto 5082) + @(Por-Puerto 5091) | Where-Object { $_ } | ForEach-Object { Get-CimInstance Win32_Process -Filter "ProcessId=$_" } |
                   Where-Object { $_.Name -in 'TrazaEstacion.Portal.exe', 'TrazaEstacion.Agente754.exe' } }
  'estacion'   { @(Por-Puerto 5081) + @(Por-Puerto 5092) | Where-Object { $_ } | ForEach-Object { Get-CimInstance Win32_Process -Filter "ProcessId=$_" } |
                   Where-Object { $_.Name -in 'TrazaEstacion.Portal.exe', 'TrazaEstacion.AgentePozo.exe' } }
}
if (-not $procesos) { Write-Host "No hay nada que detener ($Que)."; exit }
foreach ($p in $procesos) { Write-Host ("Deteniendo PID {0} · {1}" -f $p.ProcessId, $p.ExecutablePath); Stop-Process -Id $p.ProcessId -Confirm:$false }
Start-Sleep 2
Write-Host 'Listo.'
