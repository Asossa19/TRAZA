# TRAZA en el servidor

El paquete trae .NET incluido. Requisitos: Windows Server 2019 o posterior, Microsoft Edge, SQL Server 2022 Standard o superior y lo pedido en la ficha técnica (cuenta de servicio, nombre DNS, certificado, permisos).

## 1. Antes de instalar (TI)

- Certificado del nombre DNS en **Equipo local › Personal**, con permiso de lectura de su llave privada para la cuenta de servicio.
- La cuenta de servicio con el derecho **«Iniciar sesión como servicio»**. Sin él, el servicio da el error 1069.
- SPN: `setspn -S HTTP/<nombre DNS> <cuenta de servicio>`.
- Entrada TCP 443 en el firewall del servidor.
- Zona horaria de Costa Rica.

## 2. Instalar

PowerShell como administrador, en esta carpeta:

    .\Instalar-TRAZA.ps1 -Direccion traza.coopelesca.local -Sql SERVIDOR\INSTANCIA -Cuenta COOPELESCA\svc_traza -Datos D:\TRAZA_datos

Crea el servicio `TRAZA` y su configuración, `C:\TRAZA\appsettings.Produccion.json`. Ahí se completan el buzón (`Correo:Buzon`) y la identidad de Microsoft 365 (`Graph`). Todavía no arranca.

## 3. Mudar los datos

1. En la PC del responsable: confirmar que no hay una prueba en curso, **detener TRAZA** y deshabilitar la tarea «TRAZA · Portal 5080». Desde aquí nadie carga datos hasta terminar.
2. Tomar la huella: `.\huella_bases.ps1 -Archivo huella.csv`
3. Respaldar las tres bases con SQL Server: `BACKUP DATABASE GestorTags TO DISK = '...' WITH COPY_ONLY, CHECKSUM` (igual `GestorCT` y `GestorCP`).
4. Restaurarlas en el servidor con los mismos nombres y dar `db_owner` a la cuenta de servicio. Se usa el respaldo de SQL Server, no el portátil, porque conserva intacto el registro de actividad.
5. Copiar `Documents\TRAZA_datos` a la carpeta de datos del servidor, **menos** `estacion`, que es de la Estación de esa PC.
6. Comprobar: `.\huella_bases.ps1 -Sql SERVIDOR\INSTANCIA -Comparar huella.csv` debe decir «Las tres bases son idénticas».

## 4. Revisar y arrancar

Con la cuenta de servicio (los permisos son por cuenta), en `C:\TRAZA`:

    $env:ASPNETCORE_ENVIRONMENT = 'Produccion'
    .\Traza.exe revisar-servidor

Dice qué falta corregir. Con 0 fallas: `Start-Service TRAZA` y luego

    .\Traza.exe revisar-servidor --en-marcha
    .\Traza.exe probar-m365 <correo>

Desde otra PC, abrir `https://<nombre DNS>`: debe entrar sin pedir contraseña.

## 5. Estaciones

Se arma el paquete con la dirección nueva (`armar_paquete.ps1 -TrazaUrl https://<nombre DNS>`) y se instala en cada PC.

## Volver atrás

La PC del responsable conserva sus bases sin cambios. Detener el servicio `TRAZA` del servidor, habilitar de nuevo la tarea «TRAZA · Portal 5080» y arrancarla. Lo que se haya cargado en el servidor desde la mudanza no estará en la PC.

## Actualizar

Descomprimir el paquete nuevo y ejecutar `.\Instalar-TRAZA.ps1` sin parámetros. Conserva configuración y datos, y guarda la versión anterior en `C:\TRAZA_anterior_<fecha>`.
