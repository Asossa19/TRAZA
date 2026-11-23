-- 06 · Tags que leen exactamente la misma dirección (mismo IOServer + Topic + ItemName). Configuración, liviana.
-- Nivel 1 del hallazgo "señal leída por varios tags".
SET NOCOUNT ON;
SELECT TOP 3000
       t.TagName, t.TagType, t.AcquisitionType, t.StorageType, t.StorageRate,
       tp.Name AS TopicName, s.ApplicationName, s.ComputerName AS idas,
       t.ItemName, d.cnt AS tags_misma_dir, t.DateCreated, t.CreatedBy, t.Description
FROM Tag t
JOIN Topic tp   ON tp.TopicKey = t.TopicKey
JOIN IOServer s ON s.IOServerKey = t.IOServerKey
JOIN (SELECT IOServerKey, TopicKey, ItemName, COUNT(*) AS cnt
      FROM Tag
      WHERE ItemName IS NOT NULL AND LTRIM(RTRIM(ItemName)) <> ''
      GROUP BY IOServerKey, TopicKey, ItemName
      HAVING COUNT(*) > 1) d
  ON d.IOServerKey = t.IOServerKey AND d.TopicKey = t.TopicKey AND d.ItemName = t.ItemName
ORDER BY tp.Name, t.ItemName, t.TagName;
