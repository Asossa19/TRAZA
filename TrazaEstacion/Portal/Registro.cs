// TRAZA Estación · bandeja de envío común a todos los bancos («Mis pruebas»).
// - Cada prueba terminada se guarda primero en esta PC (JSON exacto que se envía + Excel) como «sin enviar».
// - El técnico la revisa y decide: enviar (con sus observaciones, que quedan selladas por la huella) o descartar (con motivo).
// - Queda «recibida» solo si el acuse del módulo trae la misma huella SHA-256 y el mismo número de puntos.
// - Las pendientes se reintentan solas; las recibidas y descartadas se borran a los 12 meses (Traza:ConservarDias).
// Carpetas (datos\<banco>\…): <central>\<ronda>\ · <central>\Fuera de ronda\ · Pruebas simuladas\. registro.json queda en datos\.
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using TrazaEstacion.Portal;

/* Entrada del registro local. Va en el espacio de nombres global porque Etiquetas.cs (compartido con la Estación de temperatura)
   arma la etiqueta con Tag, Sensor, Inicio, Fin y Simulada. */
public sealed class EntradaRegistro
{
    public string Id { get; set; } = "";
    public string Banco { get; set; } = "presion";
    public string Archivo { get; set; } = "";              // ruta relativa a datos\ (con /), sin extensión
    public string? TrabajoId { get; set; }
    public DateTime Inicio { get; set; }
    public DateTime? Fin { get; set; }
    public string? Tid { get; set; }
    public string? Tag { get; set; }
    public string? Central { get; set; }
    public string? Descripcion { get; set; }
    public string Sensor { get; set; } = "";                // «marca modelo · serie» (la etiqueta toma la serie de aquí)
    public string Tipo { get; set; } = "";                  // transmisor o presostato
    public string Fase { get; set; } = "";                  // verificacion, as_found o as_left
    public string Resultado { get; set; } = "";             // cálculo local (el oficial lo hace el servidor)
    public double? ErrorMaxPct { get; set; }
    public bool Simulada { get; set; }
    public string Captura { get; set; } = "";               // 754 (leída del instrumento) o manual
    public string Hash { get; set; } = "";
    public long Bytes { get; set; }
    public int NPuntos { get; set; }
    // sin_asociar (prueba libre) · sin_enviar · pendiente · enviando · recibida · rechazada · descartada
    public string Estado { get; set; } = "sin_enviar";
    public string? Observaciones { get; set; }
    public string? TecnicoNombre { get; set; }
    public DateTime? Descartada { get; set; }
    public string? MotivoDescarte { get; set; }
    public bool DescarteAvisado { get; set; }               // TRAZA ya tiene el aviso del descarte (POST /cp/api/descartes)
    public string? ErrorAviso { get; set; }
    public bool FueraRonda { get; set; }
    public string? MotivoFueraRonda { get; set; }
    public long? RondaId { get; set; }
    public string? Ronda { get; set; }
    public string? Origen754 { get; set; }                  // serie|fecha|nombre del resultado del 754 del que salió la prueba
    public int Intentos { get; set; }
    public DateTime? UltimoIntento { get; set; }
    public string? Error { get; set; }
    public DateTime? Recibida { get; set; }
    public string? EstadoServidor { get; set; }
    public string? ResultadoServidor { get; set; }
    // Banco Temperatura (pruebas del pozo, Gestor CT)
    public bool Libre { get; set; }                          // sensor sin tag
    public int NMuestras { get; set; }                       // el acuse de Gestor CT trae n_muestras: tiene que coincidir
    public string? Terminacion { get; set; }                 // completa, detenida por el usuario o interrumpida: …
    public string? OrigenDescarte { get; set; }              // tecnico, detenida o interrumpida
    // Pruebas libres (fase 3, 28-12-2026): se guardan solo en esta PC, «sin_asociar», hasta que el técnico las asocia a un tag.
    public string? NumeroLibre { get; set; }                 // PL-0001… (número propio de esta PC)
    public string? DescripcionLibre { get; set; }            // descripción obligatoria para reconocerla (p. ej. «Repuesto bodega, caja 3»)
    public DateTime? Asociada { get; set; }                  // cuándo se asoció a su tag
}

