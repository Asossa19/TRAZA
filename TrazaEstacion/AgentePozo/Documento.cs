// TRAZA Estación · Agente del pozo · Documento de la prueba (JSON «formato 2» que recibe Gestor CT en /ct/api/pruebas).
// El armado es el de GestorCT\Estacion\GestorCT.cs, Registro.PruebaTerminada (commit 261a819), SIN CAMBIOS en campos, orden,
// redondeos, tolerancias ni veredicto. Así el servidor recibe exactamente el mismo formato que de la Estación anterior.
// [agente] Lo único distinto: aquí solo se arma y se guarda en la bandeja (Bandeja.cs); el Excel, las observaciones del técnico,
// el envío y la huella final los hace el portal, como antes los hacía el Registro.
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

public static class Documento
{
    public static readonly string Version = typeof(Documento).Assembly.GetName().Version?.ToString(3) ?? "2.0.0";
    public static readonly JsonSerializerOptions OpEnvio = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower, DefaultIgnoreCondition = JsonIgnoreCondition.Never };
    static readonly CultureInfo CI = CultureInfo.InvariantCulture;
    static double? N(double v) => double.IsFinite(v) ? Math.Round(v, 6) : null;
    static readonly Dictionary<string, (double a, double b)> Tol = new() { ["AA"] = (0.10, 0.0017), ["A"] = (0.15, 0.002), ["B"] = (0.30, 0.005), ["C"] = (0.60, 0.01), ["Estándar"] = (1.0, 0.015) };   // «Estándar»: clase interna de Coopelesca, menos exigente que C
    static string Iso(DateTime d) => new DateTimeOffset(d).ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", CI);
    static string Limpio(string s) { var r = new string(s.Select(ch => char.IsLetterOrDigit(ch) || ch is '_' or '-' ? ch : '_').ToArray()); return r.Length > 60 ? r[..60] : r; }

    // Arma el JSON de la prueba y los datos de su entrada en la bandeja (lo que antes iba a EntradaRegistro).
    public static (byte[] bytes, EntradaCerrada e) Armar(PruebaCerrada pc)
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
            id, tipo, momento = t.Momento, tid = t.Libre ? null : t.Tid,
            inicio = Iso(b.Inicio ?? DateTime.Now), fin = Iso(b.Fin ?? DateTime.Now), terminacion, simulada = pc.Simulado,
            estacion = Environment.MachineName, version_estacion = Version,   // [agente] antes ServidorCT.Version
            equipo = new
            {
                fabricante = idn.Length > 0 ? CultureInfo.CurrentCulture.TextInfo.ToTitleCase(idn[0].Trim().ToLowerInvariant()) : "", modelo = idn.ElementAtOrDefault(1)?.Trim(),
                serie = idn.ElementAtOrDefault(2)?.Trim(), firmware = idn.ElementAtOrDefault(3)?.Trim(), idn = pc.Idn,
                sonda_ref = string.IsNullOrEmpty(pc.Ch1Serie) ? null : $"serie {pc.Ch1Serie} ({pc.Ch1Conv})", conversion_ch2 = pc.Ch2Conv,
                incert_ref_k2_c = pc.Ajustes.IncertReferenciaC, simulado = pc.Simulado,
                // Coeficientes de la referencia en el 9143 y avisos de su revisión (van al informe).
                coef_ref = b.CoefReferencia is { } cr ? new { r0 = cr[0], alfa = cr[1], delta = cr[2], beta = cr[3] } : null,
                avisos_ref = b.AvisosReferencia.Count > 0 ? b.AvisosReferencia : null,
                // 11-12-2026: corrección propia del 9143 en la entrada del sensor (ya restada de t_sen; r_sen de cada muestra queda crudo, como lo midió el equipo).
                correccion_ch2 = Pozo.CorreccionPara(pc.Ajustes, pc.Idn) is var cc && cc > 0 ? new { ohm = cc, incert_k2_c = pc.Ajustes.CorreccionCh2IncertC, desde = pc.Ajustes.CorreccionCh2Fecha, origen = pc.Ajustes.CorreccionCh2Origen } : null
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
        // Nombre sugerido del archivo (el portal lo guarda en la carpeta de su ronda, como antes).
        var nombre = $"{inicio:yyyyMMdd_HHmmss}_{Limpio(t.Libre ? (t.Tag ?? "LIBRE") + (t.Perfil.Serie.Length > 0 ? "_" + t.Perfil.Serie : "") : t.Tag ?? "SIN_TAG")}_{id[..8]}{(pc.Simulado ? "_sim" : "")}";
        var e = new EntradaCerrada
        {
            // Prueba libre (fase 3, 28-12-2026): «Tag» lleva su número PL-0001… (el portal lo guarda como número de la libre, sin tag).
            Id = id, Nombre = nombre, Inicio = inicio, Fin = b.Fin, Tid = t.Libre ? null : t.Tid, Tag = t.Tag, Central = t.Central,
            Sensor = t.Perfil.Serie.Length > 0 ? $"{t.Perfil.Nombre} · {t.Perfil.Serie}" : t.Perfil.Nombre, Tipo = tipo, Momento = t.Momento, Resultado = resultado, Terminacion = terminacion,
            Simulada = pc.Simulado, Hash = hash, Bytes = bytes.Length, NPuntos = puntos.Count, NMuestras = pc.Muestras.Count,
            Tecnico = t.Tecnico, TecnicoNombre = t.TecnicoNombre ?? t.Tecnico, Descripcion = t.Descripcion,
            FueraRonda = t.FueraRonda, MotivoFueraRonda = t.MotivoFueraRonda, Ronda = t.Ronda, Libre = t.Libre
        };
        // Una prueba detenida o interrumpida no está completa: no se puede enviar ni aprobar. Se guarda (por trazabilidad: JSON y Excel
        // con lo que alcanzó a medir) y queda descartada automáticamente. [agente] Aquí solo se marca; el portal la registra así.
        if (terminacion != "completa")
        {
            e.OrigenDescarte = b.Fase == "detenido" ? "detenida" : "interrumpida";
            e.MotivoDescarte = (b.Fase == "detenido" ? "Detenida por el técnico" : "Interrumpida: " + b.Mensaje) + $" ({puntos.Count} de {b.Puntos.Length} puntos registrados).";
        }
        return (bytes, e);
    }
}
