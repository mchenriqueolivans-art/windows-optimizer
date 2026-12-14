namespace ResetExplode;

/// <summary>Com que frequência a Manutenção Programada roda.</summary>
public enum MaintenanceFrequency { Daily, Weekly, Monthly, TenDays }

/// <summary>As quatro tarefas da manutenção. Nenhuma desfaz otimização nem mexe em arquivo pessoal.</summary>
public enum MaintenanceTask { CleanTemp, FlushDns, HealthCheck, AntiCheatCheck }

/// <summary>Uma etapa de uma rodada: o que era, se deu certo e o que aconteceu (texto medido, nunca inventado).</summary>
public sealed class MaintenanceStepRecord
{
    public MaintenanceTask Task { get; set; }
    public bool Ok { get; set; }
    public string Text { get; set; } = "";
    /// <summary>Bytes liberados (só na limpeza).</summary>
    public long Bytes { get; set; }
}

/// <summary>Uma rodada da manutenção (no horário marcado).</summary>
public sealed class MaintenanceRunRecord
{
    public DateTime At { get; set; }
    public bool Automatic { get; set; }
    public List<MaintenanceStepRecord> Steps { get; set; } = new();
}

/// <summary>
/// Manutenção Programada (pedido do dono, 3 Dez 2026, a partir do item do NEX): o que a pessoa escolheu e o que já rodou.
/// Fica no settings.json. As contas de horário são puras para serem testadas sem relógio de verdade.
/// </summary>
public sealed class MaintenanceSettings
{
    public const int Morning = 9, Afternoon = 14, Night = 20;
    /// <summary>O histórico mostra só a última rodada (pedido do dono, 3 Dez 2026).</summary>
    public const int MaxHistory = 1;

    public bool Enabled { get; set; }
    /// <summary>Quando foi ligada: horário que passou ANTES disso não conta como atrasado.</summary>
    public DateTime? EnabledAt { get; set; }
    public MaintenanceFrequency Frequency { get; set; } = MaintenanceFrequency.Weekly;
    public DayOfWeek Day { get; set; } = DayOfWeek.Sunday;
    public int Hour { get; set; } = Night;

    public bool CleanTemp { get; set; } = true;
    public bool FlushDns { get; set; } = true;
    public bool HealthCheck { get; set; } = true;
    public bool AntiCheatCheck { get; set; } = true;

    public DateTime? LastRun { get; set; }
    public List<MaintenanceRunRecord> History { get; set; } = new();

    public bool IsOn(MaintenanceTask task) => task switch
    {
        MaintenanceTask.CleanTemp => CleanTemp,
        MaintenanceTask.FlushDns => FlushDns,
        MaintenanceTask.HealthCheck => HealthCheck,
        _ => AntiCheatCheck,
    };

    public void Set(MaintenanceTask task, bool on)
    {
        switch (task)
        {
            case MaintenanceTask.CleanTemp: CleanTemp = on; break;
            case MaintenanceTask.FlushDns: FlushDns = on; break;
            case MaintenanceTask.HealthCheck: HealthCheck = on; break;
            default: AntiCheatCheck = on; break;
        }
    }

    public IReadOnlyList<MaintenanceTask> ChosenTasks() =>
        MaintenanceRules.AllTasks.Where(IsOn).ToList();

    /// <summary>Guarda a rodada no topo do histórico (máximo <see cref="MaxHistory"/>) e marca a última execução.</summary>
    public void Record(MaintenanceRunRecord run)
    {
        History.Insert(0, run);
        if (History.Count > MaxHistory) History.RemoveRange(MaxHistory, History.Count - MaxHistory);
        LastRun = run.At;
    }
}

/// <summary>Uma tarefa explicada para leigo: título curto e o que ela faz de verdade.</summary>
public sealed record MaintenanceTaskInfo(MaintenanceTask Task, string Title, string Explain, string Icon);

