// TRAZA Estación · modo aislado (11-12-2026).
// Con Traza:Aislado=true la Estación NUNCA se conecta a TRAZA: las consultas (tags, rondas, sensores, patrones, «yo»…) se contestan con la
// copia que TRAZA deja cada hora en SharePoint (...\DIPE - Documentos\TRAZA\Catalogo\copia_traza.json.gz, ver Traza\CopiaCatalogo.cs) y las
// pruebas y descartes salen por ...\TRAZA\Envios\<cuenta> (BuzonSharePoint). Los cambios en TRAZA (sensores, plantillas, presostatos…) no se
// pueden hacer desde una Estación aislada: se hacen en TRAZA.
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TrazaEstacion.Portal;

public sealed class CopiaTraza(BuzonSharePoint sp, ConfigTraza cfg)
{
    readonly object lk = new();
    JsonObject? comun, porCuenta;
    DateTime leidaDe;          // fecha del archivo que está en memoria
    string? generada, error;

    public string? Archivo => sp.Envios is string e && Path.GetDirectoryName(e.TrimEnd('\\', '/')) is string traza
        ? Path.Combine(traza, "Catalogo", "copia_traza.json.gz") : null;
    string Cuenta => (string.IsNullOrWhiteSpace(cfg.UsuarioDesarrollo) ? Environment.UserName : cfg.UsuarioDesarrollo).Split('\\')[^1].ToLowerInvariant();

    /* Lee la copia si cambió en disco (OneDrive la reemplaza cada hora). */
    bool Cargar()
    {
        lock (lk)
        {
            var a = Archivo;
            if (a == null) { error = "No se encontró la carpeta DIPE - Documentos\\TRAZA sincronizada en esta laptop (OneDrive)."; return comun != null; }
            if (!File.Exists(a)) { error = $"Todavía no hay copia de TRAZA en {Path.GetDirectoryName(a)} (¿OneDrive terminó de sincronizar?)."; return comun != null; }
            var m = File.GetLastWriteTimeUtc(a);
            if (comun != null && m == leidaDe) return true;
            try
            {
                using var fs = new FileStream(a, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var gz = new GZipStream(fs, CompressionMode.Decompress);
                var raiz = JsonNode.Parse(gz)!.AsObject();
                comun = raiz["comun"]!.AsObject(); porCuenta = raiz["por_cuenta"]!.AsObject();
                generada = raiz["generada"]?.ToString(); leidaDe = m; error = null;
            }
            catch (Exception ex) { error = "No se pudo leer la copia de TRAZA: " + ex.Message; }
            return comun != null;
        }
    }

    public object Estado()
    {
        Cargar();
        DateTimeOffset? g = DateTimeOffset.TryParse(generada, out var d) ? d : null;
        return new { archivo = Archivo, generada = g, horas = g is DateTimeOffset x ? Math.Round((DateTimeOffset.Now - x).TotalHours, 1) : (double?)null, cuenta = Cuenta, error };
    }

    /* Clave de una consulta: ruta + parámetros ordenados. Igual que CopiaCatalogo.Clave en TRAZA. */
    public static string Clave(string rutaConQuery)
    {
        var i = rutaConQuery.IndexOf('?');
        var ruta = (i < 0 ? rutaConQuery : rutaConQuery[..i]).Trim('/');
        if (i < 0) return ruta;
        var ps = Parametros(rutaConQuery[(i + 1)..]).OrderBy(p => p.k, StringComparer.Ordinal).ThenBy(p => p.v, StringComparer.Ordinal);
        return ruta + "?" + string.Join("&", ps.Select(p => Uri.EscapeDataString(p.k) + "=" + Uri.EscapeDataString(p.v)));
    }
    static List<(string k, string v)> Parametros(string query) => query.Split('&', StringSplitOptions.RemoveEmptyEntries)
        .Select(p => { var j = p.IndexOf('='); return (Uri.UnescapeDataString((j < 0 ? p : p[..j]).Replace('+', ' ')), j < 0 ? "" : Uri.UnescapeDataString(p[(j + 1)..].Replace('+', ' '))); }).ToList();

    public const int LimiteRecientes = 1500;   // igual que CopiaCatalogo en TRAZA
    static byte[] Json(object o) => JsonSerializer.SerializeToUtf8Bytes(o);

    /* Contesta un GET como lo haría TRAZA (status, cuerpo). */
    public (int status, byte[] cuerpo) Responder(string rutaConQuery)
    {
        if (!Cargar()) return (503, Json(new { error = "Estación aislada: " + error, sin_conexion = true }));
        lock (lk)
        {
            var clave = Clave(rutaConQuery);
            var ruta = clave.Split('?')[0];
            if (ruta is "cp/api/yo" or "ct/api/yo" or "ct/api/mis-rondas")
            {
                if (porCuenta![Cuenta] is JsonObject mia && mia[ruta] is JsonNode n) return (200, Json(n));
                return (403, Json(new { error = $"Su cuenta ({Cuenta}) no aparece como técnico en la copia de TRAZA ({generada}). Pida que le den el perfil de técnico en TRAZA y espere a la siguiente copia (cada hora)." }));
            }
            if (comun![clave] is JsonNode exacta) return (200, Json(exacta));
            var i = rutaConQuery.IndexOf('?');
            var ps = i < 0 ? [] : Parametros(rutaConQuery[(i + 1)..]);
            // Revisión del ingeniero de las pruebas enviadas (pruebas?ids=a,b,…): se busca en las últimas pruebas de la copia.
            if (ruta is "cp/api/pruebas" or "ct/api/pruebas" && ps.FirstOrDefault(p => p.k == "ids").v is string ids)
            {
                var set = ids.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var ult = comun[Clave(ruta + "?limite=" + LimiteRecientes)] as JsonArray ?? [];
                return (200, Json(new JsonArray(ult.Where(x => x?["id"]?.ToString() is string id && set.Contains(id)).Select(x => x!.DeepClone()).ToArray())));
            }
            // Búsquedas (q) y filtros que no están tal cual en la copia: se filtra la lista base.
            var q = ps.FirstOrDefault(p => p.k == "q").v?.Trim();
            var sinQ = ps.Where(p => p.k != "q").ToList();
            JsonArray? baseLista = null;
            foreach (var cand in new[] { Clave(ruta + "?" + string.Join("&", sinQ.Append(("q", "")).Select(p => p.Item1 + "=" + Uri.EscapeDataString(p.Item2)))),
                                         Clave(ruta + (sinQ.Count == 0 ? "" : "?" + string.Join("&", sinQ.Select(p => p.k + "=" + Uri.EscapeDataString(p.v))))), ruta })
                if (comun[cand] is JsonArray a) { baseLista = a; if (cand != ruta) sinQ.Clear(); break; }
            if (baseLista == null)
                return (404, Json(new { error = $"Estación aislada: «{rutaConQuery}» no está en la copia de TRAZA ({generada}). Si es un tag o una ronda nueva, espere a la siguiente copia (cada hora)." }));
            IEnumerable<JsonNode?> r = baseLista;
            foreach (var (k, v) in sinQ.Where(p => p.k is not ("limite" or "simuladas" or "libres" or "cerradas" or "muestras")))
                r = r.Where(x => x?[k] is not JsonNode c || string.Equals(c.ToString(), v, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrEmpty(q))
                r = r.Where(x => x is JsonObject o && o.Any(p => p.Value is JsonValue jv && jv.ToString().Contains(q, StringComparison.OrdinalIgnoreCase)));
            return (200, Json(new JsonArray(r.Select(x => x?.DeepClone()).ToArray())));
        }
    }
}
