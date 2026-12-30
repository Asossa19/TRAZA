// TRAZA · Novedades de la sincronización con HISTORIAN03 (30-12-2026).
// Al terminar «Sincronizar ahora» (y después de cada lectura automática con cambios) TRAZA y la Estación muestran un modal con lo que
// cambió: tags nuevos, eliminados, renombrados, posibles renombres, cambios de configuración y de adquisición, y lo que llegó a
// Temperatura y Presión. No hay datos nuevos: se leen las alertas que la lectura ya guarda (gestion.alerta, por corrida) y lo copiado
// a los gestores (ingesta.corrida.resumen → "copias"). Lo único que se guarda es hasta qué lectura vio cada persona (gestion.novedad_vista).
using System.Data;
using System.Text.Json.Nodes;
using Microsoft.Data.SqlClient;

public sealed class NovedadesSincro(string conexionGestor)
{
    // Lo que produce la lectura de HISTORIAN03. Las de salud de los datos las genera otra tarea y no van al modal.
    public static readonly string[] Tipos = { "alta", "baja", "renombre", "posible_renombre", "configuracion", "adquisicion" };
    const string EnTipos = "'alta','baja','renombre','posible_renombre','configuracion','adquisicion'";
    const string Lecturas = "c.tarea = '" + RevisionCatalogo.Tarea + "' AND c.resultado = 'ok' AND c.linea_base = 0";
    const string ConCambios = "(EXISTS (SELECT 1 FROM gestion.alerta a WHERE a.corrida = c.id AND a.tipo IN (" + EnTipos + ")) " +
        "OR EXISTS (SELECT 1 FROM OPENJSON(CASE WHEN ISJSON(c.resumen) = 1 THEN c.resumen END, '$.copias') WITH (nuevos int '$.nuevos', fuera int '$.fuera') x " +
        "WHERE x.nuevos > 0 OR x.fuera > 0))";

    // Los campos que importan al técnico (el modal los muestra siempre; los demás, con «Ver todos los campos»).
    public static readonly HashSet<string> CamposRelevantes = new(StringComparer.Ordinal) { "Description", "Unit", "MinEU", "MaxEU", "TopicKey", "nombre" };
    static bool Relevante(JsonObject it) =>
        it["tid"] == null || it["cambios"] is not JsonArray c || c.Count == 0 || c.OfType<JsonObject>().Any(x => (string?)x["campo"] is { } k && CamposRelevantes.Contains(k));

    SqlConnection Abrir() { var c = new SqlConnection(conexionGestor); c.Open(); return c; }
    int Escalar(string sql, Action<SqlParameterCollection>? p = null)
    {
        using var c = Abrir(); using var k = new SqlCommand(sql, c); p?.Invoke(k.Parameters);
        return k.ExecuteScalar() is int n ? n : 0;
    }

    /* La lectura más reciente (con o sin cambios) y la más reciente con cambios. */
    public int UltimaLectura() => Escalar($"SELECT MAX(c.id) FROM ingesta.corrida c WHERE {Lecturas}");
    public int UltimaConCambios() => Escalar($"SELECT MAX(c.id) FROM ingesta.corrida c WHERE {Lecturas} AND {ConCambios}");
    /* Lecturas con cambios después de «desde». */
    public int Pendientes(int desde) => Escalar($"SELECT COUNT(*) FROM ingesta.corrida c WHERE {Lecturas} AND c.id > @d AND {ConCambios}", p => p.Add("@d", SqlDbType.Int).Value = desde);

