// Gestor CT · «Enviar por correo» del informe general de una ronda: arma un BORRADOR en el Outlook de esta PC con los
// adjuntos (PDF del informe general y .zip de la ronda) y lo muestra; la persona revisa, pone destinatarios y lo envía.
// Sale de su propio buzón. Funciona porque TRAZA corre en la sesión de Windows del usuario (tarea «TRAZA · Portal 5080»).
// Si TRAZA pasa a un servidor sin Outlook, esto se cambia por envío SMTP o Microsoft Graph (lo da TI).
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace GestorCT
{
    public static class CorreoOutlook
    {
        static object? Prop(object o, string n) => o.GetType().InvokeMember(n, BindingFlags.GetProperty, null, o, null);
        static void Set(object o, string n, object v) => o.GetType().InvokeMember(n, BindingFlags.SetProperty, null, o, [v]);
        static object? Call(object o, string n, params object[] a) => o.GetType().InvokeMember(n, BindingFlags.InvokeMethod, null, o, a);

        /* Crea y muestra el borrador. Corre en un hilo STA propio (Outlook es COM). Lanza InvalidOperationException si no hay Outlook. */
        public static void AbrirBorrador(string asunto, string cuerpoHtml, IReadOnlyList<string> adjuntos)
        {
            Exception? error = null;
            var hilo = new Thread(() =>
            {
                object? app = null, mail = null;
                try
                {
                    var tipo = Type.GetTypeFromProgID("Outlook.Application") ?? throw new InvalidOperationException("Esta PC no tiene Microsoft Outlook instalado.");
                    app = Activator.CreateInstance(tipo) ?? throw new InvalidOperationException("No se pudo abrir Outlook.");
                    mail = Call(app, "CreateItem", 0)!;   // 0 = olMailItem
                    Set(mail, "Subject", asunto);
                    var adj = Prop(mail, "Attachments")!;
                    foreach (var f in adjuntos) Call(adj, "Add", f);
                    Call(mail, "Display", false);         // al mostrarlo, Outlook pone la firma del usuario en el cuerpo
                    var actual = Prop(mail, "HTMLBody") as string ?? "";
                    var m = Regex.Match(actual, "<body[^>]*>", RegexOptions.IgnoreCase);
                    Set(mail, "HTMLBody", m.Success ? actual.Insert(m.Index + m.Length, cuerpoHtml) : cuerpoHtml + actual);
                }
                catch (Exception e) { error = e is TargetInvocationException t && t.InnerException != null ? t.InnerException : e; }
                finally
                {
                    if (mail != null) Marshal.ReleaseComObject(mail);
                    if (app != null) Marshal.ReleaseComObject(app);
                }
            });
            hilo.SetApartmentState(ApartmentState.STA);
            hilo.Start();
            if (!hilo.Join(TimeSpan.FromSeconds(60))) throw new InvalidOperationException("Outlook no respondió a tiempo. Ábralo y vuelva a intentar.");
            if (error != null) throw new InvalidOperationException("No se pudo crear el borrador en Outlook: " + error.Message, error);
        }
    }
}
