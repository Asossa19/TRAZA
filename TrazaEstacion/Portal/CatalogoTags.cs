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

            // Qué tags están en temperatura y en presión (los mismos criterios que usaba TRAZA). Si no responden, se dejan los anteriores.
            var anterior = est;
            var temp = await Tids("ct/api/tags", _ => true) ?? anterior.Temp;
            var pres = await Tids("cp/api/tags", x => !Si(x, "baja") && (!x.TryGetProperty("en_fuente", out _) || Si(x, "en_fuente"))
                && (S(x, "clase") == "transmisor" || Si(x, "es_presostato"))) ?? anterior.Pres;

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

    async Task<HashSet<string>?> Tids(string rutaTraza, Func<JsonElement, bool> filtro)
    {
        try
        {
            var (st, _, b) = await traza.Reenviar("GET", rutaTraza, null);
            if (st != 200) return null;
            using var j = JsonDocument.Parse(b);
            return j.RootElement.EnumerateArray().Where(filtro).Select(x => S(x, "tid")).OfType<string>().ToHashSet();
        }
        catch { return null; }
    }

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
