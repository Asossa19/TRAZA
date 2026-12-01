// Gestor CT · piezas de la Estación que hablan con el servidor central:
// - ServidorCT: cliente HTTP con la cuenta de Windows de quien usa la Estación (puente /api/ct/* y envío de pruebas).
// - Trabajo: tag + sensor (o sensor libre) sobre el que se hará la prueba. El sensor define R0, hilos, R de cable y clase.
// - Registro: guarda cada prueba terminada en datos\pruebas (JSON exacto que se envía + Excel de respaldo) y la envía.
//   La prueba queda "recibida" solo si el acuse del servidor trae la misma huella SHA-256 y los mismos conteos.
//   Las pendientes se reintentan solas; las recibidas se conservan 12 meses (configurable) y luego se borran.
using System.Globalization;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

public sealed class ConfigServidor
{
    public string Url { get; set; } = "http://localhost:5082";
    public string UsuarioDesarrollo { get; set; } = "";   // solo si el servidor está en modo Desarrollo (misma PC)
    public int TimeoutS { get; set; } = 60;
    public int ReintentoMin { get; set; } = 2;
    public int ConservarDias { get; set; } = 365;
}

public sealed record TrabajoDto(string? Tid, bool Libre, long SensorId, string? Momento, string? MotivoFueraRonda = null, FichaDto? Ficha = null);
// Ficha del sensor que el técnico llena en "Preparar prueba": revisión visual, observaciones, confirmaciones y fotos (data URL o base64).
public sealed record FichaDto(string? Observaciones, Dictionary<string, string>? Revision, bool SerieConfirmada, bool DimensionesConfirmadas, List<FotoDto>? Fotos, bool? SensorCambiado = null);
public sealed record FotoDto(string? Mime, string? Datos);

/* Ficha aceptada (va en el trabajo y luego dentro del JSON de la prueba). Las fotos se guardan aparte de lo que se publica
   en el estado (que se emite varias veces por segundo): solo viajan sus metadatos. */
public sealed class Ficha
{
    public DateTime Preparada { get; set; } = DateTime.Now;
    public string Observaciones { get; set; } = "";
    public Dictionary<string, string> Revision { get; set; } = new();
    public bool SerieConfirmada { get; set; }
    public bool DimensionesConfirmadas { get; set; }
    public bool? SensorCambiado { get; set; }   // ¿el sensor físico se cambió en esta visita? (pregunta obligatoria en la ficha de un tag)
    public List<FotoMeta> Fotos { get; set; } = new();
    [JsonIgnore] public List<byte[]> Datos { get; set; } = new();
}
public sealed record FotoMeta(int N, string Mime, string Sha256, long Bytes);
public sealed record ObservacionesDto(string? Observaciones, string? MotivoFueraRonda = null, string? Motivo = null);

public sealed class Trabajo
{
    public string? Tid { get; set; }
    public string? Tag { get; set; }
    public string? Central { get; set; }
    public string? Descripcion { get; set; }
    public bool Libre { get; set; }
    public string Momento { get; set; } = "";            // "", "as_found" o "as_left"
    public long SensorId { get; set; }
    public JsonElement Sensor { get; set; }              // ficha completa del sensor tal como está en el servidor
    public PerfilSensor Perfil { get; set; } = new();    // lo que usa la medición (R0, hilos, R de cable, clase)
    public string? Tecnico { get; set; }
    public string? TecnicoNombre { get; set; }
    public DateTime Fijado { get; set; } = DateTime.Now;
    public bool FueraRonda { get; set; }                 // el tag no está en una ronda en curso asignada al técnico
    public string? MotivoFueraRonda { get; set; }
    public string? Ronda { get; set; }                   // nombre de la ronda en curso, si está en ronda
    public Ficha? Ficha { get; set; }                    // ficha del sensor (obligatoria para iniciar la prueba)
}

public sealed record PruebaCerrada(EstadoBarrido Barrido, List<Muestra> Muestras, string Idn, string Ch1Serie, string Ch1Conv, string Ch2Conv, bool Simulado, Ajustes Ajustes);

