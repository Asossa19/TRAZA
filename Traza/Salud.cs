// Gestor de Tags · etapa 3 · salud de los datos.
// Una vez por noche (después de la revisión de configuración) lee el último valor de cada tag en Live, por lotes de topics
// (~500 tags, TOP 600, 10 s de pausa; aprobado por el usuario el 23-11-2026), y decide su estado:
//  - calidad_mala: Quality distinto de 0;
//  - sin_actualizar: analógico (TagType 1 o 7) con el último valor más viejo que el plazo (24 h), o cualquier tag con excepción de plazo;
//  - sin_dato: el tag no aparece en Live;
//  - ok / excluido (excepción "ignorar").
// Los discretos y textos solo se revisan por calidad (no cambian si no hay eventos), salvo excepción con plazo.
// Alertas: una por topic con los tags que PASARON a tener problema en esta revisión (si siguen igual al día siguiente no se repite).
// Cuando todos los tags de una alerta se recuperan solos, la alerta queda "normalizada", pero sigue pendiente hasta que alguien la revise.
using System.Data;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.SqlClient;

public sealed record ResultadoSalud(int Corrida, JsonObject Resumen, List<string> Alertas);

public sealed class RevisionSalud
{
    public const string Tarea = "salud_datos";
    public const int MaximoPorLote = 500;
    readonly string cs; readonly Gobernador gob; readonly HistorianCfg cfg;
    readonly SemaphoreSlim una = new(1, 1);
    public ILogger? Log { get; set; }
    public RevisionSalud(string conexionGestor, Gobernador g, HistorianCfg c) { cs = conexionGestor; gob = g; cfg = c; }
    public bool EnCurso => una.CurrentCount == 0;
    SqlConnection Abrir() { var c = new SqlConnection(cs); c.Open(); return c; }

    public sealed class TagSalud
    {
        public int Num; public string Tid = ""; public string Nombre = ""; public int? TagType; public int? Topic;
        public string? ExcModo; public int? ExcPlazo;
        public string? PrevEstado; public DateTime? PrevDesde; public long? PrevAlerta;
        // resultado de esta revisión
        public string Estado = "ok"; public DateTime? Ultimo; public int? Q, QD, OPC; public string? Texto; public string Regla = "";
        public bool Analogico => TagType is 1 or 7;
    }
    public sealed record Lote(int[] Topics, List<TagSalud> Tags);
    static bool Problema(string? e) => e is "calidad_mala" or "sin_actualizar" or "sin_dato";

    public DateTime? UltimoOk()
    {
        using var c = Abrir(); using var k = new SqlCommand("SELECT ultimo_ok FROM operacion.tarea WHERE nombre = @n", c);
        k.Parameters.Add("@n", SqlDbType.VarChar, 40).Value = Tarea; return k.ExecuteScalar() as DateTime?;
    }

