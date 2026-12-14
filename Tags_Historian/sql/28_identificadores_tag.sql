-- 28 · ¿Los tags de HISTORIAN03 tienen un ID además del nombre?  (solo catálogo sys.*)
-- Columnas tipo clave/ID/GUID de las tablas y vistas de tags, y llaves primarias/índices únicos de Tag y TagHistory.
SET NOCOUNT ON;

-- r1: columnas que parecen identificadores en las tablas de tags
SELECT o.name AS objeto, o.type_desc AS tipo, c.column_id, c.name AS columna, t.name AS tipo_dato, c.is_identity, c.is_nullable
FROM sys.objects o
JOIN sys.columns c ON c.object_id = o.object_id
JOIN sys.types t ON t.user_type_id = c.user_type_id
WHERE o.name IN ('Tag','TagHistory','AnalogTag','DiscreteTag','StringTag','Live','History','DeletedTag','TagRef','AnalogSnapshot','DiscreteSnapshot','TagExtendedProperty','_Tag','Topic','IOServer')
  AND (c.name LIKE '%Key%' OR c.name LIKE '%Id' OR c.name LIKE '%ID%' OR c.name LIKE '%Guid%' OR t.name = 'uniqueidentifier' OR c.name = 'TagName')
ORDER BY o.name, c.column_id;

-- r2: llaves primarias e índices únicos de Tag y TagHistory
SELECT o.name AS tabla, i.name AS indice, i.is_primary_key, i.is_unique, i.type_desc,
       STUFF((SELECT ',' + c.name FROM sys.index_columns ic JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
              WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id ORDER BY ic.key_ordinal FOR XML PATH('')), 1, 1, '') AS columnas
FROM sys.indexes i JOIN sys.objects o ON o.object_id = i.object_id
WHERE o.name IN ('Tag','TagHistory') AND i.index_id > 0
ORDER BY o.name, i.index_id;
