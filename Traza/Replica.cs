// TRAZA · piloto de réplica casi en tiempo real (26-11-2026, docs\DISENO_PILOTO_REPLICA_CUBU.md; frecuencias aprobadas por el usuario).
// Copia en la base de TRAZA los datos de una central (CUBU) de HISTORIAN03, siempre a través del gobernador (solo SELECT, plantillas fijas):
// - R1 · estado actual: Live por lotes de topics cada 15 s → replica.estado (0 horas-tag; en la bitácora, un resumen por hora).
// - R2 · historia: History en modo Delta cada 5 min, lotes de 50 tags, desde la marca de cada lote menos 2 min → replica.valor_*.
//   Si hay atraso (VPN caída, primera carga), se pone al día por tramos de 1 h con 10 s de pausa, hasta 24 tramos por ciclo.
// - Repaso: a los 7 min de cada hora se vuelve a leer la hora anterior (datos atrasados de los IDAS); solo entra lo que falte.
// - Verificación: de madrugada, conteo por tag del día anterior contra el Historian; lo que no coincida se vuelve a traer.
// - Resumen por minuto de los analógicos (promedio ponderado en el tiempo, mínimo, máximo, % bueno) → replica.minuto.
// Frenos: las personas van primero (solo consulta con los dos cupos libres), salta ciclos si el Historian está exigido
// (CPU de recuperación > 20 %, CPU > 70 %, consultas de TRAZA lentas), se detiene con el gobernador en pausa, pausa manual del Owner,
// y un tag que falla se aísla partiendo el lote en dos (queda «saltado» hasta la verificación de la noche).
using System.Data;
using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Data.SqlClient;

public sealed class ReplicaCfg
{
    public bool Activo { get; set; } = false;          // interruptor general (también se puede pausar desde Administración)
    public string Central { get; set; } = "CUBU";
    public bool Estado { get; set; } = true;           // R1
    public bool Historia { get; set; } = true;         // R2, repaso y verificación
    public int EstadoSeg { get; set; } = 15;
    public int HistoriaMin { get; set; } = 5;
    public int MaxTagsHistoria { get; set; } = 0;      // 0 = todos; etapa de arranque: 50
    public int InicioHoras { get; set; } = 24;         // primera carga: cuántas horas hacia atrás
    public int RetencionDias { get; set; } = 30;       // valores originales de los analógicos
    public int HoraVerificacion { get; set; } = 2;     // hora local de la verificación nocturna
    public double PresupuestoHorasTagMin { get; set; } = 30;   // tope de carga de la historia (horas-tag por minuto, promedio por ciclo)
}

public sealed class Replica(string cs, Gobernador gob, HistorianCfg hcfg, ReplicaCfg cfg, Action<RegistroConsulta> bitacora, ILogger<Replica> log) : BackgroundService
{
    public const int LoteTags = 50, MaxFilas = 200_000, TramosPorCiclo = 24, LoteEstado = 550;
    public const double FrenoCpuRec = 20, FrenoCpu = 70, FrenoP95Ms = 3000;
    sealed record Tag(int Num, string Nombre, bool Analogico, int? Topic, DateTime? Inicio, DateTime? Marca, DateTime? ResumenHasta, bool Saltado);
    public sealed record Ciclo(DateTime Inicio, string Tipo, int Consultas, long Filas, long Nuevas, int Ms, string Resultado, string? Nota, double HorasTag = 0);
    sealed class Saltar(string motivo) : Exception(motivo);

    readonly object lk = new();
    readonly List<Ciclo> ciclos = new();
    string? freno; DateTime? frenoDesde; int intervaloHistoria = 0; volatile bool verificarYa;
    public void VerificarAhora() => verificarYa = true;   // botón «Verificar ahora» (Owner): adelanta la del día anterior
    List<List<int>> lotesTopics = new();
    // Resumen por hora del estado actual (para la bitácora)
    DateTime inicioResumen = DateTime.UtcNow; int nEstado, nEstadoError; long msEstado;
    DateTime? ultimoEstado;

    SqlConnection Abrir() { var c = new SqlConnection(cs); c.Open(); return c; }
    static DateTime Piso(DateTime d) => new(d.Ticks - d.Ticks % TimeSpan.TicksPerMinute, DateTimeKind.Utc);
    static DateTime Ms3(DateTime d) => new(d.Ticks - d.Ticks % TimeSpan.TicksPerMillisecond, DateTimeKind.Utc);
    static DateTime? U(SqlDataReader r, int i) => r.IsDBNull(i) ? null : DateTime.SpecifyKind(r.GetDateTime(i), DateTimeKind.Utc);

