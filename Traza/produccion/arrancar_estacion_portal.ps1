# Arranca, OCULTO y sin ventana, una pieza de la Estación única («TRAZA Estación» con los dos bancos, fase 5 · R6):
#   -Que portal  -> el portal en http://localhost:5081 (bancos Presión y Temperatura, Mis pruebas, etiquetas), contra TRAZA de producción (5080)
#   -Que pozo    -> el agente del pozo Fluke 9143 en http://127.0.0.1:5092 (x64, COM6, NO simulado)
# El agente del 754 (5091) sigue con su tarea de siempre (arrancar_estacion_presion.ps1 -Que agente).
# Lo usan las tareas «TRAZA · Estación portal 5081» y «TRAZA · Agente pozo 5092» (instalar_arranque_estacion.ps1); también sirve a mano.
# Si el puerto ya está ocupado no hace nada: nunca interrumpe una prueba.
# Compila la rama de esta carpeta, arranca el .exe oculto y deja registro en <datos>\registro (consola.log, compilacion.log y
# arranques.log con hora, PID y código de salida). Los datos viven FUERA del repositorio.
# Detener: detener.ps1 -Que estacion (nunca durante una prueba). Reiniciar: Start-ScheduledTask.
# Uso:  powershell -ExecutionPolicy Bypass -WindowStyle Hidden -File Traza\produccion\arrancar_estacion_portal.ps1 -Que portal|pozo [-Datos <carpeta>]
param(
    [Parameter(Mandatory)][ValidateSet('portal', 'pozo')][string]$Que,
    [string]$Datos
)
$ErrorActionPreference = 'Stop'
$pieza = @{
    portal = @{ Puerto = 5081; Proyecto = 'TrazaEstacion\Portal'; Csproj = 'TrazaEstacion.Portal.csproj'; Exe = 'bin\Debug\net10.0\TrazaEstacion.Portal.exe';
                Datos = 'C:\Users\asossa\Documents\Proyectos\TrazaEstacion\datos'; Variable = 'Datos'
                Entorno = @{ Urls = 'http://localhost:5081'; AgentePozo__Url = 'http://127.0.0.1:5092'; Agente754__Url = 'http://127.0.0.1:5091' } }
    pozo   = @{ Puerto = 5092; Proyecto = 'TrazaEstacion\AgentePozo'; Csproj = 'TrazaEstacion.AgentePozo.csproj'; Exe = 'bin\Debug\net10.0\TrazaEstacion.AgentePozo.exe';
                Datos = 'C:\Users\asossa\Documents\Proyectos\TrazaEstacion\agentepozo'; Variable = 'Pozo__Datos'
                # El appsettings del agente arranca SIMULADO (desarrollo): en producción se fija aquí el pozo real.
                Entorno = @{ Urls = 'http://127.0.0.1:5092'; Pozo__Simulado = 'false'; Pozo__Puerto = 'COM6' } }
}[$Que]
if (-not $Datos) { $Datos = $pieza.Datos }
if (Get-NetTCPConnection -State Listen -LocalPort $pieza.Puerto -ErrorAction SilentlyContinue) {
    Write-Host "El puerto $($pieza.Puerto) ya está ocupado ($Que ya corre): no se hace nada."
    exit
}
$proyecto = (Resolve-Path (Join-Path $PSScriptRoot "..\..\$($pieza.Proyecto)")).Path
New-Item -ItemType Directory -Force $Datos | Out-Null
$registro = Join-Path $Datos 'registro'; New-Item -ItemType Directory -Force $registro | Out-Null
$arranques = Join-Path $registro 'arranques.log'
function Anotar([string]$t) { Add-Content -Path $arranques -Value ("{0:yyyy-MM-dd HH:mm:ss}  {1}" -f (Get-Date), $t) -Encoding UTF8 }
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
Set-Item "env:$($pieza.Variable)" $Datos
foreach ($k in $pieza.Entorno.Keys) { Set-Item "env:$k" $pieza.Entorno[$k] }

# 1) Compilar: siempre corre la versión de la rama de esta carpeta.
$log = Join-Path $registro 'consola.log'
if (Test-Path $log) { Move-Item $log (Join-Path $registro 'consola_anterior.log') -Force }
& dotnet build (Join-Path $proyecto $pieza.Csproj) -c Debug --nologo -v q *> (Join-Path $registro 'compilacion.log')
if ($LASTEXITCODE -ne 0) { Anotar "NO ARRANCÓ: la compilación falló (ver compilacion.log)"; exit 1 }

# 2) Arrancar el ejecutable oculto. Directorio de trabajo = el del proyecto (raíz de contenido: wwwroot y appsettings), como «dotnet run».
$p = Start-Process -FilePath (Join-Path $proyecto $pieza.Exe) -WorkingDirectory $proyecto -WindowStyle Hidden -PassThru `
    -RedirectStandardOutput $log -RedirectStandardError (Join-Path $registro 'consola_errores.log')
$null = $p.Handle   # sin esto, PowerShell 5.1 no guarda el código de salida de un proceso de Start-Process -PassThru
Anotar "arrancó · PID $($p.Id)"

# 3) Esperar a que termine y dejar constancia de cuándo y con qué código.
$p.WaitForExit()
Anotar ("terminó · PID {0} · código {1} (0x{1:X8})" -f $p.Id, $p.ExitCode)
