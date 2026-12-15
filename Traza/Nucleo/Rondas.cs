// Rondas compartidas (fase 1b del plan de verificación de presión, 06-12-2026).
// - El calendario de paros vive en la base de TRAZA (gestion.ronda, gestion.ronda_tag). Una ronda = central (+ unidad, opcional) + fechas.
//   Se para la unidad, se sacan TODOS los sensores y se prueban ese día: una ronda junta temperatura (/ct) y presión (/cp).
// - Los módulos guardan solo una copia con los MISMOS ids (para sus consultas e informes) y la ronda_id de cada prueba.
//   Las altas, cambios y bajas pasan por aquí; al cambiar algo, AlCambiar avisa y cada módulo refresca su copia.
// - Una ronda con pruebas no se elimina: se pregunta a cada módulo (PruebasDe).
using System.Globalization;
using System.Text.RegularExpressions;
using Dapper;
using Microsoft.Data.SqlClient;

public sealed class RondaPedido
{
    public string? Central { get; set; } public string? UnidadGen { get; set; } public string? Nombre { get; set; }
    public string? Inicio { get; set; } public string? Fin { get; set; } public string? Tipo { get; set; }
    public List<string>? Tecnicos { get; set; } public string? Notas { get; set; } public bool Cerrada { get; set; } public List<string>? Tags { get; set; }
    /* Motivo de reabrir una ronda cerrada (Metrología, 15-12-2026): obligatorio; queda en el historial de la ronda. */
    public string? Motivo { get; set; }

    static string Corta(string c) { var s = (c ?? "").Trim(); var i = s.LastIndexOf('\\'); if (i >= 0) s = s[(i + 1)..]; i = s.IndexOf('@'); if (i >= 0) s = s[..i]; return s.ToLowerInvariant(); }
    public string? Validar()
    {
        Central = Central?.Trim();
        if (string.IsNullOrWhiteSpace(Central)) return "Falta la central.";
        // 14-12-2026: una ronda abarca una o varias unidades («U1», «U1,U2», «U2,COM»); vacía = toda la central (también los tags sin unidad).
        var us = Unidades(UnidadGen);
        if (us.Any(u => !Regex.IsMatch(u, @"^(U\d{1,2}|COM)$"))) return "Unidad no válida (U1, U2… o COM; vacía = toda la central).";
        UnidadGen = us.Count == 0 ? null : string.Join(",", us);
        Tipo = string.IsNullOrWhiteSpace(Tipo) ? "completa" : Tipo.Trim().ToLowerInvariant();
        if (Tipo is not ("completa" or "puntual")) return "Tipo de ronda no válido (completa o puntual).";
        Tags = Tipo == "puntual" ? (Tags ?? []).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).Distinct().ToList() : [];
        if (Tipo == "puntual" && Tags.Count == 0) return "Una ronda puntual necesita al menos un tag.";
        if (string.IsNullOrWhiteSpace(Nombre) || Nombre.Trim().Length > 80) return "El nombre de la ronda es obligatorio (máx. 80).";
        Nombre = Nombre.Trim();
        if (!DateOnly.TryParseExact(Inicio, "yyyy-MM-dd", out var i) || !DateOnly.TryParseExact(Fin, "yyyy-MM-dd", out var f)) return "Fechas no válidas (AAAA-MM-DD).";
        if (f < i) return "La fecha final es anterior a la inicial.";
        if (f.DayNumber - i.DayNumber > 366) return "Una ronda no puede durar más de un año.";
        Tecnicos = Tecnicos?.Select(Corta).Where(x => x.Length > 0).Distinct().ToList();
        Notas = string.IsNullOrWhiteSpace(Notas) ? null : Notas.Trim().Length > 2000 ? Notas.Trim()[..2000] : Notas.Trim();
        return null;
    }
    /* Unidades de una ronda, sin repetir y en orden (U1, U2… y COM al final); vacía = toda la central. */
    public static List<string> Unidades(string? valor) => (valor ?? "").Split(new[] { ',', ';', ' ', '+' }, StringSplitOptions.RemoveEmptyEntries)
        .Select(x => x.Trim().ToUpperInvariant()).Distinct()
        .OrderBy(x => x == "COM" ? 999 : int.TryParse(x.TrimStart('U'), out var n) ? n : 500).ThenBy(x => x, StringComparer.Ordinal).ToList();
    /* ¿Dos rondas comparten alguna unidad? Una de toda la central las abarca todas. */
    public static bool Comparten(string? a, string? b) { var x = Unidades(a); var y = Unidades(b); return x.Count == 0 || y.Count == 0 || x.Intersect(y).Any(); }
    /* ¿Un tag de esa unidad entra en la ronda? Mismo criterio que SqlIncluyeUnidad. */
    public static bool Incluye(string? unidadesRonda, string? unidadTag) { var x = Unidades(unidadesRonda); return x.Count == 0 || (unidadTag != null && x.Contains(unidadTag.Trim().ToUpperInvariant())); }
    /* Condición SQL: el tag (alias t) entra en la ronda (alias r) según las unidades de la ronda. Un tag sin unidad solo entra en las de toda la central. */
    public static string SqlIncluyeUnidad(string r = "r.unidad_gen", string t = "t.unidad_gen") => $"({r} IS NULL OR CHARINDEX(','+{t}+',', ','+{r}+',')>0)";
    /* 15-12-2026: ¿el tag está en la ronda? Agregado a mano (o de la ronda puntual) = sí; de una ronda completa = si es de sus unidades y
       no se quitó a mano. tid y unidadTag son expresiones SQL (p. ej. «t.tid», «@t»); rt = tabla de tags de la ronda (copia del módulo). */
    public static string SqlTagEnRonda(string r, string tid, string unidadTag, string rt = "ronda_tags") =>
        $"(EXISTS (SELECT 1 FROM {rt} x WHERE x.ronda_id={r}.id AND x.tid={tid} AND x.modo='incluido') OR ({r}.tipo='completa'"
        + $" AND NOT EXISTS (SELECT 1 FROM {rt} x WHERE x.ronda_id={r}.id AND x.tid={tid} AND x.modo='excluido') AND {SqlIncluyeUnidad(r + ".unidad_gen", unidadTag)}))";
    /* Lo mismo en C#: tipo y unidades de la ronda, sus agregados y quitados, y el tag con su unidad. */
    public static bool TagEnRonda(string? tipo, string? unidades, ICollection<string> incluidos, ICollection<string> excluidos, string tid, string? unidadTag) =>
        incluidos.Contains(tid) || (tipo == "completa" && !excluidos.Contains(tid) && Incluye(unidades, unidadTag));
}

