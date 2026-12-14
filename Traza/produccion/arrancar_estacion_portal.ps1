# Arranca, OCULTO y sin ventana, una pieza de la Estación única («TRAZA Estación» con los dos bancos, fase 5 · R6):
#   -Que portal  -> el portal en http://localhost:5081 (bancos Presión y Temperatura, Mis pruebas, etiquetas), contra TRAZA de producción (5080)
#   -Que pozo    -> el agente del pozo Fluke 9143 en http://127.0.0.1:5092 (x64, COM6, NO simulado)
# El agente del 754 (5091) sigue con su tarea de siempre (arrancar_estacion_presion.ps1 -Que agente).
# Lo usan las tareas «TRAZA · Estación portal 5081» y «TRAZA · Agente pozo 5092» (instalar_arranque_estacion.ps1); también sirve a mano.
# Si el puerto ya está ocupado no hace nada: nunca interrumpe una prueba.
# Desde 2026-12-14 NO compila: corre la versión PUBLICADA (publicar_estacion.ps1 -> TrazaEstacion\publicar\<pieza>). Si hay una
# <pieza>_nuevo la pone en uso al arrancar (la anterior queda en <pieza>_anterior). Arranca el .exe oculto y deja registro en
# <datos>\registro (consola.log y arranques.log con hora, PID, versión y código de salida). Los datos viven FUERA del repositorio.
# Detener: detener.ps1 -Que estacion (nunca durante una prueba). Reiniciar: Start-ScheduledTask.
# Uso:  powershell -ExecutionPolicy Bypass -WindowStyle Hidden -File Traza\produccion\arrancar_estacion_portal.ps1 -Que portal|pozo [-Datos <carpeta>]
param(
    [Parameter(Mandatory)][ValidateSet('portal', 'pozo')][string]$Que,
    [string]$Datos
)
$ErrorActionPreference = 'Stop'
$pieza = @{
    portal = @{ Puerto = 5081; Exe = 'TrazaEstacion.Portal.exe';
                Datos = 'C:\Users\asossa\Documents\Proyectos\TrazaEstacion\datos'; Variable = 'Datos'
                Entorno = @{ Urls = 'http://localhost:5081'; AgentePozo__Url = 'http://127.0.0.1:5092'; Agente754__Url = 'http://127.0.0.1:5091' } }
    pozo   = @{ Puerto = 5092; Exe = 'TrazaEstacion.AgentePozo.exe';
                Datos = 'C:\Users\asossa\Documents\Proyectos\TrazaEstacion\agentepozo'; Variable = 'Pozo__Datos'
                # El appsettings del agente arranca SIMULADO (desarrollo): en producción se fija aquí el pozo real.
                Entorno = @{ Urls = 'http://127.0.0.1:5092'; Pozo__Simulado = 'false'; Pozo__Puerto = 'COM6' } }
}[$Que]
if (-not $Datos) { $Datos = $pieza.Datos }
if (Get-NetTCPConnection -State Listen -LocalPort $pieza.Puerto -ErrorAction SilentlyContinue) {
    Write-Host "El puerto $($pieza.Puerto) ya está ocupado ($Que ya corre): no se hace nada."
    exit
}
$publicado = Join-Path (Resolve-Path (Join-Path $PSScriptRoot '..\..\TrazaEstacion')).Path "publicar\$Que"
New-Item -ItemType Directory -Force $Datos | Out-Null
$registro = Join-Path $Datos 'registro'; New-Item -ItemType Directory -Force $registro | Out-Null
$arranques = Join-Path $registro 'arranques.log'
function Anotar([string]$t) { Add-Content -Path $arranques -Value ("{0:yyyy-MM-dd HH:mm:ss}  {1}" -f (Get-Date), $t) -Encoding UTF8 }
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
Set-Item "env:$($pieza.Variable)" $Datos
foreach ($k in $pieza.Entorno.Keys) { Set-Item "env:$k" $pieza.Entorno[$k] }

# 1) Versión publicada: si publicar_estacion.ps1 dejó una nueva, se pone en uso ahora; la que estaba queda en <pieza>_anterior.
$log = Join-Path $registro 'consola.log'
if (Test-Path $log) { Move-Item $log (Join-Path $registro 'consola_anterior.log') -Force }
$nuevo = "${publicado}_nuevo"; $anterior = "${publicado}_anterior"
if (Test-Path $nuevo) {
    if (Test-Path $anterior) { Remove-Item $anterior -Recurse -Force }
    if (Test-Path $publicado) { Rename-Item $publicado (Split-Path $anterior -Leaf) }
    Rename-Item $nuevo (Split-Path $publicado -Leaf)
}
$exe = Join-Path $publicado $pieza.Exe
if (-not (Test-Path $exe)) { Anotar "NO ARRANCÓ: no hay versión publicada en $publicado (ejecute publicar_estacion.ps1 -Que $Que)"; exit 1 }
$version = Get-Content (Join-Path $publicado 'VERSION.txt') -Encoding UTF8 -ErrorAction SilentlyContinue | Select-Object -First 1

# 2) Arrancar el ejecutable oculto. Directorio de trabajo = la carpeta publicada (raíz de contenido: wwwroot y appsettings).
$p = Start-Process -FilePath $exe -WorkingDirectory $publicado -WindowStyle Hidden -PassThru `
    -RedirectStandardOutput $log -RedirectStandardError (Join-Path $registro 'consola_errores.log')
$null = $p.Handle   # sin esto, PowerShell 5.1 no guarda el código de salida de un proceso de Start-Process -PassThru
Anotar "arrancó · PID $($p.Id) · $version"

# 3) Esperar a que termine y dejar constancia de cuándo y con qué código.
$p.WaitForExit()
Anotar ("terminó · PID {0} · código {1} (0x{1:X8})" -f $p.Id, $p.ExitCode)
