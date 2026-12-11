# TRAZA Estación · arranca las tres piezas OCULTAS (sin ventanas) y abre la página en el navegador.
#   - portal (http://localhost:5081): la Estación, contra TRAZA (dirección en configuracion.txt)
#   - agente del pozo Fluke 9143 (127.0.0.1:5092), puerto COM automático (cable FTDI)
#   - agente del Fluke 754 (127.0.0.1:5091, 32 bits), puerto COM automático (cable USB de Fluke)
# Si una pieza ya corre (su puerto está ocupado) no la toca: nunca interrumpe una prueba.
# Uso: iniciar.ps1 [-SinNavegador]   (el acceso de Inicio de Windows lo llama con -SinNavegador al iniciar sesión)
param([switch]$SinNavegador)
$ErrorActionPreference = 'Stop'
$raiz = $PSScriptRoot

# Configuración (clave=valor; # = comentario)
$cfg = @{ TrazaUrl = 'http://10.20.20.96:5080'; PuertoPortal = '5081'; PuertoPozo = '5092'; Puerto754 = '5091'; PozoSimulado = 'false'; Puerto754Com = 'auto'; PuertoPozoCom = 'auto'; SoloLectura = 'false'; EnvioSharePoint = 'auto'; CarpetaSharePoint = ''; Aislado = 'true' }
$archivoCfg = Join-Path $raiz 'configuracion.txt'
if (Test-Path $archivoCfg) {
    foreach ($l in Get-Content $archivoCfg -Encoding UTF8) {
        if ($l -match '^\s*([A-Za-z0-9]+)\s*=\s*(.*?)\s*$') { $cfg[$Matches[1]] = $Matches[2] }
    }
}
$datos = Join-Path $raiz 'datos'
$registro = Join-Path $datos 'registro'
New-Item -ItemType Directory -Force $registro | Out-Null
function Anotar([string]$t) { Add-Content -Path (Join-Path $registro 'arranques.log') -Value ("{0:yyyy-MM-dd HH:mm:ss}  {1}" -f (Get-Date), $t) -Encoding UTF8 }
function Escucha([int]$p) { [bool](Get-NetTCPConnection -State Listen -LocalPort $p -ErrorAction SilentlyContinue) }

$piezas = @(
    @{ Nombre = 'agente-754'; Puerto = [int]$cfg.Puerto754; Exe = 'TrazaEstacion.Agente754.exe'
       Entorno = @{ Urls = "http://127.0.0.1:$($cfg.Puerto754)"; Agente754__Puerto = $cfg.Puerto754Com
                    Agente754__CarpetaDll = (Join-Path $raiz 'app\agente-754\fluke'); Agente754__Datos = (Join-Path $datos 'agente-754') } }
    @{ Nombre = 'agente-pozo'; Puerto = [int]$cfg.PuertoPozo; Exe = 'TrazaEstacion.AgentePozo.exe'
       Entorno = @{ Urls = "http://127.0.0.1:$($cfg.PuertoPozo)"; Pozo__Simulado = $cfg.PozoSimulado; Pozo__Puerto = $cfg.PuertoPozoCom
                    Pozo__Datos = (Join-Path $datos 'agente-pozo') } }
    @{ Nombre = 'portal'; Puerto = [int]$cfg.PuertoPortal; Exe = 'TrazaEstacion.Portal.exe'
       Entorno = @{ Urls = "http://localhost:$($cfg.PuertoPortal)"; Traza__Url = $cfg.TrazaUrl; Traza__UsuarioDesarrollo = ''; Traza__SoloLectura = $cfg.SoloLectura
                    Traza__EnvioSharePoint = $cfg.EnvioSharePoint; Traza__CarpetaSharePoint = $cfg.CarpetaSharePoint; Traza__Aislado = $(if ($cfg.Aislado -match '^(si|sí|true|1)$') { 'true' } else { 'false' })
                    Agente754__Url = "http://127.0.0.1:$($cfg.Puerto754)"; AgentePozo__Url = "http://127.0.0.1:$($cfg.PuertoPozo)"
                    Datos = (Join-Path $datos 'portal') } }
)

$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:ASPNETCORE_ENVIRONMENT = 'Production'
foreach ($p in $piezas) {
    if (Escucha $p.Puerto) { continue }
    $dir = Join-Path $raiz ('app\' + $p.Nombre)
    foreach ($k in $p.Entorno.Keys) { Set-Item "env:$k" $p.Entorno[$k] }
    $log = Join-Path $registro ($p.Nombre + '.log')
    if (Test-Path $log) { Move-Item $log (Join-Path $registro ($p.Nombre + '_anterior.log')) -Force }
    $proc = Start-Process -FilePath (Join-Path $dir $p.Exe) -WorkingDirectory $dir -WindowStyle Hidden -PassThru `
        -RedirectStandardOutput $log -RedirectStandardError (Join-Path $registro ($p.Nombre + '_errores.log'))
    Anotar "$($p.Nombre) arrancó · PID $($proc.Id) · puerto $($p.Puerto)"
    foreach ($k in $p.Entorno.Keys) { Remove-Item "env:$k" -ErrorAction SilentlyContinue }
}

# Esperar a que el portal responda (máximo 40 s) y abrir la página.
$url = "http://localhost:$($cfg.PuertoPortal)/"
$listo = $false
for ($i = 0; $i -lt 40 -and -not $listo; $i++) {
    try { $null = Invoke-WebRequest $url -UseBasicParsing -TimeoutSec 2; $listo = $true } catch { Start-Sleep -Seconds 1 }
}
if (-not $listo) { Anotar 'el portal no respondió en 40 s (ver datos\registro\portal_errores.log)' }
if (-not $SinNavegador) { Start-Process $url }
if (-not $listo) { exit 1 }
