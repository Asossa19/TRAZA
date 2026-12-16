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
    public List<(string Nombre, Func<Task<(bool Ok, string Mensaje)>> Copiar)> Copias { get; } = new();

    public sealed record Estado(bool EnCurso, string Paso, string? Inicio, string? Fin, bool? Ok, string Mensaje, string[] Nuevos, string? Por, string? UltimaLectura);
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
        var nuevos = Array.Empty<string>(); var partes = new List<string>(); var ok = true;
        try
        {
            if (rev.EnCurso)
            {
                // Ya hay una revisión corriendo (la diaria o «Revisar ahora»): se espera a que termine, sin lanzar otra.
                Paso("Leyendo HISTORIAN03 (ya había una lectura en curso)…");
                var hasta = DateTime.UtcNow.AddMinutes(10);
                while (rev.EnCurso && DateTime.UtcNow < hasta) await Task.Delay(2000);
                partes.Add("HISTORIAN03 se acaba de leer.");
            }
            else if (leer)
            {
                Paso("Leyendo HISTORIAN03…");
                var antes = Vigentes();
                propia = true;
                try { await rev.Ejecutar(por, CancellationToken.None); } finally { propia = false; }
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
            var (okc, msg) = await CopiarTodo();
            ok &= okc; partes.AddRange(msg);
        }
        catch (Exception e) { ok = false; partes.Add("No se pudo: " + e.Message); Log?.LogWarning("Buscar tags nuevos (pedido por {p}): {m}", por, e.Message); }
        finally
        {
            lock (lk) actual = actual with { EnCurso = false, Paso = "", Fin = Fecha(DateTime.UtcNow), Ok = ok, Mensaje = string.Join(" ", partes), Nuevos = nuevos };
        }
    }

    /* Lo llama toda revisión que termina bien. Si la lanzó este botón, no hace nada: el botón copia al final. */
    public async Task AlTerminarRevision() { if (!propia) await CopiarTodo(); }

    async Task<(bool, List<string>)> CopiarTodo()
    {
        var ok = true; var l = new List<string>();
        foreach (var (nombre, copiar) in Copias)
        {
            try { var (o, m) = await copiar(); ok &= o; l.Add($"{nombre}: {m}"); }
            catch (Exception e) { ok = false; l.Add($"{nombre}: no se pudo copiar ({e.Message})."); }
        }
        Log?.LogInformation("Copia de tags a los gestores tras leer HISTORIAN03: {m}", string.Join(" ", l));
        return (ok, l);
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
