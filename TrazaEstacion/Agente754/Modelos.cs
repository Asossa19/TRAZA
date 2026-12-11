namespace TrazaEstacion.Agente754;

public sealed class ConfigAgente
{
    public string Puerto { get; set; } = "COM3";
    public int Baudios { get; set; } = 9600;
    public int TimeoutMs { get; set; } = 2000;
    public int Reintentos { get; set; } = 3;
    /// <summary>Carpeta donde está dpclnk3.dll (la instalación de DPCTrack2).</summary>
    public string CarpetaDll { get; set; } = @"C:\Program Files (x86)\Fluke\DPCTrack21";
    /// <summary>Carpeta de datos del agente (respaldos de la memoria del 754).</summary>
    public string Datos { get; set; } = "datos";
}

public sealed record Instrumento(string Modelo, string Serie, string Firmware);

/// <summary>Directorio de un átomo tal como lo da MEM3atomDir (los cuatro números van crudos).</summary>
public sealed record AtomoInfo(int Atomo, string Nombre, int A4, int A5, int A6, int A9);

/// <summary>Una cubeta del estado guardado: tipo crudo de la librería, texto y unidad como en la pantalla del 754, y el valor si es numérico.</summary>
public sealed record Cubeta(int Tipo, string? Texto, string? Unidad, double? Valor, string? Cadena);

public sealed class Estrategia
{
    public string Nombre { get; set; } = "";
    public float[] Puntos { get; set; } = [];
}

public sealed class GrupoTarea
{
    public int Grupo { get; set; }
    public string Nombre { get; set; } = "";
    /// <summary>transmisor, presostato u otro (por ejemplo el grupo «Estrategias» que trae el 754).</summary>
    public string Tipo { get; set; } = "otro";
    public string? Fecha { get; set; }
    public List<AtomoInfo> Atomos { get; set; } = [];
    /// <summary>Estrategias (listas de puntos) del grupo: una en cada tarea de transmisor; nueve en el grupo «Estrategias» del 754.</summary>
    public List<Estrategia> Estrategias { get; set; } = [];
}

public sealed class AtomoResultado
{
    public required AtomoInfo Info { get; set; }
    /// <summary>MEM3instrTagInfo: tres textos (en un presostato del 7096011 el tercero es el dueño, «COOPELESCA/U.AUTO»).</summary>
    public string[]? TagInfo { get; set; }
    /// <summary>MEM3switchTestResultInfo crudo (seis enteros), solo en resultados de presostato.</summary>
    public int[]? PresostatoInfo { get; set; }
    /// <summary>Estado guardado: lista de cubetas (root, swt, …) → cubeta → valor. Solo cubetas válidas.</summary>
    public Dictionary<string, Dictionary<string, Cubeta>>? Estado { get; set; }
}

public sealed class Resultado754
{
    public int Grupo { get; set; }
    public string Nombre { get; set; } = "";
    public string Fecha { get; set; } = "";
    /// <summary>Tipo crudo de MEM3groupDir (100 = medición/fuente, 102 = presostato; el de transmisor está por confirmar).</summary>
    public int TipoCrudo { get; set; }
    public string Tipo { get; set; } = "";
    public List<AtomoResultado> Atomos { get; set; } = [];
}

public sealed class Memoria754
{
    public Instrumento? Instrumento { get; set; }
    public DateTime Fecha { get; set; } = DateTime.Now;
    public List<GrupoTarea> Tareas { get; set; } = [];
    public List<Resultado754> Resultados { get; set; } = [];
    /// <summary>Carpeta del respaldo (memoria.json + volcado crudo de MEM3dump), si se hizo.</summary>
    public string? Respaldo { get; set; }
}

/// <summary>Una tarea para bajar al 754. Las presiones van en bar (decisión del 2026-12-04: solo bar).</summary>
public sealed class TareaSpec
{
    /// <summary>"transmisor" (4–20 mA) o "presostato".</summary>
    public string Tipo { get; set; } = "transmisor";
    public string Tag { get; set; } = "";
    public string? Serie { get; set; }

