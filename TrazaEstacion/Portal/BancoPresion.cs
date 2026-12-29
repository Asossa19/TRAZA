// TRAZA Estación · banco Presión (Fluke 754 como calibrador documentador; plan del 2026-12-04, §4.2).
// Flujo: preparar (tag + ficha + ronda) → cargar al 754 (el agente baja las tareas) → probar en el 754 → leer resultados →
// registrar la prueba (puntos leídos del 754 o capturados a mano) → guardar y enviar a Gestor CP (/cp/api/pruebas).
// - Un «trabajo» es un tag preparado para probar. Un trabajo puede dar varias pruebas (as-found y as-left de un sensor ajustable).
// - Protección de memoria: bajar tareas borra los resultados del 754. El agente respalda siempre antes, y el portal pide
//   confirmación si hay resultados que todavía no quedaron en una prueba de esta PC.
// - El rango, la tolerancia y los puntos salen de Gestor CP (datos de placa), nunca del Historian.
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TrazaEstacion.Portal;

public sealed record FotoDto(string? Mime, string? Datos);
public sealed record FichaDto(string? Observaciones, List<FotoDto>? Fotos);
public sealed record TrabajoDto(string? Tid, long? RondaId, bool FueraRonda, string? MotivoFueraRonda, bool Simulada, List<long>? Patrones, FichaDto? Ficha);
public sealed record CargarDto(List<string>? Ids, bool AceptarBorrarResultados, bool Reemplazar = false);
public sealed record AnularDto(string? Motivo);
public sealed record PuntoDto(int N, string? Sentido, double? NominalPct, double? Presion, double? Salida);
public sealed record PresostatoDto(double? Disparo, double? Reposicion);
public sealed record PruebaDto(string? Fase, List<PuntoDto>? Puntos, PresostatoDto? Presostato, int? Resultado754, string? Notas);
public sealed record FotoMeta(int N, string Mime, string Sha256, long Bytes);
/* Prueba libre de presión (fase 3): descripción, datos del sensor escritos por el técnico y puntos (plantilla de Gestor CP o a mano, en fracción del rango). */
public sealed record LibreCpDto(string? Descripcion, JsonElement? Sensor, long? PlantillaId, List<double>? Puntos, bool Simulada, List<long>? Patrones, FichaDto? Ficha);
/* A qué tag quedó asociada una prueba libre (lo que necesita su JSON para enviarse como prueba normal de ese tag). */
public sealed record AsociacionLibre(string Tid, string Tag, string? Central, string? Descripcion, bool FueraRonda, string? MotivoFueraRonda, string? Ronda, long? RondaId, DateTime Fecha);

public sealed class TrabajoPresion
{
    public string Id { get; set; } = "";
    public DateTime Creado { get; set; } = DateTime.Now;
    public string Estado { get; set; } = "preparado";          // preparado · cargado · cerrado · anulado
    public string Tid { get; set; } = "";
    public string Tag { get; set; } = "";
    public string? Central { get; set; }
    public string? UnidadGen { get; set; }
    public string? Descripcion { get; set; }
    public string Tipo { get; set; } = "transmisor";            // transmisor o presostato
    public long SensorId { get; set; }                          // ya no se usa (28-12-2026: sin catálogo de sensores)
    public JsonElement? SensorDatos { get; set; }              // datos del sensor del tag al preparar (viajan con la prueba)
    public string Sensor { get; set; } = "";
    public string? SerieSensor { get; set; }
    public JsonElement Config { get; set; }                     // configuración de Gestor CP en el momento de preparar
    public long? RondaId { get; set; }
    public string? Ronda { get; set; }
    public bool FueraRonda { get; set; }
    public string? MotivoFueraRonda { get; set; }
    public bool Simulada { get; set; }
    public List<long> Patrones { get; set; } = [];
    public JsonElement? PatronesInfo { get; set; }
    public string Clave754 { get; set; } = "";                  // nombre de la tarea en el 754: el tag desde la unidad (sin central), acortado si no cabe
    /// <summary>Nombre con que se cargó la tarea en el 754 (10-12-2026). Las cargadas antes no lo tienen y llevan «G1-».</summary>
    public string? NombreCargado { get; set; }
    public string? Tecnico { get; set; }
    public string? TecnicoNombre { get; set; }
    public string Observaciones { get; set; } = "";
    public List<FotoMeta> Fotos { get; set; } = [];
    public DateTime? Cargado { get; set; }
    public string? Serie754 { get; set; }
    public string? Respaldo754 { get; set; }
    public List<string> Pruebas { get; set; } = [];             // ids del registro local
    public DateTime? Cerrado { get; set; }
    public bool CierreAutomatico { get; set; }                  // 28-12-2026: se terminó solo al recibir TRAZA su última prueba
    public string? MotivoAnulado { get; set; }
    // Prueba libre (fase 3, 28-12-2026): trabajo sin tag. La tarea del 754 se llama LIBRE-<número> y sus pruebas quedan «sin asociar»
    // en esta PC. Al asociarlas a un tag con el trabajo abierto, las pruebas siguientes de este trabajo ya salen asociadas a ese tag.
    public string? NumeroLibre { get; set; }
    public string? DescripcionLibre { get; set; }
    public AsociacionLibre? Asociacion { get; set; }
    public string NombreEn754 => NombreCargado ?? (Cargado != null ? "G1-" + Clave754 : Clave754);
}

public sealed class BancoPresion(Registro registro, ClienteTraza traza, ClienteAgente agente, ILogger<BancoPresion> log)
{
    readonly string dir = Path.Combine(registro.Datos, "presion");
    readonly object lk = new();
    List<TrabajoPresion>? _trabajos;
    static readonly JsonSerializerOptions OpLocal = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    static readonly CultureInfo CI = CultureInfo.InvariantCulture;

