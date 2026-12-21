# TRAZA Estación · instalador para las PC de los técnicos (lo llama Instalar.cmd).
# Qué hace:
#   1. Copia la Estación (portal + agente del pozo + agente del 754, con .NET incluido) en %LOCALAPPDATA%\TrazaEstacion.
#      Si ya estaba instalada, la actualiza y CONSERVA los datos (pruebas guardadas en esta PC).
#   2. Controladores del 754, del pozo (FTDI) y de la Brady M511: si faltan, los instala pidiendo permiso de
#      administrador (UAC). Si el usuario no es administrador, TI usa «Instalar controladores (TI).cmd».
#   3. Accesos directos: «TRAZA Estación» (escritorio y menú Inicio), «Detener TRAZA Estación» (menú Inicio) y el
#      arranque automático al iniciar sesión (carpeta Inicio de Windows, sin administrador).
#   4. Arranca la Estación, abre la página y revisa que llegue a TRAZA.
# Para probar el paquete en otra carpeta sin tocar nada de la PC: instalar.ps1 -Destino <carpeta> -Prueba
param([string]$Destino = (Join-Path $env:LOCALAPPDATA 'TrazaEstacion'), [switch]$Prueba)
$ErrorActionPreference = 'Stop'
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
$paquete = Split-Path $PSScriptRoot -Parent
$version = (Get-Content (Join-Path $PSScriptRoot 'version.txt') -Encoding UTF8 -ErrorAction SilentlyContinue | Select-Object -First 1)
function Paso([string]$t) { Write-Host ''; Write-Host "== $t" -ForegroundColor Cyan }
function Bien([string]$t) { Write-Host "   $t" -ForegroundColor Green }
function Aviso([string]$t) { Write-Host "   $t" -ForegroundColor Yellow }
function Mal([string]$t) { Write-Host "   $t" -ForegroundColor Red }

Write-Host "TRAZA Estación · instalación $version" -ForegroundColor White
Write-Host "Usuario: $env:USERDOMAIN\$env:USERNAME · destino: $Destino"

# 0) Quitar la marca «descargado de Internet» (SharePoint) para que Windows no bloquee los programas.
Get-ChildItem $paquete -Recurse -File | Unblock-File -ErrorAction SilentlyContinue

