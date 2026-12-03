using ResetExplode;

/// <summary>Peças recomendadas: reconhecer as peças, a conta do gargalo e as sugestões (só o que encaixa no PC).</summary>
static class PartsChecks
{
    public static void Run(Action<bool, string> check)
    {
        // Reconhecer nomes reais do Windows
        check(PartsAdvisor.FindCpu("AMD Ryzen 5 5600X 6-Core Processor")?.Name == "Ryzen 5 5600X", "Peças: Ryzen 5 5600X reconhecido");
        check(PartsAdvisor.FindCpu("AMD Ryzen 5 5600 6-Core Processor")?.Name == "Ryzen 5 5600", "Peças: 5600 não vira 5600X");
        check(PartsAdvisor.FindCpu("AMD Ryzen 7 5800X3D 8-Core Processor")?.Name == "Ryzen 7 5800X3D", "Peças: X3D reconhecido antes do X");
        check(PartsAdvisor.FindCpu("13th Gen Intel(R) Core(TM) i5-13600KF")?.Name == "Core i5-13600K", "Peças: i5-13600KF = 13600K");
        check(PartsAdvisor.FindCpu("Intel(R) Core(TM) i5-12400F CPU @ 2.50GHz")?.Socket == "LGA1700", "Peças: i5-12400F no LGA1700");
        check(PartsAdvisor.FindCpu("Intel(R) Core(TM) i7-12700K")?.Name == "Core i7-12700K", "Peças: 12700K não vira 12700");
        check(PartsAdvisor.FindCpu("Intel(R) Core(TM) Ultra 7 265K")?.Socket == "LGA1851", "Peças: Core Ultra reconhecido");
        check(PartsAdvisor.FindCpu("Intel(R) Core(TM) i7-1165G7 @ 2.80GHz") is null, "Peças: processador de notebook não vira o de mesa");
        check(PartsAdvisor.FindCpu("Processador Misterioso X1") is null, "Peças: processador fora da tabela = sem estimativa");

        check(PartsAdvisor.FindGpu("NVIDIA GeForce RTX 4070 SUPER")?.Name == "RTX 4070 Super", "Peças: RTX 4070 Super");
        check(PartsAdvisor.FindGpu("NVIDIA GeForce RTX 4070")?.Name == "RTX 4070", "Peças: RTX 4070 não vira Super/Ti");
        check(PartsAdvisor.FindGpu("NVIDIA GeForce RTX 4070 Ti SUPER")?.Name == "RTX 4070 Ti Super", "Peças: RTX 4070 Ti Super");
        check(PartsAdvisor.FindGpu("AMD Radeon RX 7900 XT")?.Name == "RX 7900 XT" && PartsAdvisor.FindGpu("AMD Radeon RX 7900 XTX")?.Name == "RX 7900 XTX",
            "Peças: 7900 XT e XTX separados");
        check(PartsAdvisor.FindGpu("AMD Radeon RX 6600")?.Name == "RX 6600", "Peças: RX 6600 não vira 6600 XT");
        check(PartsAdvisor.FindGpu("Intel(R) Arc(TM) B580 Graphics")?.Name == "Arc B580", "Peças: Arc B580");
        check(PartsAdvisor.FindGpu("Intel(R) Iris(R) Xe Graphics") is null, "Peças: vídeo integrado não entra na tabela");

        // Notebook: nunca sugere trocar CPU/GPU
        var laptop = PartsAdvisor.Analyze("Intel(R) Core(TM) i7-1165G7 @ 2.80GHz", new[] { "Intel(R) Iris(R) Xe Graphics" }, true, 1920, 1080);
        check(laptop.Verdict == PartsAdvisor.Verdict.Laptop && laptop.CpuPicks.Count == 0 && laptop.GpuPicks.Count == 0,
            "Peças: notebook não recebe sugestão de troca");
        var laptopNoBattery = PartsAdvisor.Analyze("AMD Ryzen 7 5800H", new[] { "NVIDIA GeForce RTX 3060 Laptop GPU" }, false, 1920, 1080);
        check(laptopNoBattery.Verdict == PartsAdvisor.Verdict.Laptop, "Peças: notebook reconhecido pelo nome mesmo sem bateria lida");

        // Gargalo no processador: Ryzen 5 3600 + RTX 4070 Super em 1080p
        var r = PartsAdvisor.Analyze("AMD Ryzen 5 3600 6-Core Processor", new[] { "NVIDIA GeForce RTX 4070 SUPER" }, false, 1920, 1080, "B450M");
        check(r.Verdict == PartsAdvisor.Verdict.CpuLimits && r.LossPct is >= 20 and <= 35, $"Peças: 3600 + 4070 Super = gargalo no processador ({r.LossPct}%)");
        check(r.CpuPicks.Count > 0 && r.CpuPicks.All(p => p.Fit.Contains("AM4")), "Peças: sugere processadores do mesmo soquete (AM4)");
        check(r.CpuPicks.All(p => PartsAdvisor.FindCpu("AMD " + p.Name) is { } c && c.Score > 41), "Peças: só sugere processador melhor que o atual");
        check(r.CpuPicks.Any(p => p.Label == "Equilíbrio ideal"), "Peças: marca o equilíbrio ideal");
        check(r.CpuPicks.All(p => p.Note!.Contains("B450M")), "Peças: lembra de conferir a placa-mãe pelo nome dela");
        check(r.GpuPicks.Count == 0 && r.GpuEmpty.Length > 0, "Peças: com gargalo no processador, não empurra placa de vídeo");

        // Em 1440p a mesma placa pede menos do processador
        var r1440 = PartsAdvisor.Analyze("AMD Ryzen 5 3600 6-Core Processor", new[] { "NVIDIA GeForce RTX 4070 SUPER" }, false, 2560, 1440);
        check(r1440.LossPct < r.LossPct, "Peças: em 1440p o gargalo estimado é menor");

        // Placa de vídeo fraca para o processador
        var g = PartsAdvisor.Analyze("AMD Ryzen 7 7800X3D 8-Core Processor", new[] { "NVIDIA GeForce GTX 1650" }, false, 1920, 1080);
        check(g.Verdict == PartsAdvisor.Verdict.GpuLimits && g.GpuPicks.Count is > 0 and <= 3, "Peças: placa fraca = sugere placas de vídeo");
        check(g.GpuPicks.All(p => p.Score * 1.0 <= 83 * 1.1), "Peças: só sugere placa que o processador aguenta");
        check(g.CpuPicks.Count == 0, "Peças: processador forte não recebe sugestão de troca");

        // Soquete no limite (i5-9400F + RTX 4070): mostra também plataforma nova, avisando
        var old = PartsAdvisor.Analyze("Intel(R) Core(TM) i5-9400F CPU @ 2.90GHz", new[] { "NVIDIA GeForce RTX 4070" }, false, 1920, 1080);
        check(old.Verdict == PartsAdvisor.Verdict.CpuLimits && old.CpuPicks.Any(p => p.Fit.Contains("placa-mãe AM5")),
            "Peças: soquete sem saída sugere plataforma nova com aviso");

        // Só vídeo integrado num PC de mesa
        var igpu = PartsAdvisor.Analyze("AMD Ryzen 5 5600G with Radeon Graphics", new[] { "AMD Radeon(TM) Graphics" }, false, 1920, 1080);
        check(igpu.Verdict == PartsAdvisor.Verdict.Integrated && igpu.GpuPicks.Count > 0, "Peças: vídeo integrado = sugere placa dedicada");

        // Peça fora da tabela: sem número
        var unk = PartsAdvisor.Analyze("Processador Misterioso X1", new[] { "NVIDIA GeForce RTX 4070" }, false, 1920, 1080);
        check(unk.Verdict == PartsAdvisor.Verdict.Unknown && unk.LossPct == 0 && unk.CpuPicks.Count == 0, "Peças: sem a peça na tabela, sem estimativa");

        check(PartsAdvisor.GainText(39) == "+39% de FPS (estimado)" && PartsAdvisor.GainText(211) == "Cerca de 3x o FPS (estimado)"
              && PartsAdvisor.GainText(370) == "Cerca de 5x o FPS (estimado)" && PartsAdvisor.GainText(null) == "",
            "Peças: ganho em % até 3x, depois multiplicador inteiro");
        check(g.GpuPicks.Where(p => p.Note is not null).All(p => p.Note!.Contains(" W.")), "Peças: número e W da fonte nunca se separam na linha");

        // Lojas: só o nome da peça vai no endereço
        var kabum = PartStores.Url(PartStores.All[0], "Ryzen 7 5700X3D");
        var ml = PartStores.Url(PartStores.All[2], "RTX 5070 Ti");
        var tera = PartStores.Url(PartStores.All[1], "RTX 5070 Ti");
        var pichau = PartStores.Url(PartStores.All[3], "RTX 5070 Ti");
        check(kabum == "https://www.kabum.com.br/busca/ryzen-7-5700x3d", $"Peças: link da KaBuM ({kabum})");
        check(ml == "https://lista.mercadolivre.com.br/rtx-5070-ti", $"Peças: link do Mercado Livre ({ml})");
        check(tera == "https://www.terabyteshop.com.br/busca?str=RTX+5070+Ti", $"Peças: link da Terabyte ({tera})");
        check(pichau == "https://www.pichau.com.br/search?q=RTX%205070%20Ti", $"Peças: link da Pichau ({pichau})");
    }
}
