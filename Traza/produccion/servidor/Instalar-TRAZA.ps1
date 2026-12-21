# TRAZA · instala o actualiza TRAZA en el servidor como servicio de Windows. Ejecutar como administrador.
#   Instalar:   .\Instalar-TRAZA.ps1 -Direccion traza.coopelesca.local -Sql SERVIDOR\INSTANCIA -Cuenta COOPELESCA\svc_traza -Datos D:\TRAZA_datos
#   Actualizar: .\Instalar-TRAZA.ps1            (detiene, guarda la versión anterior, copia, arranca; nunca toca la configuración ni los datos)
# Una cuenta administrada de grupo (gMSA) se escribe con $ al final y no pide contraseña.
# La instalación NO arranca TRAZA: primero se mudan las bases (LEEME_SERVIDOR.md).
# -SoloConfigurar: copia y configura sin crear el servicio (para ensayar sin ser administrador).
param([string]$Direccion, [int]$Puerto = 443, [string]$Sql, [string]$Cuenta, [string]$Datos = 'C:\TRAZA_datos', [string]$Destino = 'C:\TRAZA', [switch]$SoloConfigurar)
$ErrorActionPreference = 'Stop'
$admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $admin -and -not $SoloConfigurar) { throw 'Abra PowerShell como administrador.' }
$origen = Join-Path $PSScriptRoot 'app'; $cfg = Join-Path $Destino 'appsettings.Produccion.json'
$servicio = if ($SoloConfigurar) { $null } else { Get-Service TRAZA -ErrorAction SilentlyContinue }
$nueva = -not (Test-Path $cfg)
if ($nueva) {
    if ($Direccion -notmatch '^[A-Za-z0-9.-]+$') { throw 'Falta -Direccion: el nombre DNS, sin https:// (por ejemplo traza.coopelesca.local).' }
    if (-not $Sql) { throw 'Falta -Sql: el servidor o la instancia de SQL Server.' }
}
if (-not $servicio -and -not $SoloConfigurar -and -not $Cuenta) { throw 'Falta -Cuenta: la cuenta de servicio (DOMINIO\cuenta).' }
$cred = if (-not $servicio -and -not $SoloConfigurar -and -not $Cuenta.EndsWith('$')) { Get-Credential -UserName $Cuenta -Message 'Contraseña de la cuenta de servicio de TRAZA' }

$corria = $servicio -and $servicio.Status -eq 'Running'
if ($corria) { Stop-Service TRAZA; $servicio.WaitForStatus('Stopped', '00:01:30') }
if (Test-Path (Join-Path $Destino 'Traza.exe')) {
    $ant = "${Destino}_anterior_$(Get-Date -Format yyyyMMdd_HHmmss)"
    robocopy $Destino $ant /E /XD (Join-Path $Destino 'datos') /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { throw 'No se pudo guardar la versión anterior; no se cambió nada.' }
    Write-Host "Versión anterior guardada en $ant"
}
robocopy $origen $Destino /E /XF appsettings.Produccion.json /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { throw "No se pudo copiar la aplicación a $Destino" }
New-Item -ItemType Directory -Force $Datos, (Join-Path $Destino 'datos') | Out-Null

if ($nueva) {
    $t = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'appsettings.servidor.json'))
    $t = $t.Replace('<:PUERTO>', $(if ($Puerto -eq 443) { '' } else { ":$Puerto" })).Replace('<PUERTO>', "$Puerto").Replace('<DIRECCION>', $Direccion).Replace('<SQL>', $Sql.Replace('\', '\\')).Replace('<DATOS>', $Datos.Replace('\', '/').TrimEnd('/'))
    $null = $t | ConvertFrom-Json
    [IO.File]::WriteAllText($cfg, $t, (New-Object Text.UTF8Encoding $false))
    Write-Host "Configuración creada: $cfg"
} else { Write-Host "Se conserva la configuración: $cfg" }
if ($SoloConfigurar) { Write-Host 'Solo se copió y configuró; no se creó el servicio.'; exit 0 }

if (-not $servicio) {
    foreach ($x in @(@($Destino, '(OI)(CI)RX'), @((Join-Path $Destino 'datos'), '(OI)(CI)M'), @($Datos, '(OI)(CI)M'))) {
        icacls $x[0] /grant "${Cuenta}:$($x[1])" /Q | Out-Null; if ($LASTEXITCODE -ne 0) { throw "No se pudo dar permiso a $Cuenta en $($x[0])" }
    }
    $exe = '"' + (Join-Path $Destino 'Traza.exe') + '"'
    if ($cred) { New-Service -Name TRAZA -BinaryPathName $exe -DisplayName 'TRAZA' -Description 'Portal de señales y verificaciones de Generación' -StartupType Automatic -Credential $cred | Out-Null }
    else {
        New-Service -Name TRAZA -BinaryPathName $exe -DisplayName 'TRAZA' -Description 'Portal de señales y verificaciones de Generación' -StartupType Automatic | Out-Null
        sc.exe config TRAZA obj= $Cuenta | Out-Null; if ($LASTEXITCODE -ne 0) { throw "No se pudo asignar la cuenta $Cuenta al servicio" }
    }
    sc.exe config TRAZA start= delayed-auto | Out-Null
    sc.exe failure TRAZA reset= 86400 actions= restart/60000/restart/60000/restart/300000 | Out-Null
}
New-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Services\TRAZA' -Name Environment -PropertyType MultiString -Value @('ASPNETCORE_ENVIRONMENT=Produccion') -Force | Out-Null
if ($corria) { Start-Service TRAZA; Write-Host 'TRAZA actualizado y en marcha.' -ForegroundColor Green }
else { Write-Host 'TRAZA instalado, sin arrancar. Siga con el paso 3 de LEEME_SERVIDOR.md.' -ForegroundColor Green }
