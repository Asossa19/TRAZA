// Gestor CT · Estación · Calibración del propio pozo (Fluke 9143), fase 1: VERIFICACIÓN Y CARACTERIZACIÓN.
// No escribe ninguna constante del 9143: solo las lee ("como se encontró") para dejarlas registradas.
//
// Procedimiento (Fluke 914X Technical Guide, sección 7.5, tablas 14–16; y EURAMET cg-13):
//   · Exactitud: puntos 33, 100, 200, 275, 350 °C subiendo y luego bajando (el extremo una sola vez). En cada punto: esperar a que
//     el pozo esté estable, remojo de 30 min y 40 lecturas cada 20 s de la referencia (CH1) y de la indicación (pantalla).
//     Desviación = indicación − referencia (cg-13). Límite Fluke ±0,2 °C.
//   · Estabilidad: 2σ de las lecturas de la referencia (límites tabla 16) y rango en 30 min (cg-13).
//   · Gradiente axial: en 33, 100, 200, 350 °C se sube la sonda 40 mm (la mueve el operador), remojo y lecturas: dt = t(40) − t(0).
//   · Histéresis: |subiendo − bajando| en cada punto (límite 0,03 °C).
//   · Incertidumbre (k = 2) por punto, modelo cg-13: referencia (certificado), lectora CH1 (especificación), resolución, repetibilidad,
//     estabilidad, histéresis, homogeneidad axial, diferencia radial y carga (especificación de Fluke cuando no se mide).
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

public class ConfigCalibracion
{
    public string Puntos { get; set; } = "33; 100; 200; 275; 350";
    public bool IdaYVuelta { get; set; } = true;
    public double RemojoMin { get; set; } = 30;          // Fluke: 30 min en cada punto
    public int Lecturas { get; set; } = 40;              // Fluke: 40 lecturas
    public double IntervaloS { get; set; } = 20;         // Fluke: cada 20 s
    public double TimeoutMin { get; set; } = 60;         // espera máxima para que el pozo se estabilice en un punto
    public bool Gradiente { get; set; } = true;
    public string PuntosGradiente { get; set; } = "33; 100; 200; 350";
    public double GradienteMm { get; set; } = 40;
    public double GradienteRemojoMin { get; set; } = 30;
    public bool SondaElementoCorto { get; set; }         // false: gradiente medido con la propia referencia (elemento > 5 mm)
    public string Inserto { get; set; } = "";
    public string Agujero { get; set; } = "";
    public double? AmbienteC { get; set; }
    public string Notas { get; set; } = "";
    public string AlTerminar { get; set; } = "apagar";    // "apagar" o "mantener"

    static double[] Lista(string s) => s.Split([';', ',', ' ', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries)
        .Select(x => double.Parse(x.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture)).Distinct().OrderBy(x => x).ToArray();
    public double[] ListaPuntos() => Lista(Puntos);
    public double[] ListaGradiente() => Gradiente ? Lista(PuntosGradiente) : [];

    public void Validar(double min, double max)
    {
        double[] p, g;
        try { p = ListaPuntos(); g = ListaGradiente(); } catch { throw new ArgumentException("Puntos de calibración inválidos (use números separados por ';')."); }
        if (p.Length < 2 || p.Length > 12) throw new ArgumentException("Use entre 2 y 12 puntos de calibración.");
        foreach (var x in p.Concat(g))
            if (x < min || x > max) throw new ArgumentException($"El punto {x} °C está fuera de los límites de consigna configurados ({min}–{max} °C). " +
                "Para calibrar hasta 350 °C, suba el límite máximo en Equipo → Comunicación y metrología.");
        if (g.Any(x => !p.Any(y => Math.Abs(x - y) < 0.01))) throw new ArgumentException("Los puntos de gradiente deben ser también puntos de calibración.");
        if (RemojoMin < 1 || RemojoMin > 120 || GradienteRemojoMin < 1 || GradienteRemojoMin > 120) throw new ArgumentException("Remojo entre 1 y 120 min.");
        if (Lecturas < 10 || Lecturas > 200) throw new ArgumentException("Entre 10 y 200 lecturas por punto.");
        if (IntervaloS < 2 || IntervaloS > 120) throw new ArgumentException("Intervalo entre lecturas de 2 a 120 s.");
        if (TimeoutMin < 5 || TimeoutMin > 240) throw new ArgumentException("Espera máxima por punto entre 5 y 240 min.");
        if (GradienteMm is < 10 or > 80) throw new ArgumentException("Altura del gradiente entre 10 y 80 mm.");
        if (AmbienteC is double a && (a < 0 || a > 50)) throw new ArgumentException("Temperatura ambiente inválida.");
        Inserto = (Inserto ?? "").Trim(); Agujero = (Agujero ?? "").Trim(); Notas = (Notas ?? "").Trim();
        if (Inserto.Length > 80 || Agujero.Length > 80 || Notas.Length > 1000) throw new ArgumentException("Inserto, agujero o notas demasiado largos.");
        if (AlTerminar is not ("apagar" or "mantener")) AlTerminar = "apagar";
    }
}

// Un paso del plan: lectura de exactitud (sonda al fondo) o de gradiente (sonda subida PosicionMm).
public record PasoCal(int N, string Tipo, double Consigna, string Sentido, double PosicionMm);

// Resultado de un paso. Desviacion = indicación (pantalla) − referencia (CH1), con lecturas tomadas cada IntervaloS.
public record LecturaCal(int N, string Tipo, double Consigna, string Sentido, double PosicionMm, DateTime Inicio, DateTime Estable, DateTime Fin,
    int Lecturas, double Indicacion, double Referencia, double Desviacion, double DesvEstDif, double IncertA,
    double DesvEstRef, double DosSigmaRef, double RangoRef30Min, double MinutosRango);

public class EstadoCalibracion
{
    public bool Activo { get; set; }
    public string? Id { get; set; }
    public string Fase { get; set; } = "inactivo";   // inactivo, operador, estabilizando, remojo, registrando, terminado, detenido, error
    public string Mensaje { get; set; } = "";
    public string? Pregunta { get; set; }             // instrucción al operador; la calibración espera su confirmación
    public DateTime? Inicio { get; set; }
    public DateTime? Fin { get; set; }
    public DateTime? Hasta { get; set; }              // fin estimado del remojo o del registro en curso
    public int Actual { get; set; } = -1;
    public List<PasoCal> Pasos { get; set; } = [];
    public List<LecturaCal> Lecturas { get; set; } = [];
    public ConfigCalibracion? Config { get; set; }
}

public sealed partial class Pozo
{
    EstadoCalibracion cal = new();
    CancellationTokenSource? ctsCal;
    TaskCompletionSource? confirmacion;
    public bool Calibrando => cal.Activo;
    public Ajustes AjustesActuales => aj;
    public EstadoCalibracion Calibracion() => cal;
    public event Action<JsonObject>? CalibracionTerminada;

