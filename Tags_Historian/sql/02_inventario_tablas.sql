-- 02 · Inventario de tablas y vistas de la base Runtime (solo lectura, liviana).
SET NOCOUNT ON;
SELECT TABLE_SCHEMA, TABLE_NAME, TABLE_TYPE FROM INFORMATION_SCHEMA.TABLES ORDER BY TABLE_TYPE, TABLE_NAME;
