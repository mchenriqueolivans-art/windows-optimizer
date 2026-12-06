namespace ResetExplode;

/// <summary>Estado de um anti-cheat instalado, lido dos serviços/drivers do Windows.</summary>
public enum AntiCheatPresence { NotInstalled, Installed, Running, NeedsRestart }

/// <summary>Tudo que a página Anti-Cheat lê do PC. Null = não deu para ler (não conta na nota, não vira "OK").</summary>
public sealed record AntiCheatInput(
    int? TpmMajorVersion, bool? SecureBoot, bool? Uefi,
    bool? TestSigning, bool? KernelDebug,
    bool? HvciConfigured, bool? HvciRunning,
    int? UnsignedDrivers, IReadOnlyList<string> UnsignedSample,
    AntiCheatPresence Vanguard, AntiCheatPresence EasyAntiCheat, AntiCheatPresence BattlEye, AntiCheatPresence Faceit);

public enum AntiCheatLevel { Ok, Info, Warning, Blocking, Unread }

/// <summary>Uma linha da página. Points/Max = peso na nota (Max 0 = só informa). HowTo = passo a passo do "Como resolver".</summary>
public sealed record AntiCheatItem(string Id, string Label, string Status, string Detail, AntiCheatLevel Level,
    int Points, int Max, string? HowTo = null);

public sealed record AntiCheatReport(int? Score, string Status, string Summary,
    IReadOnlyList<AntiCheatItem> System, IReadOnlyList<AntiCheatItem> Games)
{
    public IEnumerable<AntiCheatItem> All => System.Concat(Games);
}

/// <summary>
/// Compatibilidade com anti-cheats (pedido do dono, 3 Dez 2026, ideia da tela Anti-Cheat do NEX, aprimorada):
/// - lê direto do Windows, sem PowerShell (o NEX levava até 16 s);
/// - confere o modo de teste de drivers e a depuração do kernel, que fazem Vanguard, EAC, BattlEye e FACEIT recusarem abrir
///   (o NEX não olhava);
/// - o Vanguard é julgado pelo driver vgk (liga no boot): o serviço vgc parado é normal fora do jogo (o NEX marcava "Atenção");
/// - EAC e BattlEye parados é o normal (ligam quando o jogo abre): não tiram ponto;
/// - Integridade de Memória só informa, não tira ponto e não é ligada sozinha: custa FPS e só o Vanguard a pede, em conta
///   com restrição (o NEX ligava pelo registro).
/// Nota honesta: só entra o que foi lido; o que não deu para ler fica fora da conta e aparece como "não lido".
/// </summary>
public static class AntiCheatRules
{
    public static AntiCheatReport Evaluate(AntiCheatInput i)
    {
        var system = new List<AntiCheatItem> { Tpm(i), SecureBoot(i), TestMode(i), Drivers(i), Hvci(i) };
        var games = new List<AntiCheatItem>
        {
            Vanguard(i.Vanguard),
            Game("ac-eac", "Easy Anti-Cheat", i.EasyAntiCheat, "Fortnite, Apex, Rust e outros"),
            Game("ac-battleye", "BattlEye", i.BattlEye, "PUBG, Rainbow Six, DayZ e outros"),
            Game("ac-faceit", "FACEIT", i.Faceit, "CS2 na FACEIT"),
        };

        var scored = system.Concat(games).Where(x => x.Max > 0 && x.Level != AntiCheatLevel.Unread).ToList();
        int max = scored.Sum(x => x.Max);
        int? score = max == 0 ? null : (int)Math.Round(scored.Sum(x => x.Points) * 100.0 / max);

        var all = system.Concat(games).ToList();
        string status = all.Any(x => x.Level == AntiCheatLevel.Blocking) ? "Pode bloquear jogos"
            : all.Any(x => x.Level == AntiCheatLevel.Warning) ? "Pode melhorar"
            : score is null ? "Não lido" : "Pronto";
        return new AntiCheatReport(score, status, Summary(i, all), system, games);
    }

    private static AntiCheatItem Tpm(AntiCheatInput i) => i.TpmMajorVersion switch
    {
        2 => new("ac-tpm", "TPM 2.0", "OK", "Ativo. VALORANT no Windows 11, Battlefield 6 e Call of Duty exigem.", AntiCheatLevel.Ok, 25, 25),
        1 => new("ac-tpm", "TPM 2.0", "Versão 1.2", "O chip é TPM 1.2. Jogos que exigem TPM 2.0 não abrem.", AntiCheatLevel.Blocking, 5, 25,
            "1) Entre na BIOS/UEFI (tecla Del ou F2 ao ligar). 2) Procure fTPM (AMD) ou PTT (Intel) e ative: é o TPM 2.0 do processador. 3) Salve e reinicie."),
        0 => new("ac-tpm", "TPM 2.0", "Desligado", "O Windows não encontrou TPM. VALORANT (Windows 11), Battlefield 6 e Call of Duty não abrem assim.", AntiCheatLevel.Blocking, 0, 25,
            "1) Entre na BIOS/UEFI (tecla Del ou F2 ao ligar). 2) Procure fTPM (AMD) ou PTT/Intel Platform Trust (Intel) e ative. 3) Salve e reinicie."),
        _ => new("ac-tpm", "TPM 2.0", "Não lido", "O Windows não respondeu sobre o TPM.", AntiCheatLevel.Unread, 0, 25),
    };

