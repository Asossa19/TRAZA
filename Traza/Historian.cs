// Gestor de Tags · etapa 2 · único punto de acceso a HISTORIAN03 (SOLO LECTURA).
// Reglas (documento de arquitectura, "Protección de HISTORIAN03"):
//  - solo plantillas SELECT escritas aquí, sin SQL de usuarios; cada una pasa por la misma guardia que sql\ejecutar_consulta.ps1;
//  - 2 consultas a la vez como máximo, 30 s de tiempo límite, siempre con TOP;
//  - sin reintentos en ciclo: tras 5 fallas seguidas se pausa 5 minutos (decisión del usuario, 26-11-2026; antes 3 y 15);
//  - cada consulta queda en la bitácora (operacion.consulta);
//  - defensa adicional: cada consulta corre dentro de una transacción que se deshace al terminar.
// La cuenta de desarrollo (aaUsers) tiene EXECUTE en 197 procedimientos: por eso la guardia no es opcional.
using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

public sealed class HistorianCfg
{
    public bool Activo { get; set; } = true;            // false: el Gestor no consulta el Historian
    public string Servidor { get; set; } = "HISTORIAN03";
    public string Base { get; set; } = "Runtime";
    public string Simulacion { get; set; } = "";        // carpeta con fotos JSON que reemplaza al Historian (pruebas)
    public int RevisarCadaMin { get; set; } = 15;       // cada cuánto se revisa si toca la revisión diaria
    public int ReintentoSinConexionMin { get; set; } = 5;   // 28-12-2026: sin conexión (VPN apagada), cada cuánto se vuelve a probar (mínimo 5)
    // DateCreated de Tag y TagHistory viene en hora local del servidor (UTC−6, comprobado el 23-11-2026: las altas
    // se concentran entre 7 y 17 h). El Gestor guarda todo en UTC.
    public string ZonaHoraria { get; set; } = "Central America Standard Time";
    // Etapa 3: plazo sin cambios para los analógicos (TagType 1 y 7). Los discretos y textos solo se revisan por calidad,
    // salvo que una excepción del tag les ponga un plazo (decisión del usuario, 23-11-2026).
    public int SaludPlazoHoras { get; set; } = 24;
    // Etapa 4: tope de la caché de gráficas (arquitectura: 3 GB). Con compresión de página, ~100 millones de filas.
    public long CacheMaxFilas { get; set; } = 100_000_000;
}

