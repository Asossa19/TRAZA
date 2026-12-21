# TRAZA Estación · cambia la dirección de TRAZA (el servidor donde quedan las pruebas) sin reinstalar.
# Acceso: menú Inicio > TRAZA Estación > «Cambiar dirección de TRAZA». También lo ofrece Instalar.cmd si no llega a TRAZA.
# Uso: cambiar_traza.ps1 [-Url https://nombre-del-servidor]   (sin http:// ni https:// se entiende https)
param([string]$Url)
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
$raiz = $PSScriptRoot
$archivo = Join-Path $raiz 'configuracion.txt'
$lineas = @(Get-Content $archivo -Encoding UTF8)
$actual = ($lineas | Where-Object { $_ -match '^\s*TrazaUrl\s*=' } | Select-Object -First 1) -replace '^\s*TrazaUrl\s*=\s*', ''
function Responde([string]$u) {
    try { $null = Invoke-WebRequest "$u/" -UseDefaultCredentials -UseBasicParsing -TimeoutSec 6; return $true }
    catch { return [bool]$_.Exception.Response }     # cualquier respuesta HTTP (incluso «sin permiso») = el servidor se alcanza
}
Write-Host "Dirección actual de TRAZA: $actual" -ForegroundColor Cyan
Write-Host ('  ' + $(if (Responde $actual) { 'responde' } else { 'NO responde desde esta PC' }))
if (-not $Url) { $Url = Read-Host 'Escriba la dirección del servidor de TRAZA que le dio TI (por ejemplo https://nombre-del-servidor), o Enter para no cambiar' }
$Url = $Url.Trim()
if (-not $Url) { Write-Host 'No se cambió nada.'; exit 0 }
if ($Url -notmatch '^https?://') { $Url = "https://$Url" }
$Url = $Url.TrimEnd('/')
if (Responde $Url) { Write-Host "  $Url responde." -ForegroundColor Green }
else {
    Write-Host "  $Url NO responde (¿está en la misma red o en la VPN? ¿está bien escrita?)." -ForegroundColor Yellow
    if ((Read-Host '  ¿Guardarla igual? (s/n)') -notmatch '^[sS]') { Write-Host 'No se cambió nada.'; exit 1 }
}
$hay = $false
$lineas = $lineas | ForEach-Object { if ($_ -match '^\s*TrazaUrl\s*=') { $hay = $true; "TrazaUrl=$Url" } else { $_ } }
if (-not $hay) { $lineas += "TrazaUrl=$Url" }
Set-Content $archivo $lineas -Encoding UTF8
Write-Host "Guardada: $Url" -ForegroundColor Green

# Reiniciar solo el portal (los agentes no usan TRAZA). Si hay una prueba en curso, mejor esperar.
$app = (Join-Path $raiz 'app\portal').TrimEnd('\') + '\'
$portal = Get-CimInstance Win32_Process -Filter "Name = 'TrazaEstacion.Portal.exe'" | Where-Object { $_.ExecutablePath -and $_.ExecutablePath.StartsWith($app, [StringComparison]::OrdinalIgnoreCase) }
if ($portal) {
    if ((Read-Host 'Para usar la dirección nueva hay que reiniciar la Estación (si hay una prueba en curso, espere a que termine). ¿Reiniciar ahora? (s/n)') -notmatch '^[sS]') {
        Write-Host 'Se usará la dirección nueva la próxima vez que arranque la Estación.'; exit 0
    }
    $portal | ForEach-Object { Stop-Process -Id $_.ProcessId -Force }
    Start-Sleep 2
}
$ps = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
$p = Start-Process $ps -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$(Join-Path $raiz 'iniciar.ps1')`"" -WindowStyle Hidden -PassThru
$null = $p.Handle; $p.WaitForExit()
Write-Host $(if ($p.ExitCode -eq 0) { 'TRAZA Estación corriendo con la dirección nueva.' } else { 'La Estación no respondió: revise datos\registro.' })
