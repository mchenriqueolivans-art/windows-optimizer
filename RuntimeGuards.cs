namespace ResetExplode;

/// <summary>
/// Travas de execução (auditoria M1). No modo de teste nada é gravado no Windows, nem para "desfazer". Fora dele, um
/// motor que grava no Windows sem diário (recorder nulo) recusa depois que o app foi iniciado: no app o diário sempre
/// existe (real ou bloqueado); nulo só acontece nos testes, que nunca chamam <see cref="MarkAppStarted"/>.
/// </summary>
public static class RuntimeGuards
{
    public const string TestModeMessage = "Modo de teste: nada é alterado no Windows.";
    public const string NoJournalMessage = "O diário de alterações não está disponível; nada foi alterado.";

    /// <summary>Definido uma vez por <c>RestoreRuntime.InitializeForApp</c>.</summary>
    public static bool TestMode { get; set; }

    /// <summary>Verdadeiro depois que o aplicativo real preparou o diário (ou o bloqueio).</summary>
    public static bool AppStarted { get; private set; }

    public static void MarkAppStarted() => AppStarted = true;

    public static void ThrowIfTestMode()
    {
        if (TestMode) throw new InvalidOperationException(TestModeMessage);
    }

    /// <summary>Chamado por quem grava no Windows antes de agir, com o diário que vai usar.</summary>
    public static void RequireWritable(ChangeRecorder? recorder)
    {
        ThrowIfTestMode();
        if (recorder is null && AppStarted) throw new InvalidOperationException(NoJournalMessage);
    }
}
