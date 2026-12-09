# Crea (o actualiza) las tareas programadas que arrancan la Estación de PRESIÓN al iniciar sesión en esta PC:
#   - «TRAZA · Estación presión 5082»: arrancar_estacion_presion.ps1 -Que portal (oculto; si el 5082 ya está ocupado, no hace nada).
#   - «TRAZA · Agente 754 5091»:       arrancar_estacion_presion.ps1 -Que agente (oculto; si el 5091 ya está ocupado, no hace nada).
# Mismo esquema que instalar_arranque.ps1 (TRAZA 5080 y Estación de temperatura 5081, que este script NO toca):
# cuenta de quien inicia sesión (el portal habla con TRAZA con esa cuenta de Windows), sin límite de tiempo, 2 y 3 minutos de espera
# para que TRAZA ya esté arriba. No piden contraseña ni administrador.
# Uso:            powershell -ExecutionPolicy Bypass -File Traza\produccion\instalar_arranque_presion.ps1
# Para quitarlas: powershell -ExecutionPolicy Bypass -File Traza\produccion\instalar_arranque_presion.ps1 -Quitar
param([switch]$Quitar)
$ErrorActionPreference = 'Stop'
$carpeta = '\TRAZA\'
$nombres = 'TRAZA · Estación presión 5082', 'TRAZA · Agente 754 5091'
if ($Quitar) {
    foreach ($n in $nombres) { Unregister-ScheduledTask -TaskPath $carpeta -TaskName $n -Confirm:$false -ErrorAction SilentlyContinue; Write-Host "Quitada: $n" }
    exit
}
$ps = "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe"
$usuario = "$env:USERDOMAIN\$env:USERNAME"
$principal = New-ScheduledTaskPrincipal -UserId $usuario -LogonType Interactive -RunLevel Limited
$ajustes = New-ScheduledTaskSettingsSet -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -StartWhenAvailable
$script = Join-Path $PSScriptRoot 'arrancar_estacion_presion.ps1'
$tareas = @(
    @{ n = $nombres[0]; espera = 'PT2M'; arg = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$script`" -Que portal";
       d = 'Arranca la Estación de presión (portal TRAZA Estación, puerto 5082) oculta al iniciar sesión, con registro en datos\registro. Si ya está corriendo, no hace nada. Se detiene con detener.ps1 -Que presion (nunca durante una prueba).' },
    @{ n = $nombres[1]; espera = 'PT3M'; arg = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$script`" -Que agente";
       d = 'Arranca el agente del Fluke 754 (32 bits, 127.0.0.1:5091) oculto al iniciar sesión. Solo abre el puerto COM cuando la Estación se lo pide. Si ya está corriendo, no hace nada.' }
)
foreach ($t in $tareas) {
    $disparo = New-ScheduledTaskTrigger -AtLogOn -User $usuario; $disparo.Delay = $t.espera
    $accion = New-ScheduledTaskAction -Execute $ps -Argument $t.arg -WorkingDirectory $PSScriptRoot
    Register-ScheduledTask -TaskPath $carpeta -TaskName $t.n -Description $t.d -Action $accion -Trigger $disparo -Principal $principal -Settings $ajustes -Force | Out-Null
    Write-Host "Lista: $carpeta$($t.n) (al iniciar sesión $usuario, espera $($t.espera))"
}
