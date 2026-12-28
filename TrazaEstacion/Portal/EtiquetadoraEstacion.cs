// TRAZA Estación · Etiquetadora (fase 1, 16-12-2026). La misma herramienta de TRAZA, en el menú de la Estación:
//  - plantillas, búsqueda de tags y datos de cada tag vienen de TRAZA (/api/etiquetas/…); las plantillas se guardan en
//    datos\etiquetas_plantillas.json para seguir imprimiendo aunque TRAZA no responda;
//  - la vista previa y la impresión las hace ESTE proceso con el motor compartido (Traza\Etiquetadora\MotorEtiquetas.cs),
//    en la impresora de etiquetas de esta PC; la constancia se deja en el historial de TRAZA.
// Las respuestas van con los nombres de TRAZA (plantilla_id, ancho_mm…), así la página es igual en los dos lados.
using System.Runtime.Versioning;
using System.Text.Json;
using Etiquetado;
using TrazaEstacion.Portal;

[SupportedOSPlatform("windows")]
public static class EtiquetadoraEstacion
{
    static readonly JsonSerializerOptions Snake = new(JsonSerializerDefaults.Web) { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    public static void Mapear(WebApplication app, ClienteTraza traza, CatalogoTags catalogo, string carpetaDatos, string impresoraPorDefecto)
    {
        var cache = Path.Combine(carpetaDatos, "etiquetas_plantillas.json");

        // Copias en memoria por unos segundos: las miniaturas piden lo mismo varias veces a la vez.
        var memPl = (Hasta: DateTime.MinValue, L: new List<PlantillaEtiqueta>());
        var memDatos = new System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime Hasta, Task<Dictionary<string, string?>?> T)>();
        async Task<List<PlantillaEtiqueta>> Plantillas()
        {
            if (DateTime.UtcNow < memPl.Hasta) return memPl.L;
            var l = await PlantillasTraza(); memPl = (DateTime.UtcNow.AddSeconds(20), l); return l;
        }
        async Task<List<PlantillaEtiqueta>> PlantillasTraza()
        {
            try
            {
                var (st, _, b) = await traza.Reenviar("GET", "api/etiquetas/plantillas", null);
                if (st == 200) { Directory.CreateDirectory(carpetaDatos); await File.WriteAllBytesAsync(cache, b); return JsonSerializer.Deserialize<List<PlantillaEtiqueta>>(b, Snake) ?? []; }
            }
            catch { }
            return File.Exists(cache) ? JsonSerializer.Deserialize<List<PlantillaEtiqueta>>(await File.ReadAllBytesAsync(cache), Snake) ?? [] : [];
        }
        Task<Dictionary<string, string?>?> Datos(string tid)
        {
            var e = memDatos.AddOrUpdate(tid, _ => (DateTime.UtcNow.AddSeconds(20), DatosTraza(tid)), (_, v) => DateTime.UtcNow < v.Hasta ? v : (DateTime.UtcNow.AddSeconds(20), DatosTraza(tid)));
            return e.T;
        }
        async Task<Dictionary<string, string?>?> DatosTraza(string tid)
        {
            var (st, _, b) = await traza.Reenviar("GET", "api/etiquetas/datos/" + Uri.EscapeDataString(tid), null);
            return st == 200 ? JsonSerializer.Deserialize<Dictionary<string, string?>>(b) : null;
        }
        async Task Puente(HttpContext ctx, string ruta)
        {
            var (st, tipo, b) = await traza.Reenviar("GET", ruta + ctx.Request.QueryString, null);
            ctx.Response.StatusCode = st; ctx.Response.ContentType = tipo; await ctx.Response.Body.WriteAsync(b);
        }
        // Arma plantilla + datos a partir de lo que manda la página: { plantilla_id, tid, valores, impresora, copias }.
        // Datos de un tag + las correcciones que mandó la página.
        async Task<Dictionary<string, string?>> DatosCon(string? tid, JsonElement? valores)
        {
            var d = new Dictionary<string, string?>();
            if (!string.IsNullOrWhiteSpace(tid))
            {
                // 28-12-2026: los datos del tag salen de la lista de esta PC (sirve aunque TRAZA no responda); de TRAZA, los de la verificación.
                if (catalogo.Tag(tid) is { } t)
                    foreach (var (k, val) in new (string, string?)[] { ("tid", t.Tid), ("tag", t.Tag), ("descripcion", t.Descripcion), ("central", t.Central), ("unidad", t.Unidad) })
                        d[k] = val;
                try { if (await Datos(tid) is { } x) foreach (var (k, val) in x) if (!string.IsNullOrWhiteSpace(val) || !d.ContainsKey(k)) d[k] = val; } catch { }
                d.TryAdd("tid", tid);
            }
            if (valores is { ValueKind: JsonValueKind.Object } v)
                foreach (var kv in v.EnumerateObject()) if (CamposEtiqueta.Lista.Any(c => c.Clave == kv.Name)) d[kv.Name] = kv.Value.ValueKind == JsonValueKind.String ? kv.Value.GetString()?.Trim() : null;
            return d;
        }
        async Task<PlantillaEtiqueta?> PlantillaDe(JsonElement p)
        {
            var id = p.TryGetProperty("plantilla_id", out var x) && x.ValueKind == JsonValueKind.Number ? x.GetInt64() : 0;
            return (await Plantillas()).FirstOrDefault(q => q.Id == id);
        }
        const string SinPlantilla = "No existe esa plantilla (o TRAZA no responde y no hay copia guardada).";
        static string? Txt(JsonElement p, string k) => p.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString()) ? v.GetString() : null;
        async Task Constancia(PlantillaEtiqueta pl, string imp, int copias, List<Dictionary<string, string?>> ds, string origen)
        {
            try
            {
                var cuerpo = JsonSerializer.SerializeToUtf8Bytes(new { plantilla_id = pl.Id, plantilla = pl.Nombre, impresora = imp, copias, cantidad = ds.Count,
                    tags = string.Join(",", ds.Select(d => d.GetValueOrDefault("tid"))), datos = ds, origen, plantilla_def = JsonSerializer.SerializeToElement(pl, Snake) });
                await traza.Reenviar("POST", "api/etiquetas/historial", cuerpo);
            }
            catch { /* si TRAZA no responde, la etiqueta igual salió */ }
        }

