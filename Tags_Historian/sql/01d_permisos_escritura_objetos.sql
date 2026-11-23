-- 01d · Objetos sobre los que el usuario aún tiene permisos de escritura o ejecución (solo lectura, liviana).
-- Si no devuelve filas, el usuario no puede modificar ni ejecutar nada en Runtime.
SET NOCOUNT ON;
SELECT o.name AS objeto, o.type_desc, p.permission_name
FROM sys.objects o
CROSS APPLY fn_my_permissions(QUOTENAME(SCHEMA_NAME(o.schema_id)) + '.' + QUOTENAME(o.name), 'OBJECT') p
WHERE p.subentity_name = ''
  AND p.permission_name IN ('INSERT','UPDATE','DELETE','ALTER','CONTROL','EXECUTE','TAKE OWNERSHIP')
  AND o.is_ms_shipped = 0
ORDER BY o.name, p.permission_name;