    /* Tags vigentes del catálogo (sin los Sys*), con su tipo, topic, excepción y estado anterior. */
    public List<TagSalud> LeerTags()
    {
        var l = new List<TagSalud>();
        using var c = Abrir();
        using var k = new SqlCommand(@"SELECT g.num, g.tid, h.nombre, TRY_CAST(JSON_VALUE(v.atributos, '$.TagType') AS int), TRY_CAST(JSON_VALUE(v.atributos, '$.TopicKey') AS int),
                e.modo, e.plazo_horas, s.estado, s.desde, s.alerta
            FROM catalogo.tag g JOIN catalogo.tag_historian h ON h.num = g.num
            LEFT JOIN catalogo.tag_version v ON v.num = g.num AND v.hasta IS NULL
            LEFT JOIN catalogo.excepcion_salud e ON e.num = g.num
            LEFT JOIN catalogo.salud s ON s.num = g.num
            WHERE h.estado = 'vigente' AND h.sistema = 0 ORDER BY g.num", c) { CommandTimeout = 120 };
        using var rd = k.ExecuteReader();
        while (rd.Read())
            l.Add(new TagSalud
            {
                Num = rd.GetInt32(0), Tid = rd.GetString(1), Nombre = rd.GetString(2), TagType = rd.IsDBNull(3) ? null : rd.GetInt32(3), Topic = rd.IsDBNull(4) ? null : rd.GetInt32(4),
                ExcModo = rd.IsDBNull(5) ? null : rd.GetString(5), ExcPlazo = rd.IsDBNull(6) ? null : rd.GetInt32(6),
                PrevEstado = rd.IsDBNull(7) ? null : rd.GetString(7), PrevDesde = rd.IsDBNull(8) ? null : rd.GetDateTime(8), PrevAlerta = rd.IsDBNull(9) ? null : rd.GetInt64(9),
            });
        return l;
    }

    /* Lotes de topics completos con ~500 tags como máximo (un topic más grande va solo; el mayor hoy tiene 564). */
    public static List<Lote> Agrupar(IEnumerable<TagSalud> tags)
    {
        var lotes = new List<Lote>(); var topics = new List<int>(); var actuales = new List<TagSalud>();
        foreach (var g in tags.Where(t => t.Topic != null && t.ExcModo != "ignorar").GroupBy(t => t.Topic!.Value).OrderBy(g => g.Key))
        {
            if (actuales.Count > 0 && actuales.Count + g.Count() > MaximoPorLote) { lotes.Add(new Lote(topics.ToArray(), actuales)); topics = new(); actuales = new(); }
            topics.Add(g.Key); actuales.AddRange(g);
        }
        if (actuales.Count > 0) lotes.Add(new Lote(topics.ToArray(), actuales));
        return lotes;
    }

    /* Lee Live por lotes a través del gobernador. Devuelve las filas por nombre de tag y los textos de calidad. */
    public async Task<(Dictionary<string, Dictionary<string, string?>> vivo, Dictionary<int, string> cal, Dictionary<int, string> opc, int truncados)> Leer(
        List<Lote> lotes, string origen, string detalle, CancellationToken ct)
    {
        Dictionary<int, string> Mapa(DataTable dt)
        {
            var d = new Dictionary<int, string>();
            foreach (DataRow r in dt.Rows) if (int.TryParse(Canon.Texto(r["codigo"]), out var n)) d[n] = Canon.Texto(r["texto"]) ?? "";
            return d;
        }
        var cal = Mapa(await gob.Consultar("calidades", origen, detalle, ct));
        var opc = Mapa(await gob.Consultar("calidades_opc", origen, detalle, ct));
        var vivo = new Dictionary<string, Dictionary<string, string?>>(StringComparer.OrdinalIgnoreCase); var truncados = 0;
        for (var i = 0; i < lotes.Count; i++)
        {
            await Task.Delay(gob.Simulado ? 0 : gob.Lento ? 20_000 : 10_000, ct);
            var esperados = new HashSet<string>(lotes[i].Tags.Select(t => t.Nombre), StringComparer.OrdinalIgnoreCase);
            var dt = await gob.Consultar("vivo", origen, $"{detalle}, lote {i + 1} de {lotes.Count}: {lotes[i].Tags.Count} tags", ct, lotes[i].Topics);
            if (dt.Rows.Count == 600) truncados++;   // llegó justo al TOP 600: podrían faltar tags (la simulación trae todo y no cuenta)
            foreach (DataRow r in dt.Rows)
            {
                var n = Canon.Texto(r["TagName"]); if (n == null || !esperados.Contains(n)) continue;
                var fila = new Dictionary<string, string?>(StringComparer.Ordinal);
                foreach (DataColumn col in dt.Columns) fila[col.ColumnName] = Canon.Texto(r[col]);
                vivo[n] = fila;
            }
        }
        return (vivo, cal, opc, truncados);
    }

    public async Task<ResultadoSalud> Ejecutar(string por, CancellationToken ct)
    {
        if (!await una.WaitAsync(0, ct)) throw new InvalidOperationException("Ya hay una revisión de salud en curso.");
        try { return await EjecutarUna(por, ct); }
        finally { una.Release(); }
    }

    async Task<ResultadoSalud> EjecutarUna(string por, CancellationToken ct)
    {
        var inicio = DateTime.UtcNow; int corrida;
        using (var c = Abrir())
        using (var k = new SqlCommand(@"INSERT INTO ingesta.corrida (tarea, inicio, resultado, origen, por) OUTPUT INSERTED.id VALUES (@t, @i, 'en_curso', @o, @p);
                UPDATE operacion.tarea SET ultimo_inicio = @i, resultado = 'en_curso', mensaje = NULL WHERE nombre = @t;
                IF @@ROWCOUNT = 0 INSERT INTO operacion.tarea (nombre, ultimo_inicio, resultado) VALUES (@t, @i, 'en_curso');", c))
        {
            k.Parameters.Add("@t", SqlDbType.VarChar, 40).Value = Tarea; k.Parameters.Add("@i", SqlDbType.DateTime2).Value = inicio;
            k.Parameters.Add("@o", SqlDbType.NVarChar, 400).Value = gob.Origen; k.Parameters.Add("@p", SqlDbType.NVarChar, 200).Value = por;
            corrida = (int)k.ExecuteScalar()!;
        }
        try
        {
            var tags = LeerTags();
            if (tags.Count == 0) throw new InvalidOperationException("El catálogo no tiene tags vigentes: primero debe correr la revisión de configuración.");
            var lotes = Agrupar(tags);
            var (vivo, cal, opc, truncados) = await Leer(lotes, "salud de los datos", $"corrida {corrida}", ct);
            var ahora = DateTime.UtcNow;

            // 1. Estado de cada tag.
            foreach (var t in tags) Evaluar(t, vivo, cal, opc, ahora);
            GuardarFoto(corrida, vivo);

            // 2. Alertas: tags que pasaron a tener problema, agrupados por topic; y normalización de alertas anteriores.
            var nombres = NombresTopics();
            var nuevos = tags.Where(t => Problema(t.Estado) && !Problema(t.PrevEstado)).ToList();
            var alertas = Aplicar(tags, nuevos, nombres, corrida, ahora);

            var r = new JsonObject
            {
                ["tags"] = tags.Count, ["lotes"] = lotes.Count, ["enLive"] = vivo.Count, ["truncados"] = truncados,
                ["ok"] = tags.Count(t => t.Estado == "ok"), ["calidadMala"] = tags.Count(t => t.Estado == "calidad_mala"),
                ["sinActualizar"] = tags.Count(t => t.Estado == "sin_actualizar"), ["sinDato"] = tags.Count(t => t.Estado == "sin_dato"),
                ["excluidos"] = tags.Count(t => t.Estado == "excluido"), ["nuevosProblemas"] = nuevos.Count,
                ["recuperados"] = tags.Count(t => Problema(t.PrevEstado) && !Problema(t.Estado)), ["alertas"] = alertas.Count,
            };
            var fin = DateTime.UtcNow;
            using (var c = Abrir())
            using (var k = new SqlCommand(@"UPDATE ingesta.corrida SET fin = @f, resultado = 'ok', resumen = @r WHERE id = @id;
                UPDATE operacion.tarea SET ultimo_fin = @f, ultimo_ok = @f, resultado = 'ok', mensaje = @m WHERE nombre = @t;", c))
            {
                k.Parameters.Add("@f", SqlDbType.DateTime2).Value = fin; k.Parameters.Add("@r", SqlDbType.NVarChar, -1).Value = r.ToJsonString();
                k.Parameters.Add("@id", SqlDbType.Int).Value = corrida; k.Parameters.Add("@m", SqlDbType.NVarChar, 2000).Value = Texto(r);
                k.Parameters.Add("@t", SqlDbType.VarChar, 40).Value = Tarea; k.ExecuteNonQuery();
            }
            Log?.LogInformation("Salud de los datos {c}: {m}", corrida, Texto(r));
            return new ResultadoSalud(corrida, r, alertas);
        }
        catch (Exception e)
        {
            try
            {
                using var c = Abrir();
                using var k = new SqlCommand(@"UPDATE ingesta.corrida SET fin = SYSUTCDATETIME(), resultado = 'error', mensaje = @m WHERE id = @id;
                    UPDATE operacion.tarea SET ultimo_fin = SYSUTCDATETIME(), resultado = 'error', mensaje = @m WHERE nombre = @t;", c);
                k.Parameters.Add("@m", SqlDbType.NVarChar, 2000).Value = e.Message.Length > 2000 ? e.Message[..2000] : e.Message;
                k.Parameters.Add("@id", SqlDbType.Int).Value = corrida; k.Parameters.Add("@t", SqlDbType.VarChar, 40).Value = Tarea;
                k.ExecuteNonQuery();
            }
            catch { }
            Log?.LogWarning("Salud de los datos {c} falló: {m}", corrida, e.Message);
            throw;
        }
    }

    public static string Texto(JsonObject r)
    {
        int N(string k) => r[k]?.GetValue<int>() ?? 0;
        return $"{N("tags")} tags en {N("lotes")} lotes: {N("ok")} bien, {N("calidadMala")} con calidad mala, {N("sinActualizar")} sin actualizar, {N("sinDato")} sin dato, {N("excluidos")} excluidos; "
            + $"{N("nuevosProblemas")} problemas nuevos, {N("recuperados")} recuperados; {N("alertas")} alertas." + (N("truncados") > 0 ? $" ¡{N("truncados")} lotes llegaron al tope de 600 filas!" : "");
    }

    void Evaluar(TagSalud t, Dictionary<string, Dictionary<string, string?>> vivo, Dictionary<int, string> cal, Dictionary<int, string> opc, DateTime ahora)
    {
        int? I(Dictionary<string, string?> f, string k) => f.TryGetValue(k, out var v) && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;
        int? plazo = t.ExcModo switch { "plazo" => t.ExcPlazo, "quieto" => null, _ => t.Analogico ? cfg.SaludPlazoHoras : null };
        t.Regla = t.ExcModo switch
        {
            "ignorar" => "excepción: no se revisa",
            "plazo" => $"excepción: plazo de {t.ExcPlazo} h",
            "quieto" => "excepción: puede quedarse quieto (solo calidad)",
            _ => t.Analogico ? $"analógico: calidad y {cfg.SaludPlazoHoras} h sin cambios" : "discreto o texto: solo calidad",
        };
        if (t.ExcModo == "ignorar") { t.Estado = "excluido"; t.Texto = "excluido por excepción"; return; }
        if (t.Topic == null || !vivo.TryGetValue(t.Nombre, out var f)) { t.Estado = "sin_dato"; t.Texto = t.Topic == null ? "el tag no tiene topic" : "el tag no aparece en Live"; return; }
        t.Q = I(f, "Quality"); t.QD = I(f, "QualityDetail"); t.OPC = I(f, "OPCQuality");
        // Live se pide con wwTimeZone = 'UTC'.
        t.Ultimo = DateTime.TryParse(f.GetValueOrDefault("DateTime"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d) ? d : null;
        if (t.Q is not 0)
        {
            var qd = t.QD ?? -1;
            var texto = cal.TryGetValue(qd, out var a) ? a : opc.TryGetValue(qd, out var b) ? "OPC: " + b : $"detalle {qd}";
            if (t.OPC is { } o && o != 192 && opc.TryGetValue(o, out var oo) && !texto.Contains(oo)) texto += " · OPC: " + oo;
            t.Estado = "calidad_mala"; t.Texto = $"calidad {t.Q}: {texto}"; return;
        }
        if (plazo != null && t.Ultimo != null && (ahora - t.Ultimo.Value).TotalHours > plazo.Value)
        { t.Estado = "sin_actualizar"; t.Texto = $"{(ahora - t.Ultimo.Value).TotalHours:0} h sin cambios (plazo {plazo} h)"; return; }
        t.Estado = "ok"; t.Texto = null;
    }

    void GuardarFoto(int corrida, Dictionary<string, Dictionary<string, string?>> vivo)
    {
        var dt = new DataTable();
        dt.Columns.Add("corrida", typeof(int)); dt.Columns.Add("tipo"); dt.Columns.Add("clave"); dt.Columns.Add("huella"); dt.Columns.Add("datos");
        foreach (var (n, f) in vivo)
        {
            var datos = Huella.Json(new SortedDictionary<string, string?>(f, StringComparer.Ordinal));
            dt.Rows.Add(corrida, "vivo", n, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(datos))).ToLowerInvariant(), datos);
        }
        using var c = Abrir();
        using var bc = new SqlBulkCopy(c) { DestinationTableName = "ingesta.foto", BulkCopyTimeout = 600 };
        foreach (DataColumn col in dt.Columns) bc.ColumnMappings.Add(col.ColumnName, col.ColumnName);
        bc.WriteToServer(dt);
    }

    /* Nombre de cada topic con su IOServer, para agrupar las alertas igual que en la revisión de configuración. */
    Dictionary<int, string> NombresTopics()
    {
        var d = new Dictionary<int, string>();
        using var c = Abrir();
        using var k = new SqlCommand(@"SELECT t.clave, t.nombre, s.nombre FROM catalogo.infra_version t
            LEFT JOIN catalogo.infra_version s ON s.tipo = 'ioserver' AND s.hasta IS NULL AND s.clave = TRY_CAST(JSON_VALUE(t.atributos, '$.IOServerKey') AS int)
            WHERE t.tipo = 'topic' AND t.hasta IS NULL", c);
        using var rd = k.ExecuteReader();
        while (rd.Read()) d[rd.GetInt32(0)] = rd.GetString(1) + (rd.IsDBNull(2) ? "" : " · " + rd.GetString(2));
        return d;
    }

    List<string> Aplicar(List<TagSalud> tags, List<TagSalud> nuevos, Dictionary<int, string> nombres, int corrida, DateTime ahora)
    {
        using var c = Abrir(); using var t = c.BeginTransaction();
        SqlCommand K(string sql) => new(sql, c, t) { CommandTimeout = 300 };
        var titulos = new List<string>();
        string Grupo(int? topic) => topic is { } k ? nombres.GetValueOrDefault(k, "topic " + k) : "(sin topic)";

        // 1. Alertas nuevas, una por topic.
        var alertaDe = new Dictionary<int, long>();   // num → alerta
        foreach (var g in nuevos.GroupBy(x => x.Topic).OrderBy(g => Grupo(g.Key), StringComparer.Ordinal))
        {
            var delTopic = tags.Where(x => x.Topic == g.Key && x.Estado != "excluido").ToList();
            var todoMal = delTopic.Count >= 3 && delTopic.All(x => Problema(x.Estado));
            int Cuenta(string e) => g.Count(x => x.Estado == e);
            var partes = new[] { (Cuenta("calidad_mala"), "con calidad mala"), (Cuenta("sin_actualizar"), "sin actualizar"), (Cuenta("sin_dato"), "sin dato") }
                .Where(p => p.Item1 > 0).Select(p => $"{p.Item1} {p.Item2}");
            var n = g.Count();
            var titulo = todoMal ? $"{Grupo(g.Key)}: todo el topic sin datos válidos ({delTopic.Count} tags)"
                : $"{Grupo(g.Key)}: {n} tag{(n == 1 ? "" : "s")} con problemas de datos ({string.Join(", ", partes)})";
            var detalle = new JsonObject
            {
                ["topicCompleto"] = todoMal,
                ["items"] = new JsonArray(g.OrderBy(x => x.Nombre, StringComparer.Ordinal).Select(x => (JsonNode)new JsonObject
                {
                    ["tid"] = x.Tid, ["nombre"] = x.Nombre, ["problema"] = x.Estado, ["texto"] = x.Texto,
                    ["ultimo"] = x.Ultimo is { } u ? Fecha.Texto(u) : null,
                }).ToArray()),
            };
            using var k = K(@"INSERT INTO gestion.alerta (creada, corrida, tipo, grupo, titulo, cantidad, detalle, estado)
                OUTPUT INSERTED.id VALUES (@c, @co, 'salud', @g, @ti, @n, @d, 'pendiente')");
            k.Parameters.Add("@c", SqlDbType.DateTime2).Value = ahora; k.Parameters.Add("@co", SqlDbType.Int).Value = corrida;
            k.Parameters.Add("@g", SqlDbType.NVarChar, 300).Value = Grupo(g.Key); k.Parameters.Add("@ti", SqlDbType.NVarChar, 400).Value = titulo.Length > 400 ? titulo[..400] : titulo;
            k.Parameters.Add("@n", SqlDbType.Int).Value = n; k.Parameters.Add("@d", SqlDbType.NVarChar, -1).Value = detalle.ToJsonString();
            var id = (long)k.ExecuteScalar()!;
            foreach (var x in g) alertaDe[x.Num] = id;
            titulos.Add(titulo);
        }

        // 2. Normalización: los tags que se recuperaron solos se marcan en su alerta; si se recuperaron todos, la alerta queda "normalizada".
        foreach (var g in tags.Where(x => Problema(x.PrevEstado) && !Problema(x.Estado) && x.PrevAlerta != null).GroupBy(x => x.PrevAlerta!.Value))
        {
            string? det;
            using (var k = K("SELECT detalle FROM gestion.alerta WITH (UPDLOCK) WHERE id = @id")) { k.Parameters.Add("@id", SqlDbType.BigInt).Value = g.Key; det = k.ExecuteScalar() as string; }
            if (det == null || JsonNode.Parse(det) is not JsonObject o || o["items"] is not JsonArray items) continue;
            var tids = g.Select(x => x.Tid).ToHashSet();
            foreach (var it in items.OfType<JsonObject>())
                if (it["tid"]?.GetValue<string>() is { } tid && tids.Contains(tid) && it["normalizado"] == null)
                    it["normalizado"] = Fecha.Texto(ahora);
            var todos = items.OfType<JsonObject>().All(x => x["normalizado"] != null);
            using var u = K("UPDATE gestion.alerta SET detalle = @d, normalizada = CASE WHEN @todos = 1 THEN ISNULL(normalizada, @a) ELSE normalizada END WHERE id = @id");
            u.Parameters.Add("@d", SqlDbType.NVarChar, -1).Value = o.ToJsonString(); u.Parameters.Add("@todos", SqlDbType.Bit).Value = todos;
            u.Parameters.Add("@a", SqlDbType.DateTime2).Value = ahora; u.Parameters.Add("@id", SqlDbType.BigInt).Value = g.Key;
            u.ExecuteNonQuery();
        }

        // 3. Estado de salud de cada tag (se reemplaza completo; "desde" se conserva si el estado no cambió).
        K("DELETE FROM catalogo.salud").ExecuteNonQuery();
        var dt = new DataTable();
        foreach (var (n, ty) in new (string, Type)[] { ("num", typeof(int)), ("estado", typeof(string)), ("desde", typeof(DateTime)), ("ultimo_valor", typeof(DateTime)),
            ("quality", typeof(int)), ("quality_detail", typeof(int)), ("opc_quality", typeof(int)), ("texto", typeof(string)), ("regla", typeof(string)),
            ("revisado", typeof(DateTime)), ("corrida", typeof(int)), ("alerta", typeof(long)) })
            dt.Columns.Add(n, ty);
        foreach (var x in tags)
        {
            var desde = x.PrevEstado == x.Estado && x.PrevDesde != null ? x.PrevDesde.Value : ahora;
            long? alerta = alertaDe.TryGetValue(x.Num, out var a) ? a : Problema(x.Estado) && Problema(x.PrevEstado) ? x.PrevAlerta : null;
            dt.Rows.Add(x.Num, x.Estado, desde, (object?)x.Ultimo ?? DBNull.Value, (object?)x.Q ?? DBNull.Value, (object?)x.QD ?? DBNull.Value, (object?)x.OPC ?? DBNull.Value,
                (object?)(x.Texto is { Length: > 300 } s ? s[..300] : x.Texto) ?? DBNull.Value, x.Regla, ahora, corrida, (object?)alerta ?? DBNull.Value);
        }
        using (var bc = new SqlBulkCopy(c, SqlBulkCopyOptions.CheckConstraints, t) { DestinationTableName = "catalogo.salud", BulkCopyTimeout = 600 })
        {
            foreach (DataColumn col in dt.Columns) bc.ColumnMappings.Add(col.ColumnName, col.ColumnName);
            bc.WriteToServer(dt);
        }
        t.Commit();
        return titulos;
    }
}
