using System.Globalization;
using System.Text;
using System.Text.Json;

namespace TrazaEstacion.Agente754;

/// <summary>
/// Operaciones con el Fluke 754 por dpclnk3.dll. Una operación a la vez (cerrojo) y todas en el mismo hilo (HiloDpc).
/// Reglas:
///  - Subir solo usa comandos de lectura.
///  - Antes de bajar SIEMPRE se sube y se respalda la memoria (resultados incluidos) en datos\respaldos.
///  - Bajar reescribe toda la memoria de tareas y la librería termina con «mc r», que borra los resultados:
///    si hay resultados, se exige AceptarBorrarResultados.
///  - Nunca hay reintentos automáticos ni operaciones en bucle por cuenta propia.
/// </summary>
public sealed class Fluke754 : IDisposable
{
    readonly ConfigAgente cfg;
    readonly ILogger<Fluke754> log;
    readonly HiloDpc hilo = new();
    readonly SemaphoreSlim cerrojo = new(1, 1);
    volatile string? operacion;
    Instrumento? ultimo;
    DateTime? ultimaOperacion;
    string? ultimoError;

    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true, NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals };

    public Fluke754(ConfigAgente cfg, ILogger<Fluke754> log) { this.cfg = cfg; this.log = log; }

    public string RutaDll => Path.Combine(cfg.CarpetaDll, "dpclnk3.dll");
    // «auto»: el COM del cable del 754 (USB VID_0F7E PID_9009), buscado en el registro cada vez; null si no está conectado.
    string? Puerto => TrazaEstacion.Comun.PuertosUsb.Resolver(cfg.Puerto, TrazaEstacion.Comun.PuertosUsb.Fluke754);
    string CarpetaRespaldos => Path.Combine(cfg.Datos, "respaldos");

    public object Estado() => new
    {
        proceso32Bits = !Environment.Is64BitProcess,
        dll = RutaDll,
        dllExiste = File.Exists(RutaDll),
        puerto = Puerto ?? cfg.Puerto,          // con «auto», el COM detectado del cable del 754 (o «auto» si no está conectado)
        puertoAuto = string.Equals(cfg.Puerto, "auto", StringComparison.OrdinalIgnoreCase),
        ocupado = operacion != null,
        operacion,
        instrumento = ultimo,
        ultimaOperacion,
        ultimoError,
    };

    // ------------------------------------------------------------------ operaciones públicas

    public Task<Instrumento> Identificar() => Exclusivo("identificar", () =>
    {
        Abrir();
        try { return LeerIdentidad(); } finally { Dpc.DPC3close(); }
    });

    /// <summary>Sube toda la memoria (solo lectura). Si hay resultados, los respalda en disco.</summary>
    public Task<Memoria754> Subir() => Exclusivo("subir", () =>
    {
        var m = LeerMemoria(SubirMemoria());
        if (m.Resultados.Count > 0) m.Respaldo = Respaldar(m, "subida");
        return m;
    });

    /// <summary>Diagnóstico: entradas de un mapa de la librería (por ejemplo «loop»). No habla con el 754; requiere una subida previa.</summary>
    public Task<List<object>> Mapa(string nombre) => Exclusivo("mapa", () =>
    {
        var lista = new List<object>();
        for (int i = 0; i < 500; i++)
        {
            var n = new byte[64]; var alt = new byte[64];
            if (Dpc.MAP3iEntry(nombre, i, out int codigo, n, 32, alt, 32) != 0) break;
            lista.Add(new { indice = i, codigo, nombre = Txt(n), alterno = Txt(alt) });
        }
        return lista;
    });

    public IEnumerable<object> Respaldos()
    {
        if (!Directory.Exists(CarpetaRespaldos)) return [];
        return new DirectoryInfo(CarpetaRespaldos).GetDirectories().OrderByDescending(d => d.Name)
            .Select(d => (object)new { nombre = d.Name, fecha = d.CreationTime, ruta = d.FullName });
    }

    /// <summary>Arma las tareas y, si no es simulación, las baja al 754. Siempre respalda la memoria antes.</summary>
    public Task<ResultadoBajada> Bajar(SolicitudBajada s)
    {
        var tareas = Validar(s);   // errores de datos: antes de tocar el equipo
        return Exclusivo(s.Simular ? "armar" : "bajar", () =>
        {
            var id = SubirMemoria();
            var antes = LeerMemoria(id);
            var r = new ResultadoBajada { Instrumento = id, Simulado = s.Simular };
            r.Respaldo = antes.Respaldo = Respaldar(antes, s.Simular ? "antes-de-armar" : "antes-de-bajar");

            // También cuenta como repetida la versión vieja con «G1-» del mismo nombre (cargada antes del 10-12-2026).
            var repetidas = antes.Tareas.Select(x => x.Nombre).Where(n => tareas.Any(t => n.Equals(NombreTarea(t), StringComparison.OrdinalIgnoreCase) || n.Equals("G1-" + NombreTarea(t), StringComparison.OrdinalIgnoreCase))).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (repetidas.Count > 0 && !s.Reemplazar)
                throw new ConflictoException($"Ya existe en el 754: {string.Join(", ", repetidas)}. Puede reemplazarla (se quita la vieja y se baja la nueva) o borrarla en el 754 (memoria de tareas).");
            if (!s.Simular && antes.Resultados.Count > 0 && !s.AceptarBorrarResultados)
                throw new ConflictoException($"El 754 tiene {antes.Resultados.Count} resultado(s). Quedaron respaldados en {r.Respaldo}, pero bajar tareas los borra: " +
                                             "envíelos primero y luego confirme con aceptarBorrarResultados.");

            // MEM3dump (en el respaldo) deja la memoria de la librería en un estado en que leer un grupo recién armado
            // provoca una violación de acceso (2026-12-06). Por eso se vuelve a subir la memoria limpia antes de armar.
            var id2 = SubirMemoria();
            if (id2.Serie != id.Serie) throw new ConflictoException($"Cambió el 754 conectado ({id.Serie} → {id2.Serie}) durante la operación.");
            Dpc.MEM3ngroups(1, out int n0);
            if (n0 != antes.Tareas.Count) throw new ConflictoException("La memoria de tareas del 754 cambió durante la operación; vuelva a intentarlo.");
            bool restaurada = false;
            int quedanAntes = n0;
            if (repetidas.Count > 0)
            {
                // Reemplazar (10-12-2026): la librería no borra tareas. Se vuelca la memoria de la PC, se sacan del volcado los grupos
                // repetidos y se vuelve a cargar (MEM3clear + MEM3restore). El 754 no se toca hasta la bajada, que reescribe toda la memoria de tareas.
                var quitar = antes.Tareas.Where(t => repetidas.Contains(t.Nombre, StringComparer.OrdinalIgnoreCase)).Select(t => t.Grupo).ToHashSet();
                var quedan = antes.Tareas.Where(t => !quitar.Contains(t.Grupo)).Select(t => t.Nombre).ToList();
                var dir = Path.Combine(r.Respaldo!, "sin-reemplazadas");
                Directory.CreateDirectory(dir);
                Chk("MEM3dump", Dpc.MEM3dump(dir));
                FiltrarVolcado(dir, quitar);
                Dpc.MEM3clear();
                Chk("MEM3restore", Dpc.MEM3restore(dir));
                restaurada = true;
                Dpc.MEM3ngroups(1, out n0);
                // Después de MEM3restore los grupos no traen nombre (MEM3groupDir lo saca del directorio de la subida): se comprueba la cantidad.
                if (n0 != quedan.Count)
                    throw new ConflictoException($"No se pudo quitar la tarea vieja (quedaron {n0} de {quedan.Count} esperadas). El 754 no se tocó.");
                r.TareasReemplazadas = repetidas;
                quedanAntes = n0;
                log.LogWarning("Reemplazo: se quitan de la memoria {Tareas} (grupos {Grupos}) antes de bajar", string.Join(", ", repetidas), string.Join(",", quitar));
            }
            foreach (var t in tareas)
            {
                int g = t.Tipo == "presostato" ? ArmarPresostato(t) : ArmarTransmisor(t);
                log.LogInformation("Armada {Nombre} ({Tipo}) en el grupo {G}", NombreTarea(t), t.Tipo, g);
            }
            var presentes = (repetidas.Count > 0 ? antes.Tareas.Where(x => !repetidas.Contains(x.Nombre, StringComparer.OrdinalIgnoreCase)) : antes.Tareas).Select(x => x.Nombre).Concat(tareas.Select(NombreTarea));
            var rellenos = Rellenar(presentes);
            Dpc.MEM3ngroups(1, out int n1);
            // MEM3groupDir no da el nombre de un grupo que todavía no se ha bajado (repite uno viejo): se usa el nombre armado.
            for (int g = n0; g < n1; g++)
            {
                // Después de MEM3dump, leer un grupo recién armado puede tumbar el proceso (ver arriba): con reemplazo solo se informa el nombre.
                var gt = restaurada ? new GrupoTarea { Grupo = g } : LeerGrupoTarea(g);
                if (g - n0 < tareas.Count) gt.Nombre = NombreTarea(tareas[g - n0]);
                else if (g - n0 - tareas.Count < rellenos.Count) gt.Nombre = rellenos[g - n0 - tareas.Count];
                r.TareasArmadas.Add(gt);
            }
            if (s.Simular)
            {
                // Diagnóstico (10-12-2026): se vuelca lo armado en respaldo\\armado para comparar los átomos con los de DPCTrack2.
                var arm = Path.Combine(r.Respaldo!, "armado"); Directory.CreateDirectory(arm);
                int rd = Dpc.MEM3dump(arm); if (rd != 0) log.LogWarning("MEM3dump de lo armado devolvió {R}", rd);
                log.LogInformation("Armadas {N} tareas (simulación, no se escribió en el 754); volcado en {Dir}", tareas.Count, arm); return r;
            }

            log.LogWarning("Bajando {N} tareas al 754 {Serie}; se borran {R} resultados (respaldo {Dir})", tareas.Count, id.Serie, antes.Resultados.Count, r.Respaldo);
            r.ResultadosBorrados = antes.Resultados.Count;
            r.Validacion = BajarMemoria();

            // Verificación: subir de nuevo y comprobar que las tareas quedaron en el 754.
            var despues = LeerMemoria(SubirMemoria());
            r.TareasEnEl754 = despues.Tareas.Select(t => t.Nombre).ToList();
            r.Verificado = tareas.All(t => r.TareasEnEl754.Count(x => x.Equals(NombreTarea(t), StringComparison.OrdinalIgnoreCase)) == 1)
                           && r.TareasEnEl754.Count == quedanAntes + tareas.Count;
            return r;
        });
    }

    /// <summary>
    /// Quita tareas del 754 por su nombre (10-12-2026). Igual que «Reemplazar»: respaldo, volcado de la memoria, se sacan los grupos
    /// (FiltrarVolcado corre las referencias a estrategias), MEM3restore y se baja la memoria completa. Exige la serie del 754 esperado.
    /// Limpiar (10-12-2026, para empezar o cerrar una ronda): sin nombres solo se borran los resultados (se vuelven a bajar las mismas
    /// tareas); con «todas» se quitan además todas las tareas (queda solo el grupo 0, las estrategias del 754). Exige aceptarBorrarResultados.
    /// </summary>
    public Task<object> Quitar(SolicitudQuitar q)
    {
        var nombres = (q.Nombres ?? []).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        bool soloResultados = nombres.Count == 0 && !q.Todas;
        if (string.IsNullOrWhiteSpace(q.Serie)) throw new ArgumentException("Indique la serie del 754 (para no tocar otro equipo).");
        return Exclusivo(q.Simular ? "probar-quitar" : soloResultados ? "borrar-resultados" : "quitar", () =>
        {
            var id = SubirMemoria();
            if (!string.Equals(id.Serie, q.Serie.Trim(), StringComparison.OrdinalIgnoreCase))
                throw new ConflictoException($"El 754 conectado es el {id.Serie}, no el {q.Serie}. No se tocó.");
            var antes = LeerMemoria(id);
            var respaldo = antes.Respaldo = Respaldar(antes, q.Simular ? "antes-de-probar-quitar" : "antes-de-quitar");
            var faltan = nombres.Where(n => !antes.Tareas.Any(t => t.Nombre.Equals(n, StringComparison.OrdinalIgnoreCase))).ToList();
            if (faltan.Count > 0) throw new ConflictoException($"No están en el 754: {string.Join(", ", faltan)}. No se tocó.");
            if (!q.Simular && antes.Resultados.Count > 0 && !q.AceptarBorrarResultados)
                throw new ConflictoException($"El 754 tiene {antes.Resultados.Count} resultado(s). Quedaron respaldados en {respaldo}, pero bajar la memoria los borra: " +
                                             "envíelos primero y luego confirme con aceptarBorrarResultados.");
            var quitar = antes.Tareas.Where(t => t.Grupo > 0 && (q.Todas || nombres.Contains(t.Nombre, StringComparer.OrdinalIgnoreCase))).Select(t => t.Grupo).ToHashSet();
            if (q.Todas) nombres = antes.Tareas.Where(t => quitar.Contains(t.Grupo)).Select(t => t.Nombre).ToList();
            if (soloResultados && antes.Resultados.Count == 0) return (object)new { simulado = q.Simular, respaldo, quitar = nombres, grupos = quitar, quedan = antes.Tareas.Count, resultadosBorrados = 0, nada = true };
            int esperadas = antes.Tareas.Count - quitar.Count;

            var id2 = SubirMemoria();   // memoria limpia de la librería (ver Bajar)
            if (id2.Serie != id.Serie) throw new ConflictoException($"Cambió el 754 conectado ({id.Serie} → {id2.Serie}) durante la operación.");
            var dir = Path.Combine(respaldo!, "sin-quitadas");
            Directory.CreateDirectory(dir);
            Chk("MEM3dump", Dpc.MEM3dump(dir));
            FiltrarVolcado(dir, quitar);
            Dpc.MEM3clear();
            Chk("MEM3restore", Dpc.MEM3restore(dir));
            Dpc.MEM3ngroups(1, out int n0);
            if (n0 != esperadas) throw new ConflictoException($"No se pudieron quitar las tareas (quedaron {n0} de {esperadas} esperadas). El 754 no se tocó.");
            if (q.Simular) { Dpc.MEM3clear(); return (object)new { simulado = true, respaldo, quitar = nombres, grupos = quitar.OrderBy(g => g), quedan = n0, resultados = antes.Resultados.Count }; }

            log.LogWarning("Limpiando el 754 {Serie}: se quitan {Tareas} (grupos {Grupos}); se borran {R} resultados (respaldo {Dir})",
                id.Serie, string.Join(", ", nombres), string.Join(",", quitar.OrderBy(g => g)), antes.Resultados.Count, respaldo);
            Rellenar(antes.Tareas.Where(t => !quitar.Contains(t.Grupo)).Select(t => t.Nombre));
            Dpc.MEM3ngroups(1, out int nFinal); esperadas = nFinal;
            var validacion = BajarMemoria();
            var despues = LeerMemoria(SubirMemoria());
            var enEl754 = despues.Tareas.Select(t => t.Nombre).ToList();
            bool ok = enEl754.Count == esperadas && despues.Resultados.Count == 0 && (q.Todas ? enEl754.All(x => x == "Estrategias" || x.StartsWith(PrefijoRelleno, StringComparison.OrdinalIgnoreCase)) : !enEl754.Any(x => nombres.Contains(x, StringComparer.OrdinalIgnoreCase)));
            return (object)new { simulado = false, respaldo, quitar = nombres, grupos = quitar.OrderBy(g => g), resultadosBorrados = antes.Resultados.Count, validacion, tareasEnEl754 = enEl754, verificado = ok };
        });
    }

    // ------------------------------------------------------------------ infraestructura

    async Task<T> Exclusivo<T>(string nombre, Func<T> f)
    {
        if (!await cerrojo.WaitAsync(0)) throw new OcupadoException(operacion);
        operacion = nombre;
        try
        {
            var r = await hilo.Ejecutar(f);
            ultimoError = null;
            return r;
        }
        catch (Exception ex) when (ex is not ConflictoException)
        {
            ultimoError = ex.Message;
            log.LogError(ex, "Falló la operación {Op}", nombre);
            throw;
        }
        finally
        {
            operacion = null;
            ultimaOperacion = DateTime.Now;
            cerrojo.Release();
        }
    }

    /// <summary>
    /// Texto de un buffer de la DLL hasta el primer NUL. El 754 entrega UTF-8 («Calibración», símbolos de flecha en
    /// las estrategias); si los bytes no son UTF-8 válido, se leen como Latin-1.
    /// </summary>
    static string Txt(byte[] b)
    {
        int n = Array.IndexOf(b, (byte)0);
        if (n < 0) n = b.Length;
        try { return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(b, 0, n); }
        catch (DecoderFallbackException) { return Encoding.Latin1.GetString(b, 0, n); }
    }

    static void Chk(string que, int r)
    {
        if (r != 0) throw new InvalidOperationException($"{que} devolvió {r}");
    }

    void Abrir()
    {
        var com = Puerto ?? throw new InvalidOperationException("No se detectó el cable USB del 754 (Puerto = auto): conéctelo y enciéndalo.");
        int r = Dpc.DPC3open(cfg.Baudios, @"\\.\" + com, cfg.TimeoutMs, cfg.Reintentos);
        if (r != 0)
            throw new InvalidOperationException($"No se pudo abrir el 754 en {com} (DPC3open={r}, error de comunicación {Dpc.DPC3getCommError()}). " +
                                                "Revise que esté encendido, conectado por USB y que ningún otro programa (DPCTrack2) esté usando el puerto.");
    }

    Instrumento LeerIdentidad()
    {
        var m = new byte[64]; var s = new byte[64]; var f = new byte[64];
        Chk("DPC3get7XX", Dpc.DPC3get7XX(m, 16, s, 10, f, 40, IntPtr.Zero));
        return ultimo = new Instrumento(Txt(m).Trim(), Txt(s).Trim(), Txt(f).Trim());
    }

    /// <summary>MEM3clear + mapas + subida completa (comandos de lectura). Deja la memoria del 754 en la memoria de la PC.</summary>
    Instrumento SubirMemoria()
    {
        Dpc.MEM3clear();
        Abrir();
        try
        {
            var id = LeerIdentidad();
            Chk("DPC3mapStart", Dpc.DPC3mapStart(out int n));
            for (int i = 0; n > 0; i++) { if (i > 100_000) throw new InvalidOperationException("La lectura de mapas no termina."); Chk("DPC3mapStep", Dpc.DPC3mapStep(out n)); }
            Chk("DPC3uplStart", Dpc.DPC3uplStart(out n));
            for (int i = 0; n > 0; i++) { if (i > 100_000) throw new InvalidOperationException("La subida no termina."); Chk("DPC3uplStep", Dpc.DPC3uplStep(out n)); }
            return id;
        }
        finally { Dpc.DPC3close(); }
    }

    /// <summary>Baja TODA la memoria de tareas de la PC al 754 (ds, mc p, mg/ma/mbp/mv/mf; la librería manda mc r al final).</summary>
    List<string> BajarMemoria()
    {
        var avisos = new List<string>();
        Abrir();
        try
        {
            Chk("DPC3dnlStart", Dpc.DPC3dnlStart(out int n));
            log.LogInformation("Bajada: {N} elementos", n);
            int rest, i = 0;
            do
            {
                Chk("DPC3dnlStep", Dpc.DPC3dnlStep(out rest, out int t, out int g, out int a));
                var msg = new byte[256];
                int rv = Dpc.DPC3validate(t, g, a, out int e1, out int e2, msg, 255);
                string txt = Txt(msg);
                if (rv != 0 || e1 != 0 || e2 != 0 || txt.Length > 0) avisos.Add($"validar {t},{g},{a}: r={rv} e1={e1} e2={e2} {txt}".Trim());
                if (++i > 100_000) throw new InvalidOperationException("La bajada no termina.");
            } while (rest > 0);
        }
        finally { Dpc.DPC3close(); }
        return avisos;
    }

    string Respaldar(Memoria754 m, string motivo)
    {
        var dir = Path.Combine(CarpetaRespaldos, $"{m.Instrumento?.Serie ?? "754"}_{DateTime.Now:yyyyMMdd_HHmmss}_{motivo}");
        var volcado = Path.Combine(dir, "volcado");
        Directory.CreateDirectory(volcado);
        m.Respaldo = dir;
        File.WriteAllText(Path.Combine(dir, "memoria.json"), JsonSerializer.Serialize(m, Json), new UTF8Encoding(false));
        int r = Dpc.MEM3dump(volcado);
        if (r != 0) log.LogWarning("MEM3dump devolvió {R} en {Dir}", r, volcado);
        log.LogInformation("Respaldo de la memoria del 754: {Dir} ({N} resultados)", dir, m.Resultados.Count);
        return dir;
    }

    /// <summary>
    /// Saca grupos de tareas de un volcado de MEM3dump (prc.dir/prc.sav, texto ASCII con CRLF). En prc.sav cada grupo empieza con
    /// «group …»; en prc.dir con «N: …» (y sus átomos « k: …»). Los grupos que quedan se renumeran desde 0.
    /// </summary>
    public static void FiltrarVolcado(string dir, ISet<int> quitar)
    {
        var sav = Path.Combine(dir, "prc.sav"); var pdir = Path.Combine(dir, "prc.dir");
        var salida = new StringBuilder(); int g = -1; bool plantilla = false;
        foreach (var l0 in File.ReadAllLines(sav, Encoding.Latin1))
        {
            var l = l0;
            if (l.StartsWith("group ", StringComparison.Ordinal)) g++;
            else if (plantilla && l.Length >= 20 && (g < 0 || !quitar.Contains(g)))
            {
                // Plantilla de calibración (átomo 1405, 10-12-2026): los bytes 6-7 son el grupo de la estrategia de puntos (big-endian).
                // Al quitar grupos los de después se renumeran, así que la referencia se corre igual; el grupo 0 (estrategias del 754) no cambia.
                int ge = Convert.ToInt32(l.Substring(12, 4), 16);
                if (l.Substring(0, 2) == "01" && ge > 0)
                {
                    if (quitar.Contains(ge)) throw new ConflictoException($"La tarea del grupo {g} usa los puntos del grupo {ge}, que se quitaría. El 754 no se tocó.");
                    int nuevoGe = ge - quitar.Count(q => q < ge);
                    if (nuevoGe != ge) l = l[..12] + nuevoGe.ToString("x4") + l[16..];
                }
                // 11-12-2026: el byte 2 es el grupo de la propia tarea (de ahí toma el rango el 754); se pone el que tendrá después de quitar.
                if (l.Substring(0, 2) == "01" && g > 0) l = l[..4] + (g - quitar.Count(q => q < g)).ToString("x2") + l[6..];
            }
            plantilla = l.StartsWith("atom ", StringComparison.Ordinal) && l.Contains(" alias 1405 ", StringComparison.Ordinal);
            if (g < 0 || !quitar.Contains(g)) salida.Append(l).Append("\r\n");
        }
        File.WriteAllText(sav, salida.ToString(), Encoding.Latin1);
        salida.Clear(); g = -1; int nuevo = -1; bool queda = true;
        foreach (var l in File.ReadAllLines(pdir, Encoding.Latin1))
        {
            var m = System.Text.RegularExpressions.Regex.Match(l, @"^(\d+): (.*)$");
            if (m.Success) { g++; queda = !quitar.Contains(g); if (queda) salida.Append(++nuevo).Append(": ").Append(m.Groups[2].Value).Append("\r\n"); continue; }
            if (queda) salida.Append(l).Append("\r\n");
        }
        File.WriteAllText(pdir, salida.ToString(), Encoding.Latin1);
    }

    /// <summary>
    /// Diagnóstico sin el 754: copia un volcado, le saca los grupos indicados, lo carga con MEM3restore y lo vuelve a volcar.
    /// Devuelve las tareas que quedaron y si el segundo volcado es idéntico al filtrado (prueba de ida y vuelta).
    /// </summary>
    public Task<object> ProbarVolcado(string origen, int[] quitar) => Exclusivo("probar-volcado", () =>
    {
        var tmp = Path.Combine(Path.GetTempPath(), "agente754_volcado_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + "_" + Guid.NewGuid().ToString("N")[..6]);
        var a = Path.Combine(tmp, "filtrado"); var b = Path.Combine(tmp, "revolcado");
        Directory.CreateDirectory(a); Directory.CreateDirectory(b);
        foreach (var fi in Directory.GetFiles(origen)) File.Copy(fi, Path.Combine(a, Path.GetFileName(fi)));
        FiltrarVolcado(a, quitar.ToHashSet());
        Dpc.MEM3clear();
        int rr = Dpc.MEM3restore(a);
        Dpc.MEM3ngroups(1, out int nt); Dpc.MEM3ngroups(2, out int nr);
        var tareas = Enumerable.Range(0, nt).Select(g => Grupo(1, g).nombre).ToList();
        int rd = Dpc.MEM3dump(b);
        var iguales = new[] { "prc.dir", "prc.sav", "res.dir", "res.sav" }.ToDictionary(n => n, n =>
            File.Exists(Path.Combine(a, n)) && File.Exists(Path.Combine(b, n)) && File.ReadAllBytes(Path.Combine(a, n)).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(b, n))));
        Dpc.MEM3clear();
        return (object)new { carpeta = tmp, restore = rr, dump = rd, tareas, resultados = nr, iguales };
    });

    // ------------------------------------------------------------------ lectura de la memoria de la PC

    Memoria754 LeerMemoria(Instrumento id)
    {
        var m = new Memoria754 { Instrumento = id };
        Dpc.MEM3ngroups(1, out int nt);
        for (int g = 0; g < nt; g++) m.Tareas.Add(LeerGrupoTarea(g));
        Dpc.MEM3ngroups(2, out int nr);
        for (int g = 0; g < nr; g++) m.Resultados.Add(LeerResultado(g));
        return m;
    }

    static (string nombre, string fecha, int a4) Grupo(int tipo, int g)
    {
        var sb = new byte[64];
        Dpc.MEM3groupDir(tipo, g, out _, out int a4, out _, sb, 33, out _, out short y, out short mo, out short d, out _, out short h, out short mi, out short s);
        string fecha = y > 0 ? $"{y:0000}-{mo:00}-{d:00} {h:00}:{mi:00}:{s:00}" : "";
        return (Txt(sb), fecha, a4);
    }

    static List<AtomoInfo> Atomos(int tipo, int g)
    {
        Dpc.MEM3natoms(tipo, g, out int na);
        var lista = new List<AtomoInfo>();
        for (int a = 0; a < na; a++)
        {
            var sb = new byte[64];
            Dpc.MEM3atomDir(tipo, g, a, out int x4, out int x5, out int x6, sb, 33, out int x9);
            lista.Add(new AtomoInfo(a, Txt(sb), x4, x5, x6, x9));
        }
        return lista;
    }

    static GrupoTarea LeerGrupoTarea(int g)
    {
        var (nombre, fecha, _) = Grupo(1, g);
        var t = new GrupoTarea { Grupo = g, Nombre = nombre, Fecha = fecha, Atomos = Atomos(1, g) };
        // A9 = código del átomo: 1407 datos de la tarea, 1401 estado de ajuste, 1409 estrategia, 1405 calibración (transmisor), 1415 prueba de interruptor.
        t.Tipo = t.Atomos.Any(a => a.A9 == 1405) ? "transmisor" : t.Atomos.Any(a => a.A9 == 1415) ? "presostato" : "otro";
        foreach (var a in t.Atomos.Where(a => a.A9 == 1409))
        {
            var sn = new byte[128]; var pts = new float[999];
            if (Dpc.MEM3strategyDefnInfo(1, g, a.Atomo, sn, 100, out int np, pts, pts.Length) == 0 && np > 0 && np <= pts.Length)
                t.Estrategias.Add(new Estrategia { Nombre = Txt(sn), Puntos = pts[..np] });
        }
        return t;
    }

    static Resultado754 LeerResultado(int g)
    {
        var (nombre, fecha, a4) = Grupo(2, g);
        var r = new Resultado754
        {
            Grupo = g, Nombre = nombre, Fecha = fecha, TipoCrudo = a4,
            Tipo = a4 switch { 102 => "presostato", 100 => "medicion", _ => $"desconocido({a4})" },
        };
        foreach (var info in Atomos(2, g))
        {
            var ar = new AtomoResultado { Info = info };
            var t1 = new byte[260]; var t2 = new byte[260]; var t3 = new byte[260];
            if (Dpc.MEM3instrTagInfo(2, g, info.Atomo, t1, 256, t2, 256, t3, 256) == 0) ar.TagInfo = [Txt(t1), Txt(t2), Txt(t3)];
            if (a4 == 102 && Dpc.MEM3switchTestResultInfo(2, g, info.Atomo, out int s4, out int s5, out int s6, out int s7, out int s8, out int s9) == 0)
                ar.PresostatoInfo = [s4, s5, s6, s7, s8, s9];
            if (Dpc.STA3restore(2, g, info.Atomo, out int nListas) == 0 && nListas > 0) ar.Estado = LeerEstado(nListas);
            r.Atomos.Add(ar);
        }
        // 10-12-2026: un resultado 102 con átomo «Calibración» (1601) y sin datos de presostato es la calibración de un transmisor.
        if (a4 == 102 && r.Atomos.All(a => a.PresostatoInfo == null) && r.Atomos.Any(a => a.Info.A9 == 1601)) r.Tipo = "transmisor";
        return r;
    }

    /// <summary>Recorre todas las cubetas válidas del estado cargado con STA3restore (igual que DPCTrack2).</summary>
    static Dictionary<string, Dictionary<string, Cubeta>> LeerEstado(int nListas)
    {
        var estado = new Dictionary<string, Dictionary<string, Cubeta>>();
        for (int l = 0; l < nListas && l < 64; l++)
        {
            var ln = new byte[64];
            if (Dpc.STA3getBktListName(l, ln, 32) != 0) continue;
            string lista = Txt(ln);
            if (Dpc.STA3getBktListInfo(lista, out int nc) != 0) continue;
            var cubetas = new Dictionary<string, Cubeta>();
            for (int c = 0; c < nc && c < 4096; c++)
            {
                var bn = new byte[260];
                if (Dpc.STA3getBktName(lista, c, bn, 256) != 0) continue;
                string cub = Txt(bn);
                if (Dpc.STA3isValid(lista, cub) != 1) continue;
                Dpc.STA3getType(lista, cub, out int tipo);
                var val = new byte[260]; var uni = new byte[260];
                bool fmt = Dpc.STA3formatValue(lista, cub, 0, val, 256, uni, 256) == 0;
                double? num = Dpc.STA3getFloat(lista, cub, out _, out _, out float f) == 0 && float.IsFinite(f) ? Math.Round(f, 7) : null;
                string? cad = null;
                if (num == null)
                {
                    var sb = new byte[260];
                    if (Dpc.STA3getStr(lista, cub, out _, out _, sb, 256) == 0) cad = Txt(sb);
                    else if (Dpc.STA3getInt(lista, cub, out _, out _, out int iv) == 0) num = iv;
                }
                cubetas[cub] = new Cubeta(tipo, fmt ? Txt(val).Trim() : null, fmt ? Txt(uni).Trim() : null, num, cad);
            }
            estado[lista] = cubetas;
        }
        return estado;
    }

    // ------------------------------------------------------------------ armado de tareas (receta de DPCTrack2, verificada byte a byte el 2026-12-04)

    // 10-12-2026: sin «G1-» (se cortaba en la pantalla del 754); el Portal ya manda el tag corto (desde la unidad).
    /// <summary>
    /// 11-12-2026: el 7096011 da «error 44» al abrir cualquier tarea cuando la memoria tiene pocas tareas (1 a 3 fallan; con 4 o más
    /// abren todas, probado varias veces). Antes de cada bajada se completa hasta <see cref="MinTareas"/> con tareas de relleno «G1-RELLENO#».
    /// </summary>
    public const int MinTareas = 0;   // 11-12-2026 (tarde): ya no hace falta, la causa del error 44 era la plantilla (ver ArmarTransmisor); 0 = sin rellenos.
    public const string PrefijoRelleno = "G1-RELLENO";

    List<string> Rellenar(IEnumerable<string> presentes)
    {
        var usados = new HashSet<string>(presentes, StringComparer.OrdinalIgnoreCase);
        var armadas = new List<string>();
        Dpc.MEM3ngroups(1, out int n);
        for (int k = 1; n - 1 < MinTareas; k++)
        {
            var nombre = PrefijoRelleno + k;
            if (usados.Contains(nombre)) continue;
            ArmarTransmisor(new TareaSpec { Tipo = "transmisor", Tag = nombre, Serie = "", RangoMin = 0, RangoMax = 100, ToleranciaPct = 1, Puntos = [0f, 0.5f, 1f], AlimentarLazo = true });
            armadas.Add(nombre); usados.Add(nombre);
            Dpc.MEM3ngroups(1, out n);
        }
        if (armadas.Count > 0) log.LogInformation("Relleno: se agregan {Tareas} para que el 754 tenga {Min} tareas", string.Join(", ", armadas), MinTareas);
        return armadas;
    }

    static string NombreTarea(TareaSpec t) => t.Tag;

    static List<TareaSpec> Validar(SolicitudBajada s)
    {
        if (s.Tareas.Count == 0) throw new ArgumentException("No hay tareas.");
        if (s.Tareas.Count > 20) throw new ArgumentException("Máximo 20 tareas por bajada.");
        var nombres = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in s.Tareas)
        {
            t.Tipo = (t.Tipo ?? "").Trim().ToLowerInvariant();
            t.Tag = (t.Tag ?? "").Trim();
            t.Serie = (t.Serie ?? "").Trim();
            string q = $"Tarea «{t.Tag}»";
            if (t.Tag.Length == 0) throw new ArgumentException("Falta el tag de una tarea.");
            if (t.Tag.Any(ch => ch < 0x21 || ch > 0x7E)) throw new ArgumentException($"{q}: el tag solo puede tener letras, números y signos ASCII, sin espacios ni tildes.");
            if (NombreTarea(t).Length > 32) throw new ArgumentException($"{q}: el nombre en el 754 («{NombreTarea(t)}») pasa de 32 caracteres.");
            if (t.Serie.Length > 16 || t.Serie.Any(ch => ch < 0x20 || ch > 0x7E)) throw new ArgumentException($"{q}: la serie debe tener hasta 16 caracteres ASCII.");
            if (!nombres.Add(NombreTarea(t))) throw new ArgumentException($"{q} está repetida en la solicitud.");
            switch (t.Tipo)
            {
                case "transmisor":
                    if (t.RangoMin is not { } mn || t.RangoMax is not { } mx || !(mx > mn)) throw new ArgumentException($"{q}: rango inválido (rangoMin < rangoMax, en bar).");
                    if (t.ToleranciaPct is not { } tol || tol <= 0 || tol > 10) throw new ArgumentException($"{q}: toleranciaPct debe estar entre 0 y 10 % del span.");
                    t.Puntos ??= TareaSpec.PuntosPorDefecto;
                    if (t.Puntos.Length < 2 || t.Puntos.Length > 21) throw new ArgumentException($"{q}: entre 2 y 21 puntos.");
                    if (t.Puntos.Any(p => !float.IsFinite(p) || p < 0 || p > 1)) throw new ArgumentException($"{q}: los puntos van en fracción del rango (0 a 1).");
                    break;
                case "presostato":
                    if (t.PuntoDisparo is not { } sp || !float.IsFinite(sp) || sp <= 0) throw new ArgumentException($"{q}: falta el punto de disparo (bar).");
                    if (t.Tolerancia is not { } tp || tp <= 0) throw new ArgumentException($"{q}: falta la tolerancia del disparo (bar).");
                    if (t.BandaMuertaMin is not { } bmn || t.BandaMuertaMax is not { } bmx || bmn < 0 || !(bmx > bmn)) throw new ArgumentException($"{q}: banda muerta inválida (mín. < máx., en bar).");
                    break;
                default:
                    throw new ArgumentException($"{q}: tipo «{t.Tipo}» desconocido (transmisor o presostato).");
            }
        }
        return s.Tareas;
    }

    static void M(string lista, string cub, string v) => Chk($"{lista}/{cub}={v}", Dpc.STA3setMappedOp(lista, cub, v));
    static void F(string lista, string cub, float v) => Chk($"{lista}/{cub}={v.ToString(CultureInfo.InvariantCulture)}", Dpc.STA3setFloatOp(lista, cub, v));
    static void I(string lista, string cub, int v) => Chk($"{lista}/{cub}={v}", Dpc.STA3setIntOp(lista, cub, v));
    static void U(string lista, string cub, string v) => Chk($"{lista}/{cub}={v}", Dpc.STA3setUnitOp(lista, cub, v));

    static int IniciarTarea(TareaSpec t)
    {
        Chk("MEM3startTask", Dpc.MEM3startTask(out _, out int g, NombreTarea(t), $"G1xIT=IxIC={t.Tag}x1034CN=Cliente Fluke"));
        Chk("STA3beginOps", Dpc.STA3beginOps());
        Chk("STA3initOp", Dpc.STA3initOp());
        return g;
    }

    static void GuardarOps(Action ops)
    {
        try
        {
            ops();
            Chk("STA3evalOp", Dpc.STA3evalOp());
            Chk("STA3saveOps", Dpc.STA3saveOps(out _, out _, out _));
        }
        finally { Dpc.STA3freeOps(); }
    }

    /// <summary>Transmisor 4–20 mA: el 754 mide presión (módulo 750P) y corriente; estrategia de puntos que sube y baja.</summary>
    int ArmarTransmisor(TareaSpec t)
    {
        int g = IniciarTarea(t);
        float mn = t.RangoMin!.Value, mx = t.RangoMax!.Value;
        GuardarOps(() =>
        {
            M("root", "mcMode", "Current"); M("root", "scMode", "Pressure"); M("root", "scDamping", "Off"); M("root", "mcDamping", t.AmortiguarMedicion == true ? "On" : "Off"); M("root", "mcMinmax", "Off");
            F("root", "sUutZero", mn); F("root", "sUutFS", mx); F("root", "sZero", mn); F("root", "sFS", mx); F("root", "sRequest", mn);
            M("root", "scScale", "None"); M("root", "mcScale", "None");
            F("root", "mUutZero", 0.004f); F("root", "mUutFS", 0.02f); F("root", "mZero", 0.004f); F("root", "mFS", 0.02f);
            U("root", "defaultPres", "bar");
            // Mapa «loop» del 754: Disabled, Enabled 24V, Enabled 28V (leído con /api/mapa/loop el 2026-12-06).
            // 10-12-2026: con esta receta (mcDamping On) el 754 apagaba el LOOP al abrir la tarea, con 24 V y con 28 V. Una tarea de DPCTrack2 con
            // «Fuente de alimentación de bucle 24 V» lo mantiene. La causa era la plantilla de calibración (ver «var pc» abajo); mcDamping queda Off como DPCTrack2.
            M("root", "loop", t.AlimentarLazo ? (t.VoltajeLazo == "28" ? "Enabled 28V" : "Enabled 24V") : "Disabled");
            M("root", "cError", "Normal");
            F("root", "tol", t.ToleranciaPct!.Value);
        });
        var pts = t.Puntos!;
        // Nombre propio de la estrategia (10-12-2026): la librería REUTILIZA una estrategia que ya esté en la memoria con el mismo nombre
        // (con «CST11» enlazó la de otra tarea, grupo 3) aunque sus puntos sean otros. Con un nombre por tarea y puntos, la estrategia
        // queda dentro del grupo de la tarea y FiltrarVolcado puede correr la referencia al reemplazar.
        var huella = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(Encoding.UTF8.GetBytes(NombreTarea(t) + "|" + string.Join(";", pts.Select(p => p.ToString("R", System.Globalization.CultureInfo.InvariantCulture))))))[..6];
        // 11-12-2026: la estrategia propia dentro del grupo de la tarea hace que el 754 dé «error 44» y que DPCTrack2 falle con
        // «Mem3atomDir: argumento ilegal (123)». Solo se crea si se pide una plantilla explícita (diagnóstico); por defecto la tarea va como las de DPCTrack2.
        int sTipo = 0, sGrupo = 0, sAtomo = 0;
        if (t.PlantillaCal is not { Length: 6 } || t.PlantillaCal[1] != 0 || t.PlantillaCal[2] != 0) Chk("MEM3strategyDefn", Dpc.MEM3strategyDefn(out sTipo, out sGrupo, out sAtomo, "S" + huella, pts, pts.Length));
        // Plantilla de calibración (MEM3instrCalTemplate), 10-12-2026, según la traza de DPCTrack2 y pruebas en el 7096011:
        //  - los 3 primeros enteros son la referencia a la estrategia de puntos que devuelve MEM3strategyDefn (tipo, grupo, átomo);
        //    con 0,0 la tarea no tiene estrategia y el 754 usa sus 3 puntos por defecto (0-50-100 %). Antes iba fijo 1,2,2.
        //  - el quinto es el lazo: 8 = el 754 alimenta el lazo (DPCTrack2 con «Fuente de alimentación de bucle 24 V»); con 2 el 754
        //    APAGA el LOOP al abrir la tarea aunque el átomo 1401 diga «Enabled 24V» (G1-PRUEBA-PLANTILLA con 8 lo mantiene).
        // 11-12-2026: la tarea NO se enlaza a su estrategia propia (referencia 0,0). Con la referencia (1, grupo de la tarea, átomo)
        // el 7096011 (fw 1.18) da «error 44» al abrir la tarea (U2_PRESION_SOHR); con 0,0 abre bien (U2_PRESION_SOHR y PRUEBA_SIN_SERIE).
        // Tampoco se guarda la estrategia en el grupo (ver arriba).
        int[] pc = t.PlantillaCal is { Length: 6 } p6 ? p6 : [sTipo, sGrupo, sAtomo, 1, g, 1];   // 11-12-2026 (tarde): el quinto entero es el GRUPO DE LA TAREA, de donde el 754 toma el rango (DPCTrack2: tarea en el grupo 4 → 4, en el 8 → 8). Con 4 fijo todas las tareas mostraban el rango del grupo 4 (160 bar) y, con menos de 4 tareas, «error 44»; con 8, «error 44» si no había grupo 8.
        log.LogInformation("Plantilla de calibración de {Tarea}: {P}", NombreTarea(t), string.Join(",", pc));
        Chk("MEM3instrCalTemplate", Dpc.MEM3instrCalTemplate(out _, out _, out _, pc[0], pc[1], pc[2], pc[3], pc[4], pc[5], 0f, 0f, 0f, NombreTarea(t), t.Serie ?? ""));
        Chk("MEM3endTask", Dpc.MEM3endTask());
        return g;
    }

    /// <summary>Presostato: un límite, disparo y reposición con banda muerta (receta de PRUEBA-PS-01).</summary>
    static int ArmarPresostato(TareaSpec t)
    {
        int g = IniciarTarea(t);
        GuardarOps(() =>
        {
            I("swt", "swtTripDetectDelay", 0);
            M("root", "mcMode", "Trip Cont"); M("root", "scMode", "Pressure"); M("root", "scDamping", "On");
            F("root", "sUutZero", 0); F("root", "sUutFS", 0); F("root", "sZero", 0); F("root", "sFS", 0); F("root", "sRequest", 0);
            U("root", "defaultPres", "bar");
            M("root", "loop", "Disabled");
            F("root", "sIncr", t.Incremento ?? 10f);
            I("swt", "swtNumLimits", 1);
            F("swt", "swtMinDeadband", t.BandaMuertaMin!.Value);
            F("swt", "swtMaxDeadband", t.BandaMuertaMax!.Value);
            F("swt", "swtTolerance", t.Tolerancia!.Value);
            F("swt", "swtSetpoint1", t.PuntoDisparo!.Value);
            I("swt", "swtIsNC1", t.NormalCerrado ? 1 : 0);
            I("swt", "swtIsHigh1", t.Sube ? 1 : 0);
        });
        Chk("MEM3switchTestTemplate", Dpc.MEM3switchTestTemplate(out _, out _, out _, 1, 1, 1, NombreTarea(t), t.Serie ?? ""));
        Chk("MEM3endTask", Dpc.MEM3endTask());
        return g;
    }

    public void Dispose() => hilo.Dispose();
}
