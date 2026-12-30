// TRAZA · «Buscar tags nuevos en el Historian» (11-12-2026).
// Une en un paso lo que antes eran dos esperas: la revisión de configuración de HISTORIAN03 (una vez al día) y la copia
// de los tags a los gestores de verificación (Gestor CP en bar, Gestor CT en °C; cada 60 min).
//  - Toda revisión que termina bien (la diaria o «Revisar ahora») copia enseguida a los gestores.
//  - El botón se puede pedir desde TRAZA (/cp, Verificaciones) y desde la Estación (por el puente de /cp), también por técnicos.
//  - Cuida a HISTORIAN03: una sola a la vez; si la última lectura fue hace menos de 10 min no vuelve a leer (solo copia);
//    respeta la pausa del gobernador y no consulta si el servidor no responde (VPN).
using Microsoft.Data.SqlClient;

public sealed class ActualizacionTags(RevisionCatalogo rev, Gobernador gob, HistorianCfg cfg, string conexionGestor)
{
    public static readonly TimeSpan Reciente = TimeSpan.FromMinutes(1);   // 16-12-2026: hasta una lectura por minuto (antes 10)
    public ILogger? Log { get; set; }
    /* Copias a los gestores: las agrega Program cuando los módulos están activos. */
    // 30-12-2026: cada copia informa además cuántos tags nuevos llegaron y cuántos salieron (modal de novedades de la sincronización).
    public List<(string Nombre, Func<Task<(bool Ok, string Mensaje, int Nuevos, int Fuera)>> Copiar)> Copias { get; } = new();
    public sealed record CopiaHecha(string Nombre, bool Ok, int Nuevos, int Fuera);

    // Corrida: la lectura de HISTORIAN03 de este pedido (null si no se volvió a leer). Copias: lo que llegó a Temperatura y Presión.
    public sealed record Estado(bool EnCurso, string Paso, string? Inicio, string? Fin, bool? Ok, string Mensaje, string[] Nuevos, string? Por, string? UltimaLectura,
        int? Corrida = null, CopiaHecha[]? Copias = null);
    readonly object lk = new();
    Estado actual = new(false, "", null, null, null, "Todavía no se pidió.", [], null, null);
    volatile bool propia;   // la revisión en curso la lanzó este botón (él mismo copia al final)
    public Estado Actual { get { lock (lk) return actual with { UltimaLectura = Fecha(Ultima()) }; } }
    void Paso(string p) { lock (lk) actual = actual with { Paso = p, Mensaje = p }; }

    static string? Fecha(DateTime? d) => d?.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'");
    DateTime? Ultima() { try { return rev.UltimoOk(); } catch { return null; } }

    /* Pide la actualización. Devuelve null si arrancó (o ya estaba en curso) y el motivo si no se puede. */
    public async Task<string?> Pedir(string por, CancellationToken ct)
    {
        lock (lk)
        {
            if (actual.EnCurso) return null;
            actual = new(true, "Revisando…", Fecha(DateTime.UtcNow), null, null, "Revisando…", [], por, null);
        }
        var ultima = Ultima();
        var leer = ultima == null || DateTime.UtcNow - ultima.Value >= Reciente;
        if (leer && !rev.EnCurso)
        {
            var no = !cfg.Activo ? "La lectura de HISTORIAN03 está desactivada en esta instalación."
                : gob.PausaHasta is { } h ? $"Las consultas a HISTORIAN03 están en pausa hasta las {h.ToLocalTime():HH:mm} ({Gobernador.FallasParaPausa} fallas seguidas). Pruebe después."
                : !(responde = await RevisionCatalogo.Responde(cfg, gob, ct)).Value ? "HISTORIAN03 no responde. ¿Está conectada la VPN?"
                : null;
            if (no != null) { lock (lk) actual = actual with { EnCurso = false, Paso = "", Fin = Fecha(DateTime.UtcNow), Ok = false, Mensaje = no }; return no; }
        }
        _ = Task.Run(() => Correr(por, leer));
        return null;
    }