    /* ---------------- Ciclo principal ---------------- */
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(45), ct); } catch (OperationCanceledException) { return; }
        intervaloHistoria = Math.Max(1, cfg.HistoriaMin);
        DateTime proxEstado = DateTime.MinValue, proxHistoria = DateTime.MinValue, proxRepaso = ProximaHora(DateTime.UtcNow),
            proxVerif = ProximaVerificacion(DateTime.UtcNow), proxLimpieza = DateTime.UtcNow.AddMinutes(10), proxSync = DateTime.MinValue;
        while (!ct.IsCancellationRequested)
        {
            var ahora = DateTime.UtcNow;
            try
            {
                if (!cfg.Activo || !hcfg.Activo) Frenar(!cfg.Activo ? "Réplica desactivada en la configuración (Replica:Activo)." : "Lectura de HISTORIAN03 desactivada.");
                else
                {
                    if (ahora >= proxSync) { Sincronizar(); proxSync = ahora.AddHours(1); }
                    if (cfg.Estado && ahora >= proxEstado)
                    {
                        proxEstado = ahora.AddSeconds(Math.Max(5, cfg.EstadoSeg));
                        var f = Freno(); Frenar(f);
                        if (f == null) await CicloEstado(ct);
                    }
                    if (cfg.Historia && ahora >= proxHistoria)
                    {
                        var f = Freno(); Frenar(f);
                        if (f == null) { await CicloHistoria("historia", null, ct); intervaloHistoria = Math.Max(1, cfg.HistoriaMin); }
                        else intervaloHistoria = Math.Min(30, intervaloHistoria * 2);   // freno: alarga el intervalo hasta 30 min
                        proxHistoria = DateTime.UtcNow.AddMinutes(intervaloHistoria);
                    }
                    if (cfg.Historia && ahora >= proxRepaso)
                    {
                        if (Freno() == null) { await Repaso(ct); proxRepaso = ProximaHora(DateTime.UtcNow); }
                        else proxRepaso = ahora.AddMinutes(10);
                    }
                    if (cfg.Historia && (ahora >= proxVerif || verificarYa))
                    {
                        if (Freno() == null) { verificarYa = false; await Verificar(ct); proxVerif = ProximaVerificacion(DateTime.UtcNow); }
                        else { verificarYa = false; proxVerif = ahora.AddMinutes(30); }
                    }
                }
                if (ahora >= proxLimpieza) { Limpiar(); proxLimpieza = ahora.AddHours(6); }
                if (ahora - inicioResumen >= TimeSpan.FromHours(1)) ResumirBitacora();
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception e) { log.LogWarning("Réplica: {m}", e.Message); }
            try { await Task.Delay(TimeSpan.FromSeconds(1), ct); } catch (OperationCanceledException) { break; }
        }
        ResumirBitacora();
    }
    static DateTime ProximaHora(DateTime ahora) => new DateTime(ahora.Year, ahora.Month, ahora.Day, ahora.Hour, 0, 0, DateTimeKind.Utc).AddHours(1).AddMinutes(7);
    DateTime ProximaVerificacion(DateTime ahora)
    {
        var local = TimeZoneInfo.ConvertTimeFromUtc(ahora, gob.Zona);
        var cand = local.Date.AddHours(cfg.HoraVerificacion).AddMinutes(30);
        if (cand <= local) cand = cand.AddDays(1);
        return TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(cand, DateTimeKind.Unspecified), gob.Zona);
    }
    void Frenar(string? f) { lock (lk) { if (f != freno) frenoDesde = f == null ? null : DateTime.UtcNow; freno = f; } }

    /* Por qué no se debe consultar ahora (null = adelante). */
    string? Freno()
    {
        using var c = Abrir();
        using (var k = new SqlCommand("SELECT pausada, por FROM replica.control WHERE id = 1", c))
        using (var rd = k.ExecuteReader())
            if (rd.Read() && rd.GetBoolean(0)) return "Pausada" + (rd.IsDBNull(1) ? "" : " por " + rd.GetString(1)) + ".";
        if (gob.PausaHasta is { } p) return $"Consultas a HISTORIAN03 en pausa hasta las {p.ToLocalTime():HH:mm}.";
        using (var k = new SqlCommand("SELECT TOP 1 cpu_recuperacion, cpu_total FROM operacion.salud_historian WHERE minuto >= DATEADD(minute, -3, SYSUTCDATETIME()) ORDER BY minuto DESC", c))
        using (var rd = k.ExecuteReader())
            if (rd.Read())
            {
                if (!rd.IsDBNull(0) && rd.GetFloat(0) > FrenoCpuRec) return $"HISTORIAN03 exigido: CPU de recuperación {rd.GetFloat(0):0} %.";
                if (!rd.IsDBNull(1) && rd.GetFloat(1) > FrenoCpu) return $"HISTORIAN03 exigido: CPU total {rd.GetFloat(1):0} %.";
            }
        using (var k = new SqlCommand(@"SELECT TOP 1 PERCENTILE_CONT(0.95) WITHIN GROUP (ORDER BY duracion_ms) OVER () FROM operacion.consulta
                WHERE inicio >= DATEADD(minute, -15, SYSUTCDATETIME()) AND ISNULL(tipo, '') NOT IN ('replica', 'vivo', 'sondeo') AND origen NOT LIKE N'%(resumen)'", c))
            if (k.ExecuteScalar() is double p95 && p95 > FrenoP95Ms) return $"Las consultas de TRAZA están lentas (p95 {p95 / 1000:0.0} s en 15 min).";
        return null;
    }

    /* Espera hasta 30 s a que los dos cupos del gobernador estén libres (las personas van primero). */
    async Task EsperarCupos(CancellationToken ct)
    {
        for (var i = 0; i < 120; i++)
        {
            if (gob.CuposLibres >= Gobernador.CuposMax) return;
            await Task.Delay(250, ct);
        }
        throw new Saltar("Los cupos del gobernador estuvieron ocupados 30 s (hay personas consultando): se deja para el próximo ciclo.");
    }

    void Anotar(Ciclo c) { lock (lk) { ciclos.Insert(0, c); if (ciclos.Count > 40) ciclos.RemoveAt(ciclos.Count - 1); } }

    /* ---------------- Tags de la central ---------------- */
    /* Une replica.tag con el catálogo: altas de la central (analógicos y discretos vigentes), renombres y bajas. Arma los lotes de topics. */
    void Sincronizar()
    {
        using var c = Abrir();
        using (var k = new SqlCommand(@"
            MERGE replica.tag AS d
            USING (SELECT h.num, h.nombre, CASE WHEN JSON_VALUE(v.atributos, '$.TagType') = '1' THEN 1 ELSE 0 END AS analogico,
                          TRY_CAST(JSON_VALUE(v.atributos, '$.TopicKey') AS int) AS topic
                   FROM catalogo.tag_historian h JOIN catalogo.clasificacion cl ON cl.num = h.num
                   JOIN catalogo.tag_version v ON v.num = h.num AND v.hasta IS NULL
                   WHERE h.estado = 'vigente' AND h.sistema = 0 AND cl.central = @central AND JSON_VALUE(v.atributos, '$.TagType') IN ('1', '2')) AS s
            ON d.num = s.num
            WHEN MATCHED THEN UPDATE SET nombre = s.nombre, analogico = s.analogico, topic = s.topic, activo = 1
            WHEN NOT MATCHED BY TARGET THEN INSERT (num, nombre, analogico, topic, activo, agregado) VALUES (s.num, s.nombre, s.analogico, s.topic, 1, SYSUTCDATETIME())
            WHEN NOT MATCHED BY SOURCE AND d.activo = 1 THEN UPDATE SET activo = 0;", c))
        { k.Parameters.Add("@central", SqlDbType.NVarChar, 40).Value = cfg.Central; k.ExecuteNonQuery(); }
        // Lotes de topics para el estado actual: cada uno con hasta 550 tags (contando todos los tags vigentes del topic).
        var porTopic = new List<(int topic, int n)>();
        using (var k = new SqlCommand(@"SELECT r.topic, (SELECT COUNT(*) FROM catalogo.tag_version v JOIN catalogo.tag_historian h ON h.num = v.num
                    WHERE v.hasta IS NULL AND h.estado = 'vigente' AND TRY_CAST(JSON_VALUE(v.atributos, '$.TopicKey') AS int) = r.topic)
                FROM (SELECT DISTINCT topic FROM replica.tag WHERE activo = 1 AND topic IS NOT NULL) r ORDER BY r.topic", c))
        using (var rd = k.ExecuteReader()) while (rd.Read()) porTopic.Add((rd.GetInt32(0), rd.GetInt32(1)));
        var lotes = new List<List<int>>(); var actual = new List<int>(); var n = 0;
        foreach (var (topic, cuantos) in porTopic)
        {
            if (actual.Count > 0 && (n + cuantos > LoteEstado || actual.Count >= 200)) { lotes.Add(actual); actual = new(); n = 0; }
            actual.Add(topic); n += cuantos;
        }
        if (actual.Count > 0) lotes.Add(actual);
        lock (lk) lotesTopics = lotes;
    }

    List<Tag> Tags(bool soloHistoria)
    {
        using var c = Abrir();
        using var k = new SqlCommand("SELECT num, nombre, analogico, topic, inicio, marca, resumen_hasta, saltado FROM replica.tag WHERE activo = 1 ORDER BY analogico DESC, nombre", c);
        var l = new List<Tag>();
        using (var rd = k.ExecuteReader())
            while (rd.Read())
                l.Add(new Tag(rd.GetInt32(0), rd.GetString(1), rd.GetBoolean(2), rd.IsDBNull(3) ? null : rd.GetInt32(3), U(rd, 4), U(rd, 5),
                    rd.IsDBNull(6) ? null : DateTime.SpecifyKind(rd.GetDateTime(6), DateTimeKind.Utc), rd.GetBoolean(7)));
        if (soloHistoria && cfg.MaxTagsHistoria > 0) l = l.Take(cfg.MaxTagsHistoria).ToList();
        return l;
    }

    /* ---------------- R1 · estado actual ---------------- */
    async Task CicloEstado(CancellationToken ct)
    {
        List<List<int>> lotes; lock (lk) lotes = lotesTopics;
        if (lotes.Count == 0) return;
        var porNombre = Tags(false).ToDictionary(t => t.Nombre, StringComparer.OrdinalIgnoreCase);
        var sw = System.Diagnostics.Stopwatch.StartNew(); var consultas = 0; long filas = 0;
        try
        {
            foreach (var lote in lotes)
            {
                await EsperarCupos(ct);
                var dt = await gob.Consultar("replica_estado", "réplica: estado", null, ct, topics: lote, registrar: false);
                consultas++;
                var tabla = new DataTable();
                foreach (var (col, ty) in new (string, Type)[] { ("num", typeof(int)), ("t", typeof(DateTime)), ("valor", typeof(double)), ("calidad", typeof(short)), ("qd", typeof(int)), ("opc", typeof(short)) })
                    tabla.Columns.Add(col, ty);
                foreach (DataRow r in dt.Rows)
                {
                    if (!porNombre.TryGetValue(Canon.Texto(r["TagName"]) ?? "", out var t)) continue;
                    tabla.Rows.Add(t.Num, (object?)Fec(r["DateTime"]) ?? DBNull.Value, (object?)Num(r["Value"]) ?? DBNull.Value,
                        Num(r["Quality"]) is { } q ? (short)q : DBNull.Value, Num(r["QualityDetail"]) is { } qd ? (int)qd : DBNull.Value, Num(r["OPCQuality"]) is { } o ? (short)o : DBNull.Value);
                }
                filas += tabla.Rows.Count;
                using var c = Abrir();
                using (var k = new SqlCommand("CREATE TABLE #e (num int, t datetime2(3), valor float, calidad smallint, qd int, opc smallint)", c)) k.ExecuteNonQuery();
                using (var bc = new SqlBulkCopy(c) { DestinationTableName = "#e" }) bc.WriteToServer(tabla);
                using (var k = new SqlCommand(@"MERGE replica.estado AS d USING (SELECT num, MAX(t) t, MAX(valor) valor, MAX(calidad) calidad, MAX(qd) qd, MAX(opc) opc FROM #e GROUP BY num) AS s ON d.num = s.num
                    WHEN MATCHED THEN UPDATE SET t = s.t, valor = s.valor, calidad = s.calidad, qd = s.qd, opc = s.opc, leido = SYSUTCDATETIME()
                    WHEN NOT MATCHED THEN INSERT (num, t, valor, calidad, qd, opc, leido) VALUES (s.num, s.t, s.valor, s.calidad, s.qd, s.opc, SYSUTCDATETIME());", c)) k.ExecuteNonQuery();
            }
            sw.Stop();
            lock (lk) { nEstado += consultas; msEstado += sw.ElapsedMilliseconds; ultimoEstado = DateTime.UtcNow; }
        }
        catch (Saltar s) { Anotar(new Ciclo(DateTime.UtcNow, "estado", consultas, filas, 0, (int)sw.ElapsedMilliseconds, "saltado", s.Message)); }
        catch (GobernadorPausado) { }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            lock (lk) nEstadoError++;
            Anotar(new Ciclo(DateTime.UtcNow, "estado", consultas, filas, 0, (int)sw.ElapsedMilliseconds, "error", e.Message));
        }
    }

    void ResumirBitacora()
    {
        int n, err; long ms; DateTime ini;
        lock (lk) { n = nEstado; err = nEstadoError; ms = msEstado; ini = inicioResumen; nEstado = nEstadoError = 0; msEstado = 0; inicioResumen = DateTime.UtcNow; }
        if (n + err == 0) return;
        try
        {
            bitacora(new RegistroConsulta(ini, n == 0 ? 0 : (int)(ms / n), "replica_estado", "réplica: estado (resumen)",
                $"{n + err} consultas a Live en {(DateTime.UtcNow - ini).TotalMinutes:0} min (central {cfg.Central})", null, err == 0 ? "ok" : "con errores",
                err == 0 ? null : $"{err} ciclos fallaron", HorasTag: 0, Tipo: "replica"));
        }
        catch { }
    }

    /* ---------------- R2 · historia incremental ---------------- */
    /* modo: historia | repaso | verificación. rango: null = desde la marca de cada lote hasta ahora − 1 min; si no, ese rango fijo. */
    async Task<Dictionary<int, int>> CicloHistoria(string modo, (DateTime d, DateTime h)? rango, CancellationToken ct, List<Tag>? soloEstos = null, bool anotar = true)
    {
        var inicio = DateTime.UtcNow; var sw = System.Diagnostics.Stopwatch.StartNew();
        var est = new Estad(); var nuevasPorTag = new Dictionary<int, int>();
        var tags = (soloEstos ?? Tags(true)).Where(t => !t.Saltado).ToList();
        var resultado = "ok"; string? nota = null;
        try
        {
            // Cada lote avanza de a un tramo (hasta 1 h) por turno, todos por igual. En el ciclo normal cada lote pide unos 7 min.
            // Con atraso (primera carga, VPN caída) se reparte el presupuesto de horas-tag del ciclo entre los lotes, por turnos,
            // empezando por los más atrasados; lo que no alcanza queda para el próximo ciclo. El repaso y la verificación usan su rango fijo.
            var hastaFin = Ms3(DateTime.UtcNow.AddMinutes(-1));
            var pendientes = tags.GroupBy(t => t.Analogico).SelectMany(g => g.Chunk(LoteTags)).Select(x =>
            {
                var l = x.ToList();
                return rango is { } r ? (lote: l, d: r.d, h: r.h)
                    : (lote: l, d: l.Min(t => t.Marca ?? hastaFin.AddHours(-Math.Max(1, cfg.InicioHoras))).AddMinutes(-2), h: hastaFin);
            }).OrderBy(x => x.d).ToList();
            var presupuesto = rango == null ? Math.Max(1, cfg.PresupuestoHorasTagMin) * Math.Max(1, cfg.HistoriaMin) : double.MaxValue;
            double gasto = 0; var vuelta = 0;
            while (pendientes.Any(p => p.d < p.h) && vuelta < TramosPorCiclo)
            {
                for (var i = 0; i < pendientes.Count; i++)
                {
                    var (lote, d, h) = pendientes[i]; if (d >= h) continue;
                    var hTramo = h - d > TimeSpan.FromHours(1) ? d.AddHours(1) : h;
                    var costo = lote.Count * (hTramo - d).TotalHours;
                    if (gasto + costo > presupuesto && gasto > 0) { nota = $"Poniéndose al día: se usó el presupuesto del ciclo ({gasto:0} horas-tag); el atraso sigue en el próximo."; goto fin; }
                    if (vuelta > 0) await Task.Delay(gob.Simulado ? 0 : 2_000, ct);
                    var ok = await Traer(lote, d, hTramo, modo, est, nuevasPorTag, ct);
                    if (rango == null && ok.Count > 0) Marcar(ok, d, hTramo);
                    gasto += costo; pendientes[i] = (lote, hTramo, h);
                }
                vuelta++;
            }
            fin:
            est.HorasTag = gasto;
            if (modo == "historia") Resumir(tags.Where(t => t.Analogico).Select(t => t.Num).ToList(), null, ct);
        }
        catch (Saltar s) { resultado = "saltado"; nota = s.Message; }
        catch (GobernadorPausado g) { resultado = "saltado"; nota = g.Message; }
        catch (Exception e) when (e is not OperationCanceledException) { resultado = "error"; nota = e.Message; log.LogWarning("Réplica ({m}): {e}", modo, e.Message); }
        sw.Stop();
        if (anotar || resultado != "ok") Anotar(new Ciclo(inicio, modo, est.Consultas, est.Filas, est.Nuevas, (int)sw.ElapsedMilliseconds, resultado, nota ?? (est.Aislados > 0 ? $"{est.Aislados} tags aislados por error" : null), est.HorasTag));
        return nuevasPorTag;
    }
    sealed class Estad { public int Consultas, Aislados; public long Filas, Nuevas; public double HorasTag; }

    /* Trae (d, h] de un lote y guarda lo que falte. Devuelve los tags que quedaron bien (para mover su marca).
       Si la consulta falla, parte el lote en dos para aislar el tag con problema; si llega al tope de filas, parte el tiempo. */
    async Task<List<Tag>> Traer(List<Tag> lote, DateTime d, DateTime h, string modo, Estad est, Dictionary<int, int> nuevas, CancellationToken ct)
    {
        await EsperarCupos(ct);
        DataTable dt;
        try
        {
            dt = await gob.Consultar("replica_delta", "réplica: " + modo, $"{lote.Count} tags, {(h - d).TotalMinutes:0} min", ct, tags: lote.Select(t => t.Nombre).ToList(), desde: d, hasta: h);
            est.Consultas++;
        }
        catch (Exception e) when (e is not OperationCanceledException and not GobernadorPausado and not Saltar)
        {
            est.Consultas++;
            if (lote.Count == 1) { Aislar(lote[0], e.Message); est.Aislados++; return new(); }
            var mitad = lote.Count / 2;
            var a = await Traer(lote.Take(mitad).ToList(), d, h, modo, est, nuevas, ct);
            var b = await Traer(lote.Skip(mitad).ToList(), d, h, modo, est, nuevas, ct);
            return a.Concat(b).ToList();
        }
        if (dt.Rows.Count >= MaxFilas && h - d > TimeSpan.FromMinutes(2))
        {
            var m = d + (h - d) / 2;
            var a = await Traer(lote, d, m, modo, est, nuevas, ct);
            var b = await Traer(lote, m, h, modo, est, nuevas, ct);
            return a.Intersect(b).ToList();
        }
        est.Filas += dt.Rows.Count;
        foreach (var (num, n) in Guardar(lote, dt, d, h)) { nuevas[num] = (nuevas.TryGetValue(num, out var x) ? x : 0) + n; est.Nuevas += n; }
        return lote;
    }

    void Aislar(Tag t, string error)
    {
        using var c = Abrir();
        using var k = new SqlCommand("UPDATE replica.tag SET saltado = 1, error = @e, error_en = SYSUTCDATETIME() WHERE num = @n", c);
        k.Parameters.Add("@e", SqlDbType.NVarChar, 400).Value = error.Length > 400 ? error[..400] : error; k.Parameters.Add("@n", SqlDbType.Int).Value = t.Num;
        k.ExecuteNonQuery();
        log.LogWarning("Réplica: {t} queda aislado: {e}", t.Nombre, error);
    }

    void Marcar(List<Tag> tags, DateTime d, DateTime h)
    {
        using var c = Abrir();
        using var k = new SqlCommand($@"UPDATE replica.tag SET marca = @h, inicio = ISNULL(inicio, @d)
            WHERE num IN ({string.Join(",", tags.Select(t => t.Num))}) AND saltado = 0 AND (marca IS NULL OR marca < @h)", c);
        k.Parameters.Add("@h", SqlDbType.DateTime2).Value = h; k.Parameters.Add("@d", SqlDbType.DateTime2).Value = d;
        k.ExecuteNonQuery();
    }

    /* Guarda las filas de (d, h] que no estén ya. El valor inicial que Delta agrega en el borde (fecha = d) se descarta. */
    Dictionary<int, int> Guardar(List<Tag> lote, DataTable dt, DateTime d, DateTime h)
    {
        var porNombre = lote.ToDictionary(t => t.Nombre, StringComparer.OrdinalIgnoreCase);
        var analogico = lote[0].Analogico;
        var tabla = new DataTable();
        foreach (var (col, ty) in new (string, Type)[] { ("num", typeof(int)), ("t", typeof(DateTime)), ("valor", typeof(double)), ("qd", typeof(short)) }) tabla.Columns.Add(col, ty);
        foreach (DataRow r in dt.Rows)
        {
            if (!porNombre.TryGetValue(Canon.Texto(r["TagName"]) ?? "", out var t)) continue;
            if (Fec(r["DateTime"]) is not { } f || f <= d || f > h) continue;
            tabla.Rows.Add(t.Num, f, (object?)Num(r["Value"]) ?? DBNull.Value, Num(r["QualityDetail"]) is { } q ? (short)Math.Clamp(q, short.MinValue, short.MaxValue) : DBNull.Value);
        }
        var r2 = new Dictionary<int, int>();
        if (tabla.Rows.Count == 0) return r2;
        var destino = analogico ? "replica.valor_analogico" : "replica.valor_discreto";
        using var c = Abrir();
        using (var k = new SqlCommand("CREATE TABLE #c (num int, t datetime2(3), valor float, qd smallint)", c)) k.ExecuteNonQuery();
        using (var bc = new SqlBulkCopy(c) { DestinationTableName = "#c", BulkCopyTimeout = 300 }) bc.WriteToServer(tabla);
        using (var k = new SqlCommand($@"
            CREATE TABLE #i (num int);
            INSERT INTO {destino} (num, t, valor, qd) OUTPUT inserted.num INTO #i
            SELECT s.num, s.t, s.valor, s.qd FROM (SELECT num, t, MAX(valor) valor, MAX(qd) qd FROM #c GROUP BY num, t) s
            WHERE NOT EXISTS (SELECT 1 FROM {destino} v WHERE v.num = s.num AND v.t = s.t AND v.t > @d AND v.t <= @h);
            SELECT num, COUNT(*) FROM #i GROUP BY num;", c) { CommandTimeout = 300 })
        {
            k.Parameters.Add("@d", SqlDbType.DateTime2).Value = d; k.Parameters.Add("@h", SqlDbType.DateTime2).Value = h;
            using var rd = k.ExecuteReader(); while (rd.Read()) r2[rd.GetInt32(0)] = rd.GetInt32(1);
        }
        return r2;
    }

    /* ---------------- Resumen por minuto (analógicos) ---------------- */
    /* Para cada tag: minutos completos desde resumen_hasta (o desde forzado) hasta el piso de su marca. Promedio ponderado en el tiempo
       manteniendo el último valor (paso); mínimo y máximo incluyen el valor con que empieza el minuto; % bueno = tiempo con QualityDetail 192. */
    void Resumir(List<int> nums, (DateTime d, DateTime h)? forzado, CancellationToken ct)
    {
        if (nums.Count == 0) return;
        var tags = Tags(false).Where(t => nums.Contains(t.Num) && t.Analogico && t.Inicio != null && t.Marca != null).ToList();
        foreach (var t in tags)
        {
            ct.ThrowIfCancellationRequested();
            var m0 = forzado?.d ?? t.ResumenHasta ?? Piso(t.Inicio!.Value).AddMinutes(1);
            var m1 = Piso(t.Marca!.Value); if (forzado is { } f && f.h < m1) m1 = f.h;
            if (m1 - m0 > TimeSpan.FromDays(2)) m1 = m0.AddDays(2);   // de a 2 días por vez
            if (m1 <= m0) continue;
            using var c = Abrir();
            double? v0 = null; bool b0 = true;
            using (var k = new SqlCommand("SELECT ultimo FROM replica.minuto WHERE num = @n AND minuto = @m", c))
            {
                k.Parameters.Add("@n", SqlDbType.Int).Value = t.Num; k.Parameters.Add("@m", SqlDbType.DateTime2).Value = m0.AddMinutes(-1);
                if (k.ExecuteScalar() is double u) v0 = u;
            }
            if (v0 == null)
                using (var k = new SqlCommand("SELECT TOP 1 valor, qd FROM replica.valor_analogico WHERE num = @n AND t < @m AND t >= DATEADD(day, -2, @m) ORDER BY t DESC", c))
                {
                    k.Parameters.Add("@n", SqlDbType.Int).Value = t.Num; k.Parameters.Add("@m", SqlDbType.DateTime2).Value = m0;
                    using var rd = k.ExecuteReader(); if (rd.Read()) { v0 = rd.IsDBNull(0) ? null : rd.GetDouble(0); b0 = rd.IsDBNull(1) || rd.GetInt16(1) == 192; }
                }
            var puntos = new List<(DateTime t, double? v, bool b)>();
            using (var k = new SqlCommand("SELECT t, valor, qd FROM replica.valor_analogico WHERE num = @n AND t >= @d AND t < @h ORDER BY t", c) { CommandTimeout = 120 })
            {
                k.Parameters.Add("@n", SqlDbType.Int).Value = t.Num; k.Parameters.Add("@d", SqlDbType.DateTime2).Value = m0; k.Parameters.Add("@h", SqlDbType.DateTime2).Value = m1;
                using var rd = k.ExecuteReader();
                while (rd.Read()) puntos.Add((DateTime.SpecifyKind(rd.GetDateTime(0), DateTimeKind.Utc), rd.IsDBNull(1) ? null : rd.GetDouble(1), rd.IsDBNull(2) || rd.GetInt16(2) == 192));
            }
            var tabla = ResumenMinutos(t.Num, m0, m1, v0, b0, puntos);
            using var tx = c.BeginTransaction();
            using (var k = new SqlCommand("DELETE FROM replica.minuto WHERE num = @n AND minuto >= @d AND minuto < @h", c, tx))
            { k.Parameters.Add("@n", SqlDbType.Int).Value = t.Num; k.Parameters.Add("@d", SqlDbType.DateTime2).Value = m0; k.Parameters.Add("@h", SqlDbType.DateTime2).Value = m1; k.ExecuteNonQuery(); }
            using (var bc = new SqlBulkCopy(c, SqlBulkCopyOptions.Default, tx) { DestinationTableName = "replica.minuto" })
            { foreach (DataColumn col in tabla.Columns) bc.ColumnMappings.Add(col.ColumnName, col.ColumnName); bc.WriteToServer(tabla); }
            using (var k = new SqlCommand("UPDATE replica.tag SET resumen_hasta = @h WHERE num = @n AND (resumen_hasta IS NULL OR resumen_hasta < @h)", c, tx))
            { k.Parameters.Add("@n", SqlDbType.Int).Value = t.Num; k.Parameters.Add("@h", SqlDbType.DateTime2).Value = m1; k.ExecuteNonQuery(); }
            tx.Commit();
        }
    }

    public static DataTable ResumenMinutos(int num, DateTime m0, DateTime m1, double? v0, bool b0, List<(DateTime t, double? v, bool b)> puntos)
    {
        var tabla = new DataTable();
        foreach (var (col, ty) in new (string, Type)[] { ("num", typeof(int)), ("minuto", typeof(DateTime)), ("prom", typeof(double)), ("minimo", typeof(double)),
                     ("maximo", typeof(double)), ("buena", typeof(byte)), ("n", typeof(short)), ("ultimo", typeof(double)) }) tabla.Columns.Add(col, ty);
        double? v = v0; bool b = b0; var i = 0;
        for (var m = m0; m < m1; m = m.AddMinutes(1))
        {
            var fin = m.AddMinutes(1); var tPrev = m; double suma = 0, durV = 0, durB = 0; double? min = v, max = v; short n = 0;
            void Tramo(DateTime hasta) { var s = (hasta - tPrev).TotalSeconds; if (v != null) { suma += v.Value * s; durV += s; } if (b) durB += s; }
            while (i < puntos.Count && puntos[i].t < fin)
            {
                var p = puntos[i++]; if (p.t < m) continue;
                Tramo(p.t); tPrev = p.t; v = p.v; b = p.b; n++;
                if (v != null) { min = min == null ? v : Math.Min(min.Value, v.Value); max = max == null ? v : Math.Max(max.Value, v.Value); }
            }
            Tramo(fin);
            tabla.Rows.Add(num, m, durV > 0 ? suma / durV : DBNull.Value, (object?)min ?? DBNull.Value, (object?)max ?? DBNull.Value,
                (byte)Math.Clamp(Math.Round(durB / 60 * 100), 0, 100), n, (object?)v ?? DBNull.Value);
        }
        return tabla;
    }

    /* ---------------- Repaso de la hora anterior ---------------- */
    async Task Repaso(CancellationToken ct)
    {
        var ahora = DateTime.UtcNow; var h = new DateTime(ahora.Year, ahora.Month, ahora.Day, ahora.Hour, 0, 0, DateTimeKind.Utc); var d = h.AddHours(-1);
        var tags = Tags(true).Where(t => t.Marca != null && t.Marca >= h).ToList();   // solo los que ya tienen esa hora
        if (tags.Count == 0) return;
        var nuevas = await CicloHistoria("repaso", (d, h), ct, tags);
        var tarde = nuevas.Where(x => x.Value > 0).Select(x => x.Key).ToList();
        if (tarde.Count > 0) Resumir(tarde, (d, h), ct);   // llegaron datos atrasados: se rehacen esos minutos
    }

    /* ---------------- Verificación nocturna del día anterior ---------------- */
    async Task Verificar(CancellationToken ct)
    {
        var inicio = DateTime.UtcNow; var sw = System.Diagnostics.Stopwatch.StartNew();
        var hoy = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, gob.Zona).Date; var dia = hoy.AddDays(-1);
        var d = ServicioSeries.InicioDia(dia, gob.Zona); var h = d.AddDays(1);
        // Los aislados se vuelven a intentar cada noche.
        using (var c = Abrir()) using (var k = new SqlCommand("UPDATE replica.tag SET saltado = 0 WHERE saltado = 1", c)) k.ExecuteNonQuery();
        var tags = Tags(true).Where(t => t.Marca != null && t.Marca >= h && t.Inicio != null && t.Inicio <= d).ToList();
        int consultas = 0, malos = 0; long traidos = 0; string resultado = "ok"; string? nota = null;
        try
        {
            var historian = new Dictionary<int, int>();
            foreach (var lote in tags.Chunk(LoteTags))
            {
                await EsperarCupos(ct);
                var dt = await gob.Consultar("replica_conteo", "réplica: verificación", $"conteo del {dia:yyyy-MM-dd}, {lote.Length} tags", ct,
                    tags: lote.Select(t => t.Nombre).ToList(), desde: d, hasta: h);
                consultas++;
                var porNombre = lote.ToDictionary(t => t.Nombre, StringComparer.OrdinalIgnoreCase);
                foreach (DataRow r in dt.Rows)
                    if (porNombre.TryGetValue(Canon.Texto(r["TagName"]) ?? "", out var t)) historian[t.Num] = (int)(Num(r["dentro"]) ?? 0);
                await Task.Delay(gob.Simulado ? 0 : 2_000, ct);
            }
            var local = ContarLocal(tags.Select(t => t.Num).ToList(), d, h);
            var faltan = tags.Where(t => historian.TryGetValue(t.Num, out var x) && x > (local.TryGetValue(t.Num, out var y) ? y : 0)).ToList();
            var traidosPorTag = new Dictionary<int, int>();
            if (faltan.Count > 0)
            {
                // Se vuelve a traer el día de esos tags, de a 1 hora (solo entra lo que falta).
                for (var x = d; x < h; x = x.AddHours(1))
                    foreach (var (k2, v) in await CicloHistoria("verificación", (x, x.AddHours(1)), ct, faltan, anotar: false))
                        traidosPorTag[k2] = (traidosPorTag.TryGetValue(k2, out var z) ? z : 0) + v;
                local = ContarLocal(faltan.Select(t => t.Num).ToList(), d, h).Concat(local.Where(x => !faltan.Any(f => f.Num == x.Key))).ToDictionary(x => x.Key, x => x.Value);
                Resumir(faltan.Where(t => t.Analogico).Select(t => t.Num).ToList(), (d, h), ct);
            }
            using var c = Abrir();
            foreach (var t in tags)
            {
                var hi = historian.TryGetValue(t.Num, out var a) ? a : (int?)null; var lo = local.TryGetValue(t.Num, out var b) ? b : 0;
                var ok = hi == null || lo >= hi; if (!ok) malos++;
                var tr = traidosPorTag.TryGetValue(t.Num, out var q) ? q : 0; traidos += tr;
                using var k = new SqlCommand(@"MERGE replica.dia AS x USING (SELECT @n num, @dia dia) s ON x.num = s.num AND x.dia = s.dia
                    WHEN MATCHED THEN UPDATE SET historian = @hi, local = @lo, ok = @ok, traidos = @tr, verificado = SYSUTCDATETIME()
                    WHEN NOT MATCHED THEN INSERT (num, dia, historian, local, ok, traidos, verificado) VALUES (@n, @dia, @hi, @lo, @ok, @tr, SYSUTCDATETIME());", c);
                k.Parameters.Add("@n", SqlDbType.Int).Value = t.Num; k.Parameters.Add("@dia", SqlDbType.Date).Value = dia;
                k.Parameters.Add("@hi", SqlDbType.Int).Value = (object?)hi ?? DBNull.Value; k.Parameters.Add("@lo", SqlDbType.Int).Value = lo;
                k.Parameters.Add("@ok", SqlDbType.Bit).Value = ok; k.Parameters.Add("@tr", SqlDbType.Int).Value = tr;
                k.ExecuteNonQuery();
            }
            nota = $"Día {dia:dd-MM}: {tags.Count} tags, {tags.Count - malos} coinciden, {faltan.Count} tenían faltantes ({traidos} valores traídos).";
        }
        catch (Saltar s) { resultado = "saltado"; nota = s.Message; }
        catch (GobernadorPausado g) { resultado = "saltado"; nota = g.Message; }
        catch (Exception e) when (e is not OperationCanceledException) { resultado = "error"; nota = e.Message; }
        sw.Stop();
        Anotar(new Ciclo(inicio, "verificación", consultas, 0, traidos, (int)sw.ElapsedMilliseconds, resultado, nota));
    }

    Dictionary<int, int> ContarLocal(List<int> nums, DateTime d, DateTime h)
    {
        var r = new Dictionary<int, int>(); if (nums.Count == 0) return r;
        using var c = Abrir();
        var lista = string.Join(",", nums);
        using var k = new SqlCommand($@"SELECT num, COUNT(*) FROM replica.valor_analogico WHERE num IN ({lista}) AND t > @d AND t <= @h GROUP BY num
            UNION ALL SELECT num, COUNT(*) FROM replica.valor_discreto WHERE num IN ({lista}) AND t > @d AND t <= @h GROUP BY num", c) { CommandTimeout = 300 };
        k.Parameters.Add("@d", SqlDbType.DateTime2).Value = d; k.Parameters.Add("@h", SqlDbType.DateTime2).Value = h;
        using var rd = k.ExecuteReader(); while (rd.Read()) r[rd.GetInt32(0)] = rd.GetInt32(1);
        return r;
    }

    /* ---------------- Retención ---------------- */
    void Limpiar()
    {
        try
        {
            using var c = Abrir(); long borrados = 0;
            foreach (var (tabla, dias) in new[] { ("replica.valor_analogico", cfg.RetencionDias), ("replica.valor_discreto", 366), ("replica.minuto", 366) })
            {
                var col = tabla == "replica.minuto" ? "minuto" : "t";
                while (true)
                {
                    using var k = new SqlCommand($"DELETE TOP (200000) FROM {tabla} WHERE {col} < DATEADD(day, -@d, SYSUTCDATETIME())", c) { CommandTimeout = 600 };
                    k.Parameters.Add("@d", SqlDbType.Int).Value = Math.Max(1, dias);
                    var n = k.ExecuteNonQuery(); borrados += n; if (n < 200000) break;
                }
            }
            using (var k = new SqlCommand("DELETE FROM replica.dia WHERE dia < DATEADD(day, -366, CAST(SYSUTCDATETIME() AS date)); DELETE FROM operacion.consulta WHERE tipo = 'replica' AND inicio < DATEADD(day, -90, SYSUTCDATETIME());", c)) k.ExecuteNonQuery();
            // El columnstore marca lo borrado y deja grupos abiertos: se reorganiza para compactar.
            using (var k = new SqlCommand("ALTER INDEX CCI_replica_valor_analogico ON replica.valor_analogico REORGANIZE", c) { CommandTimeout = 1800 }) k.ExecuteNonQuery();
            if (borrados > 0) log.LogInformation("Réplica: retención, {n} filas borradas.", borrados);
        }
        catch (Exception e) { log.LogWarning("Réplica: limpieza: {m}", e.Message); }
    }

    /* ---------------- Para la API ---------------- */
    public string? Pausar(bool pausar, string por)
    {
        using var c = Abrir();
        using var k = new SqlCommand("UPDATE replica.control SET pausada = @p, por = @por, cuando = SYSUTCDATETIME() WHERE id = 1", c);
        k.Parameters.Add("@p", SqlDbType.Bit).Value = pausar; k.Parameters.Add("@por", SqlDbType.NVarChar, 200).Value = por; k.ExecuteNonQuery();
        log.LogInformation("Réplica {a} por {p}.", pausar ? "pausada" : "reanudada", por);
        return null;
    }
    public string? Reintentar(int num)
    {
        using var c = Abrir();
        using var k = new SqlCommand("UPDATE replica.tag SET saltado = 0 WHERE num = @n AND saltado = 1", c);
        k.Parameters.Add("@n", SqlDbType.Int).Value = num;
        return k.ExecuteNonQuery() == 0 ? "Ese tag no está aislado." : null;
    }

    /* Tags replicados con historia: para Gráficas (num → desde, hasta cubiertos; analógico). */
    public Dictionary<int, (DateTime d, DateTime h, bool analogico)> Cobertura(IEnumerable<int> nums)
    {
        var r = new Dictionary<int, (DateTime, DateTime, bool)>();
        var lista = nums.Distinct().ToList(); if (lista.Count == 0) return r;
        try
        {
            using var c = Abrir();
            using var k = new SqlCommand($@"SELECT num, inicio, analogico, CASE WHEN analogico = 1 THEN resumen_hasta ELSE marca END
                FROM replica.tag WHERE num IN ({string.Join(",", lista)}) AND activo = 1 AND inicio IS NOT NULL", c);
            using var rd = k.ExecuteReader();
            while (rd.Read())
                if (!rd.IsDBNull(3))
                {
                    var analog = rd.GetBoolean(2);
                    var desde = Piso(DateTime.SpecifyKind(rd.GetDateTime(1), DateTimeKind.Utc)).AddMinutes(1);
                    var hasta = DateTime.SpecifyKind(rd.GetDateTime(3), DateTimeKind.Utc);
                    hasta = analog ? hasta.AddMinutes(-1) : Piso(hasta);   // último minuto completo
                    if (hasta >= desde) r[rd.GetInt32(0)] = (desde, hasta, analog);
                }
        }
        catch { /* sin esquema v11 o sin réplica: Gráficas sigue como siempre */ }
        return r;
    }

    public JsonObject Estado()
    {
        var o = new JsonObject
        {
            ["config"] = new JsonObject
            {
                ["activo"] = cfg.Activo && hcfg.Activo, ["central"] = cfg.Central, ["estado"] = cfg.Estado, ["historia"] = cfg.Historia,
                ["estado_seg"] = cfg.EstadoSeg, ["historia_min"] = cfg.HistoriaMin, ["max_tags_historia"] = cfg.MaxTagsHistoria,
                ["retencion_dias"] = cfg.RetencionDias, ["lote_tags"] = LoteTags,
            },
        };
        lock (lk)
        {
            o["freno"] = freno; o["freno_desde"] = frenoDesde is { } fd ? ServicioSeries.Ms(fd) : null; o["intervalo_historia"] = intervaloHistoria;
            o["ultimo_estado"] = ultimoEstado is { } ue ? ServicioSeries.Ms(ue) : null; o["lotes_estado"] = lotesTopics.Count;
            o["ciclos"] = new JsonArray(ciclos.Select(x => (JsonNode)new JsonObject
            {
                ["inicio"] = ServicioSeries.Ms(x.Inicio), ["tipo"] = x.Tipo, ["consultas"] = x.Consultas, ["filas"] = x.Filas, ["nuevas"] = x.Nuevas,
                ["ms"] = x.Ms, ["resultado"] = x.Resultado, ["nota"] = x.Nota, ["horas_tag"] = Math.Round(x.HorasTag, 1),
            }).ToArray());
        }
        using var c = Abrir();
        using (var k = new SqlCommand("SELECT pausada, por, cuando FROM replica.control WHERE id = 1", c))
        using (var rd = k.ExecuteReader())
            if (rd.Read()) o["control"] = new JsonObject { ["pausada"] = rd.GetBoolean(0), ["por"] = rd.IsDBNull(1) ? null : rd.GetString(1), ["cuando"] = U(rd, 2) is { } w ? ServicioSeries.Ms(w) : null };
        using (var k = new SqlCommand(@"SELECT COUNT(*), SUM(CASE WHEN analogico = 1 THEN 1 ELSE 0 END), SUM(CASE WHEN saltado = 1 THEN 1 ELSE 0 END),
                SUM(CASE WHEN marca IS NULL THEN 1 ELSE 0 END), MIN(CASE WHEN saltado = 0 THEN marca END), MAX(marca), MIN(inicio),
                (SELECT COUNT(*) FROM replica.estado), (SELECT MAX(leido) FROM replica.estado)
            FROM replica.tag WHERE activo = 1", c))
        using (var rd = k.ExecuteReader())
            if (rd.Read())
                o["tags"] = new JsonObject
                {
                    ["total"] = rd.GetInt32(0), ["analogicos"] = rd.IsDBNull(1) ? 0 : rd.GetInt32(1), ["saltados"] = rd.IsDBNull(2) ? 0 : rd.GetInt32(2),
                    ["sin_historia"] = rd.IsDBNull(3) ? 0 : rd.GetInt32(3), ["marca_min"] = U(rd, 4) is { } a ? ServicioSeries.Ms(a) : null,
                    ["marca_max"] = U(rd, 5) is { } b ? ServicioSeries.Ms(b) : null, ["inicio"] = U(rd, 6) is { } i ? ServicioSeries.Ms(i) : null,
                    ["con_estado"] = rd.GetInt32(7), ["estado_leido"] = U(rd, 8) is { } l ? ServicioSeries.Ms(l) : null,
                };
        var aislados = new JsonArray();
        using (var k = new SqlCommand("SELECT TOP 50 num, nombre, error, error_en FROM replica.tag WHERE activo = 1 AND saltado = 1 ORDER BY error_en DESC", c))
        using (var rd = k.ExecuteReader())
            while (rd.Read())
                aislados.Add(new JsonObject { ["num"] = rd.GetInt32(0), ["nombre"] = rd.GetString(1), ["error"] = rd.IsDBNull(2) ? null : rd.GetString(2), ["en"] = U(rd, 3) is { } e ? ServicioSeries.Ms(e) : null });
        o["aislados"] = aislados;
        // Volumen y espacio
        var tablas = new JsonArray();
        using (var k = new SqlCommand(@"SELECT OBJECT_NAME(object_id), SUM(CASE WHEN index_id IN (0, 1) THEN row_count ELSE 0 END), SUM(used_page_count) * 8 / 1024.0
            FROM sys.dm_db_partition_stats WHERE OBJECT_SCHEMA_NAME(object_id) = 'replica' GROUP BY object_id ORDER BY 3 DESC", c))
        using (var rd = k.ExecuteReader())
            while (rd.Read()) tablas.Add(new JsonObject { ["tabla"] = rd.GetString(0), ["filas"] = rd.GetInt64(1), ["mb"] = Math.Round(Convert.ToDouble(rd.GetValue(2)), 1) });
        o["tablas"] = tablas;
        // Las filas de columnstore cuentan en row_count de index_id 1; si no aparecen, se cuentan aparte.
        using (var k = new SqlCommand(@"SELECT
                (SELECT COUNT_BIG(*) FROM replica.valor_analogico WHERE t >= DATEADD(day, -1, SYSUTCDATETIME())),
                (SELECT COUNT_BIG(*) FROM replica.valor_discreto WHERE t >= DATEADD(day, -1, SYSUTCDATETIME())),
                (SELECT SUM(size) * 8 / 1024 FROM sys.database_files WHERE type = 0),
                (SELECT ISNULL(SUM(horas_tag), 0) FROM operacion.consulta WHERE tipo = 'replica' AND inicio >= DATEADD(hour, -1, SYSUTCDATETIME())),
                (SELECT COUNT(*) FROM operacion.consulta WHERE tipo = 'replica' AND inicio >= DATEADD(hour, -1, SYSUTCDATETIME()))", c) { CommandTimeout = 120 })
        using (var rd = k.ExecuteReader())
            if (rd.Read())
                o["volumen"] = new JsonObject
                {
                    ["analogicos_24h"] = rd.GetInt64(0), ["discretos_24h"] = rd.GetInt64(1), ["base_mb"] = rd.IsDBNull(2) ? null : Convert.ToDouble(rd.GetValue(2)),
                    ["limite_mb"] = 10240, ["horas_tag_min"] = Math.Round(Convert.ToDouble(rd.GetValue(3)) / 60, 2), ["consultas_hora"] = rd.GetInt32(4),
                };
        var verif = new JsonArray();
        using (var k = new SqlCommand("SELECT TOP 10 dia, COUNT(*), SUM(CAST(ok AS int)), SUM(traidos), MAX(verificado) FROM replica.dia GROUP BY dia ORDER BY dia DESC", c))
        using (var rd = k.ExecuteReader())
            while (rd.Read())
                verif.Add(new JsonObject { ["dia"] = rd.GetDateTime(0).ToString("yyyy-MM-dd"), ["tags"] = rd.GetInt32(1), ["ok"] = rd.GetInt32(2), ["traidos"] = rd.GetInt32(3),
                    ["verificado"] = ServicioSeries.Ms(DateTime.SpecifyKind(rd.GetDateTime(4), DateTimeKind.Utc)) });
        o["verificacion"] = verif;
        return o;
    }

    /* ---------------- Utilidades ---------------- */
    static double? Num(object? v)
    {
        if (v == null || v is DBNull) return null;
        if (v is string s) return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;
        try { return Convert.ToDouble(v, CultureInfo.InvariantCulture); } catch { return null; }
    }
    static DateTime? Fec(object? v) => v switch
    {
        DateTime d => Ms3(DateTime.SpecifyKind(d, DateTimeKind.Utc)),
        string s when DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d) => Ms3(d),
        _ => null,
    };
}