    private static AntiCheatItem SecureBoot(AntiCheatInput i) => i.SecureBoot switch
    {
        true => new("ac-secureboot", "Secure Boot", "OK", "Ligado" + (i.Uefi == true ? " (UEFI)." : "."), AntiCheatLevel.Ok, 25, 25),
        false when i.Uefi == false => new("ac-secureboot", "Secure Boot", "Modo BIOS antigo",
            "O Windows inicia em modo Legacy/BIOS, sem Secure Boot. VALORANT (Windows 11), Battlefield 6 e Call of Duty exigem.", AntiCheatLevel.Blocking, 0, 25,
            "1) O disco precisa estar em GPT: Gerenciamento de Disco › propriedades do disco › Volumes. 2) Se for MBR, converta com o MBR2GPT da Microsoft (faça backup antes). 3) Na BIOS, troque CSM/Legacy por UEFI e ligue o Secure Boot."),
        false => new("ac-secureboot", "Secure Boot", "Desligado",
            "VALORANT no Windows 11, Battlefield 6 e Call of Duty não abrem com o Secure Boot desligado.", AntiCheatLevel.Blocking, 5, 25,
            "1) Entre na BIOS/UEFI (tecla Del ou F2 ao ligar). 2) Em Boot ou Security, ligue \"Secure Boot\" (se pedir, deixe o modo em \"Standard\" e desligue o CSM). 3) Salve e reinicie."),
        _ => new("ac-secureboot", "Secure Boot", "Não lido", "O Windows não informou o estado do Secure Boot.", AntiCheatLevel.Unread, 0, 25),
    };

    private static AntiCheatItem TestMode(AntiCheatInput i)
    {
        if (i.TestSigning is null && i.KernelDebug is null)
            return new("ac-testmode", "Modo de teste do Windows", "Não lido", "Não deu para ler as opções de inicialização.", AntiCheatLevel.Unread, 0, 20);
        var on = new List<string>();
        if (i.TestSigning == true) on.Add("assinatura de teste (TESTSIGNING)");
        if (i.KernelDebug == true) on.Add("depuração do kernel (DEBUG)");
        if (on.Count == 0)
            return new("ac-testmode", "Modo de teste do Windows", "OK", "Desligado: drivers só entram assinados.", AntiCheatLevel.Ok, 20, 20);
        var cmds = (i.TestSigning == true ? "bcdedit /set testsigning off" : "") +
                   (i.TestSigning == true && i.KernelDebug == true ? " e depois " : "") +
                   (i.KernelDebug == true ? "bcdedit /debug off" : "");
        return new("ac-testmode", "Modo de teste do Windows", "Ligado",
            $"Ligado: {string.Join(" e ", on)}. Vanguard, Easy Anti-Cheat, BattlEye e FACEIT recusam abrir assim.", AntiCheatLevel.Blocking, 0, 20,
            $"1) Abra o menu Iniciar, digite \"cmd\", clique com o botão direito em Prompt de Comando › Executar como administrador. 2) Digite {cmds} e aperte Enter. 3) Reinicie o PC.");
    }

    private static AntiCheatItem Drivers(AntiCheatInput i) => i.UnsignedDrivers switch
    {
        null => new("ac-drivers", "Drivers assinados", "Não lido", "A lista de drivers não respondeu.", AntiCheatLevel.Unread, 0, 15),
        0 => new("ac-drivers", "Drivers assinados", "OK", "Nenhum driver sem assinatura.", AntiCheatLevel.Ok, 15, 15),
        var n => new("ac-drivers", "Drivers assinados", n == 1 ? "1 sem assinatura" : $"{n} sem assinatura",
            $"Sem assinatura: {string.Join(", ", i.UnsignedSample.Take(3))}{(i.UnsignedSample.Count > 3 ? "…" : "")}. Anti-cheat pode bloquear o jogo ou o driver.",
            AntiCheatLevel.Warning, 5, 15,
            "1) Clique no botão abaixo (abre o Gerenciador de Dispositivos). 2) Ache o dispositivo citado e atualize o driver pelo site do fabricante. 3) Se for de um programa que você não usa mais, desinstale o programa."),
    };

