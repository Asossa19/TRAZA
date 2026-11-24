// TRAZA · T3 · Arquitectura: del Historian hasta el sensor (docs\DISENO_TRAZA.md, sección 4).
// - Niveles automáticos, desde el catálogo vivo: nodo IDAS (IODriver) → IOServer → topic → tags.
// - Niveles manuales: equipos (PLC, relé, medidor, gateway, switch…) y sensores, colgados de un topic o de otro equipo
//   (arquitectura.equipo), y de qué equipo o sensor sale cada tag (arquitectura.tag_equipo). Los cargan los administradores.
// - Un tag sin equipo asignado no tiene «camino» todavía: Situación los cuenta en «Ordenar en TRAZA».
// No consulta HISTORIAN03.
using System.Data;
using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Data.SqlClient;

public sealed class Arquitectura(string cs)
{
    SqlConnection Abrir() { var c = new SqlConnection(cs); c.Open(); return c; }
    static SqlCommand Cmd(SqlConnection c, string sql, SqlTransaction? t = null) => new(sql, c, t) { CommandTimeout = 60 };
    static JsonNode? V(SqlDataReader rd, int i) => rd.IsDBNull(i) ? null : rd.GetValue(i) switch
    {
        DateTime d => JsonValue.Create(Fecha.Texto(d)), string s => JsonValue.Create(s), int n => JsonValue.Create(n), long n => JsonValue.Create(n), var o => JsonValue.Create(o.ToString()),
    };
    static JsonObject Fila(SqlDataReader rd) { var o = new JsonObject(); for (var i = 0; i < rd.FieldCount; i++) o[rd.GetName(i)] = V(rd, i); return o; }
    static JsonArray Filas(SqlCommand k) { var a = new JsonArray(); using var rd = k.ExecuteReader(); while (rd.Read()) a.Add(Fila(rd)); return a; }
    static string? S(JsonObject? o, string k) => o?[k] is JsonValue v && v.TryGetValue<string>(out var s) && s.Trim() != "" ? s.Trim() : null;
    static int? Int(string? s) => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;
    sealed class Conteo { public int n, malos, camino; public Dictionary<string, int> centrales = new(); }
    const string Malos = "'calidad_mala', 'sin_actualizar', 'sin_dato'";

