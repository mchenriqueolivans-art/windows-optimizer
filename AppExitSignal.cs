using System.IO;
using System.Threading;

namespace ResetExplode;

/// <summary>
/// Pedido de saída de verdade entre processos da mesma sessão (instalador e atualização → app aberto).
/// Desde a bandeja (2 Dez 2026) o X só esconde a janela e um app escondido não tem janela principal: o
/// CloseMainWindow do instalador não chegava e a instalação desistia depois de 2 minutos. O app escuta este
/// evento e sai pelo mesmo caminho do "Sair" da bandeja (que ainda segura se uma etapa estiver rodando).
/// </summary>
public static class AppExitSignal
{
    public const string Name = @"Local\HermesOptimizer.PedidoDeSaida";

    /// <summary>Pede a saída; sem app aberto não faz nada.</summary>
    public static void Signal()
    {
        try
        {
            if (EventWaitHandle.TryOpenExisting(Name, out var handle))
                using (handle) handle.Set();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or WaitHandleCannotBeOpenedException or IOException) { }
    }

    /// <summary>O app escuta: <paramref name="onExit"/> roda numa thread do pool a cada pedido.</summary>
    public static IDisposable? Listen(Action onExit)
    {
        try
        {
            var handle = new EventWaitHandle(false, EventResetMode.AutoReset, Name);
            var registration = ThreadPool.RegisterWaitForSingleObject(handle, (_, _) => onExit(), null, Timeout.Infinite, executeOnlyOnce: false);
            return new Listening(handle, registration);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or WaitHandleCannotBeOpenedException or IOException) { return null; }
    }

    private sealed class Listening(EventWaitHandle handle, RegisteredWaitHandle registration) : IDisposable
    {
        public void Dispose()
        {
            registration.Unregister(null);
            handle.Dispose();
        }
    }
}
