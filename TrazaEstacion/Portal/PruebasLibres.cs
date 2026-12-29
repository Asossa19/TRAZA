// TRAZA Estación · pruebas libres (fase 3 del plan «sensores en el tag», 28-12-2026; docs\PLAN_SENSORES_EN_TAG.md).
// - Una prueba libre se hace sin tag (sensor de repuesto, sensor nuevo) en cualquiera de los dos bancos, real o de práctica.
//   Queda SOLO en esta PC, «sin asociar», con su número propio (PL-0001…) y una descripción. No va a TRAZA hasta asociarla.
// - Asociar (lo hace el técnico, aquí): necesita conexión con TRAZA. Se bloquea si la libre es más vieja que la prueba más reciente
//   del tag (reales no anuladas: aprobadas, por aprobar, rechazadas y las de esta PC sin enviar; no cuentan anuladas ni práctica),
//   si la marca y serie del sensor ya figuran en otro tag, o si el tag espera otro tipo de sensor. Si el día de la prueba el tag no
//   estaba en una ronda, pide el motivo (fuera de ronda). Asociada, es una prueba normal de ese tag: se revisa y se envía igual.
//   TRAZA, al recibirla, deja sus datos del sensor como los del tag (historial «prueba libre»).
// - Mientras no se haya enviado, la asociación se puede quitar. Se puede eliminar con doble confirmación (no queda nada en esta PC).
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TrazaEstacion.Portal;

public sealed record AsociarLibreDto(string? Tid, string? MotivoFueraRonda);
public sealed record EliminarLibreDto(string? Confirmacion);

