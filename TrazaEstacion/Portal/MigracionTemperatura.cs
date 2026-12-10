// TRAZA Estación · migración de los datos de la Estación de temperatura anterior (fase 5, etapa R4 · 2026-12-09).
//
//   TrazaEstacion.Portal migrar-temperatura --origen <datos de la Estación anterior> [--agente-datos <datos del agente del pozo>] [--simulacro]
//
// - El ORIGEN no se toca: solo se lee (File.OpenRead / File.Copy). Lo migrado es una copia.
// - Pruebas (datos\pruebas): antes de copiar nada, cada JSON tiene que tener la huella SHA-256 y los bytes de su índice; si una no coincide, no se migra nada.
//   Se copian con el mismo nombre a datos\temperatura\<central>\<ronda>\ (Registro.CarpetaDe) y la copia se vuelve a verificar. El Excel se copia igual (huella de origen = destino).
//   Cada prueba entra a registro.json del portal con su mismo estado (recibida, descartada…), su acuse y su huella: no se reenvía nada.
// - Agente del pozo (si se da --agente-datos): sesiones, barridos y calibraciones del pozo (archivos + índice), simulador.json y sensores.json.
// - Archivo: el índice anterior, sus respaldos y sus bitácoras quedan en datos\temperatura\Estación anterior\ (solo para consulta).
// - Se puede repetir: lo que ya está migrado con la misma huella se salta; un archivo distinto con el mismo nombre detiene la migración.
// - El portal y el agente tienen que estar detenidos (guardan sus índices en memoria). Antes de escribir, se respalda registro.json.
// - Al final queda un informe: datos\temperatura\migracion\migracion_<fecha>.json (cada archivo con origen, destino, huella y acción).
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TrazaEstacion.Portal;

public static class MigracionTemperatura
{
    // Entrada del índice de la Estación anterior (GestorCT\Estacion\GestorCT.cs, EntradaRegistro; camelCase).
    sealed class EntradaAnterior
    {
        public string Id { get; set; } = ""; public string Archivo { get; set; } = "";
        public DateTime Inicio { get; set; } public DateTime? Fin { get; set; }
        public string? Tid { get; set; } public string? Tag { get; set; } public string? Central { get; set; } public string? Descripcion { get; set; }
        public string Sensor { get; set; } = ""; public string Tipo { get; set; } = ""; public string? Momento { get; set; }
        public string Resultado { get; set; } = ""; public string? Terminacion { get; set; } public bool Simulada { get; set; }
        public string Hash { get; set; } = ""; public long Bytes { get; set; } public int NPuntos { get; set; } public int NMuestras { get; set; }
        public string Estado { get; set; } = ""; public string? Observaciones { get; set; } public string? TecnicoNombre { get; set; }
        public DateTime? Descartada { get; set; } public string? MotivoDescarte { get; set; } public string? OrigenDescarte { get; set; }
        public DateTime? DescarteInformado { get; set; } public string? ErrorDescarte { get; set; }
        public bool FueraRonda { get; set; } public string? MotivoFueraRonda { get; set; } public string? Ronda { get; set; }
        public int Intentos { get; set; } public DateTime? UltimoIntento { get; set; } public string? Error { get; set; }
        public DateTime? Recibida { get; set; } public string? EstadoServidor { get; set; }
    }
    sealed record Paso(string Tipo, string Origen, string Destino, string Sha256, long Bytes, string Accion);