    /* ---------------- Mapa completo (para el árbol) ---------------- */
    public JsonObject Mapa()
    {
        using var c = Abrir();
        var o = new JsonObject();
        // Infraestructura vigente del Historian.
        var infra = new Dictionary<string, List<(int clave, string nombre, JsonObject a)>>();
        using (var k = Cmd(c, "SELECT tipo, clave, nombre, atributos FROM catalogo.infra_version WHERE hasta IS NULL AND tipo IN ('iodriver', 'ioserver', 'topic')"))
        using (var rd = k.ExecuteReader())
            while (rd.Read())
            {
                if (!infra.TryGetValue(rd.GetString(0), out var l)) infra[rd.GetString(0)] = l = new();
                l.Add((rd.GetInt32(1), rd.GetString(2), JsonNode.Parse(rd.GetString(3)) as JsonObject ?? new JsonObject()));
            }
        List<(int clave, string nombre, JsonObject a)> De(string tipo) => infra.TryGetValue(tipo, out var l) ? l : new();
        o["idas"] = new JsonArray(De("iodriver").OrderBy(x => x.nombre).Select(x => (JsonNode)new JsonObject
            { ["clave"] = x.clave, ["nombre"] = x.nombre, ["equipo"] = S(x.a, "ComputerName") }).ToArray());
        o["ioservers"] = new JsonArray(De("ioserver").OrderBy(x => x.nombre).Select(x => (JsonNode)new JsonObject
            { ["clave"] = x.clave, ["nombre"] = x.nombre, ["aplicacion"] = S(x.a, "ApplicationName"), ["equipo"] = S(x.a, "ComputerName"), ["idas"] = Int(S(x.a, "IODriverKey")) }).ToArray());

        // Tags vigentes (sin Sys*) por topic y central: cantidad, con problemas de datos y con camino (equipo asignado).
        var porTopic = new Dictionary<int, Conteo>();
        using (var k = Cmd(c, $@"
            SELECT TRY_CAST(JSON_VALUE(v.atributos, '$.TopicKey') AS int) AS topic, cl.central, COUNT(*) AS n,
                   SUM(CASE WHEN s.estado IN ({Malos}) THEN 1 ELSE 0 END) AS malos, SUM(CASE WHEN te.num IS NOT NULL THEN 1 ELSE 0 END) AS camino
            FROM catalogo.tag_historian h JOIN catalogo.tag_version v ON v.num = h.num AND v.hasta IS NULL
            LEFT JOIN catalogo.clasificacion cl ON cl.num = h.num LEFT JOIN catalogo.salud s ON s.num = h.num
            LEFT JOIN arquitectura.tag_equipo te ON te.num = h.num
            WHERE h.estado = 'vigente' AND h.sistema = 0
            GROUP BY TRY_CAST(JSON_VALUE(v.atributos, '$.TopicKey') AS int), cl.central"))
        using (var rd = k.ExecuteReader())
            while (rd.Read())
            {
                if (rd.IsDBNull(0)) continue;
                var tp = rd.GetInt32(0);
                if (!porTopic.TryGetValue(tp, out var p)) porTopic[tp] = p = new Conteo();
                var cen = rd.IsDBNull(1) ? "" : rd.GetString(1);
                p.centrales[cen] = (p.centrales.TryGetValue(cen, out var m) ? m : 0) + rd.GetInt32(2);
                p.n += rd.GetInt32(2); p.malos += rd.GetInt32(3); p.camino += rd.GetInt32(4);
            }
        o["topics"] = new JsonArray(De("topic").OrderBy(x => x.nombre, StringComparer.OrdinalIgnoreCase).Select(x =>
        {
            var p = porTopic.TryGetValue(x.clave, out var y) ? y : new Conteo();
            // La central del topic es la de la mayoría de sus tags.
            var central = p.centrales.Where(z => z.Key != "").OrderByDescending(z => z.Value).Select(z => z.Key).FirstOrDefault();
            return (JsonNode)new JsonObject
            {
                ["clave"] = x.clave, ["nombre"] = x.nombre, ["ioserver"] = Int(S(x.a, "IOServerKey")), ["central"] = central,
                ["tags"] = p.n, ["malos"] = p.malos, ["conCamino"] = p.camino,
            };
        }).ToArray());

        // Equipos y sensores, con cuántos tags salen de cada uno.
        using (var k = Cmd(c, @"SELECT e.id, e.clase, e.tipo, e.nombre, e.topic, e.padre, e.marca, e.modelo, e.serie, e.ubicacion, e.direccion, e.notas,
                e.creado, e.creado_por, e.modificado, e.modificado_por, (SELECT COUNT(*) FROM arquitectura.tag_equipo te WHERE te.equipo = e.id) AS tags
            FROM arquitectura.equipo e ORDER BY e.nombre"))
            o["equipos"] = Filas(k);
        return o;
    }

    /* ---------------- Tags de un topic o de un equipo ---------------- */
    const string SqlTags = @"
        SELECT t.tid, h.nombre, JSON_VALUE(v.atributos, '$.Description') AS descripcion, JSON_VALUE(v.atributos, '$.ItemName') AS item,
               JSON_VALUE(v.atributos, '$.Unit') AS unidad, TRY_CAST(JSON_VALUE(v.atributos, '$.TagType') AS int) AS tag_type,
               s.estado AS salud, s.texto AS salud_texto, te.equipo, cl.central
        FROM catalogo.tag t JOIN catalogo.tag_historian h ON h.num = t.num
        JOIN catalogo.tag_version v ON v.num = t.num AND v.hasta IS NULL
        LEFT JOIN catalogo.salud s ON s.num = t.num LEFT JOIN arquitectura.tag_equipo te ON te.num = t.num
        LEFT JOIN catalogo.clasificacion cl ON cl.num = t.num
        WHERE h.estado = 'vigente' AND h.sistema = 0 AND ";
    public JsonArray TagsDeTopic(int topic)
    {
        using var c = Abrir();
        using var k = Cmd(c, SqlTags + "TRY_CAST(JSON_VALUE(v.atributos, '$.TopicKey') AS int) = @t ORDER BY h.nombre");
        k.Parameters.Add("@t", SqlDbType.Int).Value = topic;
        return Filas(k);
    }
    public JsonArray TagsDeEquipo(int equipo)
    {
        using var c = Abrir();
        using var k = Cmd(c, SqlTags + "te.equipo = @e ORDER BY h.nombre");
        k.Parameters.Add("@e", SqlDbType.Int).Value = equipo;
        return Filas(k);
    }

    /* ---------------- Equipos y sensores ---------------- */
    static readonly (string campo, int largo)[] Textos = { ("tipo", 60), ("nombre", 120), ("marca", 80), ("modelo", 80), ("serie", 80), ("ubicacion", 200), ("direccion", 120), ("notas", 1000) };

    /* Valida y devuelve el mensaje de error, o null si está bien. Comprueba topic o padre (uno solo) y que no se formen ciclos. */
    static string? Validar(SqlConnection c, SqlTransaction t, JsonObject b, int? id, out string clase, out int? topic, out int? padre)
    {
        clase = S(b, "clase") ?? ""; topic = b["topic"] is JsonValue tv && tv.TryGetValue<int>(out var tn) ? tn : null; padre = b["padre"] is JsonValue pv && pv.TryGetValue<int>(out var pn) ? pn : null;
        if (clase is not ("equipo" or "sensor")) return "La clase debe ser «equipo» o «sensor».";
        if (S(b, "tipo") == null) return "Escriba el tipo (por ejemplo PLC, relé de protección o RTD).";
        if (S(b, "nombre") == null) return "Escriba el nombre.";
        foreach (var (campo, largo) in Textos) if ((S(b, campo)?.Length ?? 0) > largo) return $"«{campo}» admite hasta {largo} caracteres.";
        if ((topic == null) == (padre == null)) return "Indique de dónde cuelga: un topic o un equipo (uno solo).";
        if (topic is int tk)
        {
            using var k = Cmd(c, "SELECT COUNT(*) FROM catalogo.infra_version WHERE tipo = 'topic' AND clave = @t AND hasta IS NULL", t);
            k.Parameters.Add("@t", SqlDbType.Int).Value = tk;
            if ((int)k.ExecuteScalar()! == 0) return "Ese topic no existe en el catálogo.";
        }
        if (padre is int p)
        {
            if (p == id) return "Un equipo no puede colgar de sí mismo.";
            // Sube por los padres: el padre debe existir, ser un equipo y no ser descendiente del que se modifica.
            var visto = new HashSet<int>(); int? x = p; var primero = true;
            while (x is int actual)
            {
                if (!visto.Add(actual)) return "La estructura de equipos tiene un ciclo.";
                if (actual == id) return "No puede colgar de uno de sus propios equipos.";
                using var k = Cmd(c, "SELECT clase, padre FROM arquitectura.equipo WHERE id = @i", t);
                k.Parameters.Add("@i", SqlDbType.Int).Value = actual;
                using var rd = k.ExecuteReader();
                if (!rd.Read()) return primero ? "El equipo del que cuelga no existe." : "La estructura de equipos está incompleta.";
                if (primero && rd.GetString(0) != "equipo") return "Un sensor no puede tener equipos ni sensores debajo.";
                x = rd.IsDBNull(1) ? null : rd.GetInt32(1); primero = false;
            }
        }
        return null;
    }
    static void Parametros(SqlCommand k, JsonObject b, string clase, int? topic, int? padre, string por)
    {
        k.Parameters.Add("@clase", SqlDbType.VarChar, 10).Value = clase;
        foreach (var (campo, largo) in Textos) k.Parameters.Add("@" + campo, SqlDbType.NVarChar, largo).Value = (object?)S(b, campo) ?? DBNull.Value;
        k.Parameters.Add("@topic", SqlDbType.Int).Value = (object?)topic ?? DBNull.Value;
        k.Parameters.Add("@padre", SqlDbType.Int).Value = (object?)padre ?? DBNull.Value;
        k.Parameters.Add("@ahora", SqlDbType.DateTime2).Value = DateTime.UtcNow;
        k.Parameters.Add("@por", SqlDbType.NVarChar, 200).Value = por;
    }

    public (int? id, string? error) Crear(JsonObject b, string por)
    {
        using var c = Abrir(); using var t = c.BeginTransaction();
        if (Validar(c, t, b, null, out var clase, out var topic, out var padre) is { } err) return (null, err);
        using var k = Cmd(c, @"INSERT INTO arquitectura.equipo (clase, tipo, nombre, topic, padre, marca, modelo, serie, ubicacion, direccion, notas, creado, creado_por, modificado, modificado_por)
            OUTPUT INSERTED.id VALUES (@clase, @tipo, @nombre, @topic, @padre, @marca, @modelo, @serie, @ubicacion, @direccion, @notas, @ahora, @por, @ahora, @por)", t);
        Parametros(k, b, clase, topic, padre, por);
        var id = (int)k.ExecuteScalar()!; t.Commit();
        return (id, null);
    }

    public string? Modificar(int id, JsonObject b, string por)
    {
        using var c = Abrir(); using var t = c.BeginTransaction();
        if (!Existe(c, t, id)) return "No existe ese equipo.";
        if (Validar(c, t, b, id, out var clase, out var topic, out var padre) is { } err) return err;
        if (clase == "sensor" && Hijos(c, t, id) > 0) return "Tiene equipos o sensores debajo: no puede pasar a ser un sensor.";
        using var k = Cmd(c, @"UPDATE arquitectura.equipo SET clase = @clase, tipo = @tipo, nombre = @nombre, topic = @topic, padre = @padre, marca = @marca, modelo = @modelo,
            serie = @serie, ubicacion = @ubicacion, direccion = @direccion, notas = @notas, modificado = @ahora, modificado_por = @por WHERE id = @id", t);
        Parametros(k, b, clase, topic, padre, por); k.Parameters.Add("@id", SqlDbType.Int).Value = id;
        k.ExecuteNonQuery(); t.Commit();
        return null;
    }

    /* Borra un equipo sin nada debajo; sus tags quedan sin camino. */
    public string? Borrar(int id)
    {
        using var c = Abrir(); using var t = c.BeginTransaction();
        if (!Existe(c, t, id)) return "No existe ese equipo.";
        if (Hijos(c, t, id) is var n && n > 0) return $"Tiene {n} equipo{(n == 1 ? "" : "s")} o sensor{(n == 1 ? "" : "es")} debajo: muévalos o bórrelos primero.";
        using (var k = Cmd(c, "DELETE FROM arquitectura.tag_equipo WHERE equipo = @id; DELETE FROM arquitectura.equipo WHERE id = @id", t))
        { k.Parameters.Add("@id", SqlDbType.Int).Value = id; k.ExecuteNonQuery(); }
        t.Commit();
        return null;
    }
    static bool Existe(SqlConnection c, SqlTransaction t, int id)
    {
        using var k = Cmd(c, "SELECT COUNT(*) FROM arquitectura.equipo WHERE id = @id", t); k.Parameters.Add("@id", SqlDbType.Int).Value = id;
        return (int)k.ExecuteScalar()! > 0;
    }
    static int Hijos(SqlConnection c, SqlTransaction t, int id)
    {
        using var k = Cmd(c, "SELECT COUNT(*) FROM arquitectura.equipo WHERE padre = @id", t); k.Parameters.Add("@id", SqlDbType.Int).Value = id;
        return (int)k.ExecuteScalar()!;
    }

    /* Indica de qué equipo o sensor salen estos tags (reemplaza la asignación anterior). Solo tags vigentes. */
    public (int asignados, string? error) Asignar(int equipo, IEnumerable<string> tids, string por)
    {
        var lista = tids.Select(x => x.Trim().ToUpperInvariant()).Where(x => x.Length == 9 && x.StartsWith("TG-")).Distinct().Take(2000).ToList();
        if (lista.Count == 0) return (0, "Elija al menos un tag.");
        using var c = Abrir(); using var t = c.BeginTransaction();
        if (!Existe(c, t, equipo)) return (0, "No existe ese equipo.");
        var n = 0;
        foreach (var tid in lista)
        {
            using var k = Cmd(c, @"
                DECLARE @num int = (SELECT g.num FROM catalogo.tag g JOIN catalogo.tag_historian h ON h.num = g.num WHERE g.tid = @tid AND h.estado = 'vigente');
                IF @num IS NOT NULL
                BEGIN
                  DELETE FROM arquitectura.tag_equipo WHERE num = @num;
                  INSERT INTO arquitectura.tag_equipo (num, equipo, asignado, por) VALUES (@num, @e, SYSUTCDATETIME(), @por);
                END", t);
            k.Parameters.Add("@tid", SqlDbType.VarChar, 12).Value = tid; k.Parameters.Add("@e", SqlDbType.Int).Value = equipo; k.Parameters.Add("@por", SqlDbType.NVarChar, 200).Value = por;
            n += k.ExecuteNonQuery() > 0 ? 1 : 0;
        }
        t.Commit();
        return (n, n == 0 ? "Ninguno de esos tags está vigente." : null);
    }
    public bool Quitar(string tid)
    {
        using var c = Abrir();
        using var k = Cmd(c, "DELETE te FROM arquitectura.tag_equipo te JOIN catalogo.tag g ON g.num = te.num WHERE g.tid = @tid");
        k.Parameters.Add("@tid", SqlDbType.VarChar, 12).Value = tid;
        return k.ExecuteNonQuery() > 0;
    }

    /* ---------------- Camino de un tag ---------------- */
    /* HISTORIAN03 → nodo IDAS → IOServer → topic → equipos (del más alto al más bajo) → ítem. */
    public JsonObject? Camino(string tid)
    {
        using var c = Abrir();
        string? topicKey, ioKey, item; int? equipo;
        using (var k = Cmd(c, @"SELECT JSON_VALUE(v.atributos, '$.TopicKey'), JSON_VALUE(v.atributos, '$.IOServerKey'), JSON_VALUE(v.atributos, '$.ItemName'), te.equipo
                                FROM catalogo.tag t JOIN catalogo.tag_version v ON v.num = t.num AND v.hasta IS NULL
                                LEFT JOIN arquitectura.tag_equipo te ON te.num = t.num WHERE t.tid = @tid"))
        {
            k.Parameters.Add("@tid", SqlDbType.VarChar, 12).Value = tid;
            using var rd = k.ExecuteReader();
            if (!rd.Read()) return null;
            topicKey = rd.IsDBNull(0) ? null : rd.GetString(0); ioKey = rd.IsDBNull(1) ? null : rd.GetString(1); item = rd.IsDBNull(2) ? null : rd.GetString(2);
            equipo = rd.IsDBNull(3) ? null : rd.GetInt32(3);
        }
        (int clave, string nombre, JsonObject a)? Infra(string tipo, string? clave)
        {
            if (Int(clave) is not int n) return null;
            using var k = Cmd(c, "SELECT clave, nombre, atributos FROM catalogo.infra_version WHERE tipo = @t AND clave = @c AND hasta IS NULL");
            k.Parameters.Add("@t", SqlDbType.VarChar, 20).Value = tipo; k.Parameters.Add("@c", SqlDbType.Int).Value = n;
            using var rd = k.ExecuteReader();
            return rd.Read() ? (rd.GetInt32(0), rd.GetString(1), JsonNode.Parse(rd.GetString(2)) as JsonObject ?? new JsonObject()) : null;
        }
        var topic = Infra("topic", topicKey);
        var io = Infra("ioserver", ioKey ?? S(topic?.a, "IOServerKey"));
        var drv = Infra("iodriver", S(io?.a, "IODriverKey"));
        var equipos = new List<JsonObject>(); var visto = new HashSet<int>();
        for (var x = equipo; x is int id && visto.Add(id);)
        {
            using var k = Cmd(c, "SELECT id, clase, tipo, nombre, marca, modelo, serie, padre FROM arquitectura.equipo WHERE id = @i");
            k.Parameters.Add("@i", SqlDbType.Int).Value = id;
            using var rd = k.ExecuteReader();
            if (!rd.Read()) break;
            var e = Fila(rd); x = rd.IsDBNull(7) ? null : rd.GetInt32(7); e.Remove("padre");
            equipos.Insert(0, e);
        }
        return new JsonObject
        {
            ["idas"] = drv == null ? null : new JsonObject { ["clave"] = drv.Value.clave, ["nombre"] = drv.Value.nombre, ["equipo"] = S(drv.Value.a, "ComputerName") },
            ["ioserver"] = io == null ? null : new JsonObject { ["clave"] = io.Value.clave, ["nombre"] = io.Value.nombre, ["aplicacion"] = S(io.Value.a, "ApplicationName"), ["equipo"] = S(io.Value.a, "ComputerName") },
            ["topic"] = topic == null ? null : new JsonObject { ["clave"] = topic.Value.clave, ["nombre"] = topic.Value.nombre },
            ["equipos"] = new JsonArray(equipos.Select(e => (JsonNode)e).ToArray()), ["item"] = item,
        };
    }
}
