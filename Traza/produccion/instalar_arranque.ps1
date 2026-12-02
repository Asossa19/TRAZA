# Crea (o actualiza) las tareas programadas que arrancan TRAZA y la Estación al iniciar sesión en esta PC.
# Así, después de un reinicio de Windows, el portal (5080) y la Estación (5081) quedan levantados solos.
#   - «TRAZA · Portal 5080»:   produccion\arrancar.ps1 (oculto; si el puerto 5080 ya está ocupado, no hace nada).
#   - «TRAZA · Estación 5081»: produccion\arrancar_estacion.ps1 OCULTA, sin ventana, con registro en <datos>\registro (si ya corre, no hace nada).
# Corren con la cuenta de quien inicia sesión (la misma de siempre: la Estación habla con el portal con esa cuenta de Windows),
# sin límite de tiempo, con 1 y 2 minutos de espera para que SQL Server ya esté arriba. No piden contraseña ni administrador.
# Uso:            powershell -ExecutionPolicy Bypass -File Traza\produccion\instalar_arranque.ps1
# Para quitarlas: powershell -ExecutionPolicy Bypass -File Traza\produccion\instalar_arranque.ps1 -Quitar
param([switch]$Quitar)
$ErrorActionPreference = 'Stop'
$carpeta = '\TRAZA\'
$nombres = 'TRAZA · Portal 5080', 'TRAZA · Estación 5081'
if ($Quitar) {
    foreach ($n in $nombres) { Unregister-ScheduledTask -TaskPath $carpeta -TaskName $n -Confirm:$false -ErrorAction SilentlyContinue; Write-Host "Quitada: $n" }
    exit
}
$ps = "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe"
$usuario = "$env:USERDOMAIN\$env:USERNAME"
$principal = New-ScheduledTaskPrincipal -UserId $usuario -LogonType Interactive -RunLevel Limited
$ajustes = New-ScheduledTaskSettingsSet -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -StartWhenAvailable
$tareas = @(
    @{ n = $nombres[0]; espera = 'PT1M'; arg = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$PSScriptRoot\arrancar.ps1`"";
       d = 'Arranca TRAZA (portal de señales y Calibraciones, puerto 5080) al iniciar sesión. Si ya está corriendo, no hace nada.' },
    @{ n = $nombres[1]; espera = 'PT2M'; arg = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$PSScriptRoot\arrancar_estacion.ps1`"";
       d = 'Arranca la Estación de calibración (puerto 5081) oculta, sin ventana, al iniciar sesión, con registro en datos\registro. Si ya está corriendo, no hace nada. Se detiene con Stop-Process sobre el PID del puerto 5081 (nunca durante una prueba).' }
)
foreach ($t in $tareas) {
    $disparo = New-ScheduledTaskTrigger -AtLogOn -User $usuario; $disparo.Delay = $t.espera
    $accion = New-ScheduledTaskAction -Execute $ps -Argument $t.arg -WorkingDirectory $PSScriptRoot
    Register-ScheduledTask -TaskPath $carpeta -TaskName $t.n -Description $t.d -Action $accion -Trigger $disparo -Principal $principal -Settings $ajustes -Force | Out-Null
    Write-Host "Lista: $carpeta$($t.n) (al iniciar sesión $usuario, espera $($t.espera))"
}
