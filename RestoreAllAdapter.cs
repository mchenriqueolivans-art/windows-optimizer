namespace ResetExplode;

/// <summary>
/// O desinstalador (<see cref="UninstallFlow"/>) sobre a camada real de restauração (<see cref="RestoreRuntime"/>):
/// diário em %ProgramData%\BlackHole, cópia do restaurador fora da pasta do app e a tarefa de logon.
/// Só no aplicativo; os testes usam falsos de <see cref="IRestoreAll"/>.
/// </summary>
public sealed class RestoreAllAdapter : IRestoreAll
{
    private RecoveryFootprint? _footprint;

    /// <summary>Lido na primeira vez que o desinstalador pergunta (depois da restauração, que pode ter mudado a tarefa).</summary>
    public RecoveryFootprint Footprint => _footprint ??= RestoreRuntime.Footprint();

    public UninstallRestoreOutcome RunRestoreAll()
    {
        var result = RestoreRuntime.RestoreAll("Desinstalação do HIDRA Optimizer.");
        UndoSavedQuickFixes(); // correções de um clique do Diagnóstico também voltam (o app promete que tudo volta)
        return result is null
            ? new UninstallRestoreOutcome(false, "Outra restauração já estava em andamento; tente desinstalar de novo em instantes.", -1)
            : UninstallOutcomeMapper.From(result);
    }

    /// <summary>Desfaz as correções do Diagnóstico guardadas nas configurações; as que falharem ficam guardadas.</summary>
    private static void UndoSavedQuickFixes()
    {
        try
        {
            var settings = AppSettings.Load();
            if (settings.QuickFixBackups.Count == 0) return;
            settings.QuickFixBackups = settings.QuickFixBackups.OrderByDescending(b => b.At)
                .Where(backup => !QuickFixRunner.Undo(backup).Ok).ToList();
            settings.Save();
        }
        catch (Exception) { /* o desinstalador segue; o resto já foi restaurado */ }
    }
}
