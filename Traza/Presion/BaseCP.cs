// Gestor CP · base propia en SQL Server (Express en la PC; la instancia de TI más adelante).
// - Base "GestorCP" (pruebas: "GestorCP_prueba"). Nunca la de TRAZA (GestorTags), la del Gestor CT ni un servidor del Historian.
// - Migraciones versionadas en dbo.version_esquema; cada versión se aplica una sola vez.
// - Mismas convenciones que el Gestor CT: enteros bigint (0/1 como números), decimales float, fechas como texto ISO-8601
//   (AAAA-MM-DD o AAAA-MM-DDTHH:MM:SS.fffZ) y claves/códigos con intercalación binaria.
// - Solo T-SQL compatible con SQL Server 2017 (nivel 140).
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace GestorCP;

public static class BaseCP
{
    const string Bin = "COLLATE Latin1_General_100_BIN2";

    /* Tablas en orden de carga (las referenciadas primero): respaldos y comparaciones. */
    public static readonly string[] Tablas =
        { "usuarios", "plantillas", "tags", "tag_sensor_historial", "patrones", "rondas", "ronda_tags", "pruebas", "pruebas_crudo", "puntos",
          "presostato_resultados", "fotos_prueba", "descartes", "envios", "bitacora" };
    public static readonly string[] ConIdentidad = { "plantillas", "tag_sensor_historial", "patrones", "envios", "bitacora" };
    /* Respaldo portátil (.json.gz) con el mismo formato y la misma verificación que el Gestor CT (GestorCT.Traspaso). */
    public static readonly GestorCT.EsquemaVolcado Esquema = new("gestorcp-volcado", "Gestor CP", "gestorcp", Tablas, ConIdentidad);

