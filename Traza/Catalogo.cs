// Gestor de Tags · etapa 2 · catálogo vivo.
// Una vez al día lee la configuración de HISTORIAN03 (a través del gobernador), la compara con el catálogo y:
//  - guarda la foto cruda (ingesta.foto, 90 días);
//  - mantiene la historia de cada tag y de cada topic/IOServer/IDAS/unidad (versiones con vigencia desde–hasta);
//  - detecta altas, bajas, renombres (por dirección IOServer + topic + ItemName) y cambios de configuración o adquisición;
//  - genera alertas agrupadas por topic (los tags Sys* no generan alertas);
//  - clasifica cada tag (central, unidad, sistema) con lo decidido en las fichas, deducción automática o corrección manual.
// La primera corrida arma la línea base: enlaza los TG- de las fichas por nombre, carga la historia previa (TagHistory) y no alerta.
using System.Data;
using System.Globalization;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

/* Qué campos se versionan y a qué tipo de alerta pertenecen. Status y CurrentEditor solo quedan en la foto cruda. */
public static class CamposCatalogo
{
    public static readonly string[] Identidad = { "wwTagKey", "TagId", "DateCreated", "CreatedBy" };
    public static readonly string[] Adquisicion = { "IOServerKey", "TopicKey", "ItemName", "AcquisitionType", "AcquisitionRate" };
    public static readonly string[] Configuracion =
    {
        "Description", "TagType", "StorageType", "StorageRate", "TimeDeadband", "DeadbandType", "ServerTimeStamp", "ChannelStatus", "AIHistory",
        "Unit", "MinEU", "MaxEU", "MinRaw", "MaxRaw", "Scaling", "RawType", "ValueDeadband", "IntegerSize", "SignedInteger", "RateDeadband",
        "InterpolationType", "RolloverValue", "Message0", "Message1", "MaxLength", "DoubleByte",
    };
    static readonly HashSet<string> Versionados = new(Identidad.Concat(Adquisicion).Concat(Configuracion), StringComparer.Ordinal);
    public static bool Versionado(string campo) => Versionados.Contains(campo);
    public static string Categoria(string campo) =>
        Adquisicion.Contains(campo) || campo == "nombre" ? "adquisicion" : Configuracion.Contains(campo) ? "configuracion" : "identidad";

    // Topics, IOServers, nodos IDAS y unidades: (plantilla, tipo, clave, campos versionados). Status es estado en vivo: no se versiona.
    public static readonly (string plantilla, string tipo, string clave, string[] campos)[] Infra =
    {
        ("ioservers", "ioserver", "IOServerKey", new[] { "ApplicationName", "Path", "ComputerName", "AltComputerName", "IODriverKey", "StorageNodeKey", "AutoStart", "ExeType" }),
        ("iodrivers", "iodriver", "IODriverKey", new[] { "ComputerName", "AltComputerName", "StorageNodeKey", "StoreForwardMode", "StoreForwardPath", "MinMBThreshold", "Enabled",
            "StoreForwardDuration", "AutonomousStartupTimeout", "BufferCount", "FileChunkSize", "ForwardingDelay", "ConnectionTimeout" }),
        ("topics", "topic", "TopicKey", new[] { "Name", "IOServerKey", "StorageNodeKey", "TimeOut", "LateData", "IdleDuration", "ProcessingInterval" }),
        ("unidades", "unidad", "EUKey", new[] { "Unit", "DefaultTagRate", "IntegralDivisor" }),
    };
}

public static class Huella
{
    static readonly JsonSerializerOptions Op = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    public static string Json(object o) => JsonSerializer.Serialize(o, Op);
    public static string De(SortedDictionary<string, string?> campos) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Json(campos)))).ToLowerInvariant();
    /* Para enlazar nombres con la Ñ o el ° dañados (U+FFFD) en la exportación del 29-10: todo carácter no ASCII cuenta igual. */
    public static string Esqueleto(string nombre)
    {
        var sb = new StringBuilder(nombre.Length);
        foreach (var ch in nombre.ToUpperInvariant()) sb.Append(ch > 127 ? '�' : ch);
        return sb.ToString();
    }
}

public sealed class FotoTag
{
    public required string Nombre { get; init; }
    public SortedDictionary<string, string?> Campos { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, string?> Crudo { get; } = new(StringComparer.Ordinal);
    public string HuellaTag { get; set; } = "";
    public string? Campo(string k) => Campos.TryGetValue(k, out var v) ? v : null;
    public bool EsSistema => Nombre.StartsWith("Sys", StringComparison.OrdinalIgnoreCase);
    public static string? DireccionDe(IReadOnlyDictionary<string, string?> c)
    {
        var item = c.TryGetValue("ItemName", out var i) ? i : null;
        if (string.IsNullOrWhiteSpace(item)) return null;
        return $"{(c.TryGetValue("IOServerKey", out var s) ? s : "")}|{(c.TryGetValue("TopicKey", out var t) ? t : "")}|{item.Trim().ToUpperInvariant()}";
    }
}

public sealed class FotoInfra
{
    public required string Tipo { get; init; }
    public required int Clave { get; init; }
    public required string Nombre { get; init; }
    public SortedDictionary<string, string?> Campos { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, string?> Crudo { get; } = new(StringComparer.Ordinal);
    public string HuellaInfra { get; set; } = "";
}

/* La configuración de HISTORIAN03 en un momento: tags e infraestructura. */
public sealed class Foto
{
    public Dictionary<string, FotoTag> Tags { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<(string tipo, int clave), FotoInfra> Infra { get; } = new();

    static string? Txt(DataRow r, string c) => r.Table.Columns.Contains(c) ? Canon.Texto(r[c]) : null;

    public static Foto Armar(IReadOnlyDictionary<string, DataTable> t)
    {
        var f = new Foto();
        foreach (var (plantilla, tipo, clave, campos) in CamposCatalogo.Infra)
            foreach (DataRow r in t[plantilla].Rows)
            {
                if (!int.TryParse(Txt(r, clave), NumberStyles.Integer, CultureInfo.InvariantCulture, out var k)) continue;
                var nombre = tipo switch
                {
                    "ioserver" => $"{Txt(r, "ApplicationName")} {Txt(r, "ComputerName")}",
                    "iodriver" => Txt(r, "ComputerName") ?? k.ToString(),
                    "topic" => Txt(r, "Name") ?? k.ToString(),
                    _ => Txt(r, "Unit") ?? k.ToString(),
                };
                var fi = new FotoInfra { Tipo = tipo, Clave = k, Nombre = nombre };
                foreach (DataColumn dc in r.Table.Columns) fi.Crudo[dc.ColumnName] = Canon.Texto(r[dc]);
                foreach (var c in campos) if (r.Table.Columns.Contains(c)) fi.Campos[c] = Txt(r, c);
                fi.HuellaInfra = Huella.De(fi.Campos);
                f.Infra[(tipo, k)] = fi;
            }
        // Atributos por tipo de tag (analógico, discreto, texto), por nombre.
        var extra = new Dictionary<string, Dictionary<string, string?>>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in new[] { "analogicos", "discretos", "textos" })
            foreach (DataRow r in t[p].Rows)
            {
                var n = Txt(r, "TagName"); if (n == null) continue;
                if (!extra.TryGetValue(n, out var d)) extra[n] = d = new(StringComparer.Ordinal);
                foreach (DataColumn dc in r.Table.Columns) if (dc.ColumnName != "TagName") d[dc.ColumnName] = Canon.Texto(r[dc]);
            }
        foreach (DataRow r in t["tags"].Rows)
        {
            var n = Txt(r, "TagName"); if (string.IsNullOrEmpty(n) || f.Tags.ContainsKey(n)) continue;
            var ft = new FotoTag { Nombre = n };
            foreach (DataColumn dc in r.Table.Columns) if (dc.ColumnName != "TagName") ft.Crudo[dc.ColumnName] = Canon.Texto(r[dc]);
            if (extra.TryGetValue(n, out var d)) foreach (var kv in d) ft.Crudo[kv.Key] = kv.Value;
            foreach (var kv in ft.Crudo) if (CamposCatalogo.Versionado(kv.Key)) ft.Campos[kv.Key] = kv.Value;
            ft.HuellaTag = Huella.De(ft.Campos);
            f.Tags[n] = ft;
        }
        return f;
    }

