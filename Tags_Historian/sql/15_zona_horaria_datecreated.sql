-- 15 · Etapa 2 del Gestor: ¿en qué hora guarda el Historian la fecha de creación de los tags? Solo sys.* y funciones de fecha.
-- R1: hora local y UTC del servidor.
SELECT SYSDATETIME() AS hora_local, SYSUTCDATETIME() AS hora_utc, DATEDIFF(minute, SYSUTCDATETIME(), SYSDATETIME()) AS diferencia_min;
-- R2: valor por defecto de las columnas DateCreated de las tablas de tags (GETDATE = hora local, GETUTCDATE = UTC).
SELECT OBJECT_NAME(d.parent_object_id) AS tabla, c.name AS columna, d.definition
FROM sys.default_constraints d JOIN sys.columns c ON c.object_id = d.parent_object_id AND c.column_id = d.parent_column_id
WHERE c.name IN ('DateCreated', 'CreatedDate');
