// TRAZA · T3 · lectura de calibraciones desde el Gestor CT (solo GET, por su API, con la cuenta de Windows del proceso).
// Hasta la etapa T6 el Gestor CT sigue con su propio servidor y su base; TRAZA nunca abre esa base.
// - Estado de calibración de los tags de temperatura (sensor instalado, última aprobada, vence): caché de 5 minutos.
// - Detalle de un tag (datos del sensor, su historial y pruebas) y de una prueba (puntos y muestras, para su gráfica).
using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

public sealed class Calibraciones(string url)
{
    readonly HttpClient http = new(new HttpClientHandler { UseDefaultCredentials = true, PreAuthenticate = true })
    { BaseAddress = new Uri(url.TrimEnd('/') + "/"), Timeout = TimeSpan.FromSeconds(10) };
    readonly SemaphoreSlim una = new(1, 1);
    JsonObject? estados; DateTime estadosHora;
    public string Url => url;

    public sealed class SinGestorCT(string m) : Exception(m);

    async Task<JsonNode?> Get(string ruta, CancellationToken ct)
    {
        HttpResponseMessage r;
        try { r = await http.GetAsync(ruta, ct); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { throw new SinGestorCT("El Gestor CT no responde (" + url + ")."); }
        using (r)
        {
            if (r.StatusCode == HttpStatusCode.NotFound) return null;
            if (r.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) throw new SinGestorCT("El Gestor CT no le da acceso a la cuenta de TRAZA.");
            if (!r.IsSuccessStatusCode) throw new SinGestorCT($"El Gestor CT respondió {(int)r.StatusCode}.");
            return JsonNode.Parse(await r.Content.ReadAsStringAsync(ct));
        }
    }

    /* Estado de calibración por TG- (solo los tags que lleva el Gestor CT). */
    public async Task<JsonObject> Estados(CancellationToken ct)
    {
        if (estados != null && DateTime.UtcNow - estadosHora < TimeSpan.FromMinutes(5)) return estados;
        await una.WaitAsync(ct);
        try
        {
            if (estados != null && DateTime.UtcNow - estadosHora < TimeSpan.FromMinutes(5)) return estados;
            var o = new JsonObject();
            if (await Get("api/tags", ct) is JsonArray a)
                foreach (var t in a.OfType<JsonObject>())
                {
                    var tid = (string?)t["tid"]; if (tid == null) continue;
                    var e = new JsonObject();
                    foreach (var k in new[] { "con_sensor", "sensor_serie", "sensor_tipo", "sensor_fabricante", "sensor_modelo", "sensor_clase", "estado_cal", "ultima_aprobada", "ultima_prueba", "vence", "dias_para_vencer", "aplica", "pendientes",
                        "ultima_aprobada_id", "ultimo_resultado", "ultima_clase_objetivo", "ultima_clase_alcanzada", "ultimo_error_max" })
                        e[k] = t[k]?.DeepClone();
                    o[tid] = e;
                }
            estados = o; estadosHora = DateTime.UtcNow;
            return o;
        }
        finally { una.Release(); }
    }

    /* Un tag: su estado, los datos del sensor y su historial (28-12-2026), y sus pruebas (más nuevas primero). */
    public async Task<JsonObject?> Tag(string tid, CancellationToken ct)
    {
        if (!Regex.IsMatch(tid, "^TG-[0-9]{6}$")) return null;
        if (await Get("api/tags/" + tid, ct) is not JsonObject o) return null;
        var pruebas = new JsonArray();
        foreach (var p in (o["pruebas"] as JsonArray ?? new()).OfType<JsonObject>())
        {
            var x = new JsonObject();
            foreach (var k in new[] { "id", "tipo", "inicio", "fin", "resultado", "estado", "simulada", "clase_objetivo", "n_puntos", "tecnico_nombre", "revisor_nombre", "revisada", "ronda_nombre", "sensor_serie", "sensor_modelo", "terminacion" })
                x[k] = p[k]?.DeepClone();
            pruebas.Add(x);
        }
        return new JsonObject { ["url"] = url, ["tag"] = o["tag"]?.DeepClone(), ["sensor"] = o["sensor"]?.DeepClone(), ["historial"] = o["historial"]?.DeepClone(), ["pruebas"] = pruebas };
    }

    /* Una prueba: resumen, sensor, puntos y muestras (para la gráfica). */
    public async Task<JsonObject?> Prueba(string id, CancellationToken ct)
    {
        if (!Guid.TryParse(id, out var g)) return null;
        if (await Get($"api/pruebas/{g:D}?muestras=true", ct) is not JsonObject o) return null;
        var p = o["prueba"] as JsonObject;
        var resumen = new JsonObject();
        if (p != null)
            foreach (var k in new[] { "id", "tipo", "tid", "tag_nombre", "central", "inicio", "fin", "resultado", "estado", "simulada", "clase_objetivo", "n_puntos", "tecnico_nombre", "revisor_nombre", "revisada", "ronda_nombre", "observaciones", "terminacion" })
                resumen[k] = p[k]?.DeepClone();
        var muestras = new JsonArray();
        foreach (var m in (o["muestras"] as JsonArray ?? new()).OfType<JsonObject>())
            muestras.Add(new JsonObject { ["hora"] = m["hora"]?.DeepClone(), ["t"] = m["t"]?.DeepClone(), ["consigna"] = m["consigna"]?.DeepClone(), ["t_ref"] = m["t_ref"]?.DeepClone(), ["t_sen"] = m["t_sen"]?.DeepClone() });
        return new JsonObject { ["url"] = url, ["prueba"] = resumen, ["sensor"] = o["sensor"]?.DeepClone(), ["puntos"] = o["puntos"]?.DeepClone(), ["muestras"] = muestras };
    }
}
