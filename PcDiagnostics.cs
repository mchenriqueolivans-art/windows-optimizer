using System.Text.RegularExpressions;

namespace ResetExplode;

/// <summary>Gravidade de um achado do diagnóstico, na ordem em que a tela os mostra (pior primeiro).</summary>
public enum DiagnosticSeverity { Good = 0, Warning = 1, Critical = 2 }

/// <summary>Quem resolve o achado: o app (ao Otimizar/na Inicialização), um passo a passo (hardware/BIOS) ou nada.</summary>
public enum DiagnosticFix { None, AutoFix, Guide }

/// <summary>Um "assassino de FPS" ou problema encontrado no PC, com gravidade e como resolver.</summary>
/// <param name="Scored">false = informa, mas não desconta da nota (ex.: TPM/Secure Boot: compatibilidade, não desempenho).</param>
/// <remarks>Severity Good = item CONFERIDO e em ordem (aparece em "Conferido neste PC", nunca desconta nem vira recomendação).</remarks>
public sealed record DiagnosticFinding(string Id, string Title, string Detail, DiagnosticSeverity Severity, DiagnosticFix Fix, string? HowTo = null, bool Scored = true);

/// <summary>Histórico do log Sistema: quanto tempo ele cobre e o que apareceu nesse período (nulo = não deu para ler).</summary>
public sealed record StabilityReading(TimeSpan Coverage, int BlueScreens, int UnexpectedShutdowns, int HardwareErrors);

/// <summary>Um dispositivo com problema no Gerenciador de Dispositivos (código do Windows, ex.: 28 = sem driver).</summary>
public sealed record DeviceProblem(string Name, int Code);

/// <summary>A placa de rede que leva à internet agora e quem fez o driver dela.</summary>
public sealed record NetworkDriverReading(string Adapter, bool Wireless, string Provider, string? Version);

/// <summary>Monitor da janela: Hz em uso e o maior Hz que o Windows oferece na MESMA resolução (0 = não informado).</summary>
public sealed record MonitorReading(int Width, int Height, int CurrentHz, int MaxHz);

/// <summary>TPM (versão 1.2 / 2.0; 0 = não encontrado; nulo = não lido) e Secure Boot (nulo = não lido, ex.: BIOS legado).</summary>
public sealed record SecurityReading(int? TpmMajorVersion, bool? SecureBoot);

/// <summary>Placa de vídeo e o driver dela (Basic = "Adaptador de Vídeo Básico da Microsoft", ou seja, sem driver).</summary>
public sealed record GpuDriverReading(string Name, string? Version, DateTime? Date, bool Basic);

/// <summary>
/// Compressão de vídeo H.264 feita pela placa (a que transmitir a tela usa). Available nulo = não lido.
/// Cpu = nome do processador (para saber se ele tem vídeo integrado que pode estar desligado).
/// </summary>
public sealed record VideoEncoderReading(bool? Available, string? Cpu);

/// <summary>
/// Mouse e teclado (configurações do Windows desta conta; nulo = não lido). PointerPrecision = "Aprimorar precisão do
/// ponteiro" (aceleração). FilterKeys = Teclas de Filtragem ligadas (ignoram toques rápidos). StickyHotkey = Shift 5x abre
/// as Teclas de Aderência no meio do jogo.
/// </summary>
public sealed record InputReading(bool? PointerPrecision, bool? FilterKeys, bool? StickyHotkey, bool? FilterHotkey);

/// <summary>Tudo que o diagnóstico leu (cada parte pode faltar: o achado diz "não lido" em vez de inventar).</summary>
public sealed record DiagnosticsInput(
    IReadOnlyList<MemoryModuleReading>? Memory,
    int EnabledStartup,
    StabilityReading? Stability = null,
    IReadOnlyList<DeviceProblem>? Devices = null,
    NetworkDriverReading? Network = null,
    MonitorReading? Monitor = null,
    SecurityReading? Security = null,
    IReadOnlyList<GpuDriverReading>? Gpus = null,
    InputReading? Input = null,
    DateTime? Now = null,
    bool? BackgroundCapture = null,
    string? PowerScheme = null,
    ValorantReading? Valorant = null,
    FortniteReading? Fortnite = null,
    bool IntegratedGraphicsOnly = false,
    VideoEncoderReading? VideoEncoder = null);

/// <summary>Leitura de um pente de memória, já com o que o diagnóstico precisa (puro, sem WMI).</summary>
public sealed record MemoryModuleReading(long CapacityBytes, int RunningSpeed, int RatedSpeed, int PartNumberSpeed, string? Channel);

/// <summary>
/// Diagnóstico do PC (parte PURA): decide os achados a partir de leituras já feitas. Mesma entrada, mesmos achados;
/// nada de WMI, registro ou I/O aqui (isso fica em <see cref="PcDiagnosticsCollector"/>). Detecta "assassinos de FPS
/// escondidos" (RAM em canal único, XMP/EXPO desligado) e inicialização pesada.
/// </summary>
public static class PcDiagnostics
{
    // Velocidades que aparecem no part number do kit (ex.: CMK32GX5M2B6000C30 → 6000). Mesmas do "Meu PC".
    private static readonly Regex SpeedInPart = new(
        @"(?<!\d)(2133|2400|2666|2933|3000|3200|3466|3600|3733|3800|4000|4133|4266|4400|4800|5200|5600|5800|6000|6200|6400|6600|6800|7000|7200|7400|7600|7800|8000|8200|8400|8800)(?!\d)",
        RegexOptions.Compiled);

    private static readonly Regex ChannelInLocator = new(
        @"(?i)(?:channel|chan|ch)[\s_-]*([A-H0-9])|dimm[\s_-]*([A-H])\d|(?:^|[^A-Za-z])([A-H])[12](?:$|[^0-9])",
        RegexOptions.Compiled);

    /// <summary>A velocidade (MT/s) escrita no part number do módulo, ou 0 se não houver. Puro.</summary>
    public static int SpeedFromPartNumber(string? partNumber)
    {
        if (string.IsNullOrWhiteSpace(partNumber)) return 0;
        var m = SpeedInPart.Match(partNumber);
        return m.Success ? int.Parse(m.Value) : 0;
    }