    static double NumUltimo(string s)
    {
        var m = Regex.Matches(s ?? "", @"[-+]?\d+(?:\.\d+)?(?:[eE][-+]?\d+)?");
        return m.Count > 0 && double.TryParse(m[^1].Value, NumberStyles.Float, CI, out var v) ? v : double.NaN;
    }

    /* Constantes de calibración del 9143 y coeficientes de la sonda de referencia cargados en el equipo. SOLO LECTURA.
       Un comando que el equipo no soporta no responde (timeout): queda como null y se limpia la cola de errores. */
    static readonly (string clave, string cmd)[] ConsultasConstantes =
    [
        ("temp1", "SOUR:SENS:CAL:PAR1?"), ("temp2", "SOUR:SENS:CAL:PAR2?"), ("temp3", "SOUR:SENS:CAL:PAR3?"),
        ("grad1", "SOUR:SENS:CAL:GRAD1?"), ("grad2", "SOUR:SENS:CAL:GRAD2?"), ("grad3", "SOUR:SENS:CAL:GRAD3?"),
        ("cal_date_unit", "CAL:DATE:UNIT?"), ("ref1c0", "SENS1:CAL:PAR1?"), ("ref1c100", "SENS1:CAL:PAR2?"), ("cal_date_mod", "CAL:DATE:MOD?"),
        ("ref_r0", "CALC1:CONV:PAR:VAL? R0"), ("ref_alfa", "CALC1:CONV:PAR:VAL? AL"), ("ref_delta", "CALC1:CONV:PAR:VAL? DE"), ("ref_beta", "CALC1:CONV:PAR:VAL? BE"),
    ];
    public async Task<JsonObject> LeerConstantes()
    {
        if (tr == null) throw new InvalidOperationException("Conecte el pozo para leer sus constantes.");
        var o = new JsonObject { ["leidas"] = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", CI), ["idn"] = idn, ["ref_serie"] = ch1Serie, ["ref_conversion"] = ch1Conv };
        await bus.WaitAsync();
        try
        {
            if (tr == null) throw new InvalidOperationException("No hay conexión con el pozo.");
            var fallas = 0;
            foreach (var (clave, cmd) in ConsultasConstantes)
            {
                try { var r = tr.Consultar(cmd); o[clave] = clave.StartsWith("cal_date") ? r.Trim() : NumUltimo(r) is double v && !double.IsNaN(v) ? v : null; }
                catch (TimeoutException) { o[clave] = null; fallas++; }
            }
            if (fallas > 0) try { for (var i = 0; i < 20 && !tr.Consultar("SYST:ERR?").StartsWith("0"); i++) { } } catch (TimeoutException) { }
        }
        finally { bus.Release(); }
        return o;
    }

    public static List<PasoCal> PlanCalibracion(ConfigCalibracion c)
    {
        var p = c.ListaPuntos(); var g = c.ListaGradiente();
        var pasos = new List<PasoCal>();
        foreach (var x in p)
        {
            pasos.Add(new PasoCal(pasos.Count + 1, "exactitud", x, "sube", 0));
            if (g.Any(y => Math.Abs(y - x) < 0.01)) pasos.Add(new PasoCal(pasos.Count + 1, "gradiente", x, "sube", c.GradienteMm));
        }
        if (c.IdaYVuelta) foreach (var x in p.Reverse().Skip(1)) pasos.Add(new PasoCal(pasos.Count + 1, "exactitud", x, "baja", 0));
        return pasos;
    }

    public void IniciarCalibracion(ConfigCalibracion c)
    {
        if (tr == null) throw new InvalidOperationException("Conecte el pozo antes de iniciar la calibración.");
        if (barrido.Activo) throw new InvalidOperationException("Hay una prueba en curso: termínela antes de calibrar el pozo.");
        if (cal.Activo) throw new InvalidOperationException("Ya hay una calibración en curso.");
        if (!proceso) throw new InvalidOperationException("La calibración necesita la sonda de referencia en el canal 1 (electrónica de proceso -P), y no se detecta.");
        c.Validar(aj.ConsignaMinC, aj.ConsignaMaxC);
        var pasos = PlanCalibracion(c);
        cal = new EstadoCalibracion { Activo = true, Id = Guid.NewGuid().ToString("D"), Fase = "operador", Inicio = DateTime.Now, Pasos = pasos, Config = c };
        NuevaSesion();   // la calibración tiene su propio archivo de sesión con todas las muestras
        ctsCal = new CancellationTokenSource();
        var ct = ctsCal.Token;
        _ = Task.Run(() => EjecutarCalibracion(c, pasos, ct));
        Aviso("info", $"Calibración del pozo iniciada: {pasos.Count} pasos");
        Publicar("estado", Estado());
    }
    public void DetenerCalibracion() { if (cal.Activo) ctsCal?.Cancel(); }
    public void ConfirmarOperador()
    {
        if (!cal.Activo || confirmacion == null) throw new InvalidOperationException("La calibración no está esperando una confirmación.");
        confirmacion.TrySetResult();
    }

    async Task Operador(string pregunta, CancellationToken ct)
    {
        confirmacion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        cal.Fase = "operador"; cal.Pregunta = pregunta; cal.Mensaje = pregunta; cal.Hasta = null;
        Publicar("estado", Estado());
        Aviso("warn", "Calibración: " + pregunta);
        using (ct.Register(() => confirmacion.TrySetCanceled()))
            await confirmacion.Task;
        confirmacion = null; cal.Pregunta = null;
    }

    async Task Esperar(string fase, string mensaje, double segundos, CancellationToken ct)
    {
        cal.Fase = fase; cal.Mensaje = mensaje; cal.Hasta = DateTime.Now.AddSeconds(segundos);
        Publicar("estado", Estado());
        await Task.Delay(TimeSpan.FromSeconds(segundos), ct);
    }

    async Task EjecutarCalibracion(ConfigCalibracion c, List<PasoCal> pasos, CancellationToken ct)
    {
        JsonObject? constantes = null;
        var terminacion = "completa";
        try
        {
            constantes = await LeerConstantes();   // "como se encontró": queda en el registro aunque no se ajuste nada
            await Operador($"Verifique antes de empezar: sonda de referencia (CH1) insertada HASTA EL FONDO{(c.Agujero.Length > 0 ? $" del agujero {c.Agujero}" : "")}" +
                $"{(c.Inserto.Length > 0 ? $", inserto {c.Inserto}" : "")}, pozo encendido al menos 30 min y ambiente entre 13 y 33 °C.", ct);
            await FijarCalentamiento(true);
            double pos = 0;
            for (var i = 0; i < pasos.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var p = pasos[i];
                cal.Actual = i;
                if (Math.Abs(p.PosicionMm - pos) > 0.1)
                {
                    await Operador(p.PosicionMm > pos
                        ? $"Gradiente a {p.Consigna:0.##} °C: suba la sonda de referencia {p.PosicionMm:0} mm desde el fondo (marque el vástago) y confirme."
                        : "Vuelva a bajar la sonda de referencia HASTA EL FONDO del agujero y confirme.", ct);
                    pos = p.PosicionMm;
                    if (tr is global::Simulador s) s.PosicionReferencia(pos);
                }
                Muestra? u; lock (lk) u = buf.Count > 0 ? buf[^1] : null;
                var inicio = DateTime.Now;
                if (u == null || Math.Abs(u.Consigna - p.Consigna) > 1e-6)
                {
                    cal.Fase = "estabilizando"; cal.Hasta = null; cal.Mensaje = $"Paso {i + 1}/{pasos.Count}: llevando el pozo a {p.Consigna:0.##} °C";
                    await FijarConsigna(p.Consigna);
                    Publicar("estado", Estado());
                }
                var estable = await EsperarEstable(p.Consigna, new ConfigBarrido { Criterio = "ambos", EsperarSensor = false, TimeoutMin = c.TimeoutMin }, ct);
                var remojo = (p.Tipo == "gradiente" ? c.GradienteRemojoMin : c.RemojoMin) * 60;
                await Esperar("remojo", $"Paso {i + 1}/{pasos.Count}: {p.Consigna:0.##} °C estable; remojo de {remojo / 60:0} min" +
                    (p.Tipo == "gradiente" ? $" con la sonda a {p.PosicionMm:0} mm" : ""), remojo, ct);
                double tIni; lock (lk) tIni = buf.Count > 0 ? buf[^1].T : 0;
                await Esperar("registrando", $"Paso {i + 1}/{pasos.Count}: {c.Lecturas} lecturas cada {c.IntervaloS:0} s a {p.Consigna:0.##} °C", c.Lecturas * c.IntervaloS, ct);
                cal.Lecturas.Add(Lectura(p, c, tIni, inicio, estable));
                Publicar("estado", Estado());
            }
            cal.Fase = "terminado"; cal.Mensaje = "Calibración terminada: revise los resultados y envíe el registro al servidor.";
            Aviso("ok", cal.Mensaje);
            if (c.AlTerminar == "apagar") try { await FijarCalentamiento(false); } catch (Exception ex) { Aviso("error", "No se pudo apagar el calentamiento: " + ex.Message); }
        }
        catch (OperationCanceledException) { terminacion = "detenida por el técnico"; cal.Fase = "detenido"; cal.Mensaje = "Calibración detenida por el técnico."; Aviso("warn", cal.Mensaje); }
        catch (Exception ex) { terminacion = "interrumpida: " + ex.Message; cal.Fase = "error"; cal.Mensaje = "Calibración interrumpida: " + ex.Message; Aviso("error", cal.Mensaje); }
        finally
        {
            cal.Activo = false; cal.Fin = DateTime.Now; cal.Hasta = null; cal.Pregunta = null; confirmacion = null;
            if (cal.Lecturas.Count > 0)
                try { CalibracionTerminada?.Invoke(Paquete(c, constantes, terminacion)); }
                catch (Exception ex) { Aviso("error", "No se pudo guardar la calibración: " + ex.Message); }
            Publicar("estado", Estado());
        }
    }

    // Estadística de un paso con lecturas tomadas cada IntervaloS (como pide el procedimiento) sobre las muestras del registro.
    LecturaCal Lectura(PasoCal p, ConfigCalibracion c, double tIni, DateTime inicio, DateTime estable)
    {
        List<Muestra> todo; lock (lk) todo = [.. buf];
        var w = todo.Where(x => x.T > tIni && !double.IsNaN(x.Temp) && !double.IsNaN(x.Ref)).ToList();
        var sel = new List<Muestra>();
        foreach (var m in w) if (sel.Count == 0 || m.T >= sel[^1].T + c.IntervaloS * 0.95) sel.Add(m);
        if (sel.Count < 3) throw new InvalidOperationException($"Sin lecturas suficientes de la referencia a {p.Consigna:0.##} °C (¿sonda CH1 conectada?).");
        var n = sel.Count;
        var ind = sel.Average(x => x.Temp); var rf = sel.Average(x => x.Ref);
        var dif = sel.Select(x => x.Temp - x.Ref).ToList(); var dm = dif.Average();
        var sd = Math.Sqrt(dif.Sum(d => (d - dm) * (d - dm)) / (n - 1));
        var sdRef = Math.Sqrt(sel.Sum(x => (x.Ref - rf) * (x.Ref - rf)) / (n - 1));
        // Estabilidad cg-13: rango de la referencia en al menos 30 min con el pozo estable (remojo + registro).
        var fin = todo.Count > 0 ? todo[^1].T : 0;
        var w30 = todo.Where(x => x.T >= Math.Max(fin - 1800, fin - (c.Lecturas * c.IntervaloS + (p.Tipo == "gradiente" ? c.GradienteRemojoMin : c.RemojoMin) * 60)) && !double.IsNaN(x.Ref)).ToList();
        var rango = w30.Count > 1 ? w30.Max(x => x.Ref) - w30.Min(x => x.Ref) : 0;
        var min = w30.Count > 1 ? (w30[^1].T - w30[0].T) / 60 : 0;
        return new LecturaCal(p.N, p.Tipo, p.Consigna, p.Sentido, p.PosicionMm, inicio, estable, DateTime.Now, n,
            Math.Round(ind, 4), Math.Round(rf, 4), Math.Round(dm, 4), Math.Round(sd, 5), Math.Round(sd / Math.Sqrt(n), 5),
            Math.Round(sdRef, 5), Math.Round(2 * sdRef, 5), Math.Round(rango, 4), Math.Round(min, 1));
    }

    // Paquete de la calibración (JSON en snake_case, igual que las pruebas): datos del equipo, configuración, constantes leídas,
    // lecturas por paso y todas las muestras de la sesión (para las gráficas y la trazabilidad).
    JsonObject Paquete(ConfigCalibracion c, JsonObject? constantes, string terminacion)
    {
        var op = Registro.OpcionesEnvio;
        var idnP = idn.Split(',');
        List<Muestra> todas; lock (lk) todas = [.. buf];
        var o = new JsonObject
        {
            ["id"] = cal.Id, ["tipo"] = "calibracion_pozo", ["formato"] = 1, ["alcance"] = "verificacion",
            ["inicio"] = Iso(cal.Inicio ?? DateTime.Now), ["fin"] = Iso(cal.Fin ?? DateTime.Now), ["terminacion"] = terminacion, ["simulada"] = aj.Simulado,
            ["estacion"] = Environment.MachineName, ["version_estacion"] = ServidorCT.Version,
            ["equipo"] = new JsonObject
            {
                ["idn"] = idn, ["fabricante"] = idnP.ElementAtOrDefault(0)?.Trim(), ["modelo"] = idnP.ElementAtOrDefault(1)?.Trim(),
                ["serie"] = idnP.ElementAtOrDefault(2)?.Trim(), ["firmware"] = idnP.ElementAtOrDefault(3)?.Trim()
            },
            ["config"] = JsonSerializer.SerializeToNode(c, op),
            ["constantes"] = constantes ?? new JsonObject(),
            ["pasos"] = JsonSerializer.SerializeToNode(cal.Pasos, op),
            ["lecturas"] = JsonSerializer.SerializeToNode(cal.Lecturas, op),
            ["muestras"] = new JsonArray(todas.Where((_, i) => i % 2 == 0 || todas.Count < 4000)   // cada 4 s si la sesión es larga
                .Select(m => (JsonNode)new JsonObject { ["t"] = m.T, ["hora"] = Iso(m.Hora), ["bloque"] = R(m.Temp), ["consigna"] = R(m.Consigna), ["t_ref"] = R(m.Ref) }).ToArray()),
        };
        return o;
    }
    static string Iso(DateTime d) => new DateTimeOffset(d).ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", CI);
    static double? R(double v) => double.IsFinite(v) ? Math.Round(v, 4) : null;
}

/* =====================================================================================
   Evaluación de la calibración: límites de Fluke e incertidumbre (EURAMET cg-13). Es estática y se aplica al paquete + patrón.
   ===================================================================================== */
public static class EvaluacionCalibracion
{
    // Especificaciones del 9143 (Technical Guide, tabla 2, tabla 3 y tablas 15–16), interpoladas linealmente entre puntos.
    static readonly (double t, double v)[] LimEstab2s = [(33, 0.020), (100, 0.020), (200, 0.020), (275, 0.025), (350, 0.030)];
    static readonly (double t, double v)[] LimAxial40 = [(33, 0.04), (100, 0.08), (200, 0.10), (350, 0.20)];
    static readonly (double t, double v)[] EspRadial = [(33, 0.01), (200, 0.015), (350, 0.02)];
    static readonly (double t, double v)[] EspLectoraCh1 = [(0, 0.015), (50, 0.020), (150, 0.025), (200, 0.030), (350, 0.040)];
    const double LimExactitud = 0.2, LimHisteresis = 0.03, EspCarga = 0.015, ResolucionPantalla = 0.01;
    static double Interp((double t, double v)[] tab, double t)
    {
        if (t <= tab[0].t) return tab[0].v;
        if (t >= tab[^1].t) return tab[^1].v;
        for (var i = 1; i < tab.Length; i++)
            if (t <= tab[i].t) return tab[i - 1].v + (tab[i].v - tab[i - 1].v) * (t - tab[i - 1].t) / (tab[i].t - tab[i - 1].t);
        return tab[^1].v;
    }
    static double? D(JsonNode? n) => n is JsonValue v && v.TryGetValue<double>(out var d) && double.IsFinite(d) ? d : null;
    static double Rd(double v, int d = 4) => Math.Round(v, d);