public sealed class ServidorCT(IHttpClientFactory http, ConfigServidor cfg)
{
    public static readonly string Version = typeof(ServidorCT).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
    HttpClient C()
    {
        var c = http.CreateClient("ct");
        if (!string.IsNullOrWhiteSpace(cfg.UsuarioDesarrollo)) c.DefaultRequestHeaders.Add("X-Usuario-Dev", cfg.UsuarioDesarrollo);
        c.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("GestorCT-Estacion", Version));
        return c;
    }
    string SinConexion(Exception e) => $"No se pudo conectar con el servidor del Gestor CT ({cfg.Url}): {e.Message}";

    public async Task<(int status, string tipo, byte[] cuerpo)> Reenviar(string metodo, string rutaYConsulta, byte[]? cuerpo)
    {
        try
        {
            using var req = new HttpRequestMessage(new HttpMethod(metodo), "api/" + rutaYConsulta.TrimStart('/'));
            if (cuerpo != null) { req.Content = new ByteArrayContent(cuerpo); req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json"); }
            using var r = await C().SendAsync(req);
            return ((int)r.StatusCode, r.Content.Headers.ContentType?.ToString() ?? "application/json", await r.Content.ReadAsByteArrayAsync());
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return (502, "application/json; charset=utf-8", JsonSerializer.SerializeToUtf8Bytes(new { error = SinConexion(e), sin_conexion = true }));
        }
    }
    async Task<JsonElement> Get(string ruta)
    {
        var (st, _, b) = await Reenviar("GET", ruta, null);
        var j = b.Length > 0 ? JsonDocument.Parse(b).RootElement.Clone() : default;
        if (st != 200) throw new InvalidOperationException(j.ValueKind == JsonValueKind.Object && j.TryGetProperty("error", out var e) ? e.GetString() : $"Servidor: HTTP {st}");
        return j;
    }
    public Task<(int status, string texto)> EnviarPrueba(byte[] json) => Publicar("api/pruebas", json);
    public Task<(int status, string texto)> EnviarCalibracion(byte[] json) => Publicar("api/calibraciones-pozo", json);
    async Task<(int status, string texto)> Publicar(string ruta, byte[] json)
    {
        try
        {
            using var contenido = new ByteArrayContent(json); contenido.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            using var r = await C().PostAsync(ruta, contenido);
            return ((int)r.StatusCode, await r.Content.ReadAsStringAsync());
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return (0, SinConexion(e)); }
    }

    public async Task<(int status, string texto)> InformarDescarte(byte[] json)
    {
        try
        {
            using var contenido = new ByteArrayContent(json); contenido.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            using var r = await C().PostAsync("api/descartes", contenido);
            return ((int)r.StatusCode, await r.Content.ReadAsStringAsync());
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return (0, SinConexion(e)); }
    }

    static string? S(JsonElement o, string p) => o.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    static double? D(JsonElement o, string p) => o.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
    static long? L(JsonElement o, string p) => o.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : null;

    /* Arma el trabajo con datos frescos del servidor y valida que se pueda probar con el 9143. */
    public async Task<Trabajo> ArmarTrabajo(TrabajoDto d)
    {
        if (d.Momento is not (null or "" or "as_found" or "as_left")) throw new ArgumentException("Momento no válido.");
        var yo = await Get("yo");
        if (yo.TryGetProperty("tecnico", out var esTec) && !esTec.GetBoolean()) throw new InvalidOperationException("Su cuenta no tiene rol de técnico en el Gestor CT.");
        var ds = await Get($"sensores/{d.SensorId}");
        var s = ds.GetProperty("sensor");
        if (S(s, "tipo") != "RTD") throw new InvalidOperationException("Por ahora la Estación prueba solo RTD (Pt100 / Pt1000): es lo que mide el canal 2 del 9143.");
        var faltan = new[] { ("r0", "R0"), ("hilos", "número de hilos"), ("clase", "clase IEC 60751") }.Where(x => !s.TryGetProperty(x.Item1, out var v) || v.ValueKind == JsonValueKind.Null).Select(x => x.Item2).ToList();
        if (faltan.Count > 0) throw new InvalidOperationException("Faltan datos del sensor: " + string.Join(", ", faltan) + ". Complételos antes de la prueba.");
        var t = new Trabajo
        {
            Libre = d.Libre, Momento = d.Momento ?? "", SensorId = d.SensorId, Sensor = s,
            Tecnico = S(yo, "cuenta"), TecnicoNombre = S(yo, "nombre"),
            Perfil = new PerfilSensor
            {
                // Marca, modelo y serie son opcionales (30-11-2026): sin ellos, el nombre es el elemento y el n.º interno del sensor.
                Id = "ct-" + d.SensorId, Nombre = NombreSensor(s, d.SensorId), Serie = SinRelleno(S(s, "serie")) ?? "",
                R0 = D(s, "r0") ?? 100, Hilos = (int)(L(s, "hilos") ?? 3), RCableOhm = D(s, "r_cable_ohm") ?? 0, ClaseObjetivo = S(s, "clase") is "NA" ? "C" : S(s, "clase") ?? "B",   // clase NA (no aplica): se evalúa como clase C
                Notas = S(s, "notas") ?? ""
            }
        };
        if (t.Perfil.Nombre.Length > 60) t.Perfil.Nombre = t.Perfil.Nombre[..60];
        if (t.Perfil.Serie.Length > 40) t.Perfil.Serie = t.Perfil.Serie[..40];
        if (t.Perfil.Notas.Length > 300) t.Perfil.Notas = t.Perfil.Notas[..300];
        t.Perfil.Validar();
        if (!d.Libre)
        {
            if (string.IsNullOrWhiteSpace(d.Tid)) throw new ArgumentException("Elija el tag.");
            var dt = await Get("tags/" + Uri.EscapeDataString(d.Tid));
            var tag = dt.GetProperty("tag");
            if (L(tag, "aplica") == 0) throw new InvalidOperationException("Ese tag está marcado como “no se calibra”.");
            if (L(tag, "sensor_id") != d.SensorId) throw new InvalidOperationException("Ese sensor no es el que está instalado en el tag. Registre primero el cambio de sensor.");
            t.Tid = S(tag, "tid"); t.Tag = S(tag, "tag"); t.Central = S(tag, "central"); t.Descripcion = S(tag, "descripcion");
            // Opción C: fuera de las rondas en curso asignadas al técnico se puede probar, pero con motivo (el servidor también lo valida).
            var asig = await Get("tags/" + Uri.EscapeDataString(d.Tid) + "/asignacion");
            t.FueraRonda = !(asig.TryGetProperty("en_ronda", out var er) && er.GetBoolean());
            if (!t.FueraRonda && asig.TryGetProperty("ronda", out var ro) && ro.ValueKind == JsonValueKind.Object) t.Ronda = S(ro, "nombre");
            var motivo = (d.MotivoFueraRonda ?? "").Trim();
            if (t.FueraRonda && motivo.Length < 3)
                throw new InvalidOperationException("Ese tag no está en una ronda en curso asignada a usted. Para probarlo use “Otro tag (fuera de ronda)” e indique el motivo.");
            t.MotivoFueraRonda = t.FueraRonda ? (motivo.Length > 500 ? motivo[..500] : motivo) : null;
        }
        t.Ficha = ValidarFicha(d.Ficha, t.Perfil.Serie);
        return t;
    }

    // «NA», «N/A», «NA1», «S/N», «GEN-…», «Genérico»…: el dato no existe (marca, modelo y serie son opcionales desde el 30-11-2026).
    public static string? SinRelleno(string? s) => s == null || s.Trim().Length == 0 || s.Trim().StartsWith("GEN-", StringComparison.OrdinalIgnoreCase)
        || System.Text.RegularExpressions.Regex.IsMatch(s.Trim(), @"^(N\.?\s*/?\s*A\.?\d*|S\s*/?\s*N|-+|—|gen[eé]rico|no\s+aplica|sin\s+(serie|marca|modelo))$", System.Text.RegularExpressions.RegexOptions.IgnoreCase) ? null : s.Trim();
    static string NombreSensor(JsonElement s, long id)
    {
        var n = string.Join(' ', new[] { SinRelleno(S(s, "fabricante")), SinRelleno(S(s, "modelo")) }.Where(x => x != null));
        return n.Length > 0 ? n : $"{S(s, "elemento") ?? "Sensor"} n.º {id}";
    }
    static readonly string[] ItemsRevision = ["vaina", "cabezal", "cable"];
    static readonly string[] ValoresRevision = ["bien", "danado", "na"];
    /* La ficha es obligatoria: sin ella no hay trabajo y no se puede iniciar la prueba. El servidor vuelve a validarla al recibir la prueba. */
    static Ficha ValidarFicha(FichaDto? f, string serie)
    {
        if (f == null) throw new InvalidOperationException("Falta la ficha del sensor: complete “Preparar prueba” (revisión, observaciones y foto).");
        // La serie es opcional: solo si el sensor tiene una se pide confirmarla en el sensor físico.
        var conSerie = serie.Length > 0;
        if (conSerie && !f.SerieConfirmada) throw new InvalidOperationException("Confirme que la serie del sensor físico coincide con la registrada.");
        if (!f.DimensionesConfirmadas) throw new InvalidOperationException("Confirme las dimensiones del sensor.");
        var rev = f.Revision ?? new();
        var falta = ItemsRevision.FirstOrDefault(k => !rev.TryGetValue(k, out var v) || !ValoresRevision.Contains(v));
        if (falta != null) throw new InvalidOperationException($"Complete la revisión visual ({falta}).");
        var obs = (f.Observaciones ?? "").Trim();
        if (obs.Length < 3) throw new InvalidOperationException("Escriba las observaciones del sensor (o marque “Sin observaciones”).");
        if (ItemsRevision.Any(k => rev[k] == "danado") && obs.Length < 10) throw new InvalidOperationException("Hay un daño marcado en la revisión visual: descríbalo en las observaciones.");
        var fotos = f.Fotos ?? [];
        if (fotos.Count is < 1 or > 3) throw new InvalidOperationException("Agregue entre 1 y 3 fotos del sensor.");
        var r = new Ficha
        {
            Observaciones = obs.Length > 2000 ? obs[..2000] : obs, Revision = ItemsRevision.ToDictionary(k => k, k => rev[k]),
            SerieConfirmada = conSerie, DimensionesConfirmadas = true, SensorCambiado = f.SensorCambiado
        };
        foreach (var x in fotos)
        {
            var datos = x.Datos ?? ""; var mime = x.Mime ?? "";
            var coma = datos.IndexOf(',');   // acepta "data:image/jpeg;base64,...."
            if (datos.StartsWith("data:", StringComparison.Ordinal) && coma > 0) { mime = datos[5..datos.IndexOf(';')]; datos = datos[(coma + 1)..]; }
            if (mime is not ("image/jpeg" or "image/png" or "image/webp")) throw new InvalidOperationException($"Foto {r.Fotos.Count + 1}: formato no permitido ({mime}).");
            byte[] b; try { b = Convert.FromBase64String(datos); } catch (FormatException) { throw new InvalidOperationException($"Foto {r.Fotos.Count + 1}: datos no válidos."); }
            if (b.Length == 0 || b.Length > 4_000_000) throw new InvalidOperationException($"Foto {r.Fotos.Count + 1}: demasiado grande (máx. 4 MB).");
            r.Datos.Add(b);
            r.Fotos.Add(new FotoMeta(r.Fotos.Count + 1, mime, Convert.ToHexStringLower(SHA256.HashData(b)), b.Length));
        }
        return r;
    }
}

