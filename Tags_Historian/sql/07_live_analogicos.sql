-- 07 · Último valor de los tags analógicos (tabla Live, liviana).
-- Nivel 2 del hallazgo: tags de la misma central con el mismo valor (no redondo) son candidatos a leer la misma señal.
SET NOCOUNT ON;
SELECT TOP 6000 l.TagName, l.DateTime, l.Value, l.Quality, l.QualityDetail
FROM Live l
WHERE l.TagName IN (SELECT TagName FROM AnalogTag)
ORDER BY l.TagName;