    // Coeficientes CVD cargados en el 9143 contra los del certificado del patrón.
    public static JsonObject Coeficientes(JsonObject constantes, JsonObject? patron)
    {
        var o = new JsonObject();
        bool? todos = patron == null ? null : true;
        foreach (var (k, p) in new[] { ("r0", "ref_r0"), ("alfa", "ref_alfa"), ("delta", "ref_delta"), ("beta", "ref_beta") })
        {
            var eq = D(constantes[p]); var ce = patron == null ? null : D(patron[k]);
            bool? igual = eq is double a && ce is double b ? Math.Abs(a - b) <= 2e-5 * Math.Max(Math.Abs(a), Math.Abs(b)) + 1e-9 : null;
            if (patron != null && igual != true) todos = false;
            o[k] = new JsonObject { ["equipo"] = eq, ["certificado"] = ce, ["coincide"] = igual };
        }
        o["coinciden"] = todos;
        return o;
    }

    public static JsonObject Evaluar(JsonObject paq, JsonObject? patron, double uRefK2PorDefecto)
    {
        var lect = (paq["lecturas"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        var cfg = paq["config"] as JsonObject ?? new JsonObject();
        var corto = cfg["sonda_elemento_corto"]?.GetValue<bool>() ?? false;
        var uRefK2 = D(patron?["u_k2"]) ?? uRefK2PorDefecto;
        var exa = lect.Where(l => (string?)l["tipo"] == "exactitud").ToList();
        var gra = lect.Where(l => (string?)l["tipo"] == "gradiente").ToList();
        var nominales = exa.Select(l => D(l["consigna"])!.Value).Distinct().OrderBy(x => x).ToList();
        // Gradiente medido: dt = t(arriba) − t(fondo) con la referencia, en los puntos donde se midió (la lectura al fondo es la de subida).
        var dts = new List<(double t, double dt)>();
        foreach (var g in gra)
        {
            var t = D(g["consigna"])!.Value;
            var fondo = exa.FirstOrDefault(l => Math.Abs(D(l["consigna"])!.Value - t) < 0.01 && (string?)l["sentido"] == "sube");
            if (fondo != null) dts.Add((t, D(g["referencia"])!.Value - D(fondo["referencia"])!.Value));
        }
        double? DtEn(double t)
        {
            if (dts.Count == 0) return null;
            var o = dts.OrderBy(x => x.t).ToList();
            if (t <= o[0].t) return Math.Abs(o[0].dt);
            if (t >= o[^1].t) return Math.Abs(o[^1].dt);
            for (var i = 1; i < o.Count; i++) if (t <= o[i].t) return Math.Abs(o[i - 1].dt) + (Math.Abs(o[i].dt) - Math.Abs(o[i - 1].dt)) * (t - o[i - 1].t) / (o[i].t - o[i - 1].t);
            return null;
        }
        var puntos = new JsonArray();
        bool okExa = true, okEst = true, okGrad = true, okHist = true;
        double histMax = 0;
        foreach (var t in nominales)
        {
            var sube = exa.FirstOrDefault(l => Math.Abs(D(l["consigna"])!.Value - t) < 0.01 && (string?)l["sentido"] == "sube");
            var baja = exa.FirstOrDefault(l => Math.Abs(D(l["consigna"])!.Value - t) < 0.01 && (string?)l["sentido"] == "baja");
            var ser = new[] { sube, baja }.Where(x => x != null).Select(x => x!).ToList();
            var dev = ser.Average(x => D(x["desviacion"])!.Value);
            var hist = sube != null && baja != null ? Math.Abs(D(sube["desviacion"])!.Value - D(baja["desviacion"])!.Value) : (double?)null;
            var dosS = ser.Max(x => D(x["dos_sigma_ref"]) ?? 0);
            var rango = ser.Max(x => D(x["rango_ref30_min"]) ?? 0);
            var uA = ser.Max(x => D(x["incert_a"]) ?? 0);
            var iDt = dts.FindIndex(x => Math.Abs(x.t - t) < 0.01);
            double? dtMed = iDt >= 0 ? dts[iDt].dt : null;
            var dtUso = DtEn(t);
            var espAx = Interp(LimAxial40, t);
            // Sin sonda de elemento corto el gradiente medido con la referencia subestima: se usa el mayor entre lo medido y la especificación.
            var axial = dtUso is double m ? (corto ? m : Math.Max(m, espAx)) : espAx;
            var comp = new (string nombre, string fuente, double u)[]
            {
                ("Referencia (certificado)", $"U = {uRefK2:0.###} °C, k = 2", uRefK2 / 2),
                ("Lectora CH1 del 9143", $"especificación ±{Interp(EspLectoraCh1, t):0.###} °C, rectangular", Interp(EspLectoraCh1, t) / Math.Sqrt(3)),
                ("Resolución de la pantalla", $"{ResolucionPantalla} °C, rectangular", ResolucionPantalla / (2 * Math.Sqrt(3))),
                ("Repetibilidad", "s/√n de (indicación − referencia)", uA),
                ("Estabilidad", $"rango en 30 min {rango:0.###} °C, rectangular", rango / (2 * Math.Sqrt(3))),
                ("Histéresis", hist is double h ? $"|subiendo − bajando| {h:0.###} °C, rectangular" : "no medida (un solo sentido)", (hist ?? 0) / (2 * Math.Sqrt(3))),
                ("Homogeneidad axial (40 mm)", dtUso is double ? (corto ? $"medida {axial:0.###} °C" : $"máx(medida, especificación) {axial:0.###} °C") : $"especificación {espAx:0.###} °C", axial / Math.Sqrt(3)),
                ("Diferencia entre agujeros", $"especificación ±{Interp(EspRadial, t):0.###} °C", Interp(EspRadial, t) / Math.Sqrt(3)),
                ("Efecto de carga", $"especificación ±{EspCarga} °C", EspCarga / Math.Sqrt(3)),
            };
            var uc = Math.Sqrt(comp.Sum(x => x.u * x.u));
            var limEst = Interp(LimEstab2s, t);
            var cExa = Math.Abs(dev) <= LimExactitud; var cEst = dosS <= limEst; var cHist = hist is not double hh || hh <= LimHisteresis;
            bool? cGrad = dtMed is double gm ? Math.Abs(gm) <= Interp(LimAxial40, t) : null;
            okExa &= cExa; okEst &= cEst; okHist &= cHist; if (cGrad == false) okGrad = false;
            if (hist is double hx) histMax = Math.Max(histMax, hx);
            puntos.Add(new JsonObject
            {
                ["consigna"] = t, ["desviacion_sube"] = sube == null ? null : D(sube["desviacion"]), ["desviacion_baja"] = baja == null ? null : D(baja["desviacion"]),
                ["desviacion"] = Rd(dev), ["correccion"] = Rd(-dev), ["histeresis"] = hist is double h2 ? Rd(h2) : null,
                ["dos_sigma"] = Rd(dosS, 5), ["lim_estabilidad"] = limEst, ["rango_30min"] = Rd(rango), ["gradiente"] = dtMed is double g2 ? Rd(g2) : null,
                ["lim_gradiente"] = Interp(LimAxial40, t), ["lim_exactitud"] = LimExactitud,
                ["u_c"] = Rd(uc, 5), ["U"] = Rd(2 * uc), ["k"] = 2,
                ["presupuesto"] = new JsonArray(comp.Select(x => (JsonNode)new JsonObject { ["fuente"] = x.nombre, ["detalle"] = x.fuente, ["u"] = Rd(x.u, 5) }).ToArray()),
                ["cumple_exactitud"] = cExa, ["cumple_estabilidad"] = cEst, ["cumple_histeresis"] = cHist, ["cumple_gradiente"] = cGrad,
            });
        }
        var completa = (string?)paq["terminacion"] == "completa";
        var conforme = completa && okExa && okEst && okHist && okGrad;
        var limit = new JsonArray();
        if (!corto && gra.Count > 0) limit.Add("Gradiente axial medido con la sonda de referencia (elemento > 5 mm): se toma el mayor entre lo medido y la especificación de Fluke.");
        if (gra.Count == 0) limit.Add("Gradiente axial no medido: se usa la especificación de Fluke.");
        limit.Add("Diferencia entre agujeros y efecto de carga no medidos: se usa la especificación de Fluke.");
        limit.Add("Lectora CH1 no calibrada con resistencias patrón en esta calibración: se usa su especificación.");
        if (patron == null) limit.Add($"Sin certificado del patrón registrado: incertidumbre de la referencia provisional (U = {uRefK2:0.###} °C). Borrador.");
        if (!completa) limit.Add("Calibración incompleta: " + (string?)paq["terminacion"]);
        return new JsonObject
        {
            ["puntos"] = puntos,
            ["criterios"] = new JsonObject
            {
                ["exactitud"] = okExa, ["estabilidad"] = okEst, ["histeresis"] = okHist, ["gradiente"] = gra.Count == 0 ? null : okGrad,
                ["histeresis_max"] = Rd(histMax), ["lim_histeresis"] = LimHisteresis, ["lim_exactitud"] = LimExactitud
            },
            ["conformidad"] = conforme ? "conforme" : "no_conforme",
            ["U_max"] = puntos.Count == 0 ? null : puntos.Max(p => D(p!["U"]) ?? 0),
            ["limitaciones"] = limit,
            ["regla_decision"] = "Aceptación simple: la desviación medida se compara con el límite de Fluke; la incertidumbre se informa aparte.",
        };
    }
}

/* =====================================================================================
   Registro local de calibraciones del pozo (datos\calibraciones): JSON de cada calibración + índice con su estado de envío.
   Al enviar se agrega el patrón y la evaluación, se calcula la huella SHA-256 y el servidor la confirma (acuse).
   ===================================================================================== */
public sealed class EntradaCalibracion
{
    public string Id { get; set; } = "";
    public string Archivo { get; set; } = "";
    public DateTime Inicio { get; set; }
    public DateTime? Fin { get; set; }
    public string Terminacion { get; set; } = "";
    public bool Simulada { get; set; }
    public string Equipo { get; set; } = "";
    public string RefSerie { get; set; } = "";
    public string Estado { get; set; } = "sin_enviar";   // sin_enviar, recibida, rechazada
    public string? Conformidad { get; set; }
    public string? Hash { get; set; }
    public DateTime? Recibida { get; set; }
    public string? Error { get; set; }
}

public sealed class RegistroCalibraciones(string datos, ServidorCT srv, Func<Ajustes> ajustes)
{
    readonly string dir = Path.Combine(datos, "calibraciones");
    readonly object lk = new();
    static readonly JsonSerializerOptions OpIndice = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    List<EntradaCalibracion>? _ind;
    List<EntradaCalibracion> Ind
    {
        get
        {
            if (_ind != null) return _ind;
            Directory.CreateDirectory(dir);
            var f = Path.Combine(dir, "indice.json");
            try { if (File.Exists(f)) _ind = JsonSerializer.Deserialize<List<EntradaCalibracion>>(File.ReadAllText(f), OpIndice); } catch { }
            return _ind ??= [];
        }
    }
    void Guardar() { var f = Path.Combine(dir, "indice.json"); File.WriteAllText(f + ".tmp", JsonSerializer.Serialize(Ind, OpIndice)); File.Move(f + ".tmp", f, true); }
    public List<EntradaCalibracion> Lista() { lock (lk) return Ind.OrderByDescending(e => e.Inicio).ToList(); }

    public void Terminada(JsonObject paq)
    {
        var id = (string)paq["id"]!;
        var inicio = DateTime.Parse((string)paq["inicio"]!, CultureInfo.InvariantCulture);
        var nombre = $"calpozo_{inicio:yyyyMMdd_HHmmss}_{id[..8]}{((bool?)paq["simulada"] == true ? "_sim" : "")}";
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, nombre + ".json"), paq.ToJsonString());
        lock (lk)
        {
            Ind.Add(new EntradaCalibracion
            {
                Id = id, Archivo = nombre, Inicio = inicio, Fin = DateTime.Parse((string)paq["fin"]!, CultureInfo.InvariantCulture), Terminacion = (string?)paq["terminacion"] ?? "",
                Simulada = (bool?)paq["simulada"] == true, Equipo = (string?)paq["equipo"]?["idn"] ?? "", RefSerie = (string?)paq["constantes"]?["ref_serie"] ?? ""
            });
            Guardar();
        }
    }

