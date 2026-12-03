# Instala el controlador de Windows de la impresora de etiquetas Brady M511 (para "Imprimir etiqueta" en la Estación).
# Se ejecuta UNA vez por PC, con la impresora DESCONECTADA. Pide permiso de administrador (UAC).
#
# Uso:
#   powershell -ExecutionPolicy Bypass -File instalar_impresora.ps1                 -> descarga el controlador oficial de Brady
#   powershell -ExecutionPolicy Bypass -File instalar_impresora.ps1 -Origen <ruta>  -> usa un .zip ya descargado o una carpeta con BradyM511.INF
#   ... -SoloVerificar                                                              -> descarga y verifica la firma, sin instalar
#
# Qué hace:
#   1. Si el controlador "M511" ya está instalado, no hace nada.
#   2. Descarga M511_Printer_Driver.zip del sitio de Brady (o usa -Origen) y lo descomprime en %TEMP%.
#   3. Verifica que el catálogo del controlador (bradym511.cat) tenga firma digital válida de Brady Corporation. Si no, se detiene.
#   4. Lo instala con la herramienta de Windows (pnputil), sin el asistente de Brady (no pide registro ni recolecta datos).
#   5. Al conectar la impresora por USB, Windows crea la impresora "M511" y reconoce el tamaño del cartucho.
#
# Página oficial de descarga (por si el enlace directo cambia):
#   https://www.bradyid.com/downloads?id=7d557348-39f0-4823-92fb-e4f59ac83233  (M511 Printer Driver, versión 5.3.22.10)
param(
    [string]$Origen = '',
    [string]$Url = 'https://d37iyw84027v1q.cloudfront.net/Common/M511_Printer_Driver.zip',
    [switch]$SoloVerificar
)
$ErrorActionPreference = 'Stop'

function Salir([string]$msg, [int]$codigo = 0) {
    if ($codigo -eq 0) { Write-Host $msg -ForegroundColor Green } else { Write-Host $msg -ForegroundColor Red }
    exit $codigo
}

if (-not $SoloVerificar -and (Get-PrinterDriver -Name 'M511' -ErrorAction SilentlyContinue)) {
    Salir 'El controlador de la Brady M511 ya está instalado en esta PC. Conecte la impresora por USB y enciéndala.'
}

$trabajo = Join-Path $env:TEMP ('TRAZA_M511_' + (Get-Date -Format 'yyyyMMdd_HHmmss'))
New-Item -ItemType Directory -Force $trabajo | Out-Null

# 1. Origen del controlador
if ($Origen -and (Test-Path $Origen -PathType Container)) {
    $carpeta = $Origen
} else {
    $zip = $Origen
    if (-not $zip) {
        $zip = Join-Path $trabajo 'M511_Printer_Driver.zip'
        Write-Host "Descargando el controlador oficial de Brady (unos 130 MB)..."
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        $ProgressPreference = 'SilentlyContinue'
        Invoke-WebRequest -Uri $Url -OutFile $zip -UseBasicParsing
    }
    if (-not (Test-Path $zip)) { Salir "No se encuentra el archivo $zip." 1 }
    $carpeta = Join-Path $trabajo 'controlador'
    Expand-Archive -Path $zip -DestinationPath $carpeta -Force
}

# El paquete de Brady trae el instalador (.exe) y un .zip con el INF: se usa el INF.
$inf = Get-ChildItem $carpeta -Recurse -Filter 'BradyM511.INF' -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $inf) {
    $zipInf = Get-ChildItem $carpeta -Recurse -Filter 'Brady_M511_INF_*.zip' | Select-Object -First 1
    if (-not $zipInf) { Salir 'El paquete no trae el controlador INF de la M511 (Brady_M511_INF_*.zip / BradyM511.INF).' 1 }
    $dInf = Join-Path $trabajo 'inf'
    Expand-Archive -Path $zipInf.FullName -DestinationPath $dInf -Force
    $inf = Get-ChildItem $dInf -Recurse -Filter 'BradyM511.INF' | Select-Object -First 1
    if (-not $inf) { Salir 'No se encontró BradyM511.INF dentro del paquete.' 1 }
}

# 2. Verificar la firma digital del catálogo (debe ser de Brady Corporation)
$cat = Get-ChildItem $inf.DirectoryName -Filter '*.cat' | Select-Object -First 1
if (-not $cat) { Salir 'El controlador no trae su catálogo firmado (.cat): no se instala.' 1 }
$firma = Get-AuthenticodeSignature $cat.FullName
if ($firma.Status -ne 'Valid' -or $firma.SignerCertificate.Subject -notmatch 'O="?Brady Corporation') {
    Salir "La firma del controlador no es válida o no es de Brady Corporation ($($firma.Status); $($firma.SignerCertificate.Subject)). No se instala." 1
}
$version = (Select-String -Path $inf.FullName -Pattern '^\s*DriverVer\s*=\s*(.+)$' | Select-Object -First 1).Matches.Groups[1].Value
Write-Host "Controlador verificado: firmado por Brady Corporation; versión $version."
if ($SoloVerificar) { Remove-Item $trabajo -Recurse -Force -ErrorAction SilentlyContinue; Salir "Solo verificación: el controlador es válido; no se instaló nada." }

# 3. Instalar con pnputil (requiere administrador: Windows muestra el aviso de UAC)
$log = Join-Path $trabajo 'pnputil.log'
$p = Start-Process -FilePath 'cmd.exe' -ArgumentList "/c pnputil /add-driver `"$($inf.FullName)`" /install > `"$log`" 2>&1" -Verb RunAs -Wait -PassThru
if (Test-Path $log) { Get-Content $log | ForEach-Object { Write-Host "  $_" } }
if ($p.ExitCode -ne 0 -and $p.ExitCode -ne 3010) { Salir "pnputil terminó con código $($p.ExitCode): el controlador no se instaló." 1 }

Remove-Item $trabajo -Recurse -Force -ErrorAction SilentlyContinue   # el controlador ya quedó copiado en el almacén de Windows
Write-Host ''
Salir 'Listo. Conecte la Brady M511 por USB y enciéndala: Windows crea la impresora "M511". En la Estación, use "Imprimir etiqueta" en el informe de la prueba.'