    public string Etiqueta(string tipo, string? clave) =>
        clave != null && int.TryParse(clave, out var k) && Infra.TryGetValue((tipo, k), out var x) ? x.Nombre : (clave == null ? "(sin " + tipo + ")" : tipo + " " + clave);
    /* Grupo de una alerta: el topic con su IOServer, p. ej. "CHDJ_U1_PLG · SIDIR 172.21.21.1". */
    public string Grupo(IReadOnlyDictionary<string, string?> campos)
    {
        campos.TryGetValue("TopicKey", out var tk); campos.TryGetValue("IOServerKey", out var sk);
        return $"{Etiqueta("topic", tk)} · {Etiqueta("ioserver", sk)}";
    }
}

/* Clasificación automática: aprende de lo ya decidido en las fichas (central/unidad/sistema) y lo aplica a los demás tags. */
public sealed class Clasificador
{
    sealed class Votos
    {
        readonly Dictionary<string, int> n = new(StringComparer.Ordinal); public int Total;
        public void Sumar(string v) { n[v] = n.GetValueOrDefault(v) + 1; Total++; }
        public (string valor, double parte, int total) Mejor() { var m = n.MaxBy(x => x.Value); return (m.Key, (double)m.Value / Total, Total); }
    }
    readonly Dictionary<string, Votos> porTopic = new(), sistemaTopic = new(), centralPrefijo = new(), unidadPrefijo = new(), sistemaPalabra = new();
    readonly HashSet<string> unidades;
    public Clasificador(IEnumerable<string> codigosUnidad) => unidades = new(codigosUnidad, StringComparer.OrdinalIgnoreCase);
    static Votos V(Dictionary<string, Votos> d, string k) => d.TryGetValue(k, out var v) ? v : d[k] = new Votos();
    public static string[] Palabras(string nombre) => Regex.Split(nombre.ToUpperInvariant(), @"[_\-\s.]+").Where(x => x.Length > 0).ToArray();

    public void Aprender(string nombre, string? topic, string central, string unidad, string sistema)
    {
        if (topic != null) { V(porTopic, topic).Sumar(central + "|" + unidad); V(sistemaTopic, topic).Sumar(sistema); }
        var p = Palabras(nombre);
        if (p.Length > 0) V(centralPrefijo, "1:" + p[0]).Sumar(central);
        if (p.Length > 1) { V(centralPrefijo, "2:" + p[0] + "_" + p[1]).Sumar(central); V(unidadPrefijo, p[0] + "_" + p[1]).Sumar(unidad); }
        foreach (var w in p.Skip(1).Distinct()) V(sistemaPalabra, w).Sumar(sistema);
    }

    public (string? central, string? unidad, string? sistema, string regla) Clasificar(string nombre, string? topic, string topicNombre)
    {
        string? c = null, u = null, s = null; var reglas = new List<string>();
        var p = Palabras(nombre);
        if (topic != null && porTopic.TryGetValue(topic, out var vt) && vt.Mejor() is var mt && mt.parte >= 0.8 && mt.total >= 3)
        {
            var cu = mt.valor.Split('|'); c = cu[0]; u = cu[1];
            reglas.Add($"central y unidad por el topic {topicNombre} ({mt.parte:P0} de {mt.total} fichas)");
        }
        if (c == null)
            foreach (var k in p.Length > 1 ? new[] { "2:" + p[0] + "_" + p[1], "1:" + p[0] } : p.Length > 0 ? new[] { "1:" + p[0] } : Array.Empty<string>())
                if (centralPrefijo.TryGetValue(k, out var vc) && vc.Mejor() is var mc && mc.parte >= 0.9 && mc.total >= 3)
                { c = mc.valor; reglas.Add($"central por el inicio {k[2..]} ({mc.parte:P0} de {mc.total} fichas)"); break; }
        if (u == null && p.Length > 1 && unidadPrefijo.TryGetValue(p[0] + "_" + p[1], out var vu) && vu.Mejor() is var mu && mu.parte >= 0.9 && mu.total >= 3)
        { u = mu.valor; reglas.Add($"unidad por el inicio {p[0]}_{p[1]} ({mu.parte:P0} de {mu.total} fichas)"); }
        if (u == null)
        {
            var w = p.Skip(1).FirstOrDefault(unidades.Contains);
            if (w == null && p.Length > 0 && Regex.Match(p[0], @"(U\d)$") is { Success: true } m) w = m.Groups[1].Value;
            if (w != null) { u = w.ToUpperInvariant(); reglas.Add($"unidad por la palabra {w}"); }
        }
        // Sistema: el topic si es muy claro; si no, la palabra del nombre más ligada a un sistema.
        if (topic != null && sistemaTopic.TryGetValue(topic, out var vs) && vs.Mejor() is var ms && ms.parte >= 0.9 && ms.total >= 5)
        { s = ms.valor; reglas.Add($"sistema por el topic {topicNombre} ({ms.parte:P0} de {ms.total} fichas)"); }
        else
        {
            var mejor = p.Skip(1).Distinct().Where(sistemaPalabra.ContainsKey).Select(w => (w, m: sistemaPalabra[w].Mejor()))
                .Where(x => x.m.parte >= 0.8 && x.m.total >= 5).OrderByDescending(x => x.m.parte).ThenByDescending(x => x.m.total).FirstOrDefault();
            if (mejor.w != null) { s = mejor.m.valor; reglas.Add($"sistema por la palabra {mejor.w} ({mejor.m.parte:P0} de {mejor.m.total} fichas)"); }
        }
        return (c, u, s, reglas.Count == 0 ? "sin datos suficientes para deducirla" : string.Join("; ", reglas));
    }
}

public sealed record ResultadoRevision(int Corrida, bool LineaBase, JsonObject Resumen, List<string> Alertas);

/* La revisión diaria de configuración. Solo una a la vez. */
public sealed class RevisionCatalogo
{
    public const string Tarea = "revision_configuracion";
    readonly string cs; readonly Gobernador gob;
    public ILogger? Log { get; set; }
    /* 11-12-2026: al terminar bien, copia enseguida los tags a los gestores de verificación (ActualizacionTags). */
    public Func<ResultadoRevision, Task>? AlTerminarOk { get; set; }   // 30-12-2026: recibe la lectura (para guardar lo copiado en su resumen)
    readonly SemaphoreSlim una = new(1, 1);
    public RevisionCatalogo(string conexionGestor, Gobernador g, ILogger? l) { cs = conexionGestor; gob = g; Log = l; }
    public bool EnCurso => una.CurrentCount == 0;

    /* ---- Estado en memoria de cada TG- ---- */
    sealed class Version { public long Id; public string Nombre = ""; public string Huella = ""; public SortedDictionary<string, string?> Campos = new(StringComparer.Ordinal); }
    sealed class Entrada
    {
        public int Num; public string? Tid, Col, Doc;
        public string? Nombre; public string Estado = "nuevo"; public bool Sistema; public string Origen = "historian";
        public DateTime? Alta, Baja; public int? WwTagKey; public Guid? TagId; public int? FusionadoEn; public string? Nota;
        public bool Existe, Cambio, NuevoNum;
        public Version? Abierta;
        public string? FichaTag; public string[]? FichaRuta;
        public FotoTag? Foto;   // la foto de hoy, si el tag está en el Historian
    }
    sealed record VersionNueva(Entrada E, DateTime Desde, DateTime? Hasta, string Origen, string Nombre, SortedDictionary<string, string?> Campos, string? Cambios);
    sealed record InfraNueva(string Tipo, int Clave, string Nombre, SortedDictionary<string, string?> Campos, string Huella, string? Cambios);
    sealed class Alertas
    {
        public readonly Dictionary<(string tipo, string grupo), List<(Entrada? e, JsonObject item)>> Grupos = new();
        public void Sumar(string tipo, string grupo, Entrada? e, JsonObject item)
        { if (!Grupos.TryGetValue((tipo, grupo), out var l)) Grupos[(tipo, grupo)] = l = new(); l.Add((e, item)); }
    }

    DateTime? FechaHistorian(string? s) => gob.Utc(s);   // DateCreated viene en hora local del Historian
    static int? Entero(string? s) => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;
    static Guid? Gid(string? s) => Guid.TryParse(s, out var g) ? g : null;
    static string? Campo(IReadOnlyDictionary<string, string?> c, string k) => c.TryGetValue(k, out var v) ? v : null;

