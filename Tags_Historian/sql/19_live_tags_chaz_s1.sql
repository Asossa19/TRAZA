-- 19 · Diagnóstico del aviso «Invalid value for wwTimeZone» en Gráficas de TRAZA (25-11-2026).
--      Solo Live (sin aprobación previa): los 5 tags de CHAZ_S1 que fallaron en History/AnalogSummaryHistory
--      y uno de otra central que respondió bien, con wwTimeZone = 'UTC' (lo mismo que pide TRAZA).
SET NOCOUNT ON;
SELECT TOP 10 TagName, DateTime, Value, Quality, QualityDetail, OPCQuality, wwTimeZone
FROM Live
WHERE TagName IN ('CHAZ_S1_CONT_MAQ_SINC', 'CHAZ_S1_CONT_PARO_AVERIA_OTRA_CENTRAL', 'CHAZ_S1_ALARM_L_POSIC_DISTRIBIDOR',
                  'CHAZ_S1_ALARM_H_VELOCIDAD', 'CHAZ_S1_ALARM_H_CGG_RH_TEMP_METAL', 'CUBU_U1_CEG_TEMP_ACEITE')
  AND wwTimeZone = 'UTC';
