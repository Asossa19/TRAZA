using System.Collections.Concurrent;

namespace TrazaEstacion.Agente754;

/// <summary>
/// Un solo hilo dedicado para todas las llamadas a dpclnk3.dll: la librería guarda estado global
/// (memoria de la PC, operaciones en curso, puerto abierto) y no está pensada para varios hilos.
/// </summary>
internal sealed class HiloDpc : IDisposable
{
    readonly BlockingCollection<Action> cola = new();
    readonly Thread hilo;

    public HiloDpc()
    {
        hilo = new Thread(() => { foreach (var trabajo in cola.GetConsumingEnumerable()) trabajo(); }) { IsBackground = true, Name = "dpclnk3" };
        hilo.Start();
    }

    public Task<T> Ejecutar<T>(Func<T> f)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        cola.Add(() => { try { tcs.SetResult(f()); } catch (Exception ex) { tcs.SetException(ex); } });
        return tcs.Task;
    }

    public void Dispose() => cola.CompleteAdding();
}
