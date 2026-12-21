/* TRAZA · Consulta del registro de actividad (trazabilidad.evento). Solo lectura.
   Uso: abrir en SQL Server Management Studio sobre la base GestorTags, llenar los filtros que hagan falta (NULL = todos) y ejecutar.
   Las horas se guardan en UTC; aquí se muestran en hora de Costa Rica. */
DECLARE @desde  date          = DATEADD(day, -30, CAST(SYSDATETIME() AS date)),
        @hasta  date          = NULL,       -- inclusive; NULL = hasta hoy
        @cuenta nvarchar(100) = NULL,       -- N'asossa'
        @accion varchar(60)   = NULL,       -- 'sensor.editar', o 'sensor.%' para todas las de sensores
        @objeto nvarchar(300) = NULL,       -- número o nombre: N'268', N'%PRESION%'
        @soloProblemas bit    = 0;          -- 1 = solo denegados, rechazados y errores

SELECT e.id, CONVERT(varchar(19), DATEADD(hour, -6, e.cuando), 120) AS fecha, e.nombre, e.cuenta, e.perfil, e.accion, e.tipo, e.objeto, e.objeto_nombre,
       e.resultado, e.mensaje, c.campo, c.antes, c.despues, e.origen, e.equipo, e.ip
FROM trazabilidad.evento e
OUTER APPLY (SELECT campo, antes, despues FROM OPENJSON(CASE WHEN LEFT(e.cambios, 1) = '[' THEN e.cambios END)
             WITH (campo nvarchar(400), antes nvarchar(1000), despues nvarchar(1000))) c
WHERE e.cuando >= DATEADD(hour, 6, CAST(@desde AS datetime2))
  AND (@hasta  IS NULL OR e.cuando < DATEADD(hour, 30, CAST(@hasta AS datetime2)))
  AND (@cuenta IS NULL OR e.cuenta = @cuenta)
  AND (@accion IS NULL OR e.accion LIKE @accion)
  AND (@objeto IS NULL OR e.objeto = @objeto OR e.objeto_nombre LIKE @objeto)
  AND (@soloProblemas = 0 OR e.resultado <> 'correcto')
ORDER BY e.id DESC, c.campo;
