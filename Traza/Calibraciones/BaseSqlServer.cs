// Gestor CT · base en SQL Server (Express en la PC; la instancia de TI más adelante, ficha #500001123).
// - Base propia "GestorCT" (pruebas: "GestorCT_prueba"). Nunca la base del Gestor de Tags ni un servidor del Historian: Preparar() los rechaza.
// - Migraciones versionadas en dbo.version_esquema: cada versión se aplica una sola vez.
// - Mismas tablas, columnas y orden de columnas que el archivo SQLite original (motor que se dejó de soportar el 14-12-2026),
//   para que la API respondiera igual al pasar a SQL Server:
//     · los enteros son bigint (como INTEGER de SQLite) y los decimales float (como REAL); los 0/1 siguen siendo números, no bit;
//     · las fechas siguen como texto ISO-8601 (AAAA-MM-DD o AAAA-MM-DDTHH:MM:SS.fffZ) con intercalación binaria: se comparan y
//       ordenan igual que en SQLite, y la API las devuelve tal cual;
//     · claves, códigos y fechas usan Latin1_General_100_BIN2 (exacto, como SQLite); los textos libres, la intercalación de la base
//       (Modern_Spanish_CI_AS), que también reemplaza a COLLATE NOCASE en fabricante/serie de sensores y patrones.
// - Solo T-SQL compatible con SQL Server 2017 (nivel de compatibilidad 140), para poder mudarla a cualquier instancia.
// - Traspaso: respaldo portátil (.json.gz); al cargarlo usa SqlBulkCopy (conserva los id) y verifica tabla por tabla
//   cantidad de filas y una huella SHA-256 del contenido.
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace GestorCT
{
    public static class BaseSqlServer
    {
        const string Bin = "COLLATE Latin1_General_100_BIN2";
        /* Las tablas (28-12-2026: tag_sensor_historial en lugar de sensores e instalaciones), en orden de carga (las referenciadas primero). */
        public static readonly string[] Tablas =
            { "usuarios", "tags", "tag_sensor_historial", "rondas", "ronda_tags", "patrones", "pruebas", "pruebas_crudo", "puntos", "muestras",
              "fotos_prueba", "calibraciones_pozo", "descartes", "envios", "bitacora" };
        public static readonly string[] ConIdentidad = { "tag_sensor_historial", "rondas", "patrones", "envios", "bitacora" };

        /* Valida la conexión, crea la base si no existe y aplica las migraciones. Devuelve la cadena de conexión normalizada. */
        public static string Preparar(string conexion)
        {
            if (string.IsNullOrWhiteSpace(conexion)) throw new InvalidOperationException("Falta GestorCT:ConexionSql.");
            var b = new SqlConnectionStringBuilder(conexion);
            var db = b.InitialCatalog;
            if (b.DataSource.Contains("HISTORIAN", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("La base del Gestor CT no puede estar en un servidor del Historian: " + b.DataSource);
            if (!Regex.IsMatch(db ?? "", "^[A-Za-z][A-Za-z0-9_]{0,63}$") || new[] { "master", "model", "msdb", "tempdb", "Runtime", "Holding" }.Contains(db, StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException("Nombre de base no válido para el Gestor CT: '" + db + "'.");
            // Cada sistema tiene su propia base: el Gestor CT nunca escribe en la del Gestor de Tags (solo lee su API).
            if (db!.StartsWith("GestorTags", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("'" + db + "' es la base del Gestor de Tags: el Gestor CT usa su propia base (GestorCT).");
            if (string.IsNullOrEmpty(b.ApplicationName) || b.ApplicationName.StartsWith("Core Microsoft SqlClient", StringComparison.Ordinal)) b.ApplicationName = "GestorCT";
            CrearBase(b, db);
            var cs = b.ConnectionString;
            using var c = new SqlConnection(cs); c.Open();
            Migrar(c);
            return cs;
        }
        public static string Describir(string cs) { var b = new SqlConnectionStringBuilder(cs); return $"SQL Server {b.DataSource} / {b.InitialCatalog}"; }

        static void CrearBase(SqlConnectionStringBuilder b, string db)
        {
            var mb = new SqlConnectionStringBuilder(b.ConnectionString) { InitialCatalog = "master" };
            using var c = new SqlConnection(mb.ConnectionString); c.Open();
            Exec(c, null, $@"IF DB_ID(N'{db}') IS NULL
                BEGIN
                  CREATE DATABASE [{db}] COLLATE Modern_Spanish_CI_AS;
                  ALTER DATABASE [{db}] SET RECOVERY SIMPLE;
                  ALTER DATABASE [{db}] SET COMPATIBILITY_LEVEL = 140;
                  -- Lecturas sin bloqueo (como el modo WAL de SQLite): las consultas no esperan a las escrituras.
                  ALTER DATABASE [{db}] SET READ_COMMITTED_SNAPSHOT ON;
                END;
                IF (SELECT snapshot_isolation_state FROM sys.databases WHERE name = N'{db}') = 0
                  ALTER DATABASE [{db}] SET ALLOW_SNAPSHOT_ISOLATION ON;
                -- Express crea las bases con AUTO_CLOSE: cerraría y reabriría la base en cada pedido.
                IF (SELECT is_auto_close_on FROM sys.databases WHERE name = N'{db}') = 1
                  ALTER DATABASE [{db}] SET AUTO_CLOSE OFF;");
        }

        static void Migrar(SqlConnection c)
        {
            Exec(c, null, @"IF OBJECT_ID('dbo.version_esquema') IS NULL
                CREATE TABLE dbo.version_esquema (version int NOT NULL CONSTRAINT PK_version_esquema PRIMARY KEY,
                  aplicado datetime2(3) NOT NULL CONSTRAINT DF_version_esquema_aplicado DEFAULT SYSUTCDATETIME(), descripcion nvarchar(200) NOT NULL);");
            var actual = Version(c);
            if (actual < 1)
            {
                // Versión 1: el esquema del archivo SQLite al 24-11-2026, incluidas las columnas que allí se agregaron con ALTER
                // (pruebas.fuera_ronda, motivo_fuera_ronda, ficha_json y rondas.tipo), al final y en el mismo orden.
                using var t = c.BeginTransaction();
                foreach (var sql in new[]
                {
                    $@"CREATE TABLE dbo.usuarios (
                        cuenta nvarchar(128) {Bin} NOT NULL CONSTRAINT PK_usuarios PRIMARY KEY,
                        nombre nvarchar(200) NULL, correo nvarchar(320) NULL,
                        rol nvarchar(20) {Bin} NOT NULL CONSTRAINT DF_usuarios_rol DEFAULT 'sin_acceso'
                          CONSTRAINT CK_usuarios_rol CHECK (rol IN ('owner','admin','tecnico','sin_acceso')),
                        creado nvarchar(40) {Bin} NULL, ultima nvarchar(40) {Bin} NULL)",
                    // Copia de referencia de los tags del Gestor de Tags (tid = ID estable). aplica/motivo_no_aplica son datos propios.
                    $@"CREATE TABLE dbo.tags (
                        tid nvarchar(64) {Bin} NOT NULL CONSTRAINT PK_tags PRIMARY KEY,
                        tag nvarchar(400) {Bin} NOT NULL, nombre_propuesto nvarchar(400) {Bin} NULL, central nvarchar(100) {Bin} NULL,
                        descripcion nvarchar(max) NULL, unidad nvarchar(50) {Bin} NULL, min_eu float NULL, max_eu float NULL, estado_gestor nvarchar(100) {Bin} NULL,
                        baja bigint NOT NULL CONSTRAINT DF_tags_baja DEFAULT 0, en_alcance bigint NOT NULL CONSTRAINT DF_tags_en_alcance DEFAULT 1,
                        aplica bigint NOT NULL CONSTRAINT DF_tags_aplica DEFAULT 1, motivo_no_aplica nvarchar(max) NULL, sincronizado nvarchar(40) {Bin} NULL)",
                    $@"CREATE TABLE dbo.sensores (
                        id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_sensores PRIMARY KEY,
                        serie nvarchar(100) NOT NULL, tipo nvarchar(20) {Bin} NOT NULL, elemento nvarchar(100) NULL, fabricante nvarchar(100) NOT NULL, modelo nvarchar(100) NOT NULL,
                        r0 float NULL, hilos bigint NULL, clase nvarchar(10) {Bin} NULL, diametro_mm float NULL, longitud_mm float NULL, insercion_mm float NULL,
                        material_vaina nvarchar(100) NULL, cabezal nvarchar(100) NULL, cable_m float NULL, r_cable_ohm float NULL, rango_min float NULL, rango_max float NULL,
                        notas nvarchar(max) NULL, creado nvarchar(40) {Bin} NULL, creado_por nvarchar(128) {Bin} NULL, modificado nvarchar(40) {Bin} NULL, modificado_por nvarchar(128) {Bin} NULL)",
                    // Sin distinguir mayúsculas (intercalación de la base), como el COLLATE NOCASE de SQLite.
                    "CREATE UNIQUE INDEX UX_sensores_serie ON dbo.sensores (fabricante, serie)",
                    $@"CREATE TABLE dbo.rondas (
                        id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_rondas PRIMARY KEY,
                        central nvarchar(100) {Bin} NOT NULL, nombre nvarchar(200) NOT NULL, inicio nvarchar(40) {Bin} NOT NULL, fin nvarchar(40) {Bin} NOT NULL,
                        tecnicos nvarchar(max) {Bin} NULL, notas nvarchar(max) NULL, cerrada bigint NOT NULL CONSTRAINT DF_rondas_cerrada DEFAULT 0,
                        creado nvarchar(40) {Bin} NULL, creado_por nvarchar(128) {Bin} NULL, modificado nvarchar(40) {Bin} NULL,
                        tipo nvarchar(20) {Bin} NOT NULL CONSTRAINT DF_rondas_tipo DEFAULT 'completa')",
                    // Tags de una ronda puntual (una ronda completa no tiene filas aquí).
                    $@"CREATE TABLE dbo.ronda_tags (
                        ronda_id bigint NOT NULL CONSTRAINT FK_ronda_tags_rondas REFERENCES dbo.rondas(id) ON DELETE CASCADE,
                        tid nvarchar(64) {Bin} NOT NULL,
                        CONSTRAINT PK_ronda_tags PRIMARY KEY (ronda_id, tid))",
                    $@"CREATE TABLE dbo.instalaciones (
                        id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_instalaciones PRIMARY KEY,
                        tid nvarchar(64) {Bin} NOT NULL CONSTRAINT FK_instalaciones_tags REFERENCES dbo.tags(tid),
                        sensor_id bigint NOT NULL CONSTRAINT FK_instalaciones_sensores REFERENCES dbo.sensores(id),
                        desde nvarchar(40) {Bin} NOT NULL, hasta nvarchar(40) {Bin} NULL, motivo nvarchar(max) NULL, motivo_retiro nvarchar(max) NULL, por nvarchar(128) {Bin} NULL)",
                    // Cada tag con a lo sumo un sensor instalado, y cada sensor en a lo sumo un tag.
                    "CREATE UNIQUE INDEX UX_instalaciones_tag ON dbo.instalaciones (tid) WHERE hasta IS NULL",
                    "CREATE UNIQUE INDEX UX_instalaciones_sensor ON dbo.instalaciones (sensor_id) WHERE hasta IS NULL",
                    // Patrones de referencia: una fila por certificado.
                    $@"CREATE TABLE dbo.patrones (
                        id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_patrones PRIMARY KEY,
                        tipo nvarchar(40) {Bin} NOT NULL CONSTRAINT DF_patrones_tipo DEFAULT 'sonda_referencia',
                        fabricante nvarchar(100) NULL, modelo nvarchar(100) NULL, serie nvarchar(100) NOT NULL, descripcion nvarchar(400) NULL,
                        certificado nvarchar(200) NULL, laboratorio nvarchar(200) NULL, fecha_cal nvarchar(40) {Bin} NULL, vence nvarchar(40) {Bin} NULL,
                        u_k2 float NULL, conversion nvarchar(40) {Bin} NULL, r0 float NULL, alfa float NULL, delta float NULL, beta float NULL,
                        notas nvarchar(max) NULL, activo bigint NOT NULL CONSTRAINT DF_patrones_activo DEFAULT 1,
                        creado nvarchar(40) {Bin} NULL, creado_por nvarchar(128) {Bin} NULL, modificado nvarchar(40) {Bin} NULL, modificado_por nvarchar(128) {Bin} NULL)",
                    "CREATE INDEX IX_patrones_serie ON dbo.patrones (serie, fecha_cal)",
                    $@"CREATE TABLE dbo.pruebas (
                        id nvarchar(64) {Bin} NOT NULL CONSTRAINT PK_pruebas PRIMARY KEY,
                        tipo nvarchar(40) {Bin} NOT NULL, momento nvarchar(20) {Bin} NULL,
                        sensor_id bigint NOT NULL CONSTRAINT FK_pruebas_sensores REFERENCES dbo.sensores(id),
                        tid nvarchar(64) {Bin} NULL CONSTRAINT FK_pruebas_tags REFERENCES dbo.tags(tid),
                        tag_nombre nvarchar(400) {Bin} NULL, central nvarchar(100) {Bin} NULL,
                        ronda_id bigint NULL CONSTRAINT FK_pruebas_rondas REFERENCES dbo.rondas(id) ON DELETE SET NULL,
                        tecnico nvarchar(128) {Bin} NOT NULL, estacion nvarchar(max) NULL, version_estacion nvarchar(max) NULL,
                        inicio nvarchar(40) {Bin} NOT NULL, fin nvarchar(40) {Bin} NULL, terminacion nvarchar(max) NULL,
                        simulada bigint NOT NULL CONSTRAINT DF_pruebas_simulada DEFAULT 0,
                        equipo_json nvarchar(max) NULL, config_json nvarchar(max) NULL, sensor_json nvarchar(max) NULL, clase_objetivo nvarchar(max) NULL, resultado nvarchar(max) NULL,
                        n_puntos bigint NULL, n_muestras bigint NULL, hash nvarchar(128) {Bin} NOT NULL, bytes bigint NULL, recibida nvarchar(40) {Bin} NOT NULL,
                        estado nvarchar(20) {Bin} NOT NULL CONSTRAINT DF_pruebas_estado DEFAULT 'recibida'
                          CONSTRAINT CK_pruebas_estado CHECK (estado IN ('recibida','aprobada','rechazada','simulada')),
                        revisor nvarchar(128) {Bin} NULL, revisada nvarchar(40) {Bin} NULL, observaciones nvarchar(max) NULL, notas nvarchar(max) NULL,
                        fuera_ronda bigint NOT NULL CONSTRAINT DF_pruebas_fuera_ronda DEFAULT 0, motivo_fuera_ronda nvarchar(max) NULL, ficha_json nvarchar(max) NULL)",
                    "CREATE INDEX IX_pruebas_tid ON dbo.pruebas (tid, inicio)",
                    "CREATE INDEX IX_pruebas_sensor ON dbo.pruebas (sensor_id, inicio)",
                    $@"CREATE TABLE dbo.pruebas_crudo (
                        prueba_id nvarchar(64) {Bin} NOT NULL CONSTRAINT PK_pruebas_crudo PRIMARY KEY CONSTRAINT FK_pruebas_crudo_pruebas REFERENCES dbo.pruebas(id),
                        cuerpo_gz varbinary(max) NOT NULL)",
                    $@"CREATE TABLE dbo.puntos (
                        prueba_id nvarchar(64) {Bin} NOT NULL CONSTRAINT FK_puntos_pruebas REFERENCES dbo.pruebas(id),
                        n bigint NOT NULL, sentido nvarchar(100) {Bin} NULL, consigna float NULL,
                        inicio nvarchar(40) {Bin} NULL, estable nvarchar(40) {Bin} NULL, fin nvarchar(40) {Bin} NULL,
                        t_ref float NULL, t_sen float NULL, r_sen float NULL, error float NULL, desv_est float NULL, u_exp float NULL, k float NULL, tolerancia float NULL,
                        cumple bigint NULL, n_muestras bigint NULL,
                        CONSTRAINT PK_puntos PRIMARY KEY (prueba_id, n))",
                    $@"CREATE TABLE dbo.muestras (
                        prueba_id nvarchar(64) {Bin} NOT NULL, i bigint NOT NULL, t float NULL, hora nvarchar(40) {Bin} NULL,
                        bloque float NULL, consigna float NULL, calor float NULL, estable_eq bigint NULL, t_ref float NULL, t_sen float NULL, r_sen float NULL,
                        CONSTRAINT PK_muestras PRIMARY KEY CLUSTERED (prueba_id, i)) WITH (DATA_COMPRESSION = PAGE)",
                    $@"CREATE TABLE dbo.fotos_prueba (
                        prueba_id nvarchar(64) {Bin} NOT NULL CONSTRAINT FK_fotos_prueba_pruebas REFERENCES dbo.pruebas(id),
                        n bigint NOT NULL, mime nvarchar(100) {Bin} NOT NULL, sha256 nvarchar(128) {Bin} NOT NULL, bytes bigint NOT NULL, datos varbinary(max) NOT NULL,
                        CONSTRAINT PK_fotos_prueba PRIMARY KEY (prueba_id, n))",
                    $@"CREATE TABLE dbo.calibraciones_pozo (
                        id nvarchar(64) {Bin} NOT NULL CONSTRAINT PK_calibraciones_pozo PRIMARY KEY,
                        equipo_serie nvarchar(200) {Bin} NULL, equipo_idn nvarchar(400) {Bin} NULL, estacion nvarchar(max) NULL, version_estacion nvarchar(max) NULL,
                        tecnico nvarchar(128) {Bin} NOT NULL, inicio nvarchar(40) {Bin} NOT NULL, fin nvarchar(100) {Bin} NULL, terminacion nvarchar(max) NULL, alcance nvarchar(max) NULL,
                        simulada bigint NOT NULL CONSTRAINT DF_calibraciones_pozo_simulada DEFAULT 0, patron_id bigint NULL, conformidad nvarchar(max) NULL, u_max float NULL,
                        vence nvarchar(40) {Bin} NULL, hash nvarchar(128) {Bin} NOT NULL, bytes bigint NULL, paquete_gz varbinary(max) NOT NULL, recibida nvarchar(40) {Bin} NOT NULL,
                        estado nvarchar(20) {Bin} NOT NULL CONSTRAINT DF_calibraciones_pozo_estado DEFAULT 'recibida'
                          CONSTRAINT CK_calibraciones_pozo_estado CHECK (estado IN ('recibida','aprobada','rechazada','simulada')),
                        revisor nvarchar(128) {Bin} NULL, revisada nvarchar(40) {Bin} NULL, observaciones nvarchar(max) NULL)",
                    // Pruebas hechas y NO enviadas (descartadas, detenidas o interrumpidas): solo el aviso.
                    $@"CREATE TABLE dbo.descartes (
                        prueba_id nvarchar(64) {Bin} NOT NULL CONSTRAINT PK_descartes PRIMARY KEY,
                        tid nvarchar(64) {Bin} NULL, tag_nombre nvarchar(400) {Bin} NULL, central nvarchar(100) {Bin} NULL, sensor_id bigint NULL, sensor_serie nvarchar(100) NULL,
                        tecnico nvarchar(128) {Bin} NOT NULL, estacion nvarchar(max) NULL, inicio nvarchar(40) {Bin} NULL, fin nvarchar(40) {Bin} NULL, descartada nvarchar(40) {Bin} NULL,
                        tipo nvarchar(max) NULL, resultado nvarchar(max) NULL, simulada bigint NOT NULL CONSTRAINT DF_descartes_simulada DEFAULT 0,
                        n_puntos bigint NULL, error_max float NULL, motivo nvarchar(max) NOT NULL, origen nvarchar(20) {Bin} NOT NULL, hash nvarchar(max) NULL, recibido nvarchar(40) {Bin} NOT NULL)",
                    "CREATE INDEX IX_descartes_tid ON dbo.descartes (tid, inicio)",
                    $@"CREATE TABLE dbo.envios (
                        id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_envios PRIMARY KEY,
                        prueba_id nvarchar(max) {Bin} NULL, recibido nvarchar(40) {Bin} NULL, hash nvarchar(128) {Bin} NULL, bytes bigint NULL,
                        cuenta nvarchar(128) {Bin} NULL, resultado nvarchar(max) NULL)",
                    $@"CREATE TABLE dbo.bitacora (
                        id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_bitacora PRIMARY KEY,
                        at nvarchar(40) {Bin} NOT NULL, cuenta nvarchar(128) {Bin} NULL, accion nvarchar(100) {Bin} NOT NULL, objeto nvarchar(max) NULL, detalle nvarchar(max) NULL)",
                    "INSERT INTO dbo.version_esquema (version, descripcion) VALUES (1, N'Esquema inicial: las 16 tablas del archivo SQLite al 24-11-2026')",
                }) Exec(c, t, sql);
                t.Commit();
            }
            if (actual < 2)
            {
                // Versión 2 (28-11-2026): unidad generadora de cada tag (U1, U2 o COM), copiada de TRAZA al sincronizar.
                // Va al final de la tabla (el SQLite la agrega con ALTER en el mismo lugar), así las columnas siguen en el mismo orden.
                using var t = c.BeginTransaction();
                Exec(c, t, $"ALTER TABLE dbo.tags ADD unidad_gen nvarchar(20) {Bin} NULL");
                Exec(c, t, "INSERT INTO dbo.version_esquema (version, descripcion) VALUES (2, N'Unidad generadora de los tags (U1, U2, COM)')");
                t.Commit();
            }
            if (actual < 3)
            {
                // Versión 3 (28-11-2026): las dimensiones del sensor pasan a PULGADAS, como texto: número ("0.25"), fracción ("1/4",
                // "3 1/2") o "NA" (no aplica). Las medidas en mm que ya había se convierten (mm / 25,4, dos decimales); las columnas _mm quedan.
                using var t = c.BeginTransaction();
                foreach (var col in new[] { "diametro", "longitud", "insercion" })
                    Exec(c, t, $"ALTER TABLE dbo.sensores ADD {col}_pulg nvarchar(20) NULL");
                foreach (var col in new[] { "diametro", "longitud", "insercion" })
                    Exec(c, t, $"UPDATE dbo.sensores SET {col}_pulg = CONVERT(nvarchar(20), CAST(ROUND({col}_mm / 25.4, 2) AS float)) WHERE {col}_mm IS NOT NULL");
                Exec(c, t, "INSERT INTO dbo.version_esquema (version, descripcion) VALUES (3, N'Dimensiones del sensor en pulgadas (o NA)')");
                t.Commit();
            }
            if (actual < 4)
            {
                // Versión 4 (28-11-2026): el diámetro de vaina vuelve a MILÍMETROS (decisión del usuario), como texto: número o "NA".
                // Se toma de diametro_mm (los valores originales); diametro_pulg queda sin uso. Longitud e inserción siguen en pulgadas.
                using var t = c.BeginTransaction();
                Exec(c, t, "ALTER TABLE dbo.sensores ADD diametro_vaina_mm nvarchar(20) NULL");
                Exec(c, t, "UPDATE dbo.sensores SET diametro_vaina_mm = CASE WHEN diametro_mm IS NOT NULL THEN CONVERT(nvarchar(20), CAST(diametro_mm AS float)) WHEN diametro_pulg = 'NA' THEN 'NA' END");
                Exec(c, t, "INSERT INTO dbo.version_esquema (version, descripcion) VALUES (4, N'Diámetro de vaina en mm (o NA)')");
                t.Commit();
            }
            if (actual < 5)
            {
                // Versión 5 (28-11-2026): corrección de pruebas ya enviadas (tag equivocado, clase, observaciones). Lo medido y el cuerpo
                // original (pruebas_crudo, con su huella) nunca cambian: cada corrección es una revisión (pruebas.rev) con su registro aquí.
                // Si la prueba ya estaba aprobada, la corrección queda "pendiente" hasta que el ingeniero la apruebe.
                using var t = c.BeginTransaction();
                Exec(c, t, "ALTER TABLE dbo.pruebas ADD rev int NOT NULL CONSTRAINT DF_pruebas_rev DEFAULT 0");
                Exec(c, t, $@"CREATE TABLE dbo.correcciones (
                        id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_correcciones PRIMARY KEY,
                        grupo nvarchar(64) {Bin} NOT NULL,
                        prueba_id nvarchar(64) {Bin} NOT NULL CONSTRAINT FK_correcciones_pruebas REFERENCES dbo.pruebas(id),
                        rev int NULL,
                        estado nvarchar(20) {Bin} NOT NULL CONSTRAINT CK_correcciones_estado CHECK (estado IN ('aplicada','pendiente','rechazada')),
                        objetivo_json nvarchar(max) NOT NULL, cambios_json nvarchar(max) NULL, motivo nvarchar(max) NOT NULL,
                        solicitante nvarchar(128) {Bin} NOT NULL, solicitada nvarchar(40) {Bin} NOT NULL,
                        revisor nvarchar(128) {Bin} NULL, revisada nvarchar(40) {Bin} NULL, observaciones nvarchar(max) NULL)");
                Exec(c, t, "CREATE INDEX IX_correcciones_prueba ON dbo.correcciones (prueba_id)");
                Exec(c, t, "CREATE INDEX IX_correcciones_grupo ON dbo.correcciones (grupo)");
                Exec(c, t, "INSERT INTO dbo.version_esquema (version, descripcion) VALUES (5, N'Corrección de pruebas: revisiones y tabla correcciones')");
                t.Commit();
            }
            if (actual < 6)
            {
                // Versión 6 (30-11-2026): marca, modelo y serie del sensor son OPCIONALES (decisión del usuario: en planta los sensores
                // casi nunca traen esos datos). El seguimiento es por tag (instalaciones). La serie solo es única cuando existe
                // (índice filtrado). Los valores de relleno no identificaban nada y pasan a NULL («sin serie», «sin marca»):
                // series «GEN-…» (provisionales) y «NA»/«NA.»/«NA1»…, y la marca «Genérico»/«NA». Las pruebas guardan su propia copia
                // del sensor (sensor_json), así que lo que dicen los informes ya emitidos no cambia.
                using var t = c.BeginTransaction();
                Exec(c, t, "DROP INDEX UX_sensores_serie ON dbo.sensores");
                Exec(c, t, "ALTER TABLE dbo.sensores ALTER COLUMN serie nvarchar(100) NULL");
                Exec(c, t, "ALTER TABLE dbo.sensores ALTER COLUMN fabricante nvarchar(100) NULL");
                Exec(c, t, "ALTER TABLE dbo.sensores ALTER COLUMN modelo nvarchar(100) NULL");
                Exec(c, t, @"UPDATE dbo.sensores SET serie = NULL
                    WHERE serie LIKE 'GEN-%' OR LTRIM(RTRIM(serie)) IN ('', '-', N'—', 'NA', 'NA.', 'N/A', 'N.A.', 'NA1', 'S/N', 'SN')");
                Exec(c, t, @"UPDATE dbo.sensores SET fabricante = NULL WHERE LTRIM(RTRIM(fabricante)) IN ('', '-', N'—', 'NA', 'N/A', N'Genérico', 'Generico')");
                Exec(c, t, "UPDATE dbo.sensores SET modelo = NULL WHERE LTRIM(RTRIM(modelo)) IN ('', '-', N'—', 'NA', 'N/A')");
                Exec(c, t, "CREATE UNIQUE INDEX UX_sensores_serie ON dbo.sensores (fabricante, serie) WHERE serie IS NOT NULL");
                Exec(c, t, "INSERT INTO dbo.version_esquema (version, descripcion) VALUES (6, N'Sensor: marca, modelo y serie opcionales; series de relleno a NULL')");
                t.Commit();
            }
            if (actual < 7)
            {
                // Versión 7 (06-12-2026, rondas compartidas): el calendario vive en TRAZA central y esta tabla pasa a ser su copia, con los
                // mismos ids. Se agregan la unidad de la ronda (NULL = toda la central) y quién la cerró y cuándo (firma del informe general).
                using var t = c.BeginTransaction();
                Exec(c, t, $"ALTER TABLE dbo.rondas ADD unidad_gen nvarchar(20) {Bin} NULL, cerrada_por nvarchar(128) {Bin} NULL, cerrada_en nvarchar(40) {Bin} NULL");
                Exec(c, t, "INSERT INTO dbo.version_esquema (version, descripcion) VALUES (7, N'Rondas: copia del calendario central (unidad, cerrada por y cuándo)')");
                t.Commit();
            }
            if (actual < 8)
            {
                // Versión 8 (15-12-2026): anular pruebas y guardar las fotos que se reemplazan. Una prueba anulada no se borra: sale de
                // listas, rondas e informes y guarda quién, cuándo, por qué y el estado que tenía (para restaurarla). Las fotos que se
                // giran, cambian o quitan pasan antes a fotos_prueba_original (la foto que envió la Estación sigue verificable con su huella).
                using var t = c.BeginTransaction();
                Exec(c, t, "ALTER TABLE dbo.pruebas DROP CONSTRAINT CK_pruebas_estado");
                Exec(c, t, "ALTER TABLE dbo.pruebas ADD CONSTRAINT CK_pruebas_estado CHECK (estado IN ('recibida','aprobada','rechazada','simulada','anulada'))");
                Exec(c, t, $"ALTER TABLE dbo.pruebas ADD anulada_por nvarchar(128) {Bin} NULL, anulada_el nvarchar(40) {Bin} NULL, motivo_anulacion nvarchar(1000) NULL, estado_previo nvarchar(20) {Bin} NULL");
                Exec(c, t, $@"CREATE TABLE dbo.fotos_prueba_original (
                        id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_fotos_prueba_original PRIMARY KEY,
                        prueba_id nvarchar(64) {Bin} NOT NULL CONSTRAINT FK_fotos_prueba_original_pruebas REFERENCES dbo.pruebas(id),
                        n bigint NOT NULL, mime nvarchar(100) {Bin} NOT NULL, sha256 nvarchar(128) {Bin} NOT NULL, bytes bigint NOT NULL, datos varbinary(max) NOT NULL,
                        cambio nvarchar(20) {Bin} NOT NULL, motivo nvarchar(1000) NULL, cuenta nvarchar(128) {Bin} NULL, guardada nvarchar(40) {Bin} NOT NULL)");
                Exec(c, t, "CREATE INDEX IX_fotos_prueba_original ON dbo.fotos_prueba_original (prueba_id, n)");
                Exec(c, t, "INSERT INTO dbo.version_esquema (version, descripcion) VALUES (8, N'Pruebas anuladas (con motivo) y fotos originales de las que se cambian')");
                t.Commit();
            }
            if (actual < 9)
            {
                // Versión 9 (15-12-2026): copia del modo de cada tag de una ronda (incluido = agregado / de la ronda puntual; excluido = quitado
                // de una ronda completa). Las filas que ya había son de rondas puntuales: quedan «incluido».
                using var t = c.BeginTransaction();
                Exec(c, t, "ALTER TABLE dbo.ronda_tags ADD modo nvarchar(10) COLLATE Latin1_General_100_BIN2 NOT NULL CONSTRAINT DF_ronda_tags_modo DEFAULT 'incluido'");
                Exec(c, t, "INSERT INTO dbo.version_esquema (version, descripcion) VALUES (9, N'Rondas: tags agregados o quitados a mano')");
                t.Commit();
            }
            if (actual < 10)
            {
                // Versión 10 (28-12-2026, docs\PLAN_SENSORES_EN_TAG.md): los datos del sensor viven en el TAG. Los sensores dejan de ser
                // objetos: se quitan las tablas sensores e instalaciones y pruebas.sensor_id. Cada tag recibe los datos de su sensor
                // instalado (uno a uno: no había instalaciones cerradas ni sensores en más de un tag) y su historial arranca con un
                // «alta» que conserva fecha, quién y motivo de la instalación. Las pruebas guardan su copia (sensor_json): no cambian.
                // La misma marca y serie no puede estar en dos tags (índice filtrado, como antes en sensores).
                using var t = c.BeginTransaction();
                Exec(c, t, $@"ALTER TABLE dbo.tags ADD sensor_tipo nvarchar(20) {Bin} NULL, sensor_elemento nvarchar(100) NULL,
                    sensor_fabricante nvarchar(100) NULL, sensor_modelo nvarchar(100) NULL, sensor_serie nvarchar(100) NULL,
                    sensor_r0 float NULL, sensor_hilos bigint NULL, sensor_clase nvarchar(10) {Bin} NULL,
                    sensor_diametro_vaina_mm nvarchar(20) NULL, sensor_longitud_pulg nvarchar(20) NULL, sensor_insercion_pulg nvarchar(20) NULL,
                    sensor_material_vaina nvarchar(100) NULL, sensor_cabezal nvarchar(100) NULL, sensor_cable_m float NULL, sensor_r_cable_ohm float NULL,
                    sensor_rango_min float NULL, sensor_rango_max float NULL, sensor_notas nvarchar(max) NULL,
                    sensor_desde nvarchar(40) {Bin} NULL, sensor_modificado nvarchar(40) {Bin} NULL, sensor_modificado_por nvarchar(128) {Bin} NULL");
                Exec(c, t, $@"CREATE TABLE dbo.tag_sensor_historial (
                        id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_tag_sensor_historial PRIMARY KEY,
                        tid nvarchar(64) {Bin} NOT NULL CONSTRAINT FK_tag_sensor_historial_tags REFERENCES dbo.tags(tid),
                        fecha nvarchar(40) {Bin} NOT NULL, por nvarchar(128) {Bin} NULL,
                        motivo nvarchar(30) {Bin} NOT NULL CONSTRAINT CK_tag_sensor_historial_motivo
                          CHECK (motivo IN ('alta','correccion','reemplazo','otro','prueba_libre','correccion_prueba')),
                        comentario nvarchar(max) NULL, antes_json nvarchar(max) NULL, despues_json nvarchar(max) NOT NULL, prueba_id nvarchar(64) {Bin} NULL)");
                Exec(c, t, "CREATE INDEX IX_tag_sensor_historial ON dbo.tag_sensor_historial (tid, fecha)");
                Exec(c, t, @"UPDATE t SET sensor_tipo=s.tipo, sensor_elemento=s.elemento, sensor_fabricante=s.fabricante, sensor_modelo=s.modelo, sensor_serie=s.serie,
                        sensor_r0=s.r0, sensor_hilos=s.hilos, sensor_clase=s.clase, sensor_diametro_vaina_mm=s.diametro_vaina_mm,
                        sensor_longitud_pulg=s.longitud_pulg, sensor_insercion_pulg=s.insercion_pulg, sensor_material_vaina=s.material_vaina,
                        sensor_cabezal=s.cabezal, sensor_cable_m=s.cable_m, sensor_r_cable_ohm=s.r_cable_ohm, sensor_rango_min=s.rango_min,
                        sensor_rango_max=s.rango_max, sensor_notas=s.notas, sensor_desde=i.desde,
                        sensor_modificado=COALESCE(s.modificado, s.creado, i.desde), sensor_modificado_por=COALESCE(s.modificado_por, s.creado_por, i.por)
                    FROM dbo.tags t JOIN dbo.instalaciones i ON i.tid=t.tid AND i.hasta IS NULL JOIN dbo.sensores s ON s.id=i.sensor_id");
                Exec(c, t, $@"INSERT INTO dbo.tag_sensor_historial (tid, fecha, por, motivo, comentario, antes_json, despues_json)
                    SELECT i.tid, i.desde, i.por, 'alta', i.motivo, NULL,
                        (SELECT s.tipo, s.elemento, s.fabricante, s.modelo, s.serie, s.r0, s.hilos, s.clase, s.diametro_vaina_mm, s.longitud_pulg,
                                s.insercion_pulg, s.material_vaina, s.cabezal, s.cable_m, s.r_cable_ohm, s.rango_min, s.rango_max, s.notas
                         FOR JSON PATH, WITHOUT_ARRAY_WRAPPER, INCLUDE_NULL_VALUES)
                    FROM dbo.instalaciones i JOIN dbo.sensores s ON s.id=i.sensor_id ORDER BY i.desde, i.id");
                Exec(c, t, "CREATE UNIQUE INDEX UX_tags_sensor_serie ON dbo.tags (sensor_fabricante, sensor_serie) WHERE sensor_serie IS NOT NULL");
                Exec(c, t, "ALTER TABLE dbo.pruebas DROP CONSTRAINT FK_pruebas_sensores");
                Exec(c, t, "DROP INDEX IX_pruebas_sensor ON dbo.pruebas");
                Exec(c, t, "ALTER TABLE dbo.pruebas DROP COLUMN sensor_id");
                Exec(c, t, "ALTER TABLE dbo.descartes DROP COLUMN sensor_id");
                Exec(c, t, "DROP TABLE dbo.instalaciones");
                Exec(c, t, "DROP TABLE dbo.sensores");
                Exec(c, t, "INSERT INTO dbo.version_esquema (version, descripcion) VALUES (10, N'Datos del sensor en el tag con historial; sin tablas sensores ni instalaciones')");
                t.Commit();
            }
            // Las versiones siguientes van aquí: if (actual < 11) { ... VALUES (11, ...) }
        }
        public static int Version(SqlConnection c) { using var k = new SqlCommand("SELECT ISNULL(MAX(version),0) FROM dbo.version_esquema", c); return (int)k.ExecuteScalar()!; }

        static void Exec(SqlConnection c, SqlTransaction? t, string sql) { using var k = new SqlCommand(sql, c, t) { CommandTimeout = 120 }; k.ExecuteNonQuery(); }

        /* Tipos .NET de las columnas de una tabla de destino (bigint → long, float → double, nvarchar → string, varbinary → byte[]). */
        public static Dictionary<string, Type> Tipos(SqlConnection c, SqlTransaction? t, string tabla)
        {
            using var k = new SqlCommand($"SELECT TOP 0 * FROM dbo.[{tabla}]", c, t);
            using var rd = k.ExecuteReader(CommandBehavior.SchemaOnly);
            return Enumerable.Range(0, rd.FieldCount).ToDictionary(rd.GetName, rd.GetFieldType, StringComparer.Ordinal);
        }
    }

    /* ======================= Volcado: todas las tablas en memoria ======================= */
    public sealed record EsquemaVolcado(string Formato, string Sistema, string Prefijo, string[] Tablas, string[] ConIdentidad);
    public sealed class TablaVolcado(string nombre, string[] columnas)
    {
        public string Nombre { get; } = nombre;
        public string[] Columnas { get; } = columnas;
        public List<object?[]> Filas { get; } = new();
    }
    public sealed class Volcado
    {
        public string Motor { get; set; } = "";
        public string Origen { get; set; } = "";
        public string Generado { get; set; } = "";
        public List<TablaVolcado> Tablas { get; } = new();
        public TablaVolcado? Tabla(string n) => Tablas.FirstOrDefault(t => t.Nombre == n);
        public string Resumen() => $"{Tablas.Count} tablas, {Tablas.Sum(t => t.Filas.Count):N0} filas";
    }

    public static class Traspaso
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        const string Formato = "gestorct-volcado";
        /* Esquema del volcado: Gestor CT (por defecto) o Gestor CP. Así el respaldo portátil y su verificación sirven para las dos bases. */
        public static readonly EsquemaVolcado CT = new(Formato, "Gestor CT", "gestorct", BaseSqlServer.Tablas, BaseSqlServer.ConIdentidad);

        /* ---- Lectura ---- */
        // Lectura en instantánea (todas las tablas del mismo momento). Con "columnasDe" se leen solo esas columnas (para comparar).
        public static Volcado LeerSqlServer(string cs, Volcado? columnasDe = null, EsquemaVolcado? e = null)
        {
            e ??= CT;
            using var c = new SqlConnection(cs); c.Open();
            using var t = c.BeginTransaction(IsolationLevel.Snapshot);
            var v = new Volcado { Motor = "SqlServer", Origen = BaseSqlServer.Describir(cs), Generado = Db.Ahora() };
            foreach (var tabla in e.Tablas)
            {
                var tipos = BaseSqlServer.Tipos(c, t, tabla);
                var cols = columnasDe?.Tabla(tabla)?.Columnas ?? tipos.Keys.ToArray();
                if (cols.Length == 0) { v.Tablas.Add(new TablaVolcado(tabla, [])); continue; }
                foreach (var col in cols) if (!tipos.ContainsKey(col)) throw new InvalidDataException($"La tabla {tabla} de SQL Server no tiene la columna {col}.");
                Leer(c, t, $"SELECT {string.Join(", ", cols.Select(x => "[" + x + "]"))} FROM dbo.[{tabla}]", tabla, v);
            }
            t.Commit();
            return v;
        }
        static void Leer(DbConnection c, DbTransaction t, string sql, string tabla, Volcado v)
        {
            using var k = c.CreateCommand(); k.Transaction = t; k.CommandText = sql; k.CommandTimeout = 600;
            using var rd = k.ExecuteReader();
            var tv = new TablaVolcado(tabla, Enumerable.Range(0, rd.FieldCount).Select(rd.GetName).ToArray());
            while (rd.Read())
            {
                var f = new object?[rd.FieldCount];
                for (var i = 0; i < f.Length; i++)
                    f[i] = rd.IsDBNull(i) ? null : rd.GetValue(i) switch { int n => (long)n, short n => (long)n, byte n => (long)n, float x => (double)x, var o => o };
                tv.Filas.Add(f);
            }
            v.Tablas.Add(tv);
        }

        /* ---- Carga en SQL Server: conserva los id (KeepIdentity) y revisa llaves foráneas y CHECK (CheckConstraints) ---- */
        public static List<string> Cargar(string cs, Volcado v, bool reemplazar, EsquemaVolcado? e = null)
        {
            e ??= CT;
            var avisos = new List<string>();
            using var c = new SqlConnection(cs); c.Open();
            using var t = c.BeginTransaction();
            long hay = 0;
            foreach (var tabla in e.Tablas) { using var k = new SqlCommand($"SELECT COUNT_BIG(*) FROM dbo.[{tabla}]", c, t); hay += (long)k.ExecuteScalar()!; }
            if (hay > 0 && !reemplazar) throw new InvalidOperationException($"La base de SQL Server ya tiene datos ({hay:N0} filas). Use --reemplazar para borrarlos y cargar de nuevo.");
            if (hay > 0) foreach (var tabla in e.Tablas.Reverse()) { using var k = new SqlCommand($"DELETE FROM dbo.[{tabla}]", c, t) { CommandTimeout = 600 }; k.ExecuteNonQuery(); }
            foreach (var tabla in e.Tablas)
            {
                var tv = v.Tabla(tabla);
                if (tv == null || tv.Filas.Count == 0) continue;
                var tipos = BaseSqlServer.Tipos(c, t, tabla);
                var dt = new DataTable(tabla);
                foreach (var col in tv.Columnas)
                {
                    if (!tipos.TryGetValue(col, out var tipo)) throw new InvalidDataException($"La tabla {tabla} de SQL Server no tiene la columna {col}.");
                    dt.Columns.Add(col, tipo);
                }
                var raros = 0;
                foreach (var f in tv.Filas)
                {
                    var row = dt.NewRow();
                    for (var i = 0; i < tv.Columnas.Length; i++)
                    {
                        var x = Convertir(f[i], dt.Columns[i].DataType);
                        if (x is DBNull && f[i] is double) raros++;
                        row[i] = x;
                    }
                    dt.Rows.Add(row);
                }
                if (raros > 0) avisos.Add($"{tabla}: {raros} valores no finitos (infinito) quedaron como NULL: SQL Server no los admite.");
                using var bc = new SqlBulkCopy(c, SqlBulkCopyOptions.KeepIdentity | SqlBulkCopyOptions.CheckConstraints, t)
                    { DestinationTableName = $"dbo.[{tabla}]", BulkCopyTimeout = 600, BatchSize = 5000 };
                foreach (DataColumn col in dt.Columns) bc.ColumnMappings.Add(col.ColumnName, col.ColumnName);
                bc.WriteToServer(dt);
            }
            t.Commit();
            return avisos;
        }
        // Valor del volcado (JSON) → tipo de la columna de destino.
        static object Convertir(object? v, Type tipo)
        {
            if (v is null or DBNull) return DBNull.Value;
            if (tipo == typeof(byte[])) return v is string s ? Convert.FromBase64String(s) : (byte[])v;
            if (tipo == typeof(double)) { var d = Convert.ToDouble(v, Inv); return double.IsFinite(d) ? d : DBNull.Value; }
            if (tipo == typeof(long)) return v is double d2 && d2 != Math.Floor(d2) ? throw new InvalidDataException($"Valor con decimales ({d2}) en una columna entera.") : Convert.ToInt64(v, Inv);
            if (tipo == typeof(string)) return v is double d3 ? d3.ToString("R", Inv) : Convert.ToString(v, Inv)!;
            return Convert.ChangeType(v, tipo, Inv);
        }

        /* ---- Verificación: por tabla, cantidad de filas y huella SHA-256 del contenido (independiente del orden de las filas) ---- */
        public static Dictionary<string, (long filas, string huella)> Huellas(Volcado v, Func<string, Dictionary<string, Type>> tipos, EsquemaVolcado? e = null)
        {
            e ??= CT;
            var r = new Dictionary<string, (long, string)>();
            foreach (var tabla in e.Tablas)
            {
                var tv = v.Tabla(tabla);
                if (tv == null) { r[tabla] = (0, "-"); continue; }
                var tp = tipos(tabla);
                var claves = new List<string>(tv.Filas.Count);
                foreach (var f in tv.Filas)
                {
                    var sb = new StringBuilder();
                    for (var i = 0; i < tv.Columnas.Length; i++)
                    {
                        var x = tp.TryGetValue(tv.Columnas[i], out var tipo) ? Convertir(f[i], tipo) : f[i] ?? DBNull.Value;
                        sb.Append(tv.Columnas[i]).Append('=').Append(x switch
                        {
                            DBNull => "n", long n => "i:" + n.ToString(Inv), double d => "r:" + d.ToString("R", Inv),
                            string s => "s" + s.Length.ToString(Inv) + ":" + s, byte[] b => "b:" + Convert.ToHexString(SHA256.HashData(b)),
                            var o => "?" + Convert.ToString(o, Inv)
                        }).Append('\u001f');
                    }
                    claves.Add(sb.ToString());
                }
                claves.Sort(StringComparer.Ordinal);
                r[tabla] = (tv.Filas.Count, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\u001e", claves))))[..16].ToLowerInvariant());
            }
            return r;
        }
        /* Compara un volcado de origen con lo que quedó en SQL Server. Escribe la tabla de resultados; devuelve true si todo coincide. */
        public static bool Verificar(Volcado origen, string cs, TextWriter o, EsquemaVolcado? e = null)
        {
            e ??= CT;
            var destino = LeerSqlServer(cs, origen, e);
            using var c = new SqlConnection(cs); c.Open();
            var cache = new Dictionary<string, Dictionary<string, Type>>();
            Dictionary<string, Type> Tp(string tabla) => cache.TryGetValue(tabla, out var x) ? x : cache[tabla] = BaseSqlServer.Tipos(c, null, tabla);
            var a = Huellas(origen, Tp, e); var b = Huellas(destino, Tp, e);
            var ok = true;
            o.WriteLine($"  {"Tabla",-20} {"Origen",9} {"Destino",9}  Contenido");
            foreach (var tabla in e.Tablas)
            {
                var igual = a[tabla].filas == b[tabla].filas && a[tabla].huella == b[tabla].huella;
                ok &= igual;
                o.WriteLine($"  {tabla,-20} {a[tabla].filas,9:N0} {b[tabla].filas,9:N0}  {(igual ? "igual (" + b[tabla].huella + ")" : "DISTINTO: origen " + a[tabla].huella + " · destino " + b[tabla].huella)}");
            }
            // Los contadores de identidad deben quedar por encima del id más alto: así un registro nuevo nunca choca con uno importado.
            foreach (var tabla in e.ConIdentidad)
            {
                using var k = new SqlCommand($"SELECT CAST(ISNULL(IDENT_CURRENT('dbo.{tabla}'),0) AS bigint), ISNULL(MAX(id),0) FROM dbo.[{tabla}]", c);
                using var rd = k.ExecuteReader(); rd.Read();
                long actual = rd.GetInt64(0), max = rd.GetInt64(1);
                if (actual < max) { ok = false; o.WriteLine($"  ERROR: el contador de identidad de {tabla} ({actual}) está por debajo del id más alto ({max})."); }
            }
            o.WriteLine(ok ? "  Verificación: todo coincide." : "  Verificación: HAY DIFERENCIAS.");
            return ok;
        }

        /* ---- Respaldo portátil (.json.gz): se restaura con "importar-respaldo" en cualquier SQL Server 2017 o posterior ---- */
        public static void Escribir(Volcado v, string archivo, EsquemaVolcado? e = null)
        {
            e ??= CT;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(archivo))!);
            var tmp = archivo + ".tmp";
            using (var fs = File.Create(tmp))
            using (Stream z = archivo.EndsWith(".gz", StringComparison.OrdinalIgnoreCase) ? new GZipStream(fs, CompressionLevel.Optimal) : fs)
            using (var w = new Utf8JsonWriter(z))
            {
                w.WriteStartObject();
                w.WriteString("formato", e.Formato); w.WriteNumber("version", 1);
                w.WriteString("motor", v.Motor); w.WriteString("origen", v.Origen); w.WriteString("generado", v.Generado);
                w.WriteStartArray("tablas");
                foreach (var tv in v.Tablas)
                {
                    w.WriteStartObject(); w.WriteString("nombre", tv.Nombre);
                    w.WriteStartArray("columnas"); foreach (var col in tv.Columnas) w.WriteStringValue(col); w.WriteEndArray();
                    w.WriteStartArray("filas");
                    foreach (var f in tv.Filas)
                    {
                        w.WriteStartArray();
                        foreach (var x in f)
                            switch (x)
                            {
                                case null: w.WriteNullValue(); break;
                                case long n: w.WriteNumberValue(n); break;
                                case double d when double.IsFinite(d): w.WriteNumberValue(d); break;
                                case double: w.WriteNullValue(); break;
                                case string s: w.WriteStringValue(s); break;
                                case byte[] b: w.WriteBase64StringValue(b); break;
                                default: w.WriteStringValue(Convert.ToString(x, Inv)); break;
                            }
                        w.WriteEndArray();
                    }
                    w.WriteEndArray(); w.WriteEndObject();
                }
                w.WriteEndArray(); w.WriteEndObject();
            }
            File.Move(tmp, archivo, true);
        }
        public static Volcado LeerArchivo(string archivo, EsquemaVolcado? e = null)
        {
            e ??= CT;
            using var fs = File.OpenRead(archivo);
            using Stream z = archivo.EndsWith(".gz", StringComparison.OrdinalIgnoreCase) ? new GZipStream(fs, CompressionMode.Decompress) : fs;
            using var doc = JsonDocument.Parse(z);
            var r = doc.RootElement;
            if (!r.TryGetProperty("formato", out var fm) || fm.GetString() != e.Formato) throw new InvalidDataException($"El archivo no es un respaldo del {e.Sistema}.");
            var v = new Volcado { Motor = r.GetProperty("motor").GetString() ?? "", Origen = archivo, Generado = r.GetProperty("generado").GetString() ?? "" };
            foreach (var te in r.GetProperty("tablas").EnumerateArray())
            {
                var nombre = te.GetProperty("nombre").GetString()!;
                if (!e.Tablas.Contains(nombre)) throw new InvalidDataException("Tabla desconocida en el respaldo: " + nombre);
                var tv = new TablaVolcado(nombre, te.GetProperty("columnas").EnumerateArray().Select(x => x.GetString()!).ToArray());
                foreach (var fe in te.GetProperty("filas").EnumerateArray())
                    tv.Filas.Add(fe.EnumerateArray().Select(x => x.ValueKind switch
                    {
                        JsonValueKind.Null => null,
                        JsonValueKind.String => (object?)x.GetString(),
                        JsonValueKind.Number => x.TryGetInt64(out var n) ? n : x.GetDouble(),
                        _ => throw new InvalidDataException($"Valor no esperado en {nombre}: {x.GetRawText()}")
                    }).ToArray());
                v.Tablas.Add(tv);
            }
            return v;
        }
        public static string? Respaldar(string cs, string dir, EsquemaVolcado? e = null)
        {
            e ??= CT;
            var f = Path.Combine(dir, $"{e.Prefijo}_{DateTime.Now:yyyyMMdd_HHmm}.json.gz");
            if (File.Exists(f)) return null;
            Escribir(LeerSqlServer(cs, null, e), f, e); return f;
        }
    }
}