public sealed class EntradaRegistro
{
    public string Id { get; set; } = "";
    public string Archivo { get; set; } = "";             // nombre base (sin extensión) en datos\pruebas
    public DateTime Inicio { get; set; }
    public DateTime? Fin { get; set; }
    public string? Tid { get; set; }
    public string? Tag { get; set; }
    public string? Central { get; set; }
    public string Sensor { get; set; } = "";
    public string Tipo { get; set; } = "";
    public string? Momento { get; set; }
    public string Resultado { get; set; } = "";
    public string Terminacion { get; set; } = "";
    public bool Simulada { get; set; }
    public string Hash { get; set; } = "";
    public long Bytes { get; set; }
    public int NPuntos { get; set; }
    public int NMuestras { get; set; }
    // sin_enviar (el técnico todavía no decide), pendiente (decidió enviar y aún no llega), enviando, recibida,
    // rechazada (el servidor la rechazó) o descartada (el técnico decidió no enviarla; queda en la PC por trazabilidad).
    public string Estado { get; set; } = "sin_enviar";
    public string? Observaciones { get; set; }             // observaciones del técnico (viajan en el JSON como "notas")
    public string? TecnicoNombre { get; set; }
    public string? Descripcion { get; set; }
    public DateTime? Descartada { get; set; }
    public string? MotivoDescarte { get; set; }
    public string? OrigenDescarte { get; set; }          // tecnico, detenida o interrumpida
    public DateTime? DescarteInformado { get; set; }      // cuándo el servidor recibió el aviso del descarte (el ingeniero lo ve)
    public string? ErrorDescarte { get; set; }            // el servidor rechazó el aviso (no se reintenta)
    public bool FueraRonda { get; set; }
    public string? MotivoFueraRonda { get; set; }
    public string? Ronda { get; set; }
    public int Intentos { get; set; }
    public DateTime? UltimoIntento { get; set; }
    public string? Error { get; set; }
    public DateTime? Recibida { get; set; }               // fecha del acuse del servidor
    public string? EstadoServidor { get; set; }
}

