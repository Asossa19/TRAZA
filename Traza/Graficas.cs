// Gestor de Tags · etapa 4 · gráficas (solo administradores).
// - Historia a demanda: hasta 8 tags y 24 h por gráfica, 1 valor por minuto. Primero se busca en la caché (series.valor_cache);
//   solo se pide a HISTORIAN03 el tramo que falta, con una consulta para los analógicos (AnalogSummaryHistory: promedio, mínimo,
//   máximo y % bueno) y otra para los discretos (History cíclico: el valor de cada minuto). Aprobado por el usuario el 23-11-2026.
// - Tiempo real: una sola consulta a Live cada 5 s con la unión de los tags que todos están mirando (50 como máximo). Se detiene
//   si nadie pidió datos en los últimos 15 s (la página deja de pedir cuando la pestaña queda oculta). En la bitácora queda un
//   resumen cada 10 minutos, no una fila por consulta.
using System.Collections.Concurrent;
using System.Data;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

public sealed record InfoTag(int Num, string Tid, string Nombre, int? TagType, string? Unidad, double? MinEU, double? MaxEU, string? Descripcion, string Estado)
{
    public bool Analogico => TagType is 1 or 7;
    public bool Discreto => TagType == 2;
    public bool Graficable => Analogico || Discreto;
    public JsonObject Json() => new()
    {
        ["tid"] = Tid, ["nombre"] = Nombre, ["tipo"] = Analogico ? "analogico" : Discreto ? "discreto" : "otro", ["unidad"] = Unidad,
        ["minEU"] = MinEU, ["maxEU"] = MaxEU, ["descripcion"] = Descripcion, ["estado"] = Estado,
    };
}

public sealed class ServicioSeries(string cs, Gobernador gob)
{
    public const int MaxTags = 8;
    public static readonly TimeSpan MaxRango = TimeSpan.FromHours(24);
    static readonly TimeSpan Borde = TimeSpan.FromMinutes(10);   // lo más reciente se vuelve a pedir: pueden llegar datos atrasados
    static readonly Regex Tid = new(@"^TG-\d{6}$");
    readonly SemaphoreSlim escritura = new(1, 1);
    /* Piloto de réplica (26-11-2026): minutos que la réplica ya tiene de cada tag (num → desde, hasta, analógico). Esos minutos
       no se piden a HISTORIAN03: los analógicos salen de replica.minuto y los discretos de sus cambios en replica.valor_discreto. */
    public Func<IEnumerable<int>, Dictionary<int, (DateTime d, DateTime h, bool analogico)>>? CoberturaReplica { get; set; }
    SqlConnection Abrir() { var c = new SqlConnection(cs); c.Open(); return c; }
    static DateTime Piso(DateTime d) => new(d.Ticks - d.Ticks % TimeSpan.TicksPerMinute, DateTimeKind.Utc);
    static double? Num(string? s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
    static DateTime? Fecha(string? s) => DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d) ? d : null;
    public static long Ms(DateTime d) => (d.Ticks - DateTime.UnixEpoch.Ticks) / TimeSpan.TicksPerMillisecond;