    private static AntiCheatItem Hvci(AntiCheatInput i) => (i.HvciRunning, i.HvciConfigured) switch
    {
        (true, _) => new("ac-hvci", "Integridade de Memória", "Ligada",
            "Ligada. Proteção extra do Windows; em alguns jogos custa um pouco de FPS.", AntiCheatLevel.Info, 0, 0),
        (false, true) => new("ac-hvci", "Integridade de Memória", "Reinício pendente",
            "Foi ligada, mas só começa depois de reiniciar o PC.", AntiCheatLevel.Info, 0, 0),
        (false, _) or (null, false) => new("ac-hvci", "Integridade de Memória", "Desligada",
            "Desligada (normal, rende mais FPS). Só o Vanguard pede ligar, em conta com restrição (VAN: Restriction).", AntiCheatLevel.Info, 0, 0,
            "Só ligue se o VALORANT pedir (aviso \"VAN: Restriction\"): custa um pouco de FPS. 1) Clique no botão abaixo (abre Isolamento de Núcleo). 2) Ligue \"Integridade de Memória\". 3) Reinicie o PC."),
        _ => new("ac-hvci", "Integridade de Memória", "Não lido", "O Windows não informou.", AntiCheatLevel.Unread, 0, 0),
    };

    private static AntiCheatItem Vanguard(AntiCheatPresence p) => p switch
    {
        AntiCheatPresence.Running or AntiCheatPresence.Installed =>
            new("ac-vanguard", "Riot Vanguard", "Pronto", "Instalado e com o driver ligado (VALORANT e LoL).", AntiCheatLevel.Ok, 15, 15),
        AntiCheatPresence.NeedsRestart => new("ac-vanguard", "Riot Vanguard", "Reinicie o PC",
            "Instalado, mas o driver (vgk) não está ligado: o Vanguard só liga na inicialização. Sem reiniciar, o VALORANT avisa que o Vanguard não foi iniciado.",
            AntiCheatLevel.Warning, 5, 15,
            "1) Reinicie o PC (Iniciar › Energia › Reiniciar, não só desligar). 2) Se continuar, reinstale o Riot Vanguard pelo Riot Client."),
        _ => new("ac-vanguard", "Riot Vanguard", "Não instalado", "Normal se você não joga VALORANT nem LoL.", AntiCheatLevel.Info, 0, 0),
    };

    private static AntiCheatItem Game(string id, string name, AntiCheatPresence p, string games) => p switch
    {
        AntiCheatPresence.NotInstalled => new(id, name, "Não instalado", $"Normal se você não joga {games}.", AntiCheatLevel.Info, 0, 0),
        AntiCheatPresence.Running => new(id, name, "Ativo", $"Instalado e rodando agora ({games}).", AntiCheatLevel.Ok, 0, 0),
        _ => new(id, name, "Pronto", $"Instalado. Liga sozinho quando o jogo abre ({games}).", AntiCheatLevel.Ok, 0, 0),
    };

    private static string Summary(AntiCheatInput i, IReadOnlyList<AntiCheatItem> all)
    {
        if (i.TestSigning == true || i.KernelDebug == true)
            return "O modo de teste do Windows está ligado: quase todo anti-cheat recusa abrir assim. É o primeiro a desligar.";
        if (i.SecureBoot == false || i.TpmMajorVersion is 0 or 1)
            return "Falta " + (i.SecureBoot == false && i.TpmMajorVersion is 0 or 1 ? "TPM 2.0 e Secure Boot" : i.SecureBoot == false ? "Secure Boot" : "TPM 2.0") +
                   ", que VALORANT (Windows 11), Battlefield 6 e Call of Duty exigem. Os dois se ligam na BIOS, sem formatar.";
        if (i.Vanguard == AntiCheatPresence.NeedsRestart)
            return "O Vanguard está instalado mas desligado: reinicie o PC antes de abrir o VALORANT.";
        if (all.Any(x => x.Level == AntiCheatLevel.Warning))
            return "Seu PC abre os jogos competitivos, mas tem um ponto para revisar abaixo.";
        if (all.All(x => x.Level == AntiCheatLevel.Unread || x.Max == 0))
            return "Não deu para ler o PC agora. Tente analisar de novo.";
        return "Seu PC está pronto para os anti-cheats atuais. Mantenha Windows, drivers e jogos atualizados.";
    }

