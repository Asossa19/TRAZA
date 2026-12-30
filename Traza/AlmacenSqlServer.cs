// Gestor de Tags · base en SQL Server (Express en la PC, o la instancia de TI más adelante).
// Etapa 1 de la arquitectura: guarda lo mismo que el archivo SQLite original (ya no soportado) y responde igual. Esquemas:
//   gestion   documentos de la página (docs), bitácora (cambios) y usuarios
//   catalogo  ID estable de cada tag (tag: TG-000123)
//   operacion versión del esquema
//   ingesta, series: se crean vacíos; se llenan en las etapas 2 a 5.
// Solo T-SQL compatible con SQL Server 2017 (nivel de compatibilidad 140), para poder mudarla a cualquier instancia.
// NUNCA apunta a HISTORIAN03: el constructor lo rechaza.
using System.Data;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

public sealed class AlmacenSqlServer : IAlmacen
{
    const string Bin = "COLLATE Latin1_General_100_BIN2";   // rutas e IDs se comparan exacto, como en SQLite
    readonly string cs; readonly SemaphoreSlim wlock = new(1, 1);
    public string Descripcion { get; }

    public AlmacenSqlServer(string conexion)
    {
        if (string.IsNullOrWhiteSpace(conexion)) throw new InvalidOperationException("Falta Gestor:ConexionSql.");
        var b = new SqlConnectionStringBuilder(conexion);
        var db = b.InitialCatalog;
        if (b.DataSource.Contains("HISTORIAN", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("La base del Gestor no puede estar en un servidor del Historian: " + b.DataSource);
        if (!Regex.IsMatch(db ?? "", "^[A-Za-z][A-Za-z0-9_]{0,63}$") || new[] { "master", "model", "msdb", "tempdb", "Runtime", "Holding" }.Contains(db, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException("Nombre de base no válido para el Gestor: '" + db + "'.");
        if (string.IsNullOrEmpty(b.ApplicationName) || b.ApplicationName.StartsWith("Core Microsoft SqlClient", StringComparison.Ordinal)) b.ApplicationName = "TRAZA";
        cs = b.ConnectionString;
        Descripcion = $"SQL Server {b.DataSource} / {db}";
        CrearBase(b, db!);
        Esquema();
        AsignarIds();
    }

    static void CrearBase(SqlConnectionStringBuilder b, string db)
    {
        var mb = new SqlConnectionStringBuilder(b.ConnectionString) { InitialCatalog = "master" };
        using var c = new SqlConnection(mb.ConnectionString); c.Open();
        Exec(c, null, $@"IF DB_ID(N'{db}') IS NULL
            BEGIN
              CREATE DATABASE [{db}] COLLATE Modern_Spanish_CI_AS;
              ALTER DATABASE [{db}] SET RECOVERY SIMPLE;
              ALTER DATABASE [{db}] SET COMPATIBILITY_LEVEL = 140;
            END;
            IF (SELECT snapshot_isolation_state FROM sys.databases WHERE name = N'{db}') = 0
              ALTER DATABASE [{db}] SET ALLOW_SNAPSHOT_ISOLATION ON;
            -- Express crea las bases con AUTO_CLOSE: cerraría y reabriría la base en cada pedido.
            IF (SELECT is_auto_close_on FROM sys.databases WHERE name = N'{db}') = 1
              ALTER DATABASE [{db}] SET AUTO_CLOSE OFF;");
    }

    /* Migraciones del esquema: cada versión se aplica una sola vez y queda anotada en operacion.version_esquema. */
    void Esquema()
    {
        using var c = Open();
        Exec(c, null, @"IF SCHEMA_ID('operacion') IS NULL EXEC('CREATE SCHEMA operacion');
            IF OBJECT_ID('operacion.version_esquema') IS NULL
              CREATE TABLE operacion.version_esquema (version int NOT NULL CONSTRAINT PK_version_esquema PRIMARY KEY,
                aplicado datetime2(3) NOT NULL CONSTRAINT DF_version_esquema_aplicado DEFAULT SYSUTCDATETIME(), descripcion nvarchar(200) NOT NULL);");
        int actual; using (var k = new SqlCommand("SELECT ISNULL(MAX(version),0) FROM operacion.version_esquema", c)) actual = (int)k.ExecuteScalar()!;
        if (actual < 1)
        {
            using var t = c.BeginTransaction();
            Exec(c, t, $@"
                IF SCHEMA_ID('gestion') IS NULL EXEC('CREATE SCHEMA gestion');
                IF SCHEMA_ID('catalogo') IS NULL EXEC('CREATE SCHEMA catalogo');
                IF SCHEMA_ID('ingesta') IS NULL EXEC('CREATE SCHEMA ingesta');
                IF SCHEMA_ID('series') IS NULL EXEC('CREATE SCHEMA series');
                CREATE TABLE gestion.cambios (
                  seq bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_cambios PRIMARY KEY,
                  col varchar(1000) {Bin} NOT NULL, id varchar(200) {Bin} NOT NULL,
                  tipo varchar(20) NOT NULL, at datetime2(3) NOT NULL, [by] nvarchar(200) NULL);
                CREATE TABLE gestion.docs (
                  n bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_docs PRIMARY KEY,
                  col varchar(1000) {Bin} NOT NULL, id varchar(200) {Bin} NOT NULL,
                  data nvarchar(max) NOT NULL CONSTRAINT CK_docs_json CHECK (ISJSON(data) = 1),
                  seq bigint NOT NULL, at datetime2(3) NOT NULL, [by] nvarchar(200) NULL,
                  CONSTRAINT UQ_docs UNIQUE (col, id));
                CREATE TABLE gestion.usuarios (
                  uid varchar(100) {Bin} NOT NULL CONSTRAINT PK_usuarios PRIMARY KEY,
                  cuenta nvarchar(200) NOT NULL, correo nvarchar(320) NULL, nombre nvarchar(200) NULL,
                  primera datetime2(3) NULL, ultima datetime2(3) NULL);
                CREATE TABLE catalogo.tag (
                  num int NOT NULL CONSTRAINT PK_tag PRIMARY KEY,
                  tid varchar(12) {Bin} NOT NULL CONSTRAINT UQ_tag_tid UNIQUE,
                  col varchar(1000) {Bin} NOT NULL, doc varchar(200) {Bin} NOT NULL,
                  asignado datetime2(3) NOT NULL,
                  CONSTRAINT UQ_tag_doc UNIQUE (col, doc));
                INSERT INTO operacion.version_esquema (version, descripcion) VALUES (1, N'Etapa 1: documentos, bitácora, usuarios e IDs de tag');");
            t.Commit();
        }
        if (actual < 2)
        {
            // Etapa 2: catálogo vivo. Un tag que solo existe en el Historian (sin ficha) también recibe su TG-: col/doc quedan vacíos.
            using var t = c.BeginTransaction();
            foreach (var sql in new[]
            {
                "ALTER TABLE catalogo.tag DROP CONSTRAINT UQ_tag_doc",
                $"ALTER TABLE catalogo.tag ALTER COLUMN col varchar(1000) {Bin} NULL",
                $"ALTER TABLE catalogo.tag ALTER COLUMN doc varchar(200) {Bin} NULL",
                "CREATE UNIQUE INDEX UX_tag_doc ON catalogo.tag (col, doc) WHERE col IS NOT NULL",
                // Estado de cada TG- frente a HISTORIAN03.
                @"CREATE TABLE catalogo.tag_historian (
                    num int NOT NULL CONSTRAINT PK_tag_historian PRIMARY KEY,
                    nombre nvarchar(256) NOT NULL,
                    estado varchar(20) NOT NULL,                 -- vigente | baja | no_encontrado | fusionado
                    sistema bit NOT NULL CONSTRAINT DF_tag_historian_sistema DEFAULT 0,
                    origen varchar(20) NOT NULL,                 -- historian | ficha | taghistory
                    alta datetime2(3) NULL, baja datetime2(3) NULL,
                    ww_tag_key int NULL, tag_id uniqueidentifier NULL,
                    fusionado_en int NULL, nota nvarchar(400) NULL,
                    actualizado datetime2(3) NOT NULL)",
                "CREATE INDEX IX_tag_historian_nombre ON catalogo.tag_historian (nombre)",
                // Historia de atributos (SCD tipo 2): una versión abierta (hasta = NULL) por tag como máximo.
                @"CREATE TABLE catalogo.tag_version (
                    id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_tag_version PRIMARY KEY,
                    num int NOT NULL, desde datetime2(3) NOT NULL, hasta datetime2(3) NULL,
                    corrida int NULL, origen varchar(20) NOT NULL,   -- revision | taghistory
                    nombre nvarchar(256) NOT NULL, huella char(64) NOT NULL,
                    atributos nvarchar(max) NOT NULL CONSTRAINT CK_tag_version_json CHECK (ISJSON(atributos) = 1),
                    cambios nvarchar(max) NULL)",
                "CREATE INDEX IX_tag_version_num ON catalogo.tag_version (num, desde)",
                "CREATE UNIQUE INDEX UX_tag_version_abierta ON catalogo.tag_version (num) WHERE hasta IS NULL",
                // Topics, IOServers, nodos IDAS y unidades de ingeniería, también con historia.
                @"CREATE TABLE catalogo.infra_version (
                    id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_infra_version PRIMARY KEY,
                    tipo varchar(20) NOT NULL, clave int NOT NULL, nombre nvarchar(400) NOT NULL,
                    desde datetime2(3) NOT NULL, hasta datetime2(3) NULL, corrida int NULL, huella char(64) NOT NULL,
                    atributos nvarchar(max) NOT NULL CONSTRAINT CK_infra_version_json CHECK (ISJSON(atributos) = 1),
                    cambios nvarchar(max) NULL)",
                "CREATE UNIQUE INDEX UX_infra_version_abierta ON catalogo.infra_version (tipo, clave) WHERE hasta IS NULL",
                @"CREATE TABLE catalogo.clasificacion (
                    num int NOT NULL CONSTRAINT PK_clasificacion PRIMARY KEY,
                    central varchar(20) NULL, unidad varchar(20) NULL, sistema varchar(20) NULL, equipo nvarchar(60) NULL,
                    origen varchar(20) NOT NULL,                 -- ficha | auto | manual | sistema
                    regla nvarchar(400) NULL, actualizado datetime2(3) NOT NULL, por nvarchar(200) NULL)",
                @"CREATE TABLE ingesta.corrida (
                    id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_corrida PRIMARY KEY,
                    tarea varchar(40) NOT NULL, inicio datetime2(3) NOT NULL, fin datetime2(3) NULL,
                    resultado varchar(20) NOT NULL,              -- en_curso | ok | error
                    linea_base bit NOT NULL CONSTRAINT DF_corrida_linea_base DEFAULT 0,
                    origen nvarchar(400) NULL, por nvarchar(200) NULL, resumen nvarchar(max) NULL, mensaje nvarchar(2000) NULL)",
                @"CREATE TABLE ingesta.foto (
                    corrida int NOT NULL, tipo varchar(20) NOT NULL, clave nvarchar(256) NOT NULL, huella char(64) NOT NULL,
                    datos nvarchar(max) NOT NULL,
                    CONSTRAINT PK_foto PRIMARY KEY (corrida, tipo, clave))",
                @"CREATE TABLE operacion.consulta (
                    id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_consulta PRIMARY KEY,
                    inicio datetime2(3) NOT NULL, duracion_ms int NOT NULL, plantilla varchar(60) NOT NULL, origen nvarchar(100) NOT NULL,
                    detalle nvarchar(400) NULL, filas int NULL, resultado varchar(20) NOT NULL, error nvarchar(1000) NULL)",
                "CREATE INDEX IX_consulta_inicio ON operacion.consulta (inicio)",
                @"CREATE TABLE operacion.tarea (
                    nombre varchar(40) NOT NULL CONSTRAINT PK_tarea PRIMARY KEY,
                    ultimo_inicio datetime2(3) NULL, ultimo_fin datetime2(3) NULL, ultimo_ok datetime2(3) NULL,
                    resultado varchar(20) NULL, mensaje nvarchar(2000) NULL)",
                @"CREATE TABLE gestion.alerta (
                    id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_alerta PRIMARY KEY,
                    creada datetime2(3) NOT NULL, corrida int NULL, tipo varchar(30) NOT NULL, grupo nvarchar(300) NULL,
                    titulo nvarchar(400) NOT NULL, cantidad int NOT NULL,
                    detalle nvarchar(max) NOT NULL CONSTRAINT CK_alerta_json CHECK (ISJSON(detalle) = 1),
                    estado varchar(20) NOT NULL CONSTRAINT DF_alerta_estado DEFAULT 'pendiente',
                    revisada_por nvarchar(200) NULL, revisada_en datetime2(3) NULL, comentario nvarchar(2000) NULL)",
                "CREATE INDEX IX_alerta_estado ON gestion.alerta (estado, creada)",
                "INSERT INTO operacion.version_esquema (version, descripcion) VALUES (2, N'Etapa 2: catálogo vivo (versiones, clasificación, alertas y bitácora de consultas)')",
            }) Exec(c, t, sql);
            t.Commit();
        }
        if (actual < 3)
        {
            // Etapa 3: salud de los datos (último valor y calidad de cada tag en Live) y excepciones por tag.
            using var t = c.BeginTransaction();
            foreach (var sql in new[]
            {
                @"CREATE TABLE catalogo.salud (
                    num int NOT NULL CONSTRAINT PK_salud PRIMARY KEY,
                    estado varchar(20) NOT NULL,                 -- ok | calidad_mala | sin_actualizar | sin_dato | excluido
                    desde datetime2(3) NOT NULL,                 -- desde cuándo está en este estado (primera revisión que lo vio)
                    ultimo_valor datetime2(3) NULL,              -- hora (UTC) del último valor en Live
                    quality int NULL, quality_detail int NULL, opc_quality int NULL,
                    texto nvarchar(300) NULL, regla nvarchar(100) NULL,
                    revisado datetime2(3) NOT NULL, corrida int NULL, alerta bigint NULL)",
                @"CREATE TABLE catalogo.excepcion_salud (
                    num int NOT NULL CONSTRAINT PK_excepcion_salud PRIMARY KEY,
                    modo varchar(20) NOT NULL,                   -- plazo | quieto | ignorar
                    plazo_horas int NULL, motivo nvarchar(400) NOT NULL, por nvarchar(200) NULL, fecha datetime2(3) NOT NULL)",
                "ALTER TABLE gestion.alerta ADD normalizada datetime2(3) NULL",
                "INSERT INTO operacion.version_esquema (version, descripcion) VALUES (3, N'Etapa 3: salud de los datos y excepciones por tag')",
            }) Exec(c, t, sql);
            t.Commit();
        }
        if (actual < 4)
        {
            // Etapa 4: caché de las gráficas a demanda (1 fila por tag y minuto) y qué tramos ya están guardados.
            // Es reconstruible desde HISTORIAN03: no entra al respaldo portátil.
            using var t = c.BeginTransaction();
            foreach (var sql in new[]
            {
                @"CREATE TABLE series.valor_cache (
                    num int NOT NULL, minuto datetime2(0) NOT NULL,
                    prom float NULL, minimo float NULL, maximo float NULL,
                    buena tinyint NULL,                          -- % de datos buenos en el minuto (discretos: 100 o 0)
                    CONSTRAINT PK_valor_cache PRIMARY KEY CLUSTERED (num, minuto)) WITH (DATA_COMPRESSION = PAGE)",
                @"CREATE TABLE series.tramo_cache (
                    id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_tramo_cache PRIMARY KEY,
                    num int NOT NULL, desde datetime2(0) NOT NULL, hasta datetime2(0) NOT NULL,
                    cargado datetime2(3) NOT NULL, usado datetime2(3) NOT NULL)",
                "CREATE INDEX IX_tramo_cache ON series.tramo_cache (num, desde)",
                "INSERT INTO operacion.version_esquema (version, descripcion) VALUES (4, N'Etapa 4: caché de gráficas')",
            }) Exec(c, t, sql);
            t.Commit();
        }
        if (actual < 5)
        {
            // Etapa 5: lista de seguimiento (hasta 100 tags), su copia por minuto (1 año), los días ya copiados y la cola de rangos largos.
            using var t = c.BeginTransaction();
            foreach (var sql in new[]
            {
                @"CREATE TABLE series.seguimiento (
                    num int NOT NULL CONSTRAINT PK_seguimiento PRIMARY KEY,
                    desde_dia date NOT NULL,                     -- primer día (hora local) que se copia: 7 días antes de agregarlo
                    agregado datetime2(3) NOT NULL, por nvarchar(200) NULL, motivo nvarchar(400) NULL)",
                @"CREATE TABLE series.valor_seguimiento (
                    num int NOT NULL, minuto datetime2(0) NOT NULL,
                    prom float NULL, minimo float NULL, maximo float NULL, buena tinyint NULL,
                    CONSTRAINT PK_valor_seguimiento PRIMARY KEY CLUSTERED (num, minuto)) WITH (DATA_COMPRESSION = PAGE)",
                @"CREATE TABLE series.dia_seguimiento (
                    num int NOT NULL, dia date NOT NULL, filas int NOT NULL, cargado datetime2(3) NOT NULL,
                    CONSTRAINT PK_dia_seguimiento PRIMARY KEY (num, dia))",
                @"CREATE TABLE series.pedido (
                    id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_pedido PRIMARY KEY,
                    tids varchar(200) NOT NULL, desde datetime2(0) NOT NULL, hasta datetime2(0) NOT NULL,
                    quien nvarchar(200) NULL, creado datetime2(3) NOT NULL,
                    estado varchar(20) NOT NULL,                 -- pendiente | en_proceso | listo | error
                    dias int NOT NULL, avance int NOT NULL CONSTRAINT DF_pedido_avance DEFAULT 0,
                    mensaje nvarchar(1000) NULL, terminado datetime2(3) NULL)",
                "INSERT INTO operacion.version_esquema (version, descripcion) VALUES (5, N'Etapa 5: seguimiento y cola de rangos largos')",
            }) Exec(c, t, sql);
            t.Commit();
        }
        if (actual < 6)
        {
            // Etapa 6: vistas guardadas de las gráficas (tags + rango con nombre), compartidas entre los administradores.
            using var t = c.BeginTransaction();
            foreach (var sql in new[]
            {
                @"CREATE TABLE gestion.vista (
                    id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_vista PRIMARY KEY,
                    nombre nvarchar(120) NOT NULL CONSTRAINT UQ_vista_nombre UNIQUE,
                    tids varchar(200) NOT NULL,
                    horas int NULL, desde datetime2(0) NULL, hasta datetime2(0) NULL,   -- rango relativo (últimas N horas) o fijo
                    vivo bit NOT NULL CONSTRAINT DF_vista_vivo DEFAULT 0,
                    por nvarchar(200) NULL, creada datetime2(3) NOT NULL)",
                "INSERT INTO operacion.version_esquema (version, descripcion) VALUES (6, N'Etapa 6: vistas guardadas')",
            }) Exec(c, t, sql);
            t.Commit();
        }
        if (actual < 7)
        {
            // TRAZA T1: hallazgos de Situación (lo que hay que corregir en HISTORIAN03). Se recalculan desde el catálogo:
            // no entran al respaldo portátil. Un hallazgo abierto (cerrado = NULL) por tag y regla como máximo.
            using var t = c.BeginTransaction();
            foreach (var sql in new[]
            {
                @"CREATE TABLE catalogo.hallazgo (
                    id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_hallazgo PRIMARY KEY,
                    num int NOT NULL, regla varchar(40) NOT NULL,
                    abierto datetime2(3) NOT NULL,               -- revisión que lo vio por primera vez
                    cerrado datetime2(3) NULL,                   -- revisión que vio que ya se corrigió
                    visto datetime2(3) NOT NULL,                 -- última evaluación que lo vio abierto
                    detalle nvarchar(400) NULL)",
                "CREATE UNIQUE INDEX UX_hallazgo_abierto ON catalogo.hallazgo (num, regla) WHERE cerrado IS NULL",
                "CREATE INDEX IX_hallazgo_regla ON catalogo.hallazgo (regla, cerrado) INCLUDE (num)",
                "INSERT INTO operacion.version_esquema (version, descripcion) VALUES (7, N'TRAZA T1: hallazgos de Situación')",
            }) Exec(c, t, sql);
            t.Commit();
        }
        if (actual < 8)
        {
            // TRAZA T3: Arquitectura. Registro común de equipos y sensores, cargado a mano, colgado de un topic o de otro equipo,
            // y de qué equipo o sensor sale cada tag. Son datos propios: entran al respaldo portátil.
            // Sin claves foráneas, para que la restauración no dependa del orden de las filas; las reglas las aplica Arquitectura.cs.
            using var t = c.BeginTransaction();
            foreach (var sql in new[]
            {
                "IF SCHEMA_ID('arquitectura') IS NULL EXEC('CREATE SCHEMA arquitectura')",
                @"CREATE TABLE arquitectura.equipo (
                    id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_equipo PRIMARY KEY,
                    clase varchar(10) NOT NULL,                  -- equipo | sensor
                    tipo nvarchar(60) NOT NULL, nombre nvarchar(120) NOT NULL,
                    topic int NULL,                              -- TopicKey del Historian, si cuelga directo del topic
                    padre int NULL,                              -- otro equipo, si cuelga de él
                    marca nvarchar(80) NULL, modelo nvarchar(80) NULL, serie nvarchar(80) NULL,
                    ubicacion nvarchar(200) NULL, direccion nvarchar(120) NULL, notas nvarchar(1000) NULL,
                    creado datetime2(3) NOT NULL, creado_por nvarchar(200) NULL, modificado datetime2(3) NOT NULL, modificado_por nvarchar(200) NULL)",
                "CREATE INDEX IX_equipo_topic ON arquitectura.equipo (topic)",
                "CREATE INDEX IX_equipo_padre ON arquitectura.equipo (padre)",
                @"CREATE TABLE arquitectura.tag_equipo (
                    num int NOT NULL CONSTRAINT PK_tag_equipo PRIMARY KEY, equipo int NOT NULL,
                    asignado datetime2(3) NOT NULL, por nvarchar(200) NULL)",
                "CREATE INDEX IX_tag_equipo_equipo ON arquitectura.tag_equipo (equipo)",
                "INSERT INTO operacion.version_esquema (version, descripcion) VALUES (8, N'TRAZA T3: arquitectura (equipos, sensores y tags)')",
            }) Exec(c, t, sql);
            t.Commit();
        }
        if (actual < 9)
        {
            // TRAZA: lista central de usuarios. Un perfil por persona (administrador | tecnico | ninguno) que usan el portal, el Taller
            // y Calibraciones. Cualquier cuenta del dominio entra al Taller; el Owner está en la configuración. Entra al respaldo portátil.
            using var t = c.BeginTransaction();
            foreach (var sql in new[]
            {
                "IF SCHEMA_ID('acceso') IS NULL EXEC('CREATE SCHEMA acceso')",
                @"CREATE TABLE acceso.persona (
                    cuenta nvarchar(128) NOT NULL CONSTRAINT PK_persona PRIMARY KEY,   -- cuenta de Windows corta, en minúsculas
                    nombre nvarchar(200) NULL, correo nvarchar(320) NULL,
                    perfil varchar(20) NOT NULL CONSTRAINT DF_persona_perfil DEFAULT 'ninguno',   -- administrador | tecnico | ninguno
                    perfil_grupo varchar(20) NULL,                -- el que dio un grupo de AD la última vez que entró (informativo)
                    primer_ingreso datetime2(3) NULL, ultimo_ingreso datetime2(3) NULL,
                    modificado datetime2(3) NULL, modificado_por nvarchar(200) NULL)",
                @"CREATE TABLE acceso.cambio (
                    id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_acceso_cambio PRIMARY KEY,
                    cuando datetime2(3) NOT NULL, por nvarchar(200) NULL, cuenta nvarchar(128) NOT NULL,
                    antes varchar(20) NULL, despues varchar(20) NULL, nota nvarchar(400) NULL)",
                "INSERT INTO operacion.version_esquema (version, descripcion) VALUES (9, N'TRAZA: lista central de usuarios')",
            }) Exec(c, t, sql);
            t.Commit();
        }
        if (actual < 10)
        {
            // Medición de carga y salud de HISTORIAN03 (26-11-2026, docs\PLAN_MEDICION_HISTORIAN.md). Solo agrega: la carga de cada consulta
            // en la bitácora y una fila por minuto con los tags de sistema del Historian (se conservan 90 días). No entra al respaldo portátil.
            using var t = c.BeginTransaction();
            foreach (var sql in new[]
            {
                "ALTER TABLE operacion.consulta ADD tags int NULL, horas_tag decimal(12,3) NULL, espera_ms int NULL, tipo varchar(20) NULL",
                @"CREATE TABLE operacion.salud_historian (
                    minuto datetime2(0) NOT NULL CONSTRAINT PK_salud_historian PRIMARY KEY,   -- minuto de la lectura (UTC)
                    minuto_consultas datetime2(0) NULL,   -- fecha de SysTagHoursQueried: cubre el minuto que termina ahí
                    horas_tag float NULL, clientes int NULL,
                    cpu_total real NULL, cpu_max real NULL, cpu_recuperacion real NULL, cpu_sql real NULL, cpu_almacen real NULL,
                    disco real NULL, paginas real NULL, memoria_mb real NULL, cache_fallos real NULL,
                    advertencias bigint NULL, errores bigint NULL, criticos bigint NULL, minutos_encendido bigint NULL,
                    espacio_mb real NULL, valores_s real NULL, duracion_ms int NULL,
                    extra nvarchar(max) NULL CONSTRAINT CK_salud_historian_json CHECK (extra IS NULL OR ISJSON(extra) = 1))",
                "INSERT INTO operacion.version_esquema (version, descripcion) VALUES (10, N'Medición de carga y salud de HISTORIAN03')",
            }) Exec(c, t, sql);
            t.Commit();
        }
        if (actual < 11)
        {
            // Piloto de réplica casi en tiempo real (26-11-2026, docs\DISENO_PILOTO_REPLICA_CUBU.md). Solo agrega el esquema replica:
            // tags replicados, estado actual, valores guardados (analógicos en columnstore, 30 días; discretos, 1 año), resumen por minuto
            // de los analógicos (1 año), verificación diaria y control. No entra al respaldo portátil: se reconstruye desde HISTORIAN03.
            using var t = c.BeginTransaction();
            foreach (var sql in new[]
            {
                "IF SCHEMA_ID('replica') IS NULL EXEC('CREATE SCHEMA replica')",
                @"CREATE TABLE replica.tag (
                    num int NOT NULL CONSTRAINT PK_replica_tag PRIMARY KEY, nombre nvarchar(256) NOT NULL, analogico bit NOT NULL, topic int NULL,
                    activo bit NOT NULL CONSTRAINT DF_replica_tag_activo DEFAULT 1, agregado datetime2(3) NOT NULL,
                    inicio datetime2(3) NULL,          -- desde cuándo hay historia copiada
                    marca datetime2(3) NULL,           -- historia completa hasta aquí (UTC)
                    resumen_hasta datetime2(0) NULL,   -- analógicos: minutos resumidos hasta aquí (excluido)
                    saltado bit NOT NULL CONSTRAINT DF_replica_tag_saltado DEFAULT 0, error nvarchar(400) NULL, error_en datetime2(3) NULL)",
                @"CREATE TABLE replica.estado (
                    num int NOT NULL CONSTRAINT PK_replica_estado PRIMARY KEY, t datetime2(3) NULL, valor float NULL,
                    calidad smallint NULL, qd int NULL, opc smallint NULL, leido datetime2(3) NOT NULL)",
                @"CREATE TABLE replica.valor_analogico (num int NOT NULL, t datetime2(3) NOT NULL, valor float NULL, qd smallint NULL)",
                "CREATE CLUSTERED COLUMNSTORE INDEX CCI_replica_valor_analogico ON replica.valor_analogico",
                @"CREATE TABLE replica.valor_discreto (num int NOT NULL, t datetime2(3) NOT NULL, valor float NULL, qd smallint NULL,
                    CONSTRAINT PK_replica_valor_discreto PRIMARY KEY CLUSTERED (num, t)) WITH (DATA_COMPRESSION = PAGE)",
                @"CREATE TABLE replica.minuto (num int NOT NULL, minuto datetime2(0) NOT NULL,
                    prom float NULL, minimo float NULL, maximo float NULL, buena tinyint NULL, n smallint NOT NULL, ultimo float NULL,
                    CONSTRAINT PK_replica_minuto PRIMARY KEY CLUSTERED (num, minuto)) WITH (DATA_COMPRESSION = PAGE)",
                @"CREATE TABLE replica.dia (num int NOT NULL, dia date NOT NULL, historian int NULL, local int NULL, ok bit NOT NULL,
                    traidos int NOT NULL CONSTRAINT DF_replica_dia_traidos DEFAULT 0, verificado datetime2(3) NOT NULL,
                    CONSTRAINT PK_replica_dia PRIMARY KEY (num, dia))",
                @"CREATE TABLE replica.control (id tinyint NOT NULL CONSTRAINT PK_replica_control PRIMARY KEY, pausada bit NOT NULL,
                    por nvarchar(200) NULL, cuando datetime2(3) NULL)",
                "INSERT INTO replica.control (id, pausada) VALUES (1, 0)",
                "INSERT INTO operacion.version_esquema (version, descripcion) VALUES (11, N'Piloto de réplica casi en tiempo real')",
            }) Exec(c, t, sql);
            t.Commit();
        }
        if (actual < 12)
        {
            // Rondas compartidas (plan de verificación de presión, fase 1b, 06-12-2026): el calendario de paros vive aquí y lo usan
            // Verificaciones (/ct, temperatura) y el Gestor CP (/cp, presión). Cada módulo guarda en su base solo una copia con los mismos ids.
            // Fechas como texto ISO (inicio/fin AAAA-MM-DD; marcas AAAA-MM-DDTHH:MM:SS.fffZ), igual que en los módulos.
            using var t = c.BeginTransaction();
            foreach (var sql in new[]
            {
                @"CREATE TABLE gestion.ronda (
                    id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ronda PRIMARY KEY,
                    central nvarchar(100) NOT NULL, unidad_gen nvarchar(20) NULL,   -- NULL = toda la central
                    nombre nvarchar(200) NOT NULL, inicio varchar(10) NOT NULL, fin varchar(10) NOT NULL,
                    tipo varchar(20) NOT NULL CONSTRAINT DF_ronda_tipo DEFAULT 'completa' CONSTRAINT CK_ronda_tipo CHECK (tipo IN ('completa','puntual')),
                    tecnicos nvarchar(max) NULL, notas nvarchar(max) NULL,
                    cerrada bit NOT NULL CONSTRAINT DF_ronda_cerrada DEFAULT 0, cerrada_por nvarchar(128) NULL, cerrada_en varchar(40) NULL,
                    creado varchar(40) NULL, creado_por nvarchar(128) NULL, modificado varchar(40) NULL, modificado_por nvarchar(128) NULL)",
                // Tags de una ronda puntual (de cualquier magnitud: cada módulo cuenta los suyos).
                @"CREATE TABLE gestion.ronda_tag (
                    ronda_id bigint NOT NULL CONSTRAINT FK_ronda_tag_ronda REFERENCES gestion.ronda(id) ON DELETE CASCADE,
                    tid nvarchar(64) NOT NULL, CONSTRAINT PK_ronda_tag PRIMARY KEY (ronda_id, tid))",
                @"CREATE TABLE gestion.ronda_cambio (
                    id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ronda_cambio PRIMARY KEY,
                    cuando varchar(40) NOT NULL, cuenta nvarchar(128) NULL, ronda_id bigint NULL, accion varchar(40) NOT NULL, detalle nvarchar(max) NULL)",
                // Importaciones únicas (las rondas que tenía el Gestor CT antes de la fase 1b).
                @"CREATE TABLE gestion.ronda_importacion (
                    origen varchar(40) NOT NULL CONSTRAINT PK_ronda_importacion PRIMARY KEY, cuando varchar(40) NOT NULL, rondas int NOT NULL, tags int NOT NULL)",
                "INSERT INTO operacion.version_esquema (version, descripcion) VALUES (12, N'Rondas compartidas (calendario central de paros)')",
            }) Exec(c, t, sql);
            t.Commit();
        }
        if (actual < 13)
        {
            // Tags agregados o quitados a mano de una ronda (15-12-2026): modo «incluido» (también los de una ronda puntual) o «excluido»
            // (un tag de una ronda completa que se hará en otra ronda). Las filas que ya existían son de rondas puntuales: quedan «incluido».
            using var t = c.BeginTransaction();
            foreach (var sql in new[]
            {
                "ALTER TABLE gestion.ronda_tag ADD modo varchar(10) NOT NULL CONSTRAINT DF_ronda_tag_modo DEFAULT 'incluido' CONSTRAINT CK_ronda_tag_modo CHECK (modo IN ('incluido','excluido'))",
                "INSERT INTO operacion.version_esquema (version, descripcion) VALUES (13, N'Rondas: tags agregados o quitados a mano')",
            }) Exec(c, t, sql);
            t.Commit();
        }
        if (actual < 14)
        {
            // Metrología, fase 2 (15-12-2026): emisiones del informe general de cada ronda. Cada revisión queda CONGELADA (su PDF se guarda
            // aparte y no se regenera); una corrección posterior exige emitir la siguiente revisión con motivo. «pruebas» = las pruebas
            // aprobadas que entraron (magnitud, id, tag y huella de sus datos), para avisar de cambios posteriores.
            using var t = c.BeginTransaction();
            foreach (var sql in new[]
            {
                @"CREATE TABLE gestion.ronda_emision (
                    id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ronda_emision PRIMARY KEY,
                    ronda_id bigint NOT NULL CONSTRAINT FK_ronda_emision_ronda REFERENCES gestion.ronda(id) ON DELETE CASCADE,
                    revision int NOT NULL, emitido varchar(40) NOT NULL, emitido_por nvarchar(128) NOT NULL, firma nvarchar(200) NULL,
                    motivo nvarchar(max) NULL, cambios nvarchar(max) NULL, archivo nvarchar(400) NOT NULL, sha_pdf varchar(64) NOT NULL,
                    pruebas nvarchar(max) NULL, registrada bit NOT NULL CONSTRAINT DF_ronda_emision_registrada DEFAULT 0,
                    CONSTRAINT UQ_ronda_emision UNIQUE (ronda_id, revision))",
                "INSERT INTO operacion.version_esquema (version, descripcion) VALUES (14, N'Rondas: emisiones del informe general (revisiones congeladas)')",
            }) Exec(c, t, sql);
            t.Commit();
        }
        if (actual < 15)
        {
            // Metrología, fase 3 (15-12-2026): UNA lista general de destinatarios del informe general (Para o CC) y el historial de
            // envíos de cada ronda (qué revisión, a quién, cuándo y quién). «registrado» = envío anterior a este historial, anotado a mano.
            using var t = c.BeginTransaction();
            foreach (var sql in new[]
            {
                @"CREATE TABLE gestion.ronda_destinatario (
                    correo nvarchar(254) NOT NULL CONSTRAINT PK_ronda_destinatario PRIMARY KEY, copia bit NOT NULL CONSTRAINT DF_ronda_destinatario_copia DEFAULT 0,
                    nombre nvarchar(200) NULL, agregado varchar(40) NULL, agregado_por nvarchar(128) NULL)",
                @"INSERT INTO gestion.ronda_destinatario (correo, copia, nombre, agregado, agregado_por)
                    VALUES (N'IPE_Automatizacion@Coopelesca.co.cr', 0, N'Automatización (IPE)', CONVERT(varchar(40), SYSUTCDATETIME(), 127) + 'Z', N'sistema')",
                @"CREATE TABLE gestion.ronda_envio (
                    id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ronda_envio PRIMARY KEY,
                    ronda_id bigint NOT NULL CONSTRAINT FK_ronda_envio_ronda REFERENCES gestion.ronda(id) ON DELETE CASCADE,
                    revision int NOT NULL, enviado varchar(40) NOT NULL, cuenta nvarchar(128) NOT NULL, para nvarchar(max) NULL, cc nvarchar(max) NULL,
                    modo varchar(20) NULL, adjuntos nvarchar(max) NULL, asunto nvarchar(400) NULL, salio bit NOT NULL CONSTRAINT DF_ronda_envio_salio DEFAULT 1,
                    registrado bit NOT NULL CONSTRAINT DF_ronda_envio_registrado DEFAULT 0, nota nvarchar(max) NULL)",
                "INSERT INTO operacion.version_esquema (version, descripcion) VALUES (15, N'Rondas: destinatarios generales e historial de envíos del informe')",
            }) Exec(c, t, sql);
            t.Commit();
        }
        if (actual < 16)
        {
            // Novedades de la sincronización (30-12-2026): hasta qué lectura de HISTORIAN03 vio cada persona el modal de novedades
            // («Entendido»). No es un dato del catálogo: no entra al respaldo portátil.
            using var t = c.BeginTransaction();
            foreach (var sql in new[]
            {
                @"CREATE TABLE gestion.novedad_vista (
                    cuenta nvarchar(128) NOT NULL CONSTRAINT PK_novedad_vista PRIMARY KEY,
                    corrida int NOT NULL, vista datetime2(3) NOT NULL)",
                "INSERT INTO operacion.version_esquema (version, descripcion) VALUES (16, N'Novedades de la sincronización: lectura vista por persona')",
            }) Exec(c, t, sql);
            t.Commit();
        }
    }

    /* Tablas de la etapa 2 que entran al respaldo portátil (la foto diaria y la bitácora de consultas no: se regeneran). */
    public static readonly string[] TablasCatalogo =
        { "catalogo.tag_historian", "catalogo.tag_version", "catalogo.infra_version", "catalogo.clasificacion", "ingesta.corrida", "operacion.tarea", "gestion.alerta",
          "catalogo.salud", "catalogo.excepcion_salud", "series.seguimiento", "series.pedido", "gestion.vista",
          "arquitectura.equipo", "arquitectura.tag_equipo",    // TRAZA T3: equipos y sensores cargados a mano
          "acceso.persona", "acceso.cambio",                   // TRAZA: lista central de usuarios
          "gestion.ronda", "gestion.ronda_tag", "gestion.ronda_cambio", "gestion.ronda_importacion",   // rondas compartidas (fase 1b)
          "gestion.ronda_emision", "gestion.ronda_destinatario", "gestion.ronda_envio",
          Trazabilidad.Tabla };                                                    // emisiones del informe general (Metrología)
    // La copia por minuto (series.valor_seguimiento) no entra: puede ocupar GB y se reconstruye desde HISTORIAN03.
    public string Conexion => cs;

    SqlConnection Open() { var c = new SqlConnection(cs); c.Open(); return c; }
    static void Exec(SqlConnection c, SqlTransaction? t, string sql) { using var k = new SqlCommand(sql, c, t) { CommandTimeout = 120 }; k.ExecuteNonQuery(); }
    static SqlCommand Cmd(SqlConnection c, SqlTransaction? t, string sql) => new(sql, c, t) { CommandTimeout = 60 };
    /* Tipos explícitos: un nvarchar contra una columna varchar obliga a recorrer el índice. */
    static void PCol(SqlCommand k, string n, string v) => k.Parameters.Add(n, SqlDbType.VarChar, 1000).Value = v;
    static void PId(SqlCommand k, string n, string v) => k.Parameters.Add(n, SqlDbType.VarChar, 200).Value = v;
    static void PTexto(SqlCommand k, string n, string? v, int size = 200) => k.Parameters.Add(n, SqlDbType.NVarChar, size).Value = (object?)v ?? DBNull.Value;
    static void PFecha(SqlCommand k, string n, DateTime? v) => k.Parameters.Add(n, SqlDbType.DateTime2).Value = (object?)v ?? DBNull.Value;
    static long MaxSeq(SqlConnection c, SqlTransaction? t) { using var k = Cmd(c, t, "SELECT ISNULL(MAX(seq),0) FROM gestion.cambios"); return (long)k.ExecuteScalar()!; }

    /* ID estable de cada tag: mismo criterio y mismo orden que la versión SQLite (colección e ID en orden binario). */
    public int AsignarIds()
    {
        wlock.Wait();
        try { using var c = Open(); using var t = c.BeginTransaction(); var n = AsignarIds(c, t, null, null); t.Commit(); return n; }
        finally { wlock.Release(); }
    }
    static int AsignarIds(SqlConnection c, SqlTransaction t, string? col, string? id)
    {
        var nuevos = new List<(string col, string id)>(); var nombres = new Dictionary<(string, string), string?>();
        using (var k = Cmd(c, t, @"SELECT d.col, d.id, d.data FROM gestion.docs d
                WHERE d.col LIKE 'p3[_]%' AND NOT EXISTS (SELECT 1 FROM catalogo.tag x WHERE x.col = d.col AND x.doc = d.id)" +
                (col != null ? " AND d.col = @c AND d.id = @i" : "")))
        {
            if (col != null) { PCol(k, "@c", col); PId(k, "@i", id!); }
            using var rd = k.ExecuteReader();
            while (rd.Read())
                if (ReglasTag.EsTag(rd.GetString(0), rd.GetString(2)))
                {
                    nuevos.Add((rd.GetString(0), rd.GetString(1)));
                    nombres[(rd.GetString(0), rd.GetString(1))] = (JsonNode.Parse(rd.GetString(2)) as JsonObject)?["tag"]?.GetValue<string>();
                }
        }
        if (nuevos.Count == 0) return 0;
        // Etapa 2: si el catálogo ya tiene ese tag del Historian sin ficha, la ficha toma su TG- (un tag, un solo ID).
        using (var k = Cmd(c, t, "SELECT CASE WHEN OBJECT_ID('catalogo.tag_historian') IS NULL THEN 0 ELSE 1 END"))
            if ((int)k.ExecuteScalar()! == 1)
                foreach (var (cc, dd) in nuevos.ToList())
                {
                    if (nombres[(cc, dd)] is not { Length: > 0 } nombre) continue;
                    int? num;
                    using (var b = Cmd(c, t, @"SELECT TOP 1 g.num FROM catalogo.tag g WITH (UPDLOCK, HOLDLOCK) JOIN catalogo.tag_historian h ON h.num = g.num
                            WHERE g.col IS NULL AND h.nombre = @n AND h.estado IN ('vigente', 'baja') ORDER BY CASE h.estado WHEN 'vigente' THEN 0 ELSE 1 END, g.num"))
                    { PTexto(b, "@n", nombre, 256); num = b.ExecuteScalar() as int?; }
                    if (num == null) continue;
                    using (var u = Cmd(c, t, "UPDATE catalogo.tag SET col = @c, doc = @d WHERE num = @n"))
                    { PCol(u, "@c", cc); PId(u, "@d", dd); u.Parameters.Add("@n", SqlDbType.Int).Value = num.Value; u.ExecuteNonQuery(); }
                    nuevos.Remove((cc, dd));
                }
        if (nuevos.Count == 0) return 0;
        nuevos.Sort((a, b) => { var x = string.CompareOrdinal(a.col, b.col); return x != 0 ? x : string.CompareOrdinal(a.id, b.id); });
        int n; using (var k = Cmd(c, t, "SELECT ISNULL(MAX(num),0) FROM catalogo.tag WITH (UPDLOCK, HOLDLOCK)")) n = (int)k.ExecuteScalar()!;
        var ahora = DateTime.UtcNow;
        using var ins = Cmd(c, t, "INSERT INTO catalogo.tag (num, tid, col, doc, asignado) VALUES (@n, @t, @c, @d, @a)");
        var pn = ins.Parameters.Add("@n", SqlDbType.Int); var pt = ins.Parameters.Add("@t", SqlDbType.VarChar, 12);
        var pc = ins.Parameters.Add("@c", SqlDbType.VarChar, 1000); var pd = ins.Parameters.Add("@d", SqlDbType.VarChar, 200);
        ins.Parameters.Add("@a", SqlDbType.DateTime2).Value = ahora;
        foreach (var (cc, dd) in nuevos) { n++; pn.Value = n; pt.Value = string.Format(ReglasTag.FormatoId, n); pc.Value = cc; pd.Value = dd; ins.ExecuteNonQuery(); }
        return nuevos.Count;
    }

    public List<TagApi> TagsApi(string? tid)
    {
        using var c = Open();
        // La API v1 sigue siendo la de las fichas: los tags que solo están en el Historian (col vacío) no aparecen aquí.
        // Con la unidad generadora (U1, U2, COM) de la clasificación del catálogo, si la tiene.
        using var k = Cmd(c, null, "SELECT t.tid, t.col, t.doc, d.data, cl.unidad FROM catalogo.tag t LEFT JOIN gestion.docs d ON d.col = t.col AND d.id = t.doc LEFT JOIN catalogo.clasificacion cl ON cl.num = t.num WHERE t.col IS NOT NULL" +
            (tid != null ? " AND t.tid = @t" : "") + " ORDER BY t.num");
        if (tid != null) k.Parameters.Add("@t", SqlDbType.VarChar, 12).Value = tid;
        var r = new List<TagApi>(); using var rd = k.ExecuteReader();
        while (rd.Read()) r.Add(ReglasTag.Construir(rd.GetString(0), rd.GetString(1), rd.GetString(2), rd.IsDBNull(3) ? null : rd.GetString(3))
            with { UnidadGeneradora = rd.IsDBNull(4) ? null : rd.GetString(4) });
        return r;
    }

    /* 11-12-2026: los tags que solo están en el Historian (sin ficha: altas posteriores a la importación de las fichas), armados con la
       versión vigente del catálogo (unidad, rango y descripción del Historian) y la clasificación (central y unidad generadora).
       Los usa solo la API v1 (así llegan a los gestores de verificación); TagsApi sigue siendo la de las fichas. */
    public List<TagApi> TagsSoloHistorian(string? tid)
    {
        using var c = Open();
        using var k = Cmd(c, null, @"SELECT t.tid, h.nombre, h.estado, v.atributos, cl.central, cl.unidad
            FROM catalogo.tag t JOIN catalogo.tag_historian h ON h.num = t.num
            LEFT JOIN catalogo.tag_version v ON v.num = t.num AND v.hasta IS NULL
            LEFT JOIN catalogo.clasificacion cl ON cl.num = t.num
            WHERE t.col IS NULL AND t.tid IS NOT NULL AND h.sistema = 0" + (tid != null ? " AND t.tid = @t" : "") + " ORDER BY t.num");
        if (tid != null) k.Parameters.Add("@t", SqlDbType.VarChar, 12).Value = tid;
        var r = new List<TagApi>(); using var rd = k.ExecuteReader();
        while (rd.Read())
        {
            var a = rd.IsDBNull(3) ? null : JsonNode.Parse(rd.GetString(3)) as JsonObject;
            string? S(string n) => a?[n] is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s.Trim() : null;
            r.Add(new TagApi(rd.GetString(0), rd.GetString(1), null, rd.IsDBNull(4) ? null : rd.GetString(4), S("Description"),
                S("Unit")?.Replace("�C", "°C"), S("MinEU"), S("MaxEU"), null, null, rd.GetString(2) != "vigente", "historian",
                rd.IsDBNull(5) ? null : rd.GetString(5)));
        }
        return r;
    }

    /* Lecturas en instantánea: el número de secuencia y los documentos salen del mismo momento. */
    public (long seq, List<DocRow> docs) List(string col)
    {
        using var c = Open(); using var t = c.BeginTransaction(IsolationLevel.Snapshot);
        var seq = MaxSeq(c, t); var r = new List<DocRow>();
        using (var k = Cmd(c, t, "SELECT id, seq, data FROM gestion.docs WHERE col = @c ORDER BY id"))   // mismo orden que SQLite
        {
            PCol(k, "@c", col);
            using var rd = k.ExecuteReader(); while (rd.Read()) r.Add(new DocRow(rd.GetString(0), rd.GetInt64(1), rd.GetString(2)));
        }
        t.Commit(); return (seq, r);
    }
    public (long seq, DocRow? doc) Get(string col, string id)
    {
        using var c = Open(); using var t = c.BeginTransaction(IsolationLevel.Snapshot);
        var seq = MaxSeq(c, t); DocRow? d = null;
        using (var k = Cmd(c, t, "SELECT id, seq, data FROM gestion.docs WHERE col = @c AND id = @i"))
        {
            PCol(k, "@c", col); PId(k, "@i", id);
            using var rd = k.ExecuteReader(); if (rd.Read()) d = new DocRow(rd.GetString(0), rd.GetInt64(1), rd.GetString(2));
        }
        t.Commit(); return (seq, d);
    }

    /* Devuelve el aviso a publicar (null si no había nada que borrar o si update no encontró el documento). */
    public async Task<(long seq, string json)?> Write(string col, string id, string op, JsonObject? body, string by)
    {
        await wlock.WaitAsync();
        try
        {
            using var c = Open(); using var t = c.BeginTransaction();
            string? prev;
            using (var k = Cmd(c, t, "SELECT data FROM gestion.docs WITH (UPDLOCK, HOLDLOCK) WHERE col = @c AND id = @i")) { PCol(k, "@c", col); PId(k, "@i", id); prev = k.ExecuteScalar() as string; }
            if (op == "delete" && prev == null) return null;
            if (op == "update" && prev == null) return null;
            string? data = null;
            if (op == "set") data = body!.ToJsonString();
            else if (op == "update") { var o = (JsonNode.Parse(prev!) as JsonObject) ?? new JsonObject(); foreach (var kv in body!.ToList()) { body.Remove(kv.Key); o[kv.Key] = kv.Value; } data = o.ToJsonString(); }
            var at = DateTime.UtcNow; var tipo = op == "delete" ? "removed" : prev == null ? "added" : "modified";
            long seq;
            using (var k = Cmd(c, t, "INSERT INTO gestion.cambios (col, id, tipo, at, [by]) OUTPUT INSERTED.seq VALUES (@c, @i, @t, @a, @b)"))
            { PCol(k, "@c", col); PId(k, "@i", id); k.Parameters.Add("@t", SqlDbType.VarChar, 20).Value = tipo; PFecha(k, "@a", at); PTexto(k, "@b", by); seq = (long)k.ExecuteScalar()!; }
            using (var k = Cmd(c, t, op == "delete"
                ? "DELETE FROM gestion.docs WHERE col = @c AND id = @i"
                : @"UPDATE gestion.docs SET data = @d, seq = @s, at = @a, [by] = @b WHERE col = @c AND id = @i;
                    IF @@ROWCOUNT = 0 INSERT INTO gestion.docs (col, id, data, seq, at, [by]) VALUES (@c, @i, @d, @s, @a, @b);"))
            {
                PCol(k, "@c", col); PId(k, "@i", id);
                if (op != "delete") { k.Parameters.Add("@d", SqlDbType.NVarChar, -1).Value = data; k.Parameters.Add("@s", SqlDbType.BigInt).Value = seq; PFecha(k, "@a", at); PTexto(k, "@b", by); }
                k.ExecuteNonQuery();
            }
            if (op != "delete") AsignarIds(c, t, col, id);   // un tag nuevo recibe su ID en la misma transacción
            t.Commit();
            var json = "{\"seq\":" + seq + ",\"col\":" + JsonSerializer.Serialize(col) + ",\"id\":" + JsonSerializer.Serialize(id) + ",\"type\":\"" + tipo + "\"" + (data != null ? ",\"data\":" + data : "") + "}";
            return (seq, json);
        }
        finally { wlock.Release(); }
    }

    public void TouchUser(Usuario u)
    {
        using var c = Open();
        using var k = Cmd(c, null, @"UPDATE gestion.usuarios SET cuenta = @c, correo = @e, nombre = @n, ultima = @t WHERE uid = @u;
            IF @@ROWCOUNT = 0 INSERT INTO gestion.usuarios (uid, cuenta, correo, nombre, primera, ultima) VALUES (@u, @c, @e, @n, @t, @t);");
        k.Parameters.Add("@u", SqlDbType.VarChar, 100).Value = u.Uid; PTexto(k, "@c", u.Cuenta); PTexto(k, "@e", u.Correo, 320); PTexto(k, "@n", u.Nombre); PFecha(k, "@t", DateTime.UtcNow);
        k.ExecuteNonQuery();
    }
    public string? UserName(string uid)
    {
        using var c = Open(); using var k = Cmd(c, null, "SELECT nombre FROM gestion.usuarios WHERE uid = @u");
        k.Parameters.Add("@u", SqlDbType.VarChar, 100).Value = uid; return k.ExecuteScalar() as string;
    }

    /* Importa una carpeta exportada de claude.ai (mismo criterio que la versión SQLite). */
    public int Import(string dir, bool replace)
    {
        if (!Directory.Exists(dir)) throw new DirectoryNotFoundException(dir);
        wlock.Wait();
        try
        {
            using var c = Open(); using var t = c.BeginTransaction();
            long count; using (var k = Cmd(c, t, "SELECT COUNT_BIG(*) FROM gestion.docs")) count = (long)k.ExecuteScalar()!;
            if (count > 0 && !replace) throw new InvalidOperationException($"La base ya tiene {count} documentos. Use --reemplazar para borrarlos e importar.");
            if (replace) Exec(c, t, "DELETE FROM gestion.docs; INSERT INTO gestion.cambios (col, id, tipo, at, [by]) VALUES ('*', '*', 'reemplazo', SYSUTCDATETIME(), N'importar');");
            int n = 0;
            foreach (var f in Directory.EnumerateFiles(dir, "*.json", SearchOption.AllDirectories))
            {
                var name = Path.GetFileName(f); if (name.StartsWith('.')) continue;
                var rel = Path.GetRelativePath(dir, Path.GetDirectoryName(f)!).Replace('\\', '/');
                var id = Path.GetFileNameWithoutExtension(f).Replace('@', '~');   // la exportación de claude.ai escribe "~" como "@" en el nombre del archivo
                if (!Paths.ValidCol(rel) || !Paths.ValidId(id)) { Console.WriteLine("  omitido (ruta no válida): " + f); continue; }
                var node = JsonNode.Parse(File.ReadAllText(f, System.Text.Encoding.UTF8)) as JsonObject;
                if (node == null) { Console.WriteLine("  omitido (no es objeto JSON): " + f); continue; }
                var data = node["data"] is JsonObject d && (node.ContainsKey("version") || node.ContainsKey("id")) ? d : node;
                var at = DateTime.UtcNow; long seq;
                using (var k = Cmd(c, t, "INSERT INTO gestion.cambios (col, id, tipo, at, [by]) OUTPUT INSERTED.seq VALUES (@c, @i, 'importado', @a, N'importar')"))
                { PCol(k, "@c", rel); PId(k, "@i", id); PFecha(k, "@a", at); seq = (long)k.ExecuteScalar()!; }
                using (var k = Cmd(c, t, @"UPDATE gestion.docs SET data = @d, seq = @s, at = @a, [by] = N'importar' WHERE col = @c AND id = @i;
                    IF @@ROWCOUNT = 0 INSERT INTO gestion.docs (col, id, data, seq, at, [by]) VALUES (@c, @i, @d, @s, @a, N'importar');"))
                { PCol(k, "@c", rel); PId(k, "@i", id); k.Parameters.Add("@d", SqlDbType.NVarChar, -1).Value = data.ToJsonString(); k.Parameters.Add("@s", SqlDbType.BigInt).Value = seq; PFecha(k, "@a", at); k.ExecuteNonQuery(); }
                n++;
            }
            t.Commit(); return n;
        }
        finally { wlock.Release(); }
    }

    public string DumpJson()
    {
        using var c = Open(); using var k = Cmd(c, null, "SELECT col, id, data FROM gestion.docs ORDER BY col, id");
        using var rd = k.ExecuteReader();
        IEnumerable<(string, string, string)> Filas() { while (rd.Read()) yield return (rd.GetString(0), rd.GetString(1), rd.GetString(2)); }
        return Respaldo.Volcado(Filas());
    }

    public Contenido Leer()
    {
        var r = new Contenido();
        Trazabilidad.Esquema(cs);   // el respaldo la incluye; en una base recién creada todavía no existe
        using var c = Open(); using var t = c.BeginTransaction(IsolationLevel.Snapshot);
        using (var k = Cmd(c, t, "SELECT col, id, seq, at, [by], data FROM gestion.docs ORDER BY col, id")) using (var rd = k.ExecuteReader())
            while (rd.Read()) r.Docs.Add(new FilaDoc(rd.GetString(0), rd.GetString(1), rd.GetInt64(2), rd.GetDateTime(3), rd.IsDBNull(4) ? null : rd.GetString(4), rd.GetString(5)));
        using (var k = Cmd(c, t, "SELECT seq, col, id, tipo, at, [by] FROM gestion.cambios ORDER BY seq")) using (var rd = k.ExecuteReader())
            while (rd.Read()) r.Cambios.Add(new FilaCambio(rd.GetInt64(0), rd.GetString(1), rd.GetString(2), rd.GetString(3), rd.GetDateTime(4), rd.IsDBNull(5) ? null : rd.GetString(5)));
        using (var k = Cmd(c, t, "SELECT uid, cuenta, correo, nombre, primera, ultima FROM gestion.usuarios ORDER BY uid")) using (var rd = k.ExecuteReader())
            while (rd.Read()) r.Usuarios.Add(new FilaUsuario(rd.GetString(0), rd.GetString(1), rd.IsDBNull(2) ? null : rd.GetString(2), rd.IsDBNull(3) ? null : rd.GetString(3),
                rd.IsDBNull(4) ? null : rd.GetDateTime(4), rd.IsDBNull(5) ? null : rd.GetDateTime(5)));
        using (var k = Cmd(c, t, "SELECT num, tid, col, doc, asignado FROM catalogo.tag ORDER BY num")) using (var rd = k.ExecuteReader())
            while (rd.Read()) r.Tags.Add(new FilaTag(rd.GetInt32(0), rd.GetString(1), rd.IsDBNull(2) ? null : rd.GetString(2), rd.IsDBNull(3) ? null : rd.GetString(3), rd.GetDateTime(4)));
        foreach (var tabla in TablasCatalogo)
        {
            using var k = Cmd(c, t, $"SELECT * FROM {tabla} ORDER BY 1"); using var rd = k.ExecuteReader();
            var cols = Enumerable.Range(0, rd.FieldCount).Select(rd.GetName).ToArray(); var filas = new List<JsonArray>();
            while (rd.Read())
            {
                var fila = new JsonArray();
                for (var i = 0; i < rd.FieldCount; i++)
                    fila.Add(rd.IsDBNull(i) ? null : rd.GetValue(i) switch
                    {
                        string s => JsonValue.Create(s), int n => JsonValue.Create(n), long n => JsonValue.Create(n), short n => JsonValue.Create(n),
                        bool b => JsonValue.Create(b), DateTime d => JsonValue.Create(Fecha.Texto(d)), Guid g => JsonValue.Create(g.ToString("D")),
                        var o => JsonValue.Create(Convert.ToString(o, System.Globalization.CultureInfo.InvariantCulture))
                    });
                filas.Add(fila);
            }
            if (filas.Count > 0) r.Tablas.Add(new TablaExtra(tabla, cols, filas));
        }
        t.Commit(); return r;
    }

    /* Carga todo el contenido conservando los números de secuencia y los IDs de tag (carga masiva). */
    public void Cargar(Contenido x, bool reemplazar)
    {
        Trazabilidad.Esquema(cs);
        // 28-12-2026: la Etiquetadora pasó a la Estación y su esquema «etiquetas» se borró: los respaldos anteriores traen sus tablas y se ignoran.
        x.Tablas.RemoveAll(te => te.Nombre.StartsWith("etiquetas."));
        wlock.Wait();
        try
        {
            using var c = Open(); using var t = c.BeginTransaction();
            long hay; using (var k = Cmd(c, t, "SELECT (SELECT COUNT_BIG(*) FROM gestion.docs) + (SELECT COUNT_BIG(*) FROM gestion.cambios) + (SELECT COUNT_BIG(*) FROM catalogo.tag)")) hay = (long)k.ExecuteScalar()!;
            if (hay > 0 && !reemplazar) throw new InvalidOperationException("La base de SQL Server ya tiene datos. Use --reemplazar para borrarlos y cargar de nuevo.");
            // Una base nueva ya trae destinatarios por defecto: mandan los del respaldo.
            if (hay == 0 && x.Tablas.Any(te => te.Nombre == "gestion.ronda_destinatario")) Exec(c, t, "DELETE FROM gestion.ronda_destinatario");
            if (reemplazar)
            {
                foreach (var tabla in TablasCatalogo.Reverse().Where(n => n != Trazabilidad.Tabla)) Exec(c, t, $"DELETE FROM {tabla}");
                Exec(c, t, "DELETE FROM ingesta.foto; DELETE FROM catalogo.tag; DELETE FROM gestion.docs; DELETE FROM gestion.cambios; DELETE FROM gestion.usuarios;");
            }

            var cambios = new DataTable(); cambios.Columns.Add("seq", typeof(long)); cambios.Columns.Add("col"); cambios.Columns.Add("id"); cambios.Columns.Add("tipo"); cambios.Columns.Add("at", typeof(DateTime)); cambios.Columns.Add("by");
            foreach (var r in x.Cambios) cambios.Rows.Add(r.Seq, r.Col, r.Id, r.Tipo, r.At, (object?)r.By ?? DBNull.Value);
            Masivo(c, t, "gestion.cambios", cambios, SqlBulkCopyOptions.KeepIdentity);

            var docs = new DataTable(); docs.Columns.Add("col"); docs.Columns.Add("id"); docs.Columns.Add("data"); docs.Columns.Add("seq", typeof(long)); docs.Columns.Add("at", typeof(DateTime)); docs.Columns.Add("by");
            foreach (var r in x.Docs) docs.Rows.Add(r.Col, r.Id, r.Data, r.Seq, r.At, (object?)r.By ?? DBNull.Value);
            Masivo(c, t, "gestion.docs", docs, SqlBulkCopyOptions.Default);

            var usuarios = new DataTable(); usuarios.Columns.Add("uid"); usuarios.Columns.Add("cuenta"); usuarios.Columns.Add("correo"); usuarios.Columns.Add("nombre"); usuarios.Columns.Add("primera", typeof(DateTime)); usuarios.Columns.Add("ultima", typeof(DateTime));
            foreach (var r in x.Usuarios) usuarios.Rows.Add(r.Uid, r.Cuenta, (object?)r.Correo ?? DBNull.Value, (object?)r.Nombre ?? DBNull.Value, (object?)r.Primera ?? DBNull.Value, (object?)r.Ultima ?? DBNull.Value);
            Masivo(c, t, "gestion.usuarios", usuarios, SqlBulkCopyOptions.Default);

            var tags = new DataTable(); tags.Columns.Add("num", typeof(int)); tags.Columns.Add("tid"); tags.Columns.Add("col"); tags.Columns.Add("doc"); tags.Columns.Add("asignado", typeof(DateTime));
            foreach (var r in x.Tags) tags.Rows.Add(r.Num, r.Tid, (object?)r.Col ?? DBNull.Value, (object?)r.Doc ?? DBNull.Value, r.Asignado);
            Masivo(c, t, "catalogo.tag", tags, SqlBulkCopyOptions.Default);

            // Catálogo vivo (etapa 2): cada tabla se arma con los tipos de la base de destino.
            foreach (var te in x.Tablas)
            {
                if (!TablasCatalogo.Contains(te.Nombre)) throw new InvalidDataException("Tabla desconocida en el respaldo: " + te.Nombre);
                var dt = new DataTable();
                using (var k = Cmd(c, t, $"SELECT TOP 0 * FROM {te.Nombre}")) using (var rd = k.ExecuteReader()) dt.Load(rd);
                foreach (DataColumn dc in dt.Columns) { dc.ReadOnly = false; dc.AllowDBNull = true; dc.AutoIncrement = false; dc.MaxLength = -1; }
                foreach (var f in te.Filas)
                {
                    var row = dt.NewRow();
                    for (var i = 0; i < te.Columnas.Length; i++)
                    {
                        var dc = dt.Columns[te.Columnas[i]] ?? throw new InvalidDataException($"La tabla {te.Nombre} no tiene la columna {te.Columnas[i]}.");
                        var v = f[i];
                        row[dc] = v == null ? DBNull.Value
                            : dc.DataType == typeof(DateTime) ? Fecha.Leer(v.GetValue<string>()) ?? (object)DBNull.Value
                            : dc.DataType == typeof(Guid) ? Guid.Parse(v.GetValue<string>())
                            : dc.DataType == typeof(bool) ? v.GetValue<bool>()
                            : dc.DataType == typeof(int) ? v.GetValue<int>()
                            : dc.DataType == typeof(long) ? v.GetValue<long>()
                            : dc.DataType == typeof(short) ? v.GetValue<short>()
                            : dc.DataType == typeof(float) ? float.Parse(v.GetValue<string>(), System.Globalization.CultureInfo.InvariantCulture)
                            : v.GetValue<string>();
                    }
                    dt.Rows.Add(row);
                }
                // El registro de actividad solo admite agregar: si el destino ya tiene, entran los que faltan y toman un número nuevo.
                var conservar = SqlBulkCopyOptions.KeepIdentity;
                if (te.Nombre == Trazabilidad.Tabla)
                {
                    var ya = new HashSet<Guid>(); using (var k = Cmd(c, t, $"SELECT uid FROM {te.Nombre}")) using (var rd = k.ExecuteReader()) while (rd.Read()) ya.Add(rd.GetGuid(0));
                    if (ya.Count > 0)
                    {
                        foreach (var fila in dt.Rows.Cast<DataRow>().Where(f => ya.Contains((Guid)f["uid"])).ToList()) dt.Rows.Remove(fila);
                        dt.PrimaryKey = []; dt.Constraints.Clear(); dt.Columns.Remove("id"); conservar = SqlBulkCopyOptions.Default;
                    }
                }
                Masivo(c, t, te.Nombre, dt, conservar);
            }
            t.Commit();
        }
        finally { wlock.Release(); }
    }
    static void Masivo(SqlConnection c, SqlTransaction t, string tabla, DataTable dt, SqlBulkCopyOptions o)
    {
        if (dt.Rows.Count == 0) return;
        using var bc = new SqlBulkCopy(c, o | SqlBulkCopyOptions.CheckConstraints, t) { DestinationTableName = tabla, BulkCopyTimeout = 600, BatchSize = 5000 };
        foreach (DataColumn col in dt.Columns) bc.ColumnMappings.Add(col.ColumnName, col.ColumnName);
        bc.WriteToServer(dt);
    }

    /* Respaldo portátil en JSON comprimido: se restaura con "importar-respaldo" en cualquier versión de SQL Server. */
    public const string Compartido = "sin_registro_de_actividad";
    public string? Respaldar(string dir)
    {
        var f = Path.Combine(dir, $"gestor_{DateTime.Now:yyyyMMdd_HHmm}.json.gz");
        if (File.Exists(f)) return null;
        var x = Leer();
        // Versión para la copia compartida (SharePoint): sin el registro de actividad de las personas. Primero esta: si falla, se reintenta todo.
        var comp = Path.Combine(dir, Compartido); Directory.CreateDirectory(comp);
        var evento = x.Tablas.FirstOrDefault(t => t.Nombre == Trazabilidad.Tabla); if (evento != null) x.Tablas.Remove(evento);
        Respaldo.Escribir(x, Path.Combine(comp, Path.GetFileName(f)), "SqlServer");
        if (evento != null) x.Tablas.Add(evento);
        Respaldo.Escribir(x, f, "SqlServer"); return f;
    }
}
