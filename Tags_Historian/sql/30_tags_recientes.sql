-- 30 · Tags creados más recientemente en HISTORIAN03 (solo configuración, liviana).
-- Para verificar si los tags nuevos ya existen en el Historian y con qué unidad y descripción.
SELECT TOP 15
    t.TagName,
    t.DateCreated,
    t.TagType,
    t.Description,
    eu.Unit           AS Unidad,
    t.IOServerKey,
    t.TopicKey,
    t.CurrentEditor
FROM dbo.Tag t
LEFT JOIN dbo.AnalogTag a      ON a.TagName = t.TagName
LEFT JOIN dbo.EngineeringUnit eu ON eu.EUKey = a.EUKey
ORDER BY t.DateCreated DESC;