public sealed class Registro(string datos, ServidorCT srv, Pozo pozo, ConfigServidor cfg, ILogger<Registro> log) : BackgroundService
{
    readonly string dir = Path.Combine(datos, "pruebas");
    readonly object lk = new();
    readonly SemaphoreSlim envio = new(1, 1);
    List<EntradaRegistro>? _indice;
    static readonly JsonSerializerOptions OpIndice = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    static readonly JsonSerializerOptions OpEnvio = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower, DefaultIgnoreCondition = JsonIgnoreCondition.Never };
    public static JsonSerializerOptions OpcionesEnvio => OpEnvio;   // mismo formato (snake_case) para las calibraciones del pozo
    static readonly CultureInfo CI = CultureInfo.InvariantCulture;

    List<EntradaRegistro> Indice
    {
        get
        {
            if (_indice != null) return _indice;
            Directory.CreateDirectory(dir);
            var f = Path.Combine(dir, "registro.json");
            try { if (File.Exists(f)) _indice = JsonSerializer.Deserialize<List<EntradaRegistro>>(File.ReadAllText(f), OpIndice); } catch (Exception e) { log.LogError(e, "registro.json ilegible"); }
            return _indice ??= [];
        }
    }
    void GuardarIndice()
    {
        var f = Path.Combine(dir, "registro.json"); var tmp = f + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(Indice, OpIndice), Encoding.UTF8);
        File.Move(tmp, f, true);
    }
    public List<EntradaRegistro> Lista() { lock (lk) return Indice.OrderByDescending(e => e.Inicio).ToList(); }
    void Publicar() => pozo.Emitir("registro", Lista());

    public (string? ruta, string nombre) Archivo(string id, string ext)
    {
        EntradaRegistro? e; lock (lk) e = Indice.FirstOrDefault(x => x.Id == id);
        if (e == null) return (null, "");
        var r = Path.Combine(dir, e.Archivo + ext);
        return File.Exists(r) ? (r, Path.GetFileName(e.Archivo) + ext) : (null, "");
    }

    /* ---------- Carpetas por ronda (en esta PC; el servidor tiene las suyas, solo con pruebas aprobadas) ----------
       datos\pruebas\<central>\<ronda>\      pruebas hechas en una ronda en curso asignada al técnico
       datos\pruebas\<central>\Fuera de ronda\
       datos\pruebas\Pruebas libres\           sensor sin tag
       registro.json se queda en datos\pruebas. "Archivo" guarda la ruta relativa (con /) sin extensión. */
    static string Seg(string? s, string siVacio)
    {
        var inval = Path.GetInvalidFileNameChars();
        var r = new string((s ?? "").Select(c => inval.Contains(c) || c < 32 ? '_' : c).ToArray()).Trim().TrimEnd('.');
        if (r.Length > 80) r = r[..80].TrimEnd();
        return r.Length == 0 ? siVacio : r;
    }
    public static string CarpetaDe(string? tid, string? central, string? ronda, bool fueraRonda) =>
        tid == null ? "Pruebas libres"
        : !fueraRonda && !string.IsNullOrWhiteSpace(ronda) ? Seg(central, "Sin central") + "/" + Seg(ronda, "Ronda")
        : Seg(central, "Sin central") + "/Fuera de ronda";
    // Una sola vez: las pruebas guardadas antes de las carpetas (sueltas en datos\pruebas) pasan a la carpeta de su ronda.
    // Solo se mueven los archivos (JSON y Excel); el contenido y su huella no cambian.
    void Reorganizar()
    {
        lock (lk)
        {
            var n = 0;
            foreach (var e in Indice.Where(x => !x.Archivo.Contains('/') && !x.Archivo.Contains('\\')))
            {
                var nuevo = CarpetaDe(e.Tid, e.Central, e.Ronda, e.FueraRonda) + "/" + e.Archivo;
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(dir, nuevo))!);
                    foreach (var ext in new[] { ".json", ".xlsx" })
                    {
                        string de = Path.Combine(dir, e.Archivo + ext), a = Path.Combine(dir, nuevo + ext);
                        if (File.Exists(de) && !File.Exists(a)) File.Move(de, a);
                    }
                    if (File.Exists(Path.Combine(dir, nuevo + ".json")) || !File.Exists(Path.Combine(dir, e.Archivo + ".json"))) { e.Archivo = nuevo; n++; }
                }
                catch (Exception ex) { log.LogWarning("No se pudo mover la prueba {a} a su carpeta: {m}", e.Archivo, ex.Message); }
            }
            if (n > 0) { GuardarIndice(); log.LogInformation("{n} pruebas guardadas antes se ordenaron en carpetas por ronda", n); }
        }
    }

    /* ---------- Al terminar una prueba: armar el JSON, guardarlo con su Excel y enviarlo ---------- */
    static double? N(double v) => double.IsFinite(v) ? Math.Round(v, 6) : null;
    static readonly Dictionary<string, (double a, double b)> Tol = new() { ["AA"] = (0.10, 0.0017), ["A"] = (0.15, 0.002), ["B"] = (0.30, 0.005), ["C"] = (0.60, 0.01), ["Estándar"] = (1.0, 0.015) };   // «Estándar»: clase interna de Coopelesca, menos exigente que C
    static string Iso(DateTime d) => new DateTimeOffset(d).ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", CI);

    public void PruebaTerminada(PruebaCerrada pc)
    {
        var b = pc.Barrido; var t = b.Trabajo!; var sen = b.Sensor!; var c = b.Config!;
        var id = b.Id ?? Guid.NewGuid().ToString("D");
        var clase = sen.ClaseObjetivo;
        var tipo = c.IdaYVuelta && b.Puntos.Length > 1 ? "histeresis" : b.Puntos.Distinct().Count() == 1 ? "punto_unico" : "multipunto";
        var iMax = Array.IndexOf(b.Puntos, b.Puntos.Max());
        var puntos = b.Resultados.Select(r =>
        {
            var s = r.Est.Sensor;
            double? tol = s != null && Tol.TryGetValue(clase, out var k) ? k.a + k.b * Math.Abs(s.MediaRef) : null;
            bool? cumple = s == null || tol == null || !double.IsFinite(s.Error) ? null : Math.Abs(s.Error) <= tol;
            return new
            {
                n = r.Indice, sentido = r.Indice - 1 > iMax ? "baja" : "sube", consigna = N(r.Consigna),
                inicio = Iso(r.Inicio), estable = Iso(r.Estable), fin = Iso(r.Fin),
                t_ref = s == null ? null : N(s.MediaRef), t_sen = s == null ? null : N(s.MediaUut), r_sen = s == null ? null : N(s.MediaR),
                error = s == null ? null : N(s.Error), desv_est = s == null ? null : N(s.DesvEst), u_exp = s == null ? null : N(s.UExpandida),
                k = s == null ? null : N(s.K), tolerancia = tol is double x ? N(x) : null, cumple, n_muestras = s?.N,
                bloque = N(r.Est.Media), ref_menos_bloque = s == null ? null : N(s.MediaRef - r.Est.Media)
            };
        }).ToList();
        var resultado = puntos.Count == 0 || puntos.Any(p => p.cumple == null) ? "sin_veredicto" : puntos.All(p => p.cumple == true) ? "cumple" : "no_cumple";
        var terminacion = b.Fase switch { "terminado" => "completa", "detenido" => "detenida por el usuario", _ => "interrumpida: " + b.Mensaje };
        var idn = pc.Idn.Split(',');
        var payload = new
        {
            id, tipo, momento = t.Momento, sensor_id = t.SensorId, tid = t.Libre ? null : t.Tid,
            inicio = Iso(b.Inicio ?? DateTime.Now), fin = Iso(b.Fin ?? DateTime.Now), terminacion, simulada = pc.Simulado,
            estacion = Environment.MachineName, version_estacion = ServidorCT.Version,
            equipo = new
            {
                fabricante = idn.Length > 0 ? CultureInfo.CurrentCulture.TextInfo.ToTitleCase(idn[0].Trim().ToLowerInvariant()) : "", modelo = idn.ElementAtOrDefault(1)?.Trim(),
                serie = idn.ElementAtOrDefault(2)?.Trim(), firmware = idn.ElementAtOrDefault(3)?.Trim(), idn = pc.Idn,
                sonda_ref = string.IsNullOrEmpty(pc.Ch1Serie) ? null : $"serie {pc.Ch1Serie} ({pc.Ch1Conv})", conversion_ch2 = pc.Ch2Conv,
                incert_ref_k2_c = pc.Ajustes.IncertReferenciaC, simulado = pc.Simulado,
                // Coeficientes de la referencia en el 9143 y avisos de su revisión (van al informe).
                coef_ref = b.CoefReferencia is { } cr ? new { r0 = cr[0], alfa = cr[1], delta = cr[2], beta = cr[3] } : null,
                avisos_ref = b.AvisosReferencia.Count > 0 ? b.AvisosReferencia : null
            },
            config = new
            {
                modo = c.Modo, puntos = b.Puntos, ida_y_vuelta = c.IdaYVuelta, registro_s = c.RegistroS, timeout_min = c.TimeoutMin, criterio = c.Criterio,
                esperar_sensor = c.EsperarSensor, criterio_estabilidad_c = pc.Ajustes.CriterioEstabilidadC, tiempo_estable_s = pc.Ajustes.TiempoEstableS,
                criterio_sensor_c = pc.Ajustes.CriterioSensorC, factor_k = pc.Ajustes.FactorK, periodo_ms = pc.Ajustes.PeriodoMuestreoMs,
                r_cable_ohm = sen.RCableOhm, al_terminar = c.AlTerminar
            },
            sensor = t.Sensor, clase_objetivo = clase, resultado, notas = (string?)null,
            fuera_ronda = t.FueraRonda, motivo_fuera_ronda = t.MotivoFueraRonda,
            formato = 2,
            ficha = t.Ficha == null ? null : new
            {
                preparada = Iso(t.Ficha.Preparada), observaciones = t.Ficha.Observaciones, revision = t.Ficha.Revision,
                serie_confirmada = t.Ficha.SerieConfirmada, dimensiones_confirmadas = t.Ficha.DimensionesConfirmadas, sensor_cambiado = t.Ficha.SensorCambiado,
                fotos = t.Ficha.Fotos.Select((f, i) => new { n = f.N, mime = f.Mime, sha256 = f.Sha256, bytes = f.Bytes, datos = Convert.ToBase64String(t.Ficha.Datos[i]) })
            },
            puntos,
            muestras = pc.Muestras.Select(m => new
            {
                t = m.T, hora = Iso(m.Hora), bloque = N(m.Temp), consigna = N(m.Consigna), calor = N(m.Calor), estable_eq = m.EstableEquipo,
                t_ref = N(m.Ref), t_sen = N(m.Uut), r_sen = N(m.RUut)
            })
        };
        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload, OpEnvio);
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var inicio = b.Inicio ?? DateTime.Now;
        var nombre = CarpetaDe(t.Libre ? null : t.Tid, t.Central, t.Ronda, t.FueraRonda) + "/"
            + $"{inicio:yyyyMMdd_HHmmss}_{Limpio(t.Libre ? "LIBRE_" + (t.Perfil.Serie.Length > 0 ? t.Perfil.Serie : "sensor" + t.SensorId) : t.Tag ?? "SIN_TAG")}_{id[..8]}{(pc.Simulado ? "_sim" : "")}";
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(dir, nombre))!);
        File.WriteAllBytes(Path.Combine(dir, nombre + ".json"), bytes);
        var e = new EntradaRegistro
        {
            Id = id, Archivo = nombre, Inicio = inicio, Fin = b.Fin, Tid = t.Libre ? null : t.Tid, Tag = t.Libre ? null : t.Tag, Central = t.Central,
            Sensor = t.Perfil.Serie.Length > 0 ? $"{t.Perfil.Nombre} · {t.Perfil.Serie}" : t.Perfil.Nombre, Tipo = tipo, Momento = t.Momento, Resultado = resultado, Terminacion = terminacion,
            Simulada = pc.Simulado, Hash = hash, Bytes = bytes.Length, NPuntos = puntos.Count, NMuestras = pc.Muestras.Count,
            TecnicoNombre = t.TecnicoNombre ?? t.Tecnico, Descripcion = t.Descripcion,
            FueraRonda = t.FueraRonda, MotivoFueraRonda = t.MotivoFueraRonda, Ronda = t.Ronda
        };
        // Una prueba detenida o interrumpida no está completa: no se puede enviar ni aprobar. Se guarda en la PC
        // (por trazabilidad: JSON y Excel con lo que alcanzó a medir) y queda descartada automáticamente.
        if (terminacion != "completa")
        {
            e.Estado = "descartada"; e.Descartada = DateTime.Now; e.OrigenDescarte = b.Fase == "detenido" ? "detenida" : "interrumpida";
            e.MotivoDescarte = (b.Fase == "detenido" ? "Detenida por el técnico" : "Interrumpida: " + b.Mensaje) + $" ({puntos.Count} de {b.Puntos.Length} puntos registrados).";
        }
        EscribirExcelSeguro(e, bytes);
        lock (lk) { Indice.Add(e); GuardarIndice(); }
        log.LogInformation("Prueba {id} guardada en {n} ({b} bytes, sha256 {h}); estado {e}", id, nombre, bytes.Length, hash, e.Estado);
        Publicar();
        if (e.Estado == "descartada") _ = InformarDescartes();   // el ingeniero ve también las pruebas detenidas o interrumpidas
        // No se envía sola: el técnico revisa el informe y decide "Enviar al servidor" o "Descartar".
    }

    /* El técnico decide enviar: se agregan sus observaciones al JSON (campo "notas"), se recalcula la huella y se envía.
       Desde aquí, si falla la conexión, queda "pendiente" y se reintenta sola. */
    public async Task<EntradaRegistro> EnviarConObservaciones(string id, string? observaciones, string? motivoFueraRonda = null)
    {
        EntradaRegistro e; lock (lk) e = Indice.FirstOrDefault(x => x.Id == id) ?? throw new ArgumentException("No existe esa prueba en el registro local.");
        if (e.Estado == "descartada") throw new InvalidOperationException("La prueba fue descartada: no se puede enviar.");
        if (e.Estado == "recibida") return e;
        if (e.Estado == "sin_enviar")
        {
            var obs = (observaciones ?? "").Trim(); if (obs.Length > 2000) obs = obs[..2000];
            var ruta = Path.Combine(dir, e.Archivo + ".json");
            var nodo = System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllBytesAsync(ruta))!.AsObject();
            nodo["notas"] = obs.Length > 0 ? obs : null;
            // Prueba hecha sin motivo y que hoy resulta fuera de ronda (por ejemplo, anterior a la regla): el técnico indica el motivo al enviar.
            var mfr = (motivoFueraRonda ?? "").Trim(); if (mfr.Length > 500) mfr = mfr[..500];
            if (mfr.Length >= 3 && !e.FueraRonda) { nodo["fuera_ronda"] = true; nodo["motivo_fuera_ronda"] = mfr; }
            var bytes = JsonSerializer.SerializeToUtf8Bytes(nodo, OpEnvio);
            await File.WriteAllBytesAsync(ruta, bytes);
            lock (lk)
            {
                e.Observaciones = obs.Length > 0 ? obs : null; e.Hash = Convert.ToHexStringLower(SHA256.HashData(bytes)); e.Bytes = bytes.Length; e.Estado = "pendiente";
                if (mfr.Length >= 3 && !e.FueraRonda) { e.FueraRonda = true; e.MotivoFueraRonda = mfr; }
                GuardarIndice();
            }
            EscribirExcelSeguro(e, bytes);
        }
        return await Enviar(id, manual: true);
    }
    // Descartar: la prueba no se envía (por ejemplo, salió mal y se va a repetir). Nunca se borra: queda en la PC marcada, por
    // trazabilidad, y el servidor recibe un aviso con el motivo (obligatorio) para que el ingeniero lo vea.
    public EntradaRegistro Descartar(string id, string? motivo)
    {
        var m = (motivo ?? "").Trim();
        if (m.Length < 3) throw new ArgumentException("Indique el motivo del descarte.");
        if (m.Length > 500) m = m[..500];
        lock (lk)
        {
            var e = Indice.FirstOrDefault(x => x.Id == id) ?? throw new ArgumentException("No existe esa prueba en el registro local.");
            if (e.Estado is "recibida" or "enviando") throw new InvalidOperationException("La prueba ya llegó (o está llegando) al servidor: no se puede descartar.");
            if (e.Estado == "descartada") return e;
            e.Estado = "descartada"; e.Descartada = DateTime.Now; e.MotivoDescarte = m; e.OrigenDescarte = "tecnico"; e.Error = null;
            GuardarIndice();
            log.LogInformation("Prueba {id} descartada por el técnico: {m}", id, m);
        }
        Publicar();
        _ = InformarDescartes();
        return Lista().First(x => x.Id == id);
    }

    /* Aviso al servidor de cada prueba descartada (solo el resumen: tag, sensor, fechas, resultado, error máximo y motivo).
       Si no hay conexión se reintenta en el ciclo de envíos; si el servidor lo rechaza (4xx) se guarda el error y no se reintenta. */
    readonly SemaphoreSlim avisos = new(1, 1);
    public async Task InformarDescartes()
    {
        if (!await avisos.WaitAsync(0)) return;
        try
        {
            List<EntradaRegistro> pend; lock (lk) pend = Indice.Where(x => x.Estado == "descartada" && x.DescarteInformado == null && x.ErrorDescarte == null).ToList();
            foreach (var e in pend)
            {
                var ruta = Path.Combine(dir, e.Archivo + ".json");
                if (!File.Exists(ruta)) continue;
                using var doc = JsonDocument.Parse(await File.ReadAllBytesAsync(ruta)); var r = doc.RootElement;
                double? errMax = null; int np = 0;
                if (r.TryGetProperty("puntos", out var ps) && ps.ValueKind == JsonValueKind.Array)
                    foreach (var p in ps.EnumerateArray())
                    {
                        np++;
                        if (p.TryGetProperty("error", out var er) && er.ValueKind == JsonValueKind.Number) errMax = Math.Max(errMax ?? 0, Math.Abs(er.GetDouble()));
                    }
                var origen = e.OrigenDescarte ?? ((e.MotivoDescarte ?? "").StartsWith("Detenida") ? "detenida" : (e.MotivoDescarte ?? "").StartsWith("Interrumpida") ? "interrumpida" : "tecnico");
                var aviso = new
                {
                    id = e.Id, tid = e.Tid, sensor_id = r.TryGetProperty("sensor_id", out var si) && si.ValueKind == JsonValueKind.Number ? si.GetInt64() : (long?)null,
                    inicio = Iso(e.Inicio), fin = e.Fin is DateTime f ? Iso(f) : null, descartada = e.Descartada is DateTime d ? Iso(d) : null,
                    tipo = e.Tipo, resultado = e.Resultado, simulada = e.Simulada, n_puntos = np, error_max = errMax is double x ? Math.Round(x, 4) : (double?)null,
                    motivo = string.IsNullOrWhiteSpace(e.MotivoDescarte) ? "Sin motivo (descartada antes de que el motivo fuera obligatorio)" : e.MotivoDescarte,
                    origen, hash = e.Hash, estacion = Environment.MachineName
                };
                var (st, txt) = await srv.InformarDescarte(JsonSerializer.SerializeToUtf8Bytes(aviso, OpEnvio));
                lock (lk)
                {
                    if (st == 200) e.DescarteInformado = DateTime.Now;
                    else if (st is >= 400 and < 500) { try { e.ErrorDescarte = JsonDocument.Parse(txt).RootElement.GetProperty("error").GetString(); } catch { e.ErrorDescarte = $"HTTP {st}"; } }
                    else break;   // sin conexión o error del servidor: se reintenta en el próximo ciclo
                    GuardarIndice();
                }
                log.LogInformation("Aviso de descarte {id}: HTTP {st}", e.Id, st);
            }
            Publicar();
        }
        catch (Exception ex) { log.LogWarning("Avisos de descarte: {m}", ex.Message); }
        finally { avisos.Release(); }
    }
    void EscribirExcelSeguro(EntradaRegistro e, byte[] json)
    {
        try { EscribirExcel(Path.Combine(dir, e.Archivo + ".xlsx"), e, json); }
        catch (Exception ex) { log.LogError(ex, "No se pudo escribir el Excel de la prueba {id}", e.Id); }
    }
    static string Limpio(string s) { var r = new string(s.Select(ch => char.IsLetterOrDigit(ch) || ch is '_' or '-' ? ch : '_').ToArray()); return r.Length > 60 ? r[..60] : r; }

    public async Task<EntradaRegistro> Enviar(string id, bool manual)
    {
        await envio.WaitAsync();
        try
        {
            EntradaRegistro e; lock (lk) e = Indice.FirstOrDefault(x => x.Id == id) ?? throw new ArgumentException("No existe esa prueba en el registro local.");
            if (e.Estado is "recibida" or "descartada" or "sin_enviar") return e;   // sin_enviar: primero decide el técnico
            if (e.Estado == "rechazada" && !manual) return e;
            var ruta = Path.Combine(dir, e.Archivo + ".json");
            var bytes = await File.ReadAllBytesAsync(ruta);
            var hashLocal = Convert.ToHexStringLower(SHA256.HashData(bytes));
            if (hashLocal != e.Hash) { Marcar(e, "rechazada", "El archivo local de la prueba fue modificado después de guardarse (la huella no coincide). No se envía."); return e; }
            Marcar(e, "enviando", null); e.Intentos++; e.UltimoIntento = DateTime.Now;
            var (st, txt) = await srv.EnviarPrueba(bytes);
            if (st == 200)
            {
                using var j = JsonDocument.Parse(txt); var a = j.RootElement;
                var h = a.GetProperty("hash").GetString(); var np = a.GetProperty("n_puntos").GetInt32(); var nm = a.GetProperty("n_muestras").GetInt32();
                if (h == e.Hash && np == e.NPuntos && nm == e.NMuestras)
                {
                    e.Recibida = DateTime.Parse(a.GetProperty("recibida").GetString()!, CI, DateTimeStyles.AdjustToUniversal).ToLocalTime();
                    e.EstadoServidor = a.GetProperty("estado").GetString();
                    Marcar(e, "recibida", null);
                    log.LogInformation("Prueba {id} recibida por el servidor (huella verificada)", id);
                }
                else Marcar(e, "pendiente", $"El acuse del servidor no coincide (huella {h?[..12]}…, {np} puntos, {nm} muestras). Se reintentará.");
            }
            else if (st is 400 or 403 or 409 or 413)
            {
                string msg; try { msg = JsonDocument.Parse(txt).RootElement.GetProperty("error").GetString() ?? txt; } catch { msg = txt; }
                Marcar(e, "rechazada", $"El servidor rechazó la prueba (HTTP {st}): {msg}");
            }
            else Marcar(e, "pendiente", st == 0 ? txt : $"El servidor respondió HTTP {st}. Se reintentará.");
            return e;
        }
        finally { envio.Release(); }
    }
    void Marcar(EntradaRegistro e, string estado, string? error)
    {
        lock (lk) { e.Estado = estado; e.Error = error; GuardarIndice(); }
        Publicar();
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        // Al arrancar: lo que quedó "enviando" (la Estación se cerró en medio) vuelve a pendiente.
        lock (lk) { foreach (var e in Indice.Where(x => x.Estado == "enviando")) e.Estado = "pendiente"; if (Indice.Count > 0) GuardarIndice(); }
        try { Reorganizar(); Publicar(); } catch (Exception e) { log.LogWarning("Carpetas por ronda: {m}", e.Message); }
        var ultimaLimpieza = DateTime.MinValue;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                List<string> pend; lock (lk) pend = Indice.Where(x => x.Estado == "pendiente").Select(x => x.Id).ToList();
                foreach (var id in pend) { if (ct.IsCancellationRequested) break; await Enviar(id, manual: false); }
                await InformarDescartes();
                if (DateTime.Now - ultimaLimpieza > TimeSpan.FromHours(24)) { Limpiar(); ultimaLimpieza = DateTime.Now; }
            }
            catch (Exception e) { log.LogWarning("Reintento de envíos: {m}", e.Message); }
            try { await Task.Delay(TimeSpan.FromMinutes(Math.Max(1, cfg.ReintentoMin)), ct); } catch (OperationCanceledException) { }
        }
    }
    // Solo se borran pruebas ya recibidas por el servidor y más antiguas que ConservarDias. Nunca las pendientes.
    void Limpiar()
    {
        var limite = DateTime.Now.AddDays(-Math.Max(30, cfg.ConservarDias));
        lock (lk)
        {
            var viejas = Indice.Where(x => x.Estado is "recibida" or "descartada" && x.Inicio < limite).ToList();
            foreach (var e in viejas)
            {
                foreach (var ext in new[] { ".json", ".xlsx" }) try { File.Delete(Path.Combine(dir, e.Archivo + ext)); } catch { }
                Indice.Remove(e);
            }
            if (viejas.Count > 0) { GuardarIndice(); log.LogInformation("Se borraron {n} pruebas locales ya recibidas y de más de {d} días", viejas.Count, cfg.ConservarDias); }
        }
    }

    /* ---------- Excel de respaldo (3 hojas: Resumen, Puntos, Muestras) ---------- */
    // Se arma desde el JSON de la prueba (el mismo que se envía), así siempre coincide con lo enviado, observaciones incluidas.
    void EscribirExcel(string ruta, EntradaRegistro e, byte[] json)
    {
        using var doc = JsonDocument.Parse(json); var r = doc.RootElement;
        static string? T(JsonElement o, string p) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(p, out var v) && v.ValueKind != JsonValueKind.Null ? v.ToString() : null;
        static object? V(JsonElement o, string p) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(p, out var v) ? v.ValueKind switch
        { JsonValueKind.Number => v.GetDouble(), JsonValueKind.True => "Sí", JsonValueKind.False => "No", JsonValueKind.Null or JsonValueKind.Undefined => null, _ => v.ToString() } : null;
        var s = r.TryGetProperty("sensor", out var sx) ? sx : default; var eq = r.TryGetProperty("equipo", out var ex) ? ex : default;
        var fi = r.TryGetProperty("ficha", out var fx) ? fx : default;
        var resumen = new List<object?[]>
        {
            new object?[] { "Gestor CT · prueba de sensor de temperatura", null },
            new object?[] { "Id de la prueba", e.Id }, new object?[] { "Huella SHA-256 del envío", e.Hash },
            new object?[] { "Tipo", e.Tipo + (string.IsNullOrEmpty(e.Momento) ? "" : " · " + e.Momento) },
            new object?[] { "Tag", e.Tag ?? "Prueba libre (sin tag)" }, new object?[] { "ID del tag", e.Tid }, new object?[] { "Central", e.Central }, new object?[] { "Descripción", e.Descripcion },
            new object?[] { "Sensor", $"{T(s, "fabricante")} {T(s, "modelo")}".Trim() is { Length: > 0 } nom ? nom : "Sin marca ni modelo" },
            new object?[] { "Serie", ServidorCT.SinRelleno(T(s, "serie")) ?? "sin serie" }, new object?[] { "Elemento", T(s, "elemento") },
            new object?[] { "R0 (Ω)", T(s, "r0") }, new object?[] { "Hilos", T(s, "hilos") }, new object?[] { "Clase objetivo", T(r, "clase_objetivo") }, new object?[] { "R de cable (Ω)", T(s, "r_cable_ohm") },
            // Dimensiones en pulgadas desde el 28-11-2026 (las pruebas anteriores traen las de mm).
            new object?[] { "Diámetro de vaina (mm)", T(s, "diametro_vaina_mm") ?? T(s, "diametro_mm") },
            T(s, "longitud_pulg") != null || T(s, "longitud_mm") == null
                ? new object?[] { "Longitud (pulg)", T(s, "longitud_pulg") } : new object?[] { "Longitud (mm)", T(s, "longitud_mm") },
            T(s, "insercion_pulg") != null || T(s, "insercion_mm") == null
                ? new object?[] { "Inserción (pulg)", T(s, "insercion_pulg") } : new object?[] { "Inserción (mm)", T(s, "insercion_mm") },
            new object?[] { "Inicio", e.Inicio.ToString("yyyy-MM-dd HH:mm:ss") }, new object?[] { "Fin", e.Fin?.ToString("yyyy-MM-dd HH:mm:ss") },
            new object?[] { "Terminación", e.Terminacion }, new object?[] { "Resultado", e.Resultado }, new object?[] { "Técnico", e.TecnicoNombre },
            new object?[] { "Equipo", T(eq, "idn") }, new object?[] { "Referencia CH1", T(eq, "sonda_ref") },
            new object?[] { "U referencia (k=2, °C)", V(eq, "incert_ref_k2_c") }, new object?[] { "Simulada", e.Simulada ? "SÍ (sin validez metrológica)" : "No" },
            new object?[] { "Observaciones del técnico", T(r, "notas") },
            new object?[] { "Ficha · observaciones del sensor", T(fi, "observaciones") },
            new object?[] { "Ficha · revisión visual", fi.ValueKind == JsonValueKind.Object && fi.TryGetProperty("revision", out var rv) && rv.ValueKind == JsonValueKind.Object
                ? string.Join(" · ", rv.EnumerateObject().Select(x => $"{x.Name}: {x.Value.GetString() switch { "bien" => "bien", "danado" => "con daño", "na" => "no aplica", var o => o }}")) : null },
            new object?[] { "Ficha · fotos", fi.ValueKind == JsonValueKind.Object && fi.TryGetProperty("fotos", out var fo) && fo.ValueKind == JsonValueKind.Array ? $"{fo.GetArrayLength()} (dentro del JSON de la prueba)" : null },
            new object?[] { "Estación", T(r, "estacion") }, new object?[] { "Versión", T(r, "version_estacion") },
        };
        var cabP = new object?[] { "#", "Sentido", "Consigna (°C)", "T ref (°C)", "T sensor (°C)", "R (Ω)", "Error (°C)", "U k=2 (°C)", "Tolerancia (°C)", "Resultado", "n", "Inicio", "Fin" };
        var puntos = r.GetProperty("puntos").EnumerateArray().Select(p => new object?[] { V(p, "n"), V(p, "sentido"), V(p, "consigna"), V(p, "t_ref"), V(p, "t_sen"), V(p, "r_sen"),
            V(p, "error"), V(p, "u_exp"), V(p, "tolerancia"), T(p, "cumple") switch { "True" or "true" => "Cumple", "False" or "false" => "No cumple", _ => "" }, V(p, "n_muestras"), V(p, "inicio"), V(p, "fin") }).ToList();
        var cabM = new object?[] { "t (s)", "Hora", "Bloque (°C)", "Consigna (°C)", "Calor (%)", "Estable equipo", "T ref (°C)", "T sensor (°C)", "R (Ω)" };
        var muestras = r.GetProperty("muestras").EnumerateArray().Select(m => new object?[] { V(m, "t"), V(m, "hora"), V(m, "bloque"), V(m, "consigna"), V(m, "calor"),
            T(m, "estable_eq") is "True" or "true" ? 1 : 0, V(m, "t_ref"), V(m, "t_sen"), V(m, "r_sen") }).ToList();
        Xlsx.Escribir(ruta, [("Resumen", resumen, false), ("Puntos", puntos.Prepend(cabP), true), ("Muestras", muestras.Prepend(cabM), true)]);
    }
}

