-- 01 · Verificar identidad y permisos (solo lectura). Ejecutar primero.
SET NOCOUNT ON;
SELECT @@SERVERNAME AS servidor, DB_NAME() AS base, SUSER_SNAME() AS usuario, CONVERT(varchar(200), SERVERPROPERTY('ProductVersion')) AS version_sql;
SELECT IS_SRVROLEMEMBER('sysadmin') AS es_sysadmin, IS_ROLEMEMBER('db_owner') AS es_db_owner,
       IS_ROLEMEMBER('db_datawriter') AS es_datawriter, IS_ROLEMEMBER('db_ddladmin') AS es_ddladmin, IS_ROLEMEMBER('db_datareader') AS es_datareader;
SELECT permission_name FROM fn_my_permissions(NULL, 'DATABASE') ORDER BY permission_name;
