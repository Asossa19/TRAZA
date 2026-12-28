// Gestor de Tags · contrato común de la base de datos.
// Implementación: AlmacenSqlServer (el archivo SQLite original se dejó de soportar el 14-12-2026). No se conecta a HISTORIAN03.
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

public interface IAlmacen
{
    string Descripcion { get; }
    int AsignarIds();
    List<TagApi> TagsApi(string? tid);
    (long seq, List<DocRow> docs) List(string col);
    (long seq, DocRow? doc) Get(string col, string id);
    Task<(long seq, string json)?> Write(string col, string id, string op, JsonObject? body, string by);
    void TouchUser(Usuario u);
    string? UserName(string uid);
    int Import(string dir, bool replace);
    string DumpJson();
    /* Todo el contenido (documentos, bitácora, usuarios e IDs de tags), para respaldos y para mudar la base. */
    Contenido Leer();
    void Cargar(Contenido c, bool reemplazar);
    /* Crea un respaldo en la carpeta y devuelve su ruta (null si ya existía uno de este minuto). */
    string? Respaldar(string dir);
}

public sealed record DocRow(string Id, long Seq, string Data);

/* UnidadGeneradora (28-11-2026): U1, U2 o COM (comunes de la central), de la clasificación del catálogo (catalogo.clasificacion.unidad).
   "Unidad" sigue siendo la unidad de ingeniería (°C). */
public sealed record TagApi(string Id, string Tag, string? NombrePropuesto, string? Central, string? Descripcion, string? Unidad,
    string? MinEU, string? MaxEU, string? Estado, string[]? Ruta, bool Baja, string Coleccion, string? UnidadGeneradora = null);

public sealed record FilaDoc(string Col, string Id, long Seq, DateTime At, string? By, string Data);
public sealed record FilaCambio(long Seq, string Col, string Id, string Tipo, DateTime At, string? By);
public sealed record FilaUsuario(string Uid, string Cuenta, string? Correo, string? Nombre, DateTime? Primera, DateTime? Ultima);
/* Col/Doc vacíos: tag que solo existe en el Historian (etapa 2), sin ficha en la página. */
public sealed record FilaTag(int Num, string Tid, string? Col, string? Doc, DateTime Asignado);
/* Una tabla del catálogo vivo (etapa 2) tal como está en la base: nombres de columnas y filas con valores JSON. */
public sealed record TablaExtra(string Nombre, string[] Columnas, List<JsonArray> Filas);
public sealed class Contenido
{
    public List<FilaDoc> Docs { get; } = new();
    public List<FilaCambio> Cambios { get; } = new();
    public List<FilaUsuario> Usuarios { get; } = new();
    public List<FilaTag> Tags { get; } = new();
    public List<TablaExtra> Tablas { get; } = new();
    public string Resumen() => $"{Docs.Count} documentos, {Cambios.Count} cambios, {Usuarios.Count} usuarios, {Tags.Count} IDs de tag" +
        (Tablas.Count > 0 ? ", catálogo vivo: " + string.Join(", ", Tablas.Select(t => $"{t.Nombre} {t.Filas.Count}")) : "");
}

/* Reglas de los tags de la API v1. */
public static class ReglasTag
{
    public const string FormatoId = "TG-{0:D6}";
    static bool EsTexto(JsonNode? n) => n is JsonValue v && v.GetValueKind() == JsonValueKind.String;
    /* Un documento es un tag si está en una colección p3_* y tiene "tag" y "central" como texto. */
    public static bool EsTag(string col, string data)
    {
        if (!col.StartsWith("p3_", StringComparison.Ordinal)) return false;
        try { return JsonNode.Parse(data) is JsonObject o && EsTexto(o["tag"]) && EsTexto(o["central"]); }
        catch (JsonException) { return false; }
    }
    public static TagApi Construir(string tid, string col, string doc, string? data)
    {
        var o = data == null ? null : JsonNode.Parse(data) as JsonObject;
        string? S(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
        var cfgN = o?["cfg"] as JsonObject;
        // En la exportación de Historian el "°" se perdió y quedó como U+FFFD: se normaliza a "°C".
        var unidad = S(cfgN?["unit"])?.Replace("�C", "°C");
        var ruta = (o?["path"] as JsonArray)?.Select(x => S(x) ?? "").ToArray();
        var estado = S(o?["state"]);
        return new TagApi(tid, S(o?["tag"]) ?? doc, S(o?["name"]), S(o?["central"]), S(o?["desc"]), unidad,
            S(cfgN?["minEU"]), S(cfgN?["maxEU"]), estado, ruta, o == null || estado == "del", col);
    }
}

public static class Fecha
{
    /* Fechas como texto (ISO "o" o "aaaa-mm-dd hh:mm:ss", siempre en UTC), como en los respaldos portátiles. */
    public static DateTime? Leer(string? s) =>
        DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d) ? d : null;
    public static string Texto(DateTime d) => DateTime.SpecifyKind(d, DateTimeKind.Utc).ToString("o", CultureInfo.InvariantCulture);
}

