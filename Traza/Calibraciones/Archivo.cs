// Gestor CT · archivo de informes en el servidor (GestorCT:Reportes, por defecto datos\reportes).
// - SOLO las pruebas APROBADAS por un administrador se guardan aquí, en la carpeta de su ronda:
//     <central>\<ronda>\AAAAMMDD_HHMM_<tag>_<id>.json   la prueba tal como la envió la Estación (su SHA-256 es la huella del acuse)
//     <central>\<ronda>\AAAAMMDD_HHMM_<tag>_<id>.html   su informe, autónomo (se abre sin el Gestor CT e imprime igual que la página)
//   Sin ronda: <central>\Fuera de ronda\ · prueba libre (sin tag): Pruebas libres\ · simuladas (modo práctica): _practica\…
// - Al CERRAR una ronda se guarda su informe general: <central>\<ronda>\Informe general de la ronda.html (solo aprobadas).
//   Si después se aprueba otra prueba de esa ronda, se vuelve a generar.
// - Las carpetas de la Estación son otras (en cada PC): no se mezclan con estas.
// - Se reconcilia al aprobar, al asociar una prueba, al crear/mover/cerrar una ronda, al iniciar y cada 30 min:
//   si una prueba cambió de ronda, sus archivos se mueven. Nunca se borra el JSON de una prueba aprobada.
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GestorCT
{
    public sealed class Archivero(Db db, Config cfg, string raiz, string webRoot, string contentRoot, Pdf pdf, ILogger<Archivero> log) : BackgroundService
    {
        public string Raiz => raiz;
        const string NombreGeneral = "Informe general de la ronda.html";
        static readonly string NombreGeneralPdf = Path.ChangeExtension(NombreGeneral, ".pdf");
        readonly SemaphoreSlim senal = new(0, 1), uno = new(1, 1);
        static readonly Regex ArchivoPrueba = new(@"_([0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})\.(json|html|pdf)$", RegexOptions.Compiled);
        static readonly JsonSerializerOptions Js = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

        /* Pide una reconciliación (no espera). */
        public void Avisar() { try { senal.Release(); } catch (SemaphoreFullException) { } }

        protected override async Task ExecuteAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try { var r = await Sincronizar(); if (r.Length > 0) log.LogInformation("Archivo de informes: {r}", r); }
                catch (Exception e) { log.LogError(e, "No se pudo actualizar el archivo de informes"); }
                try { await senal.WaitAsync(TimeSpan.FromMinutes(30), ct); } catch (OperationCanceledException) { }
            }
        }

        /* ---- Nombres de carpetas y archivos ---- */
        static string Seg(string? s, string siVacio)
        {
            var inval = Path.GetInvalidFileNameChars();
            var r = new string((s ?? "").Select(c => inval.Contains(c) || c < 32 ? '_' : c).ToArray()).Trim().TrimEnd('.');
            if (r.Length > 80) r = r[..80].TrimEnd();
            return r.Length == 0 ? siVacio : r;
        }
        static string Limpio(string s) { var r = new string(s.Select(ch => char.IsLetterOrDigit(ch) || ch is '_' or '-' ? ch : '_').ToArray()); return r.Length > 60 ? r[..60] : r; }
        public static string CarpetaRonda(string? central, string nombre, bool simulada) =>
            Path.Combine(simulada ? "_practica" : "", Seg(central, "Sin central"), Seg(nombre, "Ronda"));
        static string CarpetaDe(Dictionary<string, object?> p)
        {
            var sim = Convert.ToInt64(p["simulada"]) == 1;
            if (p["ronda_id"] != null) return CarpetaRonda((string?)p.GetValueOrDefault("ronda_central") ?? (string?)p["central"], (string)p["ronda_nombre"]!, sim);
            if (p["tid"] != null) return Path.Combine(sim ? "_practica" : "", Seg((string?)p["central"], "Sin central"), "Fuera de ronda");
            return Path.Combine(sim ? "_practica" : "", "Pruebas libres");
        }
        static string BaseDe(Dictionary<string, object?> p)
        {
            var ini = DateTime.TryParse((string)p["inicio"]!, null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var d) ? d.ToLocalTime() : DateTime.Now;
            var tag = p["tag_nombre"] is string t && t.Length > 0 ? t : "LIBRE_" + (p["sensor_serie"] as string ?? "sensor");
            return $"{ini:yyyyMMdd_HHmm}_{Limpio(tag)}_{p["id"]}";
        }
        string Abs(string rel) => Path.GetFullPath(Path.Combine(raiz, rel));

        /* ---- Reconciliación ---- */
        public async Task<string> Sincronizar()
        {
            await uno.WaitAsync();
            try { return Reconciliar(); }
            finally { uno.Release(); }
        }
        string Reconciliar()
        {
            Directory.CreateDirectory(raiz);
            int nuevas = 0, movidas = 0, generales = 0, pdfs = 0;
            // Dónde está hoy cada archivo de prueba (por su id en el nombre).
            var hay = new Dictionary<string, List<string>>();
            foreach (var f in Directory.EnumerateFiles(raiz, "*.*", SearchOption.AllDirectories))
                if (ArchivoPrueba.Match(Path.GetFileName(f)) is { Success: true } m) (hay.TryGetValue(m.Groups[1].Value, out var l) ? l : hay[m.Groups[1].Value] = new()).Add(f);

            var aprobadas = db.Q(db.SqlPruebas.Replace(" r.nombre AS ronda_nombre,", " r.nombre AS ronda_nombre, r.central AS ronda_central,")
                + " WHERE p.estado='aprobada' ORDER BY p.inicio");
            foreach (var p in aprobadas)
            {
                var id = (string)p["id"]!;
                var rel = Path.Combine(CarpetaDe(p), BaseDe(p));
                string json = Abs(rel + ".json"), html = Abs(rel + ".html"), pdfF = Abs(rel + ".pdf");
                var previos = hay.TryGetValue(id, out var l) ? l : new();
                // Prueba corregida (otra revisión): el informe y el PDF de la revisión anterior no se borran, pasan a "Sustituidos".
                var revActual = Convert.ToInt32(p.GetValueOrDefault("rev") ?? 0);
                foreach (var hv in previos.Where(x => x.EndsWith(".html", StringComparison.OrdinalIgnoreCase)).ToList())
                {
                    var rv = LeerRev(hv); if (rv == revActual) continue;
                    var pv = Path.ChangeExtension(hv, ".pdf");
                    Sustituir(hv, rv); if (File.Exists(pv)) Sustituir(pv, rv);
                    previos.Remove(hv); previos.Remove(pv);
                }
                // 02-12-2026: los sensores se VERIFICAN (no se calibran). Un informe guardado con el título anterior se vuelve a generar
                // desde los mismos datos (el JSON y su huella no cambian; solo el texto del informe).
                if (File.Exists(json) && File.Exists(html) && File.ReadAllText(html, Encoding.UTF8).Contains("Informe de calibración por comparación"))
                    File.Delete(html);
                if (File.Exists(json) && File.Exists(html))
                {
                    // PDF que falta (p. ej. aprobada antes de que hubiera PDF): se genera del HTML ya guardado.
                    if (!File.Exists(pdfF) && pdf.Disponible) try { Escribir(pdfF, pdf.ConvertirSync(File.ReadAllText(html, Encoding.UTF8))); pdfs++; }
                        catch (Exception e) { log.LogWarning("No se pudo generar el PDF de {f}: {m}", Path.GetFileName(html), e.Message); }
                    continue;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(json)!);
                // JSON: se mueve si ya estaba en otra carpeta (cambió la ronda); si no, se escribe desde el cuerpo guardado.
                var jsonPrevio = previos.FirstOrDefault(x => x.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && !string.Equals(x, json, StringComparison.OrdinalIgnoreCase));
                byte[] crudo = Crudo(id);
                if (!File.Exists(json))
                {
                    if (jsonPrevio != null && Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(jsonPrevio))) == (string?)p["hash"]) { File.Move(jsonPrevio, json); movidas++; }
                    else { Escribir(json, crudo); nuevas++; }
                }
                // HTML y PDF: se vuelven a generar (llevan el nombre de la ronda) y se borran los de la carpeta anterior.
                var h = HtmlPrueba(p, crudo);
                Escribir(html, Encoding.UTF8.GetBytes(h));
                if (pdf.Disponible) try { Escribir(pdfF, pdf.ConvertirSync(h)); pdfs++; }
                    catch (Exception e) { log.LogWarning("No se pudo generar el PDF de {f}: {m}", Path.GetFileName(html), e.Message); }
                foreach (var x in previos.Where(x => !string.Equals(x, json, StringComparison.OrdinalIgnoreCase) && !string.Equals(x, html, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(x, pdfF, StringComparison.OrdinalIgnoreCase) && File.Exists(x)))
                    if (!x.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) File.Delete(x);
            }

            // 15-12-2026: una prueba que dejó de estar aprobada (rechazada o anulada después de aprobarse) no se borra del archivo:
            // su informe, su PDF y su JSON pasan a <carpeta>\Retirados\<nombre>.retiradaAAAAMMDD_HHMMSS.<ext>.
            var vigentes = aprobadas.Select(x => (string)x["id"]!).ToHashSet();
            foreach (var (id, archivos) in hay)
                if (!vigentes.Contains(id))
                    foreach (var x in archivos.Where(File.Exists))
                    {
                        var dir = Path.Combine(Path.GetDirectoryName(x)!, "Retirados"); Directory.CreateDirectory(dir);
                        File.Move(x, Path.Combine(dir, $"{Path.GetFileNameWithoutExtension(x)}.retirada{DateTime.Now:yyyyMMdd_HHmmss}{Path.GetExtension(x)}"));
                        log.LogInformation("Informe retirado (la prueba ya no está aprobada): {f}", Path.GetFileName(x));
                    }

            // Informe general de cada ronda cerrada (se regenera solo si cambió su contenido).
            var esperados = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in db.Q("SELECT id, central, nombre FROM rondas WHERE cerrada=1"))
            {
                var d = db.InformeRonda(cfg, Convert.ToInt64(r["id"]));
                if (d == null) continue;
                var carpeta = CarpetaRonda((string?)r["central"], (string)r["nombre"]!, false);
                var f = Abs(Path.Combine(carpeta, NombreGeneral)); esperados.Add(f);
                AgregarArchivos(d, carpeta);
                var huella = HuellaInforme(d);
                var fPdf = Path.ChangeExtension(f, ".pdf");
                var alDia = File.Exists(f) && LeerHuella(f) == huella;
                if (!alDia)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(f)!);
                    Escribir(f, Encoding.UTF8.GetBytes(HtmlRonda(d, huella))); generales++;
                }
                if ((!alDia || !File.Exists(fPdf)) && pdf.Disponible)
                    try { Escribir(fPdf, pdf.ConvertirSync(HtmlRonda(d, huella, "pdf"))); }
                    catch (Exception e) { log.LogWarning("No se pudo generar el PDF del informe general de {r}: {m}", r["nombre"], e.Message); }
            }
            // Informes generales que quedaron en la carpeta de un nombre viejo de su ronda (renombrada) o de una ronda que ya no existe.
            // Si una ronda se vuelve a abrir, su informe se queda en su carpeta y se rehace al cerrarla otra vez.
            var carpetas = db.Q("SELECT id, central, nombre FROM rondas").ToDictionary(x => Convert.ToInt64(x["id"]), x => Abs(Path.Combine(CarpetaRonda((string?)x["central"], (string)x["nombre"]!, false), NombreGeneral)));
            foreach (var f in Directory.EnumerateFiles(raiz, NombreGeneral, SearchOption.AllDirectories).ToList())
                if (!esperados.Contains(f) && LeerRonda(f) is long rid && (!carpetas.TryGetValue(rid, out var donde) || !string.Equals(donde, f, StringComparison.OrdinalIgnoreCase)))
                { File.Delete(f); var fp = Path.ChangeExtension(f, ".pdf"); if (File.Exists(fp)) File.Delete(fp); }
            // Carpetas vacías (de rondas renombradas).
            foreach (var dir in Directory.EnumerateDirectories(raiz, "*", SearchOption.AllDirectories).OrderByDescending(x => x.Length))
                if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
            return string.Join(", ", new[] { nuevas > 0 ? $"{nuevas} pruebas aprobadas guardadas" : "", movidas > 0 ? $"{movidas} movidas de carpeta" : "", generales > 0 ? $"{generales} informes generales" : "", pdfs > 0 ? $"{pdfs} PDF de pruebas" : "" }.Where(x => x.Length > 0));
        }
        static void Escribir(string f, byte[] b) { var tmp = f + ".tmp"; File.WriteAllBytes(tmp, b); File.Move(tmp, f, true); }
        static readonly Regex MetaRev = new(@"name=""gestorct-rev"" content=""(\d+)""", RegexOptions.Compiled);
        static int LeerRev(string html)
        {
            try { using var r = new StreamReader(html, Encoding.UTF8); var buf = new char[4096]; var n = r.Read(buf, 0, buf.Length); var m = MetaRev.Match(new string(buf, 0, n)); return m.Success ? int.Parse(m.Groups[1].Value) : 0; }
            catch (IOException) { return 0; }
        }
        // Informe de una revisión anterior: <carpeta>\Sustituidos\<nombre>.revN.html (el nombre ya no coincide con ArchivoPrueba: no se borra ni se mueve).
        void Sustituir(string f, int rev)
        {
            var dir = Path.Combine(Path.GetDirectoryName(f)!, "Sustituidos"); Directory.CreateDirectory(dir);
            File.Move(f, Path.Combine(dir, $"{Path.GetFileNameWithoutExtension(f)}.rev{rev}{Path.GetExtension(f)}"), true);
            log.LogInformation("Informe sustituido por una corrección: {f} (rev {r})", Path.GetFileName(f), rev);
        }
        /* Cambiaron las observaciones del ingeniero de una prueba aprobada (14-12-2026): su informe y su PDF archivados pasan a
           <carpeta>\Sustituidos\<nombre>.obsAAAAMMDD_HHMMSS.html/.pdf (no se borran) y la reconciliación los vuelve a generar con
           el texto nuevo. El JSON archivado (lo que envió la Estación, con su huella) no se toca. */
        public Task ObservacionesCambiadas(string id) => InformeCambiado(id, "obs");
        // Cambió algo de lo que muestra el informe de una prueba aprobada sin ser una corrección (observaciones del ingeniero, fotos
        // giradas): el informe y el PDF archivados pasan a «Sustituidos» con el sufijo y la fecha, y se vuelven a generar.
        public async Task InformeCambiado(string id, string sufijo)
        {
            await uno.WaitAsync();
            try
            {
                if (Directory.Exists(raiz))
                    foreach (var f in Directory.EnumerateFiles(raiz, "*_" + id + ".*", SearchOption.AllDirectories).ToList())
                        if (ArchivoPrueba.Match(Path.GetFileName(f)) is { Success: true } m && m.Groups[1].Value == id && m.Groups[2].Value is "html" or "pdf")
                        {
                            var dir = Path.Combine(Path.GetDirectoryName(f)!, "Sustituidos"); Directory.CreateDirectory(dir);
                            File.Move(f, Path.Combine(dir, $"{Path.GetFileNameWithoutExtension(f)}.{sufijo}{DateTime.Now:yyyyMMdd_HHmmss}{Path.GetExtension(f)}"));
                            log.LogInformation("Informe sustituido por un cambio de observaciones: {f}", Path.GetFileName(f));
                        }
            }
            finally { uno.Release(); }
            Avisar();
        }
        /* Paquete con las correcciones aplicadas: el cuerpo original (lo medido) con el tag, sensor, clase, tolerancias, veredicto y
           observaciones de la revisión actual. El JSON archivado sigue siendo el original (su huella es la del acuse). */
        string PaqueteActual(Dictionary<string, object?> p, byte[] crudo)
        {
            var texto = Encoding.UTF8.GetString(crudo);
            if (Convert.ToInt32(p.GetValueOrDefault("rev") ?? 0) == 0)
            {
                // Sin corrección: lo enviado, pero con las fotos como están hoy en la base (p. ej. giradas a horizontal el 15-12-2026;
                // la foto enviada queda en fotos_prueba_original y en el JSON archivado, con su huella).
                var orig = db.Q("SELECT DISTINCT n FROM fotos_prueba_original WHERE prueba_id=@id", new { id = p["id"] });
                if (orig.Count == 0) return texto;
                var n0 = System.Text.Json.Nodes.JsonNode.Parse(texto)!.AsObject();
                var bd0 = db.Q("SELECT n, mime, datos FROM fotos_prueba WHERE prueba_id=@id", new { id = p["id"] }).ToDictionary(x => Convert.ToInt64(x["n"]));
                if (n0["ficha"]?["fotos"] is System.Text.Json.Nodes.JsonArray fs)
                    foreach (var fo in fs.ToList())
                        if (fo?["n"] is { } fn)
                        {
                            if (bd0.TryGetValue(fn.GetValue<long>(), out var r0)) { fo["datos"] = Convert.ToBase64String((byte[])r0["datos"]!); fo["mime"] = (string?)r0["mime"]; }
                            else fs.Remove(fo);
                        }
                return n0.ToJsonString();
            }
            var n = System.Text.Json.Nodes.JsonNode.Parse(texto)!.AsObject();
            n["tid"] = (string?)p["tid"]; n["sensor_id"] = Convert.ToInt64(p["sensor_id"]);
            if (p["sensor_json"] is string sj) n["sensor"] = System.Text.Json.Nodes.JsonNode.Parse(sj);
            n["clase_objetivo"] = (string?)p["clase_objetivo"]; n["resultado"] = (string?)p["resultado"]; n["notas"] = (string?)p["notas"];
            n["fuera_ronda"] = Convert.ToInt64(p["fuera_ronda"] ?? 0) == 1; n["motivo_fuera_ronda"] = (string?)p["motivo_fuera_ronda"];
            // Ficha corregida (revisión, confirmaciones, observaciones) con todas sus fotos (las originales y las agregadas en la corrección).
            if (p.GetValueOrDefault("ficha_json") is string fj && System.Text.Json.Nodes.JsonNode.Parse(fj) is System.Text.Json.Nodes.JsonObject fi)
            {
                var fotosBd = db.Q("SELECT n, datos FROM fotos_prueba WHERE prueba_id=@id", new { id = p["id"] }).ToDictionary(x => Convert.ToInt64(x["n"]), x => (byte[])x["datos"]!);
                foreach (var fo in fi["fotos"]?.AsArray() ?? [])
                    if (fo?["n"] is { } fn && fotosBd.TryGetValue(fn.GetValue<long>(), out var datos)) fo["datos"] = Convert.ToBase64String(datos);
                n["ficha"] = fi;
            }
            var bd =db.Q("SELECT n, tolerancia, cumple FROM puntos WHERE prueba_id=@id", new { id = p["id"] }).ToDictionary(x => Convert.ToInt64(x["n"]));
            foreach (var pt in n["puntos"]?.AsArray() ?? [])
                if (pt?["n"] is { } nn && bd.TryGetValue(nn.GetValue<long>(), out var r))
                {
                    pt["tolerancia"] = r["tolerancia"] == null ? null : Convert.ToDouble(r["tolerancia"]);
                    pt["cumple"] = r["cumple"] == null ? null : Convert.ToInt64(r["cumple"]) == 1;
                }
            return n.ToJsonString();
        }
        byte[] Crudo(string id)
        {
            var gz = db.Q1<byte[]>("SELECT cuerpo_gz FROM pruebas_crudo WHERE prueba_id=@id", new { id }) ?? throw new InvalidDataException("Falta el cuerpo de la prueba " + id);
            using var z = new GZipStream(new MemoryStream(gz), CompressionMode.Decompress); using var ms = new MemoryStream(); z.CopyTo(ms); return ms.ToArray();
        }

        /* Archivos del informe general: el nombre de cada prueba aprobada (para enlazarla desde el informe guardado en la misma carpeta). */
        public void AgregarArchivos(Dictionary<string, object?> d, string? carpeta = null)
        {
            var r = (Dictionary<string, object?>)d["ronda"]!;
            carpeta ??= CarpetaRonda((string?)r["central"], (string)r["nombre"]!, false);
            d["carpeta"] = carpeta.Replace('\\', '/');
            foreach (var p in (List<Dictionary<string, object?>>)d["pruebas"]!)
            {
                var c = Convert.ToInt64(p["simulada"]) == 1 ? CarpetaRonda((string?)r["central"], (string)r["nombre"]!, true) : carpeta;
                var b = BaseDe(p);
                p["archivo"] = File.Exists(Abs(Path.Combine(c, b + ".html"))) ? Path.Combine(c, b + ".html").Replace('\\', '/') : null;
            }
        }
        // Cambia si cambian los datos (sin contar la hora de emisión) o la plantilla: así el archivo guardado se rehace solo cuando hace falta.
        const string VersionPlantilla = "5";   // 5: «verificación» en lugar de «calibración» (02-12-2026) · 4: resumen en la primera página y una ficha por sensor con gráficas (usa también comun/informe.js)
        string HuellaInforme(Dictionary<string, object?> d)
        {
            var copia = new Dictionary<string, object?>(d); copia.Remove("generado");
            copia["_plantilla"] = VersionPlantilla + ":" + Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(webRoot, "informe_ronda.js"))));
            return Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(copia, Js)))[..16];
        }
        static string? Leer2k(string f) { try { using var s = File.OpenRead(f); var b = new byte[2048]; var n = s.Read(b); return Encoding.UTF8.GetString(b, 0, n); } catch { return null; } }
        static string? LeerHuella(string f) => Leer2k(f) is string t && Regex.Match(t, "name=\"gestorct-huella\" content=\"([0-9a-f]+)\"") is { Success: true } m ? m.Groups[1].Value : null;
        static long? LeerRonda(string f) => Leer2k(f) is string t && Regex.Match(t, "name=\"gestorct-ronda\" content=\"([0-9]+)\"") is { Success: true } m ? long.Parse(m.Groups[1].Value) : null;

        /* ---- Lista de archivos (para la página de admins) ---- */
        public List<object> Lista(string? carpeta = null)
        {
            var dir = carpeta == null ? raiz : Abs(carpeta);
            if (!Dentro(dir) || !Directory.Exists(dir)) return new();
            return Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories).Where(f => !f.EndsWith(".tmp"))
                .Select(f => new FileInfo(f)).OrderBy(f => f.FullName, StringComparer.OrdinalIgnoreCase)
                .Select(f => (object)new { ruta = Path.GetRelativePath(raiz, f.FullName).Replace('\\', '/'), bytes = f.Length, modificado = f.LastWriteTimeUtc.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'") }).ToList();
        }
        public string? Ruta(string rel) { var f = Abs(rel.Replace('/', Path.DirectorySeparatorChar)); return Dentro(f) && File.Exists(f) ? f : null; }
        bool Dentro(string f) => (f + Path.DirectorySeparatorChar).StartsWith(Path.GetFullPath(raiz).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

        /* ---- HTML autónomos: llevan dentro el script del informe, el logo y los datos ---- */
        string Comun(string archivo) => new[] { Path.Combine(contentRoot, "..", "Comun", archivo), Path.Combine(AppContext.BaseDirectory, "comun", archivo) }
            .Select(Path.GetFullPath).FirstOrDefault(File.Exists) ?? throw new FileNotFoundException("Falta comun/" + archivo);
        string Logo() => "data:image/png;base64," + Convert.ToBase64String(File.ReadAllBytes(Comun("logo-coopelesca-electricidad.png")));
        static string JsonEnHtml(string json) => json.Replace("</", "<\\/").Replace("<!--", "<\\!--");
        static string H(string? s) => System.Net.WebUtility.HtmlEncode(s ?? "");
        const string Barra = "<style>body{margin:0;background:#eef1f4;font-family:'Segoe UI',system-ui,sans-serif}.gct-barra{position:sticky;top:0;z-index:5;display:flex;gap:12px;align-items:center;" +
            "padding:8px 16px;background:#00573a;color:#fff;font-size:13px}.gct-barra button{font:inherit;padding:5px 14px;border-radius:6px;border:0;background:#fff;color:#00573a;font-weight:600;cursor:pointer}" +
            ".gct-barra span{opacity:.85}.gct-hoja{padding:16px}@media print{.gct-barra{display:none}.gct-hoja{padding:0}body{background:#fff}}@page{size:A4;margin:12mm}</style>";

        string HtmlPrueba(Dictionary<string, object?> p, byte[] crudo)
        {
            var extra = new Dictionary<string, object?>
            {
                ["tag"] = p["tag_nombre"], ["tid"] = p["tid"], ["central"] = p["central"], ["descripcion"] = p["tag_descripcion"], ["tecnico"] = p["tecnico_nombre"] ?? p["tecnico"],
                ["ronda"] = p["ronda_nombre"], ["estado"] = p["estado"], ["revisor"] = p["revisor_nombre"] ?? p["revisor"], ["revisada"] = p["revisada"],
                ["observaciones_ingeniero"] = p["observaciones"], ["hash"] = p["hash"], ["rev"] = p.GetValueOrDefault("rev"),
                ["correccion"] = db.Q(db.SqlCorrecciones + " WHERE k.prueba_id=@id AND k.estado='aplicada' ORDER BY k.solicitada DESC" + db.Lim("1"), new { id = p["id"] }).FirstOrDefault(),
            };
            var titulo = $"{p["tag_nombre"] ?? "Prueba libre"} · {(string)p["inicio"]!}";
            return $@"<!doctype html><html lang=""es""><head><meta charset=""utf-8""><meta name=""viewport"" content=""width=device-width, initial-scale=1"">
<meta name=""gestorct-prueba"" content=""{H((string)p["id"]!)}""><meta name=""gestorct-rev"" content=""{Convert.ToInt32(p.GetValueOrDefault("rev") ?? 0)}""><title>{H(titulo)}</title>{Barra}</head><body>
<div class=""gct-barra""><button onclick=""print()"">Imprimir / Guardar PDF</button><span>Copia archivada por el Gestor CT · prueba aprobada · huella SHA-256 {H((string?)p["hash"])}</span></div>
<div class=""gct-hoja"" id=""informe""></div>
<script>{File.ReadAllText(Comun("informe.js"), Encoding.UTF8)}</script>
<script type=""application/json"" id=""paquete"">{JsonEnHtml(PaqueteActual(p, crudo))}</script>
<script type=""application/json"" id=""extra"">{JsonEnHtml(JsonSerializer.Serialize(extra))}</script>
<script>
  const LOGO = '{Logo()}';
  const pq = JSON.parse(document.getElementById('paquete').textContent), ex = JSON.parse(document.getElementById('extra').textContent);
  const fotos = {{}}; ((pq.ficha && pq.ficha.fotos) || []).forEach(f => {{ if (f.datos) fotos[f.n] = 'data:' + f.mime + ';base64,' + f.datos; }});
  ex.urlFoto = n => fotos[n] || '';
  document.getElementById('informe').innerHTML = GestorCTInforme.html(pq, ex);
  document.querySelectorAll('img.ict-logo').forEach(i => i.src = LOGO);
</script></body></html>";
        }

        /* ---- Descarga de una ronda: un .zip con una carpeta que trae, en PDF, el informe general y el de cada prueba APROBADA.
           Se arma en el momento (la ronda puede estar abierta). El PDF de cada prueba se toma del archivo del servidor si ya
           existe; si no, se genera. El informe general se genera siempre (al día). ---- */
        public async Task<(byte[] datos, string nombre)?> Zip(long id, Dictionary<string, object?>? firma = null)
        {
            var x = await Archivos(id, firma);
            if (x == null) return null;
            var (carpeta, archivos, _) = x.Value;
            using var ms = new MemoryStream();
            using (var zip = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, true))
                foreach (var (nombre, datos) in archivos)
                {
                    var e = zip.CreateEntry(carpeta + "/" + nombre, CompressionLevel.Optimal);
                    using var s = e.Open(); s.Write(datos, 0, datos.Length);
                }
            return (ms.ToArray(), carpeta + ".zip");
        }

        /* ---- SharePoint (02-12-2026): los documentos de la ronda se guardan en la carpeta de SharePoint de la unidad
           (DIPE › Documentos compartidos › TRAZA) y el correo lleva ENLACES en vez de adjuntos: una sola copia, central.
           Hoy se escribe en la carpeta que OneDrive sincroniza en esta PC (GestorCT:SharePointCarpeta) y OneDrive la sube;
           en el servidor se cambiará por Microsoft Graph (permiso Sites.Selected de TI) con las mismas rutas y enlaces.
           Estructura: TRAZA/Calibraciones/<central>/<ronda>/<informe general>.pdf y …/Pruebas/<prueba>.pdf|.xlsx ---- */
        public bool SharePointListo => !string.IsNullOrWhiteSpace(cfg.SharePointCarpeta) && !string.IsNullOrWhiteSpace(cfg.SharePointUrl) && Directory.Exists(cfg.SharePointCarpeta);

        /* Ruta relativa (segmentos) de la carpeta de una ronda dentro de TRAZA/, y los enlaces web a esa carpeta y al informe general. */
        public static string[] SegmentosRonda(Dictionary<string, object?> ronda)
        {
            string nom = (string)ronda["nombre"]!, cen = (string?)ronda["central"] ?? "";
            return ["Verificaciones", Seg(cen, "Sin central"), Seg(nom.StartsWith(cen, StringComparison.OrdinalIgnoreCase) ? nom : $"{cen} - {nom}", "Ronda")];
        }
        /* SharePointUrl es la carpeta TRAZA (…/sites/DIPE/Shared Documents/TRAZA). La carpeta se abre con la vista de la biblioteca
           (…/Shared Documents/Forms/AllItems.aspx?id=<ruta>), igual que el enlace que da SharePoint; el PDF, con su dirección directa. */
        public (string carpeta, string informe) EnlacesSharePoint(Dictionary<string, object?> ronda)
        {
            var u = new Uri(cfg.SharePointUrl.TrimEnd('/'));
            var ruta = Uri.UnescapeDataString(u.AbsolutePath).TrimEnd('/');          // /sites/DIPE/Shared Documents/TRAZA
            var biblioteca = ruta[..ruta.LastIndexOf('/')];                           // /sites/DIPE/Shared Documents
            var carpeta = ruta + "/" + string.Join("/", SegmentosRonda(ronda));
            static string Esc(string r) => string.Join("/", r.Split('/').Select(Uri.EscapeDataString));
            var raiz = u.GetLeftPart(UriPartial.Authority);
            return ($"{raiz}{Esc(biblioteca)}/Forms/AllItems.aspx?id={Uri.EscapeDataString(carpeta)}",
                $"{raiz}{Esc(carpeta)}/{Uri.EscapeDataString(NombresAdjuntos(ronda).pdf)}");
        }

        /* Guarda (o actualiza) en la carpeta de SharePoint el informe general y el PDF y el Excel de cada prueba aprobada.
           Devuelve los enlaces y cuántos archivos se escribieron. */
        public async Task<(string carpeta, string informe, int archivos, bool subido)?> PublicarSharePoint(long id, Dictionary<string, object?>? firma)
        {
            if (!SharePointListo) throw new InvalidOperationException("La carpeta de SharePoint no está configurada o no existe en esta PC (GestorCT:SharePointCarpeta). Sincronice la carpeta TRAZA de DIPE con OneDrive.");
            var x = await Archivos(id, firma);
            if (x == null) return null;
            var (_, archivos, d) = x.Value;
            var r = (Dictionary<string, object?>)d["ronda"]!;
            var dir = Path.Combine([cfg.SharePointCarpeta, .. SegmentosRonda(r)]);
            var pruebas = Path.Combine(dir, "Pruebas");
            Directory.CreateDirectory(pruebas);
            var n = 0; var rutas = new List<string>();
            foreach (var (nombre, datos) in archivos)
            {
                var destino = nombre == NombreGeneralPdf ? Path.Combine(dir, NombresAdjuntos(r).pdf) : Path.Combine(pruebas, nombre);
                rutas.Add(destino);
                // Solo se reescribe si cambió (OneDrive no vuelve a subir lo que ya está igual).
                if (File.Exists(destino) && new FileInfo(destino).Length == datos.Length && (await File.ReadAllBytesAsync(destino)).AsSpan().SequenceEqual(datos)) continue;
                await File.WriteAllBytesAsync(destino, datos); n++;
            }
            // Esperar a que OneDrive los suba: si se abre la carpeta (o llega el correo) antes, SharePoint muestra un error.
            var subido = await Task.Run(() => EsperarSubida(rutas, TimeSpan.FromSeconds(90)));
            var (c, i) = EnlacesSharePoint(r);
            return (c, i, n, subido);
        }

        /* Estado de sincronización que OneDrive informa al Explorador (propiedad System.StorageProviderState):
           1 = solo en la nube, 2 = sincronizado, 3 = siempre en el dispositivo → ya está en SharePoint; 0 = todavía no lo
           registró, 4 = pendiente de subir, 6 = transfiriendo, 7/8 = error o advertencia. Se consulta cada segundo (Shell, STA). */
        static bool EsperarSubida(IReadOnlyList<string> rutas, TimeSpan max)
        {
            var listo = false;
            var hilo = new Thread(() =>
            {
                object? shell = null;
                try
                {
                    shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
                    static object? Llamar(object o, string m, params object[] a) => o.GetType().InvokeMember(m, System.Reflection.BindingFlags.InvokeMethod, null, o, a);
                    int Estado(string ruta)
                    {
                        var ns = Llamar(shell!, "NameSpace", Path.GetDirectoryName(ruta)!); if (ns == null) return -1;
                        var it = Llamar(ns, "ParseName", Path.GetFileName(ruta)); if (it == null) return -1;
                        return Convert.ToInt32(Llamar(it, "ExtendedProperty", "System.StorageProviderState") ?? -1);
                    }
                    var fin = DateTime.UtcNow + max;
                    while (DateTime.UtcNow < fin)
                    {
                        if (rutas.All(x => Estado(x) is 1 or 2 or 3)) { listo = true; break; }
                        Thread.Sleep(1000);
                    }
                }
                catch { listo = false; }
                finally { if (shell != null) System.Runtime.InteropServices.Marshal.ReleaseComObject(shell); }
            });
            hilo.SetApartmentState(ApartmentState.STA); hilo.Start(); hilo.Join();
            return listo;
        }

        async Task<(string carpeta, List<(string nombre, byte[] datos)> archivos, Dictionary<string, object?> d)?> Archivos(long id, Dictionary<string, object?>? firma)
        {
            if (!pdf.Disponible) throw new InvalidOperationException("Este servidor no tiene navegador para generar PDF (instale Microsoft Edge o configure GestorCT:NavegadorPdf).");
            var d = db.InformeRonda(cfg, id);
            if (d == null) return null;
            if (firma != null) d["firma"] = firma;   // quien descarga (la copia archivada en el servidor lleva a quien cerró la ronda)
            var r = (Dictionary<string, object?>)d["ronda"]!;
            // Nombre de la carpeta: el de la ronda (p. ej. "CHAZ 2026-S2"); si no empieza con la central, se le antepone.
            string nom = (string)r["nombre"]!, cen = (string?)r["central"] ?? "";
            var carpeta = Seg(nom.StartsWith(cen, StringComparison.OrdinalIgnoreCase) ? nom : $"{cen} - {nom}", "Ronda");
            var archivos = new List<(string nombre, byte[] datos)>();
            byte[]? logo = null; try { logo = File.ReadAllBytes(Comun("logo-coopelesca-electricidad.png")); } catch { }
            foreach (var p0 in (List<Dictionary<string, object?>>)d["pruebas"]!)
            {
                // Fila completa de la prueba (el informe general le quita sensor y ficha): la revisión vigente, con sus correcciones.
                var p = db.Q(db.SqlPruebas.Replace(" r.nombre AS ronda_nombre,", " r.nombre AS ronda_nombre, r.central AS ronda_central,") + " WHERE p.id=@id", new { id = p0["id"] }).FirstOrDefault() ?? p0;
                var b = BaseDe(p);
                var crudo = Crudo((string)p["id"]!);
                var guardado = Abs(Path.Combine(CarpetaDe(p), b + ".pdf"));
                archivos.Add((b + ".pdf", File.Exists(guardado) ? await File.ReadAllBytesAsync(guardado) : await pdf.Convertir(HtmlPrueba(p, crudo))));
                // Excel de la prueba: el mismo formato que la Estación (datos, puntos, muestras, gráficas y fotos del sensor).
                archivos.Add((b + ".xlsx", InformeExcel.Generar(Encoding.UTF8.GetBytes(PaqueteActual(p, crudo)), new InformeExcel.Extra
                {
                    Tag = (string?)p["tag_nombre"], Tid = (string?)p["tid"], Central = (string?)p["central"], Descripcion = (string?)p.GetValueOrDefault("tag_descripcion"),
                    Tecnico = (string?)(p.GetValueOrDefault("tecnico_nombre") ?? p.GetValueOrDefault("tecnico")), Ronda = (string?)p.GetValueOrDefault("ronda_nombre"),
                    Estado = (string?)p["estado"], Revisor = (string?)(p.GetValueOrDefault("revisor_nombre") ?? p.GetValueOrDefault("revisor")), Revisada = (string?)p.GetValueOrDefault("revisada"),
                    ObservacionesIngeniero = (string?)p.GetValueOrDefault("observaciones"), Hash = (string?)p.GetValueOrDefault("hash"), Rev = Convert.ToInt32(p.GetValueOrDefault("rev") ?? 0), Logo = logo,
                })));
            }
            archivos.Insert(0, (NombreGeneralPdf, await pdf.Convertir(HtmlRonda(d, null, "pdf"))));
            return (carpeta, archivos, d);
        }

        /* Informe de UNA prueba en PDF (02-12-2026, para abrirlo desde TRAZA › Tags sin entrar a Verificaciones): el PDF archivado
           si la prueba ya está aprobada y guardada; si no, se genera en el momento con la revisión vigente. */
        public async Task<(byte[] datos, string nombre)?> PdfPrueba(string id)
        {
            if (!pdf.Disponible) throw new InvalidOperationException("Este servidor no tiene navegador para generar PDF (instale Microsoft Edge o configure GestorCT:NavegadorPdf).");
            var p = db.Q(db.SqlPruebas.Replace(" r.nombre AS ronda_nombre,", " r.nombre AS ronda_nombre, r.central AS ronda_central,") + " WHERE p.id=@id", new { id }).FirstOrDefault();
            if (p == null) return null;
            var b = BaseDe(p);
            var guardado = Abs(Path.Combine(CarpetaDe(p), b + ".pdf"));
            var datos = File.Exists(guardado) ? await File.ReadAllBytesAsync(guardado) : await pdf.Convertir(HtmlPrueba(p, Crudo((string)p["id"]!)));
            return (datos, b + ".pdf");
        }

        /* Nombres de los adjuntos del correo (los mismos que dan PdfGeneral y Zip), para la vista previa antes de generarlos. */
        public static (string pdf, string zip) NombresAdjuntos(Dictionary<string, object?> ronda)
        {
            string nom = (string)ronda["nombre"]!, cen = (string?)ronda["central"] ?? "";
            return (Seg("Informe general de ronda " + (nom.StartsWith(cen, StringComparison.OrdinalIgnoreCase) ? nom : $"{cen} {nom}"), "Informe general de ronda") + ".pdf",
                Seg(nom.StartsWith(cen, StringComparison.OrdinalIgnoreCase) ? nom : $"{cen} - {nom}", "Ronda") + ".zip");
        }

        /* Solo el informe general de una ronda, en PDF y al día, con nombre propio: «Informe general de ronda CHOCO2 2026-S2.pdf». */
        public async Task<(byte[] datos, string nombre)?> PdfGeneral(long id, Dictionary<string, object?>? firma = null)
        {
            if (!pdf.Disponible) throw new InvalidOperationException("Este servidor no tiene navegador para generar PDF (instale Microsoft Edge o configure GestorCT:NavegadorPdf).");
            var d = db.InformeRonda(cfg, id);
            if (d == null) return null;
            if (firma != null) d["firma"] = firma;
            var r = (Dictionary<string, object?>)d["ronda"]!;
            string nom = (string)r["nombre"]!, cen = (string?)r["central"] ?? "";
            var nombre = Seg("Informe general de ronda " + (nom.StartsWith(cen, StringComparison.OrdinalIgnoreCase) ? nom : $"{cen} {nom}"), "Informe general de ronda") + ".pdf";
            return (await pdf.Convertir(HtmlRonda(d, null, "pdf")), nombre);
        }

        /* modo: "archivo" (copia en el servidor: enlaces a cada prueba) · "pdf" (sin enlaces: en un PDF no funcionarían). */
        public string HtmlRonda(Dictionary<string, object?> d, string? huella = null, string modo = "archivo")
        {
            var r = (Dictionary<string, object?>)d["ronda"]!;
            huella ??= HuellaInforme(d);
            var enlace = modo == "pdf" ? "p => null"
                : "p => !p.archivo ? null : web ? '?ruta=' + encodeURIComponent(p.archivo) : '../../' + p.archivo.split('/').map(encodeURIComponent).join('/')";
            return $@"<!doctype html><html lang=""es""><head><meta charset=""utf-8""><meta name=""viewport"" content=""width=device-width, initial-scale=1"">
<meta name=""gestorct-ronda"" content=""{r["id"]}""><meta name=""gestorct-huella"" content=""{huella}"">
<title>Informe general · {H((string?)r["nombre"])}</title>{Barra}</head><body>
<div class=""gct-barra""><button onclick=""print()"">Imprimir / Guardar PDF</button><span>Copia archivada por el Gestor CT · solo pruebas aprobadas</span></div>
<div class=""gct-hoja"" id=""informe""></div>
<script>{File.ReadAllText(Comun("informe.js"), Encoding.UTF8)}</script>
<script>{File.ReadAllText(Path.Combine(webRoot, "informe_ronda.js"), Encoding.UTF8)}</script>
<script type=""application/json"" id=""datos"">{JsonEnHtml(JsonSerializer.Serialize(d, Js))}</script>
<script>
  const d = JSON.parse(document.getElementById('datos').textContent);
  // Enlace a cada prueba: abierto desde la página de admins (/api/reportes/archivo), por la misma dirección; abierto desde la carpeta, por ruta relativa.
  const web = location.pathname.endsWith('/api/reportes/archivo');
  document.getElementById('informe').innerHTML = GestorCTInformeRonda.html(d, {{ logo: '{Logo()}', enlace: {enlace} }});
</script></body></html>";
        }
    }
}
