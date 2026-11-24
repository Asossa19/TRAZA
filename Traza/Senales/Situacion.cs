// TRAZA · T1 · Situación: qué hay que corregir hoy en HISTORIAN03 (prioridad 1 del diseño, docs\DISENO_TRAZA.md, sección 3).
// - Evalúa unas reglas sobre el catálogo vivo (atributos de la versión abierta de cada tag, salud y topics). No consulta HISTORIAN03.
// - Cada regla que se cumple en un tag es un HALLAZGO (catalogo.hallazgo). Se abre al detectarse y se cierra solo cuando una
//   evaluación posterior ve que ya se corrigió. Por ahora es solo una lista: sin responsable ni estado (decisión del 24-11-2026).
// - Se evalúa al iniciar, cuando alguien abre Situación y hay una revisión (configuración o salud) más nueva que la última
//   evaluación, o con «Evaluar ahora». La fecha de apertura es la de la revisión que lo vio por primera vez.
// - Los tags Sys* no entran. Las excepciones de salud ya vienen aplicadas en catalogo.salud (estado «excluido»).
using System.Data;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

public sealed record ReglaSituacion(string Codigo, string Grupo, string Gravedad, string Titulo, string Explicacion);

public sealed class Situacion(string cs)
{
    /* Reglas y gravedades aprobadas el 24-11-2026. El orden es el de la lista (de más a menos grave). */
    public static readonly ReglaSituacion[] Reglas =
    {
        new("topic_sin_datos", "datos", "critica", "Todo el topic sin datos válidos", "Ningún tag del topic tiene datos buenos: suele ser un equipo o una comunicación caída."),
        new("sin_dato", "datos", "critica", "Sin dato", "El tag no aparece en Live: el Historian no tiene un valor actual."),
        new("calidad_mala", "datos", "alta", "Calidad mala", "El último valor llegó con calidad mala."),
        new("sin_actualizar", "datos", "alta", "Sin actualizar", "Analógico cuyo último valor es más viejo que el plazo (24 h, o el de su excepción)."),
        new("rango_0_1", "configuracion", "alta", "Rango 0 a 1", "Analógico con MinEU 0 y MaxEU 1, el valor por defecto del Historian: ejes y bandas muertas quedan mal escalados."),
        new("unidad", "configuracion", "alta", "Unidad vacía o incorrecta", "Unidad «None» o vacía, o «t/h» y «units/s», que no corresponden a señales de estas centrales."),
        new("direccion_repetida", "configuracion", "media", "Dirección repetida", "Otro tag lee la misma dirección (IOServer + topic + ítem). Puede ser intencional o un error de configuración."),
        new("topic_old", "configuracion", "media", "Topic «old»", "El tag lee de un topic marcado «old» (configuración anterior)."),
        new("prueba", "configuracion", "media", "Tag de prueba", "Tag de prueba que quedó en producción."),
        new("descripcion_vacia", "configuracion", "media", "Descripción vacía", "En las tendencias y búsquedas el tag aparece solo con su nombre."),
        new("descripcion_danada", "configuracion", "baja", "Descripción con caracteres dañados", "La descripción tiene «�» en lugar de tildes, ñ o °."),
        new("nombre_simbolos", "nombre", "taller", "Minúsculas o símbolos en el nombre", "Complica búsquedas, consultas SQL y fórmulas. Se resuelve en el Taller de nombres, al renombrar."),
        new("nombre_largo", "nombre", "taller", "Nombre de más de 256 caracteres", "Supera el máximo de AVEVA Historian. Se resuelve en el Taller de nombres, al renombrar."),
    };
    public static readonly string[] Gravedades = { "critica", "alta", "media", "baja", "taller" };
    static readonly Dictionary<string, ReglaSituacion> PorCodigo = Reglas.ToDictionary(r => r.Codigo);
    static readonly HashSet<string> SaludMala = new() { "calidad_mala", "sin_actualizar", "sin_dato" };
    static readonly Regex RxOld = new(@"(^|[_\s.-])old($|[_\s.-])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    // Solo «test»: «PRUEBA» aparece en señales reales (p. ej. CHDJ_U1_SOHL_BOMBA1_PRUEBA = bomba en modo prueba).
    static readonly Regex RxPrueba = new(@"test", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex RxSimbolos = new(@"[a-z()%#\s]", RegexOptions.CultureInvariant);
    // Orden de la lista: gravedad y luego el orden de las reglas. Se arma con las constantes de arriba (sin datos de usuarios).
    static readonly string OrdenSql = "CASE x.regla " + string.Join(" ", Reglas.Select((r, i) => $"WHEN '{r.Codigo}' THEN {Array.IndexOf(Gravedades, r.Gravedad) * 100 + i}")) + " ELSE 9999 END";

    readonly object candado = new();
    SqlConnection Abrir() { var c = new SqlConnection(cs); c.Open(); return c; }
    static SqlCommand Cmd(SqlConnection c, string sql, SqlTransaction? t = null) => new(sql, c, t) { CommandTimeout = 120 };

    /* ---------------- Evaluación ---------------- */

    sealed record TagEval(int Num, string Nombre, Dictionary<string, string?> A, string? Salud, string? Central);

    /* Evalúa solo si hay una revisión terminada después de la última evaluación (o si nunca se evaluó). */
    public JsonObject? EvaluarSiHaceFalta(string por)
    {
        using var c = Abrir();
        var referencia = Referencia(c);
        DateTime? ultima = null;
        using (var k = Cmd(c, "SELECT ultimo_ok FROM operacion.tarea WHERE nombre = 'situacion'"))
            if (k.ExecuteScalar() is DateTime d) ultima = d;
        if (ultima != null && (referencia == null || ultima >= referencia)) return null;
        return Evaluar(por);
    }

    /* Hora de la última revisión correcta (configuración o salud): es la fecha con la que se abren o cierran los hallazgos. */
    static DateTime? Referencia(SqlConnection c)
    {
        using var k = Cmd(c, "SELECT MAX(fin) FROM ingesta.corrida WHERE resultado = 'ok' AND tarea IN ('revision_configuracion', 'salud_datos')");
        return k.ExecuteScalar() is DateTime d ? d : null;
    }

    public JsonObject Evaluar(string por)
    {
        lock (candado)
        {
            var inicio = DateTime.UtcNow;
            using var c = Abrir();
            var referencia = Referencia(c) ?? inicio;
            Tarea(c, "inicio", inicio, null, null);
            try
            {
                var tags = Leer(c);
                var topics = new Dictionary<int, string>();
                using (var k = Cmd(c, "SELECT clave, nombre FROM catalogo.infra_version WHERE tipo = 'topic' AND hasta IS NULL"))
                using (var rd = k.ExecuteReader()) while (rd.Read()) topics[rd.GetInt32(0)] = rd.GetString(1);
                var encontrados = Calcular(tags, topics);
                var (nuevos, cerrados, abiertos) = Sincronizar(c, encontrados, referencia, inicio);
                var r = new JsonObject
                {
                    ["evaluado"] = Fecha.Texto(DateTime.UtcNow), ["referencia"] = Fecha.Texto(referencia), ["tags"] = tags.Count,
                    ["abiertos"] = abiertos, ["nuevos"] = nuevos, ["cerrados"] = cerrados, ["por"] = por,
                };
                Tarea(c, "ok", inicio, DateTime.UtcNow, r.ToJsonString());
                return r;
            }
            catch (Exception e) { Tarea(c, "error", inicio, DateTime.UtcNow, e.Message); throw; }
        }
    }

    static void Tarea(SqlConnection c, string resultado, DateTime inicio, DateTime? fin, string? mensaje)
    {
        using var k = Cmd(c, @"
            IF NOT EXISTS (SELECT 1 FROM operacion.tarea WHERE nombre = 'situacion')
                INSERT INTO operacion.tarea (nombre, ultimo_inicio, resultado) VALUES ('situacion', @ini, 'en_curso');
            IF @res = 'inicio'
                UPDATE operacion.tarea SET ultimo_inicio = @ini, resultado = 'en_curso', mensaje = NULL WHERE nombre = 'situacion';
            ELSE
                UPDATE operacion.tarea SET ultimo_fin = @fin, resultado = @res, mensaje = @msg,
                       ultimo_ok = CASE WHEN @res = 'ok' THEN @fin ELSE ultimo_ok END WHERE nombre = 'situacion';");
        k.Parameters.Add("@ini", SqlDbType.DateTime2).Value = inicio;
        k.Parameters.Add("@fin", SqlDbType.DateTime2).Value = (object?)fin ?? DBNull.Value;
        k.Parameters.Add("@res", SqlDbType.VarChar, 20).Value = resultado;
        k.Parameters.Add("@msg", SqlDbType.NVarChar, 2000).Value = (object?)mensaje ?? DBNull.Value;
        k.ExecuteNonQuery();
    }

    static List<TagEval> Leer(SqlConnection c)
    {
        var l = new List<TagEval>();
        using var k = Cmd(c, @"
            SELECT h.num, h.nombre, v.atributos, s.estado, cl.central
            FROM catalogo.tag_historian h
            JOIN catalogo.tag_version v ON v.num = h.num AND v.hasta IS NULL
            LEFT JOIN catalogo.salud s ON s.num = h.num
            LEFT JOIN catalogo.clasificacion cl ON cl.num = h.num
            WHERE h.estado = 'vigente' AND h.sistema = 0");
        using var rd = k.ExecuteReader();
        while (rd.Read())
        {
            var a = new Dictionary<string, string?>(StringComparer.Ordinal);
            if (JsonNode.Parse(rd.GetString(2)) is JsonObject o)
                foreach (var (key, val) in o) a[key] = val is JsonValue jv && jv.TryGetValue<string>(out var s) ? s : val?.ToJsonString();
            l.Add(new TagEval(rd.GetInt32(0), rd.GetString(1), a, rd.IsDBNull(3) ? null : rd.GetString(3), rd.IsDBNull(4) ? null : rd.GetString(4)));
        }
        return l;
    }

    static string? At(TagEval t, string k) => t.A.TryGetValue(k, out var v) ? v : null;
    static int? Int(string? s) => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;
    static double? Num(string? s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : null;

    /* Aplica las reglas. Devuelve (num, regla) → detalle. */
    static Dictionary<(int, string), string?> Calcular(List<TagEval> tags, Dictionary<int, string> topics)
    {
        var r = new Dictionary<(int, string), string?>();
        string TopicDe(TagEval t) => Int(At(t, "TopicKey")) is int k && topics.TryGetValue(k, out var n) ? n : "";

        // Topics completos sin datos válidos: todos sus tags revisados (sin contar los excluidos) están mal.
        var topicMuerto = new HashSet<int>();
        foreach (var g in tags.Where(t => t.Salud != null && t.Salud != "excluido" && Int(At(t, "TopicKey")) != null).GroupBy(t => Int(At(t, "TopicKey"))!.Value))
            if (g.All(t => SaludMala.Contains(t.Salud!))) topicMuerto.Add(g.Key);

        // Direcciones repetidas: misma IOServer + topic + ítem en más de un tag vigente.
        var porDireccion = tags.Where(t => !string.IsNullOrWhiteSpace(At(t, "ItemName")))
            .GroupBy(t => $"{At(t, "IOServerKey")}|{At(t, "TopicKey")}|{At(t, "ItemName")}")
            .Where(g => g.Count() > 1).ToList();
        foreach (var g in porDireccion)
            foreach (var t in g)
            {
                var otros = g.Where(x => x.Num != t.Num).Select(x => x.Nombre).OrderBy(x => x, StringComparer.Ordinal).ToList();
                r[(t.Num, "direccion_repetida")] = $"Ítem {At(t, "ItemName")} · también lo lee {string.Join(", ", otros.Take(3))}{(otros.Count > 3 ? $" y {otros.Count - 3} más" : "")}";
            }

        foreach (var t in tags)
        {
            var topic = TopicDe(t);
            var tipo = Int(At(t, "TagType"));
            // Datos: si todo el topic está sin datos, el tag cuenta ahí y no también como calidad mala o sin actualizar.
            if (Int(At(t, "TopicKey")) is int tk && topicMuerto.Contains(tk)) r[(t.Num, "topic_sin_datos")] = $"Topic {topic}";
            else if (t.Salud is "sin_dato" or "calidad_mala" or "sin_actualizar") r[(t.Num, t.Salud)] = topic == "" ? null : $"Topic {topic}";

            if (tipo == 1)
            {
                if (Num(At(t, "MinEU")) == 0 && Num(At(t, "MaxEU")) == 1) r[(t.Num, "rango_0_1")] = "MinEU 0 · MaxEU 1";
                var u = (At(t, "Unit") ?? "").Trim();
                if (u == "" || u.Equals("None", StringComparison.OrdinalIgnoreCase)) r[(t.Num, "unidad")] = u == "" ? "Sin unidad" : "Unidad «None»";
                else if (u is "t/h" or "units/s") r[(t.Num, "unidad")] = $"Unidad «{u}»";
            }
            if (topic != "" && RxOld.IsMatch(topic)) r[(t.Num, "topic_old")] = $"Topic {topic}";
            if (RxPrueba.IsMatch(t.Nombre) || string.Equals(t.Central, "TEST", StringComparison.OrdinalIgnoreCase)) r[(t.Num, "prueba")] = null;
            var desc = At(t, "Description");
            if (string.IsNullOrWhiteSpace(desc)) r[(t.Num, "descripcion_vacia")] = null;
            else if (desc.Contains('�')) r[(t.Num, "descripcion_danada")] = desc.Length > 120 ? desc[..120] + "…" : desc;
            if (RxSimbolos.IsMatch(t.Nombre)) r[(t.Num, "nombre_simbolos")] = null;
            if (t.Nombre.Length > 256) r[(t.Num, "nombre_largo")] = $"{t.Nombre.Length} caracteres";
        }
        return r;
    }

    /* Abre los hallazgos nuevos, cierra los que ya no se cumplen y marca como vistos los que siguen. */
    static (int nuevos, int cerrados, int abiertos) Sincronizar(SqlConnection c, Dictionary<(int, string), string?> encontrados, DateTime referencia, DateTime ahora)
    {
        using var t = c.BeginTransaction();
        var actuales = new Dictionary<(int, string), (long id, string? detalle)>();
        using (var k = Cmd(c, "SELECT id, num, regla, detalle FROM catalogo.hallazgo WITH (UPDLOCK) WHERE cerrado IS NULL", t))
        using (var rd = k.ExecuteReader())
            while (rd.Read()) actuales[(rd.GetInt32(1), rd.GetString(2))] = (rd.GetInt64(0), rd.IsDBNull(3) ? null : rd.GetString(3));

        var cerrar = actuales.Where(x => !encontrados.ContainsKey(x.Key)).Select(x => x.Value.id).ToList();
        foreach (var lote in cerrar.Chunk(1000))
        {
            using var k = Cmd(c, $"UPDATE catalogo.hallazgo SET cerrado = @ref WHERE id IN ({string.Join(",", lote)})", t);
            k.Parameters.Add("@ref", SqlDbType.DateTime2).Value = referencia;
            k.ExecuteNonQuery();
        }
        foreach (var (clave, valor) in encontrados)
            if (actuales.TryGetValue(clave, out var a) && a.detalle != valor)
            {
                using var k = Cmd(c, "UPDATE catalogo.hallazgo SET detalle = @d WHERE id = @id", t);
                k.Parameters.Add("@d", SqlDbType.NVarChar, 400).Value = (object?)Corto(valor) ?? DBNull.Value;
                k.Parameters.Add("@id", SqlDbType.BigInt).Value = a.id;
                k.ExecuteNonQuery();
            }

        var tabla = new DataTable();
        tabla.Columns.Add("num", typeof(int)); tabla.Columns.Add("regla", typeof(string)); tabla.Columns.Add("abierto", typeof(DateTime));
        tabla.Columns.Add("cerrado", typeof(DateTime)); tabla.Columns.Add("visto", typeof(DateTime)); tabla.Columns.Add("detalle", typeof(string));
        foreach (var (clave, valor) in encontrados)
            if (!actuales.ContainsKey(clave)) tabla.Rows.Add(clave.Item1, clave.Item2, referencia, DBNull.Value, ahora, (object?)Corto(valor) ?? DBNull.Value);
        if (tabla.Rows.Count > 0)
        {
            using var bc = new SqlBulkCopy(c, SqlBulkCopyOptions.Default, t) { DestinationTableName = "catalogo.hallazgo", BulkCopyTimeout = 120 };
            foreach (DataColumn col in tabla.Columns) bc.ColumnMappings.Add(col.ColumnName, col.ColumnName);
            bc.WriteToServer(tabla);
        }
        using (var k = Cmd(c, "UPDATE catalogo.hallazgo SET visto = @ahora WHERE cerrado IS NULL", t))
        {
            k.Parameters.Add("@ahora", SqlDbType.DateTime2).Value = ahora;
            k.ExecuteNonQuery();
        }
        t.Commit();
        return (tabla.Rows.Count, cerrar.Count, encontrados.Count);
    }
    static string? Corto(string? s) => s == null ? null : s.Length > 400 ? s[..399] + "…" : s;

    /* ---------------- Lecturas para la página ---------------- */

    static JsonArray ReglasJson() => new(Reglas.Select(r => (JsonNode)new JsonObject
    { ["codigo"] = r.Codigo, ["grupo"] = r.Grupo, ["gravedad"] = r.Gravedad, ["titulo"] = r.Titulo, ["explicacion"] = r.Explicacion }).ToArray());

    public JsonObject Resumen()
    {
        using var c = Abrir();
        var o = new JsonObject();
        using (var k = Cmd(c, "SELECT ultimo_ok, mensaje, resultado FROM operacion.tarea WHERE nombre = 'situacion'"))
        using (var rd = k.ExecuteReader())
            if (rd.Read())
            {
                o["evaluado"] = rd.IsDBNull(0) ? null : Fecha.Texto(rd.GetDateTime(0));
                o["evaluacion"] = !rd.IsDBNull(1) && rd.GetString(1).StartsWith('{') ? JsonNode.Parse(rd.GetString(1)) : null;
                o["resultado"] = rd.GetString(2);
            }
        // Últimas revisiones correctas de configuración y de salud.
        using (var k = Cmd(c, "SELECT tarea, MAX(fin) FROM ingesta.corrida WHERE resultado = 'ok' GROUP BY tarea"))
        using (var rd = k.ExecuteReader())
        {
            var rv = new JsonObject();
            while (rd.Read()) rv[rd.GetString(0)] = rd.IsDBNull(1) ? null : Fecha.Texto(rd.GetDateTime(1));
            o["revisiones"] = rv;
        }

        // Hallazgos abiertos por regla y central. Los nuevos: abiertos en los últimos 7 días, después de la primera evaluación.
        var porRegla = Reglas.ToDictionary(r => r.Codigo, _ => (n: 0, nuevos: 0));
        var centrales = new SortedDictionary<string, Dictionary<string, int>>(StringComparer.Ordinal);
        using (var k = Cmd(c, @"
            DECLARE @base datetime2(3) = (SELECT MIN(abierto) FROM catalogo.hallazgo);
            SELECT x.regla, ISNULL(cl.central, '') AS central, COUNT(*) AS n,
                   SUM(CASE WHEN x.abierto > @base AND x.abierto >= DATEADD(day, -7, SYSUTCDATETIME()) THEN 1 ELSE 0 END) AS nuevos
            FROM catalogo.hallazgo x LEFT JOIN catalogo.clasificacion cl ON cl.num = x.num
            WHERE x.cerrado IS NULL GROUP BY x.regla, ISNULL(cl.central, '')"))
        using (var rd = k.ExecuteReader())
            while (rd.Read())
            {
                var regla = rd.GetString(0); if (!PorCodigo.TryGetValue(regla, out var def)) continue;
                var n = rd.GetInt32(2); var nu = rd.GetInt32(3);
                var p = porRegla[regla]; porRegla[regla] = (p.n + n, p.nuevos + nu);
                var cen = rd.GetString(1);
                if (!centrales.TryGetValue(cen, out var d)) centrales[cen] = d = Gravedades.ToDictionary(g => g, _ => 0);
                d[def.Gravedad] += n;
            }
        o["reglas"] = new JsonArray(Reglas.Select(r => (JsonNode)new JsonObject
        {
            ["codigo"] = r.Codigo, ["grupo"] = r.Grupo, ["gravedad"] = r.Gravedad, ["titulo"] = r.Titulo, ["explicacion"] = r.Explicacion,
            ["cantidad"] = porRegla[r.Codigo].n, ["nuevos"] = porRegla[r.Codigo].nuevos,
        }).ToArray());
        var grav = new JsonObject(); foreach (var g in Gravedades) grav[g] = Reglas.Where(r => r.Gravedad == g).Sum(r => porRegla[r.Codigo].n);
        o["gravedad"] = grav;

        // Tags por central y cuántos tienen algún hallazgo que no sea del Taller.
        var tagsCentral = new Dictionary<string, (int tags, int afectados)>(StringComparer.Ordinal);
        int total = 0, afectados = 0;
        var reglasTaller = string.Join(",", Reglas.Where(r => r.Gravedad == "taller").Select(r => $"'{r.Codigo}'"));
        using (var k = Cmd(c, $@"
            SELECT ISNULL(cl.central, '') AS central, COUNT(*) AS tags, SUM(CASE WHEN a.num IS NOT NULL THEN 1 ELSE 0 END) AS afectados
            FROM catalogo.tag_historian h LEFT JOIN catalogo.clasificacion cl ON cl.num = h.num
            LEFT JOIN (SELECT DISTINCT num FROM catalogo.hallazgo WHERE cerrado IS NULL AND regla NOT IN ({reglasTaller})) a ON a.num = h.num
            WHERE h.estado = 'vigente' AND h.sistema = 0 GROUP BY ISNULL(cl.central, '')"))
        using (var rd = k.ExecuteReader())
            while (rd.Read()) { tagsCentral[rd.GetString(0)] = (rd.GetInt32(1), rd.GetInt32(2)); total += rd.GetInt32(1); afectados += rd.GetInt32(2); }
        o["tags"] = total; o["tagsConHallazgos"] = afectados;
        var lc = new JsonArray();
        foreach (var cen in tagsCentral.Keys.Union(centrales.Keys).OrderBy(x => x == "" ? "~" : x, StringComparer.Ordinal))
        {
            var (tg, af) = tagsCentral.TryGetValue(cen, out var v) ? v : (0, 0);
            var co = new JsonObject { ["central"] = cen == "" ? null : cen, ["tags"] = tg, ["afectados"] = af };
            foreach (var g in Gravedades) co[g] = centrales.TryGetValue(cen, out var d) ? d[g] : 0;
            lc.Add(co);
        }
        o["centrales"] = lc;

        // Salud de los datos (estado actual, sin tags Sys*).
        using (var k = Cmd(c, @"SELECT s.estado, COUNT(*) FROM catalogo.salud s JOIN catalogo.tag_historian h ON h.num = s.num
                                WHERE h.estado = 'vigente' AND h.sistema = 0 GROUP BY s.estado"))
        using (var rd = k.ExecuteReader())
        {
            var s = new JsonObject(); while (rd.Read()) s[rd.GetString(0)] = rd.GetInt32(1);
            o["salud"] = s;
        }

        // Lo que hay que ordenar en TRAZA.
        var ord = new JsonObject();
        using (var k = Cmd(c, "SELECT tipo, COUNT(*) FROM gestion.alerta WHERE estado = 'pendiente' GROUP BY tipo"))
        using (var rd = k.ExecuteReader())
        {
            int pend = 0, ren = 0;
            while (rd.Read()) { pend += rd.GetInt32(1); if (rd.GetString(0) == "posible_renombre") ren += rd.GetInt32(1); }
            ord["alertasPendientes"] = pend; ord["posiblesRenombres"] = ren;
        }
        using (var k = Cmd(c, @"SELECT COUNT(*) FROM catalogo.tag_historian h LEFT JOIN catalogo.clasificacion cl ON cl.num = h.num
                                WHERE h.estado = 'vigente' AND h.sistema = 0 AND (cl.central IS NULL OR cl.sistema IS NULL)"))
            ord["sinClasificar"] = (int)k.ExecuteScalar()!;
        o["ordenar"] = ord;
        return o;
    }

    /* Lista de hallazgos abiertos, con filtros y páginas. */
    public JsonObject Hallazgos(string? regla, string? gravedad, string? grupo, string? central, string? q, int pagina, int porPagina)
    {
        porPagina = Math.Clamp(porPagina, 10, 500); pagina = Math.Max(0, pagina);
        var gravs = gravedad?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);   // una o varias, separadas por coma
        var reglas = Reglas.Where(r => (regla == null || r.Codigo == regla) && (gravs == null || gravs.Contains(r.Gravedad)) && (grupo == null || r.Grupo == grupo))
            .Select(r => r.Codigo).ToList();
        var o = new JsonObject { ["pagina"] = pagina, ["porPagina"] = porPagina };
        if (reglas.Count == 0) { o["total"] = 0; o["hallazgos"] = new JsonArray(); return o; }
        using var c = Abrir();
        var donde = $"x.cerrado IS NULL AND x.regla IN ({string.Join(",", reglas.Select(r => $"'{r}'"))})";   // códigos de la lista fija
        if (central == "-") donde += " AND cl.central IS NULL";
        else if (!string.IsNullOrWhiteSpace(central)) donde += " AND cl.central = @central";
        if (!string.IsNullOrWhiteSpace(q)) donde += " AND (h.nombre LIKE @q OR JSON_VALUE(v.atributos, '$.Description') LIKE @q OR tp.nombre LIKE @q OR x.detalle LIKE @q)";
        var desde = $@"FROM catalogo.hallazgo x
            JOIN catalogo.tag_historian h ON h.num = x.num
            JOIN catalogo.tag t ON t.num = x.num
            LEFT JOIN catalogo.tag_version v ON v.num = x.num AND v.hasta IS NULL
            LEFT JOIN catalogo.clasificacion cl ON cl.num = x.num
            LEFT JOIN catalogo.infra_version tp ON tp.tipo = 'topic' AND tp.hasta IS NULL AND tp.clave = TRY_CAST(JSON_VALUE(v.atributos, '$.TopicKey') AS int)
            WHERE {donde}";
        void Par(SqlCommand k)
        {
            if (!string.IsNullOrWhiteSpace(central) && central != "-") k.Parameters.Add("@central", SqlDbType.VarChar, 20).Value = central;
            if (!string.IsNullOrWhiteSpace(q)) k.Parameters.Add("@q", SqlDbType.NVarChar, 300).Value = "%" + q.Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]") + "%";
        }
        using (var k = Cmd(c, "SELECT COUNT(*) " + desde)) { Par(k); o["total"] = (int)k.ExecuteScalar()!; }
        var a = new JsonArray();
        using (var k = Cmd(c, $@"SELECT t.tid, h.nombre, JSON_VALUE(v.atributos, '$.Description') AS descripcion, cl.central, tp.nombre AS topic,
                x.regla, x.abierto, x.detalle {desde}
            ORDER BY {OrdenSql}, cl.central, tp.nombre, h.nombre OFFSET {pagina * porPagina} ROWS FETCH NEXT {porPagina} ROWS ONLY"))
        {
            Par(k);
            using var rd = k.ExecuteReader();
            while (rd.Read())
            {
                var def = PorCodigo[rd.GetString(5)];
                a.Add(new JsonObject
                {
                    ["tid"] = rd.GetString(0), ["nombre"] = rd.GetString(1), ["descripcion"] = rd.IsDBNull(2) ? null : rd.GetString(2),
                    ["central"] = rd.IsDBNull(3) ? null : rd.GetString(3), ["topic"] = rd.IsDBNull(4) ? null : rd.GetString(4),
                    ["regla"] = def.Codigo, ["gravedad"] = def.Gravedad, ["titulo"] = def.Titulo,
                    ["abierto"] = Fecha.Texto(rd.GetDateTime(6)), ["detalle"] = rd.IsDBNull(7) ? null : rd.GetString(7),
                });
            }
        }
        o["hallazgos"] = a;
        return o;
    }

    /* Hallazgos abiertos de un tag (para la ficha). */
    public JsonArray? DeTag(string tid)
    {
        using var c = Abrir();
        using var k = Cmd(c, @"SELECT x.regla, x.abierto, x.detalle FROM catalogo.tag t JOIN catalogo.hallazgo x ON x.num = t.num
                               WHERE t.tid = @tid AND x.cerrado IS NULL");
        k.Parameters.Add("@tid", SqlDbType.VarChar, 12).Value = tid;
        var a = new JsonArray();
        using var rd = k.ExecuteReader();
        while (rd.Read())
        {
            if (!PorCodigo.TryGetValue(rd.GetString(0), out var def)) continue;
            a.Add(new JsonObject
            {
                ["regla"] = def.Codigo, ["gravedad"] = def.Gravedad, ["titulo"] = def.Titulo, ["explicacion"] = def.Explicacion,
                ["abierto"] = Fecha.Texto(rd.GetDateTime(1)), ["detalle"] = rd.IsDBNull(2) ? null : rd.GetString(2),
            });
        }
        var orden = Reglas.Select(r => r.Codigo).ToList();
        return new JsonArray(a.OrderBy(x => Array.IndexOf(Gravedades, (string)x!["gravedad"]!) * 100 + orden.IndexOf((string)x!["regla"]!)).Select(x => x!.DeepClone()).ToArray());
    }

    public static JsonArray ListaReglas() => ReglasJson();

    /* Búsqueda del portal (Ctrl+K): cada palabra debe aparecer en el nombre, la descripción, el TG-, el topic o la central, en cualquier orden. */
    public JsonObject Buscar(string q, int max)
    {
        var palabras = q.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Take(6).ToList();
        var o = new JsonObject();
        if (palabras.Count == 0) { o["total"] = 0; o["tags"] = new JsonArray(); return o; }
        using var c = Abrir();
        var donde = string.Join(" AND ", palabras.Select((_, i) => $"b.texto LIKE @p{i}"));
        var sql = $@"
            WITH b AS (
              SELECT t.tid, h.nombre, JSON_VALUE(v.atributos, '$.Description') AS descripcion, cl.central, s.estado AS salud, tp.nombre AS topic, h.estado,
                     -- Sin distinguir mayúsculas ni tildes (las columnas de IDs usan intercalación binaria).
                     CONCAT(h.nombre COLLATE Modern_Spanish_CI_AI, ' ', JSON_VALUE(v.atributos, '$.Description') COLLATE Modern_Spanish_CI_AI, ' ',
                            t.tid COLLATE Modern_Spanish_CI_AI, ' ', tp.nombre COLLATE Modern_Spanish_CI_AI, ' ', cl.central COLLATE Modern_Spanish_CI_AI) COLLATE Modern_Spanish_CI_AI AS texto
              FROM catalogo.tag t JOIN catalogo.tag_historian h ON h.num = t.num
              LEFT JOIN catalogo.tag_version v ON v.num = t.num AND v.hasta IS NULL
              LEFT JOIN catalogo.clasificacion cl ON cl.num = t.num
              LEFT JOIN catalogo.salud s ON s.num = t.num
              LEFT JOIN catalogo.infra_version tp ON tp.tipo = 'topic' AND tp.hasta IS NULL AND tp.clave = TRY_CAST(JSON_VALUE(v.atributos, '$.TopicKey') AS int)
              WHERE h.estado = 'vigente')
            SELECT COUNT(*) OVER () AS total, b.tid, b.nombre, b.descripcion, b.central, b.salud, b.topic FROM b WHERE {donde}
            ORDER BY CASE WHEN b.nombre COLLATE Modern_Spanish_CI_AI LIKE @p0 THEN 0 ELSE 1 END, LEN(b.nombre), b.nombre
            OFFSET 0 ROWS FETCH NEXT {Math.Clamp(max, 1, 50)} ROWS ONLY";
        using var k = Cmd(c, sql);
        for (var i = 0; i < palabras.Count; i++)
            k.Parameters.Add($"@p{i}", SqlDbType.NVarChar, 200).Value = "%" + palabras[i].Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]") + "%";
        var a = new JsonArray(); var total = 0;
        using (var rd = k.ExecuteReader())
            while (rd.Read())
            {
                total = rd.GetInt32(0);
                a.Add(new JsonObject
                {
                    ["tid"] = rd.GetString(1), ["nombre"] = rd.GetString(2), ["descripcion"] = rd.IsDBNull(3) ? null : rd.GetString(3),
                    ["central"] = rd.IsDBNull(4) ? null : rd.GetString(4), ["salud"] = rd.IsDBNull(5) ? null : rd.GetString(5), ["topic"] = rd.IsDBNull(6) ? null : rd.GetString(6),
                });
            }
        o["total"] = total; o["tags"] = a;
        return o;
    }

    /* Camino del dato según el catálogo: nodo IDAS (IODriver) → IOServer → topic → ítem. Base de la Arquitectura (T3). */
    public JsonObject? Origen(string tid)
    {
        using var c = Abrir();
        string? topicKey, ioKey, item;
        using (var k = Cmd(c, @"SELECT JSON_VALUE(v.atributos, '$.TopicKey'), JSON_VALUE(v.atributos, '$.IOServerKey'), JSON_VALUE(v.atributos, '$.ItemName')
                                FROM catalogo.tag t JOIN catalogo.tag_version v ON v.num = t.num AND v.hasta IS NULL WHERE t.tid = @tid"))
        {
            k.Parameters.Add("@tid", SqlDbType.VarChar, 12).Value = tid;
            using var rd = k.ExecuteReader();
            if (!rd.Read()) return null;
            topicKey = rd.IsDBNull(0) ? null : rd.GetString(0); ioKey = rd.IsDBNull(1) ? null : rd.GetString(1); item = rd.IsDBNull(2) ? null : rd.GetString(2);
        }
        (string nombre, JsonObject a)? Infra(string tipo, string? clave)
        {
            if (Int(clave) is not int n) return null;
            using var k = Cmd(c, "SELECT nombre, atributos FROM catalogo.infra_version WHERE tipo = @t AND clave = @c AND hasta IS NULL");
            k.Parameters.Add("@t", SqlDbType.VarChar, 20).Value = tipo; k.Parameters.Add("@c", SqlDbType.Int).Value = n;
            using var rd = k.ExecuteReader();
            return rd.Read() ? (rd.GetString(0), JsonNode.Parse(rd.GetString(1)) as JsonObject ?? new JsonObject()) : null;
        }
        string? S(JsonObject? o, string k) => o?[k] is JsonValue v && v.TryGetValue<string>(out var s) && s != "" ? s : null;
        var topic = Infra("topic", topicKey);
        var io = Infra("ioserver", ioKey ?? S(topic?.a, "IOServerKey"));
        var drv = Infra("iodriver", S(io?.a, "IODriverKey"));
        return new JsonObject
        {
            ["idas"] = drv == null ? null : new JsonObject { ["nombre"] = drv.Value.nombre, ["equipo"] = S(drv.Value.a, "ComputerName") },
            ["ioserver"] = io == null ? null : new JsonObject { ["nombre"] = io.Value.nombre, ["aplicacion"] = S(io.Value.a, "ApplicationName"), ["equipo"] = S(io.Value.a, "ComputerName") },
            ["topic"] = topic?.nombre, ["item"] = item,
        };
    }
}