/// <summary>Contas e textos da Manutenção Programada (puros).</summary>
public static class MaintenanceRules
{
    public static readonly IReadOnlyList<MaintenanceTask> AllTasks = new[]
    {
        MaintenanceTask.CleanTemp, MaintenanceTask.FlushDns, MaintenanceTask.HealthCheck, MaintenanceTask.AntiCheatCheck,
    };

    public static readonly IReadOnlyList<MaintenanceTaskInfo> Catalog = new[]
    {
        new MaintenanceTaskInfo(MaintenanceTask.CleanTemp, "Limpar arquivos temporários",
            "Apaga as sobras que programas deixam na pasta Temp. Seus arquivos, fotos e jogos não são tocados.", "Ico.Trash"),
        new MaintenanceTaskInfo(MaintenanceTask.FlushDns, "Renovar o cache de internet (DNS)",
            "Esquece endereços de sites guardados. Ajuda quando uma página ou jogo online não conecta.", "Ico.Globe"),
        new MaintenanceTaskInfo(MaintenanceTask.HealthCheck, "Checar a saúde do PC",
            "Refaz o Diagnóstico: memória, disco, temperatura e o que mais pode estar pesando. Só olha, não muda nada.", "Ico.Activity"),
        new MaintenanceTaskInfo(MaintenanceTask.AntiCheatCheck, "Conferir o Anti-Cheat",
            "Vê se TPM, Secure Boot e o resto continuam ligados, para os jogos não bloquearem. Só olha, não muda nada.", "Ico.ShieldCheck"),
    };

    public static MaintenanceTaskInfo Info(MaintenanceTask task) => Catalog.First(info => info.Task == task);

    /// <summary>O horário marcado mais recente que já chegou (igual ou antes de <paramref name="now"/>).</summary>
    public static DateTime LastSlot(MaintenanceSettings s, DateTime now)
    {
        int hour = Math.Clamp(s.Hour, 0, 23);
        switch (s.Frequency)
        {
            case MaintenanceFrequency.Daily:
            {
                var slot = now.Date.AddHours(hour);
                return slot > now ? slot.AddDays(-1) : slot;
            }
            case MaintenanceFrequency.TenDays:
            {
                // Conta de 10 em 10 dias a partir do dia em que foi ligada (ou do horário mudado).
                var anchor = (s.EnabledAt ?? now).Date.AddHours(hour);
                int steps = (int)Math.Floor((now - anchor).TotalDays / 10);
                return anchor.AddDays(steps * 10);
            }
            case MaintenanceFrequency.Monthly:
            {
                var slot = new DateTime(now.Year, now.Month, 1).AddHours(hour);
                return slot > now ? slot.AddMonths(-1) : slot;
            }
            default:
            {
                int back = ((int)now.DayOfWeek - (int)s.Day + 7) % 7;
                var slot = now.Date.AddDays(-back).AddHours(hour);
                return slot > now ? slot.AddDays(-7) : slot;
            }
        }
    }

    /// <summary>O próximo horário marcado depois de <paramref name="now"/>.</summary>
    public static DateTime NextSlot(MaintenanceSettings s, DateTime now)
    {
        var last = LastSlot(s, now);
        return s.Frequency switch
        {
            MaintenanceFrequency.Daily => last.AddDays(1),
            MaintenanceFrequency.Monthly => last.AddMonths(1),
            MaintenanceFrequency.TenDays => last.AddDays(10),
            _ => last.AddDays(7),
        };
    }

    /// <summary>
    /// Hora de rodar: ligada, com tarefa escolhida, e um horário marcado passou depois da última rodada e de quando foi
    /// ligada. PC desligado no horário? Roda assim que o Hermes abrir de novo (uma vez só, não uma por horário perdido).
    /// </summary>
    public static bool IsDue(MaintenanceSettings s, DateTime now)
    {
        if (!s.Enabled || s.ChosenTasks().Count == 0) return false;
        var slot = LastSlot(s, now);
        var since = Max(s.LastRun, s.EnabledAt);
        return since is null || slot > since.Value;
    }

