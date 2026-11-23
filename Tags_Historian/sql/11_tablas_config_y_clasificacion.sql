-- 11 · Etapa 2 del Gestor: qué tablas de configuración, clasificación e historia de cambios existen,
--      si la cuenta las puede leer y qué columnas tienen. Solo catálogo del sistema (sys.*); no lee datos.
-- Resultado 1: objetos candidatos y permiso de lectura.
SELECT o.name AS objeto, o.type_desc AS tipo,
       HAS_PERMS_BY_NAME(QUOTENAME(SCHEMA_NAME(o.schema_id)) + '.' + QUOTENAME(o.name), 'OBJECT', 'SELECT') AS puede_leer
FROM sys.objects o
WHERE o.name IN ('Tag','AnalogTag','DiscreteTag','StringTag','Topic','IOServer','IODriver','EngineeringUnit','StorageNode','TagType','StorageType',
                 'PublicNameSpace','PublicGroupTag','PrivateNameSpace','PrivateGroupTag','TagGroup','GroupTagList','SystemNameSpace',
                 '_Asset','TagExtendedPropertyInfo','TagExtendedPropertyName','TagExtendedPropertyNameInfo','_TagExtendedProperty',
                 'TagHistory','DeletedTag','ModLogTable','ModLogColumn','v_ModTracking','ChangeNotification','ConfigStatusSnapshot',
                 'aaAreaData','aaAreaXML','aaObjectData','aaAttributeData','StructureTag','TagRef','SystemParameter','Live')
ORDER BY o.name;

-- Resultado 2: columnas de los objetos de clasificación e historia de cambios.
SELECT o.name AS objeto, c.column_id, c.name AS columna, t.name AS tipo, c.max_length
FROM sys.objects o
JOIN sys.columns c ON c.object_id = o.object_id
JOIN sys.types t ON t.user_type_id = c.user_type_id
WHERE o.name IN ('PublicNameSpace','PublicGroupTag','TagGroup','GroupTagList','SystemNameSpace','_Asset',
                 'TagExtendedPropertyInfo','TagExtendedPropertyName','TagHistory','DeletedTag','ModLogTable','ModLogColumn',
                 'v_ModTracking','aaAreaData','aaObjectData','EngineeringUnit','StorageNode','TagType','StorageType')
ORDER BY o.name, c.column_id;
