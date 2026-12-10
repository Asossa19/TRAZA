# TRAZA en la red de la oficina, TEMPORAL (hasta que TI tenga el servidor propio; ver FICHA_TECNICA_TI.md).
# Permite que las Estaciones de las laptops de los técnicos lleguen a TRAZA (puerto 5080) en esta PC.
#
#   traza_en_red.ps1                 -> ESTADO: direcciones de esta PC, si TRAZA escucha en la red, regla del firewall.
#                                       No cambia nada y no necesita administrador.
#   traza_en_red.ps1 -Abrir          -> 1) TRAZA escucha en todas las tarjetas (publicar\appsettings.Produccion.json: Urls = http://*:5080;
#                                          se guarda una copia), 2) regla de entrada «TRAZA 5080 (temporal)» en el firewall de Windows,
#                                          solo para Traza.exe y solo desde la red local, la VPN y la red interna (10/8, 172.16/12),
#                                       3) reinicia TRAZA con su tarea programada y 4) muestra la dirección para las laptops.
#   traza_en_red.ps1 -Cerrar         -> vuelve atrás: TRAZA solo en esta PC (localhost), quita la regla y reinicia TRAZA.
# -Abrir y -Cerrar piden permiso de administrador (UAC) y confirmación, porque REINICIAN TRAZA de producción (unos 20 s).
# Las laptops entran por IP (no por el nombre de la PC): TRAZA corre con la cuenta del usuario y por nombre Windows intentaría
# Kerberos, que fallaría; por IP usa NTLM con la cuenta de cada técnico.
param([switch]$Abrir, [switch]$Cerrar, [switch]$SinConfirmar,
      [string]$Carpeta = 'C:\Users\asossa\Documents\TRAZA\Traza\publicar')
$ErrorActionPreference = 'Stop'
$regla = 'TRAZA 5080 (temporal)'
$cfg = Join-Path $Carpeta 'appsettings.Produccion.json'
$exe = Join-Path $Carpeta 'Traza.exe'
$detener = Join-Path (Split-Path $Carpeta -Parent) 'produccion\detener.ps1'

function Direcciones {
    Get-NetIPAddress -AddressFamily IPv4 -ErrorAction SilentlyContinue |
        Where-Object { $_.IPAddress -notlike '127.*' -and $_.IPAddress -notlike '169.254.*' -and $_.InterfaceAlias -notlike 'VMware*' -and $_.InterfaceAlias -notlike 'vEthernet*' } |
        ForEach-Object { $a = Get-NetAdapter -InterfaceIndex $_.InterfaceIndex -ErrorAction SilentlyContinue
            [pscustomobject]@{ Tarjeta = $_.InterfaceAlias; Tipo = $(if ($a.InterfaceDescription -match 'Fortinet|VPN') { 'VPN' } elseif ($a.InterfaceDescription -match 'Wi-?Fi|Wireless|802\.11') { 'Wi-Fi' } else { 'Cable' }); IP = $_.IPAddress } }
}
function Estado {
    Write-Host 'Direcciones de esta PC (la de las laptops es la que esté en la misma red que ellas):' -ForegroundColor Cyan
    Direcciones | ForEach-Object { Write-Host ("  {0,-6} {1,-16} http://{1}:5080   ({2})" -f $_.Tipo, $_.IP, $_.Tarjeta) }
    $esc = Get-NetTCPConnection -State Listen -LocalPort 5080 -ErrorAction SilentlyContinue
    $red = $esc | Where-Object { $_.LocalAddress -notin '127.0.0.1', '::1' }
    Write-Host ''
    Write-Host ("TRAZA 5080: {0}" -f $(if (-not $esc) { 'NO está corriendo' } elseif ($red) { 'escucha en la RED (' + (($red.LocalAddress | Select-Object -Unique) -join ', ') + ')' } else { 'solo en esta PC (localhost)' }))
    $r = Get-NetFirewallRule -DisplayName $regla -ErrorAction SilentlyContinue
    Write-Host ("Firewall: {0}" -f $(if ($r) { "regla «$regla» " + $(if ($r.Enabled -eq 'True') { 'activa' } else { 'desactivada' }) } else { 'sin regla para TRAZA (entrada bloqueada)' }))
    $u = (Get-Content $cfg -Raw -Encoding UTF8 | ConvertFrom-Json).Urls
    Write-Host "Configuración (Urls): $u"
}