        // Diseñador (fase 3): se guarda en TRAZA; aquí solo se pasa el pedido y se olvida la copia en memoria.
        async Task Escribir(HttpContext ctx, string ruta)
        {
            using var ms = new MemoryStream(); await ctx.Request.Body.CopyToAsync(ms);
            var (st, tipo, b) = await traza.Reenviar("POST", ruta, ms.ToArray());
            if (st == 200) memPl.Hasta = DateTime.MinValue;
            ctx.Response.StatusCode = st; ctx.Response.ContentType = tipo; await ctx.Response.Body.WriteAsync(b);
        }
        app.MapGet("/api/etiquetadora/disenador", (HttpContext ctx) => Puente(ctx, "api/etiquetas/disenador"));
        app.MapPost("/api/etiquetadora/plantillas", (HttpContext ctx) => Escribir(ctx, "api/etiquetas/plantillas"));
        app.MapPost("/api/etiquetadora/plantillas/{id:long}/eliminar", (HttpContext ctx, long id) => Escribir(ctx, $"api/etiquetas/plantillas/{id}/eliminar"));
        app.MapPost("/api/etiquetadora/plantillas/{id:long}/oficial", (HttpContext ctx, long id) => Escribir(ctx, $"api/etiquetas/plantillas/{id}/oficial"));
        app.MapGet("/api/etiquetadora/plantillas", async () => Results.Json(await Plantillas(), Snake));
        // 28-12-2026: búsqueda y filtros sobre la lista de tags de esta PC (CatalogoTags.cs), no en TRAZA.
        app.MapGet("/api/etiquetadora/tags", (string? q, string? central, string? unidad, string? magnitud, int? limite) => Results.Json(catalogo.Buscar(q, central, unidad, magnitud, limite)));
        app.MapGet("/api/etiquetadora/filtros", () => Results.Json(catalogo.Filtros()));
        app.MapGet("/api/etiquetadora/lista", () => Results.Json(catalogo.EstadoLista()));
        app.MapGet("/api/etiquetadora/historial", (HttpContext ctx) => Puente(ctx, "api/etiquetas/historial"));
        app.MapGet("/api/etiquetadora/datos/{tid}", (HttpContext ctx, string tid) => Puente(ctx, "api/etiquetas/datos/" + Uri.EscapeDataString(tid)));
        // Rondas y sus tags (de temperatura y de presión) para «Tags de una ronda».
        app.MapGet("/api/etiquetadora/rondas", (HttpContext ctx) => Puente(ctx, "ct/api/rondas?cerradas=true"));
        app.MapGet("/api/etiquetadora/rondas/{id:long}/{mag}", (HttpContext ctx, long id, string mag) => Puente(ctx, (mag == "presion" ? "cp" : "ct") + "/api/rondas/" + id));
        app.MapGet("/api/etiquetadora/impresoras", () =>
        {
            // 28-12-2026: se consultan solo las de etiquetas (las de red, como la virtual de la Cooperativa, tardaban segundos).
            var l = MotorEtiquetas.Impresoras(n => MotorEtiquetas.EsEtiquetadora(n) || n == impresoraPorDefecto);
            return Results.Json(new { porDefecto = impresoraPorDefecto, impresoras = l }, Snake);
        });
        app.MapPost("/api/etiquetadora/vista", async (HttpContext ctx, JsonElement p) =>
        {
            var pl = p.TryGetProperty("plantilla", out var bo) && bo.ValueKind == JsonValueKind.Object ? bo.Deserialize<PlantillaEtiqueta>(Snake) : await PlantillaDe(p);   // plantilla = diseño sin guardar
            if (pl == null) return Results.Json(new { error = SinPlantilla }, statusCode: 400);
            if (MotorEtiquetas.Revisar(pl, false) is { } malo) return Results.Json(new { error = malo }, statusCode: 400);
            var d = await DatosCon(Txt(p, "tid"), p.TryGetProperty("valores", out var v) ? v : null);
            var (png, letra, avisos) = MotorEtiquetas.Png(pl, d);
            ctx.Response.Headers["X-Letra-Min"] = letra.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
            ctx.Response.Headers["X-Avisos"] = Uri.EscapeDataString(string.Join("\n", avisos.Distinct()));
            return Results.File(png, "image/png");
        });
        // Una etiqueta (tid) o varias (tids, con valores_por_tag): un solo trabajo en la cola de Windows.
        app.MapPost("/api/etiquetadora/imprimir", async (JsonElement p) =>
        {
            if (await PlantillaDe(p) is not { } pl) return Results.Json(new { error = SinPlantilla }, statusCode: 400);
            var tids = p.TryGetProperty("tids", out var ts) && ts.ValueKind == JsonValueKind.Array ? ts.EnumerateArray().Select(x => x.GetString() ?? "").ToList() : [Txt(p, "tid") ?? ""];
            if (tids.Count == 0) tids = [""];
            if (tids.Count > 300) return Results.Json(new { error = "Como máximo 300 etiquetas por trabajo." }, statusCode: 400);
            var porTag = p.TryGetProperty("valores_por_tag", out var vp) && vp.ValueKind == JsonValueKind.Object ? vp : (JsonElement?)null;
            var ds = new List<Dictionary<string, string?>>();
            foreach (var tid in tids)
            {
                JsonElement? val = porTag is { } o && o.TryGetProperty(tid, out var vt) ? vt : tids.Count == 1 && p.TryGetProperty("valores", out var v1) ? v1 : null;
                ds.Add(await DatosCon(tid, val));
            }
            var imp = Txt(p, "impresora") ?? impresoraPorDefecto;
            var copias = p.TryGetProperty("copias", out var c) && c.TryGetInt32(out var n) ? n : 1;
            try
            {
                var avisos = await MotorEtiquetas.Imprimir(imp, pl, ds.Cast<IReadOnlyDictionary<string, string?>>().ToList(), copias,
                    ds.Count == 1 ? $"{pl.Nombre} · {ds[0].GetValueOrDefault("tag") ?? ds[0].GetValueOrDefault("tid")}" : $"{pl.Nombre} · {ds.Count} etiquetas");
                await Constancia(pl, imp, copias, ds, "Estación");
                return Results.Json(new { ok = true, avisos, cantidad = ds.Count });
            }
            catch (Exception ex) { return Results.Json(new { error = ex.Message }, statusCode: 409); }
        });
        // Reimprimir desde el historial: los mismos datos que se imprimieron (los guarda TRAZA), en esta impresora.
        app.MapPost("/api/etiquetadora/historial/{id:long}/reimprimir", async (long id, JsonElement p) =>
        {
            var (st, _, b) = await traza.Reenviar("GET", "api/etiquetas/historial/" + id, null);
            if (st != 200) return Results.Json(new { error = st == 404 ? "No existe esa impresión." : "TRAZA no responde: no se puede leer el historial." }, statusCode: st == 404 ? 404 : 502);
            using var j = JsonDocument.Parse(b); var r = j.RootElement;
            var pid = r.GetProperty("plantilla_id").GetInt64(); var pn = r.GetProperty("plantilla").GetString();
            var pls = await Plantillas();
            // El diseño con el que se imprimió; las impresiones viejas no lo tienen y usan la plantilla actual.
            var pl = (r.TryGetProperty("plantilla_def", out var pd) && pd.ValueKind == JsonValueKind.Object ? pd.Deserialize<PlantillaEtiqueta>(Snake) : null) ?? pls.FirstOrDefault(q => q.Id == pid) ?? pls.FirstOrDefault(q => q.Nombre == pn);
            if (pl == null) return Results.Json(new { error = $"La plantilla «{pn}» ya no existe." }, statusCode: 409);
            var ds = JsonSerializer.Deserialize<List<Dictionary<string, string?>>>(r.GetProperty("datos").GetRawText()) ?? [];
            var imp = Txt(p, "impresora") ?? (r.TryGetProperty("impresora", out var ri) ? ri.GetString() : null) ?? impresoraPorDefecto;
            var copias = p.TryGetProperty("copias", out var c) && c.TryGetInt32(out var n) ? n : r.GetProperty("copias").GetInt32();
            try
            {
                var avisos = await MotorEtiquetas.Imprimir(imp, pl, ds.Cast<IReadOnlyDictionary<string, string?>>().ToList(), copias, $"Reimpresión · {pl.Nombre} · {ds.Count} etiqueta(s)");
                await Constancia(pl, imp, copias, ds, "Estación (reimpresión)");
                return Results.Json(new { ok = true, avisos, cantidad = ds.Count });
            }
            catch (Exception ex) { return Results.Json(new { error = ex.Message }, statusCode: 409); }
        });
    }
}