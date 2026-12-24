namespace ResetExplode;

// Modo de Jogo — tipos e contratos. Nada neste arquivo toca o Windows: o planejador e o executor trabalham
// só com estes dados e interfaces, e os testes os exercitam com implementações falsas.

/// <summary>Resposta de um detector. "Desconhecido" nunca é tratado como "não": na dúvida, o programa fica aberto.</summary>
public enum DetectionState { Unknown, No, Yes }

/// <summary>De quem é o processo. Só o que pertence ao usuário atual pode ser fechado.</summary>
public enum ProcessOwner { Unknown, CurrentUser, System, OtherUser }

/// <summary>Fotografia de um processo em execução.</summary>
public sealed record ProcessSnapshot(int Pid, string Name, string? ExePath, int ParentPid, bool HasVisibleWindow, int SessionId, long MemoryBytes)
{
    public ProcessOwner Owner { get; init; } = ProcessOwner.Unknown;
    /// <summary>Usado para descartar parentesco falso (PID reaproveitado) e para conferir a identidade antes de agir.</summary>
    public DateTime? StartTimeUtc { get; init; }
    /// <summary>
    /// Tem porta TCP em escuta (servidor local, bot, kernel do Jupyter). Nulo = não deu para saber, e aí a ferramenta
    /// de programação sem janela fica aberta.
    /// </summary>
    public bool? ListensOnTcp { get; init; }
}

/// <summary>Um jogo: o escolhido pela pessoa ou um item da biblioteca.</summary>
public sealed record GameIdentity(string Name, string Store, string? ExePath, string? InstallDir);

/// <summary>Tudo que o planejador precisa. Valores ausentes ou inválidos levam a um plano vazio, nunca a um palpite.</summary>
public sealed record GameModeInput
{
    public IReadOnlyDictionary<int, string[]> ServiceHosts { get; init; } = new Dictionary<int, string[]>();
    public IReadOnlyList<ProcessSnapshot> Processes { get; init; } = Array.Empty<ProcessSnapshot>();
    public GameIdentity? Game { get; init; }
    /// <summary>Jogos instalados conhecidos, para reconhecer "outro jogo" pela pasta. Opcional.</summary>
    public IReadOnlyList<GameIdentity> Library { get; init; } = Array.Empty<GameIdentity>();
    public string? DefaultBrowserExe { get; init; }
    public DetectionState DiscordInCall { get; init; } = DetectionState.Unknown;
    public DetectionState ObsBusy { get; init; } = DetectionState.Unknown;
    /// <summary>Teams, Zoom, Skype, WhatsApp, Telegram, Signal ou Slack em chamada. Desconhecido = todos ficam abertos.</summary>
    public DetectionState CommunicatorsInCall { get; init; } = DetectionState.Unknown;
    public long TotalMemoryBytes { get; init; }
    public long FreeMemoryBytes { get; init; }
    public int SelfPid { get; init; }
    public int CurrentSessionId { get; init; } = -1;
    public string WindowsDirectory { get; init; } = @"C:\Windows";
}

public enum GameModeAction
{
    /// <summary>Não mexer.</summary>
    Keep,
    /// <summary>Pedir o fechamento normal (como clicar no X).</summary>
    AskToClose,
    /// <summary>Encerrar um processo de lista conhecida que não tem janela.</summary>
    CloseWindowless,
    /// <summary>Nunca fechar direto: o produto de virtualização é desligado de forma limpa.</summary>
    VmShutdown,
}

public enum VmProduct { DockerDesktop, VirtualBox, VMware, HyperV, Wsl }

/// <summary>Decisão explicável para um processo.</summary>
public sealed record ProcessDecision(ProcessSnapshot Process, GameModeAction Action, string Rule, string Reason)
{
    /// <summary>Só processos de listas conhecidas podem ser forçados, e só se sumirem da tela ou travarem.</summary>
    public bool AllowForce { get; init; }
    /// <summary>
    /// Argumento de saída limpa do próprio programa. Nenhuma regra preenche mais (o "steam.exe -shutdown" rodava
    /// elevado a partir de uma pasta em que qualquer usuário grava); o fechamento real ignora este campo.
    /// </summary>
    public string? GracefulExitArgs { get; init; }
    public VmProduct? Vm { get; init; }
    /// <summary>Nome de processo do Windows rodando fora da pasta do Windows. Fica aberto, mas é sinalizado.</summary>
    public bool Suspicious { get; init; }
}

public sealed record VmPlanItem(VmProduct Product, string Reason);

public sealed record GameModePlan(IReadOnlyList<ProcessDecision> Decisions, IReadOnlyList<VmPlanItem> VmShutdowns, bool LowMemory, string Summary)
{
    public static GameModePlan Empty(string summary) => new(Array.Empty<ProcessDecision>(), Array.Empty<VmPlanItem>(), false, summary);

    public IEnumerable<ProcessDecision> ToAsk => Decisions.Where(d => d.Action == GameModeAction.AskToClose);
    public IEnumerable<ProcessDecision> ToCloseWindowless => Decisions.Where(d => d.Action == GameModeAction.CloseWindowless);
    public IEnumerable<ProcessDecision> Kept => Decisions.Where(d => d.Action == GameModeAction.Keep);
    /// <summary>Verdadeiro quando o plano não fecha nem desliga nada.</summary>
    public bool HasNoActions => VmShutdowns.Count == 0 && !ToAsk.Any() && !ToCloseWindowless.Any();
}

// ---------------- Contratos com o Windows ----------------