public sealed class RondasCentrales(string cs, Func<Dictionary<string, string?>> centralesDeTags, ILogger log)
{
    readonly object wlock = new();
    /* Avisa a los módulos que el calendario cambió (refrescan su copia). */
    public event Action? AlCambiar;
    /* Cada módulo dice cuántas pruebas suyas cuelgan de una ronda. */
    public Dictionary<string, Func<long, long>> PruebasDe { get; } = new();
    /* Avance de cada módulo en una ronda (n de m sensores), para la API v1 y la Estación. */
    public Dictionary<string, Func<long, object?>> AvanceDe { get; } = new();

    SqlConnection Open() { var c = new SqlConnection(cs); c.Open(); return c; }
    public static string Ahora() => DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    /* Rondas con su estado (programada, en_curso, atrasada, cerrada), sus técnicos y, si es puntual, sus tags. */
    public List<Dictionary<string, object?>> Lista(string? central = null, long? id = null)
    {
        using var c = Open();
        var filas = c.Query(@"SELECT id, central, unidad_gen, nombre, inicio, fin, tipo, tecnicos, notas, CAST(cerrada AS bigint) AS cerrada, cerrada_por, cerrada_en,
                creado, creado_por, modificado, modificado_por FROM gestion.ronda WHERE (@central IS NULL OR central=@central) AND (@id IS NULL OR id=@id) ORDER BY inicio DESC, id DESC",
                new { central, id }).Select(r => new Dictionary<string, object?>((IDictionary<string, object?>)r)).ToList();
        // tags = los de la ronda puntual o agregados a mano; excluidos = quitados a mano de una ronda completa (15-12-2026).
        var filasTag = c.Query<(long ronda_id, string tid, string modo)>("SELECT ronda_id, tid, modo FROM gestion.ronda_tag" + (id != null ? " WHERE ronda_id=@id" : ""), new { id }).ToList();
        Dictionary<long, string[]> PorModo(string m) => filasTag.Where(x => x.modo == m).GroupBy(x => x.ronda_id).ToDictionary(g => g.Key, g => g.Select(x => x.tid).OrderBy(x => x, StringComparer.Ordinal).ToArray());
        var tags = PorModo("incluido"); var excluidos = PorModo("excluido");
        var hoy = DateTime.Today.ToString("yyyy-MM-dd");
        foreach (var r in filas)
        {
            var rid = (long)r["id"]!;
            r["tags"] = tags.TryGetValue(rid, out var ts) ? ts : Array.Empty<string>();
            r["excluidos"] = excluidos.TryGetValue(rid, out var ex) ? ex : Array.Empty<string>();
            r["tecnicos"] = ((string?)r["tecnicos"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
            string ini = (string)r["inicio"]!, fin = (string)r["fin"]!;
            r["estado"] = (long)r["cerrada"]! == 1 ? "cerrada" : string.CompareOrdinal(hoy, ini) < 0 ? "programada" : string.CompareOrdinal(hoy, fin) <= 0 ? "en_curso" : "atrasada";
        }
        return filas;
    }
    public Dictionary<string, object?>? Una(long id) => Lista(null, id).FirstOrDefault();
    public Dictionary<string, object?> Avance(long id) => AvanceDe.ToDictionary(k => k.Key, k => { try { return k.Value(id); } catch (Exception e) { return (object?)new { error = e.Message }; } });

    /* Alta (id null) o cambio. Reglas de siempre (las del Gestor CT): en una central no hay dos rondas con el mismo nombre ni dos rondas
       abiertas que se traslapen en la misma unidad (o con una de toda la central), para que cada prueba caiga en una sola ronda. */
    public (long? id, string? error, int status) Guardar(long? id, RondaPedido d, string cuenta)
    {
        if (d.Validar() is string e) return (null, e, 400);
        if (d.Tipo == "puntual")
        {
            var mapa = centralesDeTags();
            var malos = d.Tags!.Where(t => !mapa.TryGetValue(t, out var ce) || !string.Equals(ce, d.Central, StringComparison.OrdinalIgnoreCase)).ToList();
            if (malos.Count > 0) return (null, $"Estos tags no existen en TRAZA o no son de {d.Central}: {string.Join(", ", malos.Take(10))}.", 400);
        }
        lock (wlock)
        {
            using var c = Open(); using var tx = c.BeginTransaction();
            Dictionary<string, object?>? antes = null;
            if (id != null)
            {
                antes = c.Query("SELECT central, unidad_gen, nombre, inicio, fin, tipo, CAST(cerrada AS bigint) AS cerrada FROM gestion.ronda WITH (UPDLOCK) WHERE id=@id", new { id }, tx)
                    .Select(r => new Dictionary<string, object?>((IDictionary<string, object?>)r)).FirstOrDefault();
                if (antes == null) return (null, "No existe esa ronda.", 404);
            }
            var mismo = c.Query<(string nombre, string inicio, string fin)>("SELECT nombre, inicio, fin FROM gestion.ronda WHERE central=@c AND nombre=@n AND id<>@id",
                new { c = d.Central, n = d.Nombre, id = id ?? -1 }, tx).FirstOrDefault();
            if (mismo.nombre != null) return (null, $"Ya existe la ronda {mismo.nombre} ({mismo.inicio} a {mismo.fin}). Edite esa ronda en lugar de crear otra.", 409);
            if (!d.Cerrada)
            {
                // Cruce: mismas fechas y al menos una unidad en común (U1 y U2 en paralelo sí se permiten).
                var cruce = c.Query<(string nombre, string inicio, string fin, string? ug)>(@"SELECT nombre, inicio, fin, unidad_gen FROM gestion.ronda WHERE central=@c AND cerrada=0 AND id<>@id
                    AND inicio<=@f AND fin>=@i", new { c = d.Central, i = d.Inicio, f = d.Fin, id = id ?? -1 }, tx).FirstOrDefault(x => RondaPedido.Comparten(x.ug, d.UnidadGen));
                if (cruce.nombre != null) return (null, $"Las fechas se traslapan con la ronda {cruce.nombre} ({cruce.inicio} a {cruce.fin}) de {d.Central}.", 409);
            }
            var t = Ahora(); var tec = string.Join(",", d.Tecnicos ?? []);
            if (id == null)
                id = c.ExecuteScalar<long>(@"INSERT INTO gestion.ronda (central, unidad_gen, nombre, inicio, fin, tipo, tecnicos, notas, cerrada, cerrada_por, cerrada_en, creado, creado_por, modificado, modificado_por)
                    VALUES (@Central, @UnidadGen, @Nombre, @Inicio, @Fin, @Tipo, @tec, @Notas, @ce, @cp, @cen, @t, @u, @t, @u); SELECT CAST(SCOPE_IDENTITY() AS bigint);",
                    new { d.Central, d.UnidadGen, d.Nombre, d.Inicio, d.Fin, d.Tipo, tec, d.Notas, ce = d.Cerrada, cp = d.Cerrada ? cuenta : null, cen = d.Cerrada ? t : null, t, u = cuenta }, tx);
            else
            {
                var estabaCerrada = (long)antes!["cerrada"]! == 1;
                if (estabaCerrada && !d.Cerrada && string.IsNullOrWhiteSpace(d.Motivo)) return (null, "Para reabrir una ronda cerrada indique el motivo.", 400);
                c.Execute(@"UPDATE gestion.ronda SET central=@Central, unidad_gen=@UnidadGen, nombre=@Nombre, inicio=@Inicio, fin=@Fin, tipo=@Tipo, tecnicos=@tec, notas=@Notas, cerrada=@ce,
                    cerrada_por = CASE WHEN @ce=0 THEN NULL WHEN @nueva=1 THEN @u ELSE cerrada_por END, cerrada_en = CASE WHEN @ce=0 THEN NULL WHEN @nueva=1 THEN @t ELSE cerrada_en END,
                    modificado=@t, modificado_por=@u WHERE id=@id",
                    new { d.Central, d.UnidadGen, d.Nombre, d.Inicio, d.Fin, d.Tipo, tec, d.Notas, ce = d.Cerrada, nueva = d.Cerrada && !estabaCerrada ? 1 : 0, t, u = cuenta, id }, tx);
            }
            // Ronda puntual: su lista es la del formulario. Ronda completa: se conservan los tags agregados o quitados a mano (15-12-2026),
            // salvo que venga de ser puntual (ahí se empieza de cero).
            if (d.Tipo == "puntual")
            {
                c.Execute("DELETE FROM gestion.ronda_tag WHERE ronda_id=@id", new { id }, tx);
                c.Execute("INSERT INTO gestion.ronda_tag (ronda_id, tid, modo) VALUES (@id, @tid, 'incluido')", d.Tags!.Select(tid => new { id, tid }), tx);
            }
            else if ((string?)antes?["tipo"] == "puntual") c.Execute("DELETE FROM gestion.ronda_tag WHERE ronda_id=@id", new { id }, tx);
            var accion = antes == null ? "crear" : d.Cerrada && (long)antes["cerrada"]! == 0 ? "cerrar" : !d.Cerrada && (long)antes["cerrada"]! == 1 ? "reabrir" : "editar";
            c.Execute("INSERT INTO gestion.ronda_cambio (cuando, cuenta, ronda_id, accion, detalle) VALUES (@t, @u, @id, @a, @det)",
                new { t, u = cuenta, id, a = accion, det = $"{d.Central}{(d.UnidadGen != null ? " " + d.UnidadGen : "")} · {d.Nombre} · {d.Inicio}…{d.Fin} · {d.Tipo}{(d.Tipo == "puntual" ? $" ({d.Tags!.Count} tags)" : "")}"
                    + (accion == "reabrir" ? $" · motivo: {d.Motivo!.Trim()}" : "") }, tx);
            tx.Commit();
        }
        Avisar();
        return (id, null, 200);
    }

    /* Agregar o quitar un tag de una ronda (15-12-2026; sin motivo, decisión del usuario). modo: «incluido» (agregado a mano),
       «excluido» (quitado de una ronda completa) o null (vuelve a lo que diga la ronda). El módulo decide el modo según el tag. */
    public (string? error, int status) PonerTag(long id, string tid, string? modo, bool agregar, string cuenta, string? tagNombre = null)
    {
        if (Una(id) is not { } r) return ("No existe esa ronda.", 404);
        if (modo is not (null or "incluido" or "excluido")) return ("Modo no válido.", 400);
        if (!centralesDeTags().TryGetValue(tid, out var ce) || !string.Equals(ce, (string?)r["central"], StringComparison.OrdinalIgnoreCase))
            return ($"El tag no existe en TRAZA o no es de {r["central"]}.", 400);
        if (!agregar && (string?)r["tipo"] == "puntual" && ((string[])r["tags"]!).Length == 1 && ((string[])r["tags"]!)[0] == tid)
            return ("Es el único tag de esta ronda puntual: no se puede quitar (elimine la ronda si ya no se hará).", 409);
        lock (wlock)
        {
            using var c = Open(); using var tx = c.BeginTransaction();
            c.Execute("DELETE FROM gestion.ronda_tag WHERE ronda_id=@id AND tid=@tid", new { id, tid }, tx);
            if (modo != null) c.Execute("INSERT INTO gestion.ronda_tag (ronda_id, tid, modo) VALUES (@id, @tid, @modo)", new { id, tid, modo }, tx);
            c.Execute("INSERT INTO gestion.ronda_cambio (cuando, cuenta, ronda_id, accion, detalle) VALUES (@t, @u, @id, @a, @det)",
                new { t = Ahora(), u = cuenta, id, a = agregar ? "tag_agregado" : "tag_quitado", det = $"{tagNombre ?? tid} ({tid}) {(agregar ? "agregado a" : "quitado de")} la ronda" }, tx);
            tx.Commit();
        }
        Avisar();
        return (null, 200);
    }

    public (string? error, int status) Eliminar(long id, string cuenta)
    {
        if (Una(id) is not { } r) return ("No existe esa ronda.", 404);
        foreach (var (modulo, f) in PruebasDe)
            if (f(id) is long n and > 0) return ($"La ronda ya tiene {n} prueba{(n == 1 ? "" : "s")} en {modulo}: ciérrela en lugar de eliminarla.", 409);
        lock (wlock)
        {
            using var c = Open(); using var tx = c.BeginTransaction();
            c.Execute("DELETE FROM gestion.ronda WHERE id=@id", new { id }, tx);
            c.Execute("INSERT INTO gestion.ronda_cambio (cuando, cuenta, ronda_id, accion, detalle) VALUES (@t, @u, @id, 'eliminar', @det)",
                new { t = Ahora(), u = cuenta, id, det = $"{r["central"]} · {r["nombre"]} · {r["inicio"]}…{r["fin"]}" }, tx);
            tx.Commit();
        }
        Avisar();
        return (null, 200);
    }

    /* Importación ÚNICA de las rondas que ya tenía un módulo (el Gestor CT), con sus mismos ids: sus pruebas siguen apuntando a ellas.
       Se hace una sola vez por origen (gestion.ronda_importacion) y solo si el calendario central está vacío. */
    public string Importar(string origen, List<Dictionary<string, object?>> rondas, List<(long ronda_id, string tid)> tags)
    {
        lock (wlock)
        {
            using var c = Open(); using var tx = c.BeginTransaction();
            if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM gestion.ronda_importacion WHERE origen=@origen", new { origen }, tx) > 0) return $"Las rondas de {origen} ya se habían importado.";
            if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM gestion.ronda", transaction: tx) > 0)
                return $"No se importan las rondas de {origen}: el calendario central ya tiene rondas.";
            static object? V(Dictionary<string, object?> r, string k) => r.TryGetValue(k, out var v) ? v : null;
            c.Execute("SET IDENTITY_INSERT gestion.ronda ON", transaction: tx);
            foreach (var r in rondas)
                c.Execute(@"INSERT INTO gestion.ronda (id, central, unidad_gen, nombre, inicio, fin, tipo, tecnicos, notas, cerrada, cerrada_por, cerrada_en, creado, creado_por, modificado, modificado_por)
                    VALUES (@id, @central, @ug, @nombre, @inicio, @fin, @tipo, @tecnicos, @notas, @cerrada, @cp, @cen, @creado, @creado_por, @modificado, NULL)",
                    new { id = Convert.ToInt64(V(r, "id")), central = V(r, "central"), ug = V(r, "unidad_gen"), nombre = V(r, "nombre"), inicio = V(r, "inicio"), fin = V(r, "fin"),
                        tipo = V(r, "tipo") ?? "completa", tecnicos = V(r, "tecnicos"), notas = V(r, "notas"), cerrada = Convert.ToInt64(V(r, "cerrada") ?? 0L) == 1,
                        cp = V(r, "cerrada_por"), cen = V(r, "cerrada_en"), creado = V(r, "creado"), creado_por = V(r, "creado_por"), modificado = V(r, "modificado") }, tx);
            c.Execute("SET IDENTITY_INSERT gestion.ronda OFF", transaction: tx);
            c.Execute("INSERT INTO gestion.ronda_tag (ronda_id, tid) VALUES (@ronda_id, @tid)", tags.Select(x => new { x.ronda_id, x.tid }), tx);
            c.Execute("INSERT INTO gestion.ronda_importacion (origen, cuando, rondas, tags) VALUES (@origen, @t, @n, @nt)", new { origen, t = Ahora(), n = rondas.Count, nt = tags.Count }, tx);
            c.Execute("INSERT INTO gestion.ronda_cambio (cuando, cuenta, ronda_id, accion, detalle) VALUES (@t, 'sistema', NULL, 'importar', @det)",
                new { t = Ahora(), det = $"{rondas.Count} rondas y {tags.Count} tags de rondas puntuales desde {origen} (mismos ids)" }, tx);
            tx.Commit();
            return $"Se importaron {rondas.Count} rondas de {origen} ({tags.Count} tags de rondas puntuales).";
        }
    }

    /* ---- Emisiones del informe general (Metrología, fase 2): cada revisión queda congelada; la siguiente lleva motivo. ---- */
    public List<Dictionary<string, object?>> Emisiones(long id)
    {
        using var c = Open();
        return c.Query("SELECT id, ronda_id, revision, emitido, emitido_por, firma, motivo, cambios, archivo, sha_pdf, pruebas, registrada FROM gestion.ronda_emision WHERE ronda_id=@id ORDER BY revision", new { id })
            .Select(r => new Dictionary<string, object?>((IDictionary<string, object?>)r)).ToList();
    }
    /* Última revisión de cada ronda (para el calendario). */
    public Dictionary<long, (int Revision, string Emitido)> UltimasEmisiones()
    {
        using var c = Open();
        return c.Query<(long ronda_id, int revision, string emitido)>(@"SELECT e.ronda_id, e.revision, e.emitido FROM gestion.ronda_emision e
            WHERE e.revision = (SELECT MAX(x.revision) FROM gestion.ronda_emision x WHERE x.ronda_id = e.ronda_id)").ToDictionary(x => x.ronda_id, x => (x.revision, x.emitido));
    }
    public void RegistrarEmision(long id, int revision, string emitido, string cuenta, string? firma, string? motivo, string? cambios, string archivo, string sha, string pruebas, bool registrada, string detalle)
    {
        lock (wlock)
        {
            using var c = Open(); using var tx = c.BeginTransaction();
            c.Execute(@"INSERT INTO gestion.ronda_emision (ronda_id, revision, emitido, emitido_por, firma, motivo, cambios, archivo, sha_pdf, pruebas, registrada)
                VALUES (@id, @revision, @emitido, @cuenta, @firma, @motivo, @cambios, @archivo, @sha, @pruebas, @registrada)",
                new { id, revision, emitido, cuenta, firma, motivo, cambios, archivo, sha, pruebas, registrada }, tx);
            c.Execute("INSERT INTO gestion.ronda_cambio (cuando, cuenta, ronda_id, accion, detalle) VALUES (@t, @u, @id, @a, @det)",
                new { t = Ahora(), u = cuenta, id, a = registrada ? "registrar" : "emitir", det = detalle }, tx);
            tx.Commit();
        }
    }

    /* ---- Metrología, fase 3: lista general de destinatarios e historial de envíos del informe general ---- */
    public sealed record Destinatario(string Correo, bool Copia, string? Nombre);
    public List<Destinatario> Destinatarios()
    {
        using var c = Open();
        return c.Query<Destinatario>("SELECT correo AS Correo, copia AS Copia, nombre AS Nombre FROM gestion.ronda_destinatario ORDER BY copia, correo").ToList();
    }
    public void GuardarDestinatarios(List<Destinatario> lista, string cuenta)
    {
        lock (wlock)
        {
            using var c = Open(); using var tx = c.BeginTransaction();
            var antes = c.Query<Destinatario>("SELECT correo AS Correo, copia AS Copia, nombre AS Nombre FROM gestion.ronda_destinatario", transaction: tx).ToList();
            c.Execute("DELETE FROM gestion.ronda_destinatario", transaction: tx);
            c.Execute("INSERT INTO gestion.ronda_destinatario (correo, copia, nombre, agregado, agregado_por) VALUES (@Correo, @Copia, @Nombre, @t, @u)",
                lista.Select(d => new { d.Correo, d.Copia, d.Nombre, t = Ahora(), u = cuenta }), tx);
            string Txt(IEnumerable<Destinatario> l) => string.Join(", ", l.Select(d => d.Correo + (d.Copia ? " (CC)" : "")));
            c.Execute("INSERT INTO gestion.ronda_cambio (cuando, cuenta, ronda_id, accion, detalle) VALUES (@t, @u, NULL, 'destinatarios', @det)",
                new { t = Ahora(), u = cuenta, det = $"lista general de destinatarios: {Txt(antes)} → {Txt(lista)}" }, tx);
            tx.Commit();
        }
    }
    public List<Dictionary<string, object?>> Envios(long id)
    {
        using var c = Open();
        return c.Query("SELECT id, revision, enviado, cuenta, para, cc, modo, adjuntos, asunto, salio, registrado, nota FROM gestion.ronda_envio WHERE ronda_id=@id ORDER BY enviado DESC, id DESC", new { id })
            .Select(r => new Dictionary<string, object?>((IDictionary<string, object?>)r)).ToList();
    }
    public void RegistrarEnvio(long id, int revision, string enviado, string cuenta, string? para, string? cc, string? modo, string? adjuntos, string? asunto, bool salio, bool registrado, string? nota)
    {
        lock (wlock)
        {
            using var c = Open(); using var tx = c.BeginTransaction();
            c.Execute(@"INSERT INTO gestion.ronda_envio (ronda_id, revision, enviado, cuenta, para, cc, modo, adjuntos, asunto, salio, registrado, nota)
                VALUES (@id, @revision, @enviado, @cuenta, @para, @cc, @modo, @adjuntos, @asunto, @salio, @registrado, @nota)",
                new { id, revision, enviado, cuenta, para, cc, modo, adjuntos, asunto, salio, registrado, nota }, tx);
            c.Execute("INSERT INTO gestion.ronda_cambio (cuando, cuenta, ronda_id, accion, detalle) VALUES (@t, @u, @id, 'enviar', @det)",
                new { t = Ahora(), u = cuenta, id, det = registrado ? $"Rev. {revision} enviada el {enviado[..10]} (anotado a mano){(nota != null ? ": " + nota : "")}"
                    : $"Rev. {revision} enviada a {para}{(string.IsNullOrEmpty(cc) ? "" : " · CC " + cc)} ({modo}){(salio ? "" : " · quedó en la Bandeja de salida")}" }, tx);
            tx.Commit();
        }
    }

    public List<Dictionary<string, object?>> Cambios(long? id, int limite) { using var c = Open(); return c.Query($"SELECT TOP ({Math.Clamp(limite, 1, 2000)}) * FROM gestion.ronda_cambio WHERE (@id IS NULL OR ronda_id=@id) ORDER BY id DESC", new { id }).Select(r => new Dictionary<string, object?>((IDictionary<string, object?>)r)).ToList(); }

    void Avisar()
    {
        foreach (var f in AlCambiar?.GetInvocationList() ?? [])
            try { ((Action)f)(); } catch (Exception e) { log.LogWarning("Rondas: un módulo no pudo refrescar su copia: {m}", e.Message); }
    }
}