    public static string Preparar(string conexion)
    {
        if (string.IsNullOrWhiteSpace(conexion)) throw new InvalidOperationException("Falta GestorCP:ConexionSql.");
        var b = new SqlConnectionStringBuilder(conexion);
        var db = b.InitialCatalog ?? "";
        if (b.DataSource.Contains("HISTORIAN", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("La base del Gestor CP no puede estar en un servidor del Historian: " + b.DataSource);
        // Cada sistema tiene su propia base: el Gestor CP solo usa bases que empiecen con «GestorCP».
        if (!Regex.IsMatch(db, "^GestorCP[A-Za-z0-9_]{0,40}$"))
            throw new InvalidOperationException($"Nombre de base no válido para el Gestor CP: '{db}'. Debe empezar con «GestorCP» (por ejemplo GestorCP o GestorCP_prueba).");
        if (string.IsNullOrEmpty(b.ApplicationName) || b.ApplicationName.StartsWith("Core Microsoft SqlClient", StringComparison.Ordinal)) b.ApplicationName = "GestorCP";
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
              ALTER DATABASE [{db}] SET READ_COMMITTED_SNAPSHOT ON;
            END;
            -- Lectura en instantánea: el respaldo lee todas las tablas del mismo momento (como el Gestor CT).
            IF (SELECT snapshot_isolation_state FROM sys.databases WHERE name = N'{db}') = 0
              ALTER DATABASE [{db}] SET ALLOW_SNAPSHOT_ISOLATION ON;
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
            using var t = c.BeginTransaction();
            foreach (var sql in new[]
            {
                // Copia local de las personas que usaron el módulo (nombre para mostrar). El rol lo decide la lista central de TRAZA.
                $@"CREATE TABLE dbo.usuarios (
                    cuenta nvarchar(128) {Bin} NOT NULL CONSTRAINT PK_usuarios PRIMARY KEY,
                    nombre nvarchar(200) NULL, correo nvarchar(200) NULL, rol nvarchar(20) {Bin} NOT NULL, creado nvarchar(40) {Bin} NULL, ultima nvarchar(40) {Bin} NULL)",
                // Plantillas de puntos: fracciones del rango en el orden de la prueba (suben y bajan). Una es la de por defecto.
                $@"CREATE TABLE dbo.plantillas (
                    id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_plantillas PRIMARY KEY,
                    nombre nvarchar(100) NOT NULL, puntos_json nvarchar(max) NOT NULL,
                    por_defecto bigint NOT NULL CONSTRAINT DF_plantillas_por_defecto DEFAULT 0,
                    activo bigint NOT NULL CONSTRAINT DF_plantillas_activo DEFAULT 1,
                    creado nvarchar(40) {Bin} NULL, creado_por nvarchar(128) {Bin} NULL)",
                "CREATE UNIQUE INDEX UX_plantillas_nombre ON dbo.plantillas (nombre)",
                // Copia de referencia de los tags de TRAZA (API v1). clase: 'transmisor' (unidad bar) o 'candidato' (sin unidad y con
                // «PRES» en el nombre o la descripción: posible presostato). es_presostato: NULL = sin revisar, 1 = sí, 0 = no.
                // en_fuente = 0 si el tag ya no sale en la API con esos criterios (no se borra: puede tener historial).
                $@"CREATE TABLE dbo.tags (
                    tid nvarchar(64) {Bin} NOT NULL CONSTRAINT PK_tags PRIMARY KEY,
                    tag nvarchar(400) {Bin} NOT NULL, nombre_propuesto nvarchar(400) {Bin} NULL, central nvarchar(100) {Bin} NULL, unidad_gen nvarchar(20) {Bin} NULL,
                    descripcion nvarchar(max) NULL, unidad nvarchar(50) NULL, min_eu float NULL, max_eu float NULL,
                    clase nvarchar(20) {Bin} NOT NULL CONSTRAINT CK_tags_clase CHECK (clase IN ('transmisor','candidato')),
                    es_presostato bigint NULL, baja bigint NOT NULL CONSTRAINT DF_tags_baja DEFAULT 0,
                    en_fuente bigint NOT NULL CONSTRAINT DF_tags_en_fuente DEFAULT 1,
                    aplica bigint NOT NULL CONSTRAINT DF_tags_aplica DEFAULT 1, motivo_no_aplica nvarchar(max) NULL,
                    plantilla_id bigint NULL CONSTRAINT FK_tags_plantillas REFERENCES dbo.plantillas(id),
                    sincronizado nvarchar(40) {Bin} NULL)",
                // Sensores con los datos de PLACA y hoja técnica (rango y exactitud: de aquí sale la prueba; los rangos del Historian no se usan).
                $@"CREATE TABLE dbo.sensores (
                    id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_sensores PRIMARY KEY,
                    tipo nvarchar(20) {Bin} NOT NULL CONSTRAINT CK_sensores_tipo CHECK (tipo IN ('transmisor','presostato')),
                    marca nvarchar(100) NULL, modelo nvarchar(100) NULL, serie nvarchar(100) NULL,
                    unidad nvarchar(10) {Bin} NOT NULL CONSTRAINT DF_sensores_unidad DEFAULT 'bar',
                    rango_min float NULL, rango_max float NULL, salida nvarchar(40) NULL, exactitud_pct float NULL, tolerancia_pct float NULL,
                    ajustable bigint NOT NULL CONSTRAINT DF_sensores_ajustable DEFAULT 0, hart bigint NOT NULL CONSTRAINT DF_sensores_hart DEFAULT 0,
                    punto_disparo float NULL, sube bigint NULL, normal_cerrado bigint NULL, tolerancia_disparo float NULL, banda_min float NULL, banda_max float NULL,
                    notas nvarchar(max) NULL, creado nvarchar(40) {Bin} NULL, creado_por nvarchar(128) {Bin} NULL, modificado nvarchar(40) {Bin} NULL, modificado_por nvarchar(128) {Bin} NULL)",
                "CREATE UNIQUE INDEX UX_sensores_serie ON dbo.sensores (marca, serie) WHERE serie IS NOT NULL",
                $@"CREATE TABLE dbo.instalaciones (
                    id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_instalaciones PRIMARY KEY,
                    tid nvarchar(64) {Bin} NOT NULL CONSTRAINT FK_instalaciones_tags REFERENCES dbo.tags(tid),
                    sensor_id bigint NOT NULL CONSTRAINT FK_instalaciones_sensores REFERENCES dbo.sensores(id),
                    desde nvarchar(40) {Bin} NOT NULL, hasta nvarchar(40) {Bin} NULL, motivo nvarchar(max) NULL, motivo_retiro nvarchar(max) NULL, por nvarchar(128) {Bin} NULL)",
                "CREATE UNIQUE INDEX UX_instalaciones_tag ON dbo.instalaciones (tid) WHERE hasta IS NULL",
                "CREATE UNIQUE INDEX UX_instalaciones_sensor ON dbo.instalaciones (sensor_id) WHERE hasta IS NULL",
                // Patrones: calibradores (754), módulos de presión (750P), bombas, manómetros. Una fila por certificado.
                $@"CREATE TABLE dbo.patrones (
                    id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_patrones PRIMARY KEY,
                    tipo nvarchar(40) {Bin} NOT NULL CONSTRAINT CK_patrones_tipo CHECK (tipo IN ('calibrador','modulo_presion','bomba','manometro','otro')),
                    marca nvarchar(100) NULL, modelo nvarchar(100) NULL, serie nvarchar(100) NOT NULL, descripcion nvarchar(400) NULL,
                    rango_min float NULL, rango_max float NULL, unidad nvarchar(10) NULL, exactitud nvarchar(200) NULL,
                    certificado nvarchar(200) NULL, laboratorio nvarchar(200) NULL, fecha_cal nvarchar(40) {Bin} NULL, vence nvarchar(40) {Bin} NULL,
                    activo bigint NOT NULL CONSTRAINT DF_patrones_activo DEFAULT 1, notas nvarchar(max) NULL,
                    creado nvarchar(40) {Bin} NULL, creado_por nvarchar(128) {Bin} NULL, modificado nvarchar(40) {Bin} NULL, modificado_por nvarchar(128) {Bin} NULL)",
                "CREATE INDEX IX_patrones_serie ON dbo.patrones (serie, fecha_cal)",
                // Pruebas enviadas por la Estación. fase: verificacion (solo se verifica), as_found / as_left (sensor ajustable).
                // ronda_id: ronda del calendario central de TRAZA (fase 1b); sin llave foránea porque vive en otra base.
                $@"CREATE TABLE dbo.pruebas (
                    id nvarchar(64) {Bin} NOT NULL CONSTRAINT PK_pruebas PRIMARY KEY,
                    tipo nvarchar(20) {Bin} NOT NULL CONSTRAINT CK_pruebas_tipo CHECK (tipo IN ('transmisor','presostato')),
                    fase nvarchar(20) {Bin} NOT NULL CONSTRAINT CK_pruebas_fase CHECK (fase IN ('verificacion','as_found','as_left')),
                    sensor_id bigint NOT NULL CONSTRAINT FK_pruebas_sensores REFERENCES dbo.sensores(id),
                    tid nvarchar(64) {Bin} NULL CONSTRAINT FK_pruebas_tags REFERENCES dbo.tags(tid),
                    tag_nombre nvarchar(400) {Bin} NULL, central nvarchar(100) {Bin} NULL, ronda_id bigint NULL,
                    tecnico nvarchar(128) {Bin} NOT NULL, estacion nvarchar(200) NULL, version_estacion nvarchar(40) NULL,
                    inicio nvarchar(40) {Bin} NOT NULL, fin nvarchar(40) {Bin} NULL,
                    simulada bigint NOT NULL CONSTRAINT DF_pruebas_simulada DEFAULT 0,
                    equipo_json nvarchar(max) NULL, config_json nvarchar(max) NULL, sensor_json nvarchar(max) NULL, ficha_json nvarchar(max) NULL,
                    patrones_json nvarchar(max) NULL, resultado_754_json nvarchar(max) NULL,
                    resultado nvarchar(20) {Bin} NOT NULL CONSTRAINT CK_pruebas_resultado CHECK (resultado IN ('cumple','no_cumple','sin_veredicto')),
                    error_max_pct float NULL, histeresis_max_pct float NULL, n_puntos bigint NULL,
                    hash nvarchar(128) {Bin} NOT NULL, bytes bigint NULL, recibida nvarchar(40) {Bin} NOT NULL,
                    estado nvarchar(20) {Bin} NOT NULL CONSTRAINT DF_pruebas_estado DEFAULT 'recibida'
                      CONSTRAINT CK_pruebas_estado CHECK (estado IN ('recibida','aprobada','rechazada','simulada')),
                    revisor nvarchar(128) {Bin} NULL, revisada nvarchar(40) {Bin} NULL, observaciones nvarchar(max) NULL, notas nvarchar(max) NULL)",
                "CREATE INDEX IX_pruebas_tid ON dbo.pruebas (tid, inicio)",
                "CREATE INDEX IX_pruebas_sensor ON dbo.pruebas (sensor_id, inicio)",
                // El cuerpo recibido, tal cual y comprimido: su SHA-256 es la huella del acuse.
                $@"CREATE TABLE dbo.pruebas_crudo (
                    prueba_id nvarchar(64) {Bin} NOT NULL CONSTRAINT PK_pruebas_crudo PRIMARY KEY CONSTRAINT FK_pruebas_crudo_pruebas REFERENCES dbo.pruebas(id),
                    cuerpo_gz varbinary(max) NOT NULL)",
                // Puntos de un transmisor: lo medido (presión del módulo y corriente) y lo calculado por el servidor.
                $@"CREATE TABLE dbo.puntos (
                    prueba_id nvarchar(64) {Bin} NOT NULL CONSTRAINT FK_puntos_pruebas REFERENCES dbo.pruebas(id),
                    n bigint NOT NULL, sentido nvarchar(10) {Bin} NULL, nominal_pct float NULL, presion float NULL,
                    salida_esperada float NULL, salida float NULL, error_pct float NULL, error_unid float NULL, tolerancia_pct float NULL, cumple bigint NULL,
                    CONSTRAINT PK_puntos PRIMARY KEY (prueba_id, n))",
                $@"CREATE TABLE dbo.presostato_resultados (
                    prueba_id nvarchar(64) {Bin} NOT NULL CONSTRAINT PK_presostato_resultados PRIMARY KEY CONSTRAINT FK_presostato_resultados_pruebas REFERENCES dbo.pruebas(id),
                    punto_disparo float NULL, sube bigint NULL, normal_cerrado bigint NULL, tolerancia float NULL, banda_min float NULL, banda_max float NULL,
                    disparo float NULL, reposicion float NULL, banda_muerta float NULL, error_disparo float NULL, cumple_disparo bigint NULL, cumple_banda bigint NULL)",
                $@"CREATE TABLE dbo.fotos_prueba (
                    prueba_id nvarchar(64) {Bin} NOT NULL CONSTRAINT FK_fotos_prueba_pruebas REFERENCES dbo.pruebas(id),
                    n bigint NOT NULL, mime nvarchar(100) {Bin} NOT NULL, sha256 nvarchar(128) {Bin} NOT NULL, bytes bigint NOT NULL, datos varbinary(max) NOT NULL,
                    CONSTRAINT PK_fotos_prueba PRIMARY KEY (prueba_id, n))",
                $@"CREATE TABLE dbo.envios (
                    id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_envios PRIMARY KEY,
                    prueba_id nvarchar(200) {Bin} NULL, recibido nvarchar(40) {Bin} NULL, hash nvarchar(128) {Bin} NULL, bytes bigint NULL,
                    cuenta nvarchar(128) {Bin} NULL, resultado nvarchar(max) NULL)",
                $@"CREATE TABLE dbo.bitacora (
                    id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_bitacora PRIMARY KEY,
                    at nvarchar(40) {Bin} NOT NULL, cuenta nvarchar(128) {Bin} NULL, accion nvarchar(100) {Bin} NOT NULL, objeto nvarchar(max) NULL, detalle nvarchar(max) NULL)",
                // Plantillas iniciales: la de 5 puntos que sube y baja es la de por defecto (decisión del 2026-12-04).
                @"INSERT INTO dbo.plantillas (nombre, puntos_json, por_defecto, creado, creado_por) VALUES
                    (N'5 puntos, sube y baja', N'[0,0.25,0.5,0.75,1,0.75,0.5,0.25,0]', 1, CONVERT(nvarchar(40), SYSUTCDATETIME(), 127) + 'Z', 'sistema'),
                    (N'3 puntos, sube y baja', N'[0,0.5,1,0.5,0]', 0, CONVERT(nvarchar(40), SYSUTCDATETIME(), 127) + 'Z', 'sistema'),
                    (N'6 puntos, sube y baja', N'[0,0.2,0.4,0.6,0.8,1,0.8,0.6,0.4,0.2,0]', 0, CONVERT(nvarchar(40), SYSUTCDATETIME(), 127) + 'Z', 'sistema')",
                "INSERT INTO dbo.version_esquema (version, descripcion) VALUES (1, N'Esquema inicial del Gestor CP')",
            }) Exec(c, t, sql);
            t.Commit();
        }
        if (actual < 2)
        {
            // Rondas compartidas (fase 1b, 06-12-2026): copia del calendario central de TRAZA con los mismos ids. ronda_auto = 1 si la
            // ronda de la prueba la eligió el servidor por fecha (se recalcula cuando el calendario cambia); 0 si la mandó la Estación.
            using var t = c.BeginTransaction();
            foreach (var sql in new[]
            {
                $@"CREATE TABLE dbo.rondas (
                    id bigint NOT NULL CONSTRAINT PK_rondas PRIMARY KEY,
                    central nvarchar(100) {Bin} NOT NULL, unidad_gen nvarchar(20) {Bin} NULL, nombre nvarchar(200) NOT NULL,
                    inicio nvarchar(40) {Bin} NOT NULL, fin nvarchar(40) {Bin} NOT NULL, tipo nvarchar(20) {Bin} NOT NULL, tecnicos nvarchar(max) {Bin} NULL, notas nvarchar(max) NULL,
                    cerrada bigint NOT NULL, cerrada_por nvarchar(128) {Bin} NULL, cerrada_en nvarchar(40) {Bin} NULL, modificado nvarchar(40) {Bin} NULL)",
                $@"CREATE TABLE dbo.ronda_tags (
                    ronda_id bigint NOT NULL CONSTRAINT FK_ronda_tags_rondas REFERENCES dbo.rondas(id) ON DELETE CASCADE,
                    tid nvarchar(64) {Bin} NOT NULL, CONSTRAINT PK_ronda_tags PRIMARY KEY (ronda_id, tid))",
                "ALTER TABLE dbo.pruebas ADD ronda_auto bigint NOT NULL CONSTRAINT DF_pruebas_ronda_auto DEFAULT 1",
                "CREATE INDEX IX_pruebas_ronda ON dbo.pruebas (ronda_id)",
                "INSERT INTO dbo.version_esquema (version, descripcion) VALUES (2, N'Rondas: copia del calendario central')",
            }) Exec(c, t, sql);
            t.Commit();
        }
        if (actual < 3)
        {
            // Regla «fuera de ronda» (fase 3, 07-12-2026): una prueba de un tag que no está en una ronda de ese día se acepta solo con motivo.
            using var t = c.BeginTransaction();
            foreach (var sql in new[]
            {
                "ALTER TABLE dbo.pruebas ADD fuera_ronda bigint NOT NULL CONSTRAINT DF_pruebas_fuera_ronda DEFAULT 0",
                "ALTER TABLE dbo.pruebas ADD motivo_fuera_ronda nvarchar(1000) NULL",
                "INSERT INTO dbo.version_esquema (version, descripcion) VALUES (3, N'Pruebas fuera de ronda (con motivo)')",
            }) Exec(c, t, sql);
            t.Commit();
        }
        if (actual < 4)
        {
            // Avisos de descarte (09-12-2026): la Estación avisa cada prueba hecha y NO enviada, con su motivo. Igual que en el Gestor CT;
            // el ingeniero los ve en el tag y al revisar una prueba (descartes del mismo tag en los 30 días anteriores).
            using var t = c.BeginTransaction();
            foreach (var sql in new[]
            {
                $@"CREATE TABLE dbo.descartes (
                    prueba_id nvarchar(64) {Bin} NOT NULL CONSTRAINT PK_descartes PRIMARY KEY,
                    tid nvarchar(64) {Bin} NULL, tag_nombre nvarchar(400) {Bin} NULL, central nvarchar(100) {Bin} NULL,
                    sensor_id bigint NULL, sensor nvarchar(400) NULL, tecnico nvarchar(128) {Bin} NOT NULL, estacion nvarchar(200) NULL,
                    inicio nvarchar(40) {Bin} NULL, fin nvarchar(40) {Bin} NULL, descartada nvarchar(40) {Bin} NULL,
                    tipo nvarchar(20) {Bin} NULL, fase nvarchar(20) {Bin} NULL, resultado nvarchar(20) {Bin} NULL,
                    simulada bigint NOT NULL CONSTRAINT DF_descartes_simulada DEFAULT 0, n_puntos bigint NULL, error_max_pct float NULL,
                    ronda_id bigint NULL, motivo nvarchar(1000) NOT NULL, origen nvarchar(20) {Bin} NOT NULL, hash nvarchar(128) {Bin} NULL,
                    recibido nvarchar(40) {Bin} NOT NULL)",
                "CREATE INDEX IX_descartes_tid ON dbo.descartes (tid, inicio)",
                "INSERT INTO dbo.version_esquema (version, descripcion) VALUES (4, N'Avisos de descarte de la Estación')",
            }) Exec(c, t, sql);
            t.Commit();
        }
        if (actual < 5)
        {
            // Puntos manuales por tag (10-12-2026): fracciones del rango en el orden de la prueba, escritas a mano para ese tag.
            // Si el tag tiene puntos manuales, mandan sobre la plantilla (plantilla_id queda en NULL).
            using var t = c.BeginTransaction();
            foreach (var sql in new[]
            {
                "ALTER TABLE dbo.tags ADD puntos_json nvarchar(max) NULL",
                "INSERT INTO dbo.version_esquema (version, descripcion) VALUES (5, N'Puntos de prueba manuales por tag')",
            }) Exec(c, t, sql);
            t.Commit();
        }
        if (actual < 6)
        {
            // Rango de operación del sensor (10-12-2026): donde trabaja en el sistema, en bar. Solo se registra: la prueba sigue usando
            // el rango técnico (de placa), rango_min/rango_max.
            using var t = c.BeginTransaction();
            foreach (var sql in new[]
            {
                "ALTER TABLE dbo.sensores ADD operacion_min float NULL, operacion_max float NULL",
                "INSERT INTO dbo.version_esquema (version, descripcion) VALUES (6, N'Rango de operación del sensor')",
            }) Exec(c, t, sql);
            t.Commit();
        }
        if (actual < 7)
        {
            // Alimentación del lazo (10-12-2026): 1 = el 754 alimenta el transmisor con 24 V; 0 = el transmisor tiene su propia fuente
            // y el 754 solo mide los mA. La Estación lo usa al armar la tarea del 754.
            using var t = c.BeginTransaction();
            foreach (var sql in new[]
            {
                "ALTER TABLE dbo.sensores ADD lazo_754 bigint NOT NULL CONSTRAINT DF_sensores_lazo_754 DEFAULT 1",
                "INSERT INTO dbo.version_esquema (version, descripcion) VALUES (7, N'Alimentación del lazo por el 754 (sí/no)')",
            }) Exec(c, t, sql);
            t.Commit();
        }
        if (actual < 8)
        {
            // Clase puesta a mano (11-12-2026): un tag sin unidad en el Historian que en campo es un transmisor 4-20 mA.
            // La sincronización con TRAZA no la cambia (clase = COALESCE(clase_manual, ...)).
            using var t = c.BeginTransaction();
            foreach (var sql in new[]
            {
                "ALTER TABLE dbo.tags ADD clase_manual nvarchar(20) NULL",
                "INSERT INTO dbo.version_esquema (version, descripcion) VALUES (8, N'Clase del tag puesta a mano (transmisor sin unidad)')",
            }) Exec(c, t, sql);
            t.Commit();
        }
        if (actual < 9)
        {
            // Versión 9 (15-12-2026): anular pruebas y guardar las fotos que se reemplazan. Una prueba anulada no se borra: sale de
            // listas, rondas e informes y guarda quién, cuándo, por qué y el estado que tenía (para restaurarla). Las fotos que se
            // giran, cambian o quitan pasan antes a fotos_prueba_original (la foto que envió la Estación sigue verificable con su huella).
            using var t = c.BeginTransaction();
            Exec(c, t, "ALTER TABLE dbo.pruebas DROP CONSTRAINT CK_pruebas_estado");
            Exec(c, t, "ALTER TABLE dbo.pruebas ADD CONSTRAINT CK_pruebas_estado CHECK (estado IN ('recibida','aprobada','rechazada','simulada','anulada'))");
            Exec(c, t, $"ALTER TABLE dbo.pruebas ADD anulada_por nvarchar(128) {Bin} NULL, anulada_el nvarchar(40) {Bin} NULL, motivo_anulacion nvarchar(1000) NULL, estado_previo nvarchar(20) {Bin} NULL");
            Exec(c, t, "ALTER TABLE dbo.pruebas ADD rev int NOT NULL CONSTRAINT DF_pruebas_rev DEFAULT 0");
            Exec(c, t, $@"CREATE TABLE dbo.fotos_prueba_original (
                    id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_fotos_prueba_original PRIMARY KEY,
                    prueba_id nvarchar(64) {Bin} NOT NULL CONSTRAINT FK_fotos_prueba_original_pruebas REFERENCES dbo.pruebas(id),
                    n bigint NOT NULL, mime nvarchar(100) {Bin} NOT NULL, sha256 nvarchar(128) {Bin} NOT NULL, bytes bigint NOT NULL, datos varbinary(max) NOT NULL,
                    cambio nvarchar(20) {Bin} NOT NULL, motivo nvarchar(1000) NULL, cuenta nvarchar(128) {Bin} NULL, guardada nvarchar(40) {Bin} NOT NULL)");
            Exec(c, t, "CREATE INDEX IX_fotos_prueba_original ON dbo.fotos_prueba_original (prueba_id, n)");
            Exec(c, t, "INSERT INTO dbo.version_esquema (version, descripcion) VALUES (9, N'Pruebas anuladas (con motivo) y fotos originales de las que se cambian')");
            t.Commit();
        }
        if (actual < 10)
        {
            // Versión 10 (15-12-2026): copia del modo de cada tag de una ronda (incluido = agregado / de la ronda puntual; excluido = quitado
            // de una ronda completa). Las filas que ya había son de rondas puntuales: quedan «incluido».
            using var t = c.BeginTransaction();
            Exec(c, t, "ALTER TABLE dbo.ronda_tags ADD modo nvarchar(10) COLLATE Latin1_General_100_BIN2 NOT NULL CONSTRAINT DF_ronda_tags_modo DEFAULT 'incluido'");
            Exec(c, t, "INSERT INTO dbo.version_esquema (version, descripcion) VALUES (10, N'Rondas: tags agregados o quitados a mano')");
            t.Commit();
        }
        if (actual < 11)
        {
            // Versión 11 (28-12-2026, docs\PLAN_SENSORES_EN_TAG.md): los datos del sensor viven en el TAG (igual que Gestor CT v10).
            // Se quitan sensores, instalaciones y pruebas.sensor_id; cada tag recibe los datos de su sensor instalado y su historial
            // arranca con un «alta». Las pruebas conservan su copia (sensor_json). Misma marca y serie en dos tags: no se permite.
            // Además, la tabla correcciones (como Gestor CT v5): el técnico pide desde la Estación corregir una prueba enviada y,
            // si ya estaba aprobada, la corrección espera al ingeniero. Lo medido y el cuerpo original nunca cambian.
            using var t = c.BeginTransaction();
            Exec(c, t, $@"ALTER TABLE dbo.tags ADD sensor_tipo nvarchar(20) {Bin} NULL, sensor_marca nvarchar(100) NULL, sensor_modelo nvarchar(100) NULL,
                sensor_serie nvarchar(100) NULL, sensor_unidad nvarchar(10) {Bin} NULL, sensor_rango_min float NULL, sensor_rango_max float NULL,
                sensor_operacion_min float NULL, sensor_operacion_max float NULL, sensor_salida nvarchar(40) NULL, sensor_exactitud_pct float NULL,
                sensor_tolerancia_pct float NULL, sensor_ajustable bigint NULL, sensor_hart bigint NULL, sensor_lazo_754 bigint NULL,
                sensor_punto_disparo float NULL, sensor_sube bigint NULL, sensor_normal_cerrado bigint NULL, sensor_tolerancia_disparo float NULL,
                sensor_banda_min float NULL, sensor_banda_max float NULL, sensor_notas nvarchar(max) NULL,
                sensor_desde nvarchar(40) {Bin} NULL, sensor_modificado nvarchar(40) {Bin} NULL, sensor_modificado_por nvarchar(128) {Bin} NULL");
            Exec(c, t, $@"CREATE TABLE dbo.tag_sensor_historial (
                    id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_tag_sensor_historial PRIMARY KEY,
                    tid nvarchar(64) {Bin} NOT NULL CONSTRAINT FK_tag_sensor_historial_tags REFERENCES dbo.tags(tid),
                    fecha nvarchar(40) {Bin} NOT NULL, por nvarchar(128) {Bin} NULL,
                    motivo nvarchar(30) {Bin} NOT NULL CONSTRAINT CK_tag_sensor_historial_motivo
                      CHECK (motivo IN ('alta','correccion','reemplazo','otro','prueba_libre','correccion_prueba')),
                    comentario nvarchar(max) NULL, antes_json nvarchar(max) NULL, despues_json nvarchar(max) NOT NULL, prueba_id nvarchar(64) {Bin} NULL)");
            Exec(c, t, "CREATE INDEX IX_tag_sensor_historial ON dbo.tag_sensor_historial (tid, fecha)");
            Exec(c, t, @"UPDATE t SET sensor_tipo=s.tipo, sensor_marca=s.marca, sensor_modelo=s.modelo, sensor_serie=s.serie, sensor_unidad=s.unidad,
                    sensor_rango_min=s.rango_min, sensor_rango_max=s.rango_max, sensor_operacion_min=s.operacion_min, sensor_operacion_max=s.operacion_max,
                    sensor_salida=s.salida, sensor_exactitud_pct=s.exactitud_pct, sensor_tolerancia_pct=s.tolerancia_pct, sensor_ajustable=s.ajustable,
                    sensor_hart=s.hart, sensor_lazo_754=s.lazo_754, sensor_punto_disparo=s.punto_disparo, sensor_sube=s.sube,
                    sensor_normal_cerrado=s.normal_cerrado, sensor_tolerancia_disparo=s.tolerancia_disparo, sensor_banda_min=s.banda_min,
                    sensor_banda_max=s.banda_max, sensor_notas=s.notas, sensor_desde=i.desde,
                    sensor_modificado=COALESCE(s.modificado, s.creado, i.desde), sensor_modificado_por=COALESCE(s.modificado_por, s.creado_por, i.por)
                FROM dbo.tags t JOIN dbo.instalaciones i ON i.tid=t.tid AND i.hasta IS NULL JOIN dbo.sensores s ON s.id=i.sensor_id");
            Exec(c, t, @"INSERT INTO dbo.tag_sensor_historial (tid, fecha, por, motivo, comentario, antes_json, despues_json)
                SELECT i.tid, i.desde, i.por, 'alta', i.motivo, NULL,
                    (SELECT s.tipo, s.marca, s.modelo, s.serie, s.unidad, s.rango_min, s.rango_max, s.operacion_min, s.operacion_max, s.salida,
                            s.exactitud_pct, s.tolerancia_pct, s.ajustable, s.hart, s.lazo_754, s.punto_disparo, s.sube, s.normal_cerrado,
                            s.tolerancia_disparo, s.banda_min, s.banda_max, s.notas
                     FOR JSON PATH, WITHOUT_ARRAY_WRAPPER, INCLUDE_NULL_VALUES)
                FROM dbo.instalaciones i JOIN dbo.sensores s ON s.id=i.sensor_id ORDER BY i.desde, i.id");
            Exec(c, t, "CREATE UNIQUE INDEX UX_tags_sensor_serie ON dbo.tags (sensor_marca, sensor_serie) WHERE sensor_serie IS NOT NULL");
            Exec(c, t, "ALTER TABLE dbo.pruebas DROP CONSTRAINT FK_pruebas_sensores");
            Exec(c, t, "DROP INDEX IX_pruebas_sensor ON dbo.pruebas");
            Exec(c, t, "ALTER TABLE dbo.pruebas DROP COLUMN sensor_id");
            Exec(c, t, "ALTER TABLE dbo.descartes DROP COLUMN sensor_id");
            Exec(c, t, "DROP TABLE dbo.instalaciones");
            Exec(c, t, "DROP TABLE dbo.sensores");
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
            Exec(c, t, "INSERT INTO dbo.version_esquema (version, descripcion) VALUES (11, N'Datos del sensor en el tag con historial; correcciones del técnico')");
            t.Commit();
        }
        // Las versiones siguientes van aquí: if (actual < 12) { ... VALUES (12, ...) }
    }

    public static int Version(SqlConnection c) { using var k = new SqlCommand("SELECT ISNULL(MAX(version),0) FROM dbo.version_esquema", c); return (int)k.ExecuteScalar()!; }

    static void Exec(SqlConnection c, SqlTransaction? t, string sql) { using var k = new SqlCommand(sql, c, t) { CommandTimeout = 120 }; k.ExecuteNonQuery(); }
}
