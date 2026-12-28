// TRAZA Estación · Etiquetadora. Desde el 28-12-2026 (fase 2 de la mudanza) vive SOLO en la Estación:
//  - plantillas: las 4 fijas vienen con el programa (MotorEtiquetas.Predefinidas, ids 1 a 4) y no se cambian; las de esta PC se
//    guardan en datos\etiquetas\plantillas.json y las puede usar y cambiar cualquiera que use esta PC;
//  - tags: la lista de esta PC (CatalogoTags.cs); los datos de verificación se piden a TRAZA al imprimir y, si no responde,
//    se usa la copia de esta PC con un aviso de cuándo es;
//  - sin historial: esta PC recuerda las últimas 50 impresiones solo para reimprimirlas (datos\etiquetas\ultimas.json);
//  - la vista previa y la impresión las hace este proceso con el motor de etiquetas, en la impresora de esta PC.
// Las respuestas van en snake_case (plantilla_id, ancho_mm…), como las espera la pantalla (etiquetadora_ui.js).
using System.Runtime.Versioning;
using System.Text.Json;
using Etiquetado;
using TrazaEstacion.Portal;

[SupportedOSPlatform("windows")]
public static class EtiquetadoraEstacion
{
    static readonly JsonSerializerOptions Snake = new(JsonSerializerDefaults.Web) { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
    const int Ultimas = 50;
    const long PrimerIdPropio = 1001;
    // Campos que salen de la verificación: si la plantilla usa alguno, se avisa cuando son de la copia o cuando faltan.
    static readonly string[] CamposVerificacion = ["magnitud", "sensor", "serie", "fecha_verificacion", "vence", "resultado"];
    static readonly string[] CamposAprobacion = ["fecha_verificacion", "vence", "resultado"];
    const string AvisoSinAprobar = "Este tag no tiene una verificación aprobada: la fecha, el vencimiento o el resultado quedan vacíos. Puede escribirlos a mano.";

    public sealed class Impresion
    {
        public long Id { get; set; }
        public DateTime Cuando { get; set; }
        public long PlantillaId { get; set; }
        public string? Plantilla { get; set; }
        public string? Impresora { get; set; }
        public int Copias { get; set; } = 1;
        public int Cantidad { get; set; }
        public List<string> Tags { get; set; } = [];
        public List<Dictionary<string, string?>> Datos { get; set; } = [];
        public PlantillaEtiqueta? PlantillaDef { get; set; }
    }

    public static void Mapear(WebApplication app, ClienteTraza traza, CatalogoTags catalogo, string carpetaDatos, string impresoraPorDefecto)
    {
        var carpeta = Path.Combine(carpetaDatos, "etiquetas");
        var rutaPl = Path.Combine(carpeta, "plantillas.json");
        var rutaUlt = Path.Combine(carpeta, "ultimas.json");
        var cerrojo = new object();
        static IResult Mal(string error, int st = 400) => Results.Json(new { error }, statusCode: st);
        static string? Txt(JsonElement p, string k) => p.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString()) ? v.GetString() : null;

        /* ===== Plantillas ===== */
        var fijas = MotorEtiquetas.Predefinidas().Select((p, i) => { p.Id = i + 1; p.Oficial = true; p.Editable = false; p.Dueno = null; return p; }).ToList();
        List<PlantillaEtiqueta> Propias()
        {
            lock (cerrojo)
            {
                try { return File.Exists(rutaPl) ? JsonSerializer.Deserialize<List<PlantillaEtiqueta>>(File.ReadAllBytes(rutaPl), Snake) ?? [] : []; }
                catch (Exception ex) { app.Logger.LogWarning("No se pudo leer {r}: {m}", rutaPl, ex.Message); return []; }
            }
        }
        void GuardarPropias(List<PlantillaEtiqueta> l)
        {
            lock (cerrojo) { Directory.CreateDirectory(carpeta); File.WriteAllBytes(rutaPl + ".tmp", JsonSerializer.SerializeToUtf8Bytes(l, Snake)); File.Move(rutaPl + ".tmp", rutaPl, true); }
        }
        List<PlantillaEtiqueta> Plantillas() =>
            [.. fijas, .. Propias().Select(p => { p.Oficial = false; p.Editable = true; p.Dueno = null; return p; }).OrderBy(p => p.Nombre, StringComparer.OrdinalIgnoreCase)];
        PlantillaEtiqueta? PlantillaDe(JsonElement p)
        {
            var id = p.TryGetProperty("plantilla_id", out var x) && x.ValueKind == JsonValueKind.Number ? x.GetInt64() : 0;
            return Plantillas().FirstOrDefault(q => q.Id == id);
        }
        const string SinPlantilla = "No existe esa plantilla en esta PC.";

        /* ===== Últimas impresiones (solo para reimprimir; no es un historial) ===== */
        List<Impresion> LeerUltimas()
        {
            lock (cerrojo)
            {
                try { return File.Exists(rutaUlt) ? JsonSerializer.Deserialize<List<Impresion>>(File.ReadAllBytes(rutaUlt), Snake) ?? [] : []; }
                catch (Exception ex) { app.Logger.LogWarning("No se pudo leer {r}: {m}", rutaUlt, ex.Message); return []; }
            }
        }
        // Sin tag (etiqueta rápida): en «Últimas impresiones» se muestra el primer texto de la etiqueta.
        static string TextoLibre(PlantillaEtiqueta pl)
        {
            var t = pl.Elementos.Select(e => e.Texto?.Trim()).FirstOrDefault(x => !string.IsNullOrEmpty(x)) ?? "(sin texto)";
            return t.Length > 40 ? t[..40] + "…" : t;
        }
        void Recordar(PlantillaEtiqueta pl, string imp, int copias, List<Dictionary<string, string?>> ds)
        {
            try
            {
                lock (cerrojo)
                {
                    var l = LeerUltimas();
                    l.Insert(0, new Impresion
                    {
                        Id = (l.Count == 0 ? 0 : l.Max(x => x.Id)) + 1, Cuando = DateTime.UtcNow, PlantillaId = pl.Id, Plantilla = pl.Nombre, Impresora = imp, Copias = copias,
                        Cantidad = ds.Count, Tags = [.. ds.Select(d => d.GetValueOrDefault("tag") ?? d.GetValueOrDefault("tid") ?? TextoLibre(pl))], Datos = ds, PlantillaDef = pl,
                    });
                    if (l.Count > Ultimas) l.RemoveRange(Ultimas, l.Count - Ultimas);
                    Directory.CreateDirectory(carpeta);
                    File.WriteAllBytes(rutaUlt + ".tmp", JsonSerializer.SerializeToUtf8Bytes(l, Snake)); File.Move(rutaUlt + ".tmp", rutaUlt, true);
                }
            }
            catch (Exception ex) { app.Logger.LogWarning("No se pudo recordar la impresión: {m}", ex.Message); }   // la etiqueta igual salió
        }

        /* ===== Datos de un tag: la lista de esta PC + la verificación + lo que corrigió la página ===== */
        static HashSet<string> CamposDe(PlantillaEtiqueta? pl) =>
            pl == null ? [] : [.. pl.Elementos.SelectMany(e => System.Text.RegularExpressions.Regex.Matches(e.Texto ?? "", @"\{([a-z_]+)\}").Select(m => m.Groups[1].Value))];

        async Task<(Dictionary<string, string?> Datos, List<string> Avisos)> DatosCon(string? tid, JsonElement? valores, PlantillaEtiqueta? pl)
        {
            var d = new Dictionary<string, string?>(); var avisos = new List<string>();
            var usa = CamposDe(pl);
            if (!string.IsNullOrWhiteSpace(tid))
            {
                d["tid"] = tid;
                if (catalogo.Tag(tid) is { } t)
                    foreach (var (k, val) in new (string, string?)[] { ("tag", t.Tag), ("descripcion", t.Descripcion), ("central", t.Central), ("unidad", t.Unidad) }) d[k] = val;
                foreach (var k in CamposVerificacion) d[k] = null;
                if (pl == null || usa.Overlaps(CamposVerificacion))
                {
                    var v = await catalogo.Verificaciones();
                    if (v.Datos.TryGetValue(tid, out var x)) foreach (var (k, val) in x) d[k] = val;
                    if (pl != null && !v.Fresca)
                        avisos.Add(v.Al is { } al ? $"TRAZA no responde: los datos de verificación son de la copia de esta PC, al {al.ToLocalTime():dd/MM/yyyy HH:mm}." :
                            "TRAZA no responde y esta PC no tiene copia de los datos de verificación.");
                }
            }
            if (valores is { ValueKind: JsonValueKind.Object } vs)
                foreach (var kv in vs.EnumerateObject()) if (CamposEtiqueta.Lista.Any(c => c.Clave == kv.Name)) d[kv.Name] = kv.Value.ValueKind == JsonValueKind.String ? kv.Value.GetString()?.Trim() : null;
            if (pl != null && !string.IsNullOrWhiteSpace(tid) && CamposAprobacion.Any(k => usa.Contains(k) && string.IsNullOrWhiteSpace(d.GetValueOrDefault(k))))
                avisos.Add(AvisoSinAprobar);
            return (d, avisos);
        }

        /* ===== Diseñador: plantillas de esta PC ===== */
        app.MapGet("/api/etiquetadora/disenador", () => Results.Json(new
        {
            plantillas = Plantillas(),
            logo = new { ancho = MotorEtiquetas.LogoAnchoEtiqueta, alto = MotorEtiquetas.LogoAltoEtiqueta },
        }, Snake));
        // id = 0: nueva. Con id: cambia una de esta PC (las fijas no se cambian: se duplican).
        app.MapPost("/api/etiquetadora/plantillas", async (HttpContext ctx) =>
        {
            PlantillaEtiqueta? p;
            try { p = await JsonSerializer.DeserializeAsync<PlantillaEtiqueta>(ctx.Request.Body, Snake); } catch (JsonException) { p = null; }
            if (p == null) return Mal("La plantilla no se pudo leer.");
            p.Nombre = (p.Nombre ?? "").Trim(); p.Descripcion = string.IsNullOrWhiteSpace(p.Descripcion) ? null : p.Descripcion.Trim();
            if (MotorEtiquetas.Revisar(p, true) is { } malo) return Mal(malo);
            if (fijas.Any(f => f.Id == p.Id)) return Mal("Las plantillas fijas vienen con la Estación y no se cambian. Duplíquela para hacer una de esta PC.", 403);
            lock (cerrojo)
            {
                var l = Propias();
                p.Oficial = false; p.Editable = true; p.Dueno = null;
                if (p.Id == 0) p.Id = Math.Max(PrimerIdPropio, (l.Count == 0 ? 0 : l.Max(x => x.Id)) + 1);
                else if (l.FindIndex(x => x.Id == p.Id) is var i and >= 0) l.RemoveAt(i);
                else return Mal("No existe esa plantilla en esta PC.", 404);
                l.Add(p); GuardarPropias(l);
            }
            return Results.Json(new { id = p.Id });
        });
        app.MapPost("/api/etiquetadora/plantillas/{id:long}/eliminar", (long id) =>
        {
            if (fijas.Any(f => f.Id == id)) return Mal("Las plantillas fijas no se pueden eliminar.", 403);
            lock (cerrojo)
            {
                var l = Propias();
                if (l.RemoveAll(x => x.Id == id) == 0) return Mal("No existe esa plantilla en esta PC.", 404);
                GuardarPropias(l);
            }
            return Results.Json(new { ok = true });
        });
        app.MapGet("/api/etiquetadora/plantillas", () => Results.Json(Plantillas(), Snake));

        /* ===== Tags (lista de esta PC) ===== */
        app.MapGet("/api/etiquetadora/tags", (string? q, string? central, string? unidad, string? magnitud, int? limite) => Results.Json(catalogo.Buscar(q, central, unidad, magnitud, limite)));
        app.MapGet("/api/etiquetadora/filtros", () => Results.Json(catalogo.Filtros()));
        app.MapGet("/api/etiquetadora/lista", () => Results.Json(catalogo.EstadoLista()));
        app.MapGet("/api/etiquetadora/datos/{tid}", async (string tid) =>
            catalogo.Tag(tid) == null ? Mal("Ese tag no está en la lista de esta PC.", 404) : Results.Json((await DatosCon(tid, null, null)).Datos));
        // Rondas y sus tags (de temperatura y de presión) para «Tags de una ronda»: son de TRAZA.
        async Task Puente(HttpContext ctx, string ruta)
        {
            var (st, tipo, b) = await traza.Reenviar("GET", ruta + ctx.Request.QueryString, null);
            ctx.Response.StatusCode = st; ctx.Response.ContentType = tipo; await ctx.Response.Body.WriteAsync(b);
        }
        app.MapGet("/api/etiquetadora/rondas", (HttpContext ctx) => Puente(ctx, "ct/api/rondas?cerradas=true"));
        app.MapGet("/api/etiquetadora/rondas/{id:long}/{mag}", (HttpContext ctx, long id, string mag) => Puente(ctx, (mag == "presion" ? "cp" : "ct") + "/api/rondas/" + id));

        /* ===== Impresoras, vista previa e impresión ===== */
        app.MapGet("/api/etiquetadora/impresoras", () =>
        {
            // 28-12-2026: se consultan solo las de etiquetas (las de red, como la virtual de la Cooperativa, tardaban segundos).
            var l = MotorEtiquetas.Impresoras(n => MotorEtiquetas.EsEtiquetadora(n) || n == impresoraPorDefecto);
            return Results.Json(new { porDefecto = impresoraPorDefecto, impresoras = l }, Snake);
        });
        app.MapPost("/api/etiquetadora/vista", async (HttpContext ctx, JsonElement p) =>
        {
            var pl = p.TryGetProperty("plantilla", out var bo) && bo.ValueKind == JsonValueKind.Object ? bo.Deserialize<PlantillaEtiqueta>(Snake) : PlantillaDe(p);   // plantilla = diseño sin guardar
            if (pl == null) return Mal(SinPlantilla);
            if (MotorEtiquetas.Revisar(pl, false) is { } malo) return Mal(malo);
            var (d, avisosDatos) = await DatosCon(Txt(p, "tid"), p.TryGetProperty("valores", out var v) ? v : null, pl);
            var (png, letra, avisos) = MotorEtiquetas.Png(pl, d);
            ctx.Response.Headers["X-Letra-Min"] = letra.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
            ctx.Response.Headers["X-Avisos"] = Uri.EscapeDataString(string.Join("\n", avisosDatos.Concat(avisos).Distinct()));
            return Results.File(png, "image/png");
        });
        // Una etiqueta (tid) o varias (tids, con valores_por_tag): un solo trabajo en la cola de Windows.
        app.MapPost("/api/etiquetadora/imprimir", async (JsonElement p) =>
        {
            // 28-12-2026: «Etiqueta rápida» manda el diseño sin guardar (plantilla), como la vista previa.
            var pl = p.TryGetProperty("plantilla", out var bo) && bo.ValueKind == JsonValueKind.Object ? bo.Deserialize<PlantillaEtiqueta>(Snake) : PlantillaDe(p);
            if (pl == null) return Mal(SinPlantilla);
            if (MotorEtiquetas.Revisar(pl, false) is { } malo) return Mal(malo);
            var tids = p.TryGetProperty("tids", out var ts) && ts.ValueKind == JsonValueKind.Array ? ts.EnumerateArray().Select(x => x.GetString() ?? "").ToList() : [Txt(p, "tid") ?? ""];
            if (tids.Count == 0) tids = [""];
            if (tids.Count > 300) return Mal("Como máximo 300 etiquetas por trabajo.");
            var porTag = p.TryGetProperty("valores_por_tag", out var vp) && vp.ValueKind == JsonValueKind.Object ? vp : (JsonElement?)null;
            var ds = new List<Dictionary<string, string?>>(); var avisosDatos = new List<string>(); var sinAprobar = 0;
            foreach (var tid in tids)
            {
                JsonElement? val = porTag is { } o && o.TryGetProperty(tid, out var vt) ? vt : tids.Count == 1 && p.TryGetProperty("valores", out var v1) ? v1 : null;
                var (d, av) = await DatosCon(tid, val, pl);
                ds.Add(d);
                foreach (var a in av) if (a == AvisoSinAprobar) sinAprobar++; else avisosDatos.Add(a);
            }
            if (sinAprobar > 0) avisosDatos.Add(tids.Count == 1 ? "El tag no tiene una verificación aprobada: la etiqueta salió sin esos datos."
                : $"{sinAprobar} de {tids.Count} tags no tienen una verificación aprobada: esas etiquetas salieron sin esos datos.");
            var imp = Txt(p, "impresora") ?? impresoraPorDefecto;
            var copias = p.TryGetProperty("copias", out var c) && c.TryGetInt32(out var n) ? n : 1;
            try
            {
                var avisos = await MotorEtiquetas.Imprimir(imp, pl, ds.Cast<IReadOnlyDictionary<string, string?>>().ToList(), copias,
                    ds.Count == 1 ? $"{pl.Nombre} · {ds[0].GetValueOrDefault("tag") ?? ds[0].GetValueOrDefault("tid")}" : $"{pl.Nombre} · {ds.Count} etiquetas");
                Recordar(pl, imp, copias, ds);
                return Results.Json(new { ok = true, avisos = avisosDatos.Distinct().Concat(avisos), cantidad = ds.Count });
            }
            catch (Exception ex) { return Mal(ex.Message, 409); }
        });

        /* ===== Últimas impresiones de esta PC ===== */
        app.MapGet("/api/etiquetadora/ultimas", () => Results.Json(LeerUltimas().Select(x => new
        {
            x.Id, x.Cuando, x.PlantillaId, x.Plantilla, x.Impresora, x.Copias, x.Cantidad, Tags = x.Tags.Take(6),
        }), Snake));
        // Reimprimir: los mismos datos y el mismo diseño con que se imprimió, en esta impresora.
        app.MapPost("/api/etiquetadora/ultimas/{id:long}/reimprimir", async (long id, JsonElement p) =>
        {
            if (LeerUltimas().FirstOrDefault(x => x.Id == id) is not { } r) return Mal("Esa impresión ya no está entre las últimas de esta PC.", 404);
            var pl = r.PlantillaDef ?? Plantillas().FirstOrDefault(q => q.Id == r.PlantillaId);
            if (pl == null) return Mal($"La plantilla «{r.Plantilla}» ya no existe.", 409);
            var imp = Txt(p, "impresora") ?? r.Impresora ?? impresoraPorDefecto;
            var copias = p.TryGetProperty("copias", out var c) && c.TryGetInt32(out var n) ? n : r.Copias;
            try
            {
                var avisos = await MotorEtiquetas.Imprimir(imp, pl, r.Datos.Cast<IReadOnlyDictionary<string, string?>>().ToList(), copias, $"Reimpresión · {pl.Nombre} · {r.Datos.Count} etiqueta(s)");
                Recordar(pl, imp, copias, r.Datos);
                return Results.Json(new { ok = true, avisos, cantidad = r.Datos.Count });
            }
            catch (Exception ex) { return Mal(ex.Message, 409); }
        });
    }
}
