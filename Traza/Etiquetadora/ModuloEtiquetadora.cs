// TRAZA · Etiquetadora (fase 1, 16-12-2026): plantillas de etiquetas en la base de TRAZA (esquema «etiquetas» de GestorTags,
// no toca GestorCT ni GestorCP), datos de cada tag para llenarlas (catálogo + última verificación de temperatura o presión),
// vista previa e impresión en las impresoras de etiquetas de esta PC. La Estación usa las mismas plantillas y datos (por /api/etiquetas)
// e imprime con el mismo motor (MotorEtiquetas.cs, compartido). Ver PLAN_ETIQUETADORA.md.
using System.Runtime.Versioning;
using System.Text.Json;
using Dapper;
using Etiquetado;
using Microsoft.Data.SqlClient;

[SupportedOSPlatform("windows")]
public static partial class ModuloEtiquetadora
{
    public sealed record Usuario(string Cuenta, string Nombre, bool Tecnico, bool Admin);
    // tid = una etiqueta; tids = varias (fase 2). valores = correcciones de una etiqueta; valores_por_tag = las de cada una.
    public sealed record PedidoEtiqueta(long PlantillaId, string? Tid, Dictionary<string, string?>? Valores, string? Impresora, int? Copias,
        List<string>? Tids = null, Dictionary<string, Dictionary<string, string?>>? ValoresPorTag = null, PlantillaEtiqueta? Plantilla = null);
    public sealed record PedidoReimprimir(string? Impresora, int? Copias);
    public const int MaxEtiquetas = 300;

    static string cs = "";
    static string impresoraPorDefecto = "M511";
    static (DateTime Hasta, HashSet<string> Temp, HashSet<string> Pres) magnitudes = (DateTime.MinValue, [], []);

