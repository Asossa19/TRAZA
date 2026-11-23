-- 16 · Etapa 3 del Gestor (salud de los datos): columnas de Live, significado de los códigos de calidad
--      y una muestra de 50 tags de un topic. Solo catálogo, tablas de configuración y Live con TOP 50.
SET NOCOUNT ON;

-- R1: columnas de las vistas de valor actual
SELECT o.name AS objeto, c.column_id, c.name AS columna, t.name AS tipo
FROM sys.objects o JOIN sys.columns c ON c.object_id = o.object_id JOIN sys.types t ON t.user_type_id = c.user_type_id
WHERE o.name IN ('Live', 'AnalogLive', 'DiscreteLive')
ORDER BY o.name, c.column_id;

-- R2: qué significa cada QualityDetail del Historian
SELECT TOP 500 * FROM QualityMap ORDER BY 1;

-- R3: calidades OPC
SELECT TOP 500 * FROM OPCQualityMap ORDER BY 1;

-- R4: muestra de 50 tags del topic CUBU_U1 (TopicKey 12064)
SELECT TOP 50 l.TagName, l.DateTime, l.Value, l.vValue, l.Quality, l.QualityDetail, l.OPCQuality
FROM Live l
WHERE l.TagName IN (SELECT TOP 50 TagName FROM Tag WHERE TopicKey = 12064 ORDER BY TagName)
ORDER BY l.TagName;