public sealed class PruebasLibres(Registro registro, BancoPresion banco, ClienteTraza traza, ILogger<PruebasLibres> log)
{
    static string? S(JsonElement o, string p) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    static bool B(JsonElement o, string p) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.True;
    static string Iso(DateTime d) => new DateTimeOffset(d).ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", CultureInfo.InvariantCulture);
    // Fecha para el mensaje; con segundos si las dos fechas caen en el mismo minuto (si no, parecen iguales).
    static string F(DateTime a, DateTime b) => a.ToString(a.ToString("yyyyMMddHHmm") == b.ToString("yyyyMMddHHmm") ? "dd/MM/yyyy HH:mm:ss" : "dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);

    /* Pruebas de una libre (presión ajustable: as-found y as-left van juntas con el mismo número). Las descartadas no se asocian. */
    List<EntradaRegistro> Grupo(string numero) =>
        registro.Lista().Where(e => e.NumeroLibre == numero && e.Estado != "descartada").OrderBy(e => e.Inicio).ToList();

    /* Lista «Pruebas libres sin asociar» (y las asociadas que todavía no se enviaron, para poder quitar la asociación). */
    public object Lista() => registro.Lista().Where(e => e.NumeroLibre != null && e.Estado is "sin_asociar" or "sin_enviar" or "rechazada")
        .GroupBy(e => e.NumeroLibre!).Select(g => new
        {
            numero = g.Key, descripcion = g.First().DescripcionLibre, banco = g.First().Banco, sensor = g.First().Sensor, tipo = g.First().Tipo, simulada = g.First().Simulada,
            inicio = g.Min(e => e.Inicio), asociada = g.Any(e => e.Tid != null), tid = g.First().Tid, tag = g.First().Tag,
            pruebas = g.OrderBy(e => e.Inicio).Select(e => new { e.Id, e.Fase, e.Resultado, e.Estado, e.Inicio, e.Error }),
        }).OrderByDescending(x => x.inicio).ToList();

    /* Datos del sensor de la prueba (marca o fabricante y serie) para comparar con los demás tags. */
    (string? marca, string? serie) Identidad(EntradaRegistro e)
    {
        try
        {
            var j = JsonNode.Parse(File.ReadAllBytes(Path.Combine(registro.Datos, e.Archivo + ".json")));
            var s = j?["sensor"];
            return ((string?)s?[e.Banco == "temperatura" ? "fabricante" : "marca"], (string?)s?["serie"]);
        }
        catch { return (null, null); }
    }

    /* ¿Se puede asociar esa libre a ese tag? Devuelve lo que necesita la pantalla: bloqueos, si pide motivo y la ronda del día. */
    public async Task<Dictionary<string, object?>> Consultar(string numero, string? tid)
    {
        if (string.IsNullOrWhiteSpace(tid)) throw new ArgumentException("Elija el tag.");
        var g = Grupo(numero);
        if (g.Count == 0) throw new KeyNotFoundException($"No hay pruebas de la libre {numero} en esta PC.");
        if (g.Any(e => e.Estado is not ("sin_asociar" or "sin_enviar" or "rechazada"))) throw new InvalidOperationException("Esa prueba libre ya se envió a TRAZA: para cambiar el tag use «Corregir…».");
        var p = g[0]; var banco = p.Banco == "temperatura" ? "ct" : "cp";
        var (marca, serie) = Identidad(p);
        JsonElement r;
        try
        {
            r = await traza.Get($"{banco}/api/tags/{Uri.EscapeDataString(tid.Trim())}/asociar?inicio={Uri.EscapeDataString(Iso(p.Inicio))}"
                + $"&marca={Uri.EscapeDataString(marca ?? "")}&serie={Uri.EscapeDataString(serie ?? "")}");
        }
        catch (ErrorRemoto x) when (x.Status is 0 or 502 or 503 or 504)
        { throw new InvalidOperationException("Asociar necesita conexión con TRAZA (para consultar las pruebas del tag). Inténtelo cuando haya conexión."); }
        var bloqueos = new List<string>();
        if (r.TryGetProperty("aplica", out var ap) && ap.ValueKind == JsonValueKind.Number && ap.GetInt64() == 0) bloqueos.Add("Ese tag está marcado como «no se verifica».");
        if (banco == "cp")
        {
            var espera = S(r, "espera");
            if (espera == null) bloqueos.Add("Ese tag todavía no está confirmado como presostato ni como transmisor en Gestor CP.");
            else if (espera != p.Tipo) bloqueos.Add($"El tag espera un {espera} y la prueba libre es de un {p.Tipo}.");
        }
        if (!p.Simulada)
        {
            // Regla 14: la libre no puede ser más vieja que la prueba más reciente del tag (en TRAZA o en esta PC sin enviar).
            if (S(r, "mas_reciente") is string mr && DateTime.TryParse(mr, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var fm))
                bloqueos.Add($"No se puede asociar: la prueba libre es del {F(p.Inicio, fm.ToLocalTime())} y el tag ya tiene una prueba del {F(fm.ToLocalTime(), p.Inicio)}.");
            else if (registro.Lista().Where(e => e.Tid == S(r, "tid") && !e.Simulada && e.Estado != "descartada" && e.NumeroLibre != numero && e.Inicio > p.Inicio)
                     .OrderByDescending(e => e.Inicio).FirstOrDefault() is { } local)
                bloqueos.Add($"No se puede asociar: la prueba libre es del {F(p.Inicio, local.Inicio)} y el tag ya tiene una prueba del {F(local.Inicio, p.Inicio)} en esta PC.");
            if (S(r, "conflicto") is string otro) bloqueos.Add($"Ese sensor ({marca ?? "sin marca"}, serie {serie}) figura en el tag {otro}: actualice primero ese tag.");
        }
        // Presión de práctica no necesita ronda; en temperatura TRAZA pide el motivo siempre que el tag no esté en una ronda del técnico ese día.
        var pideMotivo = B(r, "pide_motivo") && !(banco == "cp" && p.Simulada);
        var ronda = r.TryGetProperty("ronda", out var ro) && ro.ValueKind == JsonValueKind.Object ? ro : default;
        return new Dictionary<string, object?>
        {
            ["numero"] = numero, ["tid"] = S(r, "tid"), ["tag"] = S(r, "tag"), ["central"] = S(r, "central"), ["descripcion"] = S(r, "descripcion"),
            ["inicio"] = p.Inicio, ["simulada"] = p.Simulada, ["bloqueos"] = bloqueos, ["puede"] = bloqueos.Count == 0, ["pide_motivo"] = pideMotivo,
            ["ronda"] = ronda.ValueKind == JsonValueKind.Object ? S(ronda, "nombre") : null,
            ["ronda_id"] = ronda.ValueKind == JsonValueKind.Object && ronda.TryGetProperty("id", out var rid) && rid.ValueKind == JsonValueKind.Number ? rid.GetInt64() : null,
        };
    }

    public async Task<object> Asociar(string numero, AsociarLibreDto d)
    {
        var c = await Consultar(numero, d.Tid);
        if (c["puede"] is not true) throw new InvalidOperationException(string.Join(" ", (List<string>)c["bloqueos"]!));
        var motivo = (d.MotivoFueraRonda ?? "").Trim();
        var fuera = c["pide_motivo"] is true;
        if (fuera && motivo.Length < 3) throw new ArgumentException("Ese día el tag no estaba en una ronda suya: indique el motivo (la prueba queda fuera de ronda).");
        if (motivo.Length > 500) motivo = motivo[..500];
        var a = new AsociacionLibre((string)c["tid"]!, (string?)c["tag"] ?? (string)c["tid"]!, (string?)c["central"], (string?)c["descripcion"],
            fuera, fuera ? motivo : null, fuera ? null : (string?)c["ronda"], fuera ? null : (long?)c["ronda_id"], DateTime.Now);
        var g = Grupo(numero);
        foreach (var e in g) registro.Reescribir(e.Id, j => Aplicar(j, e, a), _ => { });
        foreach (var tr in g.Select(e => e.TrabajoId).Where(x => x != null).Distinct()) banco.Asociar(tr!, a);
        log.LogInformation("Prueba libre {pl} asociada al tag {tag}{f}", numero, a.Tag, fuera ? " (fuera de ronda)" : "");
        return new { numero, a.Tid, a.Tag, pruebas = g.Select(e => e.Id) };
    }

    public object Desasociar(string numero)
    {
        var g = Grupo(numero).Where(e => e.Tid != null).ToList();
        if (g.Count == 0) throw new InvalidOperationException("Esa prueba libre no está asociada.");
        if (g.Any(e => e.Estado is not ("sin_enviar" or "rechazada"))) throw new InvalidOperationException("Esa prueba libre ya se envió a TRAZA: para cambiar el tag use «Corregir…».");
        foreach (var e in g) registro.Reescribir(e.Id, j => Quitar(j, e), _ => { });
        foreach (var tr in g.Select(e => e.TrabajoId).Where(x => x != null).Distinct()) banco.Asociar(tr!, null);
        log.LogInformation("Prueba libre {pl}: se quitó la asociación", numero);
        return new { numero, pruebas = g.Select(e => e.Id) };
    }

    /* Eliminar: doble confirmación (la pantalla pregunta y además hay que escribir el número). Si es de presión y su trabajo sigue
       abierto, el trabajo se anula. */
    public object Eliminar(string numero, EliminarLibreDto d)
    {
        if (!string.Equals((d.Confirmacion ?? "").Trim(), numero, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"Para eliminarla escriba su número ({numero}).");
        var g = registro.Lista().Where(e => e.NumeroLibre == numero).ToList();
        if (g.Count == 0) throw new KeyNotFoundException($"No hay pruebas de la libre {numero} en esta PC.");
        if (g.Any(e => e.Estado is "recibida" or "enviando" or "pendiente")) throw new InvalidOperationException("Esa prueba libre ya se envió (o se está enviando) a TRAZA: no se puede eliminar.");
        foreach (var e in g) registro.EliminarLibre(e.Id);
        foreach (var tr in g.Select(e => e.TrabajoId).Where(x => x != null).Distinct())
            try { if (banco.Buscar(tr!) is { Estado: "preparado" or "cargado" }) banco.Anular(tr!, $"Prueba libre {numero} eliminada"); } catch (Exception x) { log.LogWarning("Trabajo {t}: {m}", tr, x.Message); }
        return new { numero, eliminadas = g.Count };
    }

    /* Asociar: el JSON queda como el de una prueba normal de ese tag (tid, datos del sensor con su tag y ronda o fuera de ronda) y
       lleva «prueba_libre» para que TRAZA pase los datos del sensor al tag. La ronda la decide TRAZA por la fecha de la prueba. */
    public static void Aplicar(JsonObject? j, EntradaRegistro? e, AsociacionLibre a)
    {
        if (j != null)
        {
            j["tid"] = a.Tid;
            if (j["sensor"] is JsonObject s) { s["tid"] = a.Tid; s["tag"] = a.Tag; s["central"] = a.Central; }
            if (j.ContainsKey("ronda_id")) j["ronda_id"] = null;
            j["fuera_ronda"] = a.FueraRonda; j["motivo_fuera_ronda"] = a.MotivoFueraRonda;
            j["prueba_libre"] = new JsonObject { ["numero"] = e?.NumeroLibre, ["descripcion"] = e?.DescripcionLibre, ["asociada"] = Iso(a.Fecha) };
        }
        if (e != null)
        {
            e.Tid = a.Tid; e.Tag = a.Tag; e.Central = a.Central; e.Descripcion = a.Descripcion; e.FueraRonda = a.FueraRonda; e.MotivoFueraRonda = a.MotivoFueraRonda;
            e.Ronda = a.Ronda; e.RondaId = a.RondaId; e.Asociada = a.Fecha; e.Estado = "sin_enviar";
        }
    }
    static void Quitar(JsonObject? j, EntradaRegistro? e)
    {
        if (j != null)
        {
            j["tid"] = null;
            if (j["sensor"] is JsonObject s) { s.Remove("tid"); s.Remove("tag"); s.Remove("central"); }
            if (j.ContainsKey("ronda_id")) j["ronda_id"] = null;
            j["fuera_ronda"] = false; j["motivo_fuera_ronda"] = null; j.Remove("prueba_libre");
        }
        if (e != null)
        {
            e.Tid = null; e.Tag = null; e.Central = null; e.Descripcion = null; e.FueraRonda = false; e.MotivoFueraRonda = null;
            e.Ronda = null; e.RondaId = null; e.Asociada = null; e.Estado = "sin_asociar";
        }
    }
}
