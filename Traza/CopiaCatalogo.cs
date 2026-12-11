// TRAZA · copia del catálogo para las Estaciones sin conexión (11-12-2026).
// Las laptops de los técnicos no siempre llegan a TRAZA. Este servicio arma, cada IntervaloMin, una copia de TODO lo que la Estación consulta
// (tags, rondas, sensores, patrones, configuración de cada tag…) tal como se lo respondería TRAZA a cada técnico, y la deja en la carpeta
// sincronizada de SharePoint:  <Carpeta>\copia_traza.json.gz
// La Estación, cuando TRAZA no responde, contesta esas mismas consultas desde la copia (y las pruebas salen por Envios, ver Importador.cs).
// Las consultas van a este mismo TRAZA por localhost con la identidad de cada técnico (la misma clave interna del importador).
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

public sealed class CopiaCfg
{
    public bool Activo { get; set; }
    public string Carpeta { get; set; } = "";       // ...\DIPE - Documentos\TRAZA\Catalogo
    public int IntervaloMin { get; set; } = 60;
}

public sealed class CopiaCatalogo(CopiaCfg cfg, string urlLocal, Func<List<string>> tecnicos, ILogger<CopiaCatalogo> log) : BackgroundService
{
    public const string Archivo = "copia_traza.json.gz";
    public const int LimiteRecientes = 1500;   // igual que CopiaTraza en la Estación
    public string Estado { get; private set; } = "sin generar";

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        log.LogInformation("Copia del catálogo: {c} cada {m} min", cfg.Carpeta, cfg.IntervaloMin);
        try { await Task.Delay(TimeSpan.FromSeconds(45), ct); } catch (OperationCanceledException) { return; }
        while (!ct.IsCancellationRequested)
        {
            try { await Generar(ct); }
            catch (Exception e) when (e is not OperationCanceledException) { Estado = "Error: " + e.Message; log.LogWarning(e, "Copia del catálogo"); }
            try { await Task.Delay(TimeSpan.FromMinutes(Math.Max(10, cfg.IntervaloMin)), ct); } catch (OperationCanceledException) { }
        }
    }

    /* Clave de una consulta: ruta + parámetros ordenados (la Estación la arma igual: CopiaTraza.Clave). */
    public static string Clave(string rutaConQuery)
    {
        var i = rutaConQuery.IndexOf('?');
        var ruta = (i < 0 ? rutaConQuery : rutaConQuery[..i]).Trim('/');
        if (i < 0) return ruta;
        var ps = rutaConQuery[(i + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => { var j = p.IndexOf('='); return (k: Uri.UnescapeDataString((j < 0 ? p : p[..j]).Replace('+', ' ')), v: j < 0 ? "" : Uri.UnescapeDataString(p[(j + 1)..].Replace('+', ' '))); })
            .OrderBy(p => p.k, StringComparer.Ordinal).ThenBy(p => p.v, StringComparer.Ordinal);
        return ruta + "?" + string.Join("&", ps.Select(p => Uri.EscapeDataString(p.k) + "=" + Uri.EscapeDataString(p.v)));
    }

    async Task Generar(CancellationToken ct)
    {
        if (!Directory.Exists(cfg.Carpeta)) Directory.CreateDirectory(cfg.Carpeta);
        var tecs = tecnicos().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (tecs.Count == 0) { Estado = "No hay técnicos en TRAZA: no se genera la copia."; return; }
        var inicio = DateTime.Now;
        using var h = new HttpClientHandler { UseDefaultCredentials = true };
        using var http = new HttpClient(h) { BaseAddress = new Uri(urlLocal.TrimEnd('/') + "/"), Timeout = TimeSpan.FromMinutes(2) };
        http.DefaultRequestHeaders.Add(ImportadorSharePoint.CabeceraClave, ImportadorSharePoint.ClaveInterna);
        int n = 0, fallas = 0; var detalle = new JsonArray();

        async Task<JsonNode?> Pedir(string cuenta, string ruta, JsonObject destino)
        {
            ct.ThrowIfCancellationRequested();
            using var req = new HttpRequestMessage(HttpMethod.Get, ruta);
            req.Headers.Add(ImportadorSharePoint.CabeceraCuenta, cuenta);
            using var r = await http.SendAsync(req, ct);
            var txt = await r.Content.ReadAsStringAsync(ct);
            if (!r.IsSuccessStatusCode) { fallas++; if (detalle.Count < 300) detalle.Add($"{(int)r.StatusCode} {ruta}"); return null; }
            JsonNode? j; try { j = JsonNode.Parse(txt); } catch (JsonException) { fallas++; return null; }
            destino[Clave(ruta)] = j; n++;
            return j;
        }
        static IEnumerable<string> Textos(JsonNode? arr, string campo) =>
            (arr as JsonArray ?? []).Select(x => x?[campo]?.ToString()).Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!).Distinct();
        static string E(string s) => Uri.EscapeDataString(s);

        // Lo común se consulta como el primer técnico (lo que ve un técnico); «yo» y «mis rondas», como cada uno.
        var comun = new JsonObject(); var t0 = tecs[0];
        // ---- Presión (cp) ----
        var centralesCp = await Pedir(t0, "cp/api/centrales", comun);
        foreach (var r in new[] { "cp/api/patrones", "cp/api/plantillas", "cp/api/rondas?cerradas=true" }) await Pedir(t0, r, comun);
        var rondasCp = await Pedir(t0, "cp/api/rondas", comun);
        foreach (var id in Textos(rondasCp, "id")) await Pedir(t0, $"cp/api/rondas/{E(id)}", comun);
        var tidsCp = new HashSet<string>();
        foreach (var c in Textos(centralesCp, "central").Concat(Textos(centralesCp, "codigo")).Concat((centralesCp as JsonArray ?? []).Where(x => x is JsonValue).Select(x => x!.ToString())).Distinct())
        {
            var ts = await Pedir(t0, $"cp/api/tags?central={E(c)}&q=", comun);
            foreach (var tid in Textos(ts, "tid")) tidsCp.Add(tid);
        }
        foreach (var tid in tidsCp)
        {
            var cfgTag = await Pedir(t0, $"cp/api/tags/{E(tid)}/configuracion", comun);
            if (cfgTag?["sensor"]?["id"]?.ToString() is string sid && !comun.ContainsKey(Clave($"cp/api/sensores/{sid}"))) await Pedir(t0, $"cp/api/sensores/{E(sid)}", comun);
        }
        foreach (var tipo in new[] { "transmisor", "presostato" }) await Pedir(t0, $"cp/api/sensores?libres=true&tipo={tipo}", comun);
        // ---- Temperatura (ct) ----
        var centralesCt = await Pedir(t0, "ct/api/centrales", comun);
        foreach (var r in new[] { "ct/api/patrones", "ct/api/rondas", "ct/api/rondas?cerradas=true", "ct/api/sensores?libres=true" }) await Pedir(t0, r, comun);
        var sensoresCt = await Pedir(t0, "ct/api/sensores", comun);
        foreach (var sid in Textos(sensoresCt, "id")) await Pedir(t0, $"ct/api/sensores/{E(sid)}", comun);
        var tidsCt = new HashSet<string>();
        foreach (var c in Textos(centralesCt, "central").Concat(Textos(centralesCt, "codigo")).Concat((centralesCt as JsonArray ?? []).Where(x => x is JsonValue).Select(x => x!.ToString())).Distinct())
        {
            var ts = await Pedir(t0, $"ct/api/tags?central={E(c)}", comun);
            comun[Clave($"ct/api/tags?central={E(c)}&q=")] = ts?.DeepClone();
            foreach (var tid in Textos(ts, "tid")) tidsCt.Add(tid);
            await Pedir(t0, $"ct/api/pruebas?central={E(c)}&simuladas=true&limite=2000", comun);
        }
        foreach (var tid in tidsCt) { await Pedir(t0, $"ct/api/tags/{E(tid)}", comun); await Pedir(t0, $"ct/api/tags/{E(tid)}/asignacion", comun); }
        // ---- Últimas pruebas (la Estación muestra la revisión del ingeniero de las que envió: pruebas?ids=…) ----
        foreach (var r in new[] { $"cp/api/pruebas?limite={LimiteRecientes}", $"ct/api/pruebas?limite={LimiteRecientes}" }) await Pedir(t0, r, comun);
        // ---- Por técnico ----
        var porCuenta = new JsonObject();
        foreach (var t in tecs)
        {
            var o = new JsonObject();
            foreach (var r in new[] { "cp/api/yo", "ct/api/yo", "ct/api/mis-rondas" }) await Pedir(t, r, o);
            porCuenta[Acceso.Corta(t)] = o;
        }
        var copia = new JsonObject
        {
            ["version"] = 1, ["generada"] = DateTimeOffset.Now.ToString("o"), ["consultas"] = n, ["fallas"] = fallas,
            ["fallas_detalle"] = detalle, ["comun"] = comun, ["por_cuenta"] = porCuenta,
        };
        var destino = Path.Combine(cfg.Carpeta, Archivo);
        await using (var fs = File.Create(destino + ".tmp"))
        await using (var gz = new GZipStream(fs, CompressionLevel.Optimal))
            await gz.WriteAsync(Encoding.UTF8.GetBytes(copia.ToJsonString()), ct);
        File.Move(destino + ".tmp", destino, true);
        Estado = $"Generada {DateTime.Now:dd/MM HH:mm}: {n} consultas, {fallas} fallas, {tecs.Count} técnicos, {(DateTime.Now - inicio).TotalSeconds:0} s, {new FileInfo(destino).Length / 1024} KB";
        log.LogInformation("Copia del catálogo: {e}", Estado);
    }
}