    /* Hasta qué lectura vio esta persona. La primera vez se toma la última: no se le muestra todo lo anterior. */
    public int Vista(string cuenta)
    {
        using var c = Abrir();
        using (var k = new SqlCommand("SELECT corrida FROM gestion.novedad_vista WHERE cuenta = @c", c))
        { k.Parameters.Add("@c", SqlDbType.NVarChar, 128).Value = cuenta; if (k.ExecuteScalar() is int v) return v; }
        var ultima = UltimaLectura();
        Marcar(cuenta, ultima);
        return ultima;
    }
    public void Marcar(string cuenta, int hasta)
    {
        using var c = Abrir();
        using var k = new SqlCommand(@"UPDATE gestion.novedad_vista SET corrida = CASE WHEN corrida < @h THEN @h ELSE corrida END, vista = SYSUTCDATETIME() WHERE cuenta = @c;
            IF @@ROWCOUNT = 0 INSERT INTO gestion.novedad_vista (cuenta, corrida, vista) VALUES (@c, @h, SYSUTCDATETIME());", c);
        k.Parameters.Add("@c", SqlDbType.NVarChar, 128).Value = cuenta; k.Parameters.Add("@h", SqlDbType.Int).Value = hasta;
        k.ExecuteNonQuery();
    }

    /* Lo que cambió en las lecturas con id > desde (y ≤ hasta, si se da). Hasta 30 lecturas y 50 tags por tipo (el resto, en Cambios y alertas). */
    public JsonObject Leer(int desde, int? hasta)
    {
        using var c = Abrir();
        var corridas = new JsonArray(); var ids = new List<int>();
        var copias = new Dictionary<string, JsonObject>();
        using (var k = new SqlCommand($@"SELECT TOP 30 c.id, c.inicio, c.fin, c.por, c.resumen FROM ingesta.corrida c
            WHERE {Lecturas} AND c.id > @d {(hasta != null ? "AND c.id <= @h" : "")} ORDER BY c.id DESC", c))
        {
            k.Parameters.Add("@d", SqlDbType.Int).Value = desde; k.Parameters.Add("@h", SqlDbType.Int).Value = hasta ?? 0;
            using var rd = k.ExecuteReader();
            while (rd.Read())
            {
                var id = rd.GetInt32(0); ids.Add(id);
                corridas.Add(new JsonObject { ["id"] = id, ["inicio"] = Fecha.Texto(rd.GetDateTime(1)), ["fin"] = rd.IsDBNull(2) ? null : Fecha.Texto(rd.GetDateTime(2)), ["por"] = rd.IsDBNull(3) ? null : rd.GetString(3) });
                if (!rd.IsDBNull(4) && JsonNode.Parse(rd.GetString(4)) is JsonObject res && res["copias"] is JsonArray ca)
                    foreach (var x in ca.OfType<JsonObject>())
                    {
                        var nombre = (string?)x["nombre"] ?? "";
                        if (!copias.TryGetValue(nombre, out var t)) copias[nombre] = t = new JsonObject { ["nombre"] = nombre, ["nuevos"] = 0, ["fuera"] = 0, ["ok"] = true };
                        t["nuevos"] = (int)t["nuevos"]! + ((int?)x["nuevos"] ?? 0); t["fuera"] = (int)t["fuera"]! + ((int?)x["fuera"] ?? 0);
                        t["ok"] = (bool)t["ok"]! && ((bool?)x["ok"] ?? true);
                    }
            }
        }
        var grupos = Tipos.ToDictionary(t => t, t => (cantidad: 0, items: new JsonArray(), alertas: new JsonArray()));
        if (ids.Count > 0)
        {
            using var k = new SqlCommand($@"SELECT a.id, a.corrida, a.tipo, a.grupo, a.cantidad, a.detalle FROM gestion.alerta a
                WHERE a.corrida IN ({string.Join(",", ids)}) AND a.tipo IN ({EnTipos}) ORDER BY a.corrida DESC, a.id", c);
            using var rd = k.ExecuteReader();
            while (rd.Read())
            {
                var tipo = rd.GetString(2); var g = grupos[tipo];
                g.alertas.Add(rd.GetInt64(0));
                var grupo = rd.IsDBNull(3) ? null : rd.GetString(3);
                var lista = JsonNode.Parse(rd.GetString(5))?["items"] as JsonArray ?? new JsonArray();
                foreach (var it in lista.OfType<JsonObject>())
                {
                    if (g.items.Count >= 5000) break;
                    var o = (JsonObject)it.DeepClone(); o["grupo"] = grupo; g.items.Add(o);
                }
                grupos[tipo] = (g.cantidad + rd.GetInt32(4), g.items, g.alertas);
            }
        }
        // Primero los tags con cambios en los campos que importan al técnico (el resto, con «Ver todos los campos»); 50 por tipo.
        // «relevantes»: cuántos tienen cambios en esos campos (o no son un cambio de campos: altas, bajas, renombres).
        var relevantes = new Dictionary<string, int>();
        foreach (var t in Tipos)
        {
            var g = grupos[t];
            var orden = g.items.OfType<JsonObject>().Select((o, i) => (o, i, r: Relevante(o))).OrderBy(x => x.r ? 0 : 1).ThenBy(x => x.i).ToList();
            relevantes[t] = orden.Count(x => x.r);
            var items = new JsonArray();
            g.items.Clear();   // un nodo JSON tiene un solo padre: se suelta antes de pasarlo a la lista nueva
            foreach (var x in orden.Take(50)) items.Add(x.o);
            grupos[t] = (g.cantidad, items, g.alertas);
        }
        // La central de cada tag (clasificación de TRAZA), para mostrarla junto al nombre.
        var tids = grupos.Values.SelectMany(g => g.items.OfType<JsonObject>()).Select(i => (string?)i["tid"]).Where(t => t != null).Distinct().ToList();
        if (tids.Count > 0)
        {
            using var k = new SqlCommand(@"SELECT g.tid, cl.central FROM catalogo.tag g JOIN catalogo.clasificacion cl ON cl.num = g.num
                WHERE g.tid IN (SELECT value FROM STRING_SPLIT(@t, ','))", c);
            k.Parameters.Add("@t", SqlDbType.NVarChar, -1).Value = string.Join(",", tids);
            var central = new Dictionary<string, string>();
            using (var rd = k.ExecuteReader()) while (rd.Read()) if (!rd.IsDBNull(1)) central[rd.GetString(0)] = rd.GetString(1);
            foreach (var i in grupos.Values.SelectMany(g => g.items.OfType<JsonObject>()))
                if ((string?)i["tid"] is { } t && central.TryGetValue(t, out var ce)) i["central"] = ce;
        }
        var total = grupos.Values.Sum(g => g.cantidad);
        var copiasHay = copias.Values.Any(x => (int)x["nuevos"]! > 0 || (int)x["fuera"]! > 0);
        return new JsonObject
        {
            ["desde"] = desde, ["hasta"] = ids.Count > 0 ? ids.Max() : desde, ["corridas"] = corridas,
            ["total"] = total, ["hay_cambios"] = total > 0 || copiasHay,
            ["grupos"] = new JsonArray(Tipos.Where(t => grupos[t].cantidad > 0).Select(t => (JsonNode)new JsonObject
                { ["tipo"] = t, ["cantidad"] = grupos[t].cantidad, ["relevantes"] = relevantes[t], ["items"] = grupos[t].items, ["alertas"] = grupos[t].alertas }).ToArray()),
            ["copias"] = new JsonArray(copias.Values.Select(x => (JsonNode)x.DeepClone()).ToArray()),
        };
    }
}