    List<TrabajoPresion> Trabajos
    {
        get
        {
            if (_trabajos != null) return _trabajos;
            Directory.CreateDirectory(dir);
            var f = Path.Combine(dir, "trabajos.json");
            try { if (File.Exists(f)) _trabajos = JsonSerializer.Deserialize<List<TrabajoPresion>>(File.ReadAllText(f), OpLocal); } catch (Exception e) { log.LogError(e, "trabajos.json ilegible"); }
            return _trabajos ??= [];
        }
    }
    void Guardar()
    {
        var f = Path.Combine(dir, "trabajos.json"); var tmp = f + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(Trabajos, OpLocal), Encoding.UTF8);
        File.Move(tmp, f, true);
    }
    public List<TrabajoPresion> Lista(bool todos) { TerminarCompletos(); lock (lk) return Trabajos.Where(t => todos || t.Estado is "preparado" or "cargado").OrderByDescending(t => t.Creado).ToList(); }
    public TrabajoPresion? Buscar(string id) { TerminarCompletos(); lock (lk) return Trabajos.FirstOrDefault(t => t.Id == id); }

    /* 28-12-2026: el trabajo se termina solo cuando TRAZA recibió la última prueba que le faltaba (antes había que pulsar
       «Terminar trabajo» y se olvidaba). Solo verificación: al recibirse esa prueba. Ajustable: al recibirse la As-left, o la
       As-found si cumple (no hizo falta ajustar). Si después la revisión técnica de TRAZA la rechaza, se prepara un trabajo nuevo. */
    public static List<string> Fases(TrabajoPresion t) =>
        P(t.Config, "fases").ValueKind == JsonValueKind.Array ? P(t.Config, "fases").EnumerateArray().Select(x => x.GetString() ?? "").ToList() : ["verificacion"];
    public static bool Completo(TrabajoPresion t, IEnumerable<EntradaRegistro> mias)
    {
        var rec = mias.Where(e => e.TrabajoId == t.Id && e.Estado == "recibida").ToList();
        if (rec.Count == 0) return false;
        var fases = Fases(t);
        if (fases.Contains("as_left"))
            return rec.Any(e => e.Fase == "as_left") || rec.Any(e => e.Fase == "as_found" && (e.ResultadoServidor ?? e.Resultado) == "cumple");
        return fases.All(f => rec.Any(e => e.Fase == f));
    }
    void TerminarCompletos()
    {
        var reg = registro.Lista();   // fuera del candado propio: el registro tiene el suyo
        lock (lk)
        {
            var listos = Trabajos.Where(t => t.Estado is "preparado" or "cargado" && Completo(t, reg)).ToList();
            if (listos.Count == 0) return;
            foreach (var t in listos)
            {
                t.Estado = "cerrado"; t.Cerrado = reg.Where(e => e.TrabajoId == t.Id && e.Recibida != null).Max(e => e.Recibida) ?? DateTime.Now; t.CierreAutomatico = true;
                log.LogInformation("Trabajo de presión {tag} terminado solo: TRAZA recibió su prueba.", t.Tag);
            }
            Guardar();
        }
    }
    public string? Foto(string id, int n) => Directory.Exists(Path.Combine(dir, "trabajos", id)) ? Directory.GetFiles(Path.Combine(dir, "trabajos", id), $"foto_{n}.*").FirstOrDefault() : null;

    static string? S(JsonElement o, string p) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    static double? D(JsonElement o, string p) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
    static long? L(JsonElement o, string p) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : null;
    static bool B(JsonElement o, string p) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.True;
    static JsonElement P(JsonElement o, string p) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(p, out var v) ? v : default;
    static bool Ascii(string s) => s.All(ch => ch >= 0x21 && ch <= 0x7E);

    // 10-12-2026: el nombre de la tarea en el 754 tiene hasta 32 caracteres. Antes, si el tag no cabía, se usaba el ID de TRAZA
    // (G1-TG-003107), que en el 754 no dice nada. Ahora se acorta el tag: sin tildes, palabras largas abreviadas y, si aún no cabe, cortado.
    // 10-12-2026 (tarde): sin «G1-» y sin la central, empezando por la unidad (CHOCO2_U2_PRESION_X → U2_PRESION_X), para que se lea en la pantalla del 754.
    static string DesdeUnidad(string tag, string? central)
    {
        var p = tag.Split('_');
        int u = Array.FindIndex(p, x => System.Text.RegularExpressions.Regex.IsMatch(x, @"^U\d+$", System.Text.RegularExpressions.RegexOptions.IgnoreCase));
        if (u > 0 && u < p.Length - 1) return string.Join('_', p[u..]);
        if (!string.IsNullOrWhiteSpace(central) && tag.StartsWith(central + "_", StringComparison.OrdinalIgnoreCase) && tag.Length > central.Length + 1) return tag[(central.Length + 1)..];
        return tag;
    }
    static readonly (string, string)[] Abreviaturas =
    {
        ("TEMPERATURA", "TEMP"), ("TRANSFORMADOR", "TRAFO"), ("DIFERENCIAL", "DIF"), ("HIDRAULICA", "HID"), ("HIDRAULICO", "HID"),
        ("GENERADOR", "GEN"), ("COJINETE", "COJ"), ("DESCARGA", "DESC"), ("SUCCION", "SUC"), ("PRESION", "PRES"), ("ENTRADA", "ENT"),
        ("SALIDA", "SAL"), ("TURBINA", "TURB"), ("ACEITE", "AC"), ("TUBERIA", "TUB"), ("FORZADA", "FZ"), ("VALVULA", "VALV"),
        ("REGULADOR", "REG"), ("ENFRIAMIENTO", "ENF"), ("LUBRICACION", "LUB"), ("NIVEL", "NIV"), ("CAUDAL", "CAU"),
    };
    // Si otro trabajo abierto (de otro tag) ya usa ese nombre acortado, se usa el ID de TRAZA para no repetir nombres en el 754.
    string ClaveUnica(string tag, string tid, string? central)
    {
        var b = DesdeUnidad(tag, central);
        var c = b.Length <= 32 && Ascii(b) ? b : ClaveCorta(b);
        if (c.Length == 0) return tid;
        lock (lk) return Trabajos.Any(x => x.Tid != tid && x.Estado is "preparado" or "cargado" && x.Clave754.Equals(c, StringComparison.OrdinalIgnoreCase)) ? tid : c;
    }
    static string ClaveCorta(string tag)
    {
        var s = new string(tag.Normalize(System.Text.NormalizationForm.FormD).Where(ch => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(ch) != System.Globalization.UnicodeCategory.NonSpacingMark).ToArray())
            .Replace(' ', '_').ToUpperInvariant();
        s = new string(s.Where(ch => ch >= 0x21 && ch <= 0x7E).ToArray());
        foreach (var (largo, corto) in Abreviaturas)
        {
            if (s.Length <= 32) break;
            s = System.Text.RegularExpressions.Regex.Replace(s, $@"(?<=^|[_\-]){largo}(?=$|[_\-])", corto);
        }
        return s.Length <= 32 ? s : s[..32].TrimEnd('_', '-');
    }
    static string Iso(DateTime d) => new DateTimeOffset(d).ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", CI);

    /* ================= Preparar ================= */
    public async Task<TrabajoPresion> Preparar(TrabajoDto d)
    {
        if (string.IsNullOrWhiteSpace(d.Tid)) throw new ArgumentException("Elija el tag.");
        var yo = await traza.Get("cp/api/yo");
        if (!B(yo, "tecnico")) throw new InvalidOperationException("Su cuenta no tiene rol de técnico en Gestor CP.");
        var cfg = await traza.Get("cp/api/tags/" + Uri.EscapeDataString(d.Tid.Trim()) + "/configuracion");
        // 28-12-2026 (datos del sensor en el tag): la copia completa de los datos del sensor viaja con la prueba (los de este momento).
        var sensorTag = P(await traza.Get("cp/api/tags/" + Uri.EscapeDataString(d.Tid.Trim())), "sensor");
        if (!B(cfg, "listo"))
            throw new InvalidOperationException("Ese tag todavía no se puede probar: " + string.Join(" ", P(cfg, "faltan").EnumerateArray().Select(x => x.GetString())));
        var tid = S(cfg, "tid")!;
        lock (lk)
            if (Trabajos.FirstOrDefault(t => t.Tid == tid && t.Estado is "preparado" or "cargado") is { } abierto)
                throw new InvalidOperationException($"Ya hay un trabajo abierto para ese tag (preparado el {abierto.Creado:dd/MM HH:mm}). Úselo o anúlelo en el banco.");

        // Ronda: la elegida (en curso, de la central, que incluya el tag y asignada al técnico) o fuera de ronda con motivo.
        string? rondaNombre = null; var motivo = (d.MotivoFueraRonda ?? "").Trim();
        if (d.FueraRonda)
        {
            if (d.RondaId != null) throw new ArgumentException("Elija una ronda o marque «fuera de ronda», no las dos cosas.");
            if (motivo.Length < 3) throw new ArgumentException("Indique el motivo de la prueba fuera de ronda.");
            if (motivo.Length > 500) motivo = motivo[..500];
        }
        else if (d.RondaId is long rid)
        {
            var dr = await traza.Get($"cp/api/rondas/{rid}");
            var r = P(dr, "ronda");
            if (S(r, "estado") == "cerrada") throw new InvalidOperationException("Esa ronda ya está cerrada.");
            if (S(r, "estado") == "programada") throw new InvalidOperationException($"Esa ronda todavía no empieza (inicia el {S(r, "inicio")}).");
            if (!P(dr, "tags").EnumerateArray().Any(t => S(t, "tid") == tid)) throw new InvalidOperationException("El tag no forma parte de esa ronda.");
            var tecnicos = P(r, "tecnicos").ValueKind == JsonValueKind.Array ? P(r, "tecnicos").EnumerateArray().Select(x => x.GetString() ?? "").ToList() : [];
            var cuenta = S(yo, "cuenta") ?? "";
            if (tecnicos.Count > 0 && !tecnicos.Any(x => string.Equals(x, cuenta, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("Usted no está asignado a esa ronda. Para probar el tag use «fuera de ronda» con el motivo.");
            rondaNombre = $"{S(r, "central")}{(S(r, "unidad_gen") is string ug ? " " + ug.Replace(",", "+") : "")} · {S(r, "nombre")}";
        }
        else if (!d.Simulada) throw new ArgumentException("Elija la ronda o marque «fuera de ronda» con el motivo.");

        var (patrones, patInfo) = await ValidarPatrones(d.Patrones, d.Simulada);
        var (obs, bytesFotos) = ValidarFicha(d.Ficha);

        var sen = P(cfg, "sensor");
        var serie = S(sen, "serie");
        var tag = S(cfg, "tag") ?? tid;
        var t = new TrabajoPresion
        {
            Id = Guid.NewGuid().ToString("N")[..12], Tid = tid, Tag = tag, Central = S(cfg, "central"), UnidadGen = S(cfg, "unidad_gen"), Descripcion = S(cfg, "descripcion"),
            Tipo = S(cfg, "tipo") ?? "transmisor", SensorDatos = sensorTag.ValueKind == JsonValueKind.Object ? sensorTag.Clone() : null, SerieSensor = serie,
            Sensor = (string.Join(' ', new[] { S(sen, "marca"), S(sen, "modelo") }.Where(x => !string.IsNullOrWhiteSpace(x))) is { Length: > 0 } mm ? mm : (S(cfg, "tipo") == "presostato" ? "Presostato" : "Transmisor")) + (serie != null ? " · " + serie : ""),
            Config = cfg, RondaId = d.FueraRonda ? null : d.RondaId, Ronda = rondaNombre, FueraRonda = d.FueraRonda, MotivoFueraRonda = d.FueraRonda ? motivo : null,
            Simulada = d.Simulada, Patrones = patrones, PatronesInfo = patInfo,
            // El nombre de la tarea en el 754 tiene hasta 32 caracteres ASCII: el tag desde la unidad (acortado si no cabe; ver ClaveUnica).
            Clave754 = ClaveUnica(tag, tid, S(cfg, "central")),
            Tecnico = S(yo, "cuenta"), TecnicoNombre = S(yo, "nombre"), Observaciones = obs,
        };
        return Alta(t, bytesFotos);
    }
    TrabajoPresion Alta(TrabajoPresion t, List<(string mime, byte[] b)> bytesFotos)
    {
        var carpeta = Path.Combine(dir, "trabajos", t.Id);
        Directory.CreateDirectory(carpeta);
        foreach (var ((mime, b), i) in bytesFotos.Select((x, i) => (x, i + 1)))
        {
            File.WriteAllBytes(Path.Combine(carpeta, $"foto_{i}.{(mime == "image/png" ? "png" : mime == "image/webp" ? "webp" : "jpg")}"), b);
            t.Fotos.Add(new FotoMeta(i, mime, Convert.ToHexStringLower(SHA256.HashData(b)), b.Length));
        }
        lock (lk) { Trabajos.Add(t); Guardar(); }
        log.LogInformation("Trabajo {id} preparado: {tag} ({tipo}){sim}", t.Id, t.Tag, t.Tipo, t.Simulada ? " SIMULADO" : "");
        return t;
    }
    // Patrones: deben existir y estar activos; en una prueba real, vigentes.
    async Task<(List<long>, JsonElement?)> ValidarPatrones(List<long>? elegidos, bool simulada)
    {
        var patrones = (elegidos ?? []).Distinct().ToList();
        JsonElement? patInfo = null;
        if (patrones.Count > 0)
        {
            var todos = await traza.Get("cp/api/patrones");
            var usados = todos.EnumerateArray().Where(x => L(x, "id") is long id && patrones.Contains(id)).ToList();
            if (usados.Count != patrones.Count) throw new ArgumentException("Uno de los patrones elegidos no existe en Gestor CP.");
            if (usados.FirstOrDefault(x => L(x, "activo") == 0) is { ValueKind: JsonValueKind.Object } ina) throw new ArgumentException($"El patrón {S(ina, "serie")} está inactivo.");
            if (!simulada && usados.FirstOrDefault(x => S(x, "estado") == "vencido") is { ValueKind: JsonValueKind.Object } v)
                throw new InvalidOperationException($"El patrón {S(v, "serie")} tiene el certificado vencido ({S(v, "vence")}): no sirve para una prueba real.");
            patInfo = JsonSerializer.SerializeToElement(usados);
        }
        return (patrones, patInfo);
    }
    // Ficha: observaciones y de 1 a 3 fotos.
    static (string obs, List<(string mime, byte[] b)> fotos) ValidarFicha(FichaDto? ficha)
    {
        var obs = (ficha?.Observaciones ?? "").Trim();
        if (obs.Length < 3) throw new ArgumentException("Escriba las observaciones del sensor (o use «Sin observaciones»).");
        if (obs.Length > 2000) obs = obs[..2000];
        var fotos = ficha?.Fotos ?? [];
        if (fotos.Count is < 1 or > 3) throw new ArgumentException("Agregue entre 1 y 3 fotos del sensor.");
        var bytesFotos = new List<(string mime, byte[] b)>();
        foreach (var (x, i) in fotos.Select((x, i) => (x, i + 1)))
        {
            var datos = x.Datos ?? ""; var mime = x.Mime ?? "";
            var coma = datos.IndexOf(',');
            if (datos.StartsWith("data:", StringComparison.Ordinal) && coma > 0) { mime = datos[5..datos.IndexOf(';')]; datos = datos[(coma + 1)..]; }
            if (mime is not ("image/jpeg" or "image/png" or "image/webp")) throw new ArgumentException($"Foto {i}: formato no permitido ({mime}).");
            byte[] b; try { b = Convert.FromBase64String(datos); } catch (FormatException) { throw new ArgumentException($"Foto {i}: datos no válidos."); }
            if (b.Length == 0 || b.Length > 4_000_000) throw new ArgumentException($"Foto {i}: demasiado grande (máx. 4 MB).");
            bytesFotos.Add((mime, b));
        }
        return (obs, bytesFotos);
    }

    /* ================= Prueba libre (fase 3, 28-12-2026) =================
       Un sensor sin tag (repuesto, sensor nuevo): el técnico escribe sus datos, TRAZA solo los revisa (no guarda nada) y la Estación
       arma la misma configuración que daría Gestor CP para un tag. La tarea del 754 se llama LIBRE-<número>. */
    public async Task<TrabajoPresion> PrepararLibre(LibreCpDto d, string numero)
    {
        var desc = (d.Descripcion ?? "").Trim();
        if (desc.Length < 3) throw new ArgumentException("Escriba una descripción para reconocer la prueba libre (por ejemplo «Repuesto bodega, caja 3»).");
        if (desc.Length > 200) desc = desc[..200];
        if (d.Sensor is not { ValueKind: JsonValueKind.Object } sd) throw new ArgumentException("Faltan los datos del sensor.");
        var yo = await traza.Get("cp/api/yo");
        if (!B(yo, "tecnico")) throw new InvalidOperationException("Su cuenta no tiene rol de técnico en Gestor CP.");
        var s = P(await traza.Post("cp/api/sensor/validar", new { sensor = sd }), "sensor").Clone();
        var tipo = S(s, "tipo") ?? "transmisor";
        object? plantilla = null; object? presostato = null; double? tol = null;
        if (tipo == "transmisor")
        {
            tol = D(s, "tolerancia_pct") ?? D(s, "exactitud_pct");
            if (D(s, "rango_min") == null || D(s, "rango_max") == null) throw new ArgumentException("Falta el rango de placa del transmisor.");
            if (tol == null) throw new ArgumentException("El transmisor no tiene tolerancia ni exactitud: la prueba quedaría sin veredicto.");
            if (d.Puntos is { Count: > 0 } pm)
            {
                if (pm.Count is < 2 or > 21 || pm.Any(x => !double.IsFinite(x) || x < 0 || x > 1)) throw new ArgumentException("Los puntos manuales van de 2 a 21, dentro del rango de placa.");
                plantilla = new { id = (long?)null, nombre = "Puntos manuales", puntos = pm };
            }
            else
            {
                var pls = (await traza.Get("cp/api/plantillas")).EnumerateArray().ToList();
                var pl = d.PlantillaId is long pid ? pls.FirstOrDefault(x => L(x, "id") == pid) : pls.FirstOrDefault(x => L(x, "por_defecto") == 1);
                if (pl.ValueKind != JsonValueKind.Object) throw new ArgumentException("No se encontró la plantilla de puntos elegida.");
                plantilla = new { id = L(pl, "id"), nombre = S(pl, "nombre"), puntos = P(pl, "puntos") };
            }
        }
        else
        {
            if (D(s, "punto_disparo") == null) throw new ArgumentException("Falta el punto de disparo del presostato.");
            presostato = new
            {
                punto_disparo = D(s, "punto_disparo"), sube = L(s, "sube") is long su ? su == 1 : (bool?)null, normal_cerrado = L(s, "normal_cerrado") is long nc ? nc == 1 : (bool?)null,
                tolerancia = D(s, "tolerancia_disparo"), banda_min = D(s, "banda_min"), banda_max = D(s, "banda_max"),
            };
        }
        var ajustable = L(s, "ajustable") == 1;
        // La misma forma que GET /cp/api/tags/{tid}/configuracion (la usan la carga al 754 y el cálculo local).
        var cfg = JsonSerializer.SerializeToElement(new
        {
            version = 1, tid = (string?)null, tag = numero, nombre_propuesto = (string?)null, central = (string?)null, unidad_gen = (string?)null, descripcion = desc, tipo,
            sensor = new
            {
                marca = S(s, "marca"), modelo = S(s, "modelo"), serie = S(s, "serie"), unidad = S(s, "unidad"), rango_min = D(s, "rango_min"), rango_max = D(s, "rango_max"),
                operacion_min = D(s, "operacion_min"), operacion_max = D(s, "operacion_max"), salida = S(s, "salida"), exactitud_pct = D(s, "exactitud_pct"),
                tolerancia_pct = D(s, "tolerancia_pct"), ajustable, lazo_754 = L(s, "lazo_754") != 0,
            },
            tolerancia_pct = tol, fases = ajustable ? new[] { "as_found", "as_left" } : new[] { "verificacion" },
            plantilla, presostato, listo = true, faltan = Array.Empty<string>(), prueba_libre = new { numero, descripcion = desc },
        });
        var (patrones, patInfo) = await ValidarPatrones(d.Patrones, d.Simulada);
        var (obs, bytesFotos) = ValidarFicha(d.Ficha);
        var serie = S(s, "serie");
        var t = new TrabajoPresion
        {
            Id = Guid.NewGuid().ToString("N")[..12], Tid = "", Tag = numero, Descripcion = desc, Tipo = tipo, SensorDatos = s, SerieSensor = serie,
            Sensor = (string.Join(' ', new[] { S(s, "marca"), S(s, "modelo") }.Where(x => !string.IsNullOrWhiteSpace(x))) is { Length: > 0 } mm ? mm : (tipo == "presostato" ? "Presostato" : "Transmisor")) + (serie != null ? " · " + serie : ""),
            Config = cfg, Simulada = d.Simulada, Patrones = patrones, PatronesInfo = patInfo,
            Clave754 = "LIBRE-" + numero[3..], NumeroLibre = numero, DescripcionLibre = desc,
            Tecnico = S(yo, "cuenta"), TecnicoNombre = S(yo, "nombre"), Observaciones = obs,
        };
        return Alta(t, bytesFotos);
    }
    /* Al asociar las pruebas de una libre con su trabajo todavía abierto, las pruebas siguientes de ese trabajo ya salen asociadas. */
    public void Asociar(string trabajoId, AsociacionLibre? a)
    {
        lock (lk)
        {
            var t = Trabajos.FirstOrDefault(x => x.Id == trabajoId);
            if (t == null || t.NumeroLibre == null) return;
            t.Asociacion = a; Guardar();
        }
    }

    public TrabajoPresion Anular(string id, string? motivo)
    {
        var m = (motivo ?? "").Trim();
        if (m.Length < 3) throw new ArgumentException("Indique por qué se anula el trabajo.");
        lock (lk)
        {
            var t = Trabajos.FirstOrDefault(x => x.Id == id) ?? throw new KeyNotFoundException("No existe ese trabajo.");
            if (t.Estado is "cerrado" or "anulado") throw new InvalidOperationException("El trabajo ya está terminado.");
            t.Estado = "anulado"; t.Cerrado = DateTime.Now; t.MotivoAnulado = m.Length > 500 ? m[..500] : m; Guardar();
            return t;
        }
    }
    public TrabajoPresion Cerrar(string id)
    {
        lock (lk)
        {
            var t = Trabajos.FirstOrDefault(x => x.Id == id) ?? throw new KeyNotFoundException("No existe ese trabajo.");
            if (t.Estado is "cerrado" or "anulado") throw new InvalidOperationException("El trabajo ya está terminado.");
            if (t.Pruebas.Count == 0) throw new InvalidOperationException("El trabajo no tiene pruebas: anúlelo en lugar de cerrarlo.");
            t.Estado = "cerrado"; t.Cerrado = DateTime.Now; Guardar();
            return t;
        }
    }

    /* ================= Cargar al 754 ================= */
    static object Tarea(TrabajoPresion t)
    {
        var c = t.Config; var sen = P(c, "sensor");
        var serie = t.SerieSensor is string s && s.Length <= 16 && s.All(ch => ch >= 0x20 && ch <= 0x7E) ? s : "";
        if (t.Tipo == "presostato")
        {
            var p = P(c, "presostato");
            var pd = D(p, "punto_disparo") ?? 0; var tol = D(p, "tolerancia");
            var bmin = D(p, "banda_min"); var bmax = D(p, "banda_max");
            // El 754 exige banda mínima < máxima; si el sensor no las tiene, se arma una amplia (el veredicto lo da Gestor CP con los datos de placa).
            if (bmin == null || bmax == null || !(bmax > bmin)) { bmin ??= 0; bmax = Math.Max((bmin ?? 0) + 0.001, pd); }
            return new
            {
                tipo = "presostato", tag = t.Clave754, serie, puntoDisparo = pd, tolerancia = tol is > 0 ? tol : Math.Max(0.01, pd * 0.02),
                bandaMuertaMin = bmin, bandaMuertaMax = bmax, sube = P(p, "sube").ValueKind != JsonValueKind.False, normalCerrado = P(p, "normal_cerrado").ValueKind == JsonValueKind.True,
            };
        }
        var puntos = P(P(c, "plantilla"), "puntos") is { ValueKind: JsonValueKind.Array } pa ? pa.EnumerateArray().Select(x => x.GetDouble()).ToArray() : null;
        return new
        {
            tipo = "transmisor", tag = t.Clave754, serie, rangoMin = D(sen, "rango_min"), rangoMax = D(sen, "rango_max"),
            toleranciaPct = D(c, "tolerancia_pct"), puntos, alimentarLazo = P(sen, "lazo_754").ValueKind != JsonValueKind.False, // 10-12-2026: según el sensor (Gestor CP); sin dato, 24 V del 754
        };
    }

    public async Task<object> Cargar(CargarDto d)
    {
        var ids = (d.Ids ?? []).Distinct().ToList();
        if (ids.Count == 0) throw new ArgumentException("Elija los trabajos que va a cargar.");
        if (ids.Count > 20) throw new ArgumentException("Se cargan hasta 20 tareas por vez.");
        List<TrabajoPresion> ts;
        lock (lk) ts = ids.Select(id => Trabajos.FirstOrDefault(t => t.Id == id) ?? throw new KeyNotFoundException($"No existe el trabajo {id}.")).ToList();
        if (ts.FirstOrDefault(t => t.Estado != "preparado") is { } x) throw new InvalidOperationException($"{x.Tag}: el trabajo no está «preparado» ({x.Estado}).");
        if (ts.Select(t => t.Simulada).Distinct().Count() > 1) throw new InvalidOperationException("No mezcle trabajos simulados y reales en la misma carga.");
        // 10-12-2026: nombre corto (sin «G1-» ni central). Los trabajos preparados antes se renombran al cargarlos.
        foreach (var t in ts.Where(x => x.NumeroLibre == null)) { var c = ClaveUnica(t.Tag, t.Tid, t.Central); lock (lk) t.Clave754 = c; }   // libres: LIBRE-<número>

        if (ts[0].Simulada)
        {
            // Práctica: no se toca el 754. Si el agente responde, arma las tareas solo en la PC para validar los datos (simular: true).
            JsonElement? armado = null; string? aviso = null;
            var (st, j) = await agente.Llamar("POST", "api/bajar", new { simular = true, tareas = ts.Select(Tarea).ToList() });
            if (st == 200) armado = j;
            else if (st is 400) throw new ArgumentException("El agente rechazó las tareas: " + ClienteTraza.MensajeDe(j, "datos no válidos."));
            else aviso = ClienteTraza.MensajeDe(j, $"Agente HTTP {st}") + " (práctica: se continúa sin el 754).";
            lock (lk) { foreach (var t in ts) { t.Estado = "cargado"; t.Cargado = DateTime.Now; t.NombreCargado = t.Clave754; t.Serie754 = "SIMULADO"; } Guardar(); }
            return new { simulado = true, trabajos = ts.Select(t => t.Id), armado, aviso };
        }

        var r = await agente.Pedir("POST", "api/bajar", new { simular = false, aceptarBorrarResultados = d.AceptarBorrarResultados, reemplazar = d.Reemplazar, tareas = ts.Select(Tarea).ToList() });
        var serie754 = S(P(r, "instrumento"), "serie");
        var verificado = P(r, "verificado").ValueKind == JsonValueKind.True;
        lock (lk) { foreach (var t in ts) { t.Estado = "cargado"; t.Cargado = DateTime.Now; t.NombreCargado = t.Clave754; t.Serie754 = serie754; t.Respaldo754 = S(r, "respaldo"); } Guardar(); }
        log.LogWarning("Cargadas {n} tareas al 754 {s} (verificado: {v}; resultados borrados: {b})", ts.Count, serie754, verificado, L(r, "resultadosBorrados"));
        return new { simulado = false, trabajos = ts.Select(t => t.Id), bajada = r, verificado };
    }

    /* Cuando el agente se niega a bajar porque el 754 tiene resultados: cuáles ya quedaron en una prueba de esta PC. */
    public object EstadoResultados(JsonElement memoria)
    {
        var serie = S(P(memoria, "instrumento"), "serie");
        var res = P(memoria, "resultados");
        if (res.ValueKind != JsonValueKind.Array) return Array.Empty<object>();
        var lista = registro.Lista();
        return res.EnumerateArray().Select((x, i) =>
        {
            var origen = Origen(serie, x);
            var e = lista.FirstOrDefault(p => p.Origen754 == origen && p.Estado != "descartada");
            return new { indice = i, nombre = S(x, "nombre"), fecha = S(x, "fecha"), tipo = S(x, "tipo"), prueba = e?.Id, estado_prueba = e?.Estado };
        }).ToList();
    }
    static string Origen(string? serie, JsonElement r) => $"{serie}|{S(r, "fecha")}|{S(r, "nombre")}|{L(r, "grupo")}";

    /* ================= Leer resultados ================= */
    JsonElement? ultima;
    public JsonElement? UltimaLectura
    {
        get
        {
            if (ultima != null) return ultima;
            var f = Path.Combine(dir, "ultima_lectura_754.json");
            try { if (File.Exists(f)) ultima = JsonDocument.Parse(File.ReadAllBytes(f)).RootElement.Clone(); } catch { }
            return ultima;
        }
    }

    public async Task<object> Leer()
    {
        var m = await agente.Pedir("POST", "api/subir");
        ultima = m;
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, "ultima_lectura_754.json"), JsonSerializer.SerializeToUtf8Bytes(m, new JsonSerializerOptions { WriteIndented = true }));
        return Resumen(m);
    }

    /* Cada resultado del 754 con el trabajo que le corresponde (por el nombre de la tarea o el tag que lleva) y, si se pudieron
       interpretar, sus valores: disparo y reposición de un presostato, o los puntos de un transmisor (presión y corriente);
       el resultado crudo del 754 viaja completo con la prueba. */
    public object Resumen(JsonElement m)
    {
        var serie = S(P(m, "instrumento"), "serie");
        List<TrabajoPresion> abiertos; lock (lk) abiertos = Trabajos.Where(t => t.Estado is "cargado" or "preparado").ToList();
        var lista = registro.Lista();
        var res = P(m, "resultados").ValueKind == JsonValueKind.Array ? P(m, "resultados").EnumerateArray().ToList() : [];
        return new
        {
            instrumento = P(m, "instrumento"), fecha = S(m, "fecha"), respaldo = S(m, "respaldo"),
            tareas = P(m, "tareas").ValueKind == JsonValueKind.Array ? P(m, "tareas").EnumerateArray().Select(t => S(t, "nombre")).ToList() : [],
            resultados = res.Select((x, i) =>
            {
                var claves = Claves(x);
                var trabajo = abiertos.FirstOrDefault(t => claves.Any(k => k.Equals(t.NombreEn754, StringComparison.OrdinalIgnoreCase) || k.Equals(t.Clave754, StringComparison.OrdinalIgnoreCase)));
                var origen = Origen(serie, x);
                var e = lista.FirstOrDefault(p => p.Origen754 == origen && p.Estado != "descartada");
                return new { indice = i, grupo = L(x, "grupo"), nombre = S(x, "nombre"), fecha = S(x, "fecha"), tipo = S(x, "tipo"), claves, trabajo = trabajo?.Id, presostato = Presostato(x), puntos = PuntosTransmisor(x), prueba = e?.Id, estado_prueba = e?.Estado };
            }).ToList(),
        };
    }
    static List<string> Claves(JsonElement r)
    {
        var k = new List<string>();
        if (S(r, "nombre") is string n) k.Add(n.Trim());
        foreach (var a in P(r, "atomos").ValueKind == JsonValueKind.Array ? P(r, "atomos").EnumerateArray() : Enumerable.Empty<JsonElement>())
            if (P(a, "tagInfo") is { ValueKind: JsonValueKind.Array } ti) k.AddRange(ti.EnumerateArray().Select(x => (x.GetString() ?? "").Trim()).Where(x => x.Length > 0));
        return k.Distinct().ToList();
    }
    static object? Presostato(JsonElement r)
    {
        foreach (var a in P(r, "atomos").ValueKind == JsonValueKind.Array ? P(r, "atomos").EnumerateArray() : Enumerable.Empty<JsonElement>())
        {
            var swt = P(P(a, "estado"), "swt");
            if (swt.ValueKind != JsonValueKind.Object) continue;
            double? V(string c) => D(P(swt, c), "valor");
            return new { disparo = V("swtTrip1"), reposicion = V("swtReset1"), punto = V("swtSetpoint1"), unidad = S(P(swt, "swtSetpoint1"), "unidad"), banda = V("swtDeadband1") };
        }
        return null;
    }

    /* Puntos de un transmisor (10-12-2026): cada «Estado guardado» del resultado es un punto. sSetPoint = presión nominal del 754,
       sPrimary = presión que midió el módulo (bar), mPrimary = corriente medida (el 754 la da en A: se pasa a mA), error = error que
       calculó el 754 (% del alcance). Los estados sin presión o sin corriente se omiten. */
    static List<object>? PuntosTransmisor(JsonElement r)
    {
        var l = new List<object>();
        foreach (var a in P(r, "atomos").ValueKind == JsonValueKind.Array ? P(r, "atomos").EnumerateArray() : Enumerable.Empty<JsonElement>())
        {
            var e = P(P(a, "estado"), "root");
            if (e.ValueKind != JsonValueKind.Object || S(P(e, "mcMode"), "texto") != "Current") continue;
            double? sp = D(P(e, "sSetPoint"), "valor"), pr = D(P(e, "sPrimary"), "valor"), ma = D(P(e, "mPrimary"), "valor");
            if (pr == null || ma == null) continue;
            if (S(P(e, "mPrimary"), "unidad") == "mA") ma *= 1000;   // valor en A, texto en mA
            l.Add(new { n = l.Count + 1, nominal = sp, presion = Math.Round(pr.Value, 6), salida = Math.Round(ma.Value, 6), error_754 = D(P(e, "error"), "valor") });
        }
        return l.Count > 0 ? l : null;
    }

    /* ================= Registrar la prueba ================= */
    public EntradaRegistro RegistrarPrueba(string id, PruebaDto d, string version)
    {
        var t = Buscar(id) ?? throw new KeyNotFoundException("No existe ese trabajo.");
        if (t.Estado is not ("cargado" or "preparado")) throw new InvalidOperationException($"El trabajo está {t.Estado}: no admite pruebas nuevas.");
        var fases = P(t.Config, "fases").ValueKind == JsonValueKind.Array ? P(t.Config, "fases").EnumerateArray().Select(x => x.GetString()).ToList() : ["verificacion"];
        var fase = string.IsNullOrWhiteSpace(d.Fase) ? fases[0] ?? "verificacion" : d.Fase.Trim();
        if (!fases.Contains(fase)) throw new ArgumentException($"Fase no válida para este sensor ({string.Join(", ", fases)}).");
        var sen = P(t.Config, "sensor");

        // Resultado del 754 del que sale la prueba (de la última lectura): fecha, instrumento y el resultado crudo completo.
        JsonElement? r754 = null; JsonElement instr = default; string? origen = null;
        if (d.Resultado754 is int ir)
        {
            var m = UltimaLectura ?? throw new InvalidOperationException("Primero lea los resultados del 754.");
            var rs = P(m, "resultados");
            if (rs.ValueKind != JsonValueKind.Array || ir < 0 || ir >= rs.GetArrayLength()) throw new ArgumentException("Ese resultado ya no está en la última lectura del 754: vuelva a leer.");
            r754 = rs[ir]; instr = P(m, "instrumento");
            origen = Origen(S(instr, "serie"), r754.Value);
            if (registro.Lista().FirstOrDefault(p => p.Origen754 == origen && p.Estado != "descartada") is { } ya)
                throw new InvalidOperationException($"Ese resultado del 754 ya se registró en la prueba de {ya.Tag ?? ya.NumeroLibre} ({ya.Inicio:dd/MM HH:mm}).");
        }
        else if (!t.Simulada && t.Serie754 is string s754 && s754 != "SIMULADO" && UltimaLectura is { } ul && S(P(ul, "instrumento"), "serie") == s754) instr = P(ul, "instrumento");

        var puntos = new List<PuntoDto>(); PresostatoDto? pres = null;
        if (t.Tipo == "transmisor")
        {
            puntos = (d.Puntos ?? []).Where(x => x.Presion != null || x.Salida != null).OrderBy(x => x.N).ToList();
            if (puntos.Count < 2) throw new ArgumentException("Registre al menos dos puntos (presión aplicada y corriente medida).");
            if (puntos.Any(x => x.Presion is not double p || !double.IsFinite(p) || x.Salida is not double s || !double.IsFinite(s)))
                throw new ArgumentException("Cada punto necesita la presión aplicada (bar) y la corriente medida (mA).");
            if (puntos.Any(x => x.Salida is < 0 or > 30)) throw new ArgumentException("La corriente medida va en mA (por ejemplo 12,003).");
            puntos = puntos.Select((x, i) => x with { N = i + 1 }).ToList();
        }
        else
        {
            pres = d.Presostato;
            if (pres?.Disparo is not double dd || !double.IsFinite(dd)) throw new ArgumentException("Registre la presión de disparo (bar).");
            if (pres.Reposicion is double rp && !double.IsFinite(rp)) throw new ArgumentException("La presión de reposición no es válida.");
        }

        var calc = Calcular(t, puntos, pres);
        var ahora = DateTime.Now;
        var inicio = r754 is { } rr && DateTime.TryParse(S(rr, "fecha"), CI, DateTimeStyles.AssumeLocal, out var f754) ? f754 : ahora;
        var idPrueba = Guid.NewGuid().ToString("D");
        var libre = t.NumeroLibre != null;
        var payload = new
        {
            // Prueba libre (fase 3): sin tag ni ronda; si el trabajo ya se asoció a un tag, se asocia abajo (PruebasLibres.Aplicar).
            id = idPrueba, tipo = t.Tipo, fase, tid = libre ? null : t.Tid, ronda_id = libre ? null : t.RondaId, sensor = t.SensorDatos,
            fuera_ronda = !libre && t.FueraRonda, motivo_fuera_ronda = libre ? null : t.MotivoFueraRonda,
            inicio = Iso(inicio), fin = Iso(r754 != null ? inicio : ahora), simulada = t.Simulada,
            estacion = Environment.MachineName, version_estacion = version,
            patrones = t.Patrones,
            equipo = new
            {
                fabricante = "Fluke", modelo = t.Simulada ? "754 (simulado)" : S(instr, "modelo") ?? "754", serie = t.Simulada ? null : S(instr, "serie") ?? t.Serie754,
                firmware = S(instr, "firmware"), simulado = t.Simulada, patrones = t.PatronesInfo,
            },
            config = new
            {
                banco = "presion", captura = r754 != null ? "754" : "manual", tarea_754 = t.NombreEn754, cargada = t.Cargado is DateTime c ? Iso(c) : null, respaldo_754 = t.Respaldo754,
                rango_min = D(sen, "rango_min"), rango_max = D(sen, "rango_max"), tolerancia_pct = D(t.Config, "tolerancia_pct"),
                plantilla = P(t.Config, "plantilla"), presostato = P(t.Config, "presostato"), configuracion_cp = t.Config,
            },
            resultado_754 = r754,
            ficha = new
            {
                preparada = Iso(t.Creado), observaciones = t.Observaciones,
                fotos = t.Fotos.Select(fm => new { n = fm.N, mime = fm.Mime, sha256 = fm.Sha256, bytes = fm.Bytes, datos = Convert.ToBase64String(File.ReadAllBytes(Foto(t.Id, fm.N) ?? throw new InvalidOperationException($"Falta la foto {fm.N} del trabajo."))) }),
            },
            puntos = puntos.Select(x => new { n = x.N, sentido = x.Sentido is "sube" or "baja" ? x.Sentido : null, nominal_pct = x.NominalPct, presion = x.Presion, salida = x.Salida }),
            presostato = pres == null ? null : new { disparo = pres.Disparo, reposicion = pres.Reposicion },
            notas = (string?)null,
            formato = 1,
        };
        var nodo = JsonSerializer.SerializeToNode(payload, Registro.OpEnvio)!.AsObject();
        var e = new EntradaRegistro
        {
            Id = idPrueba, Banco = "presion", TrabajoId = t.Id, Inicio = inicio, Fin = r754 != null ? inicio : ahora,
            Tid = libre ? null : t.Tid, Tag = libre ? null : t.Tag, Central = libre ? null : t.Central, Descripcion = libre ? null : t.Descripcion,
            Sensor = t.Sensor, Tipo = t.Tipo, Fase = fase, Resultado = calc.resultado, ErrorMaxPct = calc.errMax, Simulada = t.Simulada, Captura = r754 != null ? "754" : "manual",
            NPuntos = puntos.Count, TecnicoNombre = t.TecnicoNombre ?? t.Tecnico, FueraRonda = !libre && t.FueraRonda, MotivoFueraRonda = libre ? null : t.MotivoFueraRonda,
            RondaId = libre ? null : t.RondaId, Ronda = libre ? null : t.Ronda, Origen754 = origen,
            Libre = libre, NumeroLibre = t.NumeroLibre, DescripcionLibre = t.DescripcionLibre,
        };
        if (libre && t.Asociacion is { } a) PruebasLibres.Aplicar(nodo, e, a);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(nodo, Registro.OpEnvio);
        registro.Guardar(e, bytes, null);
        lock (lk) { t.Pruebas.Add(e.Id); Guardar(); }
        return e;
    }

    /* Mismo cálculo que Gestor CP (el oficial lo hace el servidor): salida esperada = 4 + 16·(P − mín)/(máx − mín); error en % del alcance. */
    public static (string resultado, double? errMax) Calcular(TrabajoPresion t, List<PuntoDto> puntos, PresostatoDto? pres)
    {
        var sen = P(t.Config, "sensor");
        if (t.Tipo == "transmisor")
        {
            double? mn = D(sen, "rango_min"), mx = D(sen, "rango_max"), tol = D(t.Config, "tolerancia_pct");
            if (mn == null || mx == null || !(mx > mn)) return ("sin_veredicto", null);
            var errs = puntos.Where(x => x.Presion != null && x.Salida != null).Select(x => (x.Salida!.Value - (4 + 16 * (x.Presion!.Value - mn.Value) / (mx.Value - mn.Value))) / 16 * 100).ToList();
            if (errs.Count == 0) return ("sin_veredicto", null);
            var emax = errs.OrderByDescending(Math.Abs).First();
            return (tol == null ? "sin_veredicto" : errs.All(e => Math.Abs(e) <= tol + 1e-9) ? "cumple" : "no_cumple", emax);
        }
        var p = P(t.Config, "presostato");
        double? pd = D(p, "punto_disparo"), tl = D(p, "tolerancia"), bmin = D(p, "banda_min"), bmax = D(p, "banda_max");
        if (pres?.Disparo is not double dis || pd == null) return ("sin_veredicto", null);
        var crit = new List<bool>();
        if (tl != null) crit.Add(Math.Abs(dis - pd.Value) <= tl + 1e-9);
        if (pres.Reposicion is double rep && (bmin != null || bmax != null)) { var b = Math.Abs(dis - rep); crit.Add((bmin == null || b >= bmin - 1e-9) && (bmax == null || b <= bmax + 1e-9)); }
        return (crit.Count == 0 ? "sin_veredicto" : crit.All(x => x) ? "cumple" : "no_cumple", null);
    }
}
public sealed record LimpiarDto(string? Serie, bool Tareas, string? Confirmacion);
