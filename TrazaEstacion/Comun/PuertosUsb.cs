// Puerto COM de un equipo USB-serie, buscado por el fabricante del cable (VID/PID) en el registro de Windows, sin abrir
// ningún puerto. Sirve para «Puerto = auto»: en cada PC el 754 y el pozo reciben otro número de COM, y cambia si se usa otro USB.
//   - Fluke 753/754: USB\VID_0F7E&PID_9009 (controlador usbser de Fluke).
//   - Pozo 9143: cable FTDI US232R, FTDIBUS\VID_0403+PID_6001+<serie>.
// Solo devuelve puertos presentes ahora (HARDWARE\DEVICEMAP\SERIALCOMM). Lectura del registro: no necesita administrador.
using Microsoft.Win32;

namespace TrazaEstacion.Comun;

public static class PuertosUsb
{
    public const string Fluke754 = "VID_0F7E&PID_9009";
    public const string Ftdi = "VID_0403";

    public static string[] Presentes()
    {
        if (!OperatingSystem.IsWindows()) return [];
        using var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DEVICEMAP\SERIALCOMM");
        return k == null ? [] : k.GetValueNames().Select(n => k.GetValue(n) as string).OfType<string>().Distinct().ToArray();
    }

    // Primer puerto presente de un dispositivo cuyo identificador contiene «patron» (por ejemplo Fluke754 o Ftdi).
    public static string? Buscar(string patron)
    {
        if (!OperatingSystem.IsWindows()) return null;
        var presentes = Presentes();
        foreach (var bus in new[] { "USB", "FTDIBUS" })
        {
            using var raiz = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\" + bus);
            if (raiz == null) continue;
            foreach (var disp in raiz.GetSubKeyNames().Where(n => n.Contains(patron, StringComparison.OrdinalIgnoreCase)))
            {
                using var kd = raiz.OpenSubKey(disp);
                if (kd == null) continue;
                foreach (var inst in kd.GetSubKeyNames())
                {
                    using var kp = kd.OpenSubKey(inst + @"\Device Parameters");
                    if (kp?.GetValue("PortName") is string com && presentes.Contains(com, StringComparer.OrdinalIgnoreCase)) return com;
                }
            }
        }
        return null;
    }

    // «auto» (o vacío) → el puerto detectado; si no hay cable, null. Otro valor se respeta tal cual.
    public static string? Resolver(string? configurado, string patron) =>
        string.IsNullOrWhiteSpace(configurado) || configurado.Equals("auto", StringComparison.OrdinalIgnoreCase) ? Buscar(patron) : configurado;
}
