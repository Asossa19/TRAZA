// Gestor CT · HTML → PDF con el navegador del equipo en modo sin ventana (Microsoft Edge o Google Chrome, "--print-to-pdf").
// Así el PDF sale igual que «Imprimir / Guardar PDF» de la página: mismo HTML, mismas gráficas, A4.
// - GestorCT:NavegadorPdf: ruta del msedge.exe o chrome.exe. Vacío = se busca Edge y luego Chrome en las rutas de siempre.
// - Una conversión a la vez, con un perfil propio en datos\pdf_perfil (no toca el Edge del usuario) y tiempo máximo de 90 s.
// - En el servidor de TI (Windows Server) Edge no viene instalado: hay que instalarlo o configurar NavegadorPdf (ver FICHA / LEEME).
using System.Diagnostics;

namespace GestorCT
{
    public sealed class Pdf(string? ruta, string trabajo, ILogger log)
    {
        readonly SemaphoreSlim uno = new(1, 1);
        string? exe; bool buscado;

        public string? Navegador
        {
            get
            {
                if (buscado) return exe;
                buscado = true;
                var cands = new List<string>();
                if (!string.IsNullOrWhiteSpace(ruta)) cands.Add(ruta);
                foreach (var pf in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) })
                    if (!string.IsNullOrEmpty(pf)) { cands.Add(Path.Combine(pf, "Microsoft", "Edge", "Application", "msedge.exe")); cands.Add(Path.Combine(pf, "Google", "Chrome", "Application", "chrome.exe")); }
                exe = cands.FirstOrDefault(File.Exists);
                if (exe == null) log.LogWarning("No hay navegador para generar PDF (Edge o Chrome; GestorCT:NavegadorPdf). Los informes se guardan solo en HTML.");
                else log.LogInformation("PDF de informes con {exe}", exe);
                return exe;
            }
        }
        public bool Disponible => Navegador != null;

        /* Convierte un HTML autónomo en PDF. Lanza excepción si no hay navegador o si falla. */
        public async Task<byte[]> Convertir(string html, CancellationToken ct = default)
        {
            var nav = Navegador ?? throw new InvalidOperationException("No hay navegador para generar el PDF (instale Microsoft Edge o configure GestorCT:NavegadorPdf).");
            await uno.WaitAsync(ct);
            var dir = Path.Combine(trabajo, "pdf_tmp"); var perfil = Path.Combine(trabajo, "pdf_perfil");
            Directory.CreateDirectory(dir); Directory.CreateDirectory(perfil);
            var id = Guid.NewGuid().ToString("N");
            string fHtml = Path.Combine(dir, id + ".html"), fPdf = Path.Combine(dir, id + ".pdf");
            try
            {
                await File.WriteAllTextAsync(fHtml, html, new System.Text.UTF8Encoding(false), ct);
                var psi = new ProcessStartInfo(nav) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
                foreach (var a in new[] { "--headless=new", "--disable-gpu", "--no-first-run", "--no-default-browser-check", "--disable-extensions", "--disable-sync",
                    "--user-data-dir=" + perfil, "--no-pdf-header-footer", "--virtual-time-budget=15000", "--print-to-pdf=" + fPdf, new Uri(fHtml).AbsoluteUri })
                    psi.ArgumentList.Add(a);
                using var p = Process.Start(psi) ?? throw new InvalidOperationException("No se pudo iniciar " + nav);
                var salida = p.StandardOutput.ReadToEndAsync(); var errores = p.StandardError.ReadToEndAsync();
                using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct); limite.CancelAfter(TimeSpan.FromSeconds(90));
                try
                {
                    await p.WaitForExitAsync(limite.Token);
                    // El msedge.exe que se lanza puede pasarle el trabajo a otro proceso y salir enseguida (código 0):
                    // se espera a que el PDF aparezca y deje de crecer.
                    long antes = -1;
                    while (true)
                    {
                        var tam = File.Exists(fPdf) ? new FileInfo(fPdf).Length : -1;
                        if (tam > 500 && tam == antes) break;
                        antes = tam;
                        await Task.Delay(400, limite.Token);
                    }
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    try { if (!p.HasExited) p.Kill(true); } catch { }
                    if (!File.Exists(fPdf)) throw new TimeoutException("El navegador tardó más de 90 s en generar el PDF.");
                }
                if (!File.Exists(fPdf) || new FileInfo(fPdf).Length < 500)
                {
                    var det = ((await errores) + " " + (await salida)).Trim();
                    throw new InvalidOperationException($"El navegador no generó el PDF (código {p.ExitCode})" + (det.Length > 0 ? ": " + (det.Length > 400 ? det[^400..] : det) : "."));
                }
                return await File.ReadAllBytesAsync(fPdf, ct);
            }
            finally
            {
                foreach (var f in new[] { fHtml, fPdf }) try { File.Delete(f); } catch { }
                uno.Release();
            }
        }
        public byte[] ConvertirSync(string html) => Convertir(html).GetAwaiter().GetResult();
    }
}