public interface IProcessSource
{
    /// <summary>Lista os processos. Em falha devolve lista vazia (plano vazio), nunca dados parciais inventados.</summary>
    IReadOnlyList<ProcessSnapshot> Snapshot();
}

/// <summary>Estado atual de um processo já planejado.</summary>
public sealed record ProcessLiveState(bool Exists, bool SameIdentity, bool HasVisibleWindow, bool Responding)
{
    public static readonly ProcessLiveState Gone = new(false, false, false, false);
}

public interface IProcessCloser
{
    /// <summary>Confere se o processo ainda existe e se ainda é o mesmo que foi planejado (nome, caminho e hora de início).</summary>
    ProcessLiveState Inspect(ProcessSnapshot process);
    /// <summary>Pede o fechamento normal. Com <paramref name="gracefulExitArgs"/>, usa a saída limpa do próprio programa.</summary>
    bool RequestClose(ProcessSnapshot process, string? gracefulExitArgs);
    bool WaitForExit(ProcessSnapshot process, TimeSpan timeout);
    /// <summary>Encerra o processo. O executor só chama isto para o que o plano permitiu forçar.</summary>
    bool ForceClose(ProcessSnapshot process);
}

public enum VmProbe { Unknown, NotInstalled, Idle, Running }

public sealed record VmShutdownResult(bool Success, int MachinesAffected, string Detail);

public interface IVmController
{
    VmProbe Probe(VmProduct product);
    /// <summary>Desligamento limpo ou salvamento de estado. Nunca encerra o processo da máquina virtual.</summary>
    VmShutdownResult ShutDownCleanly(VmProduct product, TimeSpan timeout);
}

public interface IDefaultBrowser
{
    /// <summary>Caminho do executável do navegador padrão, ou null se não foi possível descobrir.</summary>
    string? ExecutablePath();
}

public interface IVoiceCallDetector
{
    DetectionState DiscordInCall(IReadOnlyList<ProcessSnapshot> processes);
    /// <summary>Algum comunicador (fora o Discord) em chamada. Quem não sabe responder devolve desconhecido.</summary>
    DetectionState CommunicatorsInCall(IReadOnlyList<ProcessSnapshot> processes) => DetectionState.Unknown;
}

public interface IStreamingDetector
{
    DetectionState ObsLiveOrRecording(IReadOnlyList<ProcessSnapshot> processes);
}

// ---------------- Resultado da execução ----------------

public enum GameModeOutcome
{
    /// <summary>Fechou.</summary>
    Closed,
    /// <summary>Já não estava mais aberto quando chegou a vez dele.</summary>
    AlreadyClosed,
    /// <summary>Recebeu o pedido e continua aberto (pode estar perguntando se deseja salvar). Não foi forçado.</summary>
    AskedStillOpen,
    /// <summary>Nada foi feito, com o motivo.</summary>
    Skipped,
    Failed,
}

public sealed record GameModeItemResult(string Target, int? Pid, GameModeAction Action, GameModeOutcome Outcome, string Detail, long FreedBytes)
{
    public bool Forced { get; init; }
    public VmProduct? Vm { get; init; }
}

public sealed record GameModeResult(IReadOnlyList<GameModeItemResult> Items, IReadOnlyList<GameModeStepResult> AfterSteps, long EstimatedFreedBytes, string Summary)
{
    public int Count(GameModeOutcome outcome) => Items.Count(i => i.Outcome == outcome);
}

public sealed record GameModeExecutorOptions
{
    /// <summary>Prazo total para os programas que receberam o pedido de fechar.</summary>
    public TimeSpan AskTimeout { get; init; } = TimeSpan.FromSeconds(12);
    public TimeSpan ForceTimeout { get; init; } = TimeSpan.FromSeconds(3);
    public TimeSpan VmTimeout { get; init; } = TimeSpan.FromSeconds(60);
}

// ---------------- Etapas finais (depois de fechar os programas) ----------------

/// <summary>
/// Etapa que roda depois dos fechamentos. O executor não conhece a implementação: quem monta a sessão
/// entrega a função (ex.: liberar memória, limpar o cache de DNS). Nenhuma etapa altera o registro.
/// </summary>
public sealed record GameModeAfterStep(string Id, string Label, Func<GameModeAfterStepOutcome> Run);

public sealed record GameModeAfterStepOutcome(bool Success, string Detail, long FreedBytes = 0);

public enum GameModeStepState
{
    Done,
    Failed,
    /// <summary>A etapa existe no fluxo, mas ninguém a ligou ainda.</summary>
    NotConfigured,
}

public sealed record GameModeStepResult(string Id, string Label, GameModeStepState State, string Detail, long FreedBytes);

public static class GameModeSteps
{
    public const string FreeMemory = "liberar-memoria";
    public const string FlushDns = "limpar-dns";
    /// <summary>Temporários do usuário (3 Dez 2026), medidos: arquivos e bytes apagados, e os que ficaram por estar em uso.</summary>
    public const string CleanTemp = "limpar-temporarios";
    public const string GpuReset = "reiniciar-video";
    /// <summary>Programas "Pode desligar" deixam de abrir com o Windows (dono, 5 Dez 2026). Volta pelo Desfazer.</summary>
    public const string Startup = "inicializacao";

    /// <summary>Etapas que sempre aparecem no resultado, nesta ordem, mesmo sem implementação ligada.</summary>
    public static readonly (string Id, string Label)[] Standard =
    {
        (FreeMemory, "Liberar memória"),
        (FlushDns, "Limpar o cache de DNS"),
    };
}
