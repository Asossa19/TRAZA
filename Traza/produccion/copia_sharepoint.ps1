# Copia de seguridad fuera de esta PC: lleva a SharePoint (carpeta DIPE sincronizada por OneDrive) los respaldos diarios
# de TRAZA y de las verificaciones, y los envíos originales de la Estación.
#
#   Origen (Documents\TRAZA_datos)                      -> Destino (DIPE - Documentos\TRAZA\Respaldos)
#   tags\respaldos\sin_registro_de_actividad\gestor_* -> traza   (base principal: tags, rondas, permisos, informes emitidos y etiquetas.
#                                                         El registro de actividad de las personas NO va a SharePoint)
#   calibraciones\respaldos\gestorct_*.json.gz          -> temperatura
#   presion\respaldos\gestorcp_*.json.gz                -> presion
#   estacion\datos\temperatura  (lo que envió la Estación) -> estacion\temperatura
#   estacion\datos\presion                              -> estacion\presion
#
# SOLO COPIA: no borra ni cambia nada en el origen, y en el destino solo agrega archivos nuevos o más recientes
# (robocopy sin /MIR ni /PURGE). Lo corre la tarea «\TRAZA\TRAZA · Copia a SharePoint» (instalar con -Instalar).
#
#   copia_sharepoint.ps1             -> hace la copia y anota el resultado en TRAZA_datos\copia_sharepoint.log
#   copia_sharepoint.ps1 -Instalar   -> crea o actualiza la tarea programada (al iniciar sesión y cada 4 horas)
param([switch]$Instalar,
      [string]$Datos   = 'C:\Users\asossa\Documents\TRAZA_datos',
      [string]$Destino = 'C:\Users\asossa\OneDrive - Coopelesca R. L\DIPE - Documentos\TRAZA\Respaldos')
$ErrorActionPreference = 'Stop'

if ($Instalar) {
    $accion = New-ScheduledTaskAction -Execute "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" `
        -Argument "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$PSCommandPath`""
    $alEntrar = New-ScheduledTaskTrigger -AtLogOn -User "$env:USERDOMAIN\$env:USERNAME"; $alEntrar.Delay = 'PT10M'
    $cada4h = New-ScheduledTaskTrigger -Once -At (Get-Date).Date.AddHours(7) -RepetitionInterval (New-TimeSpan -Hours 4)
    $ajustes = New-ScheduledTaskSettingsSet -StartWhenAvailable -MultipleInstances IgnoreNew -ExecutionTimeLimit (New-TimeSpan -Minutes 30) `
        -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries
    $quien = New-ScheduledTaskPrincipal -UserId "$env:USERDOMAIN\$env:USERNAME" -LogonType Interactive -RunLevel Limited
    Register-ScheduledTask -TaskPath '\TRAZA\' -TaskName 'TRAZA · Copia a SharePoint' -Action $accion -Trigger $alEntrar, $cada4h `
        -Settings $ajustes -Principal $quien -Force `
        -Description 'Copia (sin borrar nada) los respaldos de GestorTags/GestorCT/GestorCP y los envíos de la Estación a SharePoint DIPE\TRAZA\Respaldos.' | Out-Null
    Write-Host 'Tarea «\TRAZA\TRAZA · Copia a SharePoint» lista: al iniciar sesión (+10 min) y cada 4 horas.'
    exit 0
}

$log = Join-Path $Datos 'copia_sharepoint.log'
function Anotar($t) { $l = "{0:yyyy-MM-dd HH:mm:ss}  {1}" -f (Get-Date), $t; Add-Content -Path $log -Value $l -Encoding UTF8; Write-Host $l }

if (-not (Test-Path -LiteralPath (Split-Path $Destino -Parent))) { Anotar "ERROR: no existe la carpeta de SharePoint $(Split-Path $Destino -Parent) (¿OneDrive sin sincronizar?)"; exit 1 }

$trabajos = @(
    @{ De = "$Datos\tags\respaldos\sin_registro_de_actividad"; A = "$Destino\traza"; Filtro = 'gestor_*.json.gz'; Sub = $false },
    @{ De = "$Datos\calibraciones\respaldos"; A = "$Destino\temperatura";          Filtro = 'gestorct_*.json.gz'; Sub = $false },
    @{ De = "$Datos\presion\respaldos";       A = "$Destino\presion";              Filtro = 'gestorcp_*.json.gz'; Sub = $false },
    @{ De = "$Datos\estacion\datos\temperatura"; A = "$Destino\estacion\temperatura"; Filtro = '*';               Sub = $true },
    @{ De = "$Datos\estacion\datos\presion";     A = "$Destino\estacion\presion";     Filtro = '*';               Sub = $true }
)
$fallas = 0
foreach ($t in $trabajos) {
    if (-not (Test-Path -LiteralPath $t.De)) { Anotar "AVISO: no existe $($t.De)"; continue }
    $arg = @($t.De, $t.A, $t.Filtro, '/XO', '/COPY:DT', '/R:2', '/W:5', '/NP', '/NJH', '/NJS', '/NDL', '/NFL')
    if ($t.Sub) { $arg += '/E' }
    & robocopy @arg | Out-Null
    $c = $LASTEXITCODE
    $nombre = $t.A.Substring($Destino.Length + 1)
    if ($c -ge 8) { $fallas++; Anotar "FALLA ($c) $nombre" }
    else { Anotar ("{0,-22} {1}" -f $nombre, $(if ($c -band 1) { 'copiados archivos nuevos' } else { 'al día' })) }
}

# Comprobación: el respaldo más reciente de cada base tiene que estar en SharePoint con el mismo tamaño.
foreach ($p in @(@("$Datos\tags\respaldos\sin_registro_de_actividad", "$Destino\traza", 'gestor_*.json.gz'), @("$Datos\calibraciones\respaldos", "$Destino\temperatura", 'gestorct_*.json.gz'), @("$Datos\presion\respaldos", "$Destino\presion", 'gestorcp_*.json.gz'))) {
    $u = Get-ChildItem $p[0] -Filter $p[2] -File | Sort-Object LastWriteTime | Select-Object -Last 1
    if (-not $u) { continue }
    $d = Get-Item -LiteralPath (Join-Path $p[1] $u.Name) -ErrorAction SilentlyContinue
    if (-not $d -or $d.Length -ne $u.Length) { $fallas++; Anotar "FALLA: $($u.Name) no quedó igual en SharePoint" }
}
if ($fallas) { exit 1 } else { Anotar 'Copia completa.'; exit 0 }