/* Archivo de respaldo portátil (JSON, comprimido si termina en .gz). No depende de la versión de SQL Server:
   sirve para mudar la base de la PC a la instancia de TI. */
public static class Respaldo
{
    public const string Formato = "gestor-tags-respaldo";

    public static void Escribir(Contenido c, string archivo, string motor)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(archivo))!);
        var tmp = archivo + ".tmp";
        using (var fs = File.Create(tmp))
        using (Stream s = archivo.EndsWith(".gz", StringComparison.OrdinalIgnoreCase) ? new GZipStream(fs, CompressionLevel.Optimal) : fs)
            Escribir(c, s, motor);
        File.Move(tmp, archivo, overwrite: true);
    }

    public static void Escribir(Contenido c, Stream s, string motor)
    {
        using var w = new Utf8JsonWriter(s);
        w.WriteStartObject();
        w.WriteString("formato", Formato); w.WriteNumber("version", c.Tablas.Count > 0 ? 2 : 1);   // 2: trae el catálogo vivo
        w.WriteString("generado", Fecha.Texto(DateTime.UtcNow)); w.WriteString("motor", motor);
        w.WriteStartArray("docs");
        foreach (var d in c.Docs)
        {
            w.WriteStartObject();
            w.WriteString("col", d.Col); w.WriteString("id", d.Id); w.WriteNumber("seq", d.Seq);
            w.WriteString("at", Fecha.Texto(d.At)); w.WriteString("by", d.By);
            w.WritePropertyName("data"); w.WriteRawValue(d.Data);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteStartArray("cambios");
        foreach (var x in c.Cambios)
        {
            w.WriteStartObject();
            w.WriteNumber("seq", x.Seq); w.WriteString("col", x.Col); w.WriteString("id", x.Id);
            w.WriteString("tipo", x.Tipo); w.WriteString("at", Fecha.Texto(x.At)); w.WriteString("by", x.By);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteStartArray("usuarios");
        foreach (var u in c.Usuarios)
        {
            w.WriteStartObject();
            w.WriteString("uid", u.Uid); w.WriteString("cuenta", u.Cuenta); w.WriteString("correo", u.Correo); w.WriteString("nombre", u.Nombre);
            w.WriteString("primera", u.Primera is { } p ? Fecha.Texto(p) : null); w.WriteString("ultima", u.Ultima is { } l ? Fecha.Texto(l) : null);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteStartArray("tags");
        foreach (var t in c.Tags)
        {
            w.WriteStartObject();
            w.WriteNumber("num", t.Num); w.WriteString("tid", t.Tid); w.WriteString("col", t.Col); w.WriteString("doc", t.Doc);
            w.WriteString("asignado", Fecha.Texto(t.Asignado));
            w.WriteEndObject();
        }
        w.WriteEndArray();
        if (c.Tablas.Count > 0)
        {
            w.WriteStartArray("tablas");
            foreach (var t in c.Tablas)
            {
                w.WriteStartObject();
                w.WriteString("nombre", t.Nombre);
                w.WriteStartArray("columnas"); foreach (var col in t.Columnas) w.WriteStringValue(col); w.WriteEndArray();
                w.WriteStartArray("filas"); foreach (var f in t.Filas) f.WriteTo(w); w.WriteEndArray();
                w.WriteEndObject();
            }
            w.WriteEndArray();
        }
        w.WriteEndObject();
    }

    public static Contenido Leer(string archivo)
    {
        using var fs = File.OpenRead(archivo);
        using Stream s = archivo.EndsWith(".gz", StringComparison.OrdinalIgnoreCase) ? new GZipStream(fs, CompressionMode.Decompress) : fs;
        using var doc = JsonDocument.Parse(s, new JsonDocumentOptions { MaxDepth = 256 });
        var r = doc.RootElement;
        if (!r.TryGetProperty("formato", out var f) || f.GetString() != Formato) throw new InvalidDataException("El archivo no es un respaldo del Gestor de Tags.");
        string? T(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        DateTime D(JsonElement e, string k) => Fecha.Leer(T(e, k)) ?? DateTime.UnixEpoch;
        var c = new Contenido();
        foreach (var e in r.GetProperty("docs").EnumerateArray())
            c.Docs.Add(new FilaDoc(T(e, "col")!, T(e, "id")!, e.GetProperty("seq").GetInt64(), D(e, "at"), T(e, "by"), e.GetProperty("data").GetRawText()));
        foreach (var e in r.GetProperty("cambios").EnumerateArray())
            c.Cambios.Add(new FilaCambio(e.GetProperty("seq").GetInt64(), T(e, "col")!, T(e, "id")!, T(e, "tipo")!, D(e, "at"), T(e, "by")));
        foreach (var e in r.GetProperty("usuarios").EnumerateArray())
            c.Usuarios.Add(new FilaUsuario(T(e, "uid")!, T(e, "cuenta") ?? "", T(e, "correo"), T(e, "nombre"), Fecha.Leer(T(e, "primera")), Fecha.Leer(T(e, "ultima"))));
        foreach (var e in r.GetProperty("tags").EnumerateArray())
            c.Tags.Add(new FilaTag(e.GetProperty("num").GetInt32(), T(e, "tid")!, T(e, "col"), T(e, "doc"), D(e, "asignado")));
        if (r.TryGetProperty("tablas", out var tablas))
            foreach (var e in tablas.EnumerateArray())
                c.Tablas.Add(new TablaExtra(T(e, "nombre")!, e.GetProperty("columnas").EnumerateArray().Select(x => x.GetString()!).ToArray(),
                    e.GetProperty("filas").EnumerateArray().Select(x => (JsonArray)JsonNode.Parse(x.GetRawText())!).ToList()));
        return c;
    }

    /* Mismo formato que DumpJson: { col: { id: data } } con colecciones e IDs en orden binario. */
    public static string Volcado(IEnumerable<(string col, string id, string data)> filas)
    {
        var sb = new StringBuilder("{"); string? cur = null; bool firstCol = true, firstDoc = true;
        foreach (var (col, id, data) in filas)
        {
            if (col != cur) { if (cur != null) sb.Append('}'); sb.Append(firstCol ? "" : ",").Append(JsonSerializer.Serialize(col)).Append(":{"); cur = col; firstCol = false; firstDoc = true; }
            sb.Append(firstDoc ? "" : ",").Append(JsonSerializer.Serialize(id)).Append(':').Append(data); firstDoc = false;
        }
        if (cur != null) sb.Append('}');
        return sb.Append('}').ToString();
    }
}

/* Comprueba que dos copias de la base tengan exactamente lo mismo (usada al migrar y al cargar un respaldo). */
public static class Verificacion
{
    public static bool Comparar(Contenido a, Contenido b, string volcadoA, string volcadoB, List<TagApi>? apiA, List<TagApi>? apiB)
    {
        var ok = true;
        void Ver(string que, bool cumple, string detalle = "") { Console.WriteLine($"  {(cumple ? "OK   " : "FALLA")} {que}{(detalle != "" ? " · " + detalle : "")}"); ok &= cumple; }
        // SQL Server guarda datetime2(3) y la carga masiva trunca a milisegundos: se compara en milisegundos enteros.
        static long Ms(DateTime d) => (d.Ticks - DateTime.UnixEpoch.Ticks) / TimeSpan.TicksPerMillisecond;
        // Lo que el respaldo no traía y la base conserva (respaldos anteriores al 21-12-2026: sin registro de actividad) no es una diferencia.
        b.Tablas.RemoveAll(t => t.Nombre == Trazabilidad.Tabla && !a.Tablas.Any(x => x.Nombre == t.Nombre));
        // 28-12-2026: la Etiquetadora pasó a la Estación; las tablas «etiquetas.» de los respaldos anteriores no se cargan ni se comparan.
        a.Tablas.RemoveAll(t => t.Nombre.StartsWith("etiquetas.")); b.Tablas.RemoveAll(t => t.Nombre.StartsWith("etiquetas."));
        // El registro de actividad solo se agrega: si la base ya tenía el suyo, basta con que estén todos los del respaldo.
        if (a.Tablas.FirstOrDefault(t => t.Nombre == Trazabilidad.Tabla) is { } ra && b.Tablas.FirstOrDefault(t => t.Nombre == Trazabilidad.Tabla) is { } rb && rb.Filas.Count > ra.Filas.Count)
        {
            HashSet<string> Uids(TablaExtra t) { var i = Array.IndexOf(t.Columnas, "uid"); return t.Filas.Select(f => f[i]!.GetValue<string>()).ToHashSet(); }
            Ver("registro de actividad (todos los del respaldo)", Uids(ra).IsSubsetOf(Uids(rb)), $"{ra.Filas.Count} filas; la base tiene {rb.Filas.Count}");
            a.Tablas.Remove(ra); b.Tablas.Remove(rb);
        }
        Console.WriteLine("Verificación:");
        Ver("cantidades", a.Resumen() == b.Resumen(), b.Resumen());
        long MaxSeq(Contenido c) => c.Cambios.Count == 0 ? 0 : c.Cambios.Max(x => x.Seq);
        Ver("último número de secuencia", MaxSeq(a) == MaxSeq(b), MaxSeq(b).ToString());
        Ver("contenido de los documentos (volcado completo)", volcadoA == volcadoB, $"{volcadoB.Length:N0} caracteres");
        string K(FilaDoc d) => $"{d.Col}\u0001{d.Id}\u0001{d.Seq}\u0001{Ms(d.At)}\u0001{d.By}";
        Ver("secuencia, fecha y autor de cada documento", a.Docs.Select(K).OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(b.Docs.Select(K).OrderBy(x => x, StringComparer.Ordinal)));
        string C(FilaCambio x) => $"{x.Seq}\u0001{x.Col}\u0001{x.Id}\u0001{x.Tipo}\u0001{Ms(x.At)}\u0001{x.By}";
        Ver("bitácora de cambios", a.Cambios.Select(C).SequenceEqual(b.Cambios.Select(C)), PrimeraDiferencia(a.Cambios.Select(C), b.Cambios.Select(C)));
        string U(FilaUsuario x) => $"{x.Uid}\u0001{x.Cuenta}\u0001{x.Correo}\u0001{x.Nombre}";
        Ver("usuarios", a.Usuarios.Select(U).OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(b.Usuarios.Select(U).OrderBy(x => x, StringComparer.Ordinal)));
        string T(FilaTag x) => $"{x.Num}\u0001{x.Tid}\u0001{x.Col}\u0001{x.Doc}";
        Ver("IDs de tag (TG-)", a.Tags.Select(T).SequenceEqual(b.Tags.Select(T)), b.Tags.Count == 0 ? "" : $"{b.Tags[0].Tid} … {b.Tags[^1].Tid}");
        foreach (var ta in a.Tablas)
        {
            var tb = b.Tablas.FirstOrDefault(x => x.Nombre == ta.Nombre);
            string J(TablaExtra t) => string.Join(",", t.Columnas) + "\n" + string.Join("\n", t.Filas.Select(f => f.ToJsonString()));
            Ver($"catálogo vivo: {ta.Nombre}", tb != null && J(ta) == J(tb), $"{ta.Filas.Count} filas");
        }
        if (apiA != null && apiB != null)
        {
            var o = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
            string ja = JsonSerializer.Serialize(apiA, o), jb = JsonSerializer.Serialize(apiB, o);
            Ver("API v1 /api/v1/tags (respuesta idéntica)", ja == jb, $"{apiB.Count} tags, {apiB.Count(t => t.Baja)} de baja");
        }
        Console.WriteLine(ok ? "Resultado: la copia es idéntica." : "Resultado: HAY DIFERENCIAS. No use esta base hasta revisarlas.");
        return ok;
    }
    static string PrimeraDiferencia(IEnumerable<string> a, IEnumerable<string> b)
    {
        var la = a.ToList(); var lb = b.ToList();
        for (var i = 0; i < Math.Max(la.Count, lb.Count); i++)
        {
            var x = i < la.Count ? la[i] : "(nada)"; var y = i < lb.Count ? lb[i] : "(nada)";
            if (x != y) return $"fila {i + 1}: origen [{x.Replace('\u0001', '|')}] · copia [{y.Replace('\u0001', '|')}]";
        }
        return "";
    }
}
