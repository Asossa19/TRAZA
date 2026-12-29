// TRAZA Estación · Banco Temperatura (pozo Fluke 9143, Gestor CT). Fase 5, etapa R2 (2026-12-09).
// - Preparar: arma el trabajo (tag + sensor + ficha) con Gestor CT, con las MISMAS reglas que la Estación de temperatura anterior
//   (ServidorCT.ArmarTrabajo y ValidarFicha de GestorCT\Estacion\GestorCT.cs, commit 261a819), y se lo entrega al agente del pozo.
// - Recolector: cada pocos segundos mira la bandeja del agente (datos\cerradas). Cada prueba terminada se copia al registro común
//   («Mis pruebas») con los MISMOS bytes y la misma huella, y recién entonces se le confirma al agente. Nunca se pierde una prueba:
//   si el portal está apagado cuando termina, queda en el agente hasta que el portal la recoja.
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TrazaEstacion.Portal;

public sealed record FotoTempDto(string? Mime, string? Datos);
public sealed record FichaTempDto(string? Observaciones, Dictionary<string, string>? Revision, bool SerieConfirmada, bool DimensionesConfirmadas, List<FotoTempDto>? Fotos, bool? SensorCambiado = null);
public sealed record TrabajoTempDto(string? Tid, bool Libre, long? SensorId, string? Momento, string? MotivoFueraRonda = null, FichaTempDto? Ficha = null);
public sealed record LibreTempDto(string? Descripcion, JsonElement? Sensor, FichaTempDto? Ficha);

public sealed class BancoTemperatura(ClienteTraza traza, ClienteAgentePozo pozo, Registro registro, ILogger<BancoTemperatura> log) : BackgroundService
{
    static string? S(JsonElement o, string p) => o.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    static double? D(JsonElement o, string p) => o.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
    static long? L(JsonElement o, string p) => o.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : null;
    Task<JsonElement> Ct(string ruta) => traza.Get("ct/api/" + ruta);

