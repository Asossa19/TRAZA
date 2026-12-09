# Arranca, OCULTO y sin ventana, una pieza de la Estación de presión («TRAZA Estación», fase 3):
#   -Que portal  -> el portal en http://localhost:5082 (banco Presión, Mis pruebas, etiquetas), contra TRAZA de producción (5080)
#   -Que agente  -> el agente del Fluke 754 en http://127.0.0.1:5091 (32 bits, usa dpclnk3.dll de DPCTrack2)
# Lo usan las tareas programadas «TRAZA · Estación presión 5082» y «TRAZA · Agente 754 5091» (instalar_arranque.ps1 -Presion);
# también sirve a mano. Si el puerto ya está ocupado no hace nada: nunca interrumpe una prueba.
# Igual que arrancar_estacion.ps1 (temperatura): compila la rama, arranca el .exe oculto y deja registro en <datos>\registro
# (consola.log, compilacion.log y arranques.log con hora, PID y código de salida de cada arranque y cada final).
# Los datos viven FUERA del repositorio (pruebas sin enviar, Excel, respaldos de la memoria del 754).
# Detener: detener.ps1 -Que presion (nunca durante una prueba). Reiniciar: Start-ScheduledTask.
# Uso:  powershell -ExecutionPolicy Bypass -WindowStyle Hidden -File Traza\produccion\arrancar_estacion_presion.ps1 -Que portal|agente [-Datos <carpeta>]
param(
    [Parameter(Mandatory)][ValidateSet('portal', 'agente')][string]$Que,
    [string]$Datos
)
$ErrorActionPreference = 'Stop'
$pieza = @{
    portal = @{ Puerto = 5082; Proyecto = 'TrazaEstacion\Portal'; Csproj = 'TrazaEstacion.Portal.csproj'; Exe = 'bin\Debug\net10.0\TrazaEstacion.Portal.exe';
                Datos = 'C:\Users\asossa\Documents\Proyectos\TrazaEstacion\datos'; Variable = 'Datos' }
    agente = @{ Puerto = 5091; Proyecto = 'TrazaEstacion\Agente754'; Csproj = 'TrazaEstacion.Agente754.csproj'; Exe = 'bin\Debug\net10.0\win-x86\TrazaEstacion.Agente754.exe';
                Datos = 'C:\Users\asossa\Documents\Proyectos\TrazaEstacion\agente754'; Variable = 'Agente754__Datos' }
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
if ($Que -eq 'agente' -and -not (Test-Path 'C:\Program Files (x86)\dotnet\shared\Microsoft.AspNetCore.App')) {
    Anotar 'NO ARRANCÓ: falta ASP.NET Core 10 de 32 bits (x86)'; exit 1
}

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
