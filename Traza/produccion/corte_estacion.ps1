# Corte de la Estación (fase 5 · R6): el portal único (presión + temperatura) toma el puerto 5081 y el pozo pasa a su agente (5092).
#
#   powershell -ExecutionPolicy Bypass -File Traza\produccion\corte_estacion.ps1               -> SIMULACRO: revisa y muestra lo que haría. No detiene ni escribe nada.
#   powershell -ExecutionPolicy Bypass -File Traza\produccion\corte_estacion.ps1 -Ejecutar     -> el corte de verdad (pide confirmación)
#   powershell -ExecutionPolicy Bypass -File Traza\produccion\corte_estacion.ps1 -VueltaAtras  -> vuelve a la Estación anterior (5081) y al portal de presión (5082)
#
# Qué hace -Ejecutar, en orden (si algo falla a partir del paso 4, vuelve atrás solo):
#   1. Comprueba que esta carpeta ya tiene el portal con los dos bancos (rama presion unida) y que no hay nada en curso:
#      en la 5081 ni pozo conectado, ni barrido, ni calibración, ni trabajo; en la 5082 ningún trabajo de presión abierto.
#   2. Compila el portal y el agente del pozo en una carpeta temporal (sin tocar lo que corre).
#   3. Simulacro de la migración (verifica las huellas de todas las pruebas de la Estación anterior).
#   4. Deshabilita las tareas «TRAZA · Estación 5081» y «TRAZA · Estación presión 5082» (no las borra) y detiene esos dos procesos.
#      NO toca TRAZA (5080) ni el agente del 754 (5091).
#   5. Respalda el índice del portal (datos\corte\) y migra de verdad: Proyectos\GestorCT\Estacion\datos (solo se lee) ->
#      Proyectos\TrazaEstacion\datos (portal) y Proyectos\TrazaEstacion\agentepozo (agente).
#   6. Instala y arranca las tareas nuevas «TRAZA · Agente pozo 5092» y «TRAZA · Estación portal 5081».
#   7. Verifica: el portal responde en 5081 con los dos bancos, «Mis pruebas» tiene cada prueba anterior con su misma huella y el agente
#      del pozo responde sin simulador. El pozo se conecta desde Equipos (el corte no abre el COM6).
# Todo queda anotado en Proyectos\TrazaEstacion\datos\corte\corte_<fecha>.log.
param([switch]$Ejecutar, [switch]$VueltaAtras, [switch]$Forzar)
$ErrorActionPreference = 'Stop'
$raiz      = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$origen    = 'C:\Users\asossa\Documents\Proyectos\GestorCT\Estacion\datos'
$datos     = 'C:\Users\asossa\Documents\Proyectos\TrazaEstacion\datos'
$datosPozo = 'C:\Users\asossa\Documents\Proyectos\TrazaEstacion\agentepozo'
$carpeta   = '\TRAZA\'
$viejas    = 'TRAZA · Estación 5081', 'TRAZA · Estación presión 5082'
$nuevas    = 'TRAZA · Agente pozo 5092', 'TRAZA · Estación portal 5081'
$dirCorte  = Join-Path $datos 'corte'
$fecha     = Get-Date -Format 'yyyyMMdd_HHmmss'
# El simulacro no escribe en la carpeta de datos: su bitácora y su compilación van a %TEMP%.
$dirLog    = if ($Ejecutar -or $VueltaAtras) { $dirCorte } else { Join-Path $env:TEMP "corte_estacion_$fecha" }
New-Item -ItemType Directory -Force $dirLog | Out-Null
$bitacora  = Join-Path $dirLog ("{0}_{1}.log" -f $(if ($VueltaAtras) { 'vuelta_atras' } elseif ($Ejecutar) { 'corte' } else { 'simulacro' }), $fecha)
function Decir([string]$t, [string]$color = 'Gray') { Write-Host $t -ForegroundColor $color; Add-Content -Path $bitacora -Value ("{0:HH:mm:ss}  {1}" -f (Get-Date), $t) -Encoding UTF8 }
function Pid-En([int]$puerto) { Get-NetTCPConnection -State Listen -LocalPort $puerto -ErrorAction SilentlyContinue | Select-Object -ExpandProperty OwningProcess -Unique | Select-Object -First 1 }
function Proc-En([int]$puerto) { $i = Pid-En $puerto; if ($i) { Get-CimInstance Win32_Process -Filter "ProcessId=$i" } }
# Invoke-RestMethod de PowerShell 5.1 entrega una lista JSON como UN objeto: se devuelve con return para que salga elemento por elemento.
function Leer([string]$url) { try { $r = Invoke-RestMethod -Uri $url -TimeoutSec 10 -UseDefaultCredentials; return $r } catch { $null } }
function Esperar-Puerto([int]$puerto, [int]$segundos, [bool]$abierto = $true) {
    $hasta = (Get-Date).AddSeconds($segundos)
    while ((Get-Date) -lt $hasta) { if ([bool](Pid-En $puerto) -eq $abierto) { return $true }; Start-Sleep 2 }
    return $false
}
function Detener([int]$puerto, [string[]]$nombres) {
    $p = Proc-En $puerto
    if (-not $p) { Decir "  puerto ${puerto}: no había nada corriendo"; return }
    if ($p.Name -notin $nombres) { throw "En el puerto $puerto corre $($p.Name) (PID $($p.ProcessId)), no lo esperado ($($nombres -join ', ')): no se detiene." }
    Decir "  deteniendo $($p.Name) · PID $($p.ProcessId) · puerto $puerto"
    Stop-Process -Id $p.ProcessId -Confirm:$false
    if (-not (Esperar-Puerto $puerto 20 $false)) { throw "El puerto $puerto sigue ocupado." }
}
function Tareas([string[]]$nombres, [bool]$habilitar) {
    foreach ($n in $nombres) {
        $t = Get-ScheduledTask -TaskPath $carpeta -TaskName $n -ErrorAction SilentlyContinue
        if (-not $t) { Decir "  tarea ${n}: no existe"; continue }
        if ($habilitar) { $null = Enable-ScheduledTask -TaskPath $carpeta -TaskName $n; Decir "  tarea habilitada: $n" }
        else { $null = Disable-ScheduledTask -TaskPath $carpeta -TaskName $n; Decir "  tarea deshabilitada: $n" }
    }
}
function Volver-Atras {
    # La tarea «Estación presión 5082» compila el mismo portal (ya con los dos bancos): entiende el índice migrado, no hace falta tocarlo.
    # La Estación anterior (5081) vuelve con sus datos de siempre, que el corte solo leyó. Repetir el corte después es seguro: lo migrado se salta.
    Decir 'VUELTA ATRÁS: se detienen el portal único (5081) y el agente del pozo (5092); vuelven la Estación anterior (5081) y el portal de presión (5082).' Yellow
    Tareas $nuevas $false
    $p = Proc-En 5081
    if ($p -and $p.Name -eq 'TrazaEstacion.Portal.exe') { Detener 5081 @('TrazaEstacion.Portal.exe') } elseif ($p) { Decir "  5081: ya corre $($p.Name)" }
    Detener 5092 @('TrazaEstacion.AgentePozo.exe')
    Tareas $viejas $true
    foreach ($n in $viejas) { if (Get-ScheduledTask -TaskPath $carpeta -TaskName $n -ErrorAction SilentlyContinue) { Start-ScheduledTask -TaskPath $carpeta -TaskName $n } }
    $ok5081 = Esperar-Puerto 5081 180; $ok5082 = Esperar-Puerto 5082 180
    Decir ("  5081: {0} · 5082: {1}" -f $(if ($ok5081) { 'responde' } else { 'NO responde' }), $(if ($ok5082) { 'responde' } else { 'NO responde' })) $(if ($ok5081 -and $ok5082) { 'Green' } else { 'Red' })
}