/* Misma lista prohibida que sql\ejecutar_consulta.ps1: se revisa el texto sin comentarios ni literales. */
public static class Guardia
{
    static readonly Regex Prohibido = new(
        @"\b(INSERT|UPDATE|DELETE|MERGE|TRUNCATE|CREATE|ALTER|DROP|GRANT|REVOKE|DENY|EXEC|EXECUTE|DBCC|BACKUP|RESTORE|KILL|SHUTDOWN|INTO|OPENROWSET|OPENQUERY|RECONFIGURE)\b|\b(sp_|xp_|ww_|aa)\w*\s*\(?|#\w",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    /* null si es de solo lectura; si no, las palabras encontradas. */
    public static string? Revisar(string sql)
    {
        var limpio = Regex.Replace(sql, @"(?s)/\*.*?\*/", " ");
        limpio = Regex.Replace(limpio, @"--[^\r\n]*", " ");
        limpio = Regex.Replace(limpio, @"'([^']|'')*'", "''");
        var h = Prohibido.Matches(limpio).Select(m => m.Value.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return h.Count == 0 ? null : string.Join(", ", h);
    }
}

/* Las únicas consultas que el Gestor puede hacer a HISTORIAN03 en la etapa 2: solo tablas de configuración, con TOP. */
public static class Plantillas
{
    public static readonly IReadOnlyDictionary<string, string> Sql = new Dictionary<string, string>
    {
        ["ping"] = "SELECT 1 AS ok",
        // Medición (aprobada por el usuario el 26-11-2026: una vez por minuto). Los tags de sistema del propio Historian: carga de consultas de
        // todos los clientes, CPU por servicio, disco, memoria, caché, errores y espacio. Es la misma consulta que Tags_Historian\sql\21.
        ["salud_historian"] = @"SELECT TOP 50 TagName, DateTime, Value
                     FROM Live
                     WHERE TagName IN ('SysTagHoursQueried', 'SysEventHoursQueried', 'SysHistoryClients', 'SysHistoryCacheFaults', 'SysHistoryCacheUsed',
                       'SysPerfCPUTotal', 'SysPerfCPUMax', 'SysPerfRetrievalCPU', 'SysPerfSQLServerCPU', 'SysPerfStorageCPU', 'SysPerfIndexingCPU',
                       'SysPerfClientAccessPointCPU', 'SysPerfDiskTime', 'SysPerfMemoryPages', 'SysPerfAvailableMBytes',
                       'SysRetrieval', 'SysStorage', 'SysOLEDB', 'SysClientAccessPoint', 'SysStatusMode', 'SysMinutesRun',
                       'SysErrErrCnt', 'SysWarnErrCnt', 'SysCritErrCnt', 'SysFatalErrCnt',
                       'SysDataAcqOverallItemsPerSec', 'SysStatusRxItemsPerSec', 'SysStatusTopicsRxData', 'SysStatusSFDataPending',
                       'SysSpaceMain', 'SysSpacePerm', 'SysSpaceBuffer', 'SysSpaceAlt',
                       'SysReplication', 'SysReplicationTotalTags1', 'SysReplicationValuesPerSec1', 'SysReplicationValuesPerSecTotal', 'SysReplicationSyncQueueItemsTotal')
                       AND wwTimeZone = 'UTC'",
        ["tags"] = @"SELECT TOP 20000 TagName, wwTagKey, TagId, TagType, Description, IOServerKey, TopicKey, ItemName, AcquisitionType, AcquisitionRate,
                       StorageType, StorageRate, TimeDeadband, DeadbandType, ServerTimeStamp, ChannelStatus, AIHistory, CurrentEditor, Status, DateCreated, CreatedBy
                     FROM Tag ORDER BY TagName",
        ["analogicos"] = @"SELECT TOP 20000 a.TagName, e.Unit, a.MinEU, a.MaxEU, a.MinRaw, a.MaxRaw, a.Scaling, a.RawType, a.ValueDeadband, a.IntegerSize,
                       a.SignedInteger, a.RateDeadband, a.InterpolationType, a.RolloverValue
                     FROM AnalogTag a LEFT JOIN EngineeringUnit e ON e.EUKey = a.EUKey ORDER BY a.TagName",
        ["discretos"] = @"SELECT TOP 20000 d.TagName, m.Message0, m.Message1 FROM DiscreteTag d LEFT JOIN Message m ON m.MessageKey = d.MessageKey ORDER BY d.TagName",
        ["textos"] = "SELECT TOP 20000 TagName, MaxLength, DoubleByte FROM StringTag ORDER BY TagName",
        ["topics"] = "SELECT TOP 5000 TopicKey, IOServerKey, StorageNodeKey, Name, TimeOut, Status, LateData, IdleDuration, ProcessingInterval FROM Topic ORDER BY TopicKey",
        ["ioservers"] = "SELECT TOP 2000 IOServerKey, IODriverKey, StorageNodeKey, ApplicationName, Path, ComputerName, AltComputerName, AutoStart, ExeType, Status FROM IOServer ORDER BY IOServerKey",
        ["iodrivers"] = @"SELECT TOP 500 IODriverKey, StorageNodeKey, ComputerName, AltComputerName, StoreForwardMode, StoreForwardPath, MinMBThreshold, Status, Enabled,
                       StoreForwardDuration, AutonomousStartupTimeout, BufferCount, FileChunkSize, ForwardingDelay, ConnectionTimeout
                     FROM IODriver ORDER BY IODriverKey",
        ["unidades"] = "SELECT TOP 2000 EUKey, Unit, DefaultTagRate, IntegralDivisor FROM EngineeringUnit ORDER BY EUKey",
        // Historia de versiones que guarda el propio Historian (desde 2021). Solo se lee para armar la línea base.
        ["historia_tags"] = @"SELECT TOP 20000 TagId, TagName, Description, AcquisitionType, StorageType, StorageRate, TagType, TimeDeadband, DateCreated, CreatedBy,
                       Unit, MinEU, MaxEU, MinRaw, MaxRaw, Scaling, RawType, ValueDeadband, RateDeadband, InterpolationType, Message0, Message1, MaxLength
                     FROM TagHistory ORDER BY DateCreated, TagName",
    };
    /* Las que forman la foto diaria de configuración, en el orden en que se piden. */
    public static readonly string[] Foto = { "ioservers", "iodrivers", "topics", "unidades", "tags", "analogicos", "discretos", "textos" };

    /* Etapa 3 (salud de los datos), aprobada por el usuario el 23-11-2026: Live por lotes de topics, ~500 tags y TOP 600 por consulta,
       10 s de pausa entre lotes, una vez por noche. {topics} solo admite enteros (TopicKey del catálogo). */
    public static readonly Dictionary<string, string> ConTopics = new()
    {
        ["vivo"] = @"SELECT TOP 600 l.TagName, l.DateTime, l.Quality, l.QualityDetail, l.OPCQuality
                     FROM Live l
                     WHERE l.TagName IN (SELECT TagName FROM Tag WHERE TopicKey IN ({topics}))
                       AND l.wwTimeZone = 'UTC'",
        // Piloto de réplica (aprobado por el usuario el 26-11-2026): estado actual de los tags de una central, cada 15 s, por lotes de topics.
        ["replica_estado"] = @"SELECT TOP 600 l.TagName, l.DateTime, l.Value, l.Quality, l.QualityDetail, l.OPCQuality
                     FROM Live l
                     WHERE l.TagName IN (SELECT TagName FROM Tag WHERE TopicKey IN ({topics}))
                       AND l.wwTimeZone = 'UTC'",
    };
    /* Etapa 4 (gráficas), aprobadas por el usuario el 23-11-2026: historia a demanda (≤ 8 tags y ≤ 24 h por gráfica, 1 valor por minuto)
       y tiempo real (Live cada 5 s, una sola consulta compartida, ≤ 50 tags). {tags} = nombres del catálogo entre comillas (escapadas),
       {desde}/{hasta} = fechas UTC con formato fijo. */
    public static readonly Dictionary<string, string> ConTags = new()
    {
        ["historia_analogica"] = @"SELECT TOP 80000 TagName, StartDateTime, Average, Minimum, Maximum, PercentGood
                     FROM AnalogSummaryHistory
                     WHERE TagName IN ({tags})
                       AND StartDateTime >= '{desde}' AND EndDateTime <= '{hasta}'
                       AND wwRetrievalMode = 'Cyclic' AND wwResolution = 60000 AND wwTimeZone = 'UTC'",
        ["historia_discreta"] = @"SELECT TOP 80000 TagName, DateTime, Value, QualityDetail, OPCQuality
                     FROM History
                     WHERE TagName IN ({tags})
                       AND DateTime >= '{desde}' AND DateTime <= '{hasta}'
                       AND wwRetrievalMode = 'Cyclic' AND wwResolution = 60000 AND wwTimeZone = 'UTC'",
        ["vivo_tags"] = @"SELECT TOP 60 TagName, DateTime, Value, Quality, QualityDetail
                     FROM Live
                     WHERE TagName IN ({tags}) AND wwTimeZone = 'UTC'",
        // Piloto de réplica (aprobado por el usuario el 26-11-2026): historia incremental, cada valor guardado (Delta; sin wwResolution,
        // que en Delta no aplica). Lotes de 50 tags y hasta 1 h por consulta (24 h solo para los conteos de la verificación nocturna).
        // TOP: 50 tags × 1 h × 1 valor/s = 180.000; si se llega al tope, el tramo se parte en dos.
        ["replica_delta"] = @"SELECT TOP 200000 TagName, DateTime, Value, QualityDetail, OPCQuality
                     FROM History
                     WHERE TagName IN ({tags})
                       AND DateTime >= '{desde}' AND DateTime <= '{hasta}'
                       AND wwRetrievalMode = 'Delta' AND wwTimeZone = 'UTC'",
        ["replica_conteo"] = @"SELECT TOP 50 TagName, COUNT(*) AS filas, SUM(CASE WHEN DateTime > '{desde}' THEN 1 ELSE 0 END) AS dentro
                     FROM History
                     WHERE TagName IN ({tags})
                       AND DateTime >= '{desde}' AND DateTime <= '{hasta}'
                       AND wwRetrievalMode = 'Delta' AND wwTimeZone = 'UTC'
                     GROUP BY TagName",
    };
    public static readonly Dictionary<string, string> Calidades = new()
    {
        ["calidades"] = "SELECT TOP 2000 QualityDetail AS codigo, QualityString AS texto FROM QualityMap WHERE QualityDetail < 1024 ORDER BY QualityDetail",
        ["calidades_opc"] = "SELECT TOP 300 OPCQuality AS codigo, Description AS texto FROM OPCQualityMap ORDER BY OPCQuality",
    };
    static Plantillas()
    {
        var todas = (Dictionary<string, string>)Sql;
        foreach (var (k, v) in ConTopics.Concat(Calidades).Concat(ConTags)) todas[k] = v;
    }
}

/* Valor de una celda como texto canónico: así la foto real y la simulada se comparan igual. */
public static class Canon
{
    public static string? Texto(object? v) => v switch
    {
        null or DBNull => null,
        string s => s,
        bool b => b ? "1" : "0",
        double d => d.ToString("R", CultureInfo.InvariantCulture),
        float f => f.ToString("R", CultureInfo.InvariantCulture),
        DateTime t => t.ToString("yyyy-MM-ddTHH:mm:ss.fff", CultureInfo.InvariantCulture),
        Guid g => g.ToString("D"),
        byte[] bytes => Convert.ToHexString(bytes),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => v.ToString()
    };
}

/* Medición (26-11-2026, esquema v10): Tags = tags pedidos; HorasTag = tags × horas del rango (0 en Live y configuración, que son fotos);
   EsperaMs = tiempo esperando un cupo del gobernador; Tipo = grupo del origen (si falta, se deduce del origen al guardar). */
public sealed record RegistroConsulta(DateTime Inicio, int DuracionMs, string Plantilla, string Origen, string? Detalle, int? Filas, string Resultado, string? Error,
    int? Tags = null, double? HorasTag = null, int? EsperaMs = null, string? Tipo = null);

public sealed class GobernadorPausado(DateTime hasta)
    : Exception($"Las consultas a HISTORIAN03 están en pausa hasta las {hasta.ToLocalTime():HH:mm} ({Gobernador.FallasParaPausa} fallas seguidas).");

public sealed class Gobernador
{
    public const int CuposMax = 2, FallasParaPausa = 5, TiempoLimiteSeg = 30, MinutosDePausa = 5;
    static readonly TimeSpan Pausa = TimeSpan.FromMinutes(Gobernador.MinutosDePausa);
    readonly string? cs, carpetaSim;
    readonly SemaphoreSlim cupos = new(CuposMax, CuposMax);
    readonly object lk = new(); int fallas; DateTime pausaHasta = DateTime.MinValue; readonly Queue<int> ultimos = new();
    public Action<RegistroConsulta>? Bitacora { get; set; }
    public string Origen { get; }
    public bool Simulado => carpetaSim != null;
    public bool Activo { get; }
    public TimeZoneInfo Zona { get; }
    /* Fecha del Historian (hora local del servidor) → UTC. */
    public DateTime? Utc(string? s) =>
        DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(d, DateTimeKind.Unspecified), Zona) : null;

    public Gobernador(HistorianCfg c, string raiz)
    {
        Activo = c.Activo;
        try { Zona = TimeZoneInfo.FindSystemTimeZoneById(c.ZonaHoraria); }
        catch (TimeZoneNotFoundException) { Zona = TimeZoneInfo.CreateCustomTimeZone("UTC-6", TimeSpan.FromHours(-6), "UTC-6", "UTC-6"); }
        foreach (var (n, sql) in Plantillas.Sql)
        {
            var g = Guardia.Revisar(sql.Replace("{topics}", "0").Replace("{tags}", "'X'").Replace("{desde}", "2000-01-01 00:00:00").Replace("{hasta}", "2000-01-01 00:00:00"));
            if (g != null) throw new InvalidOperationException($"La plantilla '{n}' no pasa la guardia de solo lectura: {g}");
        }
        if (!string.IsNullOrWhiteSpace(c.Simulacion))
        {
            carpetaSim = Path.GetFullPath(Path.IsPathRooted(c.Simulacion) ? c.Simulacion : Path.Combine(raiz, c.Simulacion));
            Origen = "simulación (" + carpetaSim + ")";
            return;
        }
        var b = new SqlConnectionStringBuilder
        {
            DataSource = c.Servidor, InitialCatalog = c.Base, IntegratedSecurity = true,
            ApplicationIntent = ApplicationIntent.ReadOnly, ApplicationName = "TRAZA",   // así TI la reconoce en sus monitores
            ConnectTimeout = 10, Encrypt = SqlConnectionEncryptOption.Optional, TrustServerCertificate = true, MaxPoolSize = CuposMax,
        };
        cs = b.ConnectionString;
        Origen = $"{c.Servidor} / {c.Base}";
    }

    public DateTime? PausaHasta { get { lock (lk) return DateTime.UtcNow < pausaHasta ? pausaHasta : null; } }
    /* Cupos libres en este momento. La réplica solo consulta si están los dos libres: las personas van primero. */
    public int CuposLibres => cupos.CurrentCount;
    /* Autofreno: si el tiempo medio de las últimas 10 consultas pasa de 5 s, las tareas alargan sus pausas. */
    public bool Lento { get { lock (lk) return ultimos.Count >= 3 && ultimos.Average() > 5000; } }

    static readonly Regex NombreValido = new(@"^[^\x00-\x1F\x7F]{1,256}$");

    /* Los datos variables que entran al texto de una consulta (el Historian no acepta variables en Live ni en las vistas de historial):
       TopicKey enteros, nombres de tags del catálogo (entre comillas, con ' escapada) y fechas UTC con formato fijo. Todo se valida aquí. */
    public async Task<DataTable> Consultar(string plantilla, string origen, string? detalle = null, CancellationToken ct = default,
        IReadOnlyCollection<int>? topics = null, IReadOnlyCollection<string>? tags = null, DateTime? desde = null, DateTime? hasta = null, bool registrar = true)
    {
        if (!Plantillas.Sql.TryGetValue(plantilla, out var sql)) throw new ArgumentException("Plantilla desconocida: " + plantilla);
        if (sql.Contains("{topics}") != (topics != null)) throw new ArgumentException($"La plantilla {plantilla} {(topics == null ? "necesita" : "no lleva")} topics.");
        if (topics != null)
        {
            if (topics.Count == 0 || topics.Count > 200) throw new ArgumentException($"La plantilla {plantilla} necesita entre 1 y 200 topics.");
            sql = sql.Replace("{topics}", string.Join(",", topics.Select(t => t.ToString(CultureInfo.InvariantCulture))));
        }
        if (sql.Contains("{tags}") != (tags != null)) throw new ArgumentException($"La plantilla {plantilla} {(tags == null ? "necesita" : "no lleva")} tags.");
        if (tags != null)
        {
            // Aprobado: 50 en tiempo real y 50 por consulta de historial (copia de seguimiento, etapa 5). Las gráficas limitan a 8 por su cuenta.
            const int maximo = 50;
            if (tags.Count == 0 || tags.Count > maximo) throw new ArgumentException($"La plantilla {plantilla} admite entre 1 y {maximo} tags.");
            if (tags.Any(t => !NombreValido.IsMatch(t))) throw new ArgumentException("Nombre de tag no válido.");
            sql = sql.Replace("{tags}", string.Join(", ", tags.Select(t => "'" + t.Replace("'", "''") + "'")));
        }
        if (sql.Contains("{desde}") != (desde != null) || sql.Contains("{hasta}") != (hasta != null))
            throw new ArgumentException($"La plantilla {plantilla} necesita desde y hasta.");
        if (desde != null && hasta != null)
        {
            if (hasta <= desde || hasta - desde > TimeSpan.FromHours(24) + TimeSpan.FromMinutes(1)) throw new ArgumentException("El rango debe ser de 24 h como máximo.");
            sql = sql.Replace("{desde}", desde.Value.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture))
                     .Replace("{hasta}", hasta.Value.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
        }
        var g = Guardia.Revisar(sql);
        if (g != null) throw new InvalidOperationException("Guardia de solo lectura: " + g);
        if (PausaHasta is { } h) throw new GobernadorPausado(h);
        var espera = Stopwatch.StartNew();
        await cupos.WaitAsync(ct);
        espera.Stop();
        var nTags = tags?.Count; var horasTag = tags != null && desde != null && hasta != null ? tags.Count * (hasta.Value - desde.Value).TotalHours : 0;
        var inicio = DateTime.UtcNow; var sw = Stopwatch.StartNew(); DataTable? dt = null; string? error = null;
        try
        {
            dt = carpetaSim != null ? LeerSimulacion(plantilla) : await Ejecutar(sql, ct);
            lock (lk) fallas = 0;
            return dt;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            error = e.Message;
            lock (lk) { if (++fallas >= FallasParaPausa) { pausaHasta = DateTime.UtcNow + Pausa; fallas = 0; } }
            throw;
        }
        finally
        {
            sw.Stop(); cupos.Release();
            lock (lk) { ultimos.Enqueue((int)sw.ElapsedMilliseconds); while (ultimos.Count > 10) ultimos.Dequeue(); }
            // El tiempo real (cada 5 s) se resume aparte; sus errores sí quedan uno por uno.
            if (registrar || error != null)
                try { Bitacora?.Invoke(new RegistroConsulta(inicio, (int)sw.ElapsedMilliseconds, plantilla, origen, detalle, dt?.Rows.Count, error == null ? "ok" : "error", error,
                    nTags, horasTag, (int)espera.ElapsedMilliseconds)); }
                catch { /* la bitácora nunca tumba una consulta */ }
        }
    }

    async Task<DataTable> Ejecutar(string sql, CancellationToken ct)
    {
        await using var c = new SqlConnection(cs);
        await c.OpenAsync(ct);
        await using var t = (SqlTransaction)await c.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var dt = new DataTable();
        await using (var k = new SqlCommand(sql, c, t) { CommandTimeout = TiempoLimiteSeg })
        await using (var rd = await k.ExecuteReaderAsync(ct))
            dt.Load(rd);
        await t.RollbackAsync(ct);   // nada de lo que haga esta conexión queda guardado
        return dt;
    }

    /* Simulación: <carpeta>\<plantilla>.json, un arreglo de objetos con valores de texto (o null). */
    DataTable LeerSimulacion(string plantilla)
    {
        var dt = new DataTable();
        if (plantilla == "ping") { dt.Columns.Add("ok", typeof(int)); dt.Rows.Add(1); return dt; }
        var f = Path.Combine(carpetaSim!, plantilla + ".json");
        if (!File.Exists(f)) throw new FileNotFoundException("La simulación no tiene " + plantilla + ".json", f);
        var arr = JsonNode.Parse(File.ReadAllText(f)) as JsonArray ?? throw new InvalidDataException(f + " no es un arreglo JSON.");
        foreach (var o in arr.OfType<JsonObject>())
            foreach (var kv in o) if (!dt.Columns.Contains(kv.Key)) dt.Columns.Add(kv.Key, typeof(string));
        foreach (var o in arr.OfType<JsonObject>())
        {
            var row = dt.NewRow();
            foreach (var kv in o) row[kv.Key] = kv.Value is JsonValue v ? (object?)Canon.Texto(v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : v.ToJsonString()) ?? DBNull.Value : DBNull.Value;
            dt.Rows.Add(row);
        }
        return dt;
    }

    /* Guarda una consulta como JSON de simulación (valores en texto canónico). */
    public static void GuardarSimulacion(DataTable dt, string archivo)
    {
        var arr = new JsonArray();
        foreach (DataRow r in dt.Rows)
        {
            var o = new JsonObject();
            foreach (DataColumn col in dt.Columns) o[col.ColumnName] = Canon.Texto(r[col]);
            arr.Add(o);
        }
        File.WriteAllText(archivo, arr.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
    }
}
