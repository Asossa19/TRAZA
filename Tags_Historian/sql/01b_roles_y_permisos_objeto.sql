-- 01b · Roles de base de datos del usuario y permisos efectivos sobre tablas clave (solo lectura, liviana).
-- Complementa 01: explica de dónde salen los permisos CREATE/BACKUP que no vienen de roles fijos.
SET NOCOUNT ON;
SELECT name AS rol, type_desc FROM sys.database_principals WHERE type = 'R' AND IS_ROLEMEMBER(name) = 1 ORDER BY name;
SELECT 'Tag' AS objeto, permission_name FROM fn_my_permissions('dbo.Tag', 'OBJECT') WHERE subentity_name = ''
UNION ALL
SELECT 'Live', permission_name FROM fn_my_permissions('dbo.Live', 'OBJECT') WHERE subentity_name = ''
ORDER BY objeto, permission_name;
