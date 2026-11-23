-- 18 · Etapa 4 del Gestor (gráficas): PRIMERA PRUEBA aprobada por el usuario el 23-11-2026.
--      1 hora de 2 tags de CUBU_U1 (un analógico y un discreto), 1 valor por minuto, hora en UTC.
SET NOCOUNT ON;
-- R1: analógico, promedio/mínimo/máximo por minuto
SELECT TOP 200 TagName, StartDateTime, Average, Minimum, Maximum, PercentGood
FROM AnalogSummaryHistory
WHERE TagName IN ('CUBU_U1_CEG_TEMP_ACEITE')
  AND StartDateTime >= '2026-11-23 17:07:00' AND EndDateTime <= '2026-11-23 18:07:00'
  AND wwRetrievalMode = 'Cyclic' AND wwResolution = 60000 AND wwTimeZone = 'UTC';
-- R2: discreto, valor de cada minuto
SELECT TOP 200 TagName, DateTime, Value, QualityDetail, OPCQuality
FROM History
WHERE TagName IN ('CUBU_U1_BLOQ_ELECT_EXT_TRIP')
  AND DateTime >= '2026-11-23 17:07:00' AND DateTime <= '2026-11-23 18:07:00'
  AND wwRetrievalMode = 'Cyclic' AND wwResolution = 60000 AND wwTimeZone = 'UTC';