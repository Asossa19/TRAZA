-- 10 · Tipo de adquisición y topics (solo configuración, sin historial)
-- r1: tags por tipo de adquisición y tipo de tag (los tags de sistema "Sys*" aparte)
SELECT TOP 50
    t.AcquisitionType,
    t.TagType,
    CASE WHEN t.TagName LIKE 'Sys%' THEN 'Sistema' ELSE 'Planta' END AS Origen,
    COUNT(*) AS Tags
FROM Tag t
GROUP BY t.AcquisitionType, t.TagType, CASE WHEN t.TagName LIKE 'Sys%' THEN 'Sistema' ELSE 'Planta' END
ORDER BY Origen, t.AcquisitionType, t.TagType;

-- r2: cada topic con su servidor de comunicación (IOServer), el nodo IDAS y cuántos tags lee
SELECT TOP 500
    tp.TopicKey,
    tp.Name AS Topic,
    tp.TimeOut,
    tp.LateData,
    tp.IdleDuration,
    tp.ProcessingInterval,
    s.ApplicationName AS IOServerApp,
    s.ComputerName AS IOServerEquipo,
    d.ComputerName AS NodoIDAS,
    d.StoreForwardMode,
    (SELECT COUNT(*) FROM Tag t WHERE t.TopicKey = tp.TopicKey) AS Tags
FROM Topic tp
LEFT JOIN IOServer s ON s.IOServerKey = tp.IOServerKey
LEFT JOIN IODriver d ON d.IODriverKey = s.IODriverKey
ORDER BY d.ComputerName, s.ApplicationName, tp.Name;
