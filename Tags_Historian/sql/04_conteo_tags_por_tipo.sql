-- 04 · Conteo de tags por tipo y forma de adquisición (vista Tag, liviana).
-- Sirve para estimar cuántos tags consumen licencia (los auto-summary y los replicados localmente no cuentan).
SET NOCOUNT ON;
SELECT TagType, AcquisitionType, COUNT(*) AS cantidad
FROM Tag
GROUP BY TagType, AcquisitionType
ORDER BY TagType, AcquisitionType;