Decir ("Corte de la Estación · {0} · carpeta {1}" -f $(if ($VueltaAtras) { 'VUELTA ATRÁS' } elseif ($Ejecutar) { 'EJECUTAR' } else { 'SIMULACRO (no detiene nada ni toca los datos)' }), $raiz) Cyan

if ($VueltaAtras) {
    Decir 'Las pruebas de temperatura hechas en el portal único quedan en él (y en TRAZA); la Estación anterior no las verá.' Yellow
    $r = Read-Host 'Escriba VOLVER para confirmar'
    if ($r -ne 'VOLVER') { Decir 'Cancelado.'; exit 1 }
    Volver-Atras
    exit 0
}

# ---------- 1. Comprobaciones ----------
Decir '1. Comprobaciones'
$csPortal = Join-Path $raiz 'TrazaEstacion\Portal\TrazaEstacion.Portal.csproj'
$csPozo   = Join-Path $raiz 'TrazaEstacion\AgentePozo\TrazaEstacion.AgentePozo.csproj'
if (-not (Test-Path (Join-Path $raiz 'TrazaEstacion\Portal\MigracionTemperatura.cs')) -or -not (Test-Path $csPozo)) {
    Decir "Esta carpeta no tiene el portal con los dos bancos (falta unir la rama presion en $raiz)." Red; exit 1
}
if (-not (Test-Path (Join-Path $origen 'pruebas\registro.json'))) { Decir "No existe $origen\pruebas\registro.json." Red; exit 1 }
$problemas = @()
$p5081 = Proc-En 5081
if ($p5081) {
    Decir "  5081: $($p5081.Name) · PID $($p5081.ProcessId)"
    if ($p5081.Name -eq 'GestorCT.Estacion.exe') {
        $e = Leer 'http://localhost:5081/api/estado'
        if (-not $e) { $problemas += 'La Estación 5081 no responde a /api/estado.' }
        else {
            if ($e.conectado) { $problemas += 'El pozo está CONECTADO en la 5081 (desconéctelo desde la Estación).' }
            if ($e.barrido.activo) { $problemas += 'Hay un barrido en curso en la 5081.' }
            if ($e.calibracion.activo) { $problemas += 'Hay una calibración del pozo en curso en la 5081.' }
            if ($e.trabajo) { $problemas += 'Hay un trabajo preparado en la 5081 (termínelo o anúlelo).' }
        }
        $reg = Leer 'http://localhost:5081/api/registro'
        $pend = @($reg | Where-Object { $_.estado -in 'pendiente', 'enviando' })
        if ($pend.Count) { Decir "  aviso: $($pend.Count) prueba(s) sin enviar en la 5081; el portal único las reintentará (TRAZA responde «repetido» si ya las tiene)." Yellow }
    } elseif ($p5081.Name -eq 'TrazaEstacion.Portal.exe') { Decir 'El portal único ya está en la 5081: el corte ya se hizo.' Yellow; exit 0 }
    else { $problemas += "En la 5081 corre $($p5081.Name), no la Estación." }
} else { Decir '  5081: no está corriendo' }
$p5082 = Proc-En 5082
if ($p5082) {
    Decir "  5082: $($p5082.Name) · PID $($p5082.ProcessId)"
    $abiertos = @(Leer 'http://localhost:5082/api/presion/trabajos')
    if ($abiertos.Count -gt 0 -and $abiertos[0]) { $problemas += "Hay $($abiertos.Count) trabajo(s) de presión abiertos en la 5082 (siguen en el portal único, pero mejor cerrarlos antes)." }
} else { Decir '  5082: no está corriendo' }
foreach ($puerto in 5092) { if (Pid-En $puerto) { $problemas += "El puerto $puerto ya está ocupado." } }
if ($problemas) {
    foreach ($x in $problemas) { Decir "  ✗ $x" Red }
    if ($Ejecutar -and -not $Forzar) { Decir 'No se hizo nada. Resuelva lo anterior (o use -Forzar, solo si está seguro).' Red; exit 1 }
} else { Decir '  nada en curso' Green }

