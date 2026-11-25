// TRAZA · T4 · marcas sobre la línea de tiempo de las gráficas: cambios de configuración y alertas de cada tag en el rango.
// (Las pruebas de calibración del Gestor CT se agregan en el endpoint, porque vienen de su API.) No consulta HISTORIAN03.
using System.Data;
using System.Text.Json.Nodes;
using Microsoft.Data.SqlClient;

public sealed class Marcas(string cs)
{
    static readonly Dictionary<string, string> TipoAlerta = new()
    { ["alta"] = "Alta", ["baja"] = "Baja", ["renombre"] = "Renombre", ["posible_renombre"] = "Posible renombre", ["configuracion"] = "Configuración", ["adquisicion"] = "Adquisición", ["salud"] = "Salud" };

    public JsonArray Leer(IReadOnlyList<string> tids, DateTime desde, DateTime hasta)
    {
        var r = new JsonArray();
        if (tids.Count == 0) return r;
        using var c = new SqlConnection(cs); c.Open();
        var lista = string.Join(",", tids.Select((_, i) => "@t" + i));
        void Par(SqlCommand k)
        {
            for (var i = 0; i < tids.Count; i++) k.Parameters.Add("@t" + i, SqlDbType.VarChar, 12).Value = tids[i];
            k.Parameters.Add("@d", SqlDbType.DateTime2).Value = desde; k.Parameters.Add("@h", SqlDbType.DateTime2).Value = hasta;
        }
        // Cambios de configuración (versiones con cambios que empezaron en el rango).
        using (var k = new SqlCommand($@"SELECT t.tid, v.desde, v.cambios FROM catalogo.tag_version v JOIN catalogo.tag t ON t.num = v.num
                                          WHERE t.tid IN ({lista}) AND v.cambios IS NOT NULL AND v.desde BETWEEN @d AND @h ORDER BY v.desde", c))
        {
            Par(k);
            using var rd = k.ExecuteReader();
            while (rd.Read())
            {
                var campos = (JsonNode.Parse(rd.GetString(2)) as JsonArray ?? new()).OfType<JsonObject>()
                    .Select(x => $"{(string?)x["campo"]}: {(string?)x["antes"] ?? "(vacío)"} → {(string?)x["despues"] ?? "(vacío)"}").ToList();
                r.Add(new JsonObject { ["t"] = Fecha.Texto(rd.GetDateTime(1)), ["tipo"] = "cambio", ["tid"] = rd.GetString(0), ["texto"] = "Cambio de configuración · " + string.Join("; ", campos) });
            }
        }
        // Alertas que incluyen alguno de los tags (el detalle guarda los TG- de sus tags).
        var likes = string.Join(" OR ", tids.Select((_, i) => $"a.detalle LIKE '%\"tid\":\"' + @t{i} + '\"%'"));
        using (var k = new SqlCommand($@"SELECT a.creada, a.tipo, a.titulo, a.detalle FROM gestion.alerta a WHERE a.creada BETWEEN @d AND @h AND ({likes}) ORDER BY a.creada", c))
        {
            Par(k);
            using var rd = k.ExecuteReader();
            while (rd.Read())
            {
                var det = rd.GetString(3);
                foreach (var tid in tids.Where(x => det.Contains($"\"tid\":\"{x}\"", StringComparison.Ordinal)))
                    r.Add(new JsonObject { ["t"] = Fecha.Texto(rd.GetDateTime(0)), ["tipo"] = "alerta", ["tid"] = tid,
                        ["texto"] = $"Alerta de {(TipoAlerta.TryGetValue(rd.GetString(1), out var n) ? n.ToLowerInvariant() : rd.GetString(1))} · {rd.GetString(2)}" });
            }
        }
        return r;
    }
}
