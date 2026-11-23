-- 03 · Último valor y calidad de los tags de Chocosuela I (tabla Live, liviana).
-- Sirve para confirmar acceso a datos sin cargar el servidor.
SET NOCOUNT ON;
SELECT TagName, DateTime, Value, vValue, Quality, QualityDetail, OPCQuality
FROM Live
WHERE TagName LIKE 'CHOCO1%'
ORDER BY TagName;
