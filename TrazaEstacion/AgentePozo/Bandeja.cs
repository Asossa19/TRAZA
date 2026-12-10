// TRAZA Estación · Agente del pozo · Bandeja de pruebas cerradas (datos\cerradas).
// Al terminar una prueba, el agente guarda en disco el JSON exacto (con su huella SHA-256) ANTES de avisar a nadie: si el portal
// está apagado o se reinicia, la prueba no se pierde. El portal la recoge (GET), la registra en su carpeta de ronda y confirma con
// la misma huella (POST …/entregada). Nunca se borra nada: las entregadas quedan marcadas, por trazabilidad.
using System.Security.Cryptography;
using System.Text.Json;

public sealed class EntradaCerrada
{
    public string Id { get; set; } = "";
    public string Nombre { get; set; } = "";               // nombre base sugerido (sin carpeta ni extensión)
    public DateTime Inicio { get; set; }
    public DateTime? Fin { get; set; }
    public string? Tid { get; set; }
    public string? Tag { get; set; }
    public string? Central { get; set; }
    public bool Libre { get; set; }
    public string Sensor { get; set; } = "";
    public string Tipo { get; set; } = "";
    public string? Momento { get; set; }
    public string Resultado { get; set; } = "";
    public string Terminacion { get; set; } = "";
    public bool Simulada { get; set; }
    public string Hash { get; set; } = "";
    public long Bytes { get; set; }
    public int NPuntos { get; set; }
    public int NMuestras { get; set; }
    public string? Tecnico { get; set; }
    public string? TecnicoNombre { get; set; }
    public string? Descripcion { get; set; }
    public bool FueraRonda { get; set; }
    public string? MotivoFueraRonda { get; set; }
    public string? Ronda { get; set; }
    public string? OrigenDescarte { get; set; }            // detenida o interrumpida (la prueba no está completa)
    public string? MotivoDescarte { get; set; }
    public DateTime Guardada { get; set; } = DateTime.Now;
    public DateTime? Entregada { get; set; }               // el portal la registró (con la misma huella)
}

public sealed class Bandeja(string datos, Pozo pozo, ILogger<Bandeja> log)
{
    readonly string dir = Path.Combine(datos, "cerradas");
    readonly object lk = new();
    static readonly JsonSerializerOptions OpIndice = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    List<EntradaCerrada>? _ind;
    List<EntradaCerrada> Ind
    {
        get
        {
            if (_ind != null) return _ind;
            Directory.CreateDirectory(dir);
            var f = Path.Combine(dir, "indice.json");
            try { if (File.Exists(f)) _ind = JsonSerializer.Deserialize<List<EntradaCerrada>>(File.ReadAllText(f), OpIndice); }
            catch (Exception e) { log.LogError(e, "cerradas\\indice.json ilegible"); throw; }   // no se sigue con un índice vacío: se perdería el rastro
            return _ind ??= [];
        }
    }
    void Guardar() { var f = Path.Combine(dir, "indice.json"); File.WriteAllText(f + ".tmp", JsonSerializer.Serialize(Ind, OpIndice)); File.Move(f + ".tmp", f, true); }

    public List<EntradaCerrada> Lista(bool soloPendientes = false)
    {
        lock (lk) return Ind.Where(e => !soloPendientes || e.Entregada == null).OrderByDescending(e => e.Inicio).ToList();
    }

    // Se llama desde el motor al terminar una prueba (evento Pozo.PruebaTerminada).
    public void PruebaTerminada(PruebaCerrada pc)
    {
        var (bytes, e) = Documento.Armar(pc);
        lock (lk)
        {
            if (Ind.Any(x => x.Id == e.Id)) { log.LogWarning("La prueba {id} ya estaba en la bandeja", e.Id); return; }
            Directory.CreateDirectory(dir);
            var ruta = Path.Combine(dir, e.Nombre + ".json");
            File.WriteAllBytes(ruta + ".tmp", bytes);
            File.Move(ruta + ".tmp", ruta, false);
            Ind.Add(e);
            Guardar();
        }
        log.LogInformation("Prueba {id} guardada en la bandeja ({n}.json, {b} bytes, sha256 {h})", e.Id, e.Nombre, e.Bytes, e.Hash);
        pozo.Emitir("cerradas", Lista(true));
    }

    public (byte[] bytes, EntradaCerrada e)? Leer(string id)
    {
        EntradaCerrada? e; lock (lk) e = Ind.FirstOrDefault(x => x.Id == id);
        if (e == null) return null;
        var bytes = File.ReadAllBytes(Path.Combine(dir, e.Nombre + ".json"));
        if (Convert.ToHexStringLower(SHA256.HashData(bytes)) != e.Hash) throw new InvalidOperationException($"El archivo de la prueba {id} no coincide con su huella: no se entrega.");
        return (bytes, e);
    }

    public EntradaCerrada Entregada(string id, string? hash)
    {
        lock (lk)
        {
            var e = Ind.FirstOrDefault(x => x.Id == id) ?? throw new KeyNotFoundException("No existe esa prueba en la bandeja.");
            if (!string.Equals(e.Hash, hash, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("La huella no coincide con la de la prueba guardada.");
            e.Entregada ??= DateTime.Now;
            Guardar();
            pozo.Emitir("cerradas", Ind.Where(x => x.Entregada == null).OrderByDescending(x => x.Inicio).ToList());
            return e;
        }
    }
}
