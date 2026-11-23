-- 13 · Etapa 2 del Gestor: tamaño del modelo de System Platform (solo conteo desde el catálogo, sin leer esas tablas),
--      espacio de nombres del sistema, IOServers, topics y cómo versiona el Historian los tags. Solo configuración, con TOP.

-- R1: filas de las tablas del modelo de System Platform (sys.partitions; no se leen las tablas)
SELECT OBJECT_NAME(p.object_id) AS tabla, SUM(p.rows) AS filas
FROM sys.partitions p
WHERE p.object_id IN (OBJECT_ID('dbo.aaAreaData'), OBJECT_ID('dbo.aaObjectData'), OBJECT_ID('dbo.aaAttributeData'), OBJECT_ID('dbo.aaAreaXML'))
  AND p.index_id IN (0, 1)
GROUP BY p.object_id;

-- R2: espacio de nombres del sistema (árbol IDAS > IOServer > topic, según el Historian)
SELECT TOP 200 NameKey, ParentKey, Type, Name, PKey FROM SystemNameSpace ORDER BY ParentKey, Name;

-- R3: IOServers con su IDAS y cantidad de tags
SELECT TOP 100 s.IOServerKey, s.ApplicationName, s.ComputerName AS ioserver_pc, s.Path, d.ComputerName AS idas_pc, d.Enabled AS idas_activo,
       (SELECT COUNT(*) FROM Tag t WHERE t.IOServerKey = s.IOServerKey) AS tags
FROM IOServer s LEFT JOIN IODriver d ON d.IODriverKey = s.IODriverKey
ORDER BY s.ApplicationName;

-- R4: topics con su IOServer y cantidad de tags
SELECT TOP 300 tp.TopicKey, tp.Name AS topic, s.ApplicationName, tp.TimeOut, tp.LateData, tp.IdleDuration, tp.ProcessingInterval,
       (SELECT COUNT(*) FROM Tag t WHERE t.TopicKey = tp.TopicKey) AS tags
FROM Topic tp LEFT JOIN IOServer s ON s.IOServerKey = tp.IOServerKey
ORDER BY s.ApplicationName, tp.Name;

-- R5: muestra de Tag con sus claves (para ver wwTagKey y TagId)
SELECT TOP 15 TagName, wwTagKey, TagId, TagType, IOServerKey, TopicKey, ItemName, AcquisitionType, StorageType, DateCreated, CreatedBy
FROM Tag
ORDER BY DateCreated DESC;

-- R6: cuántos nombres tienen más de una versión (TagId) y ejemplos recientes
SELECT COUNT(*) AS nombres_con_varias_versiones, SUM(n) AS versiones
FROM (SELECT TagName, COUNT(*) AS n FROM TagHistory GROUP BY TagName HAVING COUNT(*) > 1) x;

SELECT TOP 20 h.TagName, COUNT(*) AS versiones, MIN(h.DateCreated) AS primera, MAX(h.DateCreated) AS ultima
FROM TagHistory h
GROUP BY h.TagName
HAVING COUNT(*) > 1
ORDER BY MAX(h.DateCreated) DESC;

-- R7: versiones que ya no están en Tag: por TagId (versiones viejas) y por nombre (tags que ya no existen)
SELECT (SELECT COUNT(*) FROM TagHistory h WHERE NOT EXISTS (SELECT 1 FROM Tag t WHERE t.TagId = h.TagId)) AS tagid_fuera_de_tag,
       (SELECT COUNT(DISTINCT h.TagName) FROM TagHistory h WHERE NOT EXISTS (SELECT 1 FROM Tag t WHERE t.TagName = h.TagName)) AS nombres_fuera_de_tag,
       (SELECT COUNT(*) FROM Tag t WHERE NOT EXISTS (SELECT 1 FROM TagHistory h WHERE h.TagId = t.TagId)) AS tag_sin_historia;

SELECT TOP 30 h.TagName, MAX(h.DateCreated) AS ultima_version, COUNT(*) AS versiones
FROM TagHistory h
WHERE NOT EXISTS (SELECT 1 FROM Tag t WHERE t.TagName = h.TagName)
GROUP BY h.TagName
ORDER BY MAX(h.DateCreated) DESC;
