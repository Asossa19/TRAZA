# TRAZA Estación · arma el paquete para las PC de los técnicos (TrazaEstacion_<fecha>.zip).
# Publica las tres piezas AUTOCONTENIDAS (.NET incluido: la PC no necesita instalar nada), agrega la librería del 754
# (dpclnk3.dll, de DPCTrack2 en esta PC) y los controladores firmados del almacén de Windows de esta PC (Fluke 754, FTDI del
# pozo, Brady M511), y comprime. Las PC usan «Puerto = auto»: el COM se busca por el cable (PuertosUsb.cs).
# Uso: powershell -ExecutionPolicy Bypass -File TrazaEstacion\Paquete\armar_paquete.ps1 -TrazaUrl https://<servidor> [-Salida <carpeta>]
param(
    [string]$Salida = (Join-Path $env:TEMP 'TrazaEstacion_paquete'),
    [Parameter(Mandatory)][ValidatePattern('^https?://[^/\s]+/?$')][string]$TrazaUrl     # la dirección del servidor de TRAZA
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent          # ...\TrazaEstacion
$fecha = Get-Date -Format 'yyyy-MM-dd'
$p = Join-Path $Salida 'TrazaEstacion'
if (Test-Path $Salida) { Remove-Item $Salida -Recurse -Force }
New-Item -ItemType Directory -Force (Join-Path $p 'app'), (Join-Path $p 'instalador'), (Join-Path $p 'controladores') | Out-Null
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'

foreach ($x in @(@{ Proy = 'Portal'; Rid = 'win-x64'; Dir = 'portal' }, @{ Proy = 'AgentePozo'; Rid = 'win-x64'; Dir = 'agente-pozo' }, @{ Proy = 'Agente754'; Rid = 'win-x86'; Dir = 'agente-754' })) {
    Write-Host "Publicando $($x.Proy) ($($x.Rid))…"
    & dotnet publish (Join-Path $repo $x.Proy) -c Release -r $x.Rid --self-contained true -o (Join-Path $p "app\$($x.Dir)") --nologo -v q
    if ($LASTEXITCODE -ne 0) { throw "Falló la publicación de $($x.Proy)" }
}
Get-ChildItem (Join-Path $p 'app') -Recurse -Include *.pdb, web.config | Remove-Item -Force
New-Item -ItemType Directory -Force (Join-Path $p 'app\agente-754\fluke') | Out-Null
Copy-Item 'C:\Program Files (x86)\Fluke\DPCTrack21\dpclnk3.dll' (Join-Path $p 'app\agente-754\fluke')

$almacen = Join-Path $env:SystemRoot 'System32\DriverStore\FileRepository'
foreach ($c in @(@{ F = 'fluke-753_754-usb.inf_amd64_*'; D = 'fluke-754' }, @{ F = 'ftdibus.inf_amd64_*'; D = 'ftdi-bus' }, @{ F = 'ftdiport.inf_amd64_*'; D = 'ftdi-puerto' }, @{ F = 'bradym511.inf_amd64_*'; D = 'brady-m511' })) {
    $o = Get-ChildItem $almacen -Directory -Filter $c.F | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $o) { throw "No está el controlador $($c.F) en esta PC" }
    Copy-Item $o.FullName (Join-Path $p "controladores\$($c.D)") -Recurse
}
Get-ChildItem (Join-Path $p 'controladores') -Recurse -Filter *.PNF | Remove-Item -Force
$malas = Get-AuthenticodeSignature (Join-Path $p 'controladores\*\*.cat') | Where-Object Status -ne 'Valid'
if ($malas) { throw "Catálogo de controlador sin firma válida: $($malas.Path -join ', ')" }

Copy-Item (Join-Path $PSScriptRoot 'Instalar.cmd'), (Join-Path $PSScriptRoot 'Instalar controladores (TI).cmd'), (Join-Path $PSScriptRoot 'LEEME.txt') $p
Copy-Item (Join-Path $PSScriptRoot 'instalador\*') (Join-Path $p 'instalador')
(Get-Content (Join-Path $p 'instalador\configuracion.txt') -Encoding UTF8) -replace '^TrazaUrl=.*', "TrazaUrl=$($TrazaUrl.TrimEnd('/'))" | Set-Content (Join-Path $p 'instalador\configuracion.txt') -Encoding UTF8
$commit = (& git -C $repo rev-parse --short HEAD 2>$null)
Set-Content (Join-Path $p 'instalador\version.txt') "$fecha · TRAZA Estación (commit $commit$(if (& git -C $repo status --short -- . 2>$null) { ' + cambios sin commit' }))" -Encoding UTF8

$zip = Join-Path $Salida "TrazaEstacion_$fecha.zip"
Push-Location $Salida; & "$env:SystemRoot\System32\tar.exe" -a -c -f $zip TrazaEstacion; Pop-Location
Write-Host ("Paquete listo: {0} ({1:N0} MB)" -f $zip, ((Get-Item $zip).Length / 1MB)) -ForegroundColor Green
