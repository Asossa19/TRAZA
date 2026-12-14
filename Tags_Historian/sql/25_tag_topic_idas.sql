-- 25 Â· Planta de TRAZA: de quÃ© topic (PLC o equipo), IOServer y nodo IDAS viene cada tag, con su direcciÃ³n (ItemName).
--      Solo configuraciÃ³n (Tag, Topic, IOServer, IODriver), sin historial. Sin los tags de sistema (Sys*).
-- R1: un renglÃ³n por tag
SELECT TOP 8000
    t.TagName,
    t.TagType,
    tp.Name AS Topic,
    s.ApplicationName AS IOServerApp,
    d.ComputerName AS NodoIDAS,
    t.ItemName
FROM Tag t
LEFT JOIN Topic tp ON tp.TopicKey = t.TopicKey
LEFT JOIN IOServer s ON s.IOServerKey = t.IOServerKey
LEFT JOIN IODriver d ON d.IODriverKey = s.IODriverKey
WHERE t.TagName NOT LIKE 'Sys%'
ORDER BY d.ComputerName, tp.Name, t.TagName;

-- R2: resumen por nodo IDAS, IOServer y topic (tags y primera/Ãºltima direcciÃ³n)
SELECT TOP 500
    d.ComputerName AS NodoIDAS,
    s.ApplicationName AS IOServerApp,
    tp.Name AS Topic,
    COUNT(*) AS Tags,
    MIN(t.ItemName) AS PrimeraDireccion,
    MAX(t.ItemName) AS UltimaDireccion
FROM Tag t
LEFT JOIN Topic tp ON tp.TopicKey = t.TopicKey
LEFT JOIN IOServer s ON s.IOServerKey = t.IOServerKey
LEFT JOIN IODriver d ON d.IODriverKey = s.IODriverKey
WHERE t.TagName NOT LIKE 'Sys%'
GROUP BY d.ComputerName, s.ApplicationName, tp.Name
ORDER BY d.ComputerName, s.ApplicationName, tp.Name;
