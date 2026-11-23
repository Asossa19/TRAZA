-- 05 · Columnas de las tablas de configuración que guardan la dirección de lectura (catálogo, liviana).
SET NOCOUNT ON;
SELECT TOP 300 OBJECT_NAME(c.object_id) AS tabla, c.column_id, c.name AS columna, TYPE_NAME(c.user_type_id) AS tipo
FROM sys.columns c
WHERE OBJECT_NAME(c.object_id) IN ('Tag','IOServer','Topic','IODriver','AnalogTag','DiscreteTag','StringTag')
ORDER BY tabla, c.column_id;