    public DateTime? UltimoOk()
    {
        using var c = Abrir(); using var k = new SqlCommand("SELECT ultimo_ok FROM operacion.tarea WHERE nombre = @n", c);
        k.Parameters.Add("@n", SqlDbType.VarChar, 40).Value = Tarea; return k.ExecuteScalar() as DateTime?;
    }
    SqlConnection Abrir() { var c = new SqlConnection(cs); c.Open(); return c; }

    /* ¿Responde HISTORIAN03? Solo abre un socket al puerto 1433 (no es una consulta). */
    public static async Task<bool> Responde(HistorianCfg cfg, Gobernador g, CancellationToken ct)
    {
        if (g.Simulado) return true;
        try
        {
            using var tcp = new TcpClient();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); cts.CancelAfter(TimeSpan.FromSeconds(5));
            await tcp.ConnectAsync(cfg.Servidor, 1433, cts.Token); return true;
        }
        catch { return false; }
    }

    public async Task<ResultadoRevision> Ejecutar(string por, CancellationToken ct)
    {
        if (!await una.WaitAsync(0, ct)) throw new InvalidOperationException("Ya hay una revisión en curso.");
        ResultadoRevision r;
        try { r = await EjecutarUna(por, ct); }
        finally { una.Release(); }
        if (AlTerminarOk is { } f)
            try { await f(r); } catch (Exception e) { Log?.LogWarning("Copia a los gestores tras la revisión: {m}", e.Message); }
        return r;
    }