    /// <summary>A letra do canal deduzida do nome do slot (DIMM_A2 → "A"), ou null. Puro.</summary>
    public static string? ChannelFromLocator(string? locator)
    {
        if (string.IsNullOrWhiteSpace(locator)) return null;
        var m = ChannelInLocator.Match(locator);
        if (!m.Success) return null;
        for (int g = 1; g <= 3; g++) if (m.Groups[g].Success) return m.Groups[g].Value.ToUpperInvariant();
        return null;
    }

    /// <summary>Achados de memória (single-channel e XMP/EXPO desligado). Puro.</summary>
    public static IEnumerable<DiagnosticFinding> AnalyzeMemory(IReadOnlyList<MemoryModuleReading>? modules)
    {
        if (modules is null || modules.Count == 0) yield break;

        // Single-channel: 1 pente, ou 2+ comprovadamente no mesmo canal (só avisa quando dá pra ter certeza).
        bool oneStick = modules.Count == 1;
        bool sameChannel = modules.Count >= 2 && modules.All(m => !string.IsNullOrEmpty(m.Channel))
                           && modules.Select(m => m.Channel).Distinct().Count() < 2;
        if (oneStick || sameChannel)
            yield return new DiagnosticFinding("ram-single-channel", "RAM em canal único (single-channel)",
                oneStick
                    ? "Só um pente de memória está instalado. Em jogos isso costuma custar 10–20% de FPS — a banda da memória vira gargalo (ainda mais com gráficos integrados)."
                    : "Os pentes estão no mesmo canal, então a RAM não roda em dual-channel. Em jogos isso custa FPS.",
                DiagnosticSeverity.Critical, DiagnosticFix.Guide,
                oneStick
                    ? "Instale um segundo pente IGUAL (mesma capacidade e velocidade) no slot do outro canal — veja o manual da placa, normalmente os slots 2 e 4 — para ativar o dual-channel."
                    : "Mova os pentes para os slots de canais diferentes recomendados no manual da placa (normalmente A2 e B2).");

        // XMP/EXPO desligado: roda abaixo da velocidade escrita no part number (mesma margem do "Meu PC": 5%).
        int running = modules.Where(m => m.RunningSpeed > 0).Select(m => m.RunningSpeed).DefaultIfEmpty(0).Min();
        int part = modules.Select(m => m.PartNumberSpeed).DefaultIfEmpty(0).Max();
        int rated = modules.Select(m => m.RatedSpeed).DefaultIfEmpty(0).Max();
        if (running > 0 && part > 0 && running < part * 0.95)
            yield return new DiagnosticFinding("ram-xmp-off", "Memória abaixo da velocidade (XMP/EXPO desligado)",
                $"A RAM roda a {running} MT/s, mas o kit é de {part} MT/s. Sem o perfil XMP (Intel) ou EXPO (AMD) ligado, você perde velocidade de memória — e FPS — de graça.",
                DiagnosticSeverity.Warning, DiagnosticFix.Guide,
                "Entre no BIOS/UEFI (tecla Del ou F2 ao ligar o PC), ative o perfil XMP (ou EXPO/DOCP), salve e reinicie.");
        else if (running > 0 && part == 0 && rated > 0 && running < rated)
            yield return new DiagnosticFinding("ram-below-rated", "Memória abaixo da velocidade nominal",
                $"A RAM roda a {running} de {rated} MT/s. Pode ser o perfil XMP/EXPO desligado na BIOS.",
                DiagnosticSeverity.Warning, DiagnosticFix.Guide,
                "Confira no BIOS/UEFI se o perfil XMP/EXPO está ligado.");
    }

    /// <summary>Achado de inicialização pesada. Puro.</summary>
    public static IEnumerable<DiagnosticFinding> AnalyzeStartup(int enabledStartupCount)
    {
        if (enabledStartupCount >= 10)
            yield return new DiagnosticFinding("startup-heavy", "Muitos programas na inicialização",
                $"{enabledStartupCount} programas abrem junto com o Windows, deixando o boot mais lento e gastando recursos em segundo plano enquanto você joga.",
                DiagnosticSeverity.Warning, DiagnosticFix.AutoFix,
                "Desligue os que você não precisa na aba Inicialização (é reversível).");
    }

    /// <summary>Junta os achados de todas as leituras já feitas, pior primeiro. Puro.</summary>
    public static IReadOnlyList<DiagnosticFinding> Analyze(IReadOnlyList<MemoryModuleReading>? modules, int enabledStartupCount) =>
        Analyze(new DiagnosticsInput(modules, enabledStartupCount));

    /// <summary>Todas as leituras (3 Dez 2026: + estabilidade, dispositivos, rede, monitor, TPM/Secure Boot). Pior primeiro. Puro.</summary>
    public static IReadOnlyList<DiagnosticFinding> Analyze(DiagnosticsInput input) =>
        AnalyzeMemory(input.Memory).Concat(AnalyzeStartup(input.EnabledStartup))
            .Concat(AnalyzeStability(input.Stability))
            .Concat(AnalyzeDevices(input.Devices))
            .Concat(AnalyzeNetwork(input.Network))
            .Concat(AnalyzeMonitor(input.Monitor))
            .Concat(AnalyzeSecurity(input.Security))
            .Concat(AnalyzeGpuDrivers(input.Gpus, input.Now ?? DateTime.Now))
            .Concat(AnalyzeVideoEncoder(input.VideoEncoder, input.Gpus))
            .Concat(AnalyzeInput(input.Input))
            .Concat(AnalyzeGameCapture(input.BackgroundCapture))
            .Concat(AnalyzePowerPlan(input.PowerScheme))
            .Concat(AnalyzeValorant(input.Valorant, input.Monitor))
            .Concat(AnalyzeFortnite(input.Fortnite, input.Monitor, input.IntegratedGraphicsOnly))
            .OrderByDescending(f => f.Severity).ToList();

