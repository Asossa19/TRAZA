# TRAZA · huella de las tres bases (filas y suma de control de cada tabla), para demostrar que la mudanza no perdió ni cambió nada.
# Solo lee. Con TRAZA detenido, para que los datos no cambien entre una huella y la otra.
#   En la PC:       .\huella_bases.ps1 -Archivo huella.csv
#   En el servidor: .\huella_bases.ps1 -Sql SERVIDOR\INSTANCIA -Comparar huella.csv
param([string]$Sql = 'localhost', [string[]]$Bases = @('GestorTags', 'GestorCT', 'GestorCP'), [string]$Prefijo = '', [string]$Archivo, [string]$Comparar)
$ErrorActionPreference = 'Stop'
$h = [ordered]@{}
foreach ($b in $Bases) {
    $c = New-Object System.Data.SqlClient.SqlConnection "Server=$Sql;Database=$Prefijo$b;Integrated Security=true;Encrypt=true;TrustServerCertificate=true;Application Name=TRAZA"
    $c.Open(); $k = $c.CreateCommand(); $k.CommandTimeout = 600
    $k.CommandText = "SELECT QUOTENAME(s.name) + '.' + QUOTENAME(t.name) FROM sys.tables t JOIN sys.schemas s ON s.schema_id = t.schema_id WHERE t.is_ms_shipped = 0 ORDER BY 1"
    $l = @(); $r = $k.ExecuteReader(); while ($r.Read()) { $l += $r.GetString(0) }; $r.Close()
    foreach ($t in $l) { $k.CommandText = "SELECT COUNT_BIG(*), ISNULL(CHECKSUM_AGG(BINARY_CHECKSUM(*)), 0) FROM $t"; $r = $k.ExecuteReader(); $null = $r.Read(); $h["$b.$t"] = "$($r.GetInt64(0));$($r.GetInt32(1))"; $r.Close() }
    $c.Close()
}
Write-Host "$($h.Count) tablas leídas de $Sql"
if ($Archivo) { $h.GetEnumerator() | ForEach-Object { "$($_.Key);$($_.Value)" } | Set-Content $Archivo -Encoding UTF8; Write-Host "Huella guardada en $Archivo" }
if ($Comparar) {
    $o = @{}; Get-Content $Comparar -Encoding UTF8 | ForEach-Object { $i = $_.IndexOf(';'); $o[$_.Substring(0, $i)] = $_.Substring($i + 1) }
    $mal = @(@($o.Keys) + @($h.Keys) | Sort-Object -Unique | Where-Object { $o[$_] -ne $h[$_] })
    foreach ($t in $mal) { Write-Host "  DISTINTA  $t   antes: $($o[$t])   ahora: $($h[$t])" -ForegroundColor Red }
    if ($mal.Count) { Write-Host "$($mal.Count) tablas distintas: NO ponga TRAZA en servicio." -ForegroundColor Red; exit 1 }
    Write-Host 'Las tres bases son idénticas.' -ForegroundColor Green
}