    public static void Mapear(WebApplication app, string conexion, string? impresora, Func<HttpContext, Usuario> usuario,
        Func<string, TagApi?> tagPorId, Func<IEnumerable<TagApi>> todos)
    {
        cs = conexion; if (!string.IsNullOrWhiteSpace(impresora)) impresoraPorDefecto = impresora;
        Esquema(app.Logger);

        // Plantillas: las oficiales y las personales del usuario (fase 3: diseñador y plantillas personales).
        app.MapGet("/api/etiquetas/plantillas", (HttpContext ctx) => { var u = usuario(ctx); return Results.Json(Plantillas(u.Cuenta, admin: u.Admin)); });
        Disenador(app, usuario);
        app.MapGet("/api/etiquetas/campos", () => Results.Json(CamposEtiqueta.Lista.Select(c => new { clave = c.Clave, nombre = c.Nombre })));

        // Filtros para elegir varios tags: centrales y unidades del catálogo.
        app.MapGet("/api/etiquetas/filtros", () =>
        {
            var l = todos().Where(t => !t.Baja).ToList();
            return Results.Json(new
            {
                centrales = l.Select(t => t.Central).Where(c => !string.IsNullOrWhiteSpace(c)).Distinct().Order(),
                unidades = l.Select(t => t.UnidadGeneradora).Where(c => !string.IsNullOrWhiteSpace(c)).Distinct().Order(),
            });
        });

        // Buscar tags: texto, central, unidad y magnitud (temperatura | presion = los que están en esa herramienta). limite: 40 por defecto.
        app.MapGet("/api/etiquetas/tags", (string? q, string? central, string? unidad, string? magnitud, int? limite) =>
        {
            var l = todos().Where(t => !t.Baja);
            if (!string.IsNullOrWhiteSpace(central)) l = l.Where(t => t.Central == central);
            if (!string.IsNullOrWhiteSpace(unidad)) l = l.Where(t => t.UnidadGeneradora == unidad);
            if (magnitud is "temperatura" or "presion")
            {
                var (temp, pres) = Magnitudes(app.Services);
                var s = magnitud == "temperatura" ? temp : pres;
                l = l.Where(t => s.Contains(t.Id));
            }
            if (!string.IsNullOrWhiteSpace(q)) l = l.Where(t => $"{t.Id} {t.Tag} {t.Descripcion}".Contains(q.Trim(), StringComparison.OrdinalIgnoreCase));
            return Results.Json(l.OrderBy(t => t.Tag).Take(Math.Clamp(limite ?? 40, 1, 2000))
                .Select(t => new { tid = t.Id, tag = t.Tag, central = t.Central, unidad = t.UnidadGeneradora, descripcion = t.Descripcion }));
        });

        // Datos del tag para llenar la plantilla (catálogo + última verificación aprobada).
        app.MapGet("/api/etiquetas/datos/{tid}", (string tid) => Datos(app.Services, tagPorId, tid) is { } d ? Results.Json(d) : Results.Json(new { error = "No existe ese tag." }, statusCode: 404));

        app.MapGet("/api/etiquetas/impresoras", () =>
        {
            var l = MotorEtiquetas.Impresoras();
            return Results.Json(new { porDefecto = impresoraPorDefecto, impresoras = l.Where(i => MotorEtiquetas.EsEtiquetadora(i.Nombre) || i.Nombre == impresoraPorDefecto) });
        });

        app.MapPost("/api/etiquetas/vista", (HttpContext ctx, PedidoEtiqueta p) =>
        {
            // plantilla = el diseño que se está editando, todavía sin guardar (fase 3).
            if (p.Plantilla != null && MotorEtiquetas.Revisar(p.Plantilla, false) is { } malo) return Results.Json(new { error = malo }, statusCode: 400);
            var (pl, d, error) = Preparar(app.Services, tagPorId, usuario(ctx).Cuenta, p, p.Plantilla);
            if (error != null) return Results.Json(new { error }, statusCode: 400);
            var (png, letra, avisos) = MotorEtiquetas.Png(pl!, d!);
            ctx.Response.Headers["X-Letra-Min"] = letra.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
            ctx.Response.Headers["X-Avisos"] = Uri.EscapeDataString(string.Join("\n", avisos.Distinct()));
            return Results.File(png, "image/png");
        });

        app.MapPost("/api/etiquetas/imprimir", async (HttpContext ctx, PedidoEtiqueta p) =>
        {
            var u = usuario(ctx);
            if (!u.Tecnico) return Results.Json(new { error = "Solo técnicos y administradores imprimen etiquetas." }, statusCode: 403);
            var pl = Plantillas(u.Cuenta, p.PlantillaId).FirstOrDefault();
            if (pl == null) return Results.Json(new { error = "No existe esa plantilla." }, statusCode: 400);
            var tids = p.Tids is { Count: > 0 } ? p.Tids : [p.Tid ?? ""];
            if (tids.Count > MaxEtiquetas) return Results.Json(new { error = $"Como máximo {MaxEtiquetas} etiquetas por trabajo." }, statusCode: 400);
            var ds = new List<Dictionary<string, string?>>();
            foreach (var tid in tids)
            {
                var (_, d, error) = Preparar(app.Services, tagPorId, u.Cuenta, p with { Tid = tid, Valores = p.ValoresPorTag?.GetValueOrDefault(tid) ?? (tids.Count == 1 ? p.Valores : null) }, pl);
                if (error != null) return Results.Json(new { error = $"{tid}: {error}" }, statusCode: 400);
                ds.Add(d!);
            }
            var imp = string.IsNullOrWhiteSpace(p.Impresora) ? impresoraPorDefecto : p.Impresora!;
            try
            {
                var avisos = await MotorEtiquetas.Imprimir(imp, pl, ds.Cast<IReadOnlyDictionary<string, string?>>().ToList(), p.Copias ?? 1,
                    ds.Count == 1 ? $"{pl.Nombre} · {ds[0].GetValueOrDefault("tag") ?? tids[0]}" : $"{pl.Nombre} · {ds.Count} etiquetas");
                Historial(u, pl, imp, p.Copias ?? 1, ds, "TRAZA");
                return Results.Json(new { ok = true, avisos, cantidad = ds.Count });
            }
            catch (Exception ex) { return Results.Json(new { error = ex.Message }, statusCode: 409); }
        });

        // Historial (fase 2): lo impreso desde TRAZA y desde la Estación, con reimpresión.
        app.MapGet("/api/etiquetas/historial", (int? limite) =>
        {
            using var c = new SqlConnection(cs);
            return Results.Json(c.Query(@"SELECT TOP (@n) id, cuando, cuenta, nombre, plantilla_id, plantilla, impresora, copias, cantidad, tags, origen
                FROM etiquetas.impresion ORDER BY id DESC", new { n = Math.Clamp(limite ?? 200, 1, 1000) })
                .Select(r => new { r.id, cuando = DateTime.SpecifyKind((DateTime)r.cuando, DateTimeKind.Utc), r.cuenta, r.nombre, r.plantilla_id, r.plantilla, r.impresora, r.copias, r.cantidad, r.origen,
                    tags = NombresTags(tagPorId, (string?)r.tags) }));
        });
        app.MapGet("/api/etiquetas/historial/{id:long}", (long id) => Impresion(id) is { } x ? Results.Json(x) : Results.Json(new { error = "No existe esa impresión." }, statusCode: 404));
        app.MapPost("/api/etiquetas/historial/{id:long}/reimprimir", async (HttpContext ctx, long id, PedidoReimprimir r) =>
        {
            var u = usuario(ctx);
            if (!u.Tecnico) return Results.Json(new { error = "Solo técnicos y administradores imprimen etiquetas." }, statusCode: 403);
            if (Impresion(id) is not { } x) return Results.Json(new { error = "No existe esa impresión." }, statusCode: 404);
            var pl = x.PlantillaDef ?? PlantillaDe(u.Cuenta, x.PlantillaId, x.Plantilla);
            if (pl == null) return Results.Json(new { error = $"La plantilla «{x.Plantilla}» ya no existe." }, statusCode: 409);
            var imp = string.IsNullOrWhiteSpace(r.Impresora) ? x.Impresora ?? impresoraPorDefecto : r.Impresora!;
            try
            {
                var avisos = await MotorEtiquetas.Imprimir(imp, pl, x.Datos.Cast<IReadOnlyDictionary<string, string?>>().ToList(), r.Copias ?? x.Copias, $"Reimpresión · {pl.Nombre} · {x.Datos.Count} etiqueta(s)");
                Historial(u, pl, imp, r.Copias ?? x.Copias, x.Datos, "TRAZA (reimpresión)");
                return Results.Json(new { ok = true, avisos, cantidad = x.Datos.Count });
            }
            catch (Exception ex) { return Results.Json(new { error = ex.Message }, statusCode: 409); }
        });

        // La Estación imprime en su propio proceso y deja aquí la constancia (historial único).
        app.MapPost("/api/etiquetas/historial", (HttpContext ctx, JsonElement b) =>
        {
            var u = usuario(ctx);
            try
            {
                using var c = new SqlConnection(cs);
                c.Execute(@"INSERT INTO etiquetas.impresion (cuando, cuenta, nombre, plantilla_id, plantilla, impresora, copias, cantidad, tags, datos, origen, plantilla_def)
                            VALUES (SYSUTCDATETIME(), @Cuenta, @Nombre, @pid, @pn, @imp, @cop, @n, @tags, @datos, @origen, @def)",
                    new { u.Cuenta, u.Nombre, pid = b.TryGetProperty("plantilla_id", out var x) ? x.GetInt64() : 0L, pn = b.GetProperty("plantilla").GetString(),
                        imp = b.GetProperty("impresora").GetString(), cop = b.TryGetProperty("copias", out var y) ? y.GetInt32() : 1, n = b.TryGetProperty("cantidad", out var z) ? z.GetInt32() : 1,
                        tags = b.TryGetProperty("tags", out var t) ? t.GetString() : null, datos = b.TryGetProperty("datos", out var dd) ? dd.GetRawText() : null,
                        origen = b.TryGetProperty("origen", out var o) && o.ValueKind == JsonValueKind.String ? o.GetString() : "Estación",
                        def = b.TryGetProperty("plantilla_def", out var pd) && pd.Deserialize<PlantillaEtiqueta>(Snake) is { } pdef ? JsonSerializer.Serialize(pdef, JsonEtiquetas.Opc) : null });
                return Results.Ok();
            }
            catch (Exception ex) { return Results.Json(new { error = ex.Message }, statusCode: 500); }
        });
    }

    public sealed record ImpresionGuardada(long Id, long PlantillaId, string? Plantilla, string? Impresora, int Copias, List<Dictionary<string, string?>> Datos, PlantillaEtiqueta? PlantillaDef);
    static ImpresionGuardada? Impresion(long id)
    {
        using var c = new SqlConnection(cs);
        var r = c.QueryFirstOrDefault("SELECT id, plantilla_id, plantilla, impresora, copias, datos, plantilla_def FROM etiquetas.impresion WHERE id = @id", new { id });
        if (r == null) return null;
        var ds = string.IsNullOrWhiteSpace((string?)r.datos) ? [] : JsonSerializer.Deserialize<List<Dictionary<string, string?>>>((string)r.datos) ?? [];
        return new ImpresionGuardada(r.id, (long?)r.plantilla_id ?? 0, r.plantilla, r.impresora, r.copias, ds,
            string.IsNullOrWhiteSpace((string?)r.plantilla_def) ? null : JsonSerializer.Deserialize<PlantillaEtiqueta>((string)r.plantilla_def, JsonEtiquetas.Opc));
    }
    // La plantilla con la que se imprimió (por id; si se borró, una oficial con el mismo nombre).
    static PlantillaEtiqueta? PlantillaDe(string cuenta, long id, string? nombre) =>
        Plantillas(cuenta, id).FirstOrDefault() ?? Plantillas(cuenta).FirstOrDefault(p => p.Nombre == nombre);
    static string[] NombresTags(Func<string, TagApi?> tagPorId, string? tids) =>
        (tids ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Take(6).Select(t => tagPorId(t)?.Tag ?? t).ToArray();

    // Qué tags están en temperatura y cuáles en presión (para el filtro «magnitud»); se recalcula cada 2 minutos.
    static (HashSet<string> Temp, HashSet<string> Pres) Magnitudes(IServiceProvider sp)
    {
        if (DateTime.UtcNow < magnitudes.Hasta) return (magnitudes.Temp, magnitudes.Pres);
        HashSet<string> temp = [], pres = [];
        try { if (sp.GetService<GestorCT.Db>() is { } ct && sp.GetService<GestorCT.Config>() is { } cfg) temp = ct.TagsEstado(cfg, null).Select(x => (string)x["tid"]!).ToHashSet(); } catch { }
        try
        {
            if (sp.GetService<GestorCP.ModuloPresion.Db>() is { } cp)
                pres = cp.TagsEstado(null, null).Where(x => Convert.ToInt64(x["baja"] ?? 0L) == 0 && Convert.ToInt64(x["en_fuente"] ?? 1L) == 1
                    && ((x["clase"] as string) == "transmisor" || Convert.ToInt64(x["es_presostato"] ?? 0L) == 1)).Select(x => (string)x["tid"]!).ToHashSet();
        }
        catch { }
        magnitudes = (DateTime.UtcNow.AddMinutes(2), temp, pres);
        return (temp, pres);
    }
    /* ===== Base ===== */
    static void Esquema(ILogger log)
    {
        using var c = new SqlConnection(cs); c.Open();
        c.Execute(@"IF SCHEMA_ID('etiquetas') IS NULL EXEC('CREATE SCHEMA etiquetas');
            IF OBJECT_ID('etiquetas.plantilla') IS NULL CREATE TABLE etiquetas.plantilla (
                id bigint IDENTITY PRIMARY KEY, nombre nvarchar(120) NOT NULL, descripcion nvarchar(300) NULL,
                oficial bit NOT NULL DEFAULT 1, dueno nvarchar(100) NULL, ancho_mm real NOT NULL, alto_mm real NOT NULL, marco bit NOT NULL DEFAULT 0,
                elementos nvarchar(max) NOT NULL, orden int NOT NULL DEFAULT 0, activo bit NOT NULL DEFAULT 1, predefinida bit NOT NULL DEFAULT 0,
                creado datetime2 NOT NULL DEFAULT SYSUTCDATETIME(), creado_por nvarchar(100) NULL, actualizado datetime2 NULL, actualizado_por nvarchar(100) NULL);
            IF OBJECT_ID('etiquetas.impresion') IS NULL CREATE TABLE etiquetas.impresion (
                id bigint IDENTITY PRIMARY KEY, cuando datetime2 NOT NULL, cuenta nvarchar(100) NULL, nombre nvarchar(200) NULL,
                plantilla_id bigint NULL, plantilla nvarchar(120) NULL, impresora nvarchar(120) NULL, copias int NOT NULL DEFAULT 1, cantidad int NOT NULL DEFAULT 1,
                tags nvarchar(max) NULL, datos nvarchar(max) NULL, origen nvarchar(40) NULL);
            IF COL_LENGTH('etiquetas.impresion', 'plantilla_def') IS NULL ALTER TABLE etiquetas.impresion ADD plantilla_def nvarchar(max) NULL;");
        if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM etiquetas.plantilla WHERE predefinida = 1") == 0)
        {
            var orden = 0;
            foreach (var p in MotorEtiquetas.Predefinidas())
                c.Execute(@"INSERT INTO etiquetas.plantilla (nombre, descripcion, oficial, ancho_mm, alto_mm, marco, elementos, orden, predefinida, creado_por)
                            VALUES (@Nombre, @Descripcion, 1, @AnchoMm, @AltoMm, @Marco, @el, @o, 1, 'sistema')",
                    new { p.Nombre, p.Descripcion, p.AnchoMm, p.AltoMm, p.Marco, el = JsonSerializer.Serialize(p.Elementos, JsonEtiquetas.Opc), o = orden++ });
            log.LogInformation("Etiquetadora: se crearon las {n} plantillas predefinidas.", orden);
        }
    }

    static List<PlantillaEtiqueta> Plantillas(string cuenta, long? id = null, bool admin = false, bool todas = false)
    {
        using var c = new SqlConnection(cs);
        return c.Query("SELECT * FROM etiquetas.plantilla WHERE activo = 1" + (todas ? "" : " AND (oficial = 1 OR dueno = @cuenta)") + (id != null ? " AND id = @id" : "") + " ORDER BY oficial DESC, orden, nombre",
            new { cuenta, id }).Select(r => new PlantillaEtiqueta
            {
                Id = r.id, Nombre = r.nombre, Descripcion = r.descripcion, Oficial = r.oficial, Dueno = r.dueno,
                Editable = r.oficial ? admin : string.Equals((string?)r.dueno, cuenta, StringComparison.OrdinalIgnoreCase),
                AnchoMm = (float)r.ancho_mm, AltoMm = (float)r.alto_mm, Marco = r.marco,
                Elementos = JsonSerializer.Deserialize<List<ElementoEtiqueta>>((string)r.elementos, JsonEtiquetas.Opc) ?? [],
            }).ToList();
    }

    static void Historial(Usuario u, PlantillaEtiqueta p, string imp, int copias, List<Dictionary<string, string?>> ds, string origen)
    {
        try
        {
            using var c = new SqlConnection(cs);
            c.Execute(@"INSERT INTO etiquetas.impresion (cuando, cuenta, nombre, plantilla_id, plantilla, impresora, copias, cantidad, tags, datos, origen, plantilla_def)
                        VALUES (SYSUTCDATETIME(), @Cuenta, @Nombre, @pid, @pn, @imp, @copias, @n, @tags, @datos, @origen, @def)",
                new { u.Cuenta, u.Nombre, pid = p.Id, pn = p.Nombre, imp, copias, n = ds.Count, tags = string.Join(",", ds.Select(d => d.GetValueOrDefault("tid"))),
                    datos = JsonSerializer.Serialize(ds), origen, def = JsonSerializer.Serialize(p, JsonEtiquetas.Opc) });
        }
        catch { /* el historial no impide imprimir */ }
    }

    /* ===== Datos de un tag ===== */
    static (PlantillaEtiqueta?, Dictionary<string, string?>?, string?) Preparar(IServiceProvider sp, Func<string, TagApi?> tagPorId, string cuenta, PedidoEtiqueta p, PlantillaEtiqueta? ya = null)
    {
        var pl = ya ?? Plantillas(cuenta, p.PlantillaId).FirstOrDefault();
        if (pl == null) return (null, null, "No existe esa plantilla.");
        var d = string.IsNullOrWhiteSpace(p.Tid) ? new Dictionary<string, string?>() : Datos(sp, tagPorId, p.Tid!);
        if (d == null) return (null, null, "No existe ese tag.");
        // Lo que el usuario corrigió en la vista previa manda sobre lo que viene de TRAZA.
        foreach (var (k, v) in p.Valores ?? []) if (CamposEtiqueta.Lista.Any(c => c.Clave == k)) d[k] = v?.Trim();
        return (pl, d, null);
    }

    static string? Dia(object? v) => v switch
    {
        null => null,
        DateTime dt => dt.ToLocalTime().ToString("dd/MM/yyyy"),
        string s when DateTime.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var dt)
            => (s.Length <= 10 ? dt : dt.ToLocalTime()).ToString("dd/MM/yyyy"),
        _ => v.ToString(),
    };
    static string? Res(object? v) => (v as string) switch { "cumple" => "Cumple", "no_cumple" => "No cumple", "sin_veredicto" => "Sin veredicto", var s => s };

    public static Dictionary<string, string?>? Datos(IServiceProvider sp, Func<string, TagApi?> tagPorId, string tid)
    {
        var t = tagPorId(tid);
        if (t == null) return null;
        var d = new Dictionary<string, string?>
        {
            ["tid"] = t.Id, ["tag"] = t.Tag, ["descripcion"] = t.Descripcion, ["central"] = t.Central, ["unidad"] = t.UnidadGeneradora,
            ["magnitud"] = null, ["sensor"] = null, ["serie"] = null, ["fecha_verificacion"] = null, ["vence"] = null, ["resultado"] = null,
        };
        try
        {
            if (sp.GetService<GestorCT.Db>() is { } ct && sp.GetService<GestorCT.Config>() is { } cfg && ct.TagsEstado(cfg, null, tid).FirstOrDefault() is { } x)
            {
                d["magnitud"] = "Temperatura";
                d["sensor"] = x.GetValueOrDefault("sensor_modelo") as string;
                d["serie"] = x.GetValueOrDefault("sensor_serie") as string;
                d["fecha_verificacion"] = Dia(x.GetValueOrDefault("ultima_aprobada"));
                d["vence"] = Dia(x.GetValueOrDefault("vence"));
                d["resultado"] = Res(x.GetValueOrDefault("ultimo_resultado"));
            }
            else if (sp.GetService<GestorCP.ModuloPresion.Db>() is { } cp && cp.TagsEstado(null, tid).FirstOrDefault() is { } y)
            {
                d["magnitud"] = "Presión";
                d["sensor"] = string.Join(" ", new[] { y.GetValueOrDefault("sensor_marca") as string, y.GetValueOrDefault("sensor_modelo") as string }.Where(s => !string.IsNullOrWhiteSpace(s)));
                d["serie"] = y.GetValueOrDefault("sensor_serie") as string;
                if (y.GetValueOrDefault("ultima_estado") as string == "aprobada")
                {
                    d["fecha_verificacion"] = Dia(y.GetValueOrDefault("ultima_inicio"));
                    d["resultado"] = Res(y.GetValueOrDefault("ultima_resultado"));
                }
                d["vence"] = Dia(y.GetValueOrDefault("vence"));
            }
        }
        catch { /* sin datos de verificación: la etiqueta sale con los del catálogo */ }
        foreach (var k in d.Keys.ToList()) if (string.IsNullOrWhiteSpace(d[k])) d[k] = null;
        return d;
    }
}