# ---------- 2. Compilar aparte ----------
Decir '2. Compilación en carpeta temporal'
$tmp = Join-Path $env:TEMP "corte_estacion_$fecha"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
foreach ($cs in $csPortal, $csPozo) {
    $sal = Join-Path $tmp ([IO.Path]::GetFileNameWithoutExtension($cs))
    & dotnet build $cs -c Debug --nologo -v q -o $sal *> (Join-Path $dirLog "compilacion_$fecha.log")
    if ($LASTEXITCODE -ne 0) { Decir "  ✗ no compila $cs (ver corte\compilacion_$fecha.log). No se hizo nada." Red; exit 1 }
    Decir "  ✓ $([IO.Path]::GetFileName($cs))"
}
$exeMig = Join-Path $tmp 'TrazaEstacion.Portal\TrazaEstacion.Portal.exe'
function Migrar([string[]]$extra) {
    $env:Datos = $datos; $env:Urls = 'http://localhost:5081'; $env:AgentePozo__Url = 'http://127.0.0.1:5092'
    Push-Location (Join-Path $raiz 'TrazaEstacion\Portal')
    try { $s = & $exeMig migrar-temperatura --origen $origen --agente-datos $datosPozo @extra 2>&1; $c = $LASTEXITCODE } finally { Pop-Location }
    foreach ($l in $s) { Decir "    $l" }
    return $c
}