    /// <summary>Lê as opções de inicialização do Windows (registro SystemStartOptions): "TESTSIGNING" e "DEBUG" (não "NODEBUG").</summary>
    public static (bool TestSigning, bool Debug) ParseStartOptions(string? options)
    {
        var tokens = (options ?? "").Split(new[] { ' ', '\t', '/' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(t => t.Trim().ToUpperInvariant()).ToList();
        return (tokens.Contains("TESTSIGNING"), tokens.Any(t => t == "DEBUG" || t.StartsWith("DEBUG=")));
    }

    /// <summary>Vanguard pelo vgk (driver de boot): existe e roda = pronto; existe e parado = falta reiniciar.</summary>
    public static AntiCheatPresence VanguardFrom(bool vgkExists, bool vgkRunning, bool vgcExists) =>
        vgkRunning ? AntiCheatPresence.Running
        : vgkExists ? AntiCheatPresence.NeedsRestart
        : vgcExists ? AntiCheatPresence.NeedsRestart
        : AntiCheatPresence.NotInstalled;

    /// <summary>Diagnóstico → finding para o painel "Como resolver" (mesmo painel do Diagnóstico).</summary>
    public static DiagnosticFinding ToFinding(AntiCheatItem item) => new(item.Id, item.Label, item.Detail,
        item.Level == AntiCheatLevel.Blocking ? DiagnosticSeverity.Critical : DiagnosticSeverity.Warning, DiagnosticFix.Guide, item.HowTo, Scored: false);
}

/// <summary>
/// "Corrigir tudo" (pedido do dono, 3 Dez 2026, como o botão do NEX). Separa o que o app consegue fazer sozinho do que
/// só se resolve fora do Windows, sem fingir:
/// - modo de teste / depuração do kernel: o app desliga (bcdedit, como administrador) e pede reinício;
/// - TPM 2.0 e Secure Boot: só se ligam na BIOS. O app reinicia direto na tela da BIOS e diz o que ligar lá;
/// - Vanguard com driver desligado: só reiniciar resolve;
/// - drivers sem assinatura: não se apaga driver às cegas, vira passo manual;
/// - Integridade de Memória fica de fora: custa FPS e só o Vanguard a pede em conta com restrição.
/// </summary>
public sealed record AntiCheatFixPlan(bool TurnOffTestMode, bool NeedsFirmware, bool NeedsRestart, IReadOnlyList<string> Manual)
{
    public bool HasAction => TurnOffTestMode || NeedsFirmware || NeedsRestart;
    public bool IsEmpty => !HasAction && Manual.Count == 0;

    public static AntiCheatFixPlan From(AntiCheatReport report)
    {
        static bool Bad(AntiCheatItem? x) => x is { Level: AntiCheatLevel.Blocking or AntiCheatLevel.Warning };
        var byId = report.All.ToDictionary(x => x.Id);
        AntiCheatItem? Get(string id) => byId.TryGetValue(id, out var x) ? x : null;

        bool testMode = Bad(Get("ac-testmode"));
        bool firmware = Bad(Get("ac-tpm")) || Bad(Get("ac-secureboot"));
        bool vanguard = Bad(Get("ac-vanguard"));
        var manual = new List<string>();
        if (firmware)
        {
            var parts = new List<string>();
            if (Bad(Get("ac-tpm"))) parts.Add("TPM (fTPM na AMD, PTT na Intel)");
            if (Bad(Get("ac-secureboot"))) parts.Add("Secure Boot");
            manual.Add($"Na BIOS, ligue {string.Join(" e ", parts)}, salve (geralmente F10) e saia.");
            if (Get("ac-secureboot")?.Status == "Modo BIOS antigo")
                manual.Add("Seu Windows está em modo BIOS antigo: o Secure Boot só liga depois de converter o disco para GPT (mbr2gpt). Veja \"Como resolver\" no Secure Boot.");
        }
        if (Bad(Get("ac-drivers")))
            manual.Add("Drivers sem assinatura: atualize pelo site do fabricante ou desinstale o programa que os trouxe (\"Como resolver\" em Drivers assinados).");
        return new AntiCheatFixPlan(testMode, firmware, testMode || vanguard || firmware, manual);
    }

    /// <summary>Texto da confirmação: o que o app faz agora e o que fica com a pessoa.</summary>
    public string ConfirmText()
    {
        var lines = new List<string>();
        int n = 1;
        if (TurnOffTestMode) lines.Add($"{n++}) Desligar o modo de teste e a depuração do kernel do Windows.");
        if (NeedsFirmware) lines.Add($"{n++}) Reiniciar direto na tela da BIOS.");
        else if (NeedsRestart) lines.Add($"{n++}) Reiniciar o PC para valer.");
        foreach (var m in Manual) lines.Add($"{n++}) {m}");
        return string.Join("\n", lines);
    }

    public string ButtonText => IsEmpty ? "TUDO ATIVADO · NADA A CORRIGIR" : "ATIVAR O QUE ESTÁ DESLIGADO";
}
