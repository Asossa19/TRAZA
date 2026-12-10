// TRAZA Estación · Agente del pozo · Trabajo (tag + sensor + ficha) y prueba cerrada.
// Las clases Trabajo, Ficha, FotoMeta y PruebaCerrada son las de GestorCT\Estacion\GestorCT.cs (commit 261a819), sin cambios.
// Lo nuevo es TrabajoAgente: el portal arma el trabajo (con el servidor) y se lo entrega al agente con las fotos de la ficha.
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

/* Ficha aceptada (va en el trabajo y luego dentro del JSON de la prueba). Las fotos se guardan aparte de lo que se publica
   en el estado (que se emite varias veces por segundo): solo viajan sus metadatos. */
public sealed class Ficha
{
    public DateTime Preparada { get; set; } = DateTime.Now;
    public string Observaciones { get; set; } = "";
    public Dictionary<string, string> Revision { get; set; } = new();
    public bool SerieConfirmada { get; set; }
    public bool DimensionesConfirmadas { get; set; }
    public bool? SensorCambiado { get; set; }   // ¿el sensor físico se cambió en esta visita? (pregunta obligatoria en la ficha de un tag)
    public List<FotoMeta> Fotos { get; set; } = new();
    [JsonIgnore] public List<byte[]> Datos { get; set; } = new();
}
public sealed record FotoMeta(int N, string Mime, string Sha256, long Bytes);

public sealed class Trabajo
{
    public string? Tid { get; set; }
    public string? Tag { get; set; }
    public string? Central { get; set; }
    public string? Descripcion { get; set; }
    public bool Libre { get; set; }
    public string Momento { get; set; } = "";            // "", "as_found" o "as_left"
    public long SensorId { get; set; }
    public JsonElement Sensor { get; set; }              // ficha completa del sensor tal como está en el servidor
    public PerfilSensor Perfil { get; set; } = new();    // lo que usa la medición (R0, hilos, R de cable, clase)
    public string? Tecnico { get; set; }
    public string? TecnicoNombre { get; set; }
    public DateTime Fijado { get; set; } = DateTime.Now;
    public bool FueraRonda { get; set; }                 // el tag no está en una ronda en curso asignada al técnico
    public string? MotivoFueraRonda { get; set; }
    public string? Ronda { get; set; }                   // nombre de la ronda en curso, si está en ronda
    public Ficha? Ficha { get; set; }                    // ficha del sensor (obligatoria para iniciar la prueba)
}

public sealed record PruebaCerrada(EstadoBarrido Barrido, List<Muestra> Muestras, string Idn, string Ch1Serie, string Ch1Conv, string Ch2Conv, bool Simulado, Ajustes Ajustes);

/* [agente] Lo que el portal entrega: el trabajo ya armado y validado contra el servidor, y las fotos de la ficha (base64, en el orden
   de Ficha.Fotos). El agente comprueba que cada foto coincide con su huella SHA-256 y tamaño antes de aceptarlo. */
public sealed class TrabajoAgente
{
    public Trabajo? Trabajo { get; set; }
    public List<string>? Fotos { get; set; }

    public Trabajo Validar()
    {
        var t = Trabajo ?? throw new ArgumentException("Falta el trabajo.");
        if (t.Ficha == null) throw new ArgumentException("Falta la ficha del sensor.");
        if (!t.Libre && string.IsNullOrWhiteSpace(t.Tid)) throw new ArgumentException("El trabajo no es libre y no trae tag.");
        if (t.SensorId <= 0) throw new ArgumentException("El trabajo no trae sensor.");
        if (t.Sensor.ValueKind != JsonValueKind.Object) throw new ArgumentException("El trabajo no trae la ficha del sensor del servidor.");
        t.Perfil.Validar();   // el mismo control que hacía la Estación al armar el trabajo (Pt100/Pt1000, hilos, cable, clase)
        if (t.Ficha.Fotos.Count is < 1 or > 3) throw new ArgumentException("La ficha debe traer entre 1 y 3 fotos.");
        var fotos = Fotos ?? [];
        if (fotos.Count != t.Ficha.Fotos.Count) throw new ArgumentException($"La ficha declara {t.Ficha.Fotos.Count} fotos y llegaron {fotos.Count}.");
        t.Ficha.Datos = [];
        for (var i = 0; i < fotos.Count; i++)
        {
            byte[] b;
            try { b = Convert.FromBase64String(fotos[i]); } catch { throw new ArgumentException($"La foto {i + 1} no es base64 válido."); }
            var m = t.Ficha.Fotos[i];
            if (b.Length != m.Bytes || !Convert.ToHexStringLower(SHA256.HashData(b)).Equals(m.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"La foto {i + 1} no coincide con su huella SHA-256.");
            t.Ficha.Datos.Add(b);
        }
        return t;
    }
}
