-- 17 · Etapa 4 del Gestor (gráficas): columnas de las vistas de historial. Solo catálogo del sistema (sys.*); no lee historial.
SELECT o.name AS objeto, c.column_id, c.name AS columna, t.name AS tipo
FROM sys.objects o JOIN sys.columns c ON c.object_id = o.object_id JOIN sys.types t ON t.user_type_id = c.user_type_id
WHERE o.name IN ('AnalogSummaryHistory', 'History', 'StateSummaryHistory')
ORDER BY o.name, c.column_id;
