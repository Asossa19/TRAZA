# Arranca la Estación de calibración (puerto 5081) OCULTA, sin ventana, con sus datos de siempre y su registro.
# La usa la tarea programada «TRAZA · Estación 5081» al iniciar sesión (ver instalar_arranque.ps1); también sirve a mano.
# Si la Estación ya está corriendo (puerto 5081 ocupado) no hace nada: nunca interrumpe una prueba.
# Por qué oculta (02-12-2026): en una ventana de consola se detenía cada vez que esa ventana se cerraba (código 0xC000013A,
# cuatro veces entre el 01 y el 02-12). Sin ventana no hay nada que cerrar por accidente; la salida queda en
# <datos>\registro\consola.log y cada arranque y cada final (hora, PID y código de salida) en <datos>\registro\arranques.log.
# Detenerla: Stop-Process sobre el PID que escucha en 5081 (nunca durante una prueba). Reiniciarla: Start-ScheduledTask.
# Uso:  powershell -ExecutionPolicy Bypass -WindowStyle Hidden -File Traza\produccion\arrancar_estacion.ps1 [-Datos <carpeta>]
param([string]$Datos = 'C:\Users\asossa\Documents\Proyectos\GestorCT\Estacion\datos')
$ErrorActionPreference = 'Stop'
if (Get-NetTCPConnection -State Listen -LocalPort 5081 -ErrorAction SilentlyContinue) {
    Write-Host 'La Estación ya está corriendo en el puerto 5081: no se hace nada.'
    exit
}
$proyecto = (Resolve-Path (Join-Path $PSScriptRoot '..\..\GestorCT\Estacion')).Path
$registro = Join-Path $Datos 'registro'; New-Item -ItemType Directory -Force $registro | Out-Null
$arranques = Join-Path $registro 'arranques.log'
function Anotar([string]$t) { Add-Content -Path $arranques -Value ("{0:yyyy-MM-dd HH:mm:ss}  {1}" -f (Get-Date), $t) -Encoding UTF8 }
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:Pozo__Datos = $Datos

# 1) Compilar (lo mismo que hacía «dotnet run»): así siempre corre la versión de la rama.
$log = Join-Path $registro 'consola.log'
if (Test-Path $log) { Move-Item $log (Join-Path $registro 'consola_anterior.log') -Force }
& dotnet build (Join-Path $proyecto 'GestorCT.Estacion.csproj') -c Debug --nologo -v q *> (Join-Path $registro 'compilacion.log')
if ($LASTEXITCODE -ne 0) { Anotar "NO ARRANCÓ: la compilación falló (ver compilacion.log)"; exit 1 }

# 2) Arrancar el ejecutable oculto. El directorio de trabajo es el del proyecto (raíz de contenido: wwwroot, appsettings y ..\Comun),
#    igual que con «dotnet run».
$exe = Join-Path $proyecto 'bin\Debug\net10.0\GestorCT.Estacion.exe'
$p = Start-Process -FilePath $exe -WorkingDirectory $proyecto -WindowStyle Hidden -PassThru `
    -RedirectStandardOutput $log -RedirectStandardError (Join-Path $registro 'consola_errores.log')
Anotar "arrancó · PID $($p.Id)"

# 3) Esperar a que termine y dejar constancia de cuándo y con qué código (para saber por qué se detuvo, si pasa).
$p.WaitForExit()
Anotar ("terminó · PID {0} · código {1} (0x{1:X8})" -f $p.Id, $p.ExitCode)
