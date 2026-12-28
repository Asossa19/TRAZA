// TRAZA · medición de carga y salud de HISTORIAN03 (26-11-2026, docs\PLAN_MEDICION_HISTORIAN.md).
// - Sondeo: una vez por minuto (aprobado por el usuario) lee de Live los tags de sistema del Historian (plantilla salud_historian,
//   38 tags, < 1 s) y guarda una fila en operacion.salud_historian. No consulta si la lectura está desactivada o el gobernador en pausa;
//   si falla, no reintenta en ciclo: vuelve a probar a los ReintentoSinConexionMin minutos (5). Se conservan 90 días.
// - En la bitácora queda un resumen por hora (cantidad, duración media y fallas); cada error queda además por separado.
// - Indicadores: carga de TRAZA (horas-tag por tipo, duración, fallas, espera por cupo) frente a la carga total del Historian
//   (SysTagHoursQueried) y su salud. Solo leen la base de TRAZA.
using System.Data;
using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Data.SqlClient;

public sealed class SaludHistorian(string cs, Gobernador gob, HistorianCfg cfg, Action<RegistroConsulta> bitacora, ILogger<SaludHistorian> log) : BackgroundService
{
    public const string Plantilla = "salud_historian";
    public const int DiasRetencion = 90;
    readonly object lk = new();
    DateTime? ultimaOk; string? ultimoError; DateTime? ultimoErrorEn; DateTime siguienteIntento = DateTime.MinValue;
    // Resumen por hora para la bitácora
    DateTime inicioResumen = DateTime.UtcNow; int nOk, nError; long msTotal; int msMax;

    SqlConnection Abrir() { var c = new SqlConnection(cs); c.Open(); return c; }