# 1) Si ya corre, detenerla (con confirmación: una prueba en curso se perdería).
Paso 'Instalación anterior'
$app = (Join-Path $Destino 'app').TrimEnd('\') + '\'
$corriendo = Get-CimInstance Win32_Process -Filter "Name LIKE 'TrazaEstacion.%'" | Where-Object { $_.ExecutablePath -and $_.ExecutablePath.StartsWith($app, [StringComparison]::OrdinalIgnoreCase) }
if ($corriendo) {
    $r = Read-Host '   TRAZA Estación está abierta. Para actualizarla hay que cerrarla (si hay una prueba en curso, se pierde). ¿Cerrarla? (s/n)'
    if ($r -notmatch '^[sS]') { Mal 'Instalación cancelada: no se cambió nada.'; exit 1 }
    $corriendo | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
    Start-Sleep -Seconds 2
    Bien 'Cerrada.'
} elseif (Test-Path $app) { Bien 'Había una versión instalada: se actualiza y se conservan los datos.' }
else { Bien 'Instalación nueva.' }

# 2) Copiar la aplicación (espejo de app\; datos\ no se toca).
Paso 'Copiando TRAZA Estación'
New-Item -ItemType Directory -Force $Destino | Out-Null
& robocopy.exe (Join-Path $paquete 'app') (Join-Path $Destino 'app') /MIR /NFL /NDL /NJH /NJS /NP /R:2 /W:2 | Out-Null
if ($LASTEXITCODE -ge 8) { Mal "No se pudo copiar (robocopy $LASTEXITCODE)."; exit 1 }
foreach ($f in 'iniciar.ps1', 'detener.ps1', 'cambiar_traza.ps1', 'version.txt') { Copy-Item (Join-Path $PSScriptRoot $f) $Destino -Force }
# La configuración se copia solo si no existe (si alguien la ajustó en esta PC, se respeta), menos la dirección de TRAZA:
# manda la del paquete, para que las PC con una dirección vieja queden apuntando al servidor.
$cfgDestino = Join-Path $Destino 'configuracion.txt'
if (-not (Test-Path $cfgDestino)) { Copy-Item (Join-Path $PSScriptRoot 'configuracion.txt') $cfgDestino }
$nueva = Get-Content (Join-Path $PSScriptRoot 'configuracion.txt') -Encoding UTF8 | Where-Object { $_ -match '^\s*TrazaUrl\s*=\s*\S' } | Select-Object -First 1
if ($nueva) {
    $otras = @(Get-Content $cfgDestino -Encoding UTF8 | Where-Object { $_ -notmatch '^\s*TrazaUrl\s*=' })
    Set-Content $cfgDestino ($otras + $nueva) -Encoding UTF8
}
if ($Prueba) {
    Add-Content $cfgDestino "`n# Instalación de PRUEBA (otros puertos, pozo simulado)`nPuertoPortal=5181`nPuertoPozo=5192`nPuerto754=5191`nPozoSimulado=true`nSoloLectura=true" -Encoding UTF8
}
Get-ChildItem $Destino -Recurse -File | Unblock-File -ErrorAction SilentlyContinue
Bien "Copiada en $Destino"

# 3) Controladores (solo si faltan). Se reconocen por su carpeta en el almacén de controladores de Windows (lectura, sin administrador).
Paso 'Controladores de los equipos'
$almacen = Join-Path $env:SystemRoot 'System32\DriverStore\FileRepository'
$faltan = @(
    @{ N = 'Fluke 754 (cable USB)'; D = 'fluke-753_754-usb.inf_*' }
    @{ N = 'Pozo 9143 (cable FTDI)'; D = 'ftdibus.inf_*' }
    @{ N = 'Pozo 9143 (puerto FTDI)'; D = 'ftdiport.inf_*' }
    @{ N = 'Brady M511'; D = 'bradym511.inf_*' }
) | Where-Object { -not (Get-ChildItem $almacen -Directory -Filter $_.D -ErrorAction SilentlyContinue) }
if ($Prueba) { Aviso 'Prueba: no se instalan controladores.' }
elseif (-not $faltan) { Bien 'Ya están instalados: Fluke 754, FTDI (pozo) y Brady M511.' }
else {
    Aviso ('Faltan: ' + (($faltan | ForEach-Object { $_.N }) -join ', '))
    Aviso 'Windows va a pedir permiso de administrador. Si usted no lo es, alguien de TI puede escribir su usuario y contraseña.'
    try {
        $p = Start-Process powershell -Verb RunAs -Wait -PassThru -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$(Join-Path $PSScriptRoot 'controladores.ps1')`" -Pausa"
        if ($p.ExitCode -eq 0) { Bien 'Controladores instalados.' }
        else { Mal "Algún controlador no se instaló (código $($p.ExitCode)). TI puede usar «Instalar controladores (TI).cmd»." }
    } catch {
        Mal 'No se dio permiso de administrador: los controladores NO se instalaron.'
        Mal 'La Estación funciona igual, pero los equipos no se van a reconocer. Pida a TI ejecutar «Instalar controladores (TI).cmd».'
    }
}

# 4) Accesos directos (sin administrador).
Paso 'Accesos directos'
$ps = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
$icono = Join-Path $Destino 'app\portal\TrazaEstacion.Portal.exe'
$sh = New-Object -ComObject WScript.Shell
function Acceso([string]$ruta, [string]$argumentos, [string]$descripcion, [int]$ventana = 7) {
    $l = $sh.CreateShortcut($ruta); $l.TargetPath = $ps; $l.Arguments = $argumentos; $l.WorkingDirectory = $Destino
    $l.IconLocation = "$icono,0"; $l.Description = $descripcion; $l.WindowStyle = $ventana; $l.Save()
}
$iniciar = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$(Join-Path $Destino 'iniciar.ps1')`""
# En una instalación de prueba los accesos quedan dentro de la carpeta de prueba (no se toca el escritorio ni el Inicio de Windows).
$escritorio = if ($Prueba) { Join-Path $Destino 'accesos\Escritorio' } else { [Environment]::GetFolderPath('Desktop') }
$menu = if ($Prueba) { Join-Path $Destino 'accesos\Menu' } else { Join-Path ([Environment]::GetFolderPath('Programs')) 'TRAZA Estación' }
$inicioSesion = if ($Prueba) { Join-Path $Destino 'accesos\Inicio' } else { [Environment]::GetFolderPath('Startup') }
New-Item -ItemType Directory -Force $escritorio, $menu, $inicioSesion | Out-Null
Acceso (Join-Path $escritorio 'TRAZA Estación.lnk') $iniciar 'Abre TRAZA Estación (la arranca si no está corriendo)'
Acceso (Join-Path $menu 'TRAZA Estación.lnk') $iniciar 'Abre TRAZA Estación (la arranca si no está corriendo)'
Acceso (Join-Path $menu 'Detener TRAZA Estación.lnk') "-NoProfile -ExecutionPolicy Bypass -File `"$(Join-Path $Destino 'detener.ps1')`"" 'Detiene TRAZA Estación (no durante una prueba)' 1
Acceso (Join-Path $menu 'Cambiar dirección de TRAZA.lnk') "-NoProfile -NoExit -ExecutionPolicy Bypass -File `"$(Join-Path $Destino 'cambiar_traza.ps1')`"" 'Cambia la dirección del servidor de TRAZA (sin reinstalar)' 1
Acceso (Join-Path $inicioSesion 'TRAZA Estación.lnk') ($iniciar + ' -SinNavegador') 'Arranca TRAZA Estación al iniciar sesión'
Bien 'Escritorio y menú Inicio: «TRAZA Estación». Arranca sola al iniciar sesión.'

# 5) Arrancar y abrir la página.
Paso 'Arrancando TRAZA Estación'
# En su propia consola oculta (como el acceso directo): así la Estación sigue corriendo aunque se cierre esta ventana.
$pi = Start-Process $ps -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$(Join-Path $Destino 'iniciar.ps1')`"" -WindowStyle Hidden -PassThru
$null = $pi.Handle; $pi.WaitForExit()
if ($pi.ExitCode -eq 0) { Bien 'Corriendo. Se abrió en el navegador.' } else { Mal "No respondió. Revise $Destino\datos\registro." }

# 6) ¿Llega a TRAZA? Cualquier respuesta HTTP (incluso «sin permiso») significa que el servidor se alcanza.
Paso 'Conexión con TRAZA'
$traza = 'http://sin-configurar.invalid'
foreach ($l in Get-Content $cfgDestino -Encoding UTF8) { if ($l -match '^\s*TrazaUrl\s*=\s*(\S+)') { $traza = $Matches[1] } }
try {
    $r = Invoke-WebRequest "$traza/" -UseDefaultCredentials -UseBasicParsing -TimeoutSec 8
    Bien "TRAZA responde en $traza."
} catch {
    if ($_.Exception.Response) { Bien "TRAZA responde en $traza (HTTP $([int]$_.Exception.Response.StatusCode))." }
    else {
        Aviso "No se llegó a TRAZA ($traza)."
        Aviso 'Revise que esta PC esté en la red de Coopelesca o en la VPN, y pregunte si el servidor de TRAZA está en línea.'
        Aviso 'Mientras tanto las pruebas se guardan en esta PC y se envían solas cuando TRAZA vuelva a responder.'
        # Por si la dirección del servidor cambió: se ofrece escribirla.
        if (-not $Prueba) {
            Write-Host ''
            & (Join-Path $Destino 'cambiar_traza.ps1')
        }
    }
}
Write-Host ''
Write-Host 'Instalación terminada.' -ForegroundColor Green
