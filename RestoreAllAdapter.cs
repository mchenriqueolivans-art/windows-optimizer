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
        var games = UndoGameConfigs(); // gráficos e VSync do VALORANT/Fortnite do botão 2 também voltam ao desinstalar
        if (result is null)
            return new UninstallRestoreOutcome(false, "Outra restauração já estava em andamento; tente desinstalar de novo em instantes.", -1);
        var outcome = UninstallOutcomeMapper.From(result);
        // Jogo aberto ou arquivo travado: a config daquele jogo não voltou, e o relatório da desinstalação diz isso.
        return games.Count == 0 ? outcome : outcome with { ReportText = outcome.ReportText + "\n" + string.Join("\n", games) };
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

    /// <summary>
    /// Devolve a config dos jogos guardada nas configurações da conta. Na tarefa de logon (roda como SYSTEM) não há
    /// cópias nesse perfil e nada acontece; quem desinstala pela própria conta tem os jogos de volta.
    /// </summary>
    /// <returns>Os avisos quando a config de algum jogo NÃO voltou (vazio quando tudo voltou ou não havia nada).</returns>
    private static IReadOnlyList<string> UndoGameConfigs()
    {
        try
        {
            var settings = AppSettings.Load();
            if (settings.GameConfigBackups.Count == 0) return Array.Empty<string>();
            var notes = GameConfigTweaks.Restore(settings);
            return settings.GameConfigBackups.Count == 0 ? Array.Empty<string>()
                : notes.Append("A configuração desse jogo ficou como o HIDRA deixou (gráficos em 1, VSync desligado); dá para mudar no próprio jogo.").ToList();
        }
        catch (Exception ex) { return new[] { "A configuração dos jogos não pôde ser conferida: " + ex.Message }; }
    }
}