    async Task Correr(string por, bool leer)
    {
        var nuevos = Array.Empty<string>(); var partes = new List<string>(); var ok = true; int? corrida = null; CopiaHecha[] copias = [];
        try
        {
            if (rev.EnCurso)
            {
                // Ya hay una revisión corriendo (la diaria o «Revisar ahora»): se espera a que termine, sin lanzar otra.
                Paso("Leyendo HISTORIAN03 (ya había una lectura en curso)…");
                var hasta = DateTime.UtcNow.AddMinutes(10);
                while (rev.EnCurso && DateTime.UtcNow < hasta) await Task.Delay(2000);
                partes.Add("HISTORIAN03 se acaba de leer.");
                corrida = UltimaCorrida();
            }
            else if (leer)
            {
                Paso("Leyendo HISTORIAN03…");
                var antes = Vigentes();
                propia = true;
                try { corrida = (await rev.Ejecutar(por, CancellationToken.None)).Corrida; } finally { propia = false; }
                nuevos = Vigentes().Except(antes, StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).Take(50).ToArray();
                partes.Add(nuevos.Length == 0 ? "HISTORIAN03 leído: no hay tags nuevos." : $"HISTORIAN03 leído: {nuevos.Length} tag{(nuevos.Length == 1 ? "" : "s")} nuevo{(nuevos.Length == 1 ? "" : "s")}.");
            }
            else
            {
                var u = Ultima();
                var min = u == null ? 0 : (int)Math.Max(1, Math.Round((DateTime.UtcNow - u.Value).TotalMinutes));
                partes.Add($"HISTORIAN03 se leyó hace {min} min: no se vuelve a leer todavía (mínimo {(int)Reciente.TotalMinutes} min entre lecturas).");
            }
            Paso("Copiando a los gestores de verificación…");
            var (okc, msg, hechas) = await CopiarTodo();
            ok &= okc; partes.AddRange(msg); copias = [.. hechas];
            if (corrida is int c) GuardarCopias(c, hechas);
        }
        catch (Exception e) { ok = false; partes.Add("No se pudo: " + e.Message); Log?.LogWarning("Buscar tags nuevos (pedido por {p}): {m}", por, e.Message); }
        finally
        {
            lock (lk) actual = actual with { EnCurso = false, Paso = "", Fin = Fecha(DateTime.UtcNow), Ok = ok, Mensaje = string.Join(" ", partes), Nuevos = nuevos, Corrida = corrida, Copias = copias };
        }
    }

    /* Lo llama toda revisión que termina bien. Si la lanzó este botón, no hace nada: el botón copia al final. */
    public async Task AlTerminarRevision(ResultadoRevision r)
    {
        if (propia) return;
        var (_, _, hechas) = await CopiarTodo();
        GuardarCopias(r.Corrida, hechas);
    }

    async Task<(bool, List<string>, List<CopiaHecha>)> CopiarTodo()
    {
        var ok = true; var l = new List<string>(); var hechas = new List<CopiaHecha>();
        foreach (var (nombre, copiar) in Copias)
        {
            try { var (o, m, n, f) = await copiar(); ok &= o; l.Add($"{nombre}: {m}"); hechas.Add(new(nombre, o, n, f)); }
            catch (Exception e) { ok = false; l.Add($"{nombre}: no se pudo copiar ({e.Message})."); hechas.Add(new(nombre, false, 0, 0)); }
        }
        Log?.LogInformation("Copia de tags a los gestores tras leer HISTORIAN03: {m}", string.Join(" ", l));
        return (ok, l, hechas);
    }

