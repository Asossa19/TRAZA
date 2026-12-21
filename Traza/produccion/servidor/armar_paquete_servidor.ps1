# TRAZA · arma el paquete para el servidor de TI (TRAZA_servidor_<fecha>.zip): la aplicación con .NET incluido, el instalador, la
# configuración de ejemplo y las instrucciones. No incluye datos, contraseñas ni la configuración de esta PC.
# Uso: powershell -ExecutionPolicy Bypass -File Traza\produccion\servidor\armar_paquete_servidor.ps1 [-Salida <carpeta>]
param([string]$Salida = (Join-Path $env:TEMP 'traza_servidor'))
$ErrorActionPreference = 'Stop'
$traza = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$fecha = Get-Date -Format 'yyyy-MM-dd'
$p = Join-Path $Salida 'TRAZA_servidor'
if (Test-Path $p) { Remove-Item $p -Recurse -Force }
New-Item -ItemType Directory -Force $p | Out-Null
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
# EnvironmentName queda escrito en web.config, por si TI elige IIS.
& dotnet publish (Join-Path $traza 'Traza.csproj') -c Release -r win-x64 --self-contained true -p:EnvironmentName=Produccion -o (Join-Path $p 'app') --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'Falló la publicación de TRAZA' }
Get-ChildItem (Join-Path $p 'app') -Recurse -Filter *.pdb | Remove-Item -Force
Remove-Item (Join-Path $p 'app\appsettings.Produccion.json') -Force          # es la de esta PC
if (Test-Path (Join-Path $p 'app\datos')) { Remove-Item (Join-Path $p 'app\datos') -Recurse -Force }
foreach ($f in 'appsettings.servidor.json', 'Instalar-TRAZA.ps1', 'huella_bases.ps1', 'LEEME_SERVIDOR.md') { Copy-Item (Join-Path $PSScriptRoot $f) $p }
$commit = (& git -C $traza rev-parse --short HEAD 2>$null)
Set-Content (Join-Path $p 'version.txt') "$fecha · TRAZA (commit $commit$(if (& git -C $traza status --short -- . 2>$null) { ' + cambios sin commit' }))" -Encoding UTF8
$zip = Join-Path $Salida "TRAZA_servidor_$fecha.zip"
Push-Location $Salida; & "$env:SystemRoot\System32\tar.exe" -a -c -f $zip TRAZA_servidor; Pop-Location
if ($LASTEXITCODE -ne 0) { throw 'No se pudo comprimir el paquete' }
Write-Host ("Paquete listo: {0} ({1:N0} MB)" -f $zip, ((Get-Item $zip).Length / 1MB)) -ForegroundColor Green