# ---------- 3. Simulacro de la migración ----------
Decir '3. Simulacro de la migración'
if ((Migrar @('--simulacro')) -ne 0) { Decir '  ✗ la migración no pasa la verificación. No se hizo nada.' Red; exit 1 }
if (-not $Ejecutar) {
    Decir ''
    Decir 'SIMULACRO TERMINADO. Con -Ejecutar haría:' Cyan
    Decir "  4. deshabilitar $($viejas -join ' y ') y detener 5081 ($(if ($p5081) { $p5081.Name } else { 'nada' })) y 5082 ($(if ($p5082) { $p5082.Name } else { 'nada' })); 5080 y 5091 NO se tocan"
    Decir "  5. respaldar el índice en $dirCorte y migrar a $datos y $datosPozo"
    Decir "  6. instalar y arrancar $($nuevas -join ' y ')"
    Decir '  7. verificar 5081 (dos bancos, pruebas con su huella) y el agente del pozo (sin simulador)'
    Decir "Bitácora: $bitacora"
    exit 0
}
$r = Read-Host 'Esto DETIENE la Estación 5081 y el portal 5082. Escriba CORTE para seguir'
if ($r -ne 'CORTE') { Decir 'Cancelado: no se detuvo nada.'; exit 1 }

try {
    # ---------- 4. Detener lo anterior ----------
    Decir '4. Detener la Estación anterior y el portal de presión'
    Tareas $viejas $false
    Detener 5081 @('GestorCT.Estacion.exe')
    Detener 5082 @('TrazaEstacion.Portal.exe')

    # ---------- 5. Respaldo y migración ----------
    Decir '5. Migración'
    $idx = Join-Path $datos 'registro.json'
    if (Test-Path $idx) { Copy-Item $idx (Join-Path $dirCorte "registro.json.antes_corte_$fecha"); Decir "  índice respaldado: corte\registro.json.antes_corte_$fecha" }
    else { New-Item -ItemType File (Join-Path $dirCorte "sin_registro.antes_corte_$fecha") | Out-Null; Decir '  antes del corte no había índice (sin pruebas de presión)' }
    if ((Migrar @()) -ne 0) { throw 'La migración falló.' }

    # ---------- 6. Tareas nuevas ----------
    Decir '6. Tareas nuevas'
    & (Join-Path $PSScriptRoot 'instalar_arranque_estacion.ps1') | ForEach-Object { Decir "  $_" }
    Start-ScheduledTask -TaskPath $carpeta -TaskName $nuevas[0]
    if (-not (Esperar-Puerto 5092 180)) { throw 'El agente del pozo no arrancó en 5092 (ver agentepozo\registro).' }
    Start-ScheduledTask -TaskPath $carpeta -TaskName $nuevas[1]
    if (-not (Esperar-Puerto 5081 180)) { throw 'El portal no arrancó en 5081 (ver datos\registro).' }

    # ---------- 7. Verificación ----------
    Decir '7. Verificación'
    Start-Sleep 3
    $info = Leer 'http://localhost:5081/api/info'
    if (-not $info -or @($info.bancos).Count -lt 2 -or $info.soloLectura) { throw 'El portal de la 5081 no es el portal único esperado.' }
    Decir "  ✓ portal $($info.version) · TRAZA $($info.traza) · bancos: $((@($info.bancos) | ForEach-Object { $_.nombre }) -join ', ')"
    $nuevo = @(Leer 'http://localhost:5081/api/registro')
    $anteriores = Get-Content (Join-Path $origen 'pruebas\registro.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    foreach ($a in $anteriores) {
        $n = $nuevo | Where-Object { $_.id -eq $a.id }
        if (-not $n -or $n.hash -ne $a.hash -or $n.banco -ne 'temperatura') { throw "La prueba $($a.id) no está en «Mis pruebas» con su huella." }
    }
    Decir "  ✓ las $(@($anteriores).Count) pruebas de la Estación anterior están en «Mis pruebas» con su misma huella"
    $pz = Leer 'http://localhost:5081/api/pozo/estado'
    if (-not $pz) { throw 'El portal no llega al agente del pozo.' }
    if ($pz.simulado -or $pz.ajustes.simulado) { throw 'El agente del pozo arrancó en modo SIMULADO.' }
    Decir "  ✓ agente del pozo en 5092 · puerto $($pz.ajustes.puerto) · sin simulador · conectado: $($pz.conectado)"
    if (Pid-En 5091) { Decir '  ✓ agente del 754 sigue en 5091' } else { Decir '  aviso: el agente del 754 (5091) no está corriendo' Yellow }
    Decir ''
    Decir 'CORTE TERMINADO. Abra http://localhost:5081 → Equipos → Pozo para conectar el 9143 y hacer la primera prueba real.' Green
    Decir "Vuelta atrás, si hiciera falta: corte_estacion.ps1 -VueltaAtras · Bitácora: $bitacora"
}
catch {
    Decir "✗ $($_.Exception.Message)" Red
    Volver-Atras
    Decir 'El corte NO se hizo: todo volvió como estaba (ver la bitácora).' Red
    exit 1
}