    /* ================= Preparar: el trabajo que se entrega al agente =================
       28-12-2026 (datos del sensor en el tag): ya no hay catálogo de sensores. El sensor de la prueba son los datos del sensor del tag. */
    public async Task<JsonElement> Preparar(TrabajoTempDto d)
    {
        if (d.Momento is not (null or "" or "as_found" or "as_left")) throw new ArgumentException("Momento no válido.");
        if (d.Libre) throw new InvalidOperationException("La prueba libre se prepara desde «Prueba libre» (sin tag).");
        var yo = await Ct("yo");
        if (yo.TryGetProperty("tecnico", out var esTec) && esTec.ValueKind == JsonValueKind.False) throw new InvalidOperationException("Su cuenta no tiene rol de técnico en el Gestor CT.");
        if (string.IsNullOrWhiteSpace(d.Tid)) throw new ArgumentException("Elija el tag.");
        var dt = await Ct("tags/" + Uri.EscapeDataString(d.Tid));
        var tag = dt.GetProperty("tag");
        if (!dt.TryGetProperty("sensor", out var s) || s.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException("Ese tag no tiene los datos de su sensor: regístrelos en el tag antes de la prueba.");
        var (perfil, serie) = Perfil(s, d.Tid);
        var t = new JsonObject
        {
            ["libre"] = false, ["momento"] = d.Momento ?? "", ["sensor"] = SensorConTag(s, tag),
            ["tecnico"] = S(yo, "cuenta"), ["tecnicoNombre"] = S(yo, "nombre"), ["fijado"] = DateTime.Now, ["perfil"] = perfil,
            ["fueraRonda"] = false
        };
        {
            if (L(tag, "aplica") == 0) throw new InvalidOperationException("Ese tag está marcado como “no se verifica”.");
            t["tid"] = S(tag, "tid"); t["tag"] = S(tag, "tag"); t["central"] = S(tag, "central"); t["descripcion"] = S(tag, "descripcion");
            // Fuera de las rondas en curso asignadas al técnico se puede probar, pero con motivo (el servidor también lo valida).
            var asig = await Ct("tags/" + Uri.EscapeDataString(d.Tid) + "/asignacion");
            var fuera = !(asig.TryGetProperty("en_ronda", out var er) && er.ValueKind == JsonValueKind.True);
            t["fueraRonda"] = fuera;
            if (!fuera && asig.TryGetProperty("ronda", out var ro) && ro.ValueKind == JsonValueKind.Object) t["ronda"] = S(ro, "nombre");
            var motivo = (d.MotivoFueraRonda ?? "").Trim();
            if (fuera && motivo.Length < 3)
                throw new InvalidOperationException("Ese tag no está en una ronda en curso asignada a usted. Para probarlo use “Otro tag (fuera de ronda)” e indique el motivo.");
            t["motivoFueraRonda"] = fuera ? (motivo.Length > 500 ? motivo[..500] : motivo) : null;
        }
        var (ficha, fotos) = ValidarFicha(d.Ficha, serie);
        t["ficha"] = ficha;
        return await pozo.Pedir("POST", "api/trabajo", new { trabajo = t, fotos });
    }

    /* Prueba libre (fase 3, 28-12-2026): sensor sin tag. El técnico escribe los datos del sensor (TRAZA solo los revisa, no guarda nada)
       y una descripción; la Estación le da su número (PL-0001…). La prueba queda solo en esta PC, «sin asociar», hasta asociarla a un tag. */
    public async Task<JsonElement> PrepararLibre(LibreTempDto d, string numero)
    {
        var desc = (d.Descripcion ?? "").Trim();
        if (desc.Length < 3) throw new ArgumentException("Escriba una descripción para reconocer la prueba libre (por ejemplo «Repuesto bodega, caja 3»).");
        if (desc.Length > 200) desc = desc[..200];
        if (d.Sensor is not { ValueKind: JsonValueKind.Object } sd) throw new ArgumentException("Faltan los datos del sensor.");
        var yo = await Ct("yo");
        if (yo.TryGetProperty("tecnico", out var esTec) && esTec.ValueKind == JsonValueKind.False) throw new InvalidOperationException("Su cuenta no tiene rol de técnico en el Gestor CT.");
        var s = (await traza.Post("ct/api/sensor/validar", new { sensor = sd })).GetProperty("sensor").Clone();
        var (perfil, serie) = Perfil(s, "libre-" + numero);
        var t = new JsonObject
        {
            ["libre"] = true, ["momento"] = "", ["sensor"] = JsonNode.Parse(s.GetRawText()), ["tid"] = null, ["tag"] = numero, ["central"] = null, ["descripcion"] = desc,
            ["tecnico"] = S(yo, "cuenta"), ["tecnicoNombre"] = S(yo, "nombre"), ["fijado"] = DateTime.Now, ["perfil"] = perfil, ["fueraRonda"] = false, ["motivoFueraRonda"] = null
        };
        // La serie la escribió el técnico leyéndola del sensor: queda confirmada.
        var (ficha, fotos) = ValidarFicha(d.Ficha is { } f ? f with { SerieConfirmada = serie.Length > 0 } : null, serie);
        t["ficha"] = ficha;
        return await pozo.Pedir("POST", "api/trabajo", new { trabajo = t, fotos });
    }

    /* Copia de los datos del sensor para la prueba, con el tag donde está (misma forma que antes: datos del sensor + tid, tag y central). */
    static JsonObject SensorConTag(JsonElement s, JsonElement tag)
    {
        var o = JsonNode.Parse(s.GetRawText())!.AsObject();
        foreach (var k in new[] { "desde", "modificado", "modificado_por" }) o.Remove(k);
        o["tid"] = S(tag, "tid"); o["tag"] = S(tag, "tag"); o["central"] = S(tag, "central");
        return o;
    }
    /* Perfil de medición del agente a partir de los datos del sensor (de un tag o de una prueba libre). Solo RTD (canal 2 del 9143). */
    public static (JsonObject perfil, string serie) Perfil(JsonElement s, string clave)
    {
        if (S(s, "tipo") != "RTD") throw new InvalidOperationException("Por ahora la Estación prueba solo RTD (Pt100 / Pt1000): es lo que mide el canal 2 del 9143.");
        var faltan = new[] { ("r0", "R0"), ("hilos", "número de hilos"), ("clase", "clase IEC 60751") }.Where(x => !s.TryGetProperty(x.Item1, out var v) || v.ValueKind == JsonValueKind.Null).Select(x => x.Item2).ToList();
        if (faltan.Count > 0) throw new InvalidOperationException("Faltan datos del sensor: " + string.Join(", ", faltan) + ". Complételos antes de la prueba.");
        // Perfil de medición: igual que la Estación anterior (marca, modelo y serie opcionales desde el 30-11-2026).
        string nombre = NombreSensor(s), serie = SinRelleno(S(s, "serie")) ?? "", notas = S(s, "notas") ?? "";
        if (nombre.Length > 60) nombre = nombre[..60];
        if (serie.Length > 40) serie = serie[..40];
        if (notas.Length > 300) notas = notas[..300];
        var perfil = new JsonObject
        {
            ["id"] = "ct-" + clave, ["nombre"] = nombre, ["serie"] = serie, ["r0"] = D(s, "r0") ?? 100, ["hilos"] = (int)(L(s, "hilos") ?? 3),
            ["rCableOhm"] = D(s, "r_cable_ohm") ?? 0, ["claseObjetivo"] = S(s, "clase") is "NA" ? "C" : S(s, "clase") ?? "B",   // clase NA (no aplica): se evalúa como clase C
            ["notas"] = notas
        };
        return (perfil, serie);
    }
    // «NA», «N/A», «NA1», «S/N», «GEN-…», «Genérico»…: el dato no existe (marca, modelo y serie son opcionales desde el 30-11-2026).
    public static string? SinRelleno(string? s) => s == null || s.Trim().Length == 0 || s.Trim().StartsWith("GEN-", StringComparison.OrdinalIgnoreCase)
        || System.Text.RegularExpressions.Regex.IsMatch(s.Trim(), @"^(N\.?\s*/?\s*A\.?\d*|S\s*/?\s*N|-+|—|gen[eé]rico|no\s+aplica|sin\s+(serie|marca|modelo))$", System.Text.RegularExpressions.RegexOptions.IgnoreCase) ? null : s.Trim();
    static string NombreSensor(JsonElement s)
    {
        var n = string.Join(' ', new[] { SinRelleno(S(s, "fabricante")), SinRelleno(S(s, "modelo")) }.Where(x => x != null));
        return n.Length > 0 ? n : $"{S(s, "elemento") ?? "Sensor"} sin marca ni modelo";
    }
    static readonly string[] ItemsRevision = ["vaina", "cabezal", "cable"];
    static readonly string[] ValoresRevision = ["bien", "danado", "na"];
    /* La ficha es obligatoria: sin ella no hay trabajo y no se puede iniciar la prueba. El servidor vuelve a validarla al recibir la prueba. */
    static (JsonObject ficha, List<string> fotos) ValidarFicha(FichaTempDto? f, string serie)
    {
        if (f == null) throw new InvalidOperationException("Falta la ficha del sensor: complete “Preparar prueba” (revisión, observaciones y foto).");
        var conSerie = serie.Length > 0;
        if (conSerie && !f.SerieConfirmada) throw new InvalidOperationException("Confirme que la serie del sensor físico coincide con la registrada.");
        if (!f.DimensionesConfirmadas) throw new InvalidOperationException("Confirme las dimensiones del sensor.");
        var rev = f.Revision ?? new();
        var falta = ItemsRevision.FirstOrDefault(k => !rev.TryGetValue(k, out var v) || !ValoresRevision.Contains(v));
        if (falta != null) throw new InvalidOperationException($"Complete la revisión visual ({falta}).");
        var obs = (f.Observaciones ?? "").Trim();
        if (obs.Length < 3) throw new InvalidOperationException("Escriba las observaciones del sensor (o marque “Sin observaciones”).");
        if (ItemsRevision.Any(k => rev[k] == "danado") && obs.Length < 10) throw new InvalidOperationException("Hay un daño marcado en la revisión visual: descríbalo en las observaciones.");
        var lista = f.Fotos ?? [];
        if (lista.Count is < 1 or > 3) throw new InvalidOperationException("Agregue entre 1 y 3 fotos del sensor.");
        var metas = new JsonArray(); var datos = new List<string>();
        foreach (var x in lista)
        {
            var b64 = x.Datos ?? ""; var mime = x.Mime ?? "";
            var coma = b64.IndexOf(',');   // acepta "data:image/jpeg;base64,...."
            if (b64.StartsWith("data:", StringComparison.Ordinal) && coma > 0) { mime = b64[5..b64.IndexOf(';')]; b64 = b64[(coma + 1)..]; }
            if (mime is not ("image/jpeg" or "image/png" or "image/webp")) throw new InvalidOperationException($"Foto {metas.Count + 1}: formato no permitido ({mime}).");
            byte[] b; try { b = Convert.FromBase64String(b64); } catch (FormatException) { throw new InvalidOperationException($"Foto {metas.Count + 1}: datos no válidos."); }
            if (b.Length == 0 || b.Length > 4_000_000) throw new InvalidOperationException($"Foto {metas.Count + 1}: demasiado grande (máx. 4 MB).");
            metas.Add(new JsonObject { ["n"] = metas.Count + 1, ["mime"] = mime, ["sha256"] = Convert.ToHexStringLower(SHA256.HashData(b)), ["bytes"] = b.Length });
            datos.Add(Convert.ToBase64String(b));
        }
        var ficha = new JsonObject
        {
            ["preparada"] = DateTime.Now, ["observaciones"] = obs.Length > 2000 ? obs[..2000] : obs,
            ["revision"] = new JsonObject(ItemsRevision.Select(k => KeyValuePair.Create(k, (JsonNode?)rev[k]))),
            ["serieConfirmada"] = conSerie, ["dimensionesConfirmadas"] = true, ["sensorCambiado"] = f.SensorCambiado, ["fotos"] = metas
        };
        return (ficha, datos);
    }

    /* ================= Calibración del pozo (R3): evaluación con el patrón de Gestor CT y envío ================= */
    // Igual que RegistroCalibraciones.Evaluado/Enviar de la Estación anterior (commit 261a819). El paquete y la evaluación los arma el agente;
    // el portal solo trae el patrón (sonda de referencia por su serie) de TRAZA y hace el envío con la huella.
    async Task<JsonNode?> Patron(string serie)
    {
        if (string.IsNullOrWhiteSpace(serie)) return null;
        var (st, _, b) = await traza.Reenviar("GET", "ct/api/patrones?serie=" + Uri.EscapeDataString(serie), null);
        if (st != 200) return null;
        return (JsonNode.Parse(b) as JsonArray)?.OfType<JsonObject>().FirstOrDefault()?.DeepClone();
    }
    public async Task<JsonObject> CalibracionEvaluada(string id)
    {
        var crudo = JsonNode.Parse(await pozo.Bytes("api/calibracion/" + Uri.EscapeDataString(id)))!.AsObject();
        var patron = await Patron((string?)crudo["constantes"]?["ref_serie"] ?? "");
        var ev = await pozo.Pedir("POST", $"api/calibracion/{Uri.EscapeDataString(id)}/evaluado", new { patron });
        return JsonNode.Parse(ev.GetRawText())!.AsObject();
    }
    // Envío: solo con el patrón registrado, vigente y con los coeficientes del 9143 iguales a los del certificado (salvo las simuladas).
    public async Task<JsonElement> EnviarCalibracion(string id)
    {
        var paq = await CalibracionEvaluada(id);
        var simulada = (bool?)paq["simulada"] == true;
        var vp = paq["verificacion_patron"]!;
        if (!simulada && (bool?)vp["listo"] != true)
            throw new InvalidOperationException((bool?)vp["registrado"] != true ? "Registre primero el patrón (sonda de referencia y su certificado)."
                : (bool?)vp["vigente"] != true ? "El certificado del patrón no estaba vigente en la fecha de la calibración."
                : "Los coeficientes de la sonda cargados en el 9143 no coinciden con su certificado: corríjalos antes de calibrar.");
        paq.Remove("estado_local"); paq.Remove("hash_local");
        var bytes = System.Text.Encoding.UTF8.GetBytes(paq.ToJsonString());
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var (st, _, resp) = await traza.Reenviar("POST", "ct/api/calibraciones-pozo", bytes);
        var txt = System.Text.Encoding.UTF8.GetString(resp);
        string? error = null;
        if (st == 200)
        {
            string? acuse = null; try { acuse = (string?)JsonNode.Parse(txt)?["hash"]; } catch (JsonException) { }
            if (acuse != hash) error = "El acuse de TRAZA no coincide con la huella enviada.";
        }
        else
        {
            string msg; try { msg = (string?)JsonNode.Parse(txt)?["error"] ?? txt; } catch (JsonException) { msg = txt; }
            error = st == 502 ? msg : $"TRAZA rechazó la calibración (HTTP {st}): {msg}";
        }
        if (error != null) { await pozo.Pedir("POST", $"api/calibracion/{Uri.EscapeDataString(id)}/error", new { error }); throw new InvalidOperationException(error); }
        log.LogInformation("Calibración del pozo {id} recibida por TRAZA (huella verificada)", id);
        return await pozo.Pedir("POST", $"api/calibracion/{Uri.EscapeDataString(id)}/acuse", new { hash, conformidad = (string?)paq["resultados"]?["conformidad"] });
    }

    /* ================= Recolector: bandeja del agente → «Mis pruebas» ================= */
    public DateTime? UltimaRevision { get; private set; }
    public string? ErrorRecoleccion { get; private set; }
    readonly SemaphoreSlim una = new(1, 1);

    public async Task<int> Recoger()
    {
        if (!await una.WaitAsync(0)) return 0;
        var n = 0;
        try
        {
            var lista = await pozo.Pedir("GET", "api/cerradas");
            foreach (var c in lista.EnumerateArray())
            {
                var id = S(c, "id")!; var hash = S(c, "hash")!;
                var ya = registro.Buscar(id);
                if (ya == null)
                {
                    var bytes = await pozo.Bytes("api/cerradas/" + Uri.EscapeDataString(id));
                    if (Convert.ToHexStringLower(SHA256.HashData(bytes)) != hash) throw new InvalidOperationException($"La prueba {id} llegó del agente con otra huella: no se registra.");
                    DateTime? fecha(string p) => c.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.String ? v.GetDateTime() : null;
                    var momento = S(c, "momento");
                    var e = new EntradaRegistro
                    {
                        Id = id, Banco = "temperatura", Inicio = fecha("inicio") ?? DateTime.Now, Fin = fecha("fin"), Tid = S(c, "tid"), Tag = S(c, "tag"), Central = S(c, "central"),
                        Descripcion = S(c, "descripcion"), Sensor = S(c, "sensor") ?? "", Tipo = S(c, "tipo") ?? "", Fase = string.IsNullOrEmpty(momento) ? "verificacion" : momento,
                        Resultado = S(c, "resultado") ?? "", Simulada = c.GetProperty("simulada").GetBoolean(), Captura = "pozo",
                        NPuntos = c.GetProperty("nPuntos").GetInt32(), NMuestras = c.GetProperty("nMuestras").GetInt32(), TecnicoNombre = S(c, "tecnicoNombre"),
                        FueraRonda = c.GetProperty("fueraRonda").GetBoolean(), MotivoFueraRonda = S(c, "motivoFueraRonda"), Ronda = S(c, "ronda"),
                        Libre = c.GetProperty("libre").GetBoolean(), Terminacion = S(c, "terminacion"),
                    };
                    // Prueba libre (fase 3): el agente trae su número en «tag»; queda sin tag hasta que el técnico la asocie.
                    if (e.Libre) { e.NumeroLibre = e.Tag is string pl && pl.StartsWith("PL-") ? pl : registro.SiguienteNumeroLibre(); e.DescripcionLibre = e.Descripcion; e.Tag = null; e.Tid = null; e.Central = null; e.Descripcion = null; e.FueraRonda = false; e.MotivoFueraRonda = null; e.Ronda = null; }
                    registro.Guardar(e, bytes, null, S(c, "nombre"));
                    if (e.Hash != hash) throw new InvalidOperationException($"La prueba {id} quedó guardada con otra huella.");
                    if (S(c, "origenDescarte") is string origen) registro.DescartarAutomatica(id, origen, S(c, "motivoDescarte") ?? origen);
                    log.LogInformation("Prueba de temperatura {id} recibida del agente del pozo ({t}, {r})", id, e.Tag ?? "libre", e.Resultado);
                    n++;
                }
                else if (ya.Hash != hash && ya.Estado == "sin_enviar") throw new InvalidOperationException($"La prueba {id} ya estaba en esta PC con otra huella.");
                await pozo.Pedir("POST", $"api/cerradas/{Uri.EscapeDataString(id)}/entregada", new { hash });
            }
            ErrorRecoleccion = null;
        }
        catch (ErrorRemoto e) when (e.Status == 503) { ErrorRecoleccion = null; }   // agente apagado: se revisa en la próxima vuelta
        catch (Exception e) { ErrorRecoleccion = e.Message; log.LogWarning("Bandeja del agente del pozo: {m}", e.Message); }
        finally { UltimaRevision = DateTime.Now; una.Release(); }
        return n;
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            await Recoger();
            try { await Task.Delay(TimeSpan.FromSeconds(5), ct); } catch (OperationCanceledException) { }
        }
    }
}