    async Task<ResultadoRevision> EjecutarUna(string por, CancellationToken ct)
    {
        var inicio = DateTime.UtcNow; int corrida;
        using (var c = Abrir())
        {
            using (var k = new SqlCommand(@"INSERT INTO ingesta.corrida (tarea, inicio, resultado, origen, por) OUTPUT INSERTED.id VALUES (@t, @i, 'en_curso', @o, @p);
                UPDATE operacion.tarea SET ultimo_inicio = @i, resultado = 'en_curso', mensaje = NULL WHERE nombre = @t;
                IF @@ROWCOUNT = 0 INSERT INTO operacion.tarea (nombre, ultimo_inicio, resultado) VALUES (@t, @i, 'en_curso');", c))
            {
                k.Parameters.Add("@t", SqlDbType.VarChar, 40).Value = Tarea; k.Parameters.Add("@i", SqlDbType.DateTime2).Value = inicio;
                k.Parameters.Add("@o", SqlDbType.NVarChar, 400).Value = gob.Origen; k.Parameters.Add("@p", SqlDbType.NVarChar, 200).Value = por;
                corrida = (int)k.ExecuteScalar()!;
            }
        }
        try
        {
            // 1. Foto de la configuración: 8 consultas livianas, de a una, con pausa entre ellas.
            var tablas = new Dictionary<string, DataTable>();
            foreach (var p in Plantillas.Foto)
            {
                tablas[p] = await gob.Consultar(p, "revisión diaria", $"corrida {corrida}", ct);
                await Task.Delay(gob.Simulado ? 0 : gob.Lento ? 10_000 : 1_000, ct);
            }
            var foto = Foto.Armar(tablas);
            int vigentesAntes;
            using (var c = Abrir()) using (var k = new SqlCommand("SELECT COUNT(*) FROM catalogo.tag_historian WHERE estado = 'vigente'", c)) vigentesAntes = (int)k.ExecuteScalar()!;
            if (vigentesAntes > 100 && foto.Tags.Count < vigentesAntes / 2)
                throw new InvalidOperationException($"La foto trae {foto.Tags.Count} tags y el catálogo tiene {vigentesAntes} vigentes: se descarta por incompleta (no se registran bajas).");
            GuardarFoto(corrida, foto);

            // 2. Estado del catálogo y comparación.
            var est = LeerCatalogo();
            var lineaBase = !est.Any(e => e.Existe);
            DataTable? historia = lineaBase ? await gob.Consultar("historia_tags", "línea base: historia previa", $"corrida {corrida}", ct) : null;
            var r = Comparar(foto, est, lineaBase, historia, inicio, corrida);

            // 3. Escritura (TG- nuevos, versiones, clasificación y alertas) en una sola transacción.
            var alertas = Aplicar(r, corrida, inicio, foto);
            r.Resumen["alertas"] = alertas.Count;
            var fin = DateTime.UtcNow;
            using (var c = Abrir())
            using (var k = new SqlCommand(@"UPDATE ingesta.corrida SET fin = @f, resultado = 'ok', linea_base = @lb, resumen = @r WHERE id = @id;
                UPDATE operacion.tarea SET ultimo_fin = @f, ultimo_ok = @f, resultado = 'ok', mensaje = @m WHERE nombre = @t;
                DELETE FROM ingesta.foto WHERE corrida IN (SELECT id FROM ingesta.corrida WHERE inicio < DATEADD(day, -90, SYSUTCDATETIME()));
                DELETE FROM operacion.consulta WHERE inicio < DATEADD(year, -1, SYSUTCDATETIME());", c))
            {
                k.Parameters.Add("@f", SqlDbType.DateTime2).Value = fin; k.Parameters.Add("@lb", SqlDbType.Bit).Value = lineaBase;
                k.Parameters.Add("@r", SqlDbType.NVarChar, -1).Value = r.Resumen.ToJsonString(); k.Parameters.Add("@id", SqlDbType.Int).Value = corrida;
                k.Parameters.Add("@m", SqlDbType.NVarChar, 2000).Value = Texto(r.Resumen, lineaBase); k.Parameters.Add("@t", SqlDbType.VarChar, 40).Value = Tarea;
                k.ExecuteNonQuery();
            }
            Log?.LogInformation("Revisión de configuración {c}: {m}", corrida, Texto(r.Resumen, lineaBase));
            return new ResultadoRevision(corrida, lineaBase, r.Resumen, alertas);
        }
        catch (Exception e)
        {
            try
            {
                using var c = Abrir();
                using var k = new SqlCommand(@"UPDATE ingesta.corrida SET fin = SYSUTCDATETIME(), resultado = 'error', mensaje = @m WHERE id = @id;
                    UPDATE operacion.tarea SET ultimo_fin = SYSUTCDATETIME(), resultado = 'error', mensaje = @m WHERE nombre = @t;", c);
                k.Parameters.Add("@m", SqlDbType.NVarChar, 2000).Value = e.Message.Length > 2000 ? e.Message[..2000] : e.Message;
                k.Parameters.Add("@id", SqlDbType.Int).Value = corrida; k.Parameters.Add("@t", SqlDbType.VarChar, 40).Value = Tarea;
                k.ExecuteNonQuery();
            }
            catch { }
            Log?.LogWarning("Revisión de configuración {c} falló: {m}", corrida, e.Message);
            throw;
        }
    }

    public static string Texto(JsonObject r, bool lineaBase)
    {
        int N(string k) => r[k]?.GetValue<int>() ?? 0;
        return lineaBase
            ? $"Línea base: {N("tagsFoto")} tags en el Historian; {N("enlazadosFicha")} enlazados con su ficha, {N("nuevos")} nuevos sin ficha, {N("noEncontrados")} fichas sin tag, {N("duplicados")} fichas duplicadas; historia previa: {N("versionesPrevias")} versiones y {N("bajasPrevias")} tags eliminados antes."
            : $"{N("tagsFoto")} tags; {N("nuevos")} altas, {N("bajas")} bajas, {N("renombres")} renombres, {N("posiblesRenombres")} posibles renombres, {N("conCambios")} con cambios, {N("infraCambios")} cambios de topics/IOServers; {N("alertas")} alertas.";
    }

    void GuardarFoto(int corrida, Foto f)
    {
        var dt = new DataTable();
        dt.Columns.Add("corrida", typeof(int)); dt.Columns.Add("tipo"); dt.Columns.Add("clave"); dt.Columns.Add("huella"); dt.Columns.Add("datos");
        foreach (var x in f.Infra.Values) dt.Rows.Add(corrida, x.Tipo, x.Clave.ToString(CultureInfo.InvariantCulture), x.HuellaInfra, Huella.Json(x.Crudo));
        foreach (var x in f.Tags.Values) dt.Rows.Add(corrida, "tag", x.Nombre, x.HuellaTag, Huella.Json(x.Crudo));
        using var c = Abrir();
        using var bc = new SqlBulkCopy(c) { DestinationTableName = "ingesta.foto", BulkCopyTimeout = 600 };
        foreach (DataColumn col in dt.Columns) bc.ColumnMappings.Add(col.ColumnName, col.ColumnName);
        bc.WriteToServer(dt);
    }

    List<Entrada> LeerCatalogo()
    {
        var l = new List<Entrada>(); var porNum = new Dictionary<int, Entrada>();
        using var c = Abrir(); using var t = c.BeginTransaction(IsolationLevel.Snapshot);
        using (var k = new SqlCommand(@"SELECT g.num, g.tid, g.col, g.doc, h.nombre, h.estado, h.sistema, h.origen, h.alta, h.baja, h.ww_tag_key, h.tag_id, h.fusionado_en, h.nota,
                CASE WHEN h.num IS NULL THEN 0 ELSE 1 END, d.data
            FROM catalogo.tag g LEFT JOIN catalogo.tag_historian h ON h.num = g.num LEFT JOIN gestion.docs d ON d.col = g.col AND d.id = g.doc ORDER BY g.num", c, t) { CommandTimeout = 120 })
        using (var rd = k.ExecuteReader())
            while (rd.Read())
            {
                string? S(int i) => rd.IsDBNull(i) ? null : rd.GetString(i);
                var e = new Entrada
                {
                    Num = rd.GetInt32(0), Tid = rd.GetString(1), Col = S(2), Doc = S(3), Nombre = S(4), Estado = S(5) ?? "nuevo",
                    Sistema = !rd.IsDBNull(6) && rd.GetBoolean(6), Origen = S(7) ?? "ficha",
                    Alta = rd.IsDBNull(8) ? null : rd.GetDateTime(8), Baja = rd.IsDBNull(9) ? null : rd.GetDateTime(9),
                    WwTagKey = rd.IsDBNull(10) ? null : rd.GetInt32(10), TagId = rd.IsDBNull(11) ? null : rd.GetGuid(11),
                    FusionadoEn = rd.IsDBNull(12) ? null : rd.GetInt32(12), Nota = S(13), Existe = rd.GetInt32(14) == 1,
                };
                if (S(15) is { } data && JsonNode.Parse(data) is JsonObject o)
                {
                    e.FichaTag = o["tag"] is JsonValue tv && tv.TryGetValue<string>(out var tg) ? tg : null;
                    e.FichaRuta = (o["path"] as JsonArray)?.Select(x => x is JsonValue v && v.TryGetValue<string>(out var s) ? s : "").ToArray();
                }
                l.Add(e); porNum[e.Num] = e;
            }
        using (var k = new SqlCommand("SELECT id, num, nombre, huella, atributos FROM catalogo.tag_version WHERE hasta IS NULL", c, t) { CommandTimeout = 120 })
        using (var rd = k.ExecuteReader())
            while (rd.Read())
                if (porNum.TryGetValue(rd.GetInt32(1), out var e))
                    e.Abierta = new Version
                    {
                        Id = rd.GetInt64(0), Nombre = rd.GetString(2), Huella = rd.GetString(3),
                        Campos = new SortedDictionary<string, string?>(JsonSerializer.Deserialize<Dictionary<string, string?>>(rd.GetString(4))!, StringComparer.Ordinal),
                    };
        t.Commit();
        return l;
    }

    sealed class Comparacion
    {
        public readonly List<Entrada> Nuevas = new();         // necesitan TG- nuevo (en este orden)
        public readonly List<(long id, DateTime hasta)> Cerrar = new();
        public readonly List<VersionNueva> Versiones = new();
        public readonly List<(long id, DateTime hasta)> CerrarInfra = new();
        public readonly List<InfraNueva> Infra = new();
        public readonly Alertas Alertas = new();
        public readonly JsonObject Resumen = new();
        public readonly List<Entrada> Todas = new();
    }

    Comparacion Comparar(Foto foto, List<Entrada> est, bool lineaBase, DataTable? historia, DateTime ahora, int corrida)
    {
        var r = new Comparacion(); r.Todas.AddRange(est);
        int nuevos = 0, bajas = 0, renombres = 0, posibles = 0, conCambios = 0, enlazados = 0, reaparecidos = 0;
        void Sumar(string tipo, string grupo, Entrada? e, JsonObject item, bool sistema) { if (!lineaBase && !sistema) r.Alertas.Sumar(tipo, grupo, e, item); }
        DateTime DesdeFoto(FotoTag ft) => lineaBase ? FechaHistorian(ft.Campo("DateCreated")) ?? ahora : ahora;

        void AbrirVersion(Entrada e, FotoTag ft, string? cambios)
            => r.Versiones.Add(new VersionNueva(e, DesdeFoto(ft), null, "revision", ft.Nombre, ft.Campos, cambios));
        void Vincular(Entrada e, FotoTag ft)
        {
            e.Foto = ft; e.Nombre = ft.Nombre; e.Sistema = ft.EsSistema; e.Cambio = true;
            e.WwTagKey = Entero(ft.Campo("wwTagKey")); e.TagId = Gid(ft.Campo("TagId"));
        }
        JsonObject Item(Entrada e, string? nombre = null) => new() { ["tid"] = e.Tid, ["nombre"] = nombre ?? e.Nombre };

        // a) Tags vigentes que siguen en el Historian con el mismo nombre: ¿cambió algo?
        var vigentes = est.Where(e => e.Estado == "vigente" && e.Nombre != null).GroupBy(e => e.Nombre!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var faltan = new HashSet<Entrada>(vigentes.Values);
        var sinCatalogo = new List<FotoTag>();
        foreach (var ft in foto.Tags.Values.OrderBy(x => x.Nombre, StringComparer.Ordinal))
        {
            if (!vigentes.TryGetValue(ft.Nombre, out var e)) { sinCatalogo.Add(ft); continue; }
            faltan.Remove(e); e.Foto = ft;
            if (e.WwTagKey != Entero(ft.Campo("wwTagKey")) || e.TagId != Gid(ft.Campo("TagId")) || e.Nombre != ft.Nombre) { e.WwTagKey = Entero(ft.Campo("wwTagKey")); e.TagId = Gid(ft.Campo("TagId")); e.Cambio = true; }
            var antes = e.Abierta;
            if (antes != null && antes.Huella == ft.HuellaTag && antes.Nombre == ft.Nombre) continue;
            var dif = antes == null ? new List<(string campo, string? antes, string? despues)>() : Diferencias(antes.Campos, ft.Campos);
            if (antes != null && antes.Nombre != ft.Nombre) dif.Insert(0, ("nombre", antes.Nombre, ft.Nombre));
            if (antes != null) r.Cerrar.Add((antes.Id, ahora));
            e.Nombre = ft.Nombre;
            AbrirVersion(e, ft, dif.Count == 0 ? null : CambiosJson(dif));
            if (antes == null) continue;
            conCambios++;
            foreach (var cat in dif.Select(d => CamposCatalogo.Categoria(d.campo)).Distinct().Where(x => x != "identidad"))
            {
                var item = Item(e); item["cambios"] = CambiosNodo(dif.Where(d => CamposCatalogo.Categoria(d.campo) == cat));
                Sumar(cat, foto.Grupo(ft.Campos), e, item, ft.EsSistema);
            }
        }

        // b) Fichas que todavía no están enlazadas con su tag del Historian (todas, en la línea base): por nombre exacto y luego por esqueleto.
        var libres = new Dictionary<string, FotoTag>(StringComparer.OrdinalIgnoreCase); foreach (var ft in sinCatalogo) libres[ft.Nombre] = ft;
        Dictionary<string, List<FotoTag>> IndiceEsqueleto() => libres.Values.GroupBy(x => Huella.Esqueleto(x.Nombre)).ToDictionary(g => g.Key, g => g.ToList());
        FotoTag? Buscar(string nombre, Dictionary<string, List<FotoTag>> esq)
            => libres.TryGetValue(nombre, out var x) ? x : esq.TryGetValue(Huella.Esqueleto(nombre), out var l) && l.Count == 1 && libres.ContainsKey(l[0].Nombre) ? l[0] : null;
        var pendientes = est.Where(e => !e.Existe && e.Col != null && e.FichaTag != null).OrderBy(e => e.Num).ToList();
        var esq = IndiceEsqueleto();
        foreach (var e in pendientes.ToList())
        {
            var ft = Buscar(e.FichaTag!, esq); if (ft == null) continue;
            libres.Remove(ft.Nombre); pendientes.Remove(e);
            Vincular(e, ft); e.Estado = "vigente"; e.Origen = "ficha"; e.Alta = DesdeFoto(ft); enlazados++;
            AbrirVersion(e, ft, null);
            Sumar("alta", foto.Grupo(ft.Campos), e, Item(e), ft.EsSistema);
        }

        // c) Renombres: un tag que desapareció y otro que apareció con la misma clave interna o la misma dirección.
        if (!lineaBase && faltan.Count > 0 && libres.Count > 0)
        {
            void Renombrar(Entrada e, FotoTag ft, string como)
            {
                libres.Remove(ft.Nombre); faltan.Remove(e);
                var antes = e.Abierta!; var nombreAntes = e.Nombre!;
                var dif = Diferencias(antes.Campos, ft.Campos); dif.Insert(0, ("nombre", nombreAntes, ft.Nombre));
                r.Cerrar.Add((antes.Id, ahora)); Vincular(e, ft);
                AbrirVersion(e, ft, CambiosJson(dif)); renombres++;
                var item = Item(e, ft.Nombre); item["antes"] = nombreAntes; item["como"] = como; item["cambios"] = CambiosNodo(dif.Skip(1));
                Sumar("renombre", foto.Grupo(ft.Campos), e, item, ft.EsSistema && e.Sistema);
            }
            foreach (var (campo, como) in new[] { ("TagId", "misma clave TagId"), ("wwTagKey", "misma clave wwTagKey") })
                foreach (var e in faltan.ToList())
                {
                    var clave = e.Abierta == null ? null : Campo(e.Abierta.Campos, campo); if (clave == null) continue;
                    var ft = libres.Values.FirstOrDefault(x => x.Campo(campo) == clave);
                    if (ft != null) Renombrar(e, ft, como);
                }
            var bajasDir = faltan.Where(e => e.Abierta != null).GroupBy(e => FotoTag.DireccionDe(e.Abierta!.Campos)).Where(g => g.Key != null).ToDictionary(g => g.Key!, g => g.ToList());
            var altasDir = libres.Values.GroupBy(x => FotoTag.DireccionDe(x.Campos)).Where(g => g.Key != null).ToDictionary(g => g.Key!, g => g.ToList());
            foreach (var (dir, bs) in bajasDir)
            {
                if (!altasDir.TryGetValue(dir, out var als)) continue;
                if (bs.Count == 1 && als.Count == 1) { Renombrar(bs[0], als[0], "misma dirección (IOServer + topic + ItemName)"); continue; }
                posibles++;   // la dirección no identifica a un solo tag: lo decide una persona
                var item = new JsonObject
                {
                    ["direccion"] = als[0].Campo("ItemName"),
                    ["desaparecen"] = new JsonArray(bs.Select(b => (JsonNode)new JsonObject { ["tid"] = b.Tid, ["nombre"] = b.Nombre }).ToArray()),
                    ["aparecen"] = new JsonArray(als.Select(a => (JsonNode)new JsonObject { ["nombre"] = a.Nombre }).ToArray()),
                };
                Sumar("posible_renombre", foto.Grupo(als[0].Campos), null, item, false);
            }
        }

        // d) Tags que reaparecen (estaban de baja o eran fichas sin tag) y tags nuevos.
        var dormidos = est.Where(e => e.Existe && (e.Estado == "baja" || e.Estado == "no_encontrado") && e.Nombre != null).ToList();
        var dormidosNombre = dormidos.GroupBy(e => e.Nombre!, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.OrderBy(x => x.Num).First(), StringComparer.OrdinalIgnoreCase);
        var dormidosEsq = dormidos.GroupBy(e => Huella.Esqueleto(e.Nombre!)).ToDictionary(g => g.Key, g => g.ToList());
        foreach (var ft in libres.Values.OrderBy(x => x.Nombre, StringComparer.Ordinal).ToList())
        {
            var e = dormidosNombre.GetValueOrDefault(ft.Nombre) ?? (dormidosEsq.TryGetValue(Huella.Esqueleto(ft.Nombre), out var l) && l.Count == 1 ? l[0] : null);
            var item = new JsonObject();
            if (e != null && e.Estado != "vigente")
            {
                if (e.Abierta != null) r.Cerrar.Add((e.Abierta.Id, ahora));
                var nota = e.Estado == "baja" ? "reaparece (estaba de baja)" : "aparece el tag de la ficha";
                Vincular(e, ft); e.Estado = "vigente"; e.Baja = null; e.Alta = DesdeFoto(ft); e.Nota = nota; reaparecidos++;
                AbrirVersion(e, ft, null); item = Item(e); item["nota"] = nota;
                dormidosNombre.Remove(ft.Nombre);
            }
            else
            {
                e = new Entrada { NuevoNum = true, Estado = "vigente", Origen = "historian", Alta = DesdeFoto(ft) };
                Vincular(e, ft); r.Nuevas.Add(e); r.Todas.Add(e); nuevos++;
                AbrirVersion(e, ft, null); item = Item(e);
            }
            item["descripcion"] = ft.Campo("Description");
            Sumar("alta", foto.Grupo(ft.Campos), e, item, ft.EsSistema);
        }

        // e) Bajas: vigentes que ya no están en el Historian.
        foreach (var e in faltan.OrderBy(x => x.Num))
        {
            if (e.Abierta != null) r.Cerrar.Add((e.Abierta.Id, ahora));
            e.Estado = "baja"; e.Baja = ahora; e.Cambio = true; bajas++;
            var item = Item(e); item["descripcion"] = e.Abierta == null ? null : Campo(e.Abierta.Campos, "Description");
            Sumar("baja", e.Abierta == null ? "(sin topic)" : foto.Grupo(e.Abierta.Campos), e, item, e.Sistema);
        }

        // f) Historia previa (solo línea base): las versiones que guarda el Historian en TagHistory, incluidos los tags ya eliminados.
        int versionesPrevias = 0, bajasPrevias = 0;
        if (historia != null)
        {
            var porNombre = r.Todas.Where(e => e.Estado == "vigente" && e.Nombre != null).GroupBy(e => e.Nombre!, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            var fichasSinTag = pendientes.Where(e => e.Estado != "vigente").ToList();
            var fichasNombre = fichasSinTag.GroupBy(e => e.FichaTag!, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            var fichasEsq = fichasSinTag.GroupBy(e => Huella.Esqueleto(e.FichaTag!)).ToDictionary(g => g.Key, g => g.ToList());
            var filas = historia.Rows.Cast<DataRow>().Select(row =>
            {
                var d = new SortedDictionary<string, string?>(StringComparer.Ordinal);
                foreach (DataColumn dc in row.Table.Columns) if (dc.ColumnName != "TagName" && CamposCatalogo.Versionado(dc.ColumnName)) d[dc.ColumnName] = Canon.Texto(row[dc]);
                return (nombre: Canon.Texto(row["TagName"]) ?? "", campos: d, fecha: FechaHistorian(Canon.Texto(row["DateCreated"])) ?? DateTime.UnixEpoch);
            }).Where(x => x.nombre != "");
            foreach (var g in filas.GroupBy(x => x.nombre, StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                var versiones = g.OrderBy(x => x.fecha).ThenBy(x => Campo(x.campos, "TagId"), StringComparer.Ordinal).ToList();
                if (porNombre.TryGetValue(g.Key, out var e))
                {
                    var actual = Campo(e.Foto!.Campos, "TagId");
                    var previas = versiones.Where(v => !string.Equals(Campo(v.campos, "TagId"), actual, StringComparison.OrdinalIgnoreCase)).ToList();
                    var desdeActual = DesdeFoto(e.Foto!);
                    for (var i = 0; i < previas.Count; i++)
                    {
                        var hasta = i + 1 < previas.Count ? previas[i + 1].fecha : desdeActual;
                        r.Versiones.Add(new VersionNueva(e, previas[i].fecha, hasta < previas[i].fecha ? previas[i].fecha : hasta, "taghistory", previas[i].nombre, previas[i].campos, null));
                        versionesPrevias++;
                    }
                    continue;
                }
                // Nombre que ya no está en el Historian: tag eliminado antes de la línea base (fecha de baja desconocida).
                var f = fichasNombre.GetValueOrDefault(g.Key) ?? (fichasEsq.TryGetValue(Huella.Esqueleto(g.Key), out var l) && l.Count == 1 && l[0].Estado != "baja" ? l[0] : null);
                if (f != null) { fichasNombre.Remove(f.FichaTag!); pendientes.Remove(f); }
                var ent = f ?? new Entrada { NuevoNum = true, Origen = "taghistory" };
                ent.Nombre = versiones[^1].nombre; ent.Estado = "baja"; ent.Baja = null; ent.Cambio = true; ent.Alta = versiones[0].fecha;
                ent.Sistema = ent.Nombre.StartsWith("Sys", StringComparison.OrdinalIgnoreCase);
                ent.TagId = Gid(Campo(versiones[^1].campos, "TagId")); ent.Nota = "eliminado antes de la línea base (fecha desconocida)";
                if (f == null) { r.Nuevas.Add(ent); r.Todas.Add(ent); }
                for (var i = 0; i < versiones.Count; i++)
                    r.Versiones.Add(new VersionNueva(ent, versiones[i].fecha, i + 1 < versiones.Count ? versiones[i + 1].fecha : null, "taghistory", versiones[i].nombre, versiones[i].campos, null));
                versionesPrevias += versiones.Count; bajasPrevias++;
            }
        }

        // g) Fichas que siguen sin tag en el Historian. Si el tag existe pero ya lo tiene otra ficha (p. ej. una solicitud
        //    de cambio o una asignación guardada en otra colección p3_), la ficha queda como "duplicado" y no como perdida.
        int noEncontrados = 0, duplicados = 0;
        var vigentesFinal = r.Todas.Where(x => x.Estado == "vigente" && x.Nombre != null).ToList();
        var dueñoNombre = vigentesFinal.GroupBy(x => x.Nombre!, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.OrderBy(x => x.Num).First(), StringComparer.OrdinalIgnoreCase);
        var dueñoEsq = vigentesFinal.GroupBy(x => Huella.Esqueleto(x.Nombre!)).ToDictionary(g => g.Key, g => g.ToList());
        foreach (var e in pendientes.Where(e => e.Estado != "vigente" && e.Estado != "baja"))
        {
            e.Nombre = e.FichaTag; e.Origen = "ficha"; e.Cambio = true;
            var dueño = dueñoNombre.GetValueOrDefault(e.FichaTag!) ?? (dueñoEsq.TryGetValue(Huella.Esqueleto(e.FichaTag!), out var l) && l.Count == 1 ? l[0] : null);
            if (dueño != null) { e.Estado = "duplicado"; e.Nota = $"el tag del Historian ya está enlazado con {dueño.Tid ?? "otro TG-"} ({dueño.Col ?? "sin ficha"})"; duplicados++; }
            else { e.Estado = "no_encontrado"; noEncontrados++; }
        }
        noEncontrados += est.Count(e => e.Existe && e.Estado == "no_encontrado");
        r.Resumen["duplicados"] = duplicados;

        // h) Topics, IOServers, nodos IDAS y unidades.
        int infraCambios = 0;
        var abiertas = LeerInfraAbierta();
        foreach (var x in foto.Infra.Values)
        {
            var afectados = x.Tipo is "topic" or "ioserver" ? foto.Tags.Values.Count(t => t.Campo(x.Tipo == "topic" ? "TopicKey" : "IOServerKey") == x.Clave.ToString(CultureInfo.InvariantCulture)) : 0;
            var tipoAlerta = x.Tipo == "unidad" ? "configuracion" : "adquisicion";
            var nombreTipo = x.Tipo switch { "topic" => "Topic", "ioserver" => "IOServer", "iodriver" => "Nodo IDAS", _ => "Unidad" };
            var conTags = afectados > 0 ? $" ({afectados} tags)" : "";
            if (!abiertas.Remove((x.Tipo, x.Clave), out var a))
            {
                r.Infra.Add(new InfraNueva(x.Tipo, x.Clave, x.Nombre, x.Campos, x.HuellaInfra, null));
                if (!lineaBase) { infraCambios++; Sumar(tipoAlerta, $"{nombreTipo} {x.Nombre}", null, new JsonObject { ["nota"] = "nuevo" + conTags, ["tags"] = afectados }, false); }
                continue;
            }
            if (a.huella == x.HuellaInfra && a.nombre == x.Nombre) continue;
            var dif = Diferencias(a.campos, x.Campos);
            r.CerrarInfra.Add((a.id, ahora)); r.Infra.Add(new InfraNueva(x.Tipo, x.Clave, x.Nombre, x.Campos, x.HuellaInfra, CambiosJson(dif))); infraCambios++;
            Sumar(tipoAlerta, $"{nombreTipo} {x.Nombre}", null, new JsonObject
            { ["nota"] = "modificado: " + string.Join(", ", dif.Select(d => d.campo)) + conTags, ["tags"] = afectados, ["cambios"] = CambiosNodo(dif) }, false);
        }
        foreach (var ((tipo, clave), a) in abiertas)
        {
            r.CerrarInfra.Add((a.id, ahora)); infraCambios++;
            var nombreTipo = tipo switch { "topic" => "Topic", "ioserver" => "IOServer", "iodriver" => "Nodo IDAS", _ => "Unidad" };
            Sumar(tipo == "unidad" ? "configuracion" : "adquisicion", $"{nombreTipo} {a.nombre}", null, new JsonObject { ["nota"] = "eliminado" }, false);
        }

        r.Resumen["lineaBase"] = lineaBase; r.Resumen["tagsFoto"] = foto.Tags.Count; r.Resumen["sistema"] = foto.Tags.Values.Count(t => t.EsSistema);
        r.Resumen["enlazadosFicha"] = enlazados; r.Resumen["nuevos"] = nuevos; r.Resumen["reaparecidos"] = reaparecidos; r.Resumen["bajas"] = bajas;
        r.Resumen["renombres"] = renombres; r.Resumen["posiblesRenombres"] = posibles; r.Resumen["conCambios"] = conCambios;
        r.Resumen["infraCambios"] = infraCambios; r.Resumen["noEncontrados"] = noEncontrados;
        r.Resumen["versionesPrevias"] = versionesPrevias; r.Resumen["bajasPrevias"] = bajasPrevias;
        return r;
    }

    Dictionary<(string tipo, int clave), (long id, string nombre, string huella, SortedDictionary<string, string?> campos)> LeerInfraAbierta()
    {
        var d = new Dictionary<(string, int), (long, string, string, SortedDictionary<string, string?>)>();
        using var c = Abrir(); using var k = new SqlCommand("SELECT id, tipo, clave, nombre, huella, atributos FROM catalogo.infra_version WHERE hasta IS NULL", c);
        using var rd = k.ExecuteReader();
        while (rd.Read())
            d[(rd.GetString(1), rd.GetInt32(2))] = (rd.GetInt64(0), rd.GetString(3), rd.GetString(4),
                new SortedDictionary<string, string?>(JsonSerializer.Deserialize<Dictionary<string, string?>>(rd.GetString(5))!, StringComparer.Ordinal));
        return d;
    }

    static List<(string campo, string? antes, string? despues)> Diferencias(IReadOnlyDictionary<string, string?> a, IReadOnlyDictionary<string, string?> b)
        => a.Keys.Union(b.Keys).OrderBy(x => x, StringComparer.Ordinal)
            .Select(k => (k, a.TryGetValue(k, out var x) ? x : null, b.TryGetValue(k, out var y) ? y : null)).Where(t => t.Item2 != t.Item3).ToList();
    static JsonArray CambiosNodo(IEnumerable<(string campo, string? antes, string? despues)> d)
        => new(d.Select(x => (JsonNode)new JsonObject { ["campo"] = x.campo, ["antes"] = x.antes, ["despues"] = x.despues }).ToArray());
    static string CambiosJson(IEnumerable<(string campo, string? antes, string? despues)> d) => CambiosNodo(d).ToJsonString();

    /* ---- Clasificación ---- */
    sealed record Clas(int Num, string? Central, string? Unidad, string? Sistema, string Origen, string Regla);

    /* Se calcula al escribir, cuando todos los TG- ya tienen número. */
    List<Clas> CalcularClasificacion(Foto foto, IEnumerable<Entrada> todas, HashSet<int> manuales, List<string> codigosUnidad)
    {
        var cl = new Clasificador(codigosUnidad);
        string? Topic(Entrada e) => e.Foto?.Campo("TopicKey") ?? (e.Abierta == null ? null : Campo(e.Abierta.Campos, "TopicKey"));
        bool RutaOk(Entrada e) => e.FichaRuta is { Length: >= 3 } rr && rr[0] != "" && rr[1] != "" && rr[2] != "";
        foreach (var e in todas.Where(e => RutaOk(e) && e.Nombre != null))
            cl.Aprender(e.Nombre!, Topic(e), e.FichaRuta![0], e.FichaRuta[1], e.FichaRuta[2]);
        var r = new List<Clas>();
        foreach (var e in todas)
        {
            if (e.Num == 0 || e.Estado == "fusionado" || manuales.Contains(e.Num)) continue;
            if (RutaOk(e)) { r.Add(new Clas(e.Num, e.FichaRuta![0], e.FichaRuta[1], e.FichaRuta[2], "ficha", "decidida en la ficha del tag")); continue; }
            var nombre = e.Nombre ?? e.FichaTag; if (nombre == null) continue;
            if (e.Sistema || nombre.StartsWith("Sys", StringComparison.OrdinalIgnoreCase)) { r.Add(new Clas(e.Num, null, null, null, "sistema", "tag de sistema del Historian")); continue; }
            var t = Topic(e); var (c, u, s, regla) = cl.Clasificar(nombre, t, foto.Etiqueta("topic", t));
            r.Add(new Clas(e.Num, c, u, s, "auto", regla));
        }
        return r;
    }

    /* ---- Escritura: todo en una transacción ---- */
    List<string> Aplicar(Comparacion r, int corrida, DateTime ahora, Foto foto)
    {
        using var c = Abrir(); using var t = c.BeginTransaction();
        SqlCommand K(string sql) => new(sql, c, t) { CommandTimeout = 300 };
        void Masivo(string tabla, DataTable dt, SqlBulkCopyOptions o = SqlBulkCopyOptions.Default)
        {
            if (dt.Rows.Count == 0) return;
            using var bc = new SqlBulkCopy(c, o | SqlBulkCopyOptions.CheckConstraints, t) { DestinationTableName = tabla, BulkCopyTimeout = 600, BatchSize = 5000 };
            foreach (DataColumn col in dt.Columns) bc.ColumnMappings.Add(col.ColumnName, col.ColumnName);
            bc.WriteToServer(dt);
        }

        // 1. TG- nuevos (mismo contador que las fichas; nunca se reutiliza un número).
        if (r.Nuevas.Count > 0)
        {
            int n; using (var k = K("SELECT ISNULL(MAX(num),0) FROM catalogo.tag WITH (UPDLOCK, HOLDLOCK)")) n = (int)k.ExecuteScalar()!;
            var dt = new DataTable(); dt.Columns.Add("num", typeof(int)); dt.Columns.Add("tid"); dt.Columns.Add("col"); dt.Columns.Add("doc"); dt.Columns.Add("asignado", typeof(DateTime));
            // Primero los que están hoy en el Historian, después los eliminados antes de la línea base; cada grupo por nombre.
            foreach (var e in r.Nuevas.OrderBy(e => e.Estado == "vigente" ? 0 : 1).ThenBy(e => e.Nombre, StringComparer.Ordinal))
            { e.Num = ++n; e.Tid = string.Format(ReglasTag.FormatoId, n); dt.Rows.Add(e.Num, e.Tid, DBNull.Value, DBNull.Value, ahora); }
            Masivo("catalogo.tag", dt);
        }

        // 2. Estado de cada TG- frente al Historian.
        var th = new DataTable();
        foreach (var (n, ty) in new (string, Type)[] { ("num", typeof(int)), ("nombre", typeof(string)), ("estado", typeof(string)), ("sistema", typeof(bool)), ("origen", typeof(string)),
            ("alta", typeof(DateTime)), ("baja", typeof(DateTime)), ("ww_tag_key", typeof(int)), ("tag_id", typeof(Guid)), ("fusionado_en", typeof(int)), ("nota", typeof(string)), ("actualizado", typeof(DateTime)) })
            th.Columns.Add(n, ty);
        using (var up = K(@"UPDATE catalogo.tag_historian SET nombre = @nombre, estado = @estado, sistema = @sistema, origen = @origen, alta = @alta, baja = @baja,
                ww_tag_key = @ww, tag_id = @tid, nota = @nota, actualizado = @act WHERE num = @num"))
        {
            foreach (var e in r.Todas.Where(e => e.Cambio && e.Nombre != null))
            {
                if (!e.Existe) { th.Rows.Add(e.Num, e.Nombre, e.Estado, e.Sistema, e.Origen, (object?)e.Alta ?? DBNull.Value, (object?)e.Baja ?? DBNull.Value, (object?)e.WwTagKey ?? DBNull.Value, (object?)e.TagId ?? DBNull.Value, (object?)e.FusionadoEn ?? DBNull.Value, (object?)e.Nota ?? DBNull.Value, ahora); continue; }
                up.Parameters.Clear();
                up.Parameters.Add("@nombre", SqlDbType.NVarChar, 256).Value = e.Nombre; up.Parameters.Add("@estado", SqlDbType.VarChar, 20).Value = e.Estado;
                up.Parameters.Add("@sistema", SqlDbType.Bit).Value = e.Sistema; up.Parameters.Add("@origen", SqlDbType.VarChar, 20).Value = e.Origen;
                up.Parameters.Add("@alta", SqlDbType.DateTime2).Value = (object?)e.Alta ?? DBNull.Value; up.Parameters.Add("@baja", SqlDbType.DateTime2).Value = (object?)e.Baja ?? DBNull.Value;
                up.Parameters.Add("@ww", SqlDbType.Int).Value = (object?)e.WwTagKey ?? DBNull.Value; up.Parameters.Add("@tid", SqlDbType.UniqueIdentifier).Value = (object?)e.TagId ?? DBNull.Value;
                up.Parameters.Add("@nota", SqlDbType.NVarChar, 400).Value = (object?)e.Nota ?? DBNull.Value; up.Parameters.Add("@act", SqlDbType.DateTime2).Value = ahora;
                up.Parameters.Add("@num", SqlDbType.Int).Value = e.Num;
                up.ExecuteNonQuery();
            }
        }
        Masivo("catalogo.tag_historian", th);

        // 3. Versiones: primero se cierran las vigentes, después se abren las nuevas (una abierta por tag).
        using (var k = K("UPDATE catalogo.tag_version SET hasta = @h WHERE id = @id"))
        {
            var ph = k.Parameters.Add("@h", SqlDbType.DateTime2); var pid = k.Parameters.Add("@id", SqlDbType.BigInt);
            foreach (var (id, h) in r.Cerrar) { ph.Value = h; pid.Value = id; k.ExecuteNonQuery(); }
        }
        var tv = new DataTable();
        foreach (var (n, ty) in new (string, Type)[] { ("num", typeof(int)), ("desde", typeof(DateTime)), ("hasta", typeof(DateTime)), ("corrida", typeof(int)), ("origen", typeof(string)),
            ("nombre", typeof(string)), ("huella", typeof(string)), ("atributos", typeof(string)), ("cambios", typeof(string)) })
            tv.Columns.Add(n, ty);
        foreach (var v in r.Versiones)
            tv.Rows.Add(v.E.Num, v.Desde, (object?)v.Hasta ?? DBNull.Value, v.Origen == "revision" ? corrida : (object)DBNull.Value, v.Origen, v.Nombre, Huella.De(v.Campos), Huella.Json(v.Campos), (object?)v.Cambios ?? DBNull.Value);
        Masivo("catalogo.tag_version", tv);

        using (var k = K("UPDATE catalogo.infra_version SET hasta = @h WHERE id = @id"))
        {
            var ph = k.Parameters.Add("@h", SqlDbType.DateTime2); var pid = k.Parameters.Add("@id", SqlDbType.BigInt);
            foreach (var (id, h) in r.CerrarInfra) { ph.Value = h; pid.Value = id; k.ExecuteNonQuery(); }
        }
        var iv = new DataTable();
        foreach (var (n, ty) in new (string, Type)[] { ("tipo", typeof(string)), ("clave", typeof(int)), ("nombre", typeof(string)), ("desde", typeof(DateTime)), ("corrida", typeof(int)),
            ("huella", typeof(string)), ("atributos", typeof(string)), ("cambios", typeof(string)) })
            iv.Columns.Add(n, ty);
        foreach (var x in r.Infra) iv.Rows.Add(x.Tipo, x.Clave, x.Nombre, ahora, corrida, x.Huella, Huella.Json(x.Campos), (object?)x.Cambios ?? DBNull.Value);
        Masivo("catalogo.infra_version", iv);

        // 4. Clasificación: se recalcula todo lo que no es manual; si no cambió, conserva su fecha.
        var previas = new Dictionary<int, (string? c, string? u, string? s, string o, string? regla, DateTime act, string? por)>(); var manuales = new HashSet<int>();
        using (var k = K("SELECT num, central, unidad, sistema, origen, regla, actualizado, por FROM catalogo.clasificacion"))
        using (var rd = k.ExecuteReader())
            while (rd.Read())
            {
                string? S(int i) => rd.IsDBNull(i) ? null : rd.GetString(i);
                if (S(4) == "manual") manuales.Add(rd.GetInt32(0));
                else previas[rd.GetInt32(0)] = (S(1), S(2), S(3), S(4)!, S(5), rd.GetDateTime(6), S(7));
            }
        var codigosUnidad = new List<string>();
        using (var k = K("SELECT data FROM gestion.docs WHERE col = 'p3_valores'"))
        using (var rd = k.ExecuteReader())
            while (rd.Read())
                if (JsonNode.Parse(rd.GetString(0)) is JsonObject o && (string?)o["field"] == "UNIDAD" && (string?)o["code"] is { } code) codigosUnidad.Add(code);
        var clas = CalcularClasificacion(foto, r.Todas, manuales, codigosUnidad);
        K("DELETE FROM catalogo.clasificacion WHERE origen <> 'manual'").ExecuteNonQuery();
        var tc = new DataTable();
        foreach (var (n, ty) in new (string, Type)[] { ("num", typeof(int)), ("central", typeof(string)), ("unidad", typeof(string)), ("sistema", typeof(string)), ("origen", typeof(string)),
            ("regla", typeof(string)), ("actualizado", typeof(DateTime)), ("por", typeof(string)) })
            tc.Columns.Add(n, ty);
        foreach (var x in clas)
        {
            var igual = previas.TryGetValue(x.Num, out var p) && p.c == x.Central && p.u == x.Unidad && p.s == x.Sistema && p.o == x.Origen;
            tc.Rows.Add(x.Num, (object?)x.Central ?? DBNull.Value, (object?)x.Unidad ?? DBNull.Value, (object?)x.Sistema ?? DBNull.Value, x.Origen,
                x.Regla.Length > 400 ? x.Regla[..400] : x.Regla, igual ? p.act : ahora, igual ? (object?)p.por ?? DBNull.Value : "revisión diaria");
        }
        Masivo("catalogo.clasificacion", tc);

        // 5. Alertas agrupadas.
        var titulos = new List<string>();
        var ta = new DataTable();
        foreach (var (n, ty) in new (string, Type)[] { ("creada", typeof(DateTime)), ("corrida", typeof(int)), ("tipo", typeof(string)), ("grupo", typeof(string)),
            ("titulo", typeof(string)), ("cantidad", typeof(int)), ("detalle", typeof(string)), ("estado", typeof(string)) })
            ta.Columns.Add(n, ty);
        foreach (var ((tipo, grupo), items) in r.Alertas.Grupos.OrderBy(x => x.Key.tipo).ThenBy(x => x.Key.grupo, StringComparer.Ordinal))
        {
            foreach (var (e, item) in items) if (e != null) { item["tid"] = e.Tid; }
            var n = items.Count; var s = n == 1 ? "" : "s";
            var titulo = tipo switch
            {
                "alta" => $"{n} tag{s} nuevo{s} en {grupo}",
                "baja" => $"{n} tag{s} eliminado{s} de {grupo}",
                "renombre" => $"{n} tag{s} renombrado{s} en {grupo}",
                "posible_renombre" => $"Posible renombre en {grupo}: la misma dirección desaparece y aparece con otro nombre",
                "configuracion" when grupo.StartsWith("Unidad ") => $"{grupo} {items[0].item["nota"]}",
                "adquisicion" when items[0].e == null => $"{grupo} {items[0].item["nota"]}",
                "configuracion" => $"{n} tag{s} con cambios de configuración en {grupo}",
                _ => $"{n} tag{s} con cambios de adquisición en {grupo}",
            };
            var detalle = new JsonObject { ["items"] = new JsonArray(items.Select(x => (JsonNode)x.item.DeepClone()).ToArray()) };
            ta.Rows.Add(ahora, corrida, tipo, grupo.Length > 300 ? grupo[..300] : grupo, titulo.Length > 400 ? titulo[..400] : titulo, n, detalle.ToJsonString(), "pendiente");
            titulos.Add(titulo);
        }
        Masivo("gestion.alerta", ta);
        t.Commit();
        return titulos;
    }
}

/* Tarea de fondo: cada 15 min revisa si la revisión de configuración o la de salud tienen más de 24 h (hora real, no cuenta
   el reposo de la PC) y si HISTORIAN03 responde (VPN). Si toca, corre primero la de configuración y después la de salud.
   Sin reintentos en ciclo: la siguiente ventana es en 15 min (5 min si HISTORIAN03 no respondió, desde el 28-12-2026). */
public sealed class TareasCatalogo(RevisionCatalogo rev, RevisionSalud salud, ServicioSeries series, Seguimiento seg, Gobernador gob, HistorianCfg cfg, ILogger<TareasCatalogo> log) : BackgroundService
{
    static bool Toca(DateTime? ultimo) => ultimo == null || DateTime.UtcNow - ultimo.Value >= TimeSpan.FromHours(24);
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        try { await Task.Delay(TimeSpan.FromMinutes(1), ct); } catch (OperationCanceledException) { return; }
        bool? respondia = null;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var tocaConfig = !rev.EnCurso && Toca(rev.UltimoOk());
                var tocaSalud = !salud.EnCurso && Toca(salud.UltimoOk());
                var tocaCopia = !seg.EnCurso && Toca(seg.UltimoOk());   // etapa 5: copia de seguimiento y cola de rangos largos
                if (cfg.Activo && gob.PausaHasta == null && (tocaConfig || tocaSalud || tocaCopia))
                {
                    var responde = await RevisionCatalogo.Responde(cfg, gob, ct);
                    if (responde != respondia) log.LogInformation(responde ? "HISTORIAN03 responde: se lanzan las revisiones diarias pendientes." : "HISTORIAN03 no responde (¿VPN apagada?): se vuelve a probar cada {m} min.", Math.Max(5, cfg.ReintentoSinConexionMin));
                    respondia = responde;
                    if (responde)
                    {
                        if (tocaConfig) await rev.Ejecutar("revisión automática", ct);
                        // La salud usa el catálogo que acaba de quedar al día.
                        if (tocaSalud && rev.UltimoOk() != null) await salud.Ejecutar("revisión automática", ct);
                        if (tocaCopia)
                        {
                            await seg.Copiar("revisión automática", ct);
                            if (seg.PedidosPendientes() > 0) log.LogInformation("Cola de rangos largos: {m}", await seg.ProcesarCola(ct));
                        }
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception e) { log.LogWarning("Revisión diaria: {m}", e.Message); }
            // Etapa 4: tope de la caché de gráficas (no consulta HISTORIAN03).
            try { var b = series.Limpiar(cfg.CacheMaxFilas); if (b > 0) log.LogInformation("Caché de gráficas: se borraron {n} filas de los tramos menos usados.", b); }
            catch (Exception e) { log.LogWarning("Caché de gráficas: {m}", e.Message); }
            // 28-12-2026: sin conexión se vuelve a probar a los 5 min (antes 15), para que las revisiones pendientes empiecen poco después de encender la VPN.
            var espera = respondia == false ? Math.Max(5, cfg.ReintentoSinConexionMin) : Math.Max(5, cfg.RevisarCadaMin);
            try { await Task.Delay(TimeSpan.FromMinutes(espera), ct); } catch (OperationCanceledException) { return; }
        }
    }
}