/* Escritor mínimo de .xlsx (Office Open XML) sin librerías externas: celdas numéricas o de texto en línea. */
public static class Xlsx
{
    static string Col(int i) { var s = ""; for (i++; i > 0; i = (i - 1) / 26) s = (char)('A' + (i - 1) % 26) + s; return s; }
    public static void Escribir(string ruta, IEnumerable<(string Hoja, IEnumerable<object?[]> Filas, bool Encabezado)> hojas)
    {
        var lista = hojas.ToList();
        var tmp = ruta + ".tmp";
        using (var fs = File.Create(tmp))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            void E(string n, string xml) { using var w = new StreamWriter(zip.CreateEntry(n, CompressionLevel.Optimal).Open(), new UTF8Encoding(false)); w.Write(xml); }
            const string X = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>";
            E("[Content_Types].xml", X + "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/>"
                + "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/><Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>"
                + string.Concat(lista.Select((_, i) => $"<Override PartName=\"/xl/worksheets/sheet{i + 1}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>")) + "</Types>");
            E("_rels/.rels", X + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
            E("xl/workbook.xml", X + "<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets>"
                + string.Concat(lista.Select((h, i) => $"<sheet name=\"{SecurityElement.Escape(h.Hoja)}\" sheetId=\"{i + 1}\" r:id=\"rId{i + 1}\"/>")) + "</sheets></workbook>");
            E("xl/_rels/workbook.xml.rels", X + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
                + string.Concat(lista.Select((_, i) => $"<Relationship Id=\"rId{i + 1}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet{i + 1}.xml\"/>"))
                + $"<Relationship Id=\"rId{lista.Count + 1}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/></Relationships>");
            E("xl/styles.xml", X + "<styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><fonts count=\"2\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font><font><b/><sz val=\"11\"/><name val=\"Calibri\"/></font></fonts>"
                + "<fills count=\"2\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill></fills><borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders>"
                + "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs><cellXfs count=\"2\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/><xf numFmtId=\"0\" fontId=\"1\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\"/></cellXfs></styleSheet>");
            for (var i = 0; i < lista.Count; i++)
            {
                using var w = new StreamWriter(zip.CreateEntry($"xl/worksheets/sheet{i + 1}.xml", CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
                w.Write(X + "<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>");
                var r = 0;
                foreach (var fila in lista[i].Filas)
                {
                    r++; var negrita = (lista[i].Encabezado && r == 1) || (!lista[i].Encabezado && r == 1);
                    w.Write($"<row r=\"{r}\">");
                    for (var c = 0; c < fila.Length; c++)
                    {
                        var v = fila[c]; if (v == null) continue;
                        var refC = Col(c) + r; var st = negrita || (!lista[i].Encabezado && c == 0) ? " s=\"1\"" : "";
                        switch (v)
                        {
                            case double d when double.IsFinite(d): w.Write($"<c r=\"{refC}\"{st}><v>{d.ToString("R", CultureInfo.InvariantCulture)}</v></c>"); break;
                            case int or long or float or decimal: w.Write($"<c r=\"{refC}\"{st}><v>{Convert.ToString(v, CultureInfo.InvariantCulture)}</v></c>"); break;
                            case double: break;
                            default: w.Write($"<c r=\"{refC}\"{st} t=\"inlineStr\"><is><t xml:space=\"preserve\">{SecurityElement.Escape(Convert.ToString(v, CultureInfo.InvariantCulture))}</t></is></c>"); break;
                        }
                    }
                    w.Write("</row>");
                }
                w.Write("</sheetData></worksheet>");
            }
        }
        File.Move(tmp, ruta, true);
    }
}
