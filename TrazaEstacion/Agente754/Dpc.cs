using System.Runtime.InteropServices;

namespace TrazaEstacion.Agente754;

/// <summary>
/// P/Invoke de dpclnk3.dll (Fluke, 32 bits, stdcall). Las firmas salen de la traza de DPCTrack2 (dpclnk3.trace.dll,
/// 2026-12-04) y de los nombres decorados _X@bytes, que dan el tamaño de los argumentos; por eso cada EntryPoint va decorado.
/// La librería tiene estado global (memoria de la PC, operaciones, puerto): llamarla solo desde <see cref="HiloDpc"/>.
/// Comandos del 754: id, ed, ms, mp, md, mu, ps = lectura; ds, mc p, mg/ma/mbp/mv/mf, mc r = escritura (solo en la bajada).
/// </summary>
internal static class Dpc
{
    const string L = "dpclnk3.dll";

    // ---- Conexión ----
    [DllImport(L, EntryPoint = "_DPC3open@16", CharSet = CharSet.Ansi)] public static extern int DPC3open(int baudios, string puerto, int timeoutMs, int reintentos);
    [DllImport(L, EntryPoint = "_DPC3close@0")] public static extern int DPC3close();
    [DllImport(L, EntryPoint = "_DPC3getCommError@0")] public static extern int DPC3getCommError();
    /// <summary>Comando id: modelo ("FLUKE 754"), serie y firmware. El último argumento va nulo (así lo llama DPC3open).</summary>
    [DllImport(L, EntryPoint = "_DPC3get7XX@28", CharSet = CharSet.Ansi)] public static extern int DPC3get7XX(byte[] modelo, int lenModelo, byte[] serie, int lenSerie, byte[] firmware, int lenFirmware, IntPtr reservado);

    // ---- Mapas (valores válidos de las cubetas «mapped»: loop, mcMode, …). Disponibles después de DPC3mapStart. ----
    /// <summary>Entrada <paramref name="idx"/> del mapa: código, nombre ("Celsius") y nombre alterno.</summary>
    [DllImport(L, EntryPoint = "_MAP3iEntry@28", CharSet = CharSet.Ansi)] public static extern int MAP3iEntry(string mapa, int idx, out int codigo, byte[] nombre, int lenNombre, byte[] alterno, int lenAlterno);

    // ---- Subida (solo lectura en el 754) ----
    [DllImport(L, EntryPoint = "_DPC3mapStart@4")] public static extern int DPC3mapStart(out int restantes);
    [DllImport(L, EntryPoint = "_DPC3mapStep@4")] public static extern int DPC3mapStep(out int restantes);
    [DllImport(L, EntryPoint = "_DPC3uplStart@4")] public static extern int DPC3uplStart(out int restantes);
    [DllImport(L, EntryPoint = "_DPC3uplStep@4")] public static extern int DPC3uplStep(out int restantes);

    // ---- Bajada (ESCRIBE en el 754: ds, mc p, …; al final la librería manda mc r, que BORRA los resultados) ----
    [DllImport(L, EntryPoint = "_DPC3dnlStart@4")] public static extern int DPC3dnlStart(out int elementos);
    [DllImport(L, EntryPoint = "_DPC3dnlStep@16")] public static extern int DPC3dnlStep(out int restantes, out int tipo, out int grupo, out int atomo);
    [DllImport(L, EntryPoint = "_DPC3validate@28", CharSet = CharSet.Ansi)] public static extern int DPC3validate(int tipo, int grupo, int atomo, out int e1, out int e2, byte[] msg, int len);

    // ---- Memoria de la PC (tipo 1 = tareas, tipo 2 = resultados) ----
    [DllImport(L, EntryPoint = "_MEM3clear@0")] public static extern void MEM3clear();
    [DllImport(L, EntryPoint = "_MEM3ngroups@8")] public static extern void MEM3ngroups(int tipo, out int n);
    [DllImport(L, EntryPoint = "_MEM3natoms@12")] public static extern void MEM3natoms(int tipo, int grupo, out int n);
    [DllImport(L, EntryPoint = "_MEM3groupDir@60", CharSet = CharSet.Ansi)] public static extern int MEM3groupDir(int tipo, int idx, out int a3, out int a4, out int a5,
        byte[] nombre, int lenNombre, out int a8, out short anio, out short mes, out short dia, out short a12, out short hora, out short minuto, out short segundo);
    [DllImport(L, EntryPoint = "_MEM3atomDir@36", CharSet = CharSet.Ansi)] public static extern int MEM3atomDir(int tipo, int grupo, int atomo, out int a4, out int a5, out int a6,
        byte[] nombre, int lenNombre, out int a9);
    [DllImport(L, EntryPoint = "_MEM3dump@4", CharSet = CharSet.Ansi)] public static extern int MEM3dump(string carpeta);
    /// <summary>Carga en la memoria de la PC un volcado de MEM3dump (prc.dir/prc.sav, res.dir/res.sav). No habla con el 754. Se usa para quitar tareas (10-12-2026).</summary>
    [DllImport(L, EntryPoint = "_MEM3restore@4", CharSet = CharSet.Ansi)] public static extern int MEM3restore(string carpeta);
    [DllImport(L, EntryPoint = "_MEM3instrTagInfo@36", CharSet = CharSet.Ansi)] public static extern int MEM3instrTagInfo(int tipo, int grupo, int atomo,
        byte[] a4, int len4, byte[] a6, int len6, byte[] a8, int len8);
    [DllImport(L, EntryPoint = "_MEM3switchTestResultInfo@36")] public static extern int MEM3switchTestResultInfo(int tipo, int grupo, int atomo,
        out int a4, out int a5, out int a6, out int a7, out int a8, out int a9);
    [DllImport(L, EntryPoint = "_MEM3strategyDefnInfo@32", CharSet = CharSet.Ansi)] public static extern int MEM3strategyDefnInfo(int tipo, int grupo, int atomo,
        byte[] nombre, int lenNombre, out int nPuntos, [Out] float[] puntos, int maxPuntos);