    // Transmisor
    public float? RangoMin { get; set; }
    public float? RangoMax { get; set; }
    /// <summary>Tolerancia en % del span.</summary>
    public float? ToleranciaPct { get; set; }
    /// <summary>Puntos en fracción del rango, en el orden de la prueba (suben y bajan). Por defecto 0-25-50-75-100-75-50-25-0 %.</summary>
    public float[]? Puntos { get; set; }
    /// <summary>El 754 alimenta el lazo de 24 V (decisión del 2026-12-04: sí, para transmisores de 2 hilos).</summary>
    public bool AlimentarLazo { get; set; } = true;
    /// <summary>Diagnóstico del lazo (10-12-2026): voltaje «24» o «28» (por defecto 24, como DPCTrack2), amortiguamiento de la medición
    /// (null = Off, como DPCTrack2) y los 6 enteros de MEM3instrCalTemplate (null = 1,0,0,1,8,1 con lazo, 1,0,0,1,2,1 sin lazo; sin enlazar la estrategia, ver Fluke754.ArmarTransmisor).</summary>
    public string? VoltajeLazo { get; set; }
    public bool? AmortiguarMedicion { get; set; }
    public int[]? PlantillaCal { get; set; }

    // Presostato
    public float? PuntoDisparo { get; set; }
    public float? Tolerancia { get; set; }
    public float? BandaMuertaMin { get; set; }
    public float? BandaMuertaMax { get; set; }
    /// <summary>true = dispara al subir la presión.</summary>
    public bool Sube { get; set; } = true;
    public bool NormalCerrado { get; set; } = true;
    /// <summary>Cubeta sIncr. DPCTrack2 la puso en 10 en su ejemplo; su efecto se confirma con la prueba física.</summary>
    public float? Incremento { get; set; }

    public static readonly float[] PuntosPorDefecto = [0f, 0.25f, 0.5f, 0.75f, 1f, 0.75f, 0.5f, 0.25f, 0f];
}

public sealed class SolicitudBajada
{
    public List<TareaSpec> Tareas { get; set; } = [];
    /// <summary>true = solo arma las tareas en la PC y las describe; no escribe en el 754.</summary>
    public bool Simular { get; set; } = true;
    /// <summary>Bajar tareas borra los resultados del 754 (mc r). Si hay resultados, hay que aceptarlo explícitamente (después de respaldarlos y enviarlos).</summary>
    public bool AceptarBorrarResultados { get; set; }
    /// <summary>Si una tarea ya existe en el 754 con el mismo nombre, se quita la vieja y se baja la nueva (10-12-2026).</summary>
    public bool Reemplazar { get; set; }
}

public sealed class ResultadoBajada
{
    public Instrumento? Instrumento { get; set; }
    public bool Simulado { get; set; }
    public string? Respaldo { get; set; }
    public int ResultadosBorrados { get; set; }
    public List<GrupoTarea> TareasArmadas { get; set; } = [];
    public List<string> Validacion { get; set; } = [];
    /// <summary>Tareas que ya estaban en el 754 con el mismo nombre y se quitaron para bajar las nuevas (Reemplazar).</summary>
    public List<string> TareasReemplazadas { get; set; } = [];
    /// <summary>Nombres de las tareas que quedaron en el 754, leídos de nuevo después de bajar.</summary>
    public List<string>? TareasEnEl754 { get; set; }
    public bool? Verificado { get; set; }
}

public sealed class OcupadoException(string? operacion) : Exception($"El agente del 754 está ocupado ({operacion ?? "otra operación"}). Espere a que termine.");
public sealed class ConflictoException(string mensaje) : Exception(mensaje);
public sealed record DiagVolcado(string Carpeta, int[]? Quitar);

/// <summary>Quitar tareas del 754 por su nombre (10-12-2026). La serie es obligatoria para no tocar otro 754.</summary>
public sealed class SolicitudQuitar
{
    public List<string>? Nombres { get; set; }
    public string Serie { get; set; } = "";
    /// <summary>true = solo prueba en la PC (volcado, filtro y restore); no escribe en el 754.</summary>
    public bool Simular { get; set; } = true;
    public bool AceptarBorrarResultados { get; set; }
    /// <summary>Quitar todas las tareas (queda el grupo 0). Sin nombres y sin «todas» solo se borran los resultados.</summary>
    public bool Todas { get; set; }
}
