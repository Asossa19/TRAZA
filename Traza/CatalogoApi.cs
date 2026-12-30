// Gestor de Tags · etapa 2 · lecturas y acciones del catálogo vivo para la página /catalogo (solo administradores).
// Nada de esto consulta HISTORIAN03: todo sale de la base del Gestor. La revisión diaria es la única que lee el Historian.
using System.Data;
using System.Text.Json.Nodes;
using Microsoft.Data.SqlClient;

public sealed class CatalogoDatos(string cs)
{
    SqlConnection Abrir() { var c = new SqlConnection(cs); c.Open(); return c; }
    static JsonNode? F(SqlDataReader rd, int i) => rd.IsDBNull(i) ? null : rd.GetValue(i) switch
    {
        DateTime d => JsonValue.Create(Fecha.Texto(d)), string s => JsonValue.Create(s), int n => JsonValue.Create(n), long n => JsonValue.Create(n),
        bool b => JsonValue.Create(b), Guid g => JsonValue.Create(g.ToString("D")), var o => JsonValue.Create(o.ToString()),
    };
    static JsonObject Fila(SqlDataReader rd)
    {
        var o = new JsonObject();
        for (var i = 0; i < rd.FieldCount; i++)
        {
            var n = rd.GetName(i);
            // Columnas con JSON guardado (atributos, cambios, detalle, resumen) se entregan como objeto, no como texto.
            if (n is "atributos" or "cambios" or "detalle" or "resumen" && !rd.IsDBNull(i) && rd.GetString(i).TrimStart() is ['{' or '[', ..] json) o[n] = JsonNode.Parse(json);
            else o[n] = F(rd, i);
        }
        return o;
    }
    static JsonArray Filas(SqlCommand k) { var a = new JsonArray(); using var rd = k.ExecuteReader(); while (rd.Read()) a.Add(Fila(rd)); return a; }
    static string Like(string q) => "%" + q.Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]") + "%";

    /* Grupo de cada consulta para la medición de carga (26-11-2026). La misma regla, en SQL, clasifica las filas anteriores a v10. */
    public static string TipoDe(string origen, string plantilla) =>
        plantilla == "salud_historian" ? "sondeo"
        : origen.StartsWith("réplica", StringComparison.Ordinal) ? "replica"
        : origen.StartsWith("gráfica: cola", StringComparison.Ordinal) || origen.StartsWith("cola", StringComparison.Ordinal) ? "cola"
        : origen.StartsWith("gráfica", StringComparison.Ordinal) ? "grafica"
        : origen.StartsWith("tiempo real", StringComparison.Ordinal) ? "vivo"
        : origen.StartsWith("salud", StringComparison.Ordinal) ? "salud"
        : origen.Contains("seguimiento", StringComparison.Ordinal) ? "copia"
        : "revision";
    public const string TipoSql = @"ISNULL(tipo, CASE WHEN plantilla = 'salud_historian' THEN 'sondeo' WHEN origen LIKE N'réplica%' THEN 'replica' WHEN origen LIKE N'gráfica: cola%' OR origen LIKE N'cola%' THEN 'cola'
        WHEN origen LIKE N'gráfica%' THEN 'grafica' WHEN origen LIKE N'tiempo real%' THEN 'vivo' WHEN origen LIKE N'salud%' THEN 'salud'
        WHEN origen LIKE N'%seguimiento%' THEN 'copia' ELSE 'revision' END)";

    /* Bitácora de cada consulta a HISTORIAN03 (la llama el gobernador). */
    public void RegistrarConsulta(RegistroConsulta r)
    {
        using var c = Abrir();
        using var k = new SqlCommand(@"INSERT INTO operacion.consulta (inicio, duracion_ms, plantilla, origen, detalle, filas, resultado, error, tags, horas_tag, espera_ms, tipo)
            VALUES (@i, @d, @p, @o, @de, @f, @r, @e, @t, @h, @w, @ti)", c);
        k.Parameters.Add("@t", SqlDbType.Int).Value = (object?)r.Tags ?? DBNull.Value;
        k.Parameters.Add("@h", SqlDbType.Decimal).Value = r.HorasTag is { } h ? Math.Round((decimal)h, 3) : DBNull.Value;
        k.Parameters["@h"].Precision = 12; k.Parameters["@h"].Scale = 3;
        k.Parameters.Add("@w", SqlDbType.Int).Value = (object?)r.EsperaMs ?? DBNull.Value;
        k.Parameters.Add("@ti", SqlDbType.VarChar, 20).Value = r.Tipo ?? TipoDe(r.Origen, r.Plantilla);
        k.Parameters.Add("@i", SqlDbType.DateTime2).Value = r.Inicio; k.Parameters.Add("@d", SqlDbType.Int).Value = r.DuracionMs;
        k.Parameters.Add("@p", SqlDbType.VarChar, 60).Value = r.Plantilla; k.Parameters.Add("@o", SqlDbType.NVarChar, 100).Value = r.Origen;
        k.Parameters.Add("@de", SqlDbType.NVarChar, 400).Value = (object?)r.Detalle ?? DBNull.Value; k.Parameters.Add("@f", SqlDbType.Int).Value = (object?)r.Filas ?? DBNull.Value;
        k.Parameters.Add("@r", SqlDbType.VarChar, 20).Value = r.Resultado;
        k.Parameters.Add("@e", SqlDbType.NVarChar, 1000).Value = r.Error == null ? DBNull.Value : r.Error.Length > 1000 ? r.Error[..1000] : r.Error;
        k.ExecuteNonQuery();
    }

    public JsonObject Estado(RevisionCatalogo rev, RevisionSalud salud, Gobernador gob, HistorianCfg cfg)
    {
        using var c = Abrir();
        var o = new JsonObject
        {
            ["historian"] = new JsonObject
            {
                ["origen"] = gob.Origen, ["activo"] = cfg.Activo, ["simulado"] = gob.Simulado, ["lento"] = gob.Lento,
                ["pausaHasta"] = gob.PausaHasta is { } p ? Fecha.Texto(p) : null, ["revisionEnCurso"] = rev.EnCurso, ["saludEnCurso"] = salud.EnCurso,
                ["revisarCadaMin"] = cfg.RevisarCadaMin, ["plazoHoras"] = cfg.SaludPlazoHoras,
            },
        };
        foreach (var (clave, tarea) in new[] { ("tarea", RevisionCatalogo.Tarea), ("tareaSalud", RevisionSalud.Tarea), ("tareaSeguimiento", Seguimiento.Tarea) })
            using (var k = new SqlCommand("SELECT nombre, ultimo_inicio, ultimo_fin, ultimo_ok, resultado, mensaje FROM operacion.tarea WHERE nombre = @n", c))
            { k.Parameters.Add("@n", SqlDbType.VarChar, 40).Value = tarea; var a = Filas(k); o[clave] = a.Count > 0 ? a[0]!.DeepClone() : null; }
        using (var k = new SqlCommand("SELECT TOP 1 id, inicio, fin, resultado, linea_base, origen, por, resumen, mensaje FROM ingesta.corrida ORDER BY id DESC", c))
        { var a = Filas(k); o["ultimaCorrida"] = a.Count > 0 ? a[0]!.DeepClone() : null; }
        var t = new JsonObject();
        using (var k = new SqlCommand(@"SELECT estado, COUNT(*) FROM catalogo.tag_historian GROUP BY estado
            UNION ALL SELECT 'sistema', COUNT(*) FROM catalogo.tag_historian WHERE sistema = 1 AND estado = 'vigente'
            UNION ALL SELECT 'sin_revisar', COUNT(*) FROM catalogo.tag g WHERE NOT EXISTS (SELECT 1 FROM catalogo.tag_historian h WHERE h.num = g.num)
            UNION ALL SELECT 'alertas_pendientes', COUNT(*) FROM gestion.alerta WHERE estado = 'pendiente'
            UNION ALL SELECT 'clasif_' + origen, COUNT(*) FROM catalogo.clasificacion GROUP BY origen
            UNION ALL SELECT 'clasif_incompleta', COUNT(*) FROM catalogo.clasificacion c JOIN catalogo.tag_historian h ON h.num = c.num
                WHERE h.estado = 'vigente' AND h.sistema = 0 AND (c.central IS NULL OR c.unidad IS NULL OR c.sistema IS NULL)
            UNION ALL SELECT 'salud_' + estado, COUNT(*) FROM catalogo.salud GROUP BY estado
            UNION ALL SELECT 'excepciones', COUNT(*) FROM catalogo.excepcion_salud
            UNION ALL SELECT 'alertas_normalizadas', COUNT(*) FROM gestion.alerta WHERE estado = 'pendiente' AND normalizada IS NOT NULL
            UNION ALL SELECT 'seguimiento', COUNT(*) FROM series.seguimiento
            UNION ALL SELECT 'pedidos_pendientes', COUNT(*) FROM series.pedido WHERE estado IN ('pendiente', 'en_proceso')", c))
        using (var rd = k.ExecuteReader()) while (rd.Read()) t[rd.GetString(0)] = rd.GetInt32(1);
        o["totales"] = t;
        return o;
    }

    public JsonArray Alertas(string estado, int limite, int[]? corridas = null)
    {
        using var c = Abrir();
        // 30-12-2026: con «corridas» (enlace del modal de novedades) se muestran las alertas de esas lecturas, pendientes o revisadas.
        var donde = new List<string>();
        if (estado != "todas") donde.Add("estado = @e");
        if (corridas is { Length: > 0 }) donde.Add($"corrida IN ({string.Join(",", corridas)})");
        using var k = new SqlCommand($@"SELECT TOP (@n) id, creada, corrida, tipo, grupo, titulo, cantidad, detalle, estado, revisada_por, revisada_en, comentario, normalizada
            FROM gestion.alerta {(donde.Count > 0 ? "WHERE " + string.Join(" AND ", donde) : "")} ORDER BY id DESC", c);
        k.Parameters.Add("@n", SqlDbType.Int).Value = Math.Clamp(limite, 1, 1000); k.Parameters.Add("@e", SqlDbType.VarChar, 20).Value = estado;
        return Filas(k);
    }

    /* Marca alertas como revisadas, con comentario obligatorio. Devuelve cuántas cambió. */
    public int Revisar(IEnumerable<long> ids, string comentario, string por)
    {
        using var c = Abrir(); using var t = c.BeginTransaction(); var n = 0;
        using (var k = new SqlCommand("UPDATE gestion.alerta SET estado = 'revisada', revisada_por = @p, revisada_en = SYSUTCDATETIME(), comentario = @c WHERE id = @id AND estado = 'pendiente'", c, t))
        {
            k.Parameters.Add("@p", SqlDbType.NVarChar, 200).Value = por; k.Parameters.Add("@c", SqlDbType.NVarChar, 2000).Value = comentario;
            var pid = k.Parameters.Add("@id", SqlDbType.BigInt);
            foreach (var id in ids.Distinct().Take(1000)) { pid.Value = id; n += k.ExecuteNonQuery(); }
        }
        t.Commit(); return n;
    }

    const string ConsultaTags = @"
        FROM catalogo.tag g
        JOIN catalogo.tag_historian h ON h.num = g.num
        LEFT JOIN catalogo.clasificacion c ON c.num = g.num
        LEFT JOIN catalogo.salud s ON s.num = g.num
        LEFT JOIN catalogo.excepcion_salud e ON e.num = g.num
        OUTER APPLY (SELECT TOP 1 x.atributos, x.desde FROM catalogo.tag_version x WHERE x.num = g.num
                     ORDER BY CASE WHEN x.hasta IS NULL THEN 0 ELSE 1 END, x.desde DESC, x.id DESC) v";

    public JsonObject Tags(string? q, string? central, string? estado, string? clasif, string? salud, string? topic, int pagina, int porPagina)
    {
        using var c = Abrir();
        var donde = new List<string>();
        if (!string.IsNullOrWhiteSpace(q)) donde.Add("(h.nombre LIKE @q OR g.tid = @qt OR JSON_VALUE(v.atributos, '$.Description') LIKE @q)");
        if (!string.IsNullOrWhiteSpace(central)) donde.Add("c.central = @central");
        if (!string.IsNullOrWhiteSpace(estado)) donde.Add("h.estado = @estado");
        if (clasif == "incompleta") donde.Add("h.sistema = 0 AND (c.num IS NULL OR c.central IS NULL OR c.unidad IS NULL OR c.sistema IS NULL)");
        else if (!string.IsNullOrWhiteSpace(clasif)) donde.Add("c.origen = @clasif");
        if (salud == "problema") donde.Add("s.estado IN ('calidad_mala', 'sin_actualizar', 'sin_dato')");
        else if (salud == "excepcion") donde.Add("e.num IS NOT NULL");
        else if (!string.IsNullOrWhiteSpace(salud)) donde.Add("s.estado = @salud");
        if (int.TryParse(topic, out _)) donde.Add("JSON_VALUE(v.atributos, '$.TopicKey') = @topic");
        using var k = new SqlCommand($@"SELECT g.tid, g.col AS ficha, h.nombre, h.estado, h.sistema AS es_sistema, h.alta, h.baja,
                c.central, c.unidad, c.sistema, c.origen AS clasificacion, s.estado AS salud, s.texto AS salud_texto, s.ultimo_valor, e.modo AS excepcion,
                JSON_VALUE(v.atributos, '$.Description') AS descripcion, JSON_VALUE(v.atributos, '$.Unit') AS unidad_ing, v.desde AS version_desde,
                COUNT(*) OVER () AS total
            {ConsultaTags} {(donde.Count > 0 ? "WHERE " + string.Join(" AND ", donde) : "")}
            ORDER BY g.num OFFSET @off ROWS FETCH NEXT @n ROWS ONLY", c) { CommandTimeout = 60 };
        k.Parameters.Add("@q", SqlDbType.NVarChar, 300).Value = Like(q?.Trim() ?? "");
        k.Parameters.Add("@qt", SqlDbType.VarChar, 12).Value = (q?.Trim().ToUpperInvariant() ?? "") is { Length: <= 12 } s ? s : "";
        k.Parameters.Add("@central", SqlDbType.VarChar, 20).Value = central ?? "";
        k.Parameters.Add("@estado", SqlDbType.VarChar, 20).Value = estado ?? "";
        k.Parameters.Add("@clasif", SqlDbType.VarChar, 20).Value = clasif ?? "";
        k.Parameters.Add("@salud", SqlDbType.VarChar, 20).Value = salud ?? "";
        k.Parameters.Add("@topic", SqlDbType.NVarChar, 20).Value = topic ?? "";
        porPagina = Math.Clamp(porPagina, 10, 500);
        k.Parameters.Add("@off", SqlDbType.Int).Value = Math.Max(0, pagina) * porPagina; k.Parameters.Add("@n", SqlDbType.Int).Value = porPagina;
        var filas = Filas(k);
        var total = filas.Count > 0 ? filas[0]!["total"]!.GetValue<int>() : 0;
        foreach (var f in filas) f!.AsObject().Remove("total");
        return new JsonObject { ["total"] = total, ["pagina"] = pagina, ["porPagina"] = porPagina, ["tags"] = filas };
    }

    public JsonObject? Tag(string tid)
    {
        using var c = Abrir();
        JsonObject o;
        using (var k = new SqlCommand(@"SELECT g.num, g.tid, g.col AS ficha_coleccion, g.doc AS ficha_id, g.asignado, h.nombre, h.estado, h.sistema AS es_sistema, h.origen,
                h.alta, h.baja, h.ww_tag_key, h.tag_id, h.fusionado_en, h.nota,
                c.central, c.unidad, c.sistema, c.equipo, c.origen AS clasificacion, c.regla, c.actualizado AS clasificacion_fecha, c.por AS clasificacion_por,
                s.estado AS salud, s.desde AS salud_desde, s.ultimo_valor, s.texto AS salud_texto, s.regla AS salud_regla, s.revisado AS salud_revisado,
                s.quality, s.quality_detail, s.opc_quality,
                e.modo AS excepcion, e.plazo_horas AS excepcion_plazo, e.motivo AS excepcion_motivo, e.por AS excepcion_por, e.fecha AS excepcion_fecha,
                CAST(CASE WHEN EXISTS (SELECT 1 FROM series.seguimiento q WHERE q.num = g.num) THEN 1 ELSE 0 END AS bit) AS en_seguimiento,
                TRY_CAST(JSON_VALUE((SELECT TOP 1 x.atributos FROM catalogo.tag_version x WHERE x.num = g.num ORDER BY CASE WHEN x.hasta IS NULL THEN 0 ELSE 1 END, x.desde DESC), '$.TagType') AS int) AS tag_type
            FROM catalogo.tag g LEFT JOIN catalogo.tag_historian h ON h.num = g.num LEFT JOIN catalogo.clasificacion c ON c.num = g.num
            LEFT JOIN catalogo.salud s ON s.num = g.num LEFT JOIN catalogo.excepcion_salud e ON e.num = g.num WHERE g.tid = @t", c))
        {
            k.Parameters.Add("@t", SqlDbType.VarChar, 12).Value = tid;
            var a = Filas(k); if (a.Count == 0) return null; o = a[0]!.AsObject(); a.RemoveAt(0);
        }
        var num = o["num"]!.GetValue<int>();
        using (var k = new SqlCommand("SELECT id, desde, hasta, corrida, origen, nombre, atributos, cambios FROM catalogo.tag_version WHERE num = @n ORDER BY desde DESC, id DESC", c))
        { k.Parameters.Add("@n", SqlDbType.Int).Value = num; o["versiones"] = Filas(k); }
        using (var k = new SqlCommand(@"SELECT TOP 50 a.id, a.creada, a.tipo, a.titulo, a.estado FROM gestion.alerta a
            WHERE EXISTS (SELECT 1 FROM OPENJSON(a.detalle, '$.items') WITH (tid varchar(12) '$.tid') i WHERE i.tid = @t) ORDER BY a.id DESC", c))
        { k.Parameters.Add("@t", SqlDbType.VarChar, 12).Value = tid; o["alertas"] = Filas(k); }
        return o;
    }

    /* Listas de clasificación: las mismas de la página (colección p3_valores). */
    public JsonObject Listas()
    {
        using var c = Abrir();
        using var k = new SqlCommand(@"SELECT JSON_VALUE(data, '$.field') AS campo, JSON_VALUE(data, '$.code') AS codigo, JSON_VALUE(data, '$.desc') AS descripcion
            FROM gestion.docs WHERE col = 'p3_valores' ORDER BY JSON_VALUE(data, '$.field'), TRY_CAST(JSON_VALUE(data, '$.ord') AS int), JSON_VALUE(data, '$.code')", c);
        var o = new JsonObject();
        using var rd = k.ExecuteReader();
        while (rd.Read())
        {
            if (rd.IsDBNull(0) || rd.IsDBNull(1)) continue;
            if (o[rd.GetString(0)] is not JsonArray a) o[rd.GetString(0)] = a = new JsonArray();
            a.Add(new JsonObject { ["codigo"] = rd.GetString(1), ["descripcion"] = rd.IsDBNull(2) ? null : rd.GetString(2) });
        }
        return o;
    }

    /* Corrección manual: manda sobre la ficha y la deducción automática, y las revisiones siguientes la respetan. */
    public string? Clasificar(string tid, string? central, string? unidad, string? sistema, string? equipo, string por)
    {
        var l = Listas();
        string? Validar(string campo, string? v)
        {
            if (string.IsNullOrWhiteSpace(v)) return null;
            return (l[campo] as JsonArray)?.Any(x => (string?)x!["codigo"] == v) == true ? null : $"'{v}' no está en la lista de {campo.ToLowerInvariant()}.";
        }
        var error = Validar("CENTRAL", central) ?? Validar("UNIDAD", unidad) ?? Validar("SISTEMA", sistema);
        if (error != null) return error;
        using var c = Abrir();
        using var k = new SqlCommand(@"DECLARE @n int = (SELECT num FROM catalogo.tag WHERE tid = @t);
            IF @n IS NULL BEGIN SELECT 0; RETURN; END
            UPDATE catalogo.clasificacion SET central = @c, unidad = @u, sistema = @s, equipo = @q, origen = 'manual', regla = N'corrección manual', actualizado = SYSUTCDATETIME(), por = @p WHERE num = @n;
            IF @@ROWCOUNT = 0 INSERT INTO catalogo.clasificacion (num, central, unidad, sistema, equipo, origen, regla, actualizado, por)
                VALUES (@n, @c, @u, @s, @q, 'manual', N'corrección manual', SYSUTCDATETIME(), @p);
            SELECT 1;", c);
        k.Parameters.Add("@t", SqlDbType.VarChar, 12).Value = tid;
        k.Parameters.Add("@c", SqlDbType.VarChar, 20).Value = string.IsNullOrWhiteSpace(central) ? DBNull.Value : central;
        k.Parameters.Add("@u", SqlDbType.VarChar, 20).Value = string.IsNullOrWhiteSpace(unidad) ? DBNull.Value : unidad;
        k.Parameters.Add("@s", SqlDbType.VarChar, 20).Value = string.IsNullOrWhiteSpace(sistema) ? DBNull.Value : sistema;
        k.Parameters.Add("@q", SqlDbType.NVarChar, 60).Value = string.IsNullOrWhiteSpace(equipo) ? DBNull.Value : equipo.Trim();
        k.Parameters.Add("@p", SqlDbType.NVarChar, 200).Value = por;
        return (int)k.ExecuteScalar()! == 1 ? null : "No existe un tag con ese ID.";
    }

    /* Excepción de salud de un tag (etapa 3): "plazo" (otro plazo en horas, también para discretos), "quieto" (solo calidad)
       o "ignorar" (no se revisa). Se aplica en la próxima revisión de salud. */
    public string? Excepcion(string tid, string modo, int? plazoHoras, string motivo, string por)
    {
        if (modo is not ("plazo" or "quieto" or "ignorar")) return "Modo no válido: use plazo, quieto o ignorar.";
        if (modo == "plazo" && plazoHoras is not (>= 1 and <= 24 * 365)) return "El plazo debe estar entre 1 hora y 1 año (8760 h).";
        if (motivo.Trim().Length < 3) return "El motivo es obligatorio.";
        using var c = Abrir();
        using var k = new SqlCommand(@"DECLARE @n int = (SELECT num FROM catalogo.tag WHERE tid = @t);
            IF @n IS NULL BEGIN SELECT 0; RETURN; END
            UPDATE catalogo.excepcion_salud SET modo = @m, plazo_horas = @h, motivo = @mo, por = @p, fecha = SYSUTCDATETIME() WHERE num = @n;
            IF @@ROWCOUNT = 0 INSERT INTO catalogo.excepcion_salud (num, modo, plazo_horas, motivo, por, fecha) VALUES (@n, @m, @h, @mo, @p, SYSUTCDATETIME());
            SELECT 1;", c);
        k.Parameters.Add("@t", SqlDbType.VarChar, 12).Value = tid; k.Parameters.Add("@m", SqlDbType.VarChar, 20).Value = modo;
        k.Parameters.Add("@h", SqlDbType.Int).Value = modo == "plazo" ? plazoHoras!.Value : DBNull.Value;
        k.Parameters.Add("@mo", SqlDbType.NVarChar, 400).Value = motivo.Trim().Length > 400 ? motivo.Trim()[..400] : motivo.Trim();
        k.Parameters.Add("@p", SqlDbType.NVarChar, 200).Value = por;
        return (int)k.ExecuteScalar()! == 1 ? null : "No existe un tag con ese ID.";
    }
    public bool QuitarExcepcion(string tid)
    {
        using var c = Abrir();
        using var k = new SqlCommand("DELETE x FROM catalogo.excepcion_salud x JOIN catalogo.tag g ON g.num = x.num WHERE g.tid = @t", c);
        k.Parameters.Add("@t", SqlDbType.VarChar, 12).Value = tid; return k.ExecuteNonQuery() > 0;
    }

    /* Quita la corrección manual: la próxima revisión vuelve a clasificarlo (ficha o deducción). */
    public bool QuitarManual(string tid)
    {
        using var c = Abrir();
        using var k = new SqlCommand("DELETE x FROM catalogo.clasificacion x JOIN catalogo.tag g ON g.num = x.num WHERE g.tid = @t AND x.origen = 'manual'", c);
        k.Parameters.Add("@t", SqlDbType.VarChar, 12).Value = tid; return k.ExecuteNonQuery() > 0;
    }

    /* Confirma un renombre que la revisión no pudo decidir sola: el tag nuevo (sin ficha) pasa a ser el mismo TG- del que se dio de baja.
       El TG- del nuevo queda como "fusionado" y nunca se reutiliza. */
    public string? Fusionar(string tidBaja, string tidAlta, string comentario, string por)
    {
        using var c = Abrir(); using var t = c.BeginTransaction();
        (int num, string? col, string? estado, string? nombre) Leer(string tid)
        {
            using var k = new SqlCommand("SELECT g.num, g.col, h.estado, h.nombre FROM catalogo.tag g WITH (UPDLOCK) LEFT JOIN catalogo.tag_historian h ON h.num = g.num WHERE g.tid = @t", c, t);
            k.Parameters.Add("@t", SqlDbType.VarChar, 12).Value = tid; using var rd = k.ExecuteReader();
            return rd.Read() ? (rd.GetInt32(0), rd.IsDBNull(1) ? null : rd.GetString(1), rd.IsDBNull(2) ? null : rd.GetString(2), rd.IsDBNull(3) ? null : rd.GetString(3)) : (0, null, null, null);
        }
        var b = Leer(tidBaja); var a = Leer(tidAlta);
        if (b.num == 0 || a.num == 0) return "No existe alguno de los dos TG-.";
        if (b.estado != "baja") return $"{tidBaja} no está de baja.";
        if (a.estado != "vigente") return $"{tidAlta} no está vigente.";
        if (a.col != null) return $"{tidAlta} ya tiene ficha propia: no se puede fusionar automáticamente.";
        var nota = $"renombre confirmado: antes {b.nombre} ({tidBaja}); {tidAlta} fusionado";
        using (var k = new SqlCommand(@"
            UPDATE catalogo.tag_version SET hasta = SYSUTCDATETIME() WHERE num = @b AND hasta IS NULL;
            UPDATE catalogo.tag_version SET num = @b WHERE num = @a;
            UPDATE x SET nombre = y.nombre, estado = 'vigente', baja = NULL, ww_tag_key = y.ww_tag_key, tag_id = y.tag_id, nota = @nota, actualizado = SYSUTCDATETIME()
              FROM catalogo.tag_historian x JOIN catalogo.tag_historian y ON y.num = @a WHERE x.num = @b;
            UPDATE catalogo.tag_historian SET estado = 'fusionado', fusionado_en = @b, nota = @nota, actualizado = SYSUTCDATETIME() WHERE num = @a;
            DELETE FROM catalogo.clasificacion WHERE num = @a;
            INSERT INTO gestion.alerta (creada, tipo, grupo, titulo, cantidad, detalle, estado, revisada_por, revisada_en, comentario)
              VALUES (SYSUTCDATETIME(), 'renombre', NULL, @titulo, 1, @detalle, 'revisada', @p, SYSUTCDATETIME(), @com);", c, t))
        {
            k.Parameters.Add("@a", SqlDbType.Int).Value = a.num; k.Parameters.Add("@b", SqlDbType.Int).Value = b.num;
            k.Parameters.Add("@nota", SqlDbType.NVarChar, 400).Value = nota;
            k.Parameters.Add("@titulo", SqlDbType.NVarChar, 400).Value = $"Renombre confirmado: {b.nombre} → {a.nombre}";
            k.Parameters.Add("@detalle", SqlDbType.NVarChar, -1).Value = new JsonObject { ["items"] = new JsonArray(new JsonObject { ["tid"] = tidBaja, ["antes"] = b.nombre, ["nombre"] = a.nombre, ["fusionado"] = tidAlta }) }.ToJsonString();
            k.Parameters.Add("@p", SqlDbType.NVarChar, 200).Value = por; k.Parameters.Add("@com", SqlDbType.NVarChar, 2000).Value = comentario;
            k.ExecuteNonQuery();
        }
        t.Commit(); return null;
    }

    /* ---- Etapa 6: vistas guardadas ---- */
    public JsonArray Vistas()
    {
        using var c = Abrir();
        using var k = new SqlCommand("SELECT id, nombre, tids, horas, desde, hasta, vivo, por, creada FROM gestion.vista ORDER BY nombre", c);
        return Filas(k);
    }
    public (int? id, string? error) GuardarVista(string nombre, string tids, int? horas, DateTime? desde, DateTime? hasta, bool vivo, string por)
    {
        nombre = nombre.Trim(); tids = tids.ToUpperInvariant().Replace(" ", "");
        if (nombre.Length is < 3 or > 120) return (null, "El nombre debe tener entre 3 y 120 caracteres.");
        if (!System.Text.RegularExpressions.Regex.IsMatch(tids, @"^TG-\d{6}(,TG-\d{6}){0,7}$")) return (null, "Indique entre 1 y 8 tags (TG-).");
        if (horas == null && (desde == null || hasta == null || hasta <= desde)) return (null, "Indique un rango.");
        using var c = Abrir();
        using var k = new SqlCommand(@"DECLARE @id int = (SELECT id FROM gestion.vista WHERE nombre = @n);
            IF @id IS NULL BEGIN
              INSERT INTO gestion.vista (nombre, tids, horas, desde, hasta, vivo, por, creada) VALUES (@n, @t, @h, @d, @a, @v, @p, SYSUTCDATETIME());
              SET @id = CAST(SCOPE_IDENTITY() AS int);
            END ELSE
              UPDATE gestion.vista SET tids = @t, horas = @h, desde = @d, hasta = @a, vivo = @v, por = @p, creada = SYSUTCDATETIME() WHERE id = @id;
            SELECT @id;", c);
        k.Parameters.Add("@n", SqlDbType.NVarChar, 120).Value = nombre; k.Parameters.Add("@t", SqlDbType.VarChar, 200).Value = tids;
        k.Parameters.Add("@h", SqlDbType.Int).Value = (object?)horas ?? DBNull.Value;
        k.Parameters.Add("@d", SqlDbType.DateTime2).Value = horas == null ? desde! : DBNull.Value; k.Parameters.Add("@a", SqlDbType.DateTime2).Value = horas == null ? hasta! : DBNull.Value;
        k.Parameters.Add("@v", SqlDbType.Bit).Value = vivo; k.Parameters.Add("@p", SqlDbType.NVarChar, 200).Value = por;
        return ((int)k.ExecuteScalar()!, null);
    }
    public bool BorrarVista(int id)
    {
        using var c = Abrir(); using var k = new SqlCommand("DELETE FROM gestion.vista WHERE id = @i", c);
        k.Parameters.Add("@i", SqlDbType.Int).Value = id; return k.ExecuteNonQuery() > 0;
    }

    /* ---- Etapa 6: API v1 para otras aplicaciones ---- */
    public JsonArray? Versiones(string tid)
    {
        using var c = Abrir();
        using var k = new SqlCommand(@"SELECT v.desde, v.hasta, v.origen, v.nombre, v.atributos, v.cambios FROM catalogo.tag_version v JOIN catalogo.tag g ON g.num = v.num
            WHERE g.tid = @t ORDER BY v.desde DESC, v.id DESC", c);
        k.Parameters.Add("@t", SqlDbType.VarChar, 12).Value = tid;
        var a = Filas(k);
        if (a.Count == 0)
        {
            using var e = new SqlCommand("SELECT COUNT(*) FROM catalogo.tag WHERE tid = @t", c); e.Parameters.Add("@t", SqlDbType.VarChar, 12).Value = tid;
            if ((int)e.ExecuteScalar()! == 0) return null;
        }
        return a;
    }
    /* Cambios detectados en la configuración desde una fecha (las alertas de cambio, con su detalle). */
    public JsonArray Cambios(DateTime desde, int limite)
    {
        using var c = Abrir();
        using var k = new SqlCommand(@"SELECT TOP (@n) id, creada, tipo, grupo, titulo, cantidad, detalle, estado FROM gestion.alerta
            WHERE tipo IN ('alta', 'baja', 'renombre', 'posible_renombre', 'configuracion', 'adquisicion') AND creada >= @d ORDER BY id", c);
        k.Parameters.Add("@n", SqlDbType.Int).Value = Math.Clamp(limite, 1, 5000); k.Parameters.Add("@d", SqlDbType.DateTime2).Value = desde;
        return Filas(k);
    }
    /* Último valor guardado por la revisión de salud (cuando nadie lo está mirando en tiempo real). */
    public JsonObject? UltimoSalud(int num)
    {
        using var c = Abrir();
        using var k = new SqlCommand("SELECT ultimo_valor, quality, quality_detail, estado, texto, revisado FROM catalogo.salud WHERE num = @n", c);
        k.Parameters.Add("@n", SqlDbType.Int).Value = num; var a = Filas(k);
        return a.Count == 0 ? null : a[0]!.DeepClone().AsObject();
    }

    public JsonArray Consultas(int limite)
    {
        using var c = Abrir();
        using var k = new SqlCommand("SELECT TOP (@n) id, inicio, duracion_ms, plantilla, origen, detalle, filas, resultado, error, tags, horas_tag, espera_ms, " + TipoSql + " AS tipo FROM operacion.consulta ORDER BY id DESC", c);
        k.Parameters.Add("@n", SqlDbType.Int).Value = Math.Clamp(limite, 1, 1000); return Filas(k);
    }

    public JsonArray Corridas(int limite)
    {
        using var c = Abrir();
        using var k = new SqlCommand("SELECT TOP (@n) id, tarea, inicio, fin, resultado, linea_base, origen, por, mensaje FROM ingesta.corrida ORDER BY id DESC", c);
        k.Parameters.Add("@n", SqlDbType.Int).Value = Math.Clamp(limite, 1, 500); return Filas(k);
    }
}