    // ---- Construcción de tareas ----
    [DllImport(L, EntryPoint = "_MEM3startTask@16", CharSet = CharSet.Ansi)] public static extern int MEM3startTask(out int tipo, out int grupo, string nombre, string comentario);
    [DllImport(L, EntryPoint = "_MEM3endTask@0")] public static extern int MEM3endTask();
    [DllImport(L, EntryPoint = "_MEM3strategyDefn@24", CharSet = CharSet.Ansi)] public static extern int MEM3strategyDefn(out int tipo, out int grupo, out int atomo, string nombre, float[] puntos, int n);
    [DllImport(L, EntryPoint = "_MEM3instrCalTemplate@56", CharSet = CharSet.Ansi)] public static extern int MEM3instrCalTemplate(out int tipo, out int grupo, out int atomo,
        int a4, int a5, int a6, int a7, int a8, int a9, float a10, float a11, float a12, string tag, string serie);
    [DllImport(L, EntryPoint = "_MEM3switchTestTemplate@32", CharSet = CharSet.Ansi)] public static extern int MEM3switchTestTemplate(out int tipo, out int grupo, out int atomo,
        int a4, int a5, int a6, string tag, string serie);

    // ---- Operaciones de estado (parámetros de la tarea) ----
    [DllImport(L, EntryPoint = "_STA3beginOps@0")] public static extern int STA3beginOps();
    [DllImport(L, EntryPoint = "_STA3initOp@0")] public static extern int STA3initOp();
    [DllImport(L, EntryPoint = "_STA3evalOp@0")] public static extern int STA3evalOp();
    [DllImport(L, EntryPoint = "_STA3freeOps@0")] public static extern int STA3freeOps();
    [DllImport(L, EntryPoint = "_STA3saveOps@12")] public static extern int STA3saveOps(out int tipo, out int grupo, out int atomo);
    [DllImport(L, EntryPoint = "_STA3setMappedOp@12", CharSet = CharSet.Ansi)] public static extern int STA3setMappedOp(string lista, string cubeta, string valor);
    [DllImport(L, EntryPoint = "_STA3setFloatOp@12", CharSet = CharSet.Ansi)] public static extern int STA3setFloatOp(string lista, string cubeta, float valor);
    [DllImport(L, EntryPoint = "_STA3setIntOp@12", CharSet = CharSet.Ansi)] public static extern int STA3setIntOp(string lista, string cubeta, int valor);
    [DllImport(L, EntryPoint = "_STA3setUnitOp@12", CharSet = CharSet.Ansi)] public static extern int STA3setUnitOp(string lista, string cubeta, string valor);

    // ---- Lectura genérica de un estado guardado (así lee DPCTrack2 cada resultado) ----
    /// <summary>Carga el estado de un átomo; devuelve en <paramref name="nListas"/> la cantidad de listas de cubetas (root, swt, …).</summary>
    [DllImport(L, EntryPoint = "_STA3restore@16")] public static extern int STA3restore(int tipo, int grupo, int atomo, out int nListas);
    [DllImport(L, EntryPoint = "_STA3getBktListName@12", CharSet = CharSet.Ansi)] public static extern int STA3getBktListName(int idx, byte[] nombre, int len);
    [DllImport(L, EntryPoint = "_STA3getBktListInfo@8", CharSet = CharSet.Ansi)] public static extern int STA3getBktListInfo(string lista, out int nCubetas);
    [DllImport(L, EntryPoint = "_STA3getBktName@16", CharSet = CharSet.Ansi)] public static extern int STA3getBktName(string lista, int idx, byte[] nombre, int len);
    [DllImport(L, EntryPoint = "_STA3getType@12", CharSet = CharSet.Ansi)] public static extern int STA3getType(string lista, string cubeta, out int tipo);
    /// <summary>Devuelve 1 si la cubeta tiene un valor válido.</summary>
    [DllImport(L, EntryPoint = "_STA3isValid@8", CharSet = CharSet.Ansi)] public static extern int STA3isValid(string lista, string cubeta);
    [DllImport(L, EntryPoint = "_STA3getFloat@20", CharSet = CharSet.Ansi)] public static extern int STA3getFloat(string lista, string cubeta, out int a3, out int a4, out float valor);
    [DllImport(L, EntryPoint = "_STA3getInt@20", CharSet = CharSet.Ansi)] public static extern int STA3getInt(string lista, string cubeta, out int a3, out int a4, out int valor);
    [DllImport(L, EntryPoint = "_STA3getStr@24", CharSet = CharSet.Ansi)] public static extern int STA3getStr(string lista, string cubeta, out int a3, out int a4, byte[] txt, int len);
    [DllImport(L, EntryPoint = "_STA3getUnit@24", CharSet = CharSet.Ansi)] public static extern int STA3getUnit(string lista, string cubeta, out int a3, out int a4, byte[] txt, int len);
    /// <summary>Valor y unidad tal como los muestra el 754 (por ejemplo "  23.0" y "°C").</summary>
    [DllImport(L, EntryPoint = "_STA3formatValue@28", CharSet = CharSet.Ansi)] public static extern int STA3formatValue(string lista, string cubeta, int a3, byte[] valor, int lenValor, byte[] unidad, int lenUnidad);
}