    /* TG- → nombre en el Historian, tipo, unidad y límites (de su última versión). */
    public List<InfoTag> Info(IEnumerable<string> tids)
    {
        var lista = tids.Select(t => t.Trim().ToUpperInvariant()).Where(t => Tid.IsMatch(t)).Distinct().Take(60).ToList();
        if (lista.Count == 0) return new();
        using var c = Abrir();
        using var k = new SqlCommand($@"SELECT g.num, g.tid, h.nombre, TRY_CAST(JSON_VALUE(v.atributos, '$.TagType') AS int), JSON_VALUE(v.atributos, '$.Unit'),
                TRY_CAST(JSON_VALUE(v.atributos, '$.MinEU') AS float), TRY_CAST(JSON_VALUE(v.atributos, '$.MaxEU') AS float), JSON_VALUE(v.atributos, '$.Description'), h.estado
            FROM catalogo.tag g JOIN catalogo.tag_historian h ON h.num = g.num
            OUTER APPLY (SELECT TOP 1 x.atributos FROM catalogo.tag_version x WHERE x.num = g.num
                         ORDER BY CASE WHEN x.hasta IS NULL THEN 0 ELSE 1 END, x.desde DESC, x.id DESC) v
            WHERE g.tid IN ({string.Join(",", lista.Select((_, i) => "@t" + i))})", c);
        for (var i = 0; i < lista.Count; i++) k.Parameters.Add("@t" + i, SqlDbType.VarChar, 12).Value = lista[i];
        var r = new Dictionary<string, InfoTag>();
        using (var rd = k.ExecuteReader())
            while (rd.Read())
                r[rd.GetString(1)] = new InfoTag(rd.GetInt32(0), rd.GetString(1), rd.GetString(2), rd.IsDBNull(3) ? null : rd.GetInt32(3),
                    rd.IsDBNull(4) ? null : rd.GetString(4)?.Replace("�C", "°C"), rd.IsDBNull(5) ? null : rd.GetDouble(5), rd.IsDBNull(6) ? null : rd.GetDouble(6),
                    rd.IsDBNull(7) ? null : rd.GetString(7), rd.GetString(8));
        return lista.Where(r.ContainsKey).Select(t => r[t]).ToList();   // en el orden pedido
    }

    /* Tramos ya guardados de cada tag que tocan [desde, hasta]. */
    Dictionary<int, List<(DateTime d, DateTime h)>> Tramos(SqlConnection c, IEnumerable<int> nums, DateTime desde, DateTime hasta)
    {
        var r = nums.ToDictionary(n => n, _ => new List<(DateTime, DateTime)>());
        if (r.Count == 0) return r;
        using var k = new SqlCommand($"SELECT num, desde, hasta FROM series.tramo_cache WHERE num IN ({string.Join(",", r.Keys)}) AND hasta >= @d AND desde <= @h", c);
        k.Parameters.Add("@d", SqlDbType.DateTime2).Value = desde; k.Parameters.Add("@h", SqlDbType.DateTime2).Value = hasta;
        using (var rd = k.ExecuteReader()) while (rd.Read()) r[rd.GetInt32(0)].Add((rd.GetDateTime(1), rd.GetDateTime(2)));
        // Etapa 5: los días completos de la copia de seguimiento también cuentan como guardados.
        var z = gob.Zona;
        using var s = new SqlCommand($"SELECT num, dia FROM series.dia_seguimiento WHERE num IN ({string.Join(",", r.Keys)}) AND dia >= @d1 AND dia <= @d2", c);
        s.Parameters.Add("@d1", SqlDbType.Date).Value = TimeZoneInfo.ConvertTimeFromUtc(desde, z).Date.AddDays(-1);
        s.Parameters.Add("@d2", SqlDbType.Date).Value = TimeZoneInfo.ConvertTimeFromUtc(hasta, z).Date.AddDays(1);
        using (var rd = s.ExecuteReader())
            while (rd.Read())
            {
                var ini = InicioDia(rd.GetDateTime(1), z);
                r[rd.GetInt32(0)].Add((ini, ini.AddDays(1).AddMinutes(-1)));
            }
        if (CoberturaReplica?.Invoke(r.Keys) is { } rep)
            foreach (var (num, (d, h, _)) in rep) r[num].Add((d, h));
        return r;
    }
    public static DateTime InicioDia(DateTime diaLocal, TimeZoneInfo z) => DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(diaLocal.Date, DateTimeKind.Unspecified), z), DateTimeKind.Utc);

    /* Primer y último minuto que faltan en [desde, hasta] (minutos inclusivos; se pide el tramo que los abarca). */
    static (DateTime d, DateTime h)? Falta(List<(DateTime d, DateTime h)> tramos, DateTime desde, DateTime hasta)
    {
        DateTime? ini = null, fin = null; var n = desde;   // n = siguiente minuto que hace falta
        foreach (var (d, h) in tramos.OrderBy(x => x.d))
        {
            if (n > hasta) break;
            if (d > n) { ini ??= n; fin = d.AddMinutes(-1) < hasta ? d.AddMinutes(-1) : hasta; }
            if (h.AddMinutes(1) > n) n = h.AddMinutes(1);
        }
        if (n <= hasta) { ini ??= n; fin = hasta; }
        return ini == null ? null : (ini.Value, fin!.Value);
    }
    public List<(InfoTag t, DateTime d, DateTime h)> Faltantes(IReadOnlyList<InfoTag> tags, DateTime desde, DateTime hasta)
    {
        using var c = Abrir(); var tr = Tramos(c, tags.Select(t => t.Num), desde, hasta);
        return tags.Select(t => (t, f: Falta(tr[t.Num], desde, t.Analogico ? hasta.AddMinutes(-1) : hasta))).Where(x => x.f != null).Select(x => (x.t, x.f!.Value.d, x.f.Value.h)).ToList();
    }

    public async Task<JsonObject> Serie(IReadOnlyList<InfoTag> tags, DateTime desde, DateTime hasta, string quien, CancellationToken ct)
    {
        desde = Piso(desde); hasta = Piso(hasta);
        var ahora = DateTime.UtcNow; var fin = hasta > Piso(ahora) ? Piso(ahora) : hasta;
        var graficables = tags.Where(t => t.Graficable).ToList();
        var consultas = new List<string>(); var avisos = new List<string>();
        if (graficables.Count > 0 && fin > desde)
        {
            Dictionary<int, List<(DateTime, DateTime)>> tramos;
            using (var c = Abrir()) tramos = Tramos(c, graficables.Select(t => t.Num), desde, fin);
            foreach (var grupo in graficables.GroupBy(t => t.Analogico))
            {
                // Analógicos: cada fila es un minuto que empieza en StartDateTime; el último que se puede tener completo empieza en fin − 1 min.
                var finGrupo = grupo.Key ? fin.AddMinutes(-1) : fin;
                if (finGrupo <= desde) continue;
                var faltan = grupo.Select(t => (t, f: Falta(tramos[t.Num], desde, finGrupo))).Where(x => x.f != null).ToList();
                if (faltan.Count == 0) continue;
                var d = faltan.Min(x => x.f!.Value.d); var h = faltan.Max(x => x.f!.Value.h);
                if (grupo.Key) h = h.AddMinutes(1);   // para que venga el minuto que empieza en h (su intervalo termina en h + 1)
                var plantilla = grupo.Key ? "historia_analogica" : "historia_discreta";
                if (!gob.Activo) { avisos.Add("La lectura de HISTORIAN03 está desactivada: se muestra solo lo guardado."); continue; }
                try
                {
                    var dt = await gob.Consultar(plantilla, "gráfica: " + quien, $"{faltan.Count} tags, {(h - d).TotalHours:0.#} h", ct,
                        tags: faltan.Select(x => x.t.Nombre).ToList(), desde: d, hasta: h);
                    consultas.Add(plantilla);
                    Guardar(faltan.Select(x => x.t).ToList(), dt, grupo.Key, d, h, ahora);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    avisos.Add("No se pudo leer HISTORIAN03 (" + e.Message + "). Se muestra solo lo guardado.");
                }
            }
        }
        return Respuesta(tags, desde, hasta, 1, consultas, avisos, null);
    }

    /* Etapa 5: rangos de más de 24 h. No consulta HISTORIAN03: sale de la copia de seguimiento y de la caché, agrupado
       en intervalos más grandes. Lo que falte se informa para pedirlo a la cola (se procesa con las tareas diarias). */
    public JsonObject SerieLarga(IReadOnlyList<InfoTag> tags, DateTime desde, DateTime hasta)
    {
        desde = Piso(desde); hasta = Piso(hasta);
        var fin = hasta > Piso(DateTime.UtcNow) ? Piso(DateTime.UtcNow) : hasta;
        var dias = (hasta - desde).TotalDays;
        var bucket = dias <= 1.001 ? 1 : dias <= 7 ? 5 : dias <= 31 ? 15 : dias <= 92 ? 60 : 240;   // ≤ 24 h: 1 punto por minuto (API v1)
        // Los últimos minutos siempre "faltan" a propósito (pueden llegar atrasados): no se ofrecen a la cola.
        var finFaltan = fin < Piso(DateTime.UtcNow) - TimeSpan.FromMinutes(15) ? fin : Piso(DateTime.UtcNow) - TimeSpan.FromMinutes(15);
        var faltan = finFaltan > desde ? Faltantes(tags.Where(t => t.Graficable).ToList(), desde, finFaltan) : new();
        return Respuesta(tags, desde, hasta, bucket, new(), new(), faltan);
    }

    /* Lee la copia de seguimiento y la caché (la copia manda si están las dos), agrupado de a "bucket" minutos. */
    JsonObject Respuesta(IReadOnlyList<InfoTag> tags, DateTime desde, DateTime hasta, int bucket, List<string> consultas, List<string> avisos, List<(InfoTag t, DateTime d, DateTime h)>? faltan)
    {
        var graficables = tags.Where(t => t.Graficable).ToList();
        var series = new JsonArray();
        using (var c = Abrir())
        {
            var porNum = new Dictionary<int, JsonArray>();
            if (graficables.Count > 0)
            {
                var nums = string.Join(",", graficables.Select(t => t.Num));
                using (var u = new SqlCommand($"UPDATE series.tramo_cache SET usado = SYSUTCDATETIME() WHERE num IN ({nums}) AND hasta >= @d AND desde <= @h", c))
                { u.Parameters.Add("@d", SqlDbType.DateTime2).Value = desde; u.Parameters.Add("@h", SqlDbType.DateTime2).Value = hasta; u.ExecuteNonQuery(); }
                // Prioridad: réplica (resumen por minuto de los analógicos) > copia de seguimiento > caché.
                using var k = new SqlCommand($@"
                    WITH v AS (
                      SELECT num, minuto, prom, minimo, maximo, buena FROM replica.minuto WHERE num IN ({nums}) AND minuto >= @d AND minuto <= @h
                      UNION ALL
                      SELECT s.num, s.minuto, s.prom, s.minimo, s.maximo, s.buena FROM series.valor_seguimiento s WHERE s.num IN ({nums}) AND s.minuto >= @d AND s.minuto <= @h
                        AND NOT EXISTS (SELECT 1 FROM replica.minuto r WHERE r.num = s.num AND r.minuto = s.minuto)
                      UNION ALL
                      SELECT c.num, c.minuto, c.prom, c.minimo, c.maximo, c.buena FROM series.valor_cache c WHERE c.num IN ({nums}) AND c.minuto >= @d AND c.minuto <= @h
                        AND NOT EXISTS (SELECT 1 FROM series.valor_seguimiento s WHERE s.num = c.num AND s.minuto = c.minuto)
                        AND NOT EXISTS (SELECT 1 FROM replica.minuto r WHERE r.num = c.num AND r.minuto = c.minuto))
                    SELECT num, DATEADD(minute, (DATEDIFF(minute, @d, minuto) / @b) * @b, @d) AS t, AVG(prom), MIN(COALESCE(minimo, prom)), MAX(COALESCE(maximo, prom)), MIN(buena)
                    FROM v GROUP BY num, DATEADD(minute, (DATEDIFF(minute, @d, minuto) / @b) * @b, @d) ORDER BY num, t", c) { CommandTimeout = 120 };
                k.Parameters.Add("@d", SqlDbType.DateTime2).Value = desde; k.Parameters.Add("@h", SqlDbType.DateTime2).Value = hasta; k.Parameters.Add("@b", SqlDbType.Int).Value = bucket;
                using var rd = k.ExecuteReader();
                while (rd.Read())
                {
                    if (!porNum.TryGetValue(rd.GetInt32(0), out var a)) porNum[rd.GetInt32(0)] = a = new JsonArray();
                    a.Add(new JsonArray(Ms(DateTime.SpecifyKind(rd.GetDateTime(1), DateTimeKind.Utc)),
                        rd.IsDBNull(2) ? null : rd.GetDouble(2), rd.IsDBNull(3) ? null : rd.GetDouble(3), rd.IsDBNull(4) ? null : rd.GetDouble(4), rd.IsDBNull(5) ? null : (int)rd.GetByte(5)));
                }
                rd.Close();
                // Discretos replicados: el valor de cada minuto sale de sus cambios (se mantiene el último), agrupado como el resto.
                var rep = CoberturaReplica?.Invoke(graficables.Where(t => t.Discreto).Select(t => t.Num));
                if (rep != null)
                    foreach (var (num, (cd, ch, _)) in rep)
                    {
                        var s = cd > desde ? cd : desde; var e = ch < hasta ? ch : hasta; if (e < s) continue;
                        var nuevos = DiscretoDesdeReplica(c, num, s, e, desde, bucket);
                        long b0 = Ms(Cubo(s, desde, bucket)), b1 = Ms(Cubo(e, desde, bucket));
                        var viejos = porNum.TryGetValue(num, out var p0) ? p0.Where(x => x![0]!.GetValue<long>() < b0 || x[0]!.GetValue<long>() > b1).Select(x => x!.DeepClone()) : Enumerable.Empty<JsonNode>();
                        porNum[num] = new JsonArray(viejos.Concat(nuevos).OrderBy(x => x[0]!.GetValue<long>()).ToArray());
                    }
            }
            foreach (var t in tags)
            {
                var o = t.Json();
                o["puntos"] = porNum.TryGetValue(t.Num, out var p) ? p : new JsonArray();
                if (!t.Graficable) o["nota"] = "Este tipo de tag no se grafica (solo analógicos y discretos).";
                series.Add(o);
            }
        }
        var r = new JsonObject
        {
            ["desde"] = Ms(desde), ["hasta"] = Ms(hasta), ["minutosPorPunto"] = bucket,
            ["consultasHistorian"] = new JsonArray(consultas.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray()),
            ["avisos"] = new JsonArray(avisos.Distinct().Select(x => (JsonNode)JsonValue.Create(x)!).ToArray()),
            ["series"] = series,
        };
        if (faltan != null)
            r["faltan"] = new JsonArray(faltan.Select(x => (JsonNode)new JsonObject { ["tid"] = x.t.Tid, ["desde"] = Ms(x.d), ["hasta"] = Ms(x.h) }).ToArray());
        return r;
    }

    static DateTime Cubo(DateTime m, DateTime desde, int bucket) => desde.AddMinutes((int)((m - desde).TotalMinutes / bucket) * bucket);

    /* Puntos [t, prom, min, max, buena] de un discreto replicado entre los minutos s y e (inclusive), agrupados de a "bucket" minutos.
       El valor de cada minuto es el último cambio hasta ese minuto (como el History cíclico que usa la caché). */
    static IEnumerable<JsonNode> DiscretoDesdeReplica(SqlConnection c, int num, DateTime s, DateTime e, DateTime desde, int bucket)
    {
        double? v = null; var buena = true;
        using (var k = new SqlCommand("SELECT TOP 1 valor, qd FROM replica.valor_discreto WHERE num = @n AND t <= @s ORDER BY t DESC", c))
        {
            k.Parameters.Add("@n", SqlDbType.Int).Value = num; k.Parameters.Add("@s", SqlDbType.DateTime2).Value = s;
            using var rd = k.ExecuteReader(); if (rd.Read()) { v = rd.IsDBNull(0) ? null : rd.GetDouble(0); buena = rd.IsDBNull(1) || rd.GetInt16(1) == 192; }
        }
        var cambios = new List<(DateTime t, double? v, bool b)>();
        using (var k = new SqlCommand("SELECT t, valor, qd FROM replica.valor_discreto WHERE num = @n AND t > @s AND t <= @e ORDER BY t", c))
        {
            k.Parameters.Add("@n", SqlDbType.Int).Value = num; k.Parameters.Add("@s", SqlDbType.DateTime2).Value = s; k.Parameters.Add("@e", SqlDbType.DateTime2).Value = e;
            using var rd = k.ExecuteReader();
            while (rd.Read()) cambios.Add((DateTime.SpecifyKind(rd.GetDateTime(0), DateTimeKind.Utc), rd.IsDBNull(1) ? null : rd.GetDouble(1), rd.IsDBNull(2) || rd.GetInt16(2) == 192));
        }
        var r = new List<JsonNode>(); var i = 0;
        DateTime? cubo = null; double suma = 0; int n = 0; double? mn = null, mx = null; var todasBuenas = true;
        void Cerrar() { if (cubo != null) r.Add(new JsonArray(Ms(cubo.Value), n > 0 ? suma / n : null, mn, mx, todasBuenas ? 100 : 0)); }
        for (var m = s; m <= e; m = m.AddMinutes(1))
        {
            while (i < cambios.Count && cambios[i].t <= m) { v = cambios[i].v; buena = cambios[i].b; i++; }
            var cb = Cubo(m, desde, bucket);
            if (cubo != cb) { Cerrar(); cubo = cb; suma = 0; n = 0; mn = mx = null; todasBuenas = true; }
            if (v != null) { suma += v.Value; n++; mn = mn == null ? v : Math.Min(mn.Value, v.Value); mx = mx == null ? v : Math.Max(mx.Value, v.Value); }
            todasBuenas &= buena;
        }
        Cerrar();
        return r;
    }

    void Guardar(List<InfoTag> tags, DataTable dt, bool analogico, DateTime d, DateTime h, DateTime ahora)
    {
        var tabla = Filas(tags, dt, analogico, null);
        GuardarCache(tags, tabla, analogico, d, h, ahora);
    }

    /* Resultado del Historian → filas (num, minuto, prom, minimo, maximo, buena). "antesDe" descarta los minutos desde ese instante. */
    public static DataTable Filas(List<InfoTag> tags, DataTable dt, bool analogico, DateTime? antesDe)
    {
        var porNombre = tags.ToDictionary(t => t.Nombre, StringComparer.OrdinalIgnoreCase);
        var tabla = new DataTable();
        foreach (var (n, ty) in new (string, Type)[] { ("num", typeof(int)), ("minuto", typeof(DateTime)), ("prom", typeof(double)), ("minimo", typeof(double)), ("maximo", typeof(double)), ("buena", typeof(byte)) })
            tabla.Columns.Add(n, ty);
        var vistos = new HashSet<(int, DateTime)>();
        foreach (DataRow r in dt.Rows)
        {
            if (!porNombre.TryGetValue(Canon.Texto(r["TagName"]) ?? "", out var t)) continue;
            var minuto = Fecha(Canon.Texto(r[analogico ? "StartDateTime" : "DateTime"])); if (minuto == null) continue;
            var m = Piso(minuto.Value); if (antesDe != null && m >= antesDe) continue; if (!vistos.Add((t.Num, m))) continue;
            object V(string col) => Num(Canon.Texto(r[col])) is { } x ? x : DBNull.Value;
            if (analogico)
            {
                var pg = Num(Canon.Texto(r["PercentGood"]));
                // Un minuto sin cambios de valor trae promedio pero no mínimo ni máximo: el valor se mantuvo, son el mismo promedio.
                var prom = V("Average"); var min = V("Minimum"); var max = V("Maximum");
                if (min is DBNull) min = prom; if (max is DBNull) max = prom;
                tabla.Rows.Add(t.Num, m, prom, min, max, pg is { } p ? (object)(byte)Math.Clamp(Math.Round(p), 0, 100) : DBNull.Value);
            }
            else
            {
                var opc = Num(Canon.Texto(r["OPCQuality"])); var v = V("Value");
                tabla.Rows.Add(t.Num, m, v, v, v, (byte)(opc is >= 192 ? 100 : 0));
            }
        }
        return tabla;
    }

    void GuardarCache(List<InfoTag> tags, DataTable tabla, bool analogico, DateTime d, DateTime h, DateTime ahora)
    {
        // Analógicos: el último minuto pedido no viene (su intervalo termina después de "hasta"); el tramo guardado termina un minuto antes.
        var ultimo = analogico ? h.AddMinutes(-1) : h;
        var marcaHasta = ultimo < ahora - Borde ? ultimo : Piso(ahora - Borde);
        escritura.Wait();
        try
        {
            using var c = Abrir(); using var tx = c.BeginTransaction();
            var nums = string.Join(",", tags.Select(t => t.Num));
            using (var k = new SqlCommand($"DELETE FROM series.valor_cache WHERE num IN ({nums}) AND minuto >= @d AND minuto <= @h", c, tx) { CommandTimeout = 120 })
            { k.Parameters.Add("@d", SqlDbType.DateTime2).Value = d; k.Parameters.Add("@h", SqlDbType.DateTime2).Value = h; k.ExecuteNonQuery(); }
            if (tabla.Rows.Count > 0)
                using (var bc = new SqlBulkCopy(c, SqlBulkCopyOptions.Default, tx) { DestinationTableName = "series.valor_cache", BulkCopyTimeout = 300 })
                {
                    foreach (DataColumn col in tabla.Columns) bc.ColumnMappings.Add(col.ColumnName, col.ColumnName);
                    bc.WriteToServer(tabla);
                }
            if (marcaHasta > d)
                foreach (var t in tags)
                {
                    // Une el tramo nuevo con los que se tocan, para que no se acumulen pedacitos.
                    using var k = new SqlCommand(@"
                        DECLARE @nd datetime2(0) = @d, @nh datetime2(0) = @h, @u datetime2(3) = SYSUTCDATETIME();
                        SELECT @nd = CASE WHEN MIN(desde) < @nd THEN MIN(desde) ELSE @nd END, @nh = CASE WHEN MAX(hasta) > @nh THEN MAX(hasta) ELSE @nh END
                          FROM series.tramo_cache WHERE num = @n AND hasta >= @d AND desde <= @h;
                        DELETE FROM series.tramo_cache WHERE num = @n AND hasta >= @d AND desde <= @h;
                        INSERT INTO series.tramo_cache (num, desde, hasta, cargado, usado) VALUES (@n, @nd, @nh, @u, @u);", c, tx);
                    k.Parameters.Add("@n", SqlDbType.Int).Value = t.Num; k.Parameters.Add("@d", SqlDbType.DateTime2).Value = d;
                    k.Parameters.Add("@h", SqlDbType.DateTime2).Value = marcaHasta; k.ExecuteNonQuery();
                }
            tx.Commit();
        }
        finally { escritura.Release(); }
    }

    /* Tope de la caché (arquitectura: 3 GB): si pasa del límite de filas, se borran los tramos usados hace más tiempo. */
    public int Limpiar(long maxFilas)
    {
        using var c = Abrir(); long filas;
        using (var k = new SqlCommand("SELECT ISNULL(SUM(row_count), 0) FROM sys.dm_db_partition_stats WHERE object_id = OBJECT_ID('series.valor_cache') AND index_id IN (0, 1)", c))
            filas = Convert.ToInt64(k.ExecuteScalar());
        var borrados = 0;
        while (filas > maxFilas)
        {
            using var k = new SqlCommand(@"DECLARE @id bigint, @n int, @d datetime2(0), @h datetime2(0);
                SELECT TOP 1 @id = id, @n = num, @d = desde, @h = hasta FROM series.tramo_cache ORDER BY usado;
                IF @id IS NULL BEGIN SELECT 0; RETURN; END
                DELETE FROM series.valor_cache WHERE num = @n AND minuto >= @d AND minuto <= @h;
                DECLARE @b int = @@ROWCOUNT; DELETE FROM series.tramo_cache WHERE id = @id; SELECT @b;", c) { CommandTimeout = 300 };
            var b = Convert.ToInt32(k.ExecuteScalar()); if (b == 0) break;
            filas -= b; borrados += b;
        }
        return borrados;
    }
}

/* Lector en vivo: una consulta a Live cada 5 s para todos los que miran. */
public sealed class LectorVivo(Gobernador gob, HistorianCfg cfg, Action<RegistroConsulta> bitacora, ILogger<LectorVivo> log) : BackgroundService
{
    public const int MaxTags = 50; static readonly TimeSpan Ciclo = TimeSpan.FromSeconds(5), Ausente = TimeSpan.FromSeconds(15), Memoria = TimeSpan.FromMinutes(60);
    sealed class Cliente { public List<InfoTag> Tags = new(); public DateTime Visto; public string Quien = ""; }
    sealed record Punto(long T, double? V, bool Buena);
    readonly ConcurrentDictionary<string, Cliente> clientes = new();
    readonly ConcurrentDictionary<int, List<Punto>> buffer = new();
    readonly object lk = new();
    // Resumen para la bitácora (cada 10 min).
    DateTime inicioResumen = DateTime.UtcNow; int nConsultas, nErrores, maxTags, maxClientes, msMax; long msTotal;
    public string? UltimoError { get; private set; }
    public DateTime? UltimaLectura { get; private set; }
    public int TagsLeidos { get; private set; }

    public JsonObject Pedir(string cliente, List<InfoTag> tags, long desdeMs, string quien)
    {
        var ahora = DateTime.UtcNow;
        clientes[cliente] = new Cliente { Tags = tags.Where(t => t.Graficable).Take(ServicioSeries.MaxTags).ToList(), Visto = ahora, Quien = quien };
        var r = new JsonArray();
        foreach (var t in tags)
        {
            var o = new JsonObject { ["tid"] = t.Tid };
            List<Punto> pts; lock (lk) pts = buffer.TryGetValue(t.Num, out var b) ? b.Where(p => p.T > desdeMs).ToList() : new();
            o["puntos"] = new JsonArray(pts.Select(p => (JsonNode)new JsonArray(p.T, p.V, p.Buena ? 100 : 0)).ToArray());
            r.Add(o);
        }
        return new JsonObject
        {
            ["ahora"] = ServicioSeries.Ms(ahora), ["ultimaLectura"] = UltimaLectura is { } u ? ServicioSeries.Ms(u) : null, ["error"] = UltimoError,
            ["personas"] = clientes.Count(x => ahora - x.Value.Visto < Ausente), ["tagsLeidos"] = TagsLeidos, ["series"] = r,
        };
    }

    /* Último valor leído en tiempo real de un tag (solo si alguien lo está mirando). */
    public (long t, double? v, bool buena)? Ultimo(int num)
    {
        lock (lk) return buffer.TryGetValue(num, out var b) && b.Count > 0 ? (b[^1].T, b[^1].V, b[^1].Buena) : null;
    }

    public JsonObject Estado()
    {
        var ahora = DateTime.UtcNow;
        var activos = clientes.Where(x => ahora - x.Value.Visto < Ausente).ToList();
        return new JsonObject
        {
            ["personas"] = activos.Count, ["tagsLeidos"] = TagsLeidos, ["ultimaLectura"] = UltimaLectura is { } u ? Fecha.Texto(u) : null, ["error"] = UltimoError,
            ["clientes"] = new JsonArray(activos.Select(x => (JsonNode)new JsonObject { ["quien"] = x.Value.Quien, ["tags"] = x.Value.Tags.Count }).ToArray()),
            ["consultasDesdeResumen"] = nConsultas,
        };
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var inicio = DateTime.UtcNow;
            try
            {
                foreach (var k in clientes.Where(x => inicio - x.Value.Visto >= Ausente).Select(x => x.Key).ToList()) clientes.TryRemove(k, out _);
                var activos = clientes.Values.ToList();
                var tags = activos.SelectMany(c => c.Tags).GroupBy(t => t.Num).Select(g => g.First()).Take(MaxTags).ToList();
                TagsLeidos = tags.Count;
                if (tags.Count > 0 && cfg.Activo && gob.PausaHasta == null)
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    try
                    {
                        var dt = await gob.Consultar("vivo_tags", "tiempo real", null, ct, tags: tags.Select(t => t.Nombre).ToList(), registrar: false);
                        sw.Stop();
                        var porNombre = tags.ToDictionary(t => t.Nombre, StringComparer.OrdinalIgnoreCase);
                        lock (lk)
                        {
                            foreach (DataRow r in dt.Rows)
                            {
                                if (!porNombre.TryGetValue(Canon.Texto(r["TagName"]) ?? "", out var t)) continue;
                                if (!DateTime.TryParse(Canon.Texto(r["DateTime"]), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d)) continue;
                                var v = double.TryParse(Canon.Texto(r["Value"]), NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ? x : (double?)null;
                                var p = new Punto(ServicioSeries.Ms(d), v, Canon.Texto(r["Quality"]) == "0");
                                var b = buffer.GetOrAdd(t.Num, _ => new List<Punto>());
                                if (b.Count == 0 || b[^1].T != p.T) b.Add(p);
                                var corte = ServicioSeries.Ms(DateTime.UtcNow - Memoria);
                                b.RemoveAll(q => q.T < corte);
                            }
                        }
                        UltimaLectura = DateTime.UtcNow; UltimoError = null;
                        nConsultas++; msTotal += sw.ElapsedMilliseconds; msMax = Math.Max(msMax, (int)sw.ElapsedMilliseconds);
                        maxTags = Math.Max(maxTags, tags.Count); maxClientes = Math.Max(maxClientes, activos.Count);
                    }
                    catch (Exception e) when (e is not OperationCanceledException) { UltimoError = e.Message; nErrores++; }
                }
                // Los tags que nadie mira se olvidan.
                lock (lk) foreach (var n in buffer.Keys.Except(tags.Select(t => t.Num)).ToList()) buffer.TryRemove(n, out _);
                if (DateTime.UtcNow - inicioResumen >= TimeSpan.FromMinutes(10)) Resumir();
            }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning("Tiempo real: {m}", e.Message); }
            var espera = Ciclo - (DateTime.UtcNow - inicio);
            try { await Task.Delay(espera > TimeSpan.Zero ? espera : TimeSpan.FromMilliseconds(200), ct); } catch (OperationCanceledException) { break; }
        }
        Resumir();
    }

    void Resumir()
    {
        var ahora = DateTime.UtcNow;
        if (nConsultas + nErrores > 0)
        {
            var min = (ahora - inicioResumen).TotalMinutes;
            try
            {
                bitacora(new RegistroConsulta(inicioResumen, nConsultas == 0 ? 0 : (int)(msTotal / nConsultas), "vivo_tags", "tiempo real (resumen)",
                    $"{nConsultas} consultas en {min:0} min (1 cada {(nConsultas == 0 ? 0 : min * 60 / nConsultas):0.#} s), hasta {maxTags} tags y {maxClientes} personas; la más lenta {msMax} ms",
                    maxTags, nErrores == 0 ? "ok" : "con errores", nErrores == 0 ? null : $"{nErrores} consultas fallaron"));
            }
            catch { }
        }
        inicioResumen = ahora; nConsultas = nErrores = maxTags = maxClientes = msMax = 0; msTotal = 0;
    }
}
