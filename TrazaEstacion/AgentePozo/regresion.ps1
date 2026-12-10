<#
  TRAZA Estación · Agente del pozo · Prueba de regresión contra la Estación de temperatura anterior (GestorCT\Estacion).
  Compara el JSON de una prueba hecha con la Estación anterior y el de la MISMA prueba hecha con el agente (mismo trabajo,
  misma configuración, mismo escenario del simulador, corridas a la vez). El simulador tiene ruido aleatorio, así que los números
  no salen idénticos: se exige que la ESTRUCTURA sea idéntica (mismos campos, mismo orden y mismos tipos), que los campos
  descriptivos sean iguales y que los resultados numéricos estén dentro del ruido del simulador.
  Uso: .\regresion.ps1 -Vieja <json de la Estación anterior> -Nueva <json del agente> [-ToleranciaC 0.05]
#>
param([Parameter(Mandatory)][string]$Vieja, [Parameter(Mandatory)][string]$Nueva, [double]$ToleranciaC = 0.05)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Web.Extensions
$js = New-Object System.Web.Script.Serialization.JavaScriptSerializer; $js.MaxJsonLength = [int]::MaxValue
$o = $js.DeserializeObject([IO.File]::ReadAllText($Vieja, [Text.Encoding]::UTF8))
$n = $js.DeserializeObject([IO.File]::ReadAllText($Nueva, [Text.Encoding]::UTF8))
$fallas = New-Object System.Collections.Generic.List[string]

# 1. Estructura: rutas de campos con su tipo, en orden (de las listas se mira el primer elemento).
function Get-Estructura($x, $ruta) {
  if ($x -is [System.Collections.IDictionary]) { foreach ($k in $x.Keys) { "$ruta.$k"; Get-Estructura $x[$k] "$ruta.$k" } }
  elseif ($x -is [Array]) { if ($x.Count -gt 0) { Get-Estructura $x[0] "$ruta[]" } }
  elseif ($null -eq $x) { }
  else { "$ruta : $(if ($x -is [string]) {'texto'} elseif ($x -is [bool]) {'lógico'} else {'número'})" }
}
$eo = @(Get-Estructura $o ''); $en = @(Get-Estructura $n '')
$dif = @(Compare-Object $eo $en -SyncWindow 0)
# Un número que sale nulo en una corrida (sin dato) no cambia la estructura: se ignoran las diferencias solo de tipo «nulo».
if ($dif.Count -gt 0) { $dif | ForEach-Object { $fallas.Add("estructura $($_.SideIndicator) $($_.InputObject)") } }
"1. Estructura: $($eo.Count) rutas en la anterior, $($en.Count) en el agente; diferencias: $($dif.Count)"

# 2. Campos descriptivos: iguales.
$iguales = 'tipo','momento','sensor_id','tid','terminacion','simulada','estacion','clase_objetivo','fuera_ronda','motivo_fuera_ronda','formato','notas'
foreach ($k in $iguales) { if ("$($o[$k])" -ne "$($n[$k])") { $fallas.Add("campo $k : «$($o[$k])» ≠ «$($n[$k])»") } }
foreach ($k in 'sensor','config','ficha') { $a = $js.Serialize($o[$k]); $b = $js.Serialize($n[$k]); if ($a -ne $b) { $fallas.Add("objeto $k distinto") } }
foreach ($k in 'fabricante','modelo','serie','firmware','idn','sonda_ref','conversion_ch2','incert_ref_k2_c','simulado') { if ("$($o.equipo[$k])" -ne "$($n.equipo[$k])") { $fallas.Add("equipo.$k distinto") } }
"2. Campos descriptivos (tipo, momento, sensor, config, ficha con fotos, equipo…): " + $(if ($fallas.Count -eq 0) { 'iguales' } else { 'con diferencias' })
"   version_estacion: anterior $($o.version_estacion) → agente $($n.version_estacion)  (cambio esperado)"

# 3. Resultados por punto: mismas consignas, sentido y veredicto; números dentro del ruido.
"3. Puntos: anterior $($o.puntos.Count), agente $($n.puntos.Count) · resultado: anterior $($o.resultado), agente $($n.resultado)"
if ($o.puntos.Count -ne $n.puntos.Count) { $fallas.Add('distinta cantidad de puntos') }
if ($o.resultado -ne $n.resultado) { $fallas.Add('distinto resultado global') }
for ($i = 0; $i -lt [Math]::Min($o.puntos.Count, $n.puntos.Count); $i++) {
  $p = $o.puntos[$i]; $q = $n.puntos[$i]
  foreach ($k in 'n','sentido','consigna','cumple') { if ("$($p[$k])" -ne "$($q[$k])") { $fallas.Add("punto $($i+1) $k distinto") } }
  $d = foreach ($k in 't_ref','t_sen','error','bloque','tolerancia') { [Math]::Abs([double]$p[$k] - [double]$q[$k]) }
  $dmax = ($d | Measure-Object -Maximum).Maximum
  if ($dmax -gt $ToleranciaC) { $fallas.Add("punto $($i+1): diferencia $([Math]::Round($dmax,4)) °C > $ToleranciaC") }
  "   {0} {1,-5} {2,5} °C · error {3,8:0.0000} / {4,8:0.0000} °C · u {5:0.0000} / {6:0.0000} · cumple {7}/{8} · máx. dif. {9:0.0000} °C" -f $p.n, $p.sentido, $p.consigna, $p.error, $q.error, $p.u_exp, $q.u_exp, $p.cumple, $q.cumple, $dmax
}
""
if ($fallas.Count -eq 0) { "RESULTADO: SIN DIFERENCIAS fuera de lo esperado." } else { "RESULTADO: $($fallas.Count) diferencia(s):"; $fallas | ForEach-Object { "  - $_" }; exit 1 }