if (-not $Abrir -and -not $Cerrar) { Estado; exit 0 }

# Lo que sigue necesita administrador: se vuelve a lanzar con UAC si hace falta.
$esAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $esAdmin) {
    $arg = "-NoProfile -ExecutionPolicy Bypass -NoExit -File `"$PSCommandPath`" $(if ($Abrir) { '-Abrir' } else { '-Cerrar' }) -Carpeta `"$Carpeta`""
    Start-Process powershell -Verb RunAs -ArgumentList $arg
    Write-Host 'Se abrió una ventana de administrador para continuar.'
    exit 0
}
if (-not $SinConfirmar) {
    $q = if ($Abrir) { 'Esto REINICIA TRAZA de producción (unos 20 s) y la deja escuchando en la red. Escriba ABRIR para seguir' } else { 'Esto REINICIA TRAZA de producción (unos 20 s) y la deja solo para esta PC. Escriba CERRAR para seguir' }
    if ((Read-Host $q) -ne $(if ($Abrir) { 'ABRIR' } else { 'CERRAR' })) { Write-Host 'No se cambió nada.'; exit 1 }
}

# 1) Urls en la configuración publicada (copia de respaldo la primera vez).
$respaldo = "$cfg.antes_en_red"
if (-not (Test-Path $respaldo)) { Copy-Item $cfg $respaldo }
$texto = Get-Content $cfg -Raw -Encoding UTF8
$nueva = if ($Abrir) { 'http://*:5080' } else { 'http://localhost:5080' }
$texto = [regex]::Replace($texto, '("Urls"\s*:\s*")[^"]*(")', "`${1}$nueva`${2}")
[IO.File]::WriteAllText($cfg, $texto, (New-Object Text.UTF8Encoding($false)))
Write-Host "Urls = $nueva"

# 2) Firewall.
Get-NetFirewallRule -DisplayName $regla -ErrorAction SilentlyContinue | Remove-NetFirewallRule
if ($Abrir) {
    New-NetFirewallRule -DisplayName $regla -Description 'TRAZA de producción para las Estaciones de las laptops (temporal). Quitar con traza_en_red.ps1 -Cerrar.' `
        -Direction Inbound -Action Allow -Protocol TCP -LocalPort 5080 -Program $exe -Profile Any `
        -RemoteAddress LocalSubnet, '10.0.0.0/8', '172.16.0.0/12', '192.168.0.0/16' | Out-Null
    Write-Host "Firewall: regla «$regla» creada (solo Traza.exe, TCP 5080, redes internas)."
} else { Write-Host 'Firewall: regla quitada.' }

# 3) Reiniciar TRAZA con su tarea (como siempre: nunca con arrancar.ps1 desde la sesión).
& powershell -NoProfile -ExecutionPolicy Bypass -File $detener -Que traza
Start-ScheduledTask -TaskPath '\TRAZA\' -TaskName 'TRAZA · Portal 5080'
$ok = $false
for ($i = 0; $i -lt 60 -and -not $ok; $i++) { Start-Sleep 1; $ok = [bool](Get-NetTCPConnection -State Listen -LocalPort 5080 -ErrorAction SilentlyContinue) }
Write-Host $(if ($ok) { 'TRAZA arrancó.' } else { 'TRAZA NO arrancó en 60 s: revise publicar\datos\consola_errores.log' }) -ForegroundColor $(if ($ok) { 'Green' } else { 'Red' })
Write-Host ''
Estado
