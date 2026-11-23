-- 14 · Etapa 2 del Gestor: columnas y permiso de la tabla Message (textos ON/OFF de los discretos). Solo sys.*.
SELECT o.name AS objeto, c.column_id, c.name AS columna, t.name AS tipo, c.max_length,
       HAS_PERMS_BY_NAME(QUOTENAME(SCHEMA_NAME(o.schema_id)) + '.' + QUOTENAME(o.name), 'OBJECT', 'SELECT') AS puede_leer
FROM sys.objects o
JOIN sys.columns c ON c.object_id = o.object_id
JOIN sys.types t ON t.user_type_id = c.user_type_id
WHERE o.name IN ('Message')
ORDER BY o.name, c.column_id;