namespace TrazaEstacion.Portal
{
    public sealed class Registro(string datos, ClienteTraza traza, ConfigTraza cfg, ILogger<Registro> log) : BackgroundService
    {
        readonly object lk = new();
        readonly SemaphoreSlim envio = new(1, 1);
        List<EntradaRegistro>? _indice;
        static readonly JsonSerializerOptions OpIndice = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        public static readonly JsonSerializerOptions OpEnvio = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower, DefaultIgnoreCondition = JsonIgnoreCondition.Never };
        public string Datos => datos;

        List<EntradaRegistro> Indice
        {
            get
            {
                if (_indice != null) return _indice;
                Directory.CreateDirectory(datos);
                var f = Path.Combine(datos, "registro.json");
                try { if (File.Exists(f)) _indice = JsonSerializer.Deserialize<List<EntradaRegistro>>(File.ReadAllText(f), OpIndice); }
                catch (Exception e) { log.LogError(e, "registro.json ilegible"); File.Copy(f, f + $".ilegible_{DateTime.Now:yyyyMMdd_HHmmss}", true); }
                return _indice ??= [];
            }
        }
        void GuardarIndice()
        {
            var f = Path.Combine(datos, "registro.json"); var tmp = f + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Indice, OpIndice), Encoding.UTF8);
            File.Move(tmp, f, true);
        }
        public List<EntradaRegistro> Lista() { lock (lk) return Indice.OrderByDescending(e => e.Inicio).ToList(); }
        public EntradaRegistro? Buscar(string id) { lock (lk) return Indice.FirstOrDefault(x => x.Id == id); }
        public string? Ruta(string id, string ext)
        {
            var e = Buscar(id); if (e == null) return null;
            var r = Path.Combine(datos, e.Archivo + ext);
            return File.Exists(r) ? r : null;
        }

        static string Seg(string? s, string siVacio)
        {
            var inval = Path.GetInvalidFileNameChars();
            var r = new string((s ?? "").Select(c => inval.Contains(c) || c < 32 ? '_' : c).ToArray()).Trim().TrimEnd('.');
            if (r.Length > 80) r = r[..80].TrimEnd();
            return r.Length == 0 ? siVacio : r;
        }
        static string Limpio(string s) { var r = new string(s.Select(ch => char.IsLetterOrDigit(ch) || ch is '_' or '-' ? ch : '_').ToArray()); return r.Length > 60 ? r[..60] : r; }
        public static string CarpetaDe(string banco, string? central, string? ronda, bool fueraRonda, bool simulada, bool libre = false) =>
            banco + "/" + (simulada ? "Pruebas simuladas"
                : libre ? "Pruebas libres"
                : !fueraRonda && !string.IsNullOrWhiteSpace(ronda) ? Seg(central, "Sin central") + "/" + Seg(ronda, "Ronda")
                : Seg(central, "Sin central") + "/Fuera de ronda");

        /* Guarda una prueba nueva (bytes = JSON en snake_case, exactamente lo que se enviará) y la deja «sin enviar».
           nombre: nombre base del archivo cuando ya viene armado (el agente del pozo usa el mismo de la Estación anterior). */
        public EntradaRegistro Guardar(EntradaRegistro e, byte[] bytes, Action<string, EntradaRegistro, byte[]>? excel, string? nombre = null)
        {
            e.Hash = Convert.ToHexStringLower(SHA256.HashData(bytes)); e.Bytes = bytes.Length;
            e.Estado = e.Libre && string.IsNullOrEmpty(e.Tid) ? "sin_asociar" : "sin_enviar";   // fase 3: la libre espera a que la asocien a un tag
            e.Archivo = CarpetaDe(e.Banco, e.Central, e.Ronda, e.FueraRonda, e.Simulada, e.Libre) + "/"
                + (nombre != null ? Seg(nombre, e.Id) : $"{e.Inicio:yyyyMMdd_HHmmss}_{Limpio(e.Tag ?? e.NumeroLibre ?? "SIN_TAG")}_{e.Fase}_{e.Id[..8]}{(e.Simulada ? "_sim" : "")}");
            var ruta = Path.Combine(datos, e.Archivo + ".json");
            Directory.CreateDirectory(Path.GetDirectoryName(ruta)!);
            lock (lk)
            {
                if (Indice.Any(x => x.Id == e.Id)) throw new InvalidOperationException($"La prueba {e.Id} ya está en el registro de esta PC.");
                File.WriteAllBytes(ruta, bytes);
                Indice.Add(e); GuardarIndice();
            }
            EscribirExcel(excel, e, bytes);
            log.LogInformation("Prueba {id} guardada en {a} ({b} bytes, sha256 {h})", e.Id, e.Archivo, bytes.Length, e.Hash);
            return e;
        }
        /* Una prueba que no terminó completa (detenida o interrumpida) se guarda igual y queda descartada sola, con su motivo. */
        public EntradaRegistro DescartarAutomatica(string id, string origen, string motivo)
        {
            lock (lk)
            {
                var e = Indice.FirstOrDefault(x => x.Id == id) ?? throw new ArgumentException("No existe esa prueba en esta PC.");
                e.Estado = "descartada"; e.Descartada = DateTime.Now; e.OrigenDescarte = origen; e.MotivoDescarte = motivo; e.DescarteAvisado = false;
                GuardarIndice();
                _ = Task.Run(() => AvisarDescarte(id));
                return e;
            }
        }
        readonly Dictionary<string, Action<string, EntradaRegistro, byte[]>> excelPorBanco = new();
        public void UsarExcel(string banco, Action<string, EntradaRegistro, byte[]> f) => excelPorBanco[banco] = f;
        void EscribirExcel(Action<string, EntradaRegistro, byte[]>? f, EntradaRegistro e, byte[] bytes)
        {
            f ??= excelPorBanco.GetValueOrDefault(e.Banco); if (f == null) return;
            try { f(Path.Combine(datos, e.Archivo + ".xlsx"), e, bytes); }
            catch (Exception ex) { log.LogError(ex, "No se pudo escribir el Excel de la prueba {id}", e.Id); }
        }

        /* El técnico decide enviar: sus observaciones van en «notas», se recalcula la huella y se envía.
           Desde aquí, si falla la conexión, queda «pendiente» y se reintenta sola. */
        public async Task<EntradaRegistro> EnviarConObservaciones(string id, string? observaciones)
        {
            var e = Buscar(id) ?? throw new ArgumentException("No existe esa prueba en esta PC.");
            if (e.Estado == "descartada") throw new InvalidOperationException("La prueba fue descartada: no se puede enviar.");
            if (e.Estado == "sin_asociar") throw new InvalidOperationException("Es una prueba libre: asóciela primero a un tag (Mis pruebas → Pruebas libres sin asociar).");
            if (e.Estado == "recibida") return e;
            if (e.Estado == "sin_enviar")
            {
                var obs = (observaciones ?? "").Trim(); if (obs.Length > 2000) obs = obs[..2000];
                var ruta = Path.Combine(datos, e.Archivo + ".json");
                var nodo = JsonNode.Parse(await File.ReadAllBytesAsync(ruta))!.AsObject();
                nodo["notas"] = obs.Length > 0 ? obs : null;
                var bytes = JsonSerializer.SerializeToUtf8Bytes(nodo, OpEnvio);
                await File.WriteAllBytesAsync(ruta, bytes);
                lock (lk)
                {
                    e.Observaciones = obs.Length > 0 ? obs : null; e.Hash = Convert.ToHexStringLower(SHA256.HashData(bytes)); e.Bytes = bytes.Length; e.Estado = "pendiente";
                    GuardarIndice();
                }
                EscribirExcel(null, e, bytes);
            }
            return await Enviar(id, manual: true);
        }

        public EntradaRegistro Descartar(string id, string? motivo)
        {
            var m = (motivo ?? "").Trim();
            if (m.Length < 3) throw new ArgumentException("Indique el motivo del descarte.");
            if (m.Length > 500) m = m[..500];
            lock (lk)
            {
                var e = Indice.FirstOrDefault(x => x.Id == id) ?? throw new ArgumentException("No existe esa prueba en esta PC.");
                if (e.Estado is "recibida" or "enviando") throw new InvalidOperationException("La prueba ya llegó (o está llegando) a TRAZA: no se puede descartar.");
                if (e.Estado == "sin_asociar") throw new InvalidOperationException("Una prueba libre sin asociar no se descarta: elimínela (nunca llegó a TRAZA).");
                if (e.Estado != "descartada") { e.Estado = "descartada"; e.Descartada = DateTime.Now; e.MotivoDescarte = m; e.OrigenDescarte = "tecnico"; e.Error = null; e.DescarteAvisado = false; GuardarIndice(); }
                _ = Task.Run(() => AvisarDescarte(id));   // el aviso a TRAZA no demora al técnico; si falla, lo reintenta el ciclo de envíos
                log.LogInformation("Prueba {id} descartada: {m}", id, m);
                return e;
            }
        }

        /* ================= Pruebas libres (fase 3, 28-12-2026; docs\PLAN_SENSORES_EN_TAG.md) ================= */
        // Número propio de esta PC: PL-0001, PL-0002… Nunca se repite (aunque se elimine una), por eso va en su propio archivo.
        public string SiguienteNumeroLibre()
        {
            lock (lk)
            {
                var f = Path.Combine(datos, "pruebas_libres.json");
                var n = 0;
                try { if (File.Exists(f)) n = JsonNode.Parse(File.ReadAllText(f))?["ultimo"]?.GetValue<int>() ?? 0; } catch { }
                // Por si el archivo se perdió: nunca por debajo de los números que ya existen en el registro.
                foreach (var x in Indice) if (x.NumeroLibre is string s && s.StartsWith("PL-") && int.TryParse(s[3..], out var k)) n = Math.Max(n, k);
                n++;
                var tmp = f + ".tmp"; File.WriteAllText(tmp, new JsonObject { ["ultimo"] = n, ["modificado"] = DateTime.Now }.ToJsonString(), Encoding.UTF8); File.Move(tmp, f, true);
                return $"PL-{n:0000}";
            }
        }
        /* Cambia el JSON guardado de una prueba que todavía no se envió (asociar o desasociar una libre) y la entrada del registro.
           La huella se recalcula: lo que se envía es exactamente lo que queda en el archivo. */
        public EntradaRegistro Reescribir(string id, Action<JsonObject> json, Action<EntradaRegistro> entrada)
        {
            lock (lk)
            {
                var e = Indice.FirstOrDefault(x => x.Id == id) ?? throw new KeyNotFoundException("No existe esa prueba en esta PC.");
                if (e.Estado is not ("sin_asociar" or "sin_enviar" or "rechazada")) throw new InvalidOperationException("La prueba ya se envió a TRAZA: use «Corregir…».");
                var ruta = Path.Combine(datos, e.Archivo + ".json");
                var actual = File.ReadAllBytes(ruta);
                if (Convert.ToHexStringLower(SHA256.HashData(actual)) != e.Hash) throw new InvalidOperationException("El archivo local de la prueba se modificó después de guardarse (la huella no coincide).");
                var nodo = JsonNode.Parse(actual)!.AsObject();
                json(nodo);
                var bytes = JsonSerializer.SerializeToUtf8Bytes(nodo, OpEnvio);
                var tmp = ruta + ".tmp"; File.WriteAllBytes(tmp, bytes); File.Move(tmp, ruta, true);
                entrada(e);
                e.Hash = Convert.ToHexStringLower(SHA256.HashData(bytes)); e.Bytes = bytes.Length; e.Error = null;
                GuardarIndice();
                EscribirExcel(null, e, bytes);
                return e;
            }
        }
        /* Eliminar una prueba libre que nunca llegó a TRAZA (sin asociar, o asociada pero sin enviar / rechazada, o descartada sin tag).
           Se borran sus archivos y su entrada: no queda nada en esta PC. */
        public void EliminarLibre(string id)
        {
            lock (lk)
            {
                var e = Indice.FirstOrDefault(x => x.Id == id) ?? throw new KeyNotFoundException("No existe esa prueba en esta PC.");
                if (!e.Libre || e.NumeroLibre == null) throw new InvalidOperationException("Solo se eliminan pruebas libres.");
                if (e.Estado is "recibida" or "enviando" or "pendiente") throw new InvalidOperationException("La prueba ya se envió (o se está enviando) a TRAZA: no se puede eliminar.");
                foreach (var ext in new[] { ".json", ".xlsx" }) try { File.Delete(Path.Combine(datos, e.Archivo + ext)); } catch { }
                Indice.Remove(e); GuardarIndice();
                log.LogWarning("Prueba libre {pl} ({id}) eliminada por el técnico", e.NumeroLibre, id);
            }
        }

        /* Aviso del descarte a TRAZA (Gestor CP guarda tag, sensor, motivo y huella; el ingeniero lo ve al revisar ese tag).
           200 = avisado. 4xx = no se reintenta (queda el motivo en ErrorAviso). Sin conexión o 5xx = se reintenta en el ciclo. */
        public async Task AvisarDescarte(string id)
        {
            await envio.WaitAsync();
            try
            {
                var e = Buscar(id);
                if (e == null || e.Estado != "descartada" || e.DescarteAvisado) return;
                if (e.Libre && string.IsNullOrEmpty(e.Tid)) { lock (lk) { e.DescarteAvisado = true; e.ErrorAviso = null; GuardarIndice(); } return; }   // TRAZA no conoce las libres sin asociar
                JsonNode? j = null;
                try { j = JsonNode.Parse(await File.ReadAllBytesAsync(Path.Combine(datos, e.Archivo + ".json"))); } catch { }
                var cuerpo = e.Banco == "temperatura" ? AvisoDescarteCt(e, j) : JsonSerializer.SerializeToUtf8Bytes(new
                {
                    id = e.Id, tid = e.Tid, tag = e.Tag, central = e.Central, sensor = e.Sensor,   // 28-12-2026: sin sensor_id (no hay catálogo de sensores)
                    estacion = Environment.MachineName, inicio = e.Inicio.ToString("o"), fin = e.Fin?.ToString("o"), descartada = (e.Descartada ?? DateTime.Now).ToString("o"),
                    tipo = e.Tipo, fase = e.Fase, resultado = e.Resultado, simulada = e.Simulada, n_puntos = e.NPuntos, error_max_pct = e.ErrorMaxPct,
                    ronda_id = e.RondaId, motivo = e.MotivoDescarte, origen = e.OrigenDescarte ?? "tecnico", hash = e.Hash,
                });
                var (st, txt) = await traza.PublicarDescarte(e.Banco, cuerpo);
                lock (lk)
                {
                    if (st == 200) { e.DescarteAvisado = true; e.ErrorAviso = null; log.LogInformation("Descarte {id} avisado a TRAZA", id); }
                    else if (st is >= 400 and < 500 and not 404)   // 404: ese TRAZA todavía no tiene /cp/api/descartes (versión anterior): se reintenta
                    {
                        string msg; try { msg = JsonDocument.Parse(txt).RootElement.GetProperty("error").GetString() ?? txt; } catch { msg = txt; }
                        e.DescarteAvisado = true; e.ErrorAviso = $"TRAZA no aceptó el aviso (HTTP {st}): {msg}";
                        log.LogWarning("Descarte {id}: {m}", id, e.ErrorAviso);
                    }
                    else e.ErrorAviso = st == 0 ? txt : $"TRAZA respondió HTTP {st}. Se reintentará.";
                    GuardarIndice();
                }
            }
            catch (Exception x) { log.LogWarning("Aviso de descarte {id}: {m}", id, x.Message); }
            finally { envio.Release(); }
        }

        /* Aviso de descarte para Gestor CT (/ct/api/descartes): el mismo formato que mandaba la Estación de temperatura anterior. */
        static byte[] AvisoDescarteCt(EntradaRegistro e, JsonNode? j)
        {
            double? errMax = null; int np = 0;
            if (j?["puntos"] is JsonArray ps)
                foreach (var p in ps) { np++; if (p?["error"] is JsonValue v && v.TryGetValue<double>(out var er)) errMax = Math.Max(errMax ?? 0, Math.Abs(er)); }
            static string Iso(DateTime d) => new DateTimeOffset(d).ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", CultureInfo.InvariantCulture);
            return JsonSerializer.SerializeToUtf8Bytes(new
            {
                id = e.Id, tid = e.Tid,   // 28-12-2026: sin sensor_id (no hay catálogo de sensores)
                inicio = Iso(e.Inicio), fin = e.Fin is DateTime f ? Iso(f) : null, descartada = e.Descartada is DateTime d ? Iso(d) : null,
                tipo = e.Tipo, resultado = e.Resultado, simulada = e.Simulada, n_puntos = np, error_max = errMax is double x ? Math.Round(x, 4) : (double?)null,
                motivo = string.IsNullOrWhiteSpace(e.MotivoDescarte) ? "Sin motivo" : e.MotivoDescarte,
                origen = e.OrigenDescarte ?? "tecnico", hash = e.Hash, estacion = Environment.MachineName
            }, OpEnvio);
        }

        public async Task<EntradaRegistro> Enviar(string id, bool manual)
        {
            await envio.WaitAsync();
            try
            {
                var e = Buscar(id) ?? throw new ArgumentException("No existe esa prueba en esta PC.");
                if (e.Estado is "recibida" or "descartada" or "sin_enviar" or "sin_asociar") return e;
                if (e.Estado == "rechazada" && !manual) return e;
                var bytes = await File.ReadAllBytesAsync(Path.Combine(datos, e.Archivo + ".json"));
                if (Convert.ToHexStringLower(SHA256.HashData(bytes)) != e.Hash)
                { Marcar(e, "rechazada", "El archivo local de la prueba se modificó después de guardarse (la huella no coincide). No se envía."); return e; }
                Marcar(e, "enviando", null);
                lock (lk) { e.Intentos++; e.UltimoIntento = DateTime.Now; }
                var (st, txt) = await traza.PublicarPrueba(e.Banco, bytes);
                if (st == 200)
                {
                    using var j = JsonDocument.Parse(txt); var a = j.RootElement;
                    var h = a.GetProperty("hash").GetString();
                    var np = a.TryGetProperty("n_puntos", out var n) && n.ValueKind == JsonValueKind.Number ? n.GetInt32() : 0;   // presostato: sin puntos (null)
                    // Gestor CT además devuelve cuántas muestras guardó: tienen que ser las mismas que se enviaron.
                    var nmOk = e.Banco != "temperatura" || (a.TryGetProperty("n_muestras", out var nm) && nm.ValueKind == JsonValueKind.Number && nm.GetInt32() == e.NMuestras);
                    if (h == e.Hash && np == e.NPuntos && nmOk)
                    {
                        lock (lk)
                        {
                            e.Recibida = a.TryGetProperty("recibida", out var rc) && DateTime.TryParse(rc.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var d) ? d.ToLocalTime() : DateTime.Now;
                            e.EstadoServidor = a.TryGetProperty("estado", out var es) ? es.GetString() : null;
                            e.ResultadoServidor = a.TryGetProperty("resultado", out var rs) ? rs.GetString() : null;
                        }
                        Marcar(e, "recibida", null);
                        log.LogInformation("Prueba {id} recibida por TRAZA (huella verificada)", id);
                    }
                    else Marcar(e, "pendiente", $"El acuse de TRAZA no coincide (huella {h?[..Math.Min(12, h.Length)]}…, {np} puntos). Se reintentará.");
                }
                else if (st is 400 or 403 or 404 or 409 or 413)
                {
                    string msg; try { msg = JsonDocument.Parse(txt).RootElement.GetProperty("error").GetString() ?? txt; } catch { msg = txt; }
                    Marcar(e, "rechazada", $"TRAZA rechazó la prueba (HTTP {st}): {msg}");
                }
                else Marcar(e, "pendiente", st == 0 ? txt : $"TRAZA respondió HTTP {st}. Se reintentará.");
                return e;
            }
            finally { envio.Release(); }
        }
        void Marcar(EntradaRegistro e, string estado, string? error) { lock (lk) { e.Estado = estado; e.Error = error; GuardarIndice(); } }

        protected override async Task ExecuteAsync(CancellationToken ct)
        {
            lock (lk) { foreach (var e in Indice.Where(x => x.Estado == "enviando")) e.Estado = "pendiente"; if (Indice.Count > 0) GuardarIndice(); }
            var ultimaLimpieza = DateTime.MinValue;
            if (cfg.SoloLectura) { log.LogWarning("Modo validación (solo lectura): no se envían pruebas ni avisos a TRAZA ni se limpian archivos."); return; }
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    List<string> pend; lock (lk) pend = Indice.Where(x => x.Estado == "pendiente").Select(x => x.Id).ToList();
                    foreach (var id in pend) { if (ct.IsCancellationRequested) break; await Enviar(id, manual: false); }
                    List<string> avisos; lock (lk) avisos = Indice.Where(x => x.Estado == "descartada" && !x.DescarteAvisado).Select(x => x.Id).ToList();
                    foreach (var id in avisos) { if (ct.IsCancellationRequested) break; await AvisarDescarte(id); }
                    if (DateTime.Now - ultimaLimpieza > TimeSpan.FromHours(24)) { Limpiar(); ultimaLimpieza = DateTime.Now; }
                }
                catch (Exception e) { log.LogWarning("Reintento de envíos: {m}", e.Message); }
                try { await Task.Delay(TimeSpan.FromMinutes(Math.Max(1, cfg.ReintentoMin)), ct); } catch (OperationCanceledException) { }
            }
        }
        // Solo se borran pruebas recibidas o descartadas más antiguas que ConservarDias. Nunca las sin enviar ni las pendientes.
        void Limpiar()
        {
            var limite = DateTime.Now.AddDays(-Math.Max(30, cfg.ConservarDias));
            lock (lk)
            {
                var viejas = Indice.Where(x => x.Estado is "recibida" or "descartada" && x.Inicio < limite).ToList();
                foreach (var e in viejas)
                {
                    foreach (var ext in new[] { ".json", ".xlsx" }) try { File.Delete(Path.Combine(datos, e.Archivo + ext)); } catch { }
                    Indice.Remove(e);
                }
                if (viejas.Count > 0) { GuardarIndice(); log.LogInformation("Se borraron {n} pruebas locales recibidas o descartadas de más de {d} días", viejas.Count, cfg.ConservarDias); }
            }
        }
    }
}
