namespace ResetExplode;

/// <summary>Controle mínimo de serviços do Windows para a limpeza do cache do Windows Update (simulado nos testes).</summary>
public interface IServiceControl
{
    /// <summary>Verdadeiro rodando, falso parado, nulo quando não deu para saber (ou o serviço não existe).</summary>
    bool? IsRunning(string service);
    /// <summary>Para e espera parar; falso se não parou.</summary>
    bool Stop(string service);
    bool Start(string service);
}

/// <summary>
/// 1.4 "Cache de download do Windows Update", como a Microsoft manda: para o <c>wuauserv</c> e o BITS, apaga, e
/// inicia de novo só os que estavam rodando. Se um deles não parar, nada é apagado (um download em andamento
/// teria de começar do zero). Puro: os serviços e a exclusão vêm de fora.
/// </summary>
public static class UpdateCacheCleanup
{
    public static readonly IReadOnlyList<string> Services = new[] { "wuauserv", "BITS" };

    public static CleanupSummary Run(IServiceControl services, Func<CleanupSummary> delete)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(delete);
        var stopped = new List<string>();
        try
        {
            foreach (var service in Services)
            {
                var running = services.IsRunning(service);
                if (running == false) continue;
                if (running is null || !services.Stop(service))
                    return new CleanupSummary(0, 0, 1, $"O serviço {service} não parou; o cache do Windows Update não foi apagado.");
                stopped.Add(service);
            }
            return delete();
        }
        finally
        {
            for (var index = stopped.Count - 1; index >= 0; index--)
            {
                try { services.Start(stopped[index]); }
                catch (Exception ex) when (ex is not OutOfMemoryException) { /* o Windows inicia o serviço sob demanda */ }
            }
        }
    }
}

/// <summary>
/// Guarda provisória da pasta das cópias dos logs (<c>%ProgramData%\BlackHole\Logs</c>) até a API protegida da
/// restauração assumir a criação: recusa a pasta se ela, a pasta do app ou qualquer item dentro dela for um
/// redirecionamento (junção, link), para a ACL nunca ser aplicada através de um atalho (auditoria SEGURANCA C2).
/// </summary>
public static class LogsFolderGuard
{
    public static string? Problem(string appFolder, string logsFolder, Func<string, bool> isReparsePoint, Func<string, IEnumerable<string>> entries)
    {
        foreach (var level in new[] { appFolder, logsFolder })
            if (isReparsePoint(level)) return "A pasta " + level + " é um redirecionamento; nada foi exportado.";
        foreach (var entry in entries(logsFolder))
            if (isReparsePoint(entry)) return "Há um redirecionamento dentro da pasta das cópias (" + entry + "); nada foi exportado.";
        return null;
    }
}