    /// <summary>A manutenção automática espera (não roda agora) com tela cheia ou jogo aberto (dono, 14 Dez 2026). Puro.</summary>
    public static bool WaitForGame(bool fullScreenOrBusy, string? runningGame) =>
        fullScreenOrBusy || !string.IsNullOrWhiteSpace(runningGame);

    /// <summary>
    /// Para a manutenção esperar, o candidato precisa ter janela e não ser programa que o Modo de Jogo já trata como
    /// "fechável" (papel de parede animado, música, nuvem, navegador, atualizador...). Senão um Wallpaper Engine aberto
    /// o dia todo seguraria a manutenção para sempre. Puro.
    /// </summary>
    public static bool CountsAsGame(RunningGame? game) =>
        game is not null && game.Process.HasVisibleWindow &&
        GameModeCatalog.ClosableGroupOf(GameModeCatalog.Normalize(game.Process.Name), game.Process.ExePath, lowMemory: true) is null;

    private static DateTime? Max(DateTime? a, DateTime? b) =>
        a is null ? b : b is null ? a : (a > b ? a : b);

    private static readonly string[] DayNames = { "domingo", "segunda", "terça", "quarta", "quinta", "sexta", "sábado" };
    private static readonly string[] DayShort = { "Dom", "Seg", "Ter", "Qua", "Qui", "Sex", "Sáb" };

    public static string DayName(DayOfWeek day) => DayNames[(int)day];
    public static string DayShortName(DayOfWeek day) => DayShort[(int)day];

    /// <summary>"Toda semana, domingo às 20h" / "Todo dia às 9h" / "Todo mês, no dia 1 às 14h".</summary>
    public static string ScheduleText(MaintenanceSettings s) => s.Frequency switch
    {
        MaintenanceFrequency.Daily => $"Todo dia às {s.Hour}h",
        MaintenanceFrequency.Monthly => $"Todo mês, no dia 1 às {s.Hour}h",
        MaintenanceFrequency.TenDays => $"A cada 10 dias às {s.Hour}h",
        _ => $"Toda semana, {DayName(s.Day)} às {s.Hour}h",
    };

    /// <summary>"Hoje às 20h" / "Amanhã às 9h" / "Dom, 7 Dez às 20h".</summary>
    public static string WhenText(DateTime at, DateTime now)
    {
        if (at.Date == now.Date) return $"Hoje às {at.Hour}h";
        if (at.Date == now.Date.AddDays(1)) return $"Amanhã às {at.Hour}h";
        return $"{DayShortName(at.DayOfWeek)}, {ShortDate.Day(at, (DateTimeOffset)now)} às {at.Hour}h";
    }

    /// <summary>"Hoje às 20:14" / "Ontem às 9:02" / "7 Dez às 20:00" — para o histórico.</summary>
    public static string PastText(DateTime at, DateTime now)
    {
        string time = at.ToString("H:mm");
        if (at.Date == now.Date) return "Hoje às " + time;
        if (at.Date == now.Date.AddDays(-1)) return "Ontem às " + time;
        return $"{ShortDate.Day(at, (DateTimeOffset)now)} às {time}";
    }

    /// <summary>"4 de 4 feitas · 245 MB liberados" (só conta o que foi medido).</summary>
    public static string Summary(MaintenanceRunRecord run)
    {
        int ok = run.Steps.Count(step => step.Ok);
        long bytes = run.Steps.Sum(step => step.Bytes);
        // Frases inteiras (não "feita"/"feitas" soltos) para o tradutor da interface reconhecer cada pedaço.
        var text = run.Steps.Count == 0 ? "Nada para fazer" : run.Steps.Count == 1 ? $"{ok} de 1 feita" : $"{ok} de {run.Steps.Count} feitas";
        if (bytes > 0) text += $" · {FormatBytes(bytes)} liberados";
        return text;
    }

    public static string FormatBytes(long bytes) =>
        bytes >= 1L << 30 ? $"{bytes / (double)(1L << 30):0.0} GB"
        : bytes >= 1L << 20 ? $"{bytes / (double)(1L << 20):0} MB"
        : $"{Math.Max(1, bytes / 1024)} KB";
}
