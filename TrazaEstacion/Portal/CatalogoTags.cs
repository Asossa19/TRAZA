// TRAZA Estación · lista de tags de esta PC (Etiquetadora en la Estación, fase 1, 28-12-2026).
// - Copia local de la lista de tags de TRAZA (/api/v1/tags, sin bajas) en datos\catalogo_tags.json, para buscar cualquier tag
//   y armar etiquetas aunque TRAZA no responda. Además guarda qué tags están en temperatura (Gestor CT) y en presión (Gestor CP)
//   para el filtro «magnitud».
// - Se actualiza al arrancar, una vez al día y después de «Sincronizar ahora» (cuando TRAZA termina de leer HISTORIAN03, o enseguida
//   si no pudo). Si TRAZA no responde, se sigue usando la última copia.
// - Solo lee de TRAZA: no escribe nada allí.
using System.Text.Json;
using System.Text.Json.Serialization;
using TrazaEstacion.Portal;

public sealed record TagLocal(string Tid, string Tag, string? Central, string? Unidad, string? Descripcion, string? UnidadIng);

public sealed class CatalogoTags(string carpetaDatos, ClienteTraza traza, ILogger<CatalogoTags> log) : BackgroundService
{
    sealed class Archivo
    {
        public DateTime? Actualizado { get; set; }
        public string? Origen { get; set; }
        public List<TagLocal> Tags { get; set; } = [];
        public List<string> Temperatura { get; set; } = [];
        public List<string> Presion { get; set; } = [];
    }
    static readonly JsonSerializerOptions Opc = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };
    static readonly TimeSpan Cada = TimeSpan.FromHours(24);

    readonly string ruta = Path.Combine(carpetaDatos, "catalogo_tags.json");
    readonly SemaphoreSlim una = new(1, 1);
    volatile Estado est = new([], new Dictionary<string, TagLocal>(), [], [], null);
    sealed record Estado(List<TagLocal> Tags, Dictionary<string, TagLocal> PorTid, HashSet<string> Temp, HashSet<string> Pres, DateTime? Actualizado);

    public DateTime? Actualizado => est.Actualizado;
    public int Total => est.Tags.Count;
    public string? UltimoError { get; private set; }
    public DateTime? UltimoIntento { get; private set; }
    public bool Actualizando { get; private set; }
    public sealed record CambioLista(DateTime Fecha, string Motivo, int Nuevos, int Fuera, string[] Ejemplos);
    public CambioLista? UltimoCambio { get; private set; }   // la última actualización de la lista (desde que arrancó la Estación)

    /* ===== Consultas (todas en memoria) ===== */
    public TagLocal? Tag(string tid) => est.PorTid.GetValueOrDefault(tid);

    public object Filtros()
    {
        var l = est.Tags;
        return new
        {
            centrales = l.Select(t => t.Central).Where(c => !string.IsNullOrWhiteSpace(c)).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase),
            unidades = l.Select(t => t.Unidad).Where(c => !string.IsNullOrWhiteSpace(c)).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase),
        };
    }

    // Igual que la búsqueda que tenía TRAZA: texto (TG-, nombre o descripción), central, unidad y magnitud. limite: 40 por defecto.
    public IEnumerable<object> Buscar(string? q, string? central, string? unidad, string? magnitud, int? limite)
    {
        var e = est;
        IEnumerable<TagLocal> l = e.Tags;
        if (!string.IsNullOrWhiteSpace(central)) l = l.Where(t => string.Equals(t.Central, central, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(unidad)) l = l.Where(t => string.Equals(t.Unidad, unidad, StringComparison.OrdinalIgnoreCase));
        if (magnitud is "temperatura" or "presion") { var s = magnitud == "temperatura" ? e.Temp : e.Pres; l = l.Where(t => s.Contains(t.Tid)); }
        if (!string.IsNullOrWhiteSpace(q)) { var x = q.Trim(); l = l.Where(t => $"{t.Tid} {t.Tag} {t.Descripcion}".Contains(x, StringComparison.OrdinalIgnoreCase)); }
        return l.OrderBy(t => t.Tag, StringComparer.OrdinalIgnoreCase).Take(Math.Clamp(limite ?? 40, 1, 2000))
            .Select(t => new { tid = t.Tid, tag = t.Tag, central = t.Central, unidad = t.Unidad, descripcion = t.Descripcion });
    }

    public object EstadoLista() => new
    {
        total = Total, actualizado = Actualizado, actualizando = Actualizando, ultimo_intento = UltimoIntento, error = UltimoError,
        temperatura = est.Temp.Count, presion = est.Pres.Count,
        cambio = UltimoCambio is { } c ? new { fecha = c.Fecha, motivo = c.Motivo, nuevos = c.Nuevos, fuera = c.Fuera, ejemplos = c.Ejemplos } : null,
    };

    /* ===== Actualización ===== */
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        Cargar();
        try { await Task.Delay(TimeSpan.FromSeconds(5), stop); } catch (OperationCanceledException) { return; }
        await Actualizar("arranque");
        while (!stop.IsCancellationRequested)
        {
            try { await Task.Delay(TimeSpan.FromMinutes(30), stop); } catch (OperationCanceledException) { return; }
            // Una vez al día; si falló, se reintenta cada 30 min hasta lograrlo.
            if (Actualizado == null || DateTime.UtcNow - Actualizado.Value >= Cada || UltimoError != null) await Actualizar("diaria");
        }
    }

    void Cargar()
    {
        CargarVerificacion();
        try
        {
            if (!File.Exists(ruta)) return;
            var a = JsonSerializer.Deserialize<Archivo>(File.ReadAllBytes(ruta), Opc);
            if (a != null) Poner(a);
            log.LogInformation("Lista de tags de esta PC: {n} tags (copia del {f}).", Total, Actualizado?.ToLocalTime());
        }
        catch (Exception ex) { log.LogWarning("No se pudo leer {r}: {m}", ruta, ex.Message); }
    }

    void Poner(Archivo a) =>
        est = new(a.Tags, a.Tags.GroupBy(t => t.Tid).ToDictionary(g => g.Key, g => g.First()), a.Temperatura.ToHashSet(), a.Presion.ToHashSet(), a.Actualizado);

    /* Baja la lista de TRAZA y la guarda. Devuelve null si salió bien, o el motivo. */
    public async Task<string?> Actualizar(string motivo)
    {
        if (!await una.WaitAsync(0)) { await una.WaitAsync(); una.Release(); return UltimoError; }   // ya hay una en curso: se espera esa
        Actualizando = true; UltimoIntento = DateTime.UtcNow;
        try
        {
            var (st, _, b) = await traza.Reenviar("GET", "api/v1/tags", null);
            if (st != 200) return UltimoError = $"TRAZA no entregó la lista de tags (HTTP {st}). Se sigue usando la copia de esta PC.";
            using var j = JsonDocument.Parse(b);
            var tags = new List<TagLocal>();
            foreach (var t in j.RootElement.GetProperty("tags").EnumerateArray())
            {
                if (t.TryGetProperty("baja", out var bj) && bj.ValueKind == JsonValueKind.True) continue;
                var tid = S(t, "id"); var tag = S(t, "tag");
                if (tid == null || tag == null) continue;
                tags.Add(new(tid, tag, S(t, "central"), S(t, "unidadGeneradora"), S(t, "descripcion"), S(t, "unidad")));
            }
            if (tags.Count == 0) return UltimoError = "TRAZA entregó una lista vacía: se sigue usando la copia de esta PC.";

            // Qué tags están en temperatura y en presión (los mismos criterios que usaba TRAZA) y sus datos de verificación.
            // Si Gestor CT o Gestor CP no responden, se dejan los anteriores.
            var anterior = est;
            var g = await LeerGestores();
            var temp = g?.Temp ?? anterior.Temp;
            var pres = g?.Pres ?? anterior.Pres;
            if (g != null) GuardarVerificacion(g.Value.Ver);

            // 30-12-2026: cuántos tags entraron y salieron de la lista de esta PC (modal de novedades de la Estación).
            if (anterior.Tags.Count > 0)
            {
                var nuevosTids = tags.Where(t => !anterior.PorTid.ContainsKey(t.Tid)).ToList();
                var ids = tags.Select(t => t.Tid).ToHashSet();
                var fuera = anterior.Tags.Count(t => !ids.Contains(t.Tid));
                UltimoCambio = new(DateTime.UtcNow, motivo, nuevosTids.Count, fuera, [.. nuevosTids.Take(10).Select(t => t.Tag)]);
            }
            var a = new Archivo { Actualizado = DateTime.UtcNow, Origen = traza.Url, Tags = tags, Temperatura = [.. temp.Order()], Presion = [.. pres.Order()] };
            Directory.CreateDirectory(carpetaDatos);
            await File.WriteAllBytesAsync(ruta + ".tmp", JsonSerializer.SerializeToUtf8Bytes(a, Opc));
            File.Move(ruta + ".tmp", ruta, true);
            Poner(a);
            UltimoError = null;
            log.LogInformation("Lista de tags actualizada ({m}): {n} tags, {t} de temperatura, {p} de presión.", motivo, tags.Count, temp.Count, pres.Count);
            return null;
        }
        catch (Exception ex)
        {
            log.LogWarning("No se pudo actualizar la lista de tags ({m}): {e}", motivo, ex.Message);
            return UltimoError = "No se pudo actualizar la lista de tags: " + ex.Message;
        }
        finally { Actualizando = false; una.Release(); }
    }

    /* ===== Datos de verificación (Etiquetadora, fase 2, 28-12-2026) =====
       Las mismas reglas que tenía TRAZA: si el tag está en Gestor CT, la última verificación aprobada de temperatura; si no, la de
       Gestor CP (la fecha y el resultado solo si la última prueba está aprobada). Se piden a TRAZA al imprimir (copia en memoria por
       20 s); si TRAZA no responde, se usa la copia de esta PC (datos\etiquetas\verificacion.json) y se dice de cuándo es. */
    public sealed record Verificacion(Dictionary<string, Dictionary<string, string?>> Datos, DateTime? Al, bool Fresca);
    sealed class ArchivoVer { public DateTime? Al { get; set; } public Dictionary<string, Dictionary<string, string?>> Tags { get; set; } = []; }
    string RutaVer => Path.Combine(carpetaDatos, "etiquetas", "verificacion.json");
    volatile ArchivoVer copiaVer = new();
    (DateTime Hasta, Verificacion? V) memVer = (DateTime.MinValue, null);
    readonly SemaphoreSlim unaVer = new(1, 1);

    public async Task<Verificacion> Verificaciones()
    {
        if (DateTime.UtcNow < memVer.Hasta && memVer.V is { } v) return v;
        await unaVer.WaitAsync();
        try
        {
            if (DateTime.UtcNow < memVer.Hasta && memVer.V is { } v2) return v2;
            var g = await LeerGestores();
            if (g != null) GuardarVerificacion(g.Value.Ver);
            var r = g != null ? new Verificacion(g.Value.Ver, DateTime.UtcNow, true) : new Verificacion(copiaVer.Tags, copiaVer.Al, false);
            memVer = (DateTime.UtcNow.AddSeconds(g != null ? 20 : 10), r);
            return r;
        }
        finally { unaVer.Release(); }
    }

    void GuardarVerificacion(Dictionary<string, Dictionary<string, string?>> ver)
    {
        try
        {
            var a = new ArchivoVer { Al = DateTime.UtcNow, Tags = ver };
            Directory.CreateDirectory(Path.GetDirectoryName(RutaVer)!);
            File.WriteAllBytes(RutaVer + ".tmp", JsonSerializer.SerializeToUtf8Bytes(a, Opc));
            File.Move(RutaVer + ".tmp", RutaVer, true);
            copiaVer = a;
        }
        catch (Exception ex) { log.LogWarning("No se pudo guardar la copia de los datos de verificación: {m}", ex.Message); }
    }

    void CargarVerificacion()
    {
        try { if (File.Exists(RutaVer)) copiaVer = JsonSerializer.Deserialize<ArchivoVer>(File.ReadAllBytes(RutaVer), Opc) ?? new(); }
        catch (Exception ex) { log.LogWarning("No se pudo leer {r}: {m}", RutaVer, ex.Message); }
    }

    // Lee los tags de Gestor CT y Gestor CP (por TRAZA). null si alguno no responde.
    async Task<(HashSet<string> Temp, HashSet<string> Pres, Dictionary<string, Dictionary<string, string?>> Ver)?> LeerGestores()
    {
        try
        {
            var (s1, _, b1) = await traza.Reenviar("GET", "ct/api/tags", null);
            var (s2, _, b2) = await traza.Reenviar("GET", "cp/api/tags?bajas=true", null);
            if (s1 != 200 || s2 != 200) return null;
            using var jt = JsonDocument.Parse(b1); using var jp = JsonDocument.Parse(b2);
            var ver = new Dictionary<string, Dictionary<string, string?>>();
            HashSet<string> temp = [], pres = [];
            foreach (var x in jp.RootElement.EnumerateArray())
            {
                if (S(x, "tid") is not { } tid) continue;
                if (!Si(x, "baja") && (!x.TryGetProperty("en_fuente", out _) || Si(x, "en_fuente")) && (S(x, "clase") == "transmisor" || Si(x, "es_presostato"))) pres.Add(tid);
                var aprobada = S(x, "ultima_estado") == "aprobada";
                var sensor = string.Join(" ", new[] { S(x, "sensor_marca"), S(x, "sensor_modelo") }.Where(z => z != null));
                ver[tid] = new()
                {
                    ["magnitud"] = "Presión", ["sensor"] = sensor.Length > 0 ? sensor : null, ["serie"] = S(x, "sensor_serie"),
                    ["fecha_verificacion"] = aprobada ? Dia(S(x, "ultima_inicio")) : null,
                    ["resultado"] = aprobada ? Res(S(x, "ultima_resultado")) : null,
                    ["vence"] = Dia(S(x, "vence")),
                };
            }
            foreach (var x in jt.RootElement.EnumerateArray())   // temperatura manda sobre presión (como en TRAZA)
            {
                if (S(x, "tid") is not { } tid) continue;
                temp.Add(tid);
                ver[tid] = new()
                {
                    ["magnitud"] = "Temperatura", ["sensor"] = S(x, "sensor_modelo"), ["serie"] = S(x, "sensor_serie"),
                    ["fecha_verificacion"] = Dia(S(x, "ultima_aprobada")), ["vence"] = Dia(S(x, "vence")), ["resultado"] = Res(S(x, "ultimo_resultado")),
                };
            }
            return (temp, pres, ver);
        }
        catch (Exception ex) { log.LogWarning("No se pudieron leer los tags de Gestor CT y Gestor CP: {m}", ex.Message); return null; }
    }
    // Fechas como las daba TRAZA: «2027-11-28» tal cual; con hora, a la hora local.
    static string? Dia(string? s) =>
        s == null ? null : DateTime.TryParse(s, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var dt)
            ? (s.Length <= 10 ? dt : dt.ToLocalTime()).ToString("dd/MM/yyyy") : s;
    static string? Res(string? v) => v switch { "cumple" => "Cumple", "no_cumple" => "No cumple", "sin_veredicto" => "Sin veredicto", _ => v };

    /* «Sincronizar ahora»: cuando TRAZA termina de leer HISTORIAN03 (máx. 10 min de espera), se baja la lista. Si TRAZA no pudo
       empezar (sin VPN, Historian en pausa…), se baja enseguida lo que TRAZA ya tiene. */
    public void DespuesDeSincronizar(bool empezo) => _ = Task.Run(async () =>
    {
        if (empezo)
        {
            var hasta = DateTime.UtcNow.AddMinutes(10);
            await Task.Delay(TimeSpan.FromSeconds(3));
            while (DateTime.UtcNow < hasta)
            {
                try
                {
                    var (st, _, b) = await traza.Reenviar("GET", "cp/api/historian/estado", null);
                    if (st != 200) break;
                    using var j = JsonDocument.Parse(b);
                    var r = j.RootElement;
                    var leyendo = S(r, "conexion") == "leyendo" || (r.TryGetProperty("sincronizacion", out var s) && Si(s, "en_curso"));
                    if (!leyendo) break;
                }
                catch { break; }
                await Task.Delay(TimeSpan.FromSeconds(5));
            }
        }
        await Actualizar("Sincronizar ahora");
    });

    static string? S(JsonElement o, string k) => o.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString()) ? v.GetString()!.Trim() : null;
    static bool Si(JsonElement o, string k) => o.TryGetProperty(k, out var v) && (v.ValueKind == JsonValueKind.True || (v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) && n != 0));
}