    JsonObject Leer(string id)
    {
        EntradaCalibracion? e; lock (lk) e = Ind.FirstOrDefault(x => x.Id == id);
        if (e == null) throw new ArgumentException("No existe esa calibración en esta PC.");
        return JsonNode.Parse(File.ReadAllText(Path.Combine(dir, e.Archivo + ".json")))!.AsObject();
    }

    // Patrón registrado en el servidor para la sonda que el 9143 tiene en CH1 (por número de serie).
    async Task<JsonObject?> Patron(string serie)
    {
        if (string.IsNullOrWhiteSpace(serie)) return null;
        var (st, _, b) = await srv.Reenviar("GET", "patrones?serie=" + Uri.EscapeDataString(serie), null);
        if (st != 200) return null;
        var arr = JsonNode.Parse(b) as JsonArray;
        return arr?.OfType<JsonObject>().FirstOrDefault();
    }

    // Paquete con patrón, verificación de coeficientes y evaluación (sin guardar): para el informe y para el envío.
    public async Task<JsonObject> Evaluado(string id)
    {
        var paq = Leer(id);
        var constantes = paq["constantes"] as JsonObject ?? new JsonObject();
        var patron = await Patron((string?)constantes["ref_serie"] ?? "");
        var inicio = DateTime.Parse((string)paq["inicio"]!, CultureInfo.InvariantCulture).Date;
        bool? vigente = patron == null ? null
            : DateTime.TryParse((string?)patron["fecha_cal"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var fc) && DateTime.TryParse((string?)patron["vence"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var fv)
              ? inicio >= fc.Date && inicio <= fv.Date : false;
        var coef = EvaluacionCalibracion.Coeficientes(constantes, patron);
        paq["patron"] = patron?.DeepClone();
        paq["verificacion_patron"] = new JsonObject
        {
            ["registrado"] = patron != null, ["vigente"] = vigente, ["coeficientes"] = coef,
            ["listo"] = patron != null && vigente == true && (bool?)coef["coinciden"] == true
        };
        paq["resultados"] = EvaluacionCalibracion.Evaluar(paq, patron, ajustes().IncertReferenciaC);
        EntradaCalibracion? e; lock (lk) e = Ind.FirstOrDefault(x => x.Id == id);
        paq["estado_local"] = e?.Estado; paq["hash_local"] = e?.Hash;
        return paq;
    }

    // Envío al servidor: solo con el patrón registrado, vigente y con los coeficientes del 9143 iguales a los del certificado
    // (salvo calibraciones simuladas, que se envían marcadas como práctica). La huella del JSON enviado es el acuse.
    public async Task<EntradaCalibracion> Enviar(string id)
    {
        var paq = await Evaluado(id);
        var simulada = (bool?)paq["simulada"] == true;
        var vp = paq["verificacion_patron"]!;
        if (!simulada && (bool?)vp["listo"] != true)
            throw new InvalidOperationException((bool?)vp["registrado"] != true ? "Registre primero el patrón (sonda de referencia y su certificado)."
                : (bool?)vp["vigente"] != true ? "El certificado del patrón no estaba vigente en la fecha de la calibración."
                : "Los coeficientes de la sonda cargados en el 9143 no coinciden con su certificado: corríjalos antes de calibrar.");
        paq.Remove("estado_local"); paq.Remove("hash_local");
        var bytes = Encoding.UTF8.GetBytes(paq.ToJsonString());
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var (st, txt) = await srv.EnviarCalibracion(bytes);
        EntradaCalibracion e; lock (lk) e = Ind.First(x => x.Id == id);
        lock (lk)
        {
            if (st == 200)
            {
                var a = JsonNode.Parse(txt)!;
                if ((string?)a["hash"] != hash) { e.Error = "El acuse del servidor no coincide con la huella enviada."; }
                else { e.Estado = "recibida"; e.Hash = hash; e.Recibida = DateTime.Now; e.Error = null; e.Conformidad = (string?)paq["resultados"]?["conformidad"]; }
            }
            else
            {
                string msg; try { msg = (string?)JsonNode.Parse(txt)?["error"] ?? txt; } catch { msg = txt; }
                e.Error = st == 0 ? msg : $"El servidor rechazó la calibración (HTTP {st}): {msg}";
            }
            Guardar();
        }
        if (e.Error != null) throw new InvalidOperationException(e.Error);
        return e;
    }
}