    /* Columnas propias de operacion.salud_historian; el resto de los tags va a «extra» (JSON). */
    static readonly (string tag, string col)[] Columnas =
    {
        ("SysTagHoursQueried", "horas_tag"), ("SysHistoryClients", "clientes"), ("SysPerfCPUTotal", "cpu_total"), ("SysPerfCPUMax", "cpu_max"),
        ("SysPerfRetrievalCPU", "cpu_recuperacion"), ("SysPerfSQLServerCPU", "cpu_sql"), ("SysPerfStorageCPU", "cpu_almacen"), ("SysPerfDiskTime", "disco"),
        ("SysPerfMemoryPages", "paginas"), ("SysPerfAvailableMBytes", "memoria_mb"), ("SysHistoryCacheFaults", "cache_fallos"),
        ("SysWarnErrCnt", "advertencias"), ("SysErrErrCnt", "errores"), ("SysMinutesRun", "minutos_encendido"), ("SysSpaceMain", "espacio_mb"),
        ("SysDataAcqOverallItemsPerSec", "valores_s"),
    };

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(30), ct); } catch (OperationCanceledException) { return; }
        var ultimaLimpieza = DateTime.MinValue;
        while (!ct.IsCancellationRequested)
        {
            var ahora = DateTime.UtcNow;
            if (cfg.Activo && gob.PausaHasta == null && ahora >= siguienteIntento)
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    var dt = await gob.Consultar(Plantilla, "sondeo de salud", null, ct, registrar: false);
                    sw.Stop();
                    Guardar(dt, new DateTime(ahora.Ticks - ahora.Ticks % TimeSpan.TicksPerMinute, DateTimeKind.Utc), (int)sw.ElapsedMilliseconds);
                    lock (lk) { ultimaOk = ahora; nOk++; msTotal += sw.ElapsedMilliseconds; msMax = Math.Max(msMax, (int)sw.ElapsedMilliseconds); }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
                catch (GobernadorPausado) { }
                catch (Exception e)
                {
                    // El gobernador ya dejó el error en la bitácora. Sin reintentos en ciclo: se vuelve a probar más tarde.
                    lock (lk) { ultimoError = e.Message; ultimoErrorEn = ahora; nError++; }
                    siguienteIntento = ahora.AddMinutes(Math.Max(5, cfg.ReintentoSinConexionMin));   // 28-12-2026: cada 5 min (antes 15)
                    log.LogWarning("Sondeo de salud de HISTORIAN03: {m}. Se vuelve a probar a las {h:HH:mm}.", e.Message, siguienteIntento.ToLocalTime());
                }
            }
            if (ahora - inicioResumen >= TimeSpan.FromHours(1)) Resumir();
            if (ahora - ultimaLimpieza >= TimeSpan.FromHours(6))
            {
                ultimaLimpieza = ahora;
                try { using var c = Abrir(); using var k = new SqlCommand("DELETE FROM operacion.salud_historian WHERE minuto < DATEADD(day, -@d, SYSUTCDATETIME())", c);
                      k.Parameters.Add("@d", SqlDbType.Int).Value = DiasRetencion; k.ExecuteNonQuery(); }
                catch (Exception e) { log.LogWarning("Salud de HISTORIAN03: limpieza: {m}", e.Message); }
            }
            // Los tags de sistema se actualizan al empezar cada minuto: se lee a los 10 s del minuto.
            var prox = new DateTime(ahora.Ticks - ahora.Ticks % TimeSpan.TicksPerMinute, DateTimeKind.Utc).AddMinutes(1).AddSeconds(10);
            try { await Task.Delay(prox - DateTime.UtcNow > TimeSpan.Zero ? prox - DateTime.UtcNow : TimeSpan.FromSeconds(1), ct); } catch (OperationCanceledException) { break; }
        }
        Resumir();
    }

    void Resumir()
    {
        int ok, err; long ms; int max; DateTime ini;
        lock (lk) { ok = nOk; err = nError; ms = msTotal; max = msMax; ini = inicioResumen; nOk = nError = 0; msTotal = 0; msMax = 0; inicioResumen = DateTime.UtcNow; }
        if (ok + err == 0) return;
        try
        {
            bitacora(new RegistroConsulta(ini, ok == 0 ? 0 : (int)(ms / ok), Plantilla, "sondeo de salud (resumen)",
                $"{ok + err} lecturas en {(DateTime.UtcNow - ini).TotalMinutes:0} min; la más lenta {max} ms", null, err == 0 ? "ok" : "con errores",
                err == 0 ? null : $"{err} lecturas fallaron", Tipo: "sondeo"));
        }
        catch { }
    }

    static double? Num(object? v)
    {
        if (v == null || v is DBNull) return null;
        if (v is IConvertible && v is not string) try { return Convert.ToDouble(v, CultureInfo.InvariantCulture); } catch { return null; }
        return double.TryParse(v.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;
    }
    static DateTime? Fec(object? v) => v switch
    {
        DateTime d => DateTime.SpecifyKind(d, DateTimeKind.Utc),
        string s when DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d) => d,
        _ => null,
    };

    void Guardar(DataTable dt, DateTime minuto, int ms)
    {
        var valores = new Dictionary<string, (double? v, DateTime? t)>(StringComparer.OrdinalIgnoreCase);
        foreach (DataRow r in dt.Rows) valores[r["TagName"]?.ToString() ?? ""] = (Num(r["Value"]), Fec(r["DateTime"]));
        double? V(string tag) => valores.TryGetValue(tag, out var x) ? x.v : null;
        var extra = new JsonObject();
        foreach (var (tag, (v, t)) in valores.Where(x => !Columnas.Any(c => c.tag.Equals(x.Key, StringComparison.OrdinalIgnoreCase))))
            extra[tag] = new JsonObject { ["v"] = v, ["t"] = t is { } f ? ServicioSeries.Ms(f) : null };
        using var c = Abrir();
        using var k = new SqlCommand($@"MERGE operacion.salud_historian AS d USING (SELECT @minuto AS minuto) AS s ON d.minuto = s.minuto
            WHEN NOT MATCHED THEN INSERT (minuto, minuto_consultas, {string.Join(", ", Columnas.Select(x => x.col))}, criticos, duracion_ms, extra)
            VALUES (@minuto, @mc, {string.Join(", ", Columnas.Select(x => "@" + x.col))}, @criticos, @ms, @extra);", c);
        k.Parameters.Add("@minuto", SqlDbType.DateTime2).Value = minuto;
        k.Parameters.Add("@mc", SqlDbType.DateTime2).Value = valores.TryGetValue("SysTagHoursQueried", out var hq) && hq.t is { } tq ? tq : DBNull.Value;
        foreach (var (tag, col) in Columnas)
        {
            var v = V(tag);
            if (col is "clientes") k.Parameters.Add("@" + col, SqlDbType.Int).Value = v is { } i ? (int)Math.Round(i) : DBNull.Value;
            else if (col is "advertencias" or "errores" or "minutos_encendido") k.Parameters.Add("@" + col, SqlDbType.BigInt).Value = v is { } b ? (long)Math.Round(b) : DBNull.Value;
            else if (col is "horas_tag") k.Parameters.Add("@" + col, SqlDbType.Float).Value = (object?)v ?? DBNull.Value;
            else k.Parameters.Add("@" + col, SqlDbType.Real).Value = v is { } f ? (float)f : DBNull.Value;
        }
        var crit = (V("SysCritErrCnt"), V("SysFatalErrCnt")) switch { (null, null) => (double?)null, var (a, b) => (a ?? 0) + (b ?? 0) };
        k.Parameters.Add("@criticos", SqlDbType.BigInt).Value = crit is { } cr ? (long)cr : DBNull.Value;
        k.Parameters.Add("@ms", SqlDbType.Int).Value = ms;
        k.Parameters.Add("@extra", SqlDbType.NVarChar, -1).Value = extra.ToJsonString();
        k.ExecuteNonQuery();
    }

    /* ---------------- Indicadores (solo la base de TRAZA) ---------------- */
    public JsonObject Indicadores(int horas)
    {
        horas = Math.Clamp(horas, 1, 24 * 31);
        var paso = horas <= 6 ? 1 : horas <= 24 ? 5 : horas <= 168 ? 30 : 60;   // minutos por punto
        var hasta = DateTime.UtcNow;
        // Inicio alineado al paso (minutos exactos), para que cada punto sea un intervalo completo del reloj.
        var tick = TimeSpan.TicksPerMinute * paso; var d0 = hasta.AddHours(-horas);
        var desde = new DateTime(d0.Ticks - d0.Ticks % tick, DateTimeKind.Utc);
        using var c = Abrir();
        var o = new JsonObject { ["horas"] = horas, ["paso_min"] = paso, ["desde"] = ServicioSeries.Ms(desde), ["hasta"] = ServicioSeries.Ms(hasta) };
        lock (lk)
            o["sondeo"] = new JsonObject
            {
                ["activo"] = cfg.Activo, ["pausa"] = gob.PausaHasta is { } p ? ServicioSeries.Ms(p) : null,
                ["ultima_ok"] = ultimaOk is { } u ? ServicioSeries.Ms(u) : null, ["ultimo_error"] = ultimoError,
                ["ultimo_error_en"] = ultimoErrorEn is { } ue ? ServicioSeries.Ms(ue) : null,
                ["proximo_intento"] = siguienteIntento > DateTime.UtcNow ? ServicioSeries.Ms(siguienteIntento) : null,
            };

        // Lo último que se leyó del Historian, y la lectura anterior para las advertencias por minuto.
        using (var k = new SqlCommand(@"SELECT TOP 2 minuto, minuto_consultas, horas_tag, clientes, cpu_total, cpu_max, cpu_recuperacion, cpu_sql, cpu_almacen, disco, paginas,
                memoria_mb, cache_fallos, advertencias, errores, criticos, minutos_encendido, espacio_mb, valores_s, duracion_ms, extra
            FROM operacion.salud_historian ORDER BY minuto DESC", c))
        using (var rd = k.ExecuteReader())
        {
            var filas = new List<JsonObject>();
            while (rd.Read())
            {
                var f = new JsonObject();
                for (var i = 0; i < rd.FieldCount; i++)
                    f[rd.GetName(i)] = rd.IsDBNull(i) ? null : rd.GetValue(i) switch
                    {
                        DateTime d => JsonValue.Create(ServicioSeries.Ms(DateTime.SpecifyKind(d, DateTimeKind.Utc))),
                        string s when rd.GetName(i) == "extra" => JsonNode.Parse(s),
                        var v => JsonValue.Create(Convert.ToDouble(v, CultureInfo.InvariantCulture)),
                    };
                filas.Add(f);
            }
            if (filas.Count > 0)
            {
                var a = filas[0];
                if (filas.Count > 1 && a["advertencias"] is JsonValue x && filas[1]["advertencias"] is JsonValue y)
                {
                    var min = Math.Max(1, (a["minuto"]!.GetValue<long>() - filas[1]["minuto"]!.GetValue<long>()) / 60000.0);
                    var dif = x.GetValue<double>() - y.GetValue<double>();
                    a["advertencias_min"] = dif >= 0 ? Math.Round(dif / min, 2) : null;   // negativo = el Historian se reinició
                }
                o["actual"] = a;
            }
        }

        // Carga de TRAZA de los últimos 15 min (horas-tag por minuto) y duración p95 de la última hora.
        using (var k = new SqlCommand("SELECT ISNULL(SUM(horas_tag), 0) / 15.0 FROM operacion.consulta WHERE inicio >= DATEADD(minute, -15, @h)", c))
        {
            k.Parameters.Add("@h", SqlDbType.DateTime2).Value = hasta;
            o["traza_horas_tag_min"] = Math.Round(Convert.ToDouble(k.ExecuteScalar()), 2);
        }
        using (var k = new SqlCommand($@"SELECT TOP 1 PERCENTILE_CONT(0.95) WITHIN GROUP (ORDER BY duracion_ms) OVER () FROM operacion.consulta
                WHERE inicio >= DATEADD(hour, -1, @h) AND {TipoSqlSinResumen}", c))
        {
            k.Parameters.Add("@h", SqlDbType.DateTime2).Value = hasta;
            o["traza_p95_ms"] = k.ExecuteScalar() is double p ? Math.Round(p) : null;
        }

        // Serie del Historian por paso.
        var serie = new JsonArray();
        using (var k = new SqlCommand(@"SELECT DATEADD(minute, (DATEDIFF(minute, @d, minuto) / @p) * @p, @d) AS t,
                AVG(horas_tag), MAX(clientes), AVG(cpu_total), MAX(cpu_total), AVG(cpu_recuperacion), MAX(cpu_recuperacion), AVG(cpu_sql), AVG(disco), MIN(memoria_mb),
                SUM(cache_fallos), MAX(advertencias) - MIN(advertencias), COUNT(*), AVG(paginas), AVG(valores_s)
            FROM operacion.salud_historian WHERE minuto >= @d GROUP BY DATEADD(minute, (DATEDIFF(minute, @d, minuto) / @p) * @p, @d) ORDER BY 1", c))
        {
            k.Parameters.Add("@d", SqlDbType.DateTime2).Value = desde; k.Parameters.Add("@p", SqlDbType.Int).Value = paso;
            using var rd = k.ExecuteReader();
            double? D(SqlDataReader r, int i) => r.IsDBNull(i) ? null : Math.Round(Convert.ToDouble(r.GetValue(i)), 2);
            while (rd.Read())
            {
                var n = rd.GetInt32(12);
                serie.Add(new JsonObject
                {
                    ["t"] = ServicioSeries.Ms(DateTime.SpecifyKind(rd.GetDateTime(0), DateTimeKind.Utc)), ["horas_tag_min"] = D(rd, 1), ["clientes"] = D(rd, 2),
                    ["cpu"] = D(rd, 3), ["cpu_max"] = D(rd, 4), ["cpu_rec"] = D(rd, 5), ["cpu_rec_max"] = D(rd, 6), ["cpu_sql"] = D(rd, 7), ["disco"] = D(rd, 8),
                    ["memoria_mb"] = D(rd, 9), ["cache_fallos_min"] = rd.IsDBNull(10) ? null : Math.Round(Convert.ToDouble(rd.GetValue(10)) / n, 2),
                    ["advertencias_min"] = rd.IsDBNull(11) || Convert.ToDouble(rd.GetValue(11)) < 0 ? null : Math.Round(Convert.ToDouble(rd.GetValue(11)) / Math.Max(1, n - 1), 2),
                    ["lecturas"] = n, ["paginas"] = D(rd, 13), ["valores_s"] = D(rd, 14),
                });
            }
        }
        o["historian"] = serie;

        // Serie de TRAZA por paso y tipo (horas-tag por minuto, consultas, duración media y máxima).
        var traza = new JsonArray();
        using (var k = new SqlCommand($@"SELECT DATEADD(minute, (DATEDIFF(minute, @d, inicio) / @p) * @p, @d) AS t, {CatalogoDatos.TipoSql} AS tipo,
                SUM(horas_tag), COUNT(*), AVG(duracion_ms), MAX(duracion_ms), SUM(CASE WHEN resultado <> 'ok' THEN 1 ELSE 0 END)
            FROM operacion.consulta WHERE inicio >= @d
            GROUP BY DATEADD(minute, (DATEDIFF(minute, @d, inicio) / @p) * @p, @d), {CatalogoDatos.TipoSql} ORDER BY 1", c))
        {
            k.Parameters.Add("@d", SqlDbType.DateTime2).Value = desde; k.Parameters.Add("@p", SqlDbType.Int).Value = paso;
            using var rd = k.ExecuteReader();
            while (rd.Read())
                traza.Add(new JsonObject
                {
                    ["t"] = ServicioSeries.Ms(DateTime.SpecifyKind(rd.GetDateTime(0), DateTimeKind.Utc)), ["tipo"] = rd.GetString(1),
                    ["horas_tag_min"] = rd.IsDBNull(2) ? 0 : Math.Round(Convert.ToDouble(rd.GetValue(2)) / paso, 3), ["consultas"] = rd.GetInt32(3),
                    ["ms_prom"] = rd.GetInt32(4), ["ms_max"] = rd.GetInt32(5), ["fallas"] = rd.GetInt32(6),
                });
        }
        o["traza"] = traza;

        // Totales del rango por tipo.
        var tipos = new JsonArray();
        using (var k = new SqlCommand($@"SELECT DISTINCT tipo, COUNT(*) OVER (PARTITION BY tipo), SUM(ISNULL(horas_tag, 0)) OVER (PARTITION BY tipo),
                PERCENTILE_CONT(0.5) WITHIN GROUP (ORDER BY duracion_ms) OVER (PARTITION BY tipo),
                PERCENTILE_CONT(0.95) WITHIN GROUP (ORDER BY duracion_ms) OVER (PARTITION BY tipo),
                SUM(CASE WHEN resultado <> 'ok' THEN 1 ELSE 0 END) OVER (PARTITION BY tipo), AVG(CAST(espera_ms AS float)) OVER (PARTITION BY tipo),
                SUM(ISNULL(filas, 0)) OVER (PARTITION BY tipo), SUM(CASE WHEN horas_tag IS NULL THEN 1 ELSE 0 END) OVER (PARTITION BY tipo)
            FROM (SELECT {CatalogoDatos.TipoSql} AS tipo, horas_tag, duracion_ms, resultado, espera_ms, filas FROM operacion.consulta WHERE inicio >= @d) x", c))
        {
            k.Parameters.Add("@d", SqlDbType.DateTime2).Value = desde;
            using var rd = k.ExecuteReader();
            while (rd.Read())
                tipos.Add(new JsonObject
                {
                    ["tipo"] = rd.GetString(0), ["consultas"] = rd.GetInt32(1), ["horas_tag"] = Math.Round(Convert.ToDouble(rd.GetValue(2)), 1),
                    ["p50_ms"] = Math.Round(rd.GetDouble(3)), ["p95_ms"] = Math.Round(rd.GetDouble(4)), ["fallas"] = rd.GetInt32(5),
                    ["espera_ms"] = rd.IsDBNull(6) ? null : Math.Round(rd.GetDouble(6)), ["filas"] = Convert.ToInt64(rd.GetValue(7)),
                    ["sin_medir"] = rd.GetInt32(8),
                });
        }
        o["por_tipo"] = tipos;
        return o;
    }
    // Para el p95: las filas de resumen (tiempo real y sondeo) son promedios de muchas consultas y no cuentan.
    const string TipoSqlSinResumen = "origen NOT LIKE N'%(resumen)'";
}