    /// <summary>NVIDIA de entrada que saem de fábrica sem NVENC (tabela oficial de NVENC da NVIDIA).</summary>
    private static readonly Regex NvidiaWithoutNvenc = new(@"\b(GT\s?10[13]0|MX\s?(1[13]0|150|2[35]0|3[35]0|450))\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Modelo do Intel: "i5-12400F" / "Ultra 7 265KF" (letras do fim: F = vem sem vídeo integrado).</summary>
    private static readonly Regex IntelModel = new(@"\b(?:i[3579]-|Ultra \d |Pentium\b.*?|Celeron\b.*?)(\d{3,5})([A-Z]{0,3})\b",
        RegexOptions.CultureInvariant);

    /// <summary>Intel Core/Ultra/Pentium/Celeron com vídeo integrado (o modelo não termina em F). Puro.</summary>
    public static bool IntelHasGraphics(string? cpu)
    {
        if (cpu is null || !cpu.Contains("Intel", StringComparison.OrdinalIgnoreCase)) return false;
        var m = IntelModel.Match(cpu);
        return m.Success && !m.Groups[2].Value.EndsWith('F');
    }

    /// <summary>
    /// Compressão de vídeo na placa (14 Dez 2026, pedido do dono depois de um jogador não conseguir transmitir no
    /// HIDRA CORE): sem ela, transmitir a tela usa o processador e pesa no jogo. Informa e explica o motivo provável;
    /// não desconta da nota (não muda o FPS de quem só joga). Puro.
    /// </summary>
    public static IEnumerable<DiagnosticFinding> AnalyzeVideoEncoder(VideoEncoderReading? r, IReadOnlyList<GpuDriverReading>? gpus)
    {
        if (r?.Available is not bool available) yield break;
        if (available)
        {
            yield return new DiagnosticFinding("video-encoder-ok", "Compressão de vídeo na placa",
                "Disponível: transmitir a tela (HIDRA CORE, Discord, OBS) usa a placa de vídeo, sem pesar no jogo.",
                DiagnosticSeverity.Good, DiagnosticFix.None);
            yield break;
        }
        var list = gpus ?? Array.Empty<GpuDriverReading>();
        const string title = "Sem compressão de vídeo na placa";
        const string cpuLoad = " Transmitir a tela (HIDRA CORE, Discord, OBS) vai usar o processador e pode pesar no jogo.";
        if (list.FirstOrDefault(g => g.Basic) is not null)
        {
            yield return new DiagnosticFinding("video-encoder-missing", title,
                "A placa de vídeo está sem driver, então a compressão de vídeo dela não funciona." + cpuLoad,
                DiagnosticSeverity.Warning, DiagnosticFix.Guide,
                "Instale o driver da placa pelo site oficial (NVIDIA, AMD ou Intel). Com o driver, a compressão de vídeo volta sozinha.",
                Scored: false);
            yield break;
        }
        if (list.FirstOrDefault(g => NvidiaWithoutNvenc.IsMatch(g.Name)) is { } weak)
        {
            yield return new DiagnosticFinding("video-encoder-missing", title,
                $"{weak.Name}: este modelo sai de fábrica sem compressão de vídeo (NVENC); a NVIDIA tira esse recurso dos modelos de entrada." + cpuLoad,
                DiagnosticSeverity.Warning, DiagnosticFix.Guide,
                "Não tem conserto por programa. Se o processador tiver vídeo integrado (Intel sem \"F\" no modelo ou AMD com \"G\"), ligue ele na BIOS (opção \"iGPU Multi-Monitor\" ou \"Integrated Graphics\") e instale o driver dele: a transmissão passa a usar a compressão dele. Senão, transmita em 720p e 30 FPS para pesar menos.",
                Scored: false);
            yield break;
        }
        bool intelGpu = list.Any(g => g.Name.Contains("Intel", StringComparison.OrdinalIgnoreCase));
        if (!intelGpu && IntelHasGraphics(r.Cpu))
        {
            yield return new DiagnosticFinding("video-encoder-missing", title,
                "O processador Intel tem vídeo integrado (com compressão de vídeo), mas ele está desligado ou sem driver." + cpuLoad,
                DiagnosticSeverity.Warning, DiagnosticFix.Guide,
                "1) Entre na BIOS/UEFI (tecla Del ou F2 ao ligar). 2) Ligue \"iGPU Multi-Monitor\" (ou \"Internal Graphics: Enabled\"). 3) No Windows, instale o driver de vídeo da Intel. O monitor continua na sua placa de vídeo: o vídeo integrado só ajuda na transmissão.",
                Scored: false);
            yield break;
        }
        var names = string.Join(", ", list.Select(g => g.Name));
        yield return new DiagnosticFinding("video-encoder-missing", title,
            (names.Length > 0 ? names + ": nenhuma" : "Nenhuma") + " compressão de vídeo foi encontrada na placa. Costuma ser driver de vídeo com problema." + cpuLoad,
            DiagnosticSeverity.Warning, DiagnosticFix.Guide,
            "Reinstale o driver de vídeo pelo site oficial (NVIDIA, AMD ou Intel), escolhendo a instalação limpa se o instalador oferecer, e reinicie o PC.",
            Scored: false);
    }

    private static readonly string[] Months = { "Jan", "Fev", "Mar", "Abr", "Mai", "Jun", "Jul", "Ago", "Set", "Out", "Nov", "Dez" };
    private static string Day(DateTime d) => $"{d.Day} {Months[d.Month - 1]} {d.Year}";

    /// <summary>Driver de vídeo com mais de 6 meses fica para trás em jogos novos (os fabricantes soltam correções todo mês).</summary>
    public static readonly TimeSpan GpuDriverMaxAge = TimeSpan.FromDays(180);

    /// <summary>Driver de vídeo: sem driver (adaptador básico) é crítico; com mais de 6 meses, atenção; senão, conferido. Puro.</summary>
    public static IEnumerable<DiagnosticFinding> AnalyzeGpuDrivers(IReadOnlyList<GpuDriverReading>? gpus, DateTime now)
    {
        if (gpus is null) yield break;
        foreach (var g in gpus)
        {
            if (g.Basic)
            {
                yield return new DiagnosticFinding("gpu-no-driver", "Placa de vídeo sem driver",
                    "O Windows está usando o Adaptador de Vídeo Básico da Microsoft: sem o driver da placa, os jogos rodam muito mal ou nem abrem.",
                    DiagnosticSeverity.Critical, DiagnosticFix.Guide,
                    "Instale o driver pelo site oficial: NVIDIA (nvidia.com/drivers), AMD (página do seu modelo, instalador completo AMD Software: Adrenalin Edition) ou Intel (intel.com, Assistente de Driver e Suporte). Na AMD, evite o instalador pequeno de detecção automática: ele costuma travar. Em notebook, o site do fabricante do notebook também serve.");
                continue;
            }
            var version = string.IsNullOrWhiteSpace(g.Version) ? "" : " " + g.Version!.Trim();
            if (g.Date is { } date && date <= now && now - date > GpuDriverMaxAge)
                yield return new DiagnosticFinding("gpu-old-driver", "Driver de vídeo desatualizado",
                    $"{g.Name}: driver{version} de {Day(date)}, com mais de 6 meses. Drivers novos trazem correções e desempenho para jogos recentes.",
                    DiagnosticSeverity.Warning, DiagnosticFix.Guide,
                    "Atualize pelo site oficial: NVIDIA App / nvidia.com/drivers, AMD (página do seu modelo, instalador completo AMD Software: Adrenalin Edition; evite o instalador pequeno de detecção automática, que costuma travar), ou Intel Assistente de Driver e Suporte. Escolha a instalação limpa se o instalador oferecer.");
            else
                yield return new DiagnosticFinding("gpu-driver-ok", "Driver de vídeo",
                    $"{g.Name}: driver{version}" + (g.Date is { } d ? $" de {Day(d)}." : " (data não informada)."),
                    DiagnosticSeverity.Good, DiagnosticFix.None);
        }
    }

    /// <summary>
    /// Mouse e teclado: aceleração do ponteiro atrapalha a mira (o mesmo movimento anda distâncias diferentes); Teclas de
    /// Filtragem ignoram toques rápidos; o atalho Shift 5x das Teclas de Aderência abre uma janela no meio do jogo.
    /// Não mexem no FPS, então não descontam da nota. Puro.
    /// </summary>
    public static IEnumerable<DiagnosticFinding> AnalyzeInput(InputReading? i)
    {
        if (i is null) yield break;
        if (i.PointerPrecision == true)
            yield return new DiagnosticFinding("mouse-acceleration", "Aceleração do mouse ligada",
                "\"Aprimorar precisão do ponteiro\" está ligado: o mesmo movimento do mouse anda distâncias diferentes conforme a velocidade, o que atrapalha a memória muscular da mira (jogos sem raw input sentem mais).",
                DiagnosticSeverity.Warning, DiagnosticFix.AutoFix,
                "1) Clique no botão abaixo (abre as Propriedades do Mouse na aba Opções de ponteiro). 2) Desmarque \"Aprimorar precisão do ponteiro\". 3) Clique em OK.",
                Scored: false);
        if (i.FilterKeys == true)
            yield return new DiagnosticFinding("keyboard-filter-keys", "Teclas de Filtragem ligadas",
                "O Windows está ignorando toques rápidos ou repetidos no teclado. Em jogo isso parece tecla \"falhando\" ou atrasada.",
                DiagnosticSeverity.Warning, DiagnosticFix.AutoFix,
                "1) Clique no botão abaixo (abre Acessibilidade › Teclado). 2) Desligue \"Teclas de Filtragem\".",
                Scored: false);
        var hotkeys = new List<string>();
        if (i.StickyHotkey == true) hotkeys.Add("Shift 5 vezes (Teclas de Aderência)");
        if (i.FilterHotkey == true && i.FilterKeys != true) hotkeys.Add("segurar o Shift direito 8 segundos (Teclas de Filtragem)");
        if (hotkeys.Count > 0)
            yield return new DiagnosticFinding("keyboard-accessibility-hotkeys", "Atalhos de acessibilidade ativos",
                $"Apertar {string.Join(" ou ", hotkeys)} abre uma janela do Windows por cima do jogo e tira você da partida.",
                DiagnosticSeverity.Warning, DiagnosticFix.AutoFix,
                "1) Clique no botão abaixo (abre Acessibilidade › Teclado). 2) Abra \"Teclas de Aderência\" e desligue o \"Atalho de teclado\". 3) Faça o mesmo em \"Teclas de Filtragem\".",
                Scored: false);
        if (i.PointerPrecision == false && i.FilterKeys != true && hotkeys.Count == 0)
            yield return new DiagnosticFinding("input-ok", "Mouse e teclado",
                "Aceleração do mouse desligada e nenhum atalho de acessibilidade que abra janela no meio do jogo.",
                DiagnosticSeverity.Good, DiagnosticFix.None);
        else if (i.PointerPrecision == false)
            yield return new DiagnosticFinding("mouse-ok", "Mouse", "Aceleração do mouse desligada (mira 1:1).",
                DiagnosticSeverity.Good, DiagnosticFix.None);
    }

    /// <summary>"15 horas" / "3 dias" / "30 dias": o período que o histórico cobre de verdade.</summary>
    public static string CoverageText(TimeSpan coverage)
    {
        if (coverage.TotalHours >= 48) return $"{(int)coverage.TotalDays} dias";
        int hours = Math.Max(1, (int)coverage.TotalHours);
        return hours == 1 ? "1 hora" : $"{hours} horas";
    }

    /// <summary>
    /// Telas azuis, desligamentos inesperados e erros de hardware (WHEA) no log Sistema, sempre ditos com o período que
    /// o histórico cobre ("0 em 15 horas", nunca "estável há 30 dias" sem ter 30 dias). São indícios, não laudo de peça. Puro.
    /// </summary>
    public static IEnumerable<DiagnosticFinding> AnalyzeStability(StabilityReading? s)
    {
        if (s is null)
        {
            yield return new DiagnosticFinding("stability-unread", "Estabilidade: histórico não lido",
                "O Windows não deixou ler o log de eventos agora. Nada foi concluído sobre telas azuis.",
                DiagnosticSeverity.Good, DiagnosticFix.None);
            yield break;
        }
        var period = CoverageText(s.Coverage);
        bool shortHistory = s.Coverage < TimeSpan.FromDays(3);
        if (s.BlueScreens > 0)
            yield return new DiagnosticFinding("stability-bsod",
                s.BlueScreens == 1 ? "1 tela azul no histórico" : $"{s.BlueScreens} telas azuis no histórico",
                $"O Windows registrou {(s.BlueScreens == 1 ? "1 tela azul" : $"{s.BlueScreens} telas azuis")} nos últimos {period}. Costuma ser driver (vídeo, chipset), memória instável ou temperatura — é um indício, não prova de peça com defeito.",
                s.BlueScreens >= 3 ? DiagnosticSeverity.Critical : DiagnosticSeverity.Warning, DiagnosticFix.Guide,
                "1) Atualize o driver de vídeo e o do chipset pelo site do fabricante. 2) Se usa XMP/EXPO ou overclock, teste sem. 3) Rode o \"Diagnóstico de Memória do Windows\" (menu Iniciar). 4) Confira a temperatura da CPU e da GPU em jogo.");
        if (s.UnexpectedShutdowns > 0)
            yield return new DiagnosticFinding("stability-shutdown",
                s.UnexpectedShutdowns == 1 ? "1 desligamento inesperado" : $"{s.UnexpectedShutdowns} desligamentos inesperados",
                $"O PC desligou sem o Windows encerrar {(s.UnexpectedShutdowns == 1 ? "1 vez" : $"{s.UnexpectedShutdowns} vezes")} nos últimos {period}. Pode ser queda de energia, botão segurado, fonte fraca ou travamento.",
                DiagnosticSeverity.Warning, DiagnosticFix.Guide,
                "Se não foi queda de luz nem você segurando o botão: confira a temperatura, a fonte e se o PC trava em jogo. Um nobreak ou filtro de linha ajuda com quedas de energia.");
        if (s.HardwareErrors > 0)
            yield return new DiagnosticFinding("stability-whea",
                s.HardwareErrors == 1 ? "1 erro de hardware registrado" : $"{s.HardwareErrors} erros de hardware registrados",
                $"O Windows anotou {(s.HardwareErrors == 1 ? "1 erro" : $"{s.HardwareErrors} erros")} de hardware (WHEA: processador, memória ou PCIe) nos últimos {period}. Overclock/XMP instável e placa mal encaixada são causas comuns.",
                DiagnosticSeverity.Warning, DiagnosticFix.Guide,
                "Volte overclock e XMP/EXPO ao padrão por uns dias e veja se o erro some. Confira se a placa de vídeo e os pentes estão bem encaixados e atualize a BIOS pelo site da placa-mãe.");
        if (s.BlueScreens == 0 && s.UnexpectedShutdowns == 0 && s.HardwareErrors == 0)
            yield return new DiagnosticFinding("stability-ok", "Estabilidade",
                $"Nenhuma tela azul, desligamento inesperado ou erro de hardware nos últimos {period} de histórico" +
                (shortHistory ? " (histórico curto: o Windows guarda pouco tempo neste PC)." : "."),
                DiagnosticSeverity.Good, DiagnosticFix.None);
    }

    /// <summary>Dispositivos com erro no Gerenciador de Dispositivos (desativados pelo usuário e desconectados não contam). Puro.</summary>
    public static IEnumerable<DiagnosticFinding> AnalyzeDevices(IReadOnlyList<DeviceProblem>? devices)
    {
        if (devices is null) yield break;
        var real = devices.Where(d => d.Code is not (0 or 22 or 45)).ToList();
        if (real.Count == 0)
        {
            yield return new DiagnosticFinding("devices-ok", "Dispositivos", "Nenhum dispositivo com erro no Gerenciador de Dispositivos.",
                DiagnosticSeverity.Good, DiagnosticFix.None);
            yield break;
        }
        int noDriver = real.Count(d => d.Code is 28 or 1 or 18);
        var names = string.Join(", ", real.Select(d => d.Name).Distinct().Take(3)) + (real.Count > 3 ? $" e mais {real.Count - 3}" : "");
        yield return new DiagnosticFinding("devices-error",
            real.Count == 1 ? "1 dispositivo com problema" : $"{real.Count} dispositivos com problema",
            $"{names}." + (noDriver > 0 ? (noDriver == 1 ? " 1 está sem driver." : $" {noDriver} estão sem driver.") : " O Windows marcou erro neles."),
            DiagnosticSeverity.Warning, DiagnosticFix.Guide,
            "Abra o Gerenciador de Dispositivos (clique direito no Iniciar). Os itens com triângulo amarelo precisam de driver: instale pelo site do fabricante da placa-mãe (ou do notebook).");
    }

    /// <summary>Driver da placa de rede em uso: o genérico da Microsoft costuma ter menos recursos que o do fabricante. Puro.</summary>
    public static IEnumerable<DiagnosticFinding> AnalyzeNetwork(NetworkDriverReading? n)
    {
        if (n is null || string.IsNullOrWhiteSpace(n.Provider)) yield break;
        var kind = n.Wireless ? "Wi-Fi" : "cabo";
        bool generic = n.Provider.Trim().Equals("Microsoft", StringComparison.OrdinalIgnoreCase) &&
                       !n.Adapter.Contains("Microsoft", StringComparison.OrdinalIgnoreCase) &&
                       !n.Adapter.Contains("Hyper-V", StringComparison.OrdinalIgnoreCase);
        if (generic)
            yield return new DiagnosticFinding("network-generic-driver", "Placa de rede com driver genérico",
                $"{n.Adapter} ({kind}) usa o driver padrão da Microsoft. O do fabricante costuma ter menos quedas e mais opções de energia e desempenho.",
                DiagnosticSeverity.Warning, DiagnosticFix.Guide,
                "Baixe o driver de rede no site do fabricante da placa-mãe (ou do notebook), na página do seu modelo, e instale.");
        else
            yield return new DiagnosticFinding("network-ok", "Rede",
                $"{n.Adapter} ({kind}) com driver do fabricante ({n.Provider.Trim()}{(string.IsNullOrWhiteSpace(n.Version) ? "" : " " + n.Version!.Trim())}).",
                DiagnosticSeverity.Good, DiagnosticFix.None);
    }

    /// <summary>Monitor abaixo do Hz máximo que ele aceita na mesma resolução (ex.: 60 Hz num monitor de 144 Hz). Puro.</summary>
    public static IEnumerable<DiagnosticFinding> AnalyzeMonitor(MonitorReading? m)
    {
        if (m is null || m.CurrentHz <= 1) yield break;
        if (m.MaxHz > m.CurrentHz + 2)
            yield return new DiagnosticFinding("monitor-low-hz", "Monitor abaixo da taxa máxima",
                $"O monitor está em {m.CurrentHz} Hz, mas aceita {m.MaxHz} Hz em {m.Width} x {m.Height}. Você vê menos quadros do que o monitor consegue mostrar.",
                DiagnosticSeverity.Warning, DiagnosticFix.AutoFix,
                $"1) Clique no botão abaixo (abre Vídeo avançado). 2) Em \"Escolher uma taxa de atualização\", selecione {m.MaxHz} Hz. 3) Se não aparecer, use cabo DisplayPort (ou HDMI 2.0+) e atualize o driver de vídeo.");
        else
            yield return new DiagnosticFinding("monitor-ok", "Monitor",
                // Frases inteiras: o tradutor reconhece cada uma (colada em pedaços, um modelo mais curto ganhava).
                m.MaxHz > 0 ? $"{m.CurrentHz} Hz em {m.Width} x {m.Height}, o máximo que ele aceita nessa resolução."
                            : $"{m.CurrentHz} Hz em {m.Width} x {m.Height}.",
                DiagnosticSeverity.Good, DiagnosticFix.None);
    }

    /// <summary>TPM 2.0 e Secure Boot: o Vanguard (VALORANT) e outros anti-cheats pedem no Windows 11. Não desconta da nota. Puro.</summary>
    public static IEnumerable<DiagnosticFinding> AnalyzeSecurity(SecurityReading? s)
    {
        if (s is null || (s.TpmMajorVersion is null && s.SecureBoot is null)) yield break;
        var missing = new List<string>();
        if (s.TpmMajorVersion is 0) missing.Add("TPM não encontrado");
        else if (s.TpmMajorVersion is 1) missing.Add("TPM 1.2 (o pedido é 2.0)");
        if (s.SecureBoot == false) missing.Add("Secure Boot desligado");
        if (missing.Count > 0)
            yield return new DiagnosticFinding("security-tpm-secureboot", "TPM / Secure Boot",
                string.Join(" e ", missing) + ". O VALORANT (Vanguard) e outros anti-cheats pedem TPM 2.0 e Secure Boot no Windows 11. Não muda o FPS.",
                DiagnosticSeverity.Warning, DiagnosticFix.Guide,
                "Na BIOS/UEFI (Del ou F2 ao ligar): ative o TPM (Intel PTT ou AMD fTPM) e o Secure Boot (o disco precisa estar em GPT/UEFI). Se não souber, procure o manual da placa-mãe.",
                Scored: false);
        else
            yield return new DiagnosticFinding("security-ok", "TPM e Secure Boot",
                // Frases inteiras (não coladas) para o tradutor da interface reconhecer.
                (s.TpmMajorVersion is 2, s.SecureBoot == true) switch
                {
                    (true, true) => "TPM 2.0 ativo e Secure Boot ligado.",
                    (true, false) => "TPM 2.0 ativo, Secure Boot não lido.",
                    (false, true) => "TPM não lido e Secure Boot ligado.",
                    _ => "TPM não lido, Secure Boot não lido.",
                },
                DiagnosticSeverity.Good, DiagnosticFix.None);
    }

    /// <summary>
    /// Gravação em segundo plano da Barra de Jogo ("Gravar o que aconteceu"): a placa de vídeo codifica o jogo o tempo
    /// todo para guardar os últimos minutos. Custa FPS e disco em toda partida. O app desliga (CORRIGIR). Puro.
    /// </summary>
    public static IEnumerable<DiagnosticFinding> AnalyzeGameCapture(bool? backgroundCapture)
    {
        if (backgroundCapture is null) yield break;
        if (backgroundCapture == true)
            yield return new DiagnosticFinding(QuickFixes.GameCapture, "Gravação em segundo plano ligada",
                "A Barra de Jogo do Windows grava os últimos minutos o tempo todo enquanto você joga. A placa de vídeo e o disco trabalham sem parar e isso custa FPS.",
                DiagnosticSeverity.Warning, DiagnosticFix.AutoFix,
                "Abra Configurações › Jogos › Capturas e desligue \"Gravar o que aconteceu\".");
        else
            yield return new DiagnosticFinding("game-capture-ok", "Gravação em segundo plano",
                "Desligada: a Barra de Jogo não grava o jogo sem você pedir.",
                DiagnosticSeverity.Good, DiagnosticFix.None);
    }

    /// <summary>Plano "Economia de energia" ativo: o processador fica segurado mesmo na tomada. O app volta ao Equilibrado. Puro.</summary>
    public static IEnumerable<DiagnosticFinding> AnalyzePowerPlan(string? activeScheme)
    {
        if (string.IsNullOrWhiteSpace(activeScheme)) yield break;
        if (QuickFixes.IsPowerSaver(activeScheme))
            yield return new DiagnosticFinding(QuickFixes.PowerSaver, "Plano de energia em economia",
                "O Windows está no plano \"Economia de energia\": o processador e a placa de vídeo ficam limitados mesmo na tomada, e os jogos rodam com menos FPS.",
                DiagnosticSeverity.Warning, DiagnosticFix.AutoFix,
                "Abra Painel de Controle › Opções de Energia e escolha \"Equilibrado\" (ou rode a otimização do HIDRA).");
    }

    /// <summary>Prefixo dos achados do VALORANT: lidos de novo a cada abertura (fora do cache de 24 h).</summary>
    public const string ValorantPrefix = "valorant-";

    /// <summary>BitLocker ligado no disco do sistema (pedido do dono, 11 Dez 2026): vermelho e primeiro da lista; RESOLVER
    /// desliga (manage-bde -off) só com o consentimento do jogador. Lido a cada abertura. Puro.</summary>
    public const string BitLockerId = "bitlocker-on";

    /// <summary>Só para ver o cartão num PC sem BitLocker: HIDRA_PREVIEW_BITLOCKER=1 mostra o achado e o RESOLVER não roda nada.</summary>
    public static bool BitLockerPreview => Environment.GetEnvironmentVariable("HIDRA_PREVIEW_BITLOCKER") == "1";

    public static IEnumerable<DiagnosticFinding> AnalyzeBitLocker(bool? on)
    {
        if (on != true) yield break;
        yield return new DiagnosticFinding(BitLockerId, "BitLocker ligado no disco C:",
            "A criptografia do BitLocker processa cada leitura e gravação do disco e pode causar pequenas quedas de FPS e travadinhas nos jogos.",
            DiagnosticSeverity.Critical, DiagnosticFix.None);
    }

    /// <summary>
    /// VALORANT (Fase 1, 5 Dez 2026), SÓ LEITURA: trava de FPS abaixo da taxa da tela, VSync ligado e os níveis de
    /// gráfico da conta usada por último. Nada disso desconta da nota (é escolha do jogador). Os gráficos só são
    /// informados: o "Baixo" do menu pode gravar nível 1 em vários grupos, então o app não chama isso de "acima do
    /// mínimo" sem o teste da Fase 0. Puro.
    /// </summary>
    public static IEnumerable<DiagnosticFinding> AnalyzeValorant(ValorantReading? v, MonitorReading? m)
    {
        if (v is null) yield break;
        if (v.FpsCapOn == true && v.FpsCap is double capValue && capValue >= 1 && m is { CurrentHz: > 1 } &&
            (int)Math.Round(capValue) < m.CurrentHz - 2)
        {
            var cap = (int)Math.Round(capValue);
            yield return new DiagnosticFinding(ValorantPrefix + "fps-cap", "Trava de FPS no VALORANT",
                string.Format("O VALORANT está limitado a {0} FPS e a tela mostra até {1} Hz. Enquanto a trava existir, o jogo não passa de {0} FPS, mesmo otimizado. Se foi de propósito (calor ou bateria do notebook), pode deixar.", cap, m.CurrentHz),
                DiagnosticSeverity.Warning, DiagnosticFix.Guide,
                string.Format("1) No VALORANT, abra Configurações › Vídeo › Geral. 2) Na opção que limita o FPS sempre, desligue ou suba o limite (por exemplo, para {0}). 3) Saia do jogo pelo menu para ele salvar.", m.CurrentHz),
                Scored: false);
        }
        if (v.VSync == true)
            yield return new DiagnosticFinding(ValorantPrefix + "vsync", "VSync ligado no VALORANT",
                "A sincronização vertical (VSync) está ligada: ela segura o FPS na taxa da tela e aumenta o atraso entre o clique e a imagem.",
                DiagnosticSeverity.Warning, DiagnosticFix.Guide,
                "1) No VALORANT, abra Configurações › Vídeo › Qualidade dos gráficos. 2) Desligue a sincronização vertical (VSync). 3) Saia do jogo pelo menu para ele salvar.",
                Scored: false);
        // Arquivo travado: aviso próprio (texto inteiro na lista de atenção; na lista "conferido" o texto é cortado).
        if (v.ReadOnly)
            yield return new DiagnosticFinding(ValorantPrefix + "readonly", "Configurações do VALORANT travadas",
                "O arquivo de configurações da conta está como somente leitura: o jogo não consegue salvar nele o que você muda no menu. Tem jogador que trava de propósito para nada mudar; se foi o seu caso, pode deixar.",
                DiagnosticSeverity.Warning, DiagnosticFix.Guide,
                "1) Abra a pasta %LOCALAPPDATA%\\VALORANT\\Saved\\Config e entre na pasta da sua conta › WindowsClient. 2) Clique com o botão direito em GameUserSettings.ini › Propriedades. 3) Desmarque \"Somente leitura\" e clique em OK.",
                Scored: false);
        if (v.Scalability.Count > 0)
        {
            // Duas frases inteiras, uma por linha (o tradutor reconhece cada uma; a lista "conferido" mostra até 3 linhas).
            var levels = string.Format("Grupos de gráfico: {0} em baixo, {1} em médio, {2} em alto ou mais.",
                v.Scalability.Values.Count(level => level == 0), v.Scalability.Values.Count(level => level == 1),
                v.Scalability.Values.Count(level => level >= 2));
            var source = v.Accounts > 1
                ? string.Format("Conta usada por último ({0} neste PC). O HIDRA só lê; nada muda no jogo.", v.Accounts)
                : "O HIDRA só lê este arquivo; nada muda no jogo.";
            yield return new DiagnosticFinding(ValorantPrefix + "graphics-info", "Gráficos do VALORANT", levels + "\n" + source,
                DiagnosticSeverity.Good, DiagnosticFix.None, Scored: false);
        }
    }

    public const string FortnitePrefix = "fortnite-";

    /// <summary>
    /// Fortnite (dono, 14 Dez 2026), SÓ LEITURA como o VALORANT: trava de FPS abaixo da tela, VSync, arquivo travado e o
    /// modo de renderização. Em PC só com vídeo integrado (APU/Intel), o modo "Desempenho" é o maior ganho de FPS que
    /// existe no jogo, então vira aviso; nos outros PCs só informa. Nada desconta da nota. Puro.
    /// </summary>
    public static IEnumerable<DiagnosticFinding> AnalyzeFortnite(FortniteReading? f, MonitorReading? m, bool integratedOnly)
    {
        if (f is null) yield break;
        if (f.FpsCap is double capValue && capValue >= 1 && m is { CurrentHz: > 1 } && (int)Math.Round(capValue) < m.CurrentHz - 2)
        {
            var cap = (int)Math.Round(capValue);
            yield return new DiagnosticFinding(FortnitePrefix + "fps-cap", "Trava de FPS no Fortnite",
                string.Format("O Fortnite está limitado a {0} FPS e a tela mostra até {1} Hz. Enquanto a trava existir, o jogo não passa de {0} FPS, mesmo otimizado. Se foi de propósito (calor ou bateria do notebook), pode deixar.", cap, m.CurrentHz),
                DiagnosticSeverity.Warning, DiagnosticFix.Guide,
                string.Format("1) No Fortnite, abra Configurações › Vídeo. 2) Em Limite de taxa de quadros, escolha {0} FPS ou Ilimitado. 3) Clique em Aplicar.", m.CurrentHz),
                Scored: false);
        }
        if (f.VSync == true)
            yield return new DiagnosticFinding(FortnitePrefix + "vsync", "VSync ligado no Fortnite",
                "A sincronização vertical (VSync) está ligada: ela segura o FPS na taxa da tela e aumenta o atraso entre o clique e a imagem.",
                DiagnosticSeverity.Warning, DiagnosticFix.Guide,
                "1) No Fortnite, abra Configurações › Vídeo. 2) Desligue a Sincronização vertical. 3) Clique em Aplicar.",
                Scored: false);
        if (integratedOnly && !f.PerformanceMode)
            yield return new DiagnosticFinding(FortnitePrefix + "render-mode", "Fortnite fora do modo Desempenho",
                "Este PC usa vídeo integrado (no processador). No Fortnite, o modo de renderização Desempenho é o ajuste que mais aumenta o FPS nesse tipo de PC: deixa o visual mais simples e alivia muito o processador e a memória.",
                DiagnosticSeverity.Warning, DiagnosticFix.Guide,
                "1) No Fortnite, abra Configurações › Vídeo. 2) Em Modo de renderização, escolha Desempenho. 3) Clique em Aplicar e reinicie o jogo.",
                Scored: false);
        if (f.ReadOnly)
            yield return new DiagnosticFinding(FortnitePrefix + "readonly", "Configurações do Fortnite travadas",
                "O arquivo de configurações do Fortnite está como somente leitura: o jogo não consegue salvar nele o que você muda no menu. Tem jogador que trava de propósito para nada mudar; se foi o seu caso, pode deixar.",
                DiagnosticSeverity.Warning, DiagnosticFix.Guide,
                "1) Abra a pasta %LOCALAPPDATA%\\FortniteGame\\Saved\\Config\\WindowsClient. 2) Clique com o botão direito em GameUserSettings.ini › Propriedades. 3) Desmarque \"Somente leitura\" e clique em OK.",
                Scored: false);
        var mode = f.PerformanceMode ? "Desempenho" : f.Rhi == "dx12" ? "DirectX 12" : f.Rhi == "dx11" ? "DirectX 11" : null;
        if (mode is not null)
            yield return new DiagnosticFinding(FortnitePrefix + "graphics-info", "Gráficos do Fortnite",
                string.Format("Modo de renderização: {0}.", mode) + "\n" + "O HIDRA só lê este arquivo; nada muda no jogo.",
                DiagnosticSeverity.Good, DiagnosticFix.None, Scored: false);
    }

    /// <summary>Achado "em ordem" que só informa (id termina em "-info"): ícone de informação no app e INFO no relatório.</summary>
    public static bool IsInfoOnly(DiagnosticFinding f) => f.Severity == DiagnosticSeverity.Good && f.Id.EndsWith("-info", StringComparison.Ordinal);

    /// <summary>Faixa da nota do PC, do pior ao melhor.</summary>
    public enum HealthBand { Weak, Fair, Good, Great }

    /// <summary>A nota do PC: como está agora, até onde o app leva, a faixa e quantas ações o app ainda entrega.</summary>
    public sealed record HealthScore(int Now, int Potential, HealthBand Band, int AppActions);

    // Quanto cada achado desconta da nota (crítico pesa mais que atenção).
    private static int Penalty(DiagnosticFinding f) => f.Severity == DiagnosticSeverity.Critical ? 18 : 8;

    /// <summary>
    /// Nota HONESTA do PC (pura): começa em 100 e só desconta problema real já medido. "Potential" soma de volta
    /// apenas o que o APP entrega sozinho — as 2 otimizações e os achados que ele mesmo corrige (AutoFix) — nunca
    /// hardware ou BIOS, que ficam de fora dos dois e aparecem como dica. Sem número inflado nem "antes" piorado.
    /// </summary>
    public static HealthScore ScoreHealth(bool optimizationApplied, IReadOnlyList<DiagnosticFinding>? findings)
    {
        findings ??= System.Array.Empty<DiagnosticFinding>();
        // "Conferido e em ordem" (Good) e os só informativos (Scored = false) não descontam.
        findings = findings.Where(f => f.Severity != DiagnosticSeverity.Good && f.Scored).ToList();

        int optimizationPenalty = optimizationApplied ? 0 : 25;
        int now = Math.Clamp(100 - optimizationPenalty - findings.Sum(Penalty), 5, 100);

        // Só o que o app faz por conta própria: aplicar as 2 otimizações + corrigir os achados AutoFix (ex.: inicialização).
        int appRecoverable = optimizationPenalty + findings.Where(f => f.Fix == DiagnosticFix.AutoFix).Sum(Penalty);
        int appActions = (optimizationApplied ? 0 : 1) + findings.Count(f => f.Fix == DiagnosticFix.AutoFix);
        int potential = Math.Clamp(now + appRecoverable, now, 100);

        var band = now < 50 ? HealthBand.Weak : now < 70 ? HealthBand.Fair : now < 85 ? HealthBand.Good : HealthBand.Great;
        return new HealthScore(now, potential, band, appActions);
    }
}
