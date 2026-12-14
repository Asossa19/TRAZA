-- 20 · Diagnóstico del aviso «Invalid value for wwTimeZone» en Gráficas de TRAZA (25-11-2026). REQUIERE APROBACIÓN (historial).
--      1 tag (CHAZ_S1_ALARM_H_VELOCIDAD, discreto, último cambio el 20-11), 1 hora, TOP 100 por consulta.
--      R1 reproduce lo que pide TRAZA; R2 pide solo los cambios guardados (Delta); R3 es igual a R1 sin wwTimeZone (hora local del servidor).
SET NOCOUNT ON;
-- R1: igual que TRAZA (Cyclic, 1 valor por minuto, UTC)
SELECT TOP 100 TagName, DateTime, Value, QualityDetail, OPCQuality
FROM History
WHERE TagName IN ('CHAZ_S1_ALARM_H_VELOCIDAD')
  AND DateTime >= '2026-11-25 21:00:00' AND DateTime <= '2026-11-25 22:00:00'
  AND wwRetrievalMode = 'Cyclic' AND wwResolution = 60000 AND wwTimeZone = 'UTC';
-- R2: solo los cambios guardados (Delta), UTC
SELECT TOP 100 TagName, DateTime, Value, QualityDetail, OPCQuality
FROM History
WHERE TagName IN ('CHAZ_S1_ALARM_H_VELOCIDAD')
  AND DateTime >= '2026-11-25 21:00:00' AND DateTime <= '2026-11-25 22:00:00'
  AND wwRetrievalMode = 'Delta' AND wwTimeZone = 'UTC';
-- R3: igual que R1 sin wwTimeZone (las fechas se entienden en hora local del servidor, UTC-6)
SELECT TOP 100 TagName, DateTime, Value, QualityDetail, OPCQuality
FROM History
WHERE TagName IN ('CHAZ_S1_ALARM_H_VELOCIDAD')
  AND DateTime >= '2026-11-25 15:00:00' AND DateTime <= '2026-11-25 16:00:00'
  AND wwRetrievalMode = 'Cyclic' AND wwResolution = 60000;