    /* 30-12-2026: lo que llegó a Temperatura y Presión queda en el resumen de la lectura (ingesta.corrida.resumen → "copias"),
       para el modal de novedades. Si ya había (la revisión copió y después el botón volvió a copiar), se suman. */
    void GuardarCopias(int corrida, List<CopiaHecha> hechas)
    {
        try
        {
            using var c = new SqlConnection(conexionGestor); c.Open();
            using var t = c.BeginTransaction();
            string? texto;
            using (var k = new SqlCommand("SELECT resumen FROM ingesta.corrida WITH (UPDLOCK) WHERE id = @id", c, t))
            { k.Parameters.AddWithValue("@id", corrida); texto = k.ExecuteScalar() as string; }
            var resumen = (texto == null ? null : System.Text.Json.Nodes.JsonNode.Parse(texto) as System.Text.Json.Nodes.JsonObject) ?? new();
            var previas = (resumen["copias"] as System.Text.Json.Nodes.JsonArray)?.OfType<System.Text.Json.Nodes.JsonObject>()
                .ToDictionary(x => (string?)x["nombre"] ?? "", x => x) ?? new();
            foreach (var h in hechas)
            {
                if (previas.TryGetValue(h.Nombre, out var p))
                { p["nuevos"] = ((int?)p["nuevos"] ?? 0) + h.Nuevos; p["fuera"] = ((int?)p["fuera"] ?? 0) + h.Fuera; p["ok"] = h.Ok && ((bool?)p["ok"] ?? true); }
                else previas[h.Nombre] = new() { ["nombre"] = h.Nombre, ["ok"] = h.Ok, ["nuevos"] = h.Nuevos, ["fuera"] = h.Fuera };
            }
            resumen["copias"] = new System.Text.Json.Nodes.JsonArray(previas.Values.Select(x => (System.Text.Json.Nodes.JsonNode)x.DeepClone()).ToArray());
            using (var k = new SqlCommand("UPDATE ingesta.corrida SET resumen = @r WHERE id = @id", c, t))
            { k.Parameters.AddWithValue("@r", resumen.ToJsonString()); k.Parameters.AddWithValue("@id", corrida); k.ExecuteNonQuery(); }
            t.Commit();
        }
        catch (Exception e) { Log?.LogWarning("No se guardó en la lectura {c} lo copiado a los gestores: {m}", corrida, e.Message); }
    }

    int? UltimaCorrida()
    {
        try
        {
            using var c = new SqlConnection(conexionGestor); c.Open();
            using var k = new SqlCommand("SELECT MAX(id) FROM ingesta.corrida WHERE tarea = @t AND resultado = 'ok'", c);
            k.Parameters.AddWithValue("@t", RevisionCatalogo.Tarea);
            return k.ExecuteScalar() is int n ? n : null;
        }
        catch { return null; }
    }

    /* ---- Indicador de conexión de la cabecera (16-12-2026) ----
       Una sola comprobación por minuto para todo TRAZA (no una por pantalla): ¿responde HISTORIAN03 (puerto 1433, VPN)? */
    bool? responde; DateTime? comprobado;
    public (string Conexion, string? Comprobado, string? PausaHasta) Conexion()
    {
        var c = !cfg.Activo ? "desactivado" : actual.EnCurso || rev.EnCurso ? "leyendo" : gob.PausaHasta != null ? "pausa"
            : responde == true ? "conectado" : responde == false ? "desconectado" : "comprobando";
        return (c, Fecha(comprobado), Fecha(gob.PausaHasta));
    }
    public async Task Vigilar(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { if (cfg.Activo && gob.PausaHasta == null) { responde = await RevisionCatalogo.Responde(cfg, gob, ct); comprobado = DateTime.UtcNow; } }
            catch (OperationCanceledException) { return; } catch { responde = false; comprobado = DateTime.UtcNow; }
            try { await Task.Delay(TimeSpan.FromMinutes(1), ct); } catch (OperationCanceledException) { return; }
        }
    }
    /* Tags nuevos: los que recibieron su TG- en los últimos días (sirve para la revisión diaria y para el botón). */
    public List<(string Tid, DateTime Asignado, string? Nombre, string? Central, string? Unidad)> Recientes(int dias)
    {
        var l = new List<(string, DateTime, string?, string?, string?)>();
        using var c = new SqlConnection(conexionGestor); c.Open();
        using var k = new SqlCommand("SELECT TOP 200 t.tid, t.asignado, h.nombre, cl.central, cl.unidad FROM catalogo.tag t LEFT JOIN catalogo.tag_historian h ON h.num = t.num LEFT JOIN catalogo.clasificacion cl ON cl.num = t.num WHERE t.asignado >= DATEADD(day, -@d, SYSUTCDATETIME()) ORDER BY t.asignado DESC, t.num DESC", c);
        k.Parameters.AddWithValue("@d", dias);
        using var r = k.ExecuteReader(); while (r.Read()) l.Add((r.GetString(0), DateTime.SpecifyKind(r.GetDateTime(1), DateTimeKind.Utc), r.IsDBNull(2) ? null : r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4)));
        return l;
    }

    HashSet<string> Vigentes()
    {
        var s = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var c = new SqlConnection(conexionGestor); c.Open();
        using var k = new SqlCommand("SELECT nombre FROM catalogo.tag_historian WHERE estado = 'vigente' AND sistema = 0", c);
        using var r = k.ExecuteReader(); while (r.Read()) s.Add(r.GetString(0));
        return s;
    }
}