    static readonly JsonSerializerOptions OpLeer = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true };
    static readonly JsonSerializerOptions OpIndice = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    // El origen se lee compartido: la Estación anterior puede estar corriendo y tener abiertas sus bitácoras (consola.log). Solo lectura.
    static byte[] Leer(string ruta)
    {
        using var f = new FileStream(ruta, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var m = new MemoryStream(); f.CopyTo(m); return m.ToArray();
    }
    static string Sha(string ruta) => Convert.ToHexStringLower(SHA256.HashData(Leer(ruta)));
    static bool Escucha(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Split(';')[0].Replace("*", "localhost").Replace("+", "localhost"), UriKind.Absolute, out var u)) return false;
        try { using var c = new TcpClient(); return c.ConnectAsync(u.Host == "localhost" ? "127.0.0.1" : u.Host, u.Port).Wait(800) && c.Connected; } catch { return false; }
    }

    public static int Ejecutar(string[] args, string datosPortal, string? urlPortal, string? urlAgente)
    {
        string? Arg(string n) { var i = Array.IndexOf(args, n); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        var origen = Arg("--origen"); var agente = Arg("--agente-datos"); var simulacro = args.Contains("--simulacro");
        void Decir(string s) => Console.WriteLine(s);
        if (origen == null) { Decir("Falta --origen <carpeta datos de la Estación anterior>."); return 2; }
        origen = Path.GetFullPath(origen); datosPortal = Path.GetFullPath(datosPortal); agente = agente == null ? null : Path.GetFullPath(agente);
        var idxOrigen = Path.Combine(origen, "pruebas", "registro.json");
        if (!File.Exists(idxOrigen)) { Decir($"No existe {idxOrigen}: ¿es la carpeta datos de la Estación anterior?"); return 2; }
        if (string.Equals(origen, datosPortal, StringComparison.OrdinalIgnoreCase) || string.Equals(origen, agente, StringComparison.OrdinalIgnoreCase))
        { Decir("El origen y el destino no pueden ser la misma carpeta."); return 2; }
        Decir($"Migración de la Estación de temperatura {(simulacro ? "(SIMULACRO: no se escribe nada)" : "")}");
        Decir($"  origen (solo lectura): {origen}\n  portal: {datosPortal}\n  agente: {agente ?? "(no se migran sesiones ni calibraciones)"}");
        if (!simulacro)
        {
            if (Escucha(urlPortal)) { Decir($"El portal está corriendo en {urlPortal}: deténgalo antes de migrar (guarda registro.json en memoria)."); return 3; }
            if (agente != null && Escucha(urlAgente)) { Decir($"El agente del pozo está corriendo en {urlAgente}: deténgalo antes de migrar (guarda el índice de calibraciones en memoria)."); return 3; }
        }

        var pasos = new List<Paso>(); var errores = new List<string>(); var avisos = new List<string>();
        // ---------- 1) Verificación (no escribe nada) ----------
        var anteriores = JsonSerializer.Deserialize<List<EntradaAnterior>>(File.ReadAllText(idxOrigen), OpLeer) ?? [];
        var idxPortal = Path.Combine(datosPortal, "registro.json");
        var actuales = File.Exists(idxPortal) ? JsonSerializer.Deserialize<List<EntradaRegistro>>(File.ReadAllText(idxPortal), OpIndice) ?? [] : [];
        var plan = new List<(EntradaAnterior a, EntradaRegistro n, string jsonO, string jsonD, string? xlsO, string xlsD, bool yaEsta)>();
        foreach (var a in anteriores)
        {
            var jsonO = Path.Combine(origen, "pruebas", a.Archivo.Replace('/', Path.DirectorySeparatorChar) + ".json");
            if (!File.Exists(jsonO)) { errores.Add($"{a.Id}: no existe {jsonO}"); continue; }
            var h = Sha(jsonO); var b = new FileInfo(jsonO).Length;
            if (h != a.Hash || b != a.Bytes) { errores.Add($"{a.Id}: el archivo no coincide con su índice (huella {h[..12]}… / {b} bytes; índice {a.Hash[..Math.Min(12, a.Hash.Length)]}… / {a.Bytes} bytes)"); continue; }
            var libre = string.IsNullOrEmpty(a.Tid);
            var archivo = Registro.CarpetaDe("temperatura", a.Central, a.Ronda, a.FueraRonda, a.Simulada, libre) + "/" + Path.GetFileName(a.Archivo);
            var n = new EntradaRegistro
            {
                Id = a.Id, Banco = "temperatura", Archivo = archivo, Inicio = a.Inicio, Fin = a.Fin, Tid = a.Tid, Tag = a.Tag, Central = a.Central, Descripcion = a.Descripcion,
                Sensor = a.Sensor, Tipo = a.Tipo, Fase = string.IsNullOrEmpty(a.Momento) ? "verificacion" : a.Momento!, Resultado = a.Resultado, Simulada = a.Simulada,
                Captura = "pozo", Hash = a.Hash, Bytes = a.Bytes, NPuntos = a.NPuntos, NMuestras = a.NMuestras, Terminacion = a.Terminacion, Libre = libre,
                // «enviando» era un estado de paso: si quedó así, se vuelve a intentar (TRAZA responde «repetido» si ya la tiene).
                Estado = a.Estado == "enviando" ? "pendiente" : a.Estado, Observaciones = a.Observaciones, TecnicoNombre = a.TecnicoNombre,
                Descartada = a.Descartada, MotivoDescarte = a.MotivoDescarte, OrigenDescarte = a.OrigenDescarte, DescarteAvisado = a.DescarteInformado != null, ErrorAviso = a.ErrorDescarte,
                FueraRonda = a.FueraRonda, MotivoFueraRonda = a.MotivoFueraRonda, Ronda = a.Ronda, Intentos = a.Intentos, UltimoIntento = a.UltimoIntento, Error = a.Error,
                Recibida = a.Recibida, EstadoServidor = a.EstadoServidor,
            };
            var jsonD = Path.Combine(datosPortal, archivo.Replace('/', Path.DirectorySeparatorChar) + ".json");
            var xlsO = Path.ChangeExtension(jsonO, ".xlsx"); var xlsD = Path.ChangeExtension(jsonD, ".xlsx");
            var ya = actuales.FirstOrDefault(x => x.Id == a.Id);
            if (ya != null && ya.Hash != a.Hash) { errores.Add($"{a.Id}: el portal ya tiene esa prueba con otra huella ({ya.Hash[..12]}…)"); continue; }
            if (File.Exists(jsonD) && Sha(jsonD) != a.Hash) { errores.Add($"{a.Id}: ya existe {jsonD} con otro contenido"); continue; }
            if (File.Exists(xlsO) && File.Exists(xlsD) && Sha(xlsD) != Sha(xlsO)) avisos.Add($"{a.Id}: el Excel de destino ya existe y es distinto; se deja el que está");
            plan.Add((a, n, jsonO, jsonD, File.Exists(xlsO) ? xlsO : null, xlsD, ya != null));
        }
        // Agente: archivos sueltos (sesiones, barridos) y calibraciones del pozo.
        var copias = new List<(string tipo, string o, string d)>();
        void Carpeta(string tipo, string sub, string patron)
        {
            var dirO = Path.Combine(origen, sub); if (!Directory.Exists(dirO) || agente == null) return;
            foreach (var f in Directory.GetFiles(dirO, patron)) copias.Add((tipo, f, Path.Combine(agente, sub, Path.GetFileName(f))));
        }
        Carpeta("sesion", "sesiones", "sesion_*.csv"); Carpeta("barrido", "barridos", "barrido_*.csv");
        JsonArray? calO = null; JsonArray? calD = null;
        var dirCalO = Path.Combine(origen, "calibraciones");
        if (agente != null && File.Exists(Path.Combine(dirCalO, "indice.json")))
        {
            calO = JsonNode.Parse(File.ReadAllText(Path.Combine(dirCalO, "indice.json")))?.AsArray() ?? [];
            var fD = Path.Combine(agente, "calibraciones", "indice.json");
            calD = File.Exists(fD) ? JsonNode.Parse(File.ReadAllText(fD))?.AsArray() ?? [] : [];
            foreach (var c in calO)
            {
                var arch = (string?)c?["archivo"]; if (arch == null) continue;
                var o = Path.Combine(dirCalO, arch + ".json");
                if (!File.Exists(o)) { errores.Add($"calibración {(string?)c?["id"]}: no existe {o}"); continue; }
                copias.Add(("calibracion", o, Path.Combine(agente, "calibraciones", arch + ".json")));
            }
        }
        if (agente != null)
            foreach (var f in new[] { "simulador.json", "sensores.json" })
                if (File.Exists(Path.Combine(origen, f)) && !File.Exists(Path.Combine(agente, f))) copias.Add(("ajuste", Path.Combine(origen, f), Path.Combine(agente, f)));
        // Archivo de consulta: índice anterior, respaldos y bitácoras.
        var archivo0 = Path.Combine(datosPortal, "temperatura", "Estación anterior");
        copias.Add(("archivo", idxOrigen, Path.Combine(archivo0, "pruebas", "registro.json")));
        foreach (var sub in new[] { "respaldos", "registro" })
        {
            var d = Path.Combine(origen, sub); if (!Directory.Exists(d)) continue;
            foreach (var f in Directory.GetFiles(d, "*", SearchOption.AllDirectories)) copias.Add(("archivo", f, Path.Combine(archivo0, Path.GetRelativePath(origen, f))));
        }
        foreach (var (tipo, o, d) in copias)
            if (File.Exists(d) && Sha(d) != Sha(o))
            {
                if (tipo == "archivo") avisos.Add($"{d} ya existe y es distinto (es solo de consulta): se deja el que está");
                else errores.Add($"ya existe {d} con otro contenido");
            }

        Decir($"\nPruebas: {plan.Count} verificadas ({plan.Count(x => x.yaEsta)} ya estaban en el portal) · otros archivos: {copias.Count}");
        foreach (var x in plan) Decir($"  {(x.yaEsta ? "= ya migrada" : "+ migrar  ")} {x.a.Id[..8]} {x.a.Estado,-11} {x.a.Tag} → {x.n.Archivo}");
        foreach (var a in avisos) Decir("  aviso: " + a);
        if (errores.Count > 0) { Decir("\nNO SE MIGRÓ NADA. Errores:"); foreach (var e in errores) Decir("  ✗ " + e); return 1; }
        if (simulacro) { Decir("\nSimulacro correcto: todo coincide. Para migrar, repita sin --simulacro."); return 0; }

        // ---------- 2) Copia y verificación de cada copia ----------
        var ahora = DateTime.Now;
        if (File.Exists(idxPortal)) File.Copy(idxPortal, Path.Combine(datosPortal, $"registro.json.antes_migracion_{ahora:yyyyMMdd_HHmmss}"));
        string Copiar(string tipo, string o, string d)
        {
            // Una sola lectura del origen: la huella y la copia salen de los mismos bytes.
            var bytes = Leer(o); var h = Convert.ToHexStringLower(SHA256.HashData(bytes)); long b = bytes.Length;
            if (File.Exists(d)) { if (Sha(d) == h) { pasos.Add(new(tipo, o, d, h, b, "ya estaba")); return h; } if (tipo == "archivo") { pasos.Add(new(tipo, o, d, h, b, "distinto: no se copió")); return h; } }
            Directory.CreateDirectory(Path.GetDirectoryName(d)!);
            File.WriteAllBytes(d + ".tmp", bytes);
            var hd = Sha(d + ".tmp");
            if (hd != h) { File.Delete(d + ".tmp"); throw new IOException($"La copia de {o} no coincide (origen {h}, copia {hd})."); }
            File.Move(d + ".tmp", d, false);
            pasos.Add(new(tipo, o, d, h, b, "copiado y verificado"));
            return h;
        }
        var nuevas = new List<EntradaRegistro>();
        foreach (var x in plan)
        {
            var h = Copiar("prueba", x.jsonO, x.jsonD);
            if (h != x.a.Hash) throw new IOException($"{x.a.Id}: la huella cambió durante la migración.");
            if (x.xlsO != null) Copiar("excel", x.xlsO, x.xlsD);
            if (!x.yaEsta) nuevas.Add(x.n);
        }
        foreach (var (tipo, o, d) in copias) Copiar(tipo, o, d);
        if (calO != null && calD != null)
        {
            var ids = calD.Select(c => (string?)c?["id"]).ToHashSet();
            var agregadas = calO.Where(c => !ids.Contains((string?)c?["id"])).Select(c => c!.DeepClone()).ToList();
            if (agregadas.Count > 0)
            {
                foreach (var c in agregadas) calD.Add(c);
                var f = Path.Combine(agente!, "calibraciones", "indice.json");
                if (File.Exists(f)) File.Copy(f, f + $".antes_migracion_{ahora:yyyyMMdd_HHmmss}");
                File.WriteAllText(f + ".tmp", calD.ToJsonString(new JsonSerializerOptions { WriteIndented = true })); File.Move(f + ".tmp", f, true);
            }
            Decir($"Calibraciones del pozo: {agregadas.Count} agregadas al índice del agente.");
        }
        if (nuevas.Count > 0)
        {
            actuales.AddRange(nuevas);
            File.WriteAllText(idxPortal + ".tmp", JsonSerializer.Serialize(actuales, OpIndice), Encoding.UTF8);
            File.Move(idxPortal + ".tmp", idxPortal, true);
        }
        // Comprobación final: cada prueba del índice del portal apunta a un archivo con su huella.
        var finales = JsonSerializer.Deserialize<List<EntradaRegistro>>(File.ReadAllText(idxPortal), OpIndice) ?? [];
        foreach (var x in plan)
        {
            var e = finales.Single(y => y.Id == x.a.Id);
            var r = Path.Combine(datosPortal, e.Archivo.Replace('/', Path.DirectorySeparatorChar) + ".json");
            if (Sha(r) != e.Hash) throw new IOException($"{e.Id}: la comprobación final falló.");
        }
        var inf = Path.Combine(datosPortal, "temperatura", "migracion", $"migracion_{ahora:yyyyMMdd_HHmmss}.json");
        Directory.CreateDirectory(Path.GetDirectoryName(inf)!);
        File.WriteAllText(inf, JsonSerializer.Serialize(new
        {
            fecha = ahora, equipo = Environment.MachineName, cuenta = Environment.UserName, origen, portal = datosPortal, agente,
            pruebas = plan.Select(x => new { x.a.Id, x.a.Tag, x.a.Estado, x.a.Hash, x.a.Bytes, destino = x.n.Archivo, accion = x.yaEsta ? "ya estaba" : "agregada al registro" }),
            archivos = pasos, avisos,
        }, OpIndice), Encoding.UTF8);
        Decir($"\nListo: {nuevas.Count} prueba(s) agregadas a «Mis pruebas», {pasos.Count(p => p.Accion == "copiado y verificado")} archivo(s) copiados y verificados.");
        Decir($"Informe: {inf}");
        return 0;
    }
}
