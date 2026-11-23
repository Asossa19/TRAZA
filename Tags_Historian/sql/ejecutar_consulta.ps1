# Ejecutor de consultas SOLO LECTURA contra HISTORIAN03 (base Runtime).
# Usa System.Data.SqlClient (incluido en Windows PowerShell 5.1), autenticación de Windows.
# Rechaza cualquier script que contenga instrucciones de escritura o ejecución.
#
# Uso:  powershell -File sql\ejecutar_consulta.ps1 -Script sql\01_verificar_permisos.sql -Salida datos_sql\01_permisos
param(
    [Parameter(Mandatory)] [string]$Script,
    [Parameter(Mandatory)] [string]$Salida,          # ruta base sin extensión; se agrega .csv (o _rN.csv si hay varios resultados)
    [string]$Servidor = 'HISTORIAN03',
    [string]$Base = 'Runtime',
    [int]$TimeoutSeg = 60
)
$ErrorActionPreference = 'Stop'

$sql = Get-Content -Raw -Encoding UTF8 $Script

# --- Guardia de solo lectura: se revisa el texto sin comentarios ni literales ---
$limpio = $sql -replace '(?s)/\*.*?\*/', ' ' -replace '--[^\r\n]*', ' ' -replace "'([^']|'')*'", "''"
$prohibido = '\b(INSERT|UPDATE|DELETE|MERGE|TRUNCATE|CREATE|ALTER|DROP|GRANT|REVOKE|DENY|EXEC|EXECUTE|DBCC|BACKUP|RESTORE|KILL|SHUTDOWN|INTO|OPENROWSET|OPENQUERY|RECONFIGURE)\b|\b(sp_|xp_|ww_|aa)\w*\s*\(?|#\w'   # ww_: procedimientos de Historian que se ejecutan sin EXEC al inicio del lote
$hallazgos = [regex]::Matches($limpio, $prohibido, 'IgnoreCase') | ForEach-Object { $_.Value.Trim() } | Select-Object -Unique
if ($hallazgos) { throw "Script rechazado (no es de solo lectura). Palabras encontradas: $($hallazgos -join ', ')" }

$cadena = "Server=$Servidor;Database=$Base;Integrated Security=SSPI;ApplicationIntent=ReadOnly;Connect Timeout=10;Application Name=Tags_Historian_SoloLectura"
$cn = New-Object System.Data.SqlClient.SqlConnection $cadena
try {
    $cn.Open()
    $cmd = $cn.CreateCommand()
    $cmd.CommandText = $sql
    $cmd.CommandTimeout = $TimeoutSeg
    $rd = $cmd.ExecuteReader()
    $tablas = @()
    while (-not $rd.IsClosed) {
        $dt = New-Object System.Data.DataTable
        $dt.Load($rd)   # Load avanza al siguiente resultado y cierra el lector tras el último
        if ($dt.Columns.Count) { $tablas += ,$dt }
    }

    $i = 0
    foreach ($dt in $tablas) {
        $i++
        $archivo = if ($tablas.Count -gt 1) { "${Salida}_r$i.csv" } else { "$Salida.csv" }
        $dt | Select-Object ($dt.Columns | ForEach-Object ColumnName) | Export-Csv -NoTypeInformation -Encoding UTF8 $archivo
        "--- Resultado $i ($($dt.Rows.Count) filas) -> $archivo"
        $dt | Format-Table -AutoSize | Out-String -Width 250
    }
}
finally { $cn.Dispose() }
