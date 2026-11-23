-- 12 · Etapa 2 del Gestor: contenido de las tablas de clasificación y de historia de cambios.
--      Solo configuración (sin tablas de historial de valores), siempre con TOP o agrupado.
-- (Las tablas aaAreaData/aaObjectData no se consultan: la guardia rechaza todo nombre que empiece con "aa".)

-- R1: cantidad de filas
SELECT 'PublicNameSpace' AS tabla, COUNT(*) AS filas FROM PublicNameSpace
UNION ALL SELECT 'PublicGroupTag', COUNT(*) FROM PublicGroupTag
UNION ALL SELECT 'TagGroup', COUNT(*) FROM TagGroup
UNION ALL SELECT 'GroupTagList', COUNT(*) FROM GroupTagList
UNION ALL SELECT 'SystemNameSpace', COUNT(*) FROM SystemNameSpace
UNION ALL SELECT 'TagExtendedPropertyName', COUNT(*) FROM TagExtendedPropertyName
UNION ALL SELECT 'TagExtendedPropertyInfo', COUNT(*) FROM TagExtendedPropertyInfo
UNION ALL SELECT 'TagHistory', COUNT(*) FROM TagHistory
UNION ALL SELECT 'DeletedTag', COUNT(*) FROM DeletedTag
UNION ALL SELECT 'ModLogTable', COUNT(*) FROM ModLogTable
UNION ALL SELECT 'Tag', COUNT(*) FROM Tag;

-- R2: árbol de grupos públicos (nivel, nombre, padre y cuántos tags tiene cada grupo)
SELECT TOP 500 n.NameKey, n.ParentKey, n.Type, n.Name,
       (SELECT COUNT(*) FROM PublicGroupTag g WHERE g.NameKey = n.NameKey) AS tags
FROM PublicNameSpace n
ORDER BY n.ParentKey, n.Name;

-- R3: propiedades extendidas: qué nombres existen y cuántos tags las usan
SELECT TOP 200 PropertyName, PropertyType, COUNT(*) AS tags, MIN(CONVERT(nvarchar(200), PropertyValue)) AS ejemplo_min, MAX(CONVERT(nvarchar(200), PropertyValue)) AS ejemplo_max
FROM TagExtendedPropertyInfo
GROUP BY PropertyName, PropertyType
ORDER BY tags DESC;

-- R4: TagHistory: rango de fechas, versiones por tag
SELECT COUNT(*) AS versiones, COUNT(DISTINCT TagId) AS tags_distintos, MIN(DateCreated) AS primera, MAX(DateCreated) AS ultima
FROM TagHistory;

-- R5: TagHistory: TagId con más de un nombre (renombres conservando TagId)
SELECT TOP 50 h.TagId, COUNT(DISTINCT h.TagName) AS nombres, MIN(h.TagName) AS nombre_a, MAX(h.TagName) AS nombre_b,
       MIN(h.DateCreated) AS desde, MAX(h.DateCreated) AS hasta
FROM TagHistory h
GROUP BY h.TagId
HAVING COUNT(DISTINCT h.TagName) > 1
ORDER BY MAX(h.DateCreated) DESC;

-- R6: las 30 versiones más recientes de TagHistory (qué tipo de cambios registra)
SELECT TOP 30 TagId, TagName, DateCreated, CreatedBy, Description, Unit, MinEU, MaxEU, StorageType, StorageRate, AcquisitionType
FROM TagHistory
ORDER BY DateCreated DESC;

-- R7: tags eliminados: los 30 más recientes, con su último nombre conocido
SELECT TOP 30 d.TagId, (SELECT TOP 1 h.TagName FROM TagHistory h WHERE h.TagId = d.TagId ORDER BY h.DateCreated DESC) AS ultimo_nombre,
       (SELECT MAX(h.DateCreated) FROM TagHistory h WHERE h.TagId = d.TagId) AS ultima_version
FROM DeletedTag d
ORDER BY d.ChangeVersion DESC;

-- R8: bitácora de modificaciones: tablas que registra y período
SELECT TOP 50 [Table], ModType, COUNT(*) AS cambios, MIN([DateTime]) AS desde, MAX([DateTime]) AS hasta
FROM v_ModTracking
GROUP BY [Table], ModType
ORDER BY cambios DESC;
