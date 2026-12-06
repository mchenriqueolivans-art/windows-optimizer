using System.Text.RegularExpressions;

namespace ResetExplode;

/// <summary>
/// Peças recomendadas (ideia do dono, 3 Dez 2026): compara o processador com a placa de vídeo e sugere trocas que
/// encaixam neste PC. Tudo aqui é ESTIMATIVA feita com uma tabela própria de pontuações relativas em jogos (médias
/// públicas de testes de desempenho). Peça fora da tabela = sem estimativa (nunca inventa número). Notebook: CPU e GPU
/// são soldadas, então não sugere troca.
/// </summary>
public static class PartsAdvisor
{
    // ---------------- Tabela ----------------

    /// <summary>
    /// Processador: "Score" = até que nível de placa de vídeo ele alimenta em 1080p, na MESMA escala das placas
    /// (RTX 4090 = 100). "Suggest" = ainda se compra novo/fácil (entra nas sugestões).
    /// </summary>
    public sealed record CpuModel(string Name, string Socket, string Memory, double Score, bool Suggest, Regex Match);

    /// <summary>Placa de vídeo: pontuação relativa em jogos (RTX 4090 = 100), fonte recomendada pelo fabricante (W).</summary>
    public sealed record GpuModel(string Name, double Score, int PsuWatts, bool Suggest, string Token);

    private static CpuModel Amd(string model, string family, string socket, string mem, double score, bool suggest = false) =>
        new($"Ryzen {family} {model}", socket, mem, score, suggest,
            new Regex($@"RYZEN {family} {model}(?![0-9A-Z])", RegexOptions.CultureInvariant));

    /// <summary>Intel: "i5-12400" pega também 12400F (o F só tira o vídeo integrado; desempenho igual).</summary>
    private static CpuModel Intel(string model, string socket, string mem, double score, bool suggest = false, string? show = null) =>
        new(show ?? $"Core {model}", socket, mem, score, suggest,
            new Regex($@"{Regex.Escape(model.ToUpperInvariant())}F?(?![0-9A-Z])", RegexOptions.CultureInvariant));

    private static CpuModel Ultra(string tier, string model, double score, bool suggest = false) =>
        new($"Core Ultra {tier} {model}", "LGA1851", "DDR5", score, suggest,
            new Regex($@"ULTRA {tier} {model}F?(?![0-9A-Z])", RegexOptions.CultureInvariant));

    public static readonly IReadOnlyList<CpuModel> Cpus = new[]
    {
        // AM5 (DDR5)
        Amd("9800X3D", "7", "AM5", "DDR5", 95, true),
        Amd("9950X3D", "9", "AM5", "DDR5", 90),
        Amd("7800X3D", "7", "AM5", "DDR5", 83, true),
        Amd("7950X3D", "9", "AM5", "DDR5", 82),
        Amd("9950X", "9", "AM5", "DDR5", 74), Amd("9900X", "9", "AM5", "DDR5", 74),
        Amd("7950X", "9", "AM5", "DDR5", 72), Amd("7900X", "9", "AM5", "DDR5", 72), Amd("7900", "9", "AM5", "DDR5", 70),
        Amd("9700X", "7", "AM5", "DDR5", 72, true), Amd("9600X", "5", "AM5", "DDR5", 70, true), Amd("9600", "5", "AM5", "DDR5", 68),
        Amd("7700X", "7", "AM5", "DDR5", 70), Amd("7700", "7", "AM5", "DDR5", 68, true),
        Amd("7600X", "5", "AM5", "DDR5", 66), Amd("7600", "5", "AM5", "DDR5", 64, true),
        Amd("8700G", "7", "AM5", "DDR5", 58), Amd("8600G", "5", "AM5", "DDR5", 54), Amd("8500G", "5", "AM5", "DDR5", 48),
        // AM4 (DDR4)
        Amd("5800X3D", "7", "AM4", "DDR4", 68, true), Amd("5700X3D", "7", "AM4", "DDR4", 64, true),
        Amd("5950X", "9", "AM4", "DDR4", 58), Amd("5900X", "9", "AM4", "DDR4", 58),
        Amd("5800X", "7", "AM4", "DDR4", 56), Amd("5700X", "7", "AM4", "DDR4", 55, true), Amd("5700G", "7", "AM4", "DDR4", 47),
        Amd("5700", "7", "AM4", "DDR4", 48),
        Amd("5600X", "5", "AM4", "DDR4", 54), Amd("5600", "5", "AM4", "DDR4", 52, true), Amd("5600G", "5", "AM4", "DDR4", 45),
        Amd("5500", "5", "AM4", "DDR4", 44), Amd("4600G", "5", "AM4", "DDR4", 38), Amd("4500", "5", "AM4", "DDR4", 36),
        Amd("3900X", "9", "AM4", "DDR4", 44), Amd("3800X", "7", "AM4", "DDR4", 43), Amd("3700X", "7", "AM4", "DDR4", 43),
        Amd("3600X", "5", "AM4", "DDR4", 41), Amd("3600", "5", "AM4", "DDR4", 41), Amd("3400G", "5", "AM4", "DDR4", 28),
        Amd("3300X", "3", "AM4", "DDR4", 38), Amd("3100", "3", "AM4", "DDR4", 34), Amd("3200G", "3", "AM4", "DDR4", 25),
        Amd("2700X", "7", "AM4", "DDR4", 34), Amd("2700", "7", "AM4", "DDR4", 32),
        Amd("2600X", "5", "AM4", "DDR4", 33), Amd("2600", "5", "AM4", "DDR4", 32), Amd("2400G", "5", "AM4", "DDR4", 24),
        Amd("2200G", "3", "AM4", "DDR4", 22),
        Amd("1800X", "7", "AM4", "DDR4", 28), Amd("1700X", "7", "AM4", "DDR4", 27), Amd("1700", "7", "AM4", "DDR4", 27),
        Amd("1600X", "5", "AM4", "DDR4", 26), Amd("1600", "5", "AM4", "DDR4", 26), Amd("1400", "5", "AM4", "DDR4", 21),
        // LGA1851 (DDR5)
        Ultra("9", "285K", 74), Ultra("7", "265K", 72, true), Ultra("5", "245K", 68, true), Ultra("5", "225", 60),
        // LGA1700 (DDR4 ou DDR5, conforme a placa-mãe)
        Intel("i9-14900K", "LGA1700", "", 78), Intel("i7-14700K", "LGA1700", "", 76, true), Intel("i5-14600K", "LGA1700", "", 72, true),
        Intel("i5-14400", "LGA1700", "", 60, true), Intel("i3-14100", "LGA1700", "", 51),
        Intel("i9-13900K", "LGA1700", "", 77), Intel("i7-13700K", "LGA1700", "", 74), Intel("i5-13600K", "LGA1700", "", 70, true),
        Intel("i5-13400", "LGA1700", "", 58, true), Intel("i3-13100", "LGA1700", "", 50),
        Intel("i9-12900K", "LGA1700", "", 70), Intel("i7-12700K", "LGA1700", "", 67), Intel("i7-12700", "LGA1700", "", 64),
        Intel("i5-12600K", "LGA1700", "", 64), Intel("i5-12400", "LGA1700", "", 56, true), Intel("i3-12100", "LGA1700", "", 48),
        // LGA1200 (DDR4)
        Intel("i9-11900K", "LGA1200", "DDR4", 52), Intel("i7-11700K", "LGA1200", "DDR4", 51), Intel("i7-11700", "LGA1200", "DDR4", 49),
        Intel("i5-11600K", "LGA1200", "DDR4", 50), Intel("i5-11400", "LGA1200", "DDR4", 47, true),
        Intel("i9-10900K", "LGA1200", "DDR4", 50), Intel("i7-10700K", "LGA1200", "DDR4", 48), Intel("i7-10700", "LGA1200", "DDR4", 46),
        Intel("i5-10600K", "LGA1200", "DDR4", 45), Intel("i5-10400", "LGA1200", "DDR4", 40), Intel("i3-10100", "LGA1200", "DDR4", 32),
        // LGA1151 da 8ª/9ª geração (placas série 300; DDR4)
        Intel("i9-9900K", "LGA1151-2", "DDR4", 47), Intel("i7-9700K", "LGA1151-2", "DDR4", 45), Intel("i7-9700", "LGA1151-2", "DDR4", 43),
        Intel("i5-9600K", "LGA1151-2", "DDR4", 38), Intel("i5-9400", "LGA1151-2", "DDR4", 34), Intel("i3-9100", "LGA1151-2", "DDR4", 28),
        Intel("i7-8700K", "LGA1151-2", "DDR4", 40), Intel("i7-8700", "LGA1151-2", "DDR4", 38),
        Intel("i5-8600K", "LGA1151-2", "DDR4", 35), Intel("i5-8400", "LGA1151-2", "DDR4", 33), Intel("i3-8100", "LGA1151-2", "DDR4", 26),
        // LGA1151 da 6ª/7ª geração (placas série 100/200)
        Intel("i7-7700K", "LGA1151", "DDR4", 33), Intel("i7-7700", "LGA1151", "DDR4", 31), Intel("i5-7600K", "LGA1151", "DDR4", 26),
        Intel("i5-7400", "LGA1151", "DDR4", 23), Intel("i7-6700K", "LGA1151", "DDR4", 30), Intel("i7-6700", "LGA1151", "DDR4", 28),
        Intel("i5-6600K", "LGA1151", "DDR4", 25), Intel("i5-6500", "LGA1151", "DDR4", 22), Intel("i5-6400", "LGA1151", "DDR4", 20),
        // LGA1150 (DDR3)
        Intel("i7-4790K", "LGA1150", "DDR3", 25), Intel("i7-4790", "LGA1150", "DDR3", 23), Intel("i7-4770", "LGA1150", "DDR3", 22),
        Intel("i5-4690", "LGA1150", "DDR3", 20), Intel("i5-4590", "LGA1150", "DDR3", 19), Intel("i5-4460", "LGA1150", "DDR3", 18),
    };

    public static readonly IReadOnlyList<GpuModel> Gpus = new[]
    {
        // NVIDIA
        new GpuModel("RTX 5090", 127, 1000, false, "RTX 5090"), new GpuModel("RTX 5080", 82, 850, true, "RTX 5080"),
        new GpuModel("RTX 5070 Ti", 72, 750, true, "RTX 5070 TI"), new GpuModel("RTX 5070", 57, 650, true, "RTX 5070"),
        new GpuModel("RTX 5060 Ti", 42, 600, true, "RTX 5060 TI"), new GpuModel("RTX 5060", 36, 550, true, "RTX 5060"),
        new GpuModel("RTX 4090", 100, 850, false, "RTX 4090"), new GpuModel("RTX 4080 Super", 78, 750, false, "RTX 4080 SUPER"),
        new GpuModel("RTX 4080", 76, 750, false, "RTX 4080"), new GpuModel("RTX 4070 Ti Super", 66, 700, false, "RTX 4070 TI SUPER"),
        new GpuModel("RTX 4070 Ti", 61, 700, false, "RTX 4070 TI"), new GpuModel("RTX 4070 Super", 57, 650, false, "RTX 4070 SUPER"),
        new GpuModel("RTX 4070", 48, 650, false, "RTX 4070"), new GpuModel("RTX 4060 Ti", 36, 550, false, "RTX 4060 TI"),
        new GpuModel("RTX 4060", 29, 550, true, "RTX 4060"),
        new GpuModel("RTX 3090 Ti", 59, 850, false, "RTX 3090 TI"), new GpuModel("RTX 3090", 54, 750, false, "RTX 3090"),
        new GpuModel("RTX 3080 Ti", 52, 750, false, "RTX 3080 TI"), new GpuModel("RTX 3080", 47, 750, false, "RTX 3080"),
        new GpuModel("RTX 3070 Ti", 42, 750, false, "RTX 3070 TI"), new GpuModel("RTX 3070", 39, 650, false, "RTX 3070"),
        new GpuModel("RTX 3060 Ti", 34, 600, false, "RTX 3060 TI"), new GpuModel("RTX 3060", 26, 550, false, "RTX 3060"),
        new GpuModel("RTX 3050", 16, 550, false, "RTX 3050"),
        new GpuModel("RTX 2080 Ti", 37, 650, false, "RTX 2080 TI"), new GpuModel("RTX 2080 Super", 32, 650, false, "RTX 2080 SUPER"),
        new GpuModel("RTX 2080", 30, 650, false, "RTX 2080"), new GpuModel("RTX 2070 Super", 28, 650, false, "RTX 2070 SUPER"),
        new GpuModel("RTX 2070", 25, 550, false, "RTX 2070"), new GpuModel("RTX 2060 Super", 24, 550, false, "RTX 2060 SUPER"),
        new GpuModel("RTX 2060", 20, 500, false, "RTX 2060"),
        new GpuModel("GTX 1660 Ti", 16, 450, false, "GTX 1660 TI"), new GpuModel("GTX 1660 Super", 16, 450, false, "GTX 1660 SUPER"),
        new GpuModel("GTX 1660", 14, 450, false, "GTX 1660"), new GpuModel("GTX 1650 Super", 12, 350, false, "GTX 1650 SUPER"),
        new GpuModel("GTX 1650", 9, 300, false, "GTX 1650"),
        new GpuModel("GTX 1080 Ti", 27, 600, false, "GTX 1080 TI"), new GpuModel("GTX 1080", 21, 500, false, "GTX 1080"),
        new GpuModel("GTX 1070 Ti", 19, 500, false, "GTX 1070 TI"), new GpuModel("GTX 1070", 17, 500, false, "GTX 1070"),
        new GpuModel("GTX 1060", 12, 400, false, "GTX 1060"), new GpuModel("GTX 1050 Ti", 7, 300, false, "GTX 1050 TI"),
        new GpuModel("GTX 1050", 5.5, 300, false, "GTX 1050"),
        // AMD
        new GpuModel("RX 9070 XT", 72, 750, true, "RX 9070 XT"), new GpuModel("RX 9070", 64, 650, true, "RX 9070"),
        new GpuModel("RX 9060 XT", 42, 500, true, "RX 9060 XT"),
        new GpuModel("RX 7900 XTX", 79, 800, false, "RX 7900 XTX"), new GpuModel("RX 7900 XT", 68, 750, false, "RX 7900 XT"),
        new GpuModel("RX 7900 GRE", 57, 700, false, "RX 7900 GRE"), new GpuModel("RX 7800 XT", 54, 700, false, "RX 7800 XT"),
        new GpuModel("RX 7700 XT", 45, 700, false, "RX 7700 XT"), new GpuModel("RX 7600 XT", 30, 600, false, "RX 7600 XT"),
        new GpuModel("RX 7600", 28, 550, true, "RX 7600"),
        new GpuModel("RX 6950 XT", 55, 850, false, "RX 6950 XT"), new GpuModel("RX 6900 XT", 51, 850, false, "RX 6900 XT"),
        new GpuModel("RX 6800 XT", 48, 750, false, "RX 6800 XT"), new GpuModel("RX 6800", 42, 650, false, "RX 6800"),
        new GpuModel("RX 6750 XT", 38, 650, false, "RX 6750 XT"), new GpuModel("RX 6700 XT", 36, 650, false, "RX 6700 XT"),
        new GpuModel("RX 6650 XT", 29, 500, false, "RX 6650 XT"), new GpuModel("RX 6600 XT", 27, 500, false, "RX 6600 XT"),
        new GpuModel("RX 6600", 24, 450, false, "RX 6600"), new GpuModel("RX 6500 XT", 10, 400, false, "RX 6500 XT"),
        new GpuModel("RX 5700 XT", 25, 600, false, "RX 5700 XT"), new GpuModel("RX 5700", 22, 600, false, "RX 5700"),
        new GpuModel("RX 5600 XT", 19, 550, false, "RX 5600 XT"), new GpuModel("RX 5500 XT", 12, 450, false, "RX 5500 XT"),
        new GpuModel("RX 590", 12, 500, false, "RX 590"), new GpuModel("RX 580", 11, 500, false, "RX 580"),
        new GpuModel("RX 570", 9.5, 450, false, "RX 570"),
        // Intel
        new GpuModel("Arc B580", 33, 0, true, "ARC B580"), new GpuModel("Arc B570", 28, 0, false, "ARC B570"),
        new GpuModel("Arc A770", 30, 0, false, "ARC A770"), new GpuModel("Arc A750", 28, 0, false, "ARC A750"),
        new GpuModel("Arc A580", 24, 0, false, "ARC A580"), new GpuModel("Arc A380", 9, 0, false, "ARC A380"),
    };

    // ---------------- Reconhecer as peças do PC ----------------

    private static string Clean(string? name) =>
        Regex.Replace((name ?? "").ToUpperInvariant().Replace("(R)", " ").Replace("(TM)", " ").Replace("®", " ").Replace("™", " "),
            @"\s+", " ").Trim();

    public static CpuModel? FindCpu(string? name)
    {
        var s = Clean(name);
        if (s.Length == 0) return null;
        // O mais específico primeiro ("5600X3D" antes de "5600X" antes de "5600").
        return Cpus.OrderByDescending(c => c.Match.ToString().Length).FirstOrDefault(c => c.Match.IsMatch(s));
    }

    private static readonly string[] Suffixes = { " TI", " SUPER", " XT", " GRE" };

    public static GpuModel? FindGpu(string? name)
    {
        var s = Clean(name).Replace("NVIDIA ", "").Replace("GEFORCE ", "").Replace("AMD ", "").Replace("RADEON ", "").Replace("INTEL ", "");
        foreach (var g in Gpus.OrderByDescending(g => g.Token.Length))
        {
            var m = Regex.Match(s, $@"\b{Regex.Escape(g.Token)}\b");
            if (!m.Success) continue;
            var rest = s[(m.Index + m.Length)..];
            if (Suffixes.Any(x => rest.StartsWith(x, StringComparison.Ordinal))) continue; // "RTX 4070" não pega "RTX 4070 Ti"
            return g;
        }
        return null;
    }

    /// <summary>Processador de notebook pelo nome: i7-1165G7, i5-12500H, Ryzen 7 5800U/HS/HX, Core Ultra 7 155H.</summary>
    public static bool IsMobileCpu(string? name) =>
        Regex.IsMatch(Clean(name), @"\b(I[3579]-\d{4,5}(U|H|HS|HK|HX|P|G\d)|RYZEN \d \d{4}(U|H|HS|HX)|ULTRA \d \d{3}(U|H|V))\b");

    /// <summary>Placa de vídeo de notebook ("RTX 4060 Laptop GPU", "Max-Q").</summary>
    public static bool IsMobileGpu(string? name) => Regex.IsMatch(Clean(name), @"LAPTOP|MAX-Q|MOBILE|\bMX\d{3}\b");

    // ---------------- Comparação ----------------

    public enum Verdict { Unknown, Laptop, Integrated, CpuLimits, GpuLimits, Balanced }

    /// <param name="Query">O que vai na busca da loja (padrão: o nome).</param>
    /// <param name="StoreQueries">Busca própria por loja (ex.: o modelo que só o Mercado Livre tem).</param>
    /// <param name="IconKey">Ícone (padrão: processador ou placa de vídeo).</param>
    public sealed record Suggestion(string Name, bool IsCpu, string Label, string Fit, string? Note, int? GainPct, double Score,
        string? Query = null, IReadOnlyDictionary<string, string>? StoreQueries = null, string? IconKey = null)
    {
        public string QueryFor(string store) =>
            StoreQueries is not null && StoreQueries.TryGetValue(store, out var q) ? q : Query ?? Name;
    }

    /// <summary>O resto do PC que conta para acessórios e upgrades (lido do Windows; vazio/0 = não deu para ler).</summary>
    public sealed record PcExtras
    {
        public double RamGb { get; init; }
        public int RamModules { get; init; }
        /// <summary>Slots de memória da placa (0 = o Windows não informou).</summary>
        public int RamSlots { get; init; }
        /// <summary>"DDR4", "DDR5", "LPDDR5"… ("" = não informado).</summary>
        public string RamType { get; init; } = "";
        public int RamMts { get; init; }
        /// <summary>Formato SO-DIMM (pente de notebook).</summary>
        public bool RamSoDimm { get; init; }
        /// <summary>Tamanho do maior pente instalado (GB).</summary>
        public double RamModuleGb { get; init; }
        /// <summary>Disco do C: — "HDD", "SSD", "SSD NVMe" ou "" (não informado).</summary>
        public string DiskMedia { get; init; } = "";
        /// <summary>Fração livre do C: (0–1); negativo = não lido.</summary>
        public double DiskFree { get; init; } = -1;
        public int MonitorMaxHz { get; init; }
        public int MonitorHeight { get; init; }
        /// <summary>Microfones que o Windows lista (nomes das entradas de áudio).</summary>
        public IReadOnlyList<string> Microphones { get; init; } = Array.Empty<string>();
        public bool MicsRead { get; init; }
    }

    public sealed record Report
    {
        public Verdict Verdict { get; init; }
        public string CpuName { get; init; } = "";
        public string GpuName { get; init; } = "";
        public CpuModel? Cpu { get; init; }
        public GpuModel? Gpu { get; init; }
        /// <summary>Porcentagem da placa de vídeo que fica sem uso por causa do processador (só em CpuLimits).</summary>
        public int LossPct { get; init; }
        public string Headline { get; init; } = "";
        public string Detail { get; init; } = "";
        public string Resolution { get; init; } = "";
        /// <summary>Barras da comparação (0–1), já na resolução do monitor.</summary>
        public double CpuBar { get; init; }
        public double GpuBar { get; init; }
        public IReadOnlyList<Suggestion> CpuPicks { get; init; } = Array.Empty<Suggestion>();
        public IReadOnlyList<Suggestion> GpuPicks { get; init; } = Array.Empty<Suggestion>();
        public string CpuEmpty { get; init; } = "";
        public string GpuEmpty { get; init; } = "";
        /// <summary>Acessórios e upgrades (memória, SSD, monitor, microfone, base cooler), só com motivo lido no PC.</summary>
        public IReadOnlyList<Suggestion> Extras { get; init; } = Array.Empty<Suggestion>();
    }

    /// <summary>
    /// Peso da resolução: em 1440p e 4K a placa de vídeo trabalha mais por quadro, então o processador "sobra" mais.
    /// Raiz da proporção de pixels em relação a 1080p (1440p ≈ 0,75; 4K = 0,5). Abaixo de 1080p conta como 1080p.
    /// </summary>
    public static double ResolutionFactor(int width, int height)
    {
        if (width <= 0 || height <= 0) return 1;
        double ratio = 1920.0 * 1080 / ((double)width * height);
        return Math.Min(1, Math.Sqrt(ratio));
    }

    private static int Round5(double v) => (int)(Math.Round(v / 5) * 5);

    public static Report Analyze(string? cpuName, IEnumerable<string> gpuNames, bool hasBattery, int width, int height,
        string? boardModel = null, PcExtras? extras = null)
    {
        var names = gpuNames.Where(n => !string.IsNullOrWhiteSpace(n)).ToList();
        bool laptop = hasBattery || IsMobileCpu(cpuName) || names.Any(IsMobileGpu);
        var report = AnalyzeCore(cpuName, names, laptop, width, height, boardModel);
        return extras is null ? report : report with { Extras = Accessories(extras, laptop, HasDedicatedGpu(names)) };
    }

    /// <summary>Placa de vídeo dedicada (reconhecida na tabela ou pelo nome: RTX, GTX, MX, Radeon RX, Arc A/B).</summary>
    public static bool HasDedicatedGpu(IEnumerable<string> gpuNames) =>
        gpuNames.Any(n => FindGpu(n) is not null || Regex.IsMatch(Clean(n), @"\b(RTX|GTX|MX\d{3}|RX \d{3,4}|ARC [AB]\d{3})\b"));

    private static Report AnalyzeCore(string? cpuName, List<string> gpuNames, bool laptop, int width, int height, string? boardModel)
    {
        var gpuList = gpuNames;
        var cpu = FindCpu(cpuName);
        // Com mais de uma placa (vídeo integrado + dedicada), vale a mais forte reconhecida.
        var gpu = gpuList.Select(FindGpu).Where(g => g is not null).OrderByDescending(g => g!.Score).FirstOrDefault();
        var shownGpu = gpu?.Name ?? gpuList.Select(n => HardwareNames.ShortGpuName(n)).FirstOrDefault() ?? "";
        var shownCpu = cpu?.Name ?? (string.IsNullOrWhiteSpace(cpuName) ? "" : HardwareNames.ShortCpuName(cpuName!));
        string res = width > 0 && height > 0 ? $"{width} x {height}" : "";
        var baseReport = new Report { CpuName = shownCpu, GpuName = shownGpu, Cpu = cpu, Gpu = gpu, Resolution = res };

        if (laptop)
            return baseReport with
            {
                Verdict = Verdict.Laptop,
                Headline = "Notebook: processador e placa de vídeo não são trocáveis",
                Detail = "Neles o processador e o vídeo vêm soldados na placa-mãe. Abaixo está o que dá para melhorar neste notebook.",
            };

        bool integratedOnly = gpu is null && gpuList.Count > 0 && gpuList.All(HardwareNames.IsIntegratedGpu);
        if (cpu is null)
            return baseReport with
            {
                Verdict = Verdict.Unknown,
                Headline = "Sem estimativa para este processador",
                Detail = string.IsNullOrWhiteSpace(shownCpu)
                    ? "O Windows não informou o nome do processador."
                    : $"O {shownCpu} ainda não está na tabela do Hermes, então não calculamos nada para não chutar.",
            };

        double C = cpu.Score;
        double f = ResolutionFactor(width, height);
        if (integratedOnly)
        {
            var picks = PickGpus(C, 0, f);
            return baseReport with
            {
                Verdict = Verdict.Integrated,
                Headline = "Seu PC usa o vídeo integrado do processador",
                Detail = "Para jogos, uma placa de vídeo dedicada é o maior salto que dá para fazer. As opções abaixo são as que o seu processador aguenta sem gargalo.",
                CpuBar = 1, GpuBar = 0.04,
                GpuPicks = picks,
                CpuEmpty = "Primeiro a placa de vídeo: trocar o processador agora quase não muda o FPS.",
                GpuEmpty = picks.Count == 0 ? "Nenhuma placa da tabela combina com este processador." : "",
            };
        }
        if (gpu is null)
            return baseReport with
            {
                Verdict = Verdict.Unknown,
                Headline = "Sem estimativa para esta placa de vídeo",
                Detail = string.IsNullOrWhiteSpace(shownGpu)
                    ? "O Windows não informou a placa de vídeo."
                    : $"A {shownGpu} ainda não está na tabela do Hermes, então não calculamos nada para não chutar.",
            };

        double G = gpu.Score * f;           // o quanto a placa "pede" do processador nesta resolução
        double top = Math.Max(C, G);
        var report = baseReport with { CpuBar = C / top, GpuBar = G / top };

        if (G > C * 1.1)
        {
            int loss = Math.Max(10, Round5((1 - C / G) * 100));
            var cpuPicks = PickCpus(cpu, G, boardModel);
            return report with
            {
                Verdict = Verdict.CpuLimits,
                LossPct = loss,
                Headline = $"Seu processador está segurando a placa de vídeo em cerca de {loss}%",
                Detail = "Em jogos, a placa de vídeo fica esperando o processador e não entrega tudo o que pode.",
                CpuPicks = cpuPicks,
                CpuEmpty = cpuPicks.Count == 0 ? "Nenhum processador da tabela encaixa neste PC." : "",
                GpuEmpty = "Antes de trocar a placa de vídeo, o processador precisa acompanhar a que você já tem.",
            };
        }
        if (C > G * 1.6)
        {
            var gpuPicks = PickGpus(C, gpu.Score, f);
            int more = Round5((C / G - 1) * 100);
            return report with
            {
                Verdict = Verdict.GpuLimits,
                Headline = more >= 200 ? "Seu processador aguenta uma placa de vídeo mais de 3x mais forte"
                                       : $"Seu processador aguenta uma placa de vídeo cerca de {more}% mais forte",
                Detail = "Aqui quem limita o FPS é a placa de vídeo. Trocar só ela já dá um bom salto.",
                GpuPicks = gpuPicks,
                CpuEmpty = "Seu processador já acompanha a sua placa de vídeo.",
                GpuEmpty = gpuPicks.Count == 0 ? "Nenhuma placa da tabela combina com este processador." : "",
            };
        }
        var balancedGpu = PickGpus(C, gpu.Score, f);
        return report with
        {
            Verdict = Verdict.Balanced,
            Headline = "Processador e placa de vídeo estão equilibrados",
            Detail = "Nenhum dos dois segura o outro de forma relevante. Para subir de nível, troque os dois juntos.",
            GpuPicks = balancedGpu,
            CpuEmpty = "Seu processador já acompanha a sua placa de vídeo.",
            GpuEmpty = balancedGpu.Count == 0 ? "Sua placa de vídeo já usa quase tudo que o processador entrega." : "",
        };
    }

    // ---------------- Acessórios e upgrades ----------------

    /// <summary>Microfone embutido, da placa de som ou virtual (não conta como microfone de verdade comprado à parte).</summary>
    private static readonly Regex BuiltInMic = new(
        @"REALTEK|ARRAY|MATRIZ|INTEL|CONEXANT|HIGH DEFINITION|ALTA DEFINI|\bAMD\b|SMART SOUND|CIRRUS|SOUNDWIRE|SYNAPTICS|\bIDT\b|SENARY|DOLBY|WAVES|NVIDIA|STEAM STREAMING|VIRTUAL|VOICEMOD|VB-AUDIO|CABLE OUTPUT|OCULUS|NAHIMIC",
        RegexOptions.CultureInvariant);

    /// <summary>Microfone comprado à parte: USB, Bluetooth (Hands-Free) ou headset com nome próprio.</summary>
    public static bool IsExternalMic(string name) => !BuiltInMic.IsMatch(Clean(name));

    /// <summary>Tipo de memória que ainda se vende avulsa (DDR3/4/5). LPDDR vem soldada.</summary>
    private static bool BuyableRam(string type) => type is "DDR3" or "DDR4" or "DDR5";

    /// <summary>
    /// Acessórios e upgrades escolhidos pelo que o PC tem de verdade. Cada sugestão diz o motivo lido no PC;
    /// sem motivo, não aparece (nada de empurrar peça). Teclado e mouse ficam para o site (pedido do dono).
    /// </summary>
    public static IReadOnlyList<Suggestion> Accessories(PcExtras x, bool laptop, bool dedicatedGpu)
    {
        var list = new List<Suggestion>();

        // 1) Base cooler: notebook esquenta e reduz a velocidade em jogo.
        if (laptop)
            list.Add(new Suggestion("Base cooler turbo para notebook gamer", false, "Para notebook",
                dedicatedGpu
                    ? "Notebook com placa de vídeo dedicada esquenta em jogos e reduz a velocidade para se proteger. A base com ventoinha turbo ajuda a manter o FPS."
                    : "Ajuda o notebook a ficar mais frio em uso pesado, sem reduzir a velocidade para se proteger.",
                "Escolha uma do tamanho da tela do seu notebook.", null, 0,
                Query: "base cooler notebook gamer",
                StoreQueries: new Dictionary<string, string> { ["Mercado Livre"] = "base cooler notebook gamer ilano v12 turbo" },
                IconKey: "Ico.Thermometer"));

        // 2) Memória: menos de 16 GB ou um pente só (sem dual channel). LPDDR é soldada: não sugere.
        if (BuyableRam(x.RamType) && x.RamGb > 0)
        {
            string kind = x.RamSoDimm || laptop ? "notebook" : "desktop";
            string speed = x.RamMts > 0 ? $" {x.RamMts}" : "";
            int module = (int)Math.Round(x.RamModuleGb > 0 ? x.RamModuleGb : x.RamGb / Math.Max(1, x.RamModules));
            bool freeSlot = x.RamSlots == 0 || x.RamSlots > x.RamModules;
            string? check = laptop ? "Confira no manual do notebook se há slot livre e se a memória não é soldada." : null;
            if (x.RamModules == 1 && freeSlot && module > 0)
            {
                int total = (int)Math.Round(x.RamGb) + module;
                list.Add(new Suggestion($"Memória {module} GB {x.RamType}{speed} ({kind})", false, "Memória RAM",
                    $"Só um pente de memória instalado. Com outro igual, a memória trabalha em dual channel (mais FPS em jogos) e o PC vai para {total} GB.",
                    check ?? "Compre igual ao que já está instalado: mesmo tipo, tamanho e velocidade.", null, 0,
                    Query: $"memória {x.RamType} {module}gb{speed} {kind}", IconKey: "Ico.Ram"));
            }
            else if (x.RamGb < 15.5)
            {
                list.Add(new Suggestion($"Kit 2x8 GB {x.RamType}{speed} ({kind})", false, "Memória RAM",
                    $"O PC tem {Math.Round(x.RamGb):0} GB de memória. Para jogar e usar Discord e navegador juntos, o recomendado hoje é 16 GB.",
                    check ?? "Troque os pentes atuais pelo kit (mesmo tipo de memória).", null, 0,
                    Query: $"memória {x.RamType} 16gb 2x8gb{speed} {kind}", IconKey: "Ico.Ram"));
            }
        }

        // 3) Armazenamento: Windows em HD mecânico, ou C: quase cheio.
        if (x.DiskMedia == "HDD")
            list.Add(new Suggestion("SSD de 1 TB", false, "Armazenamento",
                "O Windows está num HD mecânico. Um SSD faz o PC ligar e os jogos abrirem muito mais rápido.",
                laptop ? "Notebook com HD costuma aceitar SSD SATA de 2,5\"; confira no manual."
                       : "Se a placa-mãe tiver slot M.2, prefira um SSD NVMe (bem mais rápido).", null, 0,
                Query: laptop ? "ssd sata 1tb" : "ssd nvme 1tb", IconKey: "Ico.Disk"));
        else if (x.DiskFree is >= 0 and < 0.15)
            list.Add(new Suggestion("SSD extra de 1 TB", false, "Armazenamento",
                "O disco C: está com menos de 15% livre. Um SSD extra dá espaço para os jogos sem apagar nada.",
                laptop ? "Confira no manual se o notebook tem um segundo slot M.2." : null, null, 0,
                Query: x.DiskMedia == "SSD NVMe" ? "ssd nvme 1tb" : "ssd 1tb", IconKey: "Ico.Disk"));

        // 4) Monitor: vai só até 60–75 Hz e o PC tem placa de vídeo para entregar mais quadros.
        if (dedicatedGpu && x.MonitorMaxHz is > 0 and <= 75)
        {
            bool qhd = x.MonitorHeight >= 1440;
            list.Add(new Suggestion(qhd ? "Monitor gamer 1440p 165 Hz" : "Monitor gamer 144 Hz", false, "Monitor",
                $"Seu monitor vai até {x.MonitorMaxHz} Hz. Com a sua placa de vídeo, um de 144 Hz ou mais deixa o jogo bem mais fluido.",
                laptop ? "Liga na saída HDMI ou USB-C do notebook (confira se ela passa vídeo)." : null, null, 0,
                Query: qhd ? "monitor gamer 1440p 165hz" : "monitor gamer 144hz", IconKey: "Ico.Monitor"));
        }

        // 5) Microfone: só o embutido / da placa de som (ou nenhum).
        if (x.MicsRead && !x.Microphones.Any(IsExternalMic))
            list.Add(new Suggestion("Microfone USB", false, "Microfone",
                x.Microphones.Count == 0
                    ? "O Windows não encontrou nenhum microfone neste PC."
                    : laptop ? "Só encontramos o microfone embutido do notebook. Um microfone USB tira o barulho da ventoinha e do teclado nas calls."
                             : "Não encontramos microfone USB ou Bluetooth. Um microfone USB deixa a sua voz bem mais limpa nas calls.",
                null, null, 0, Query: "microfone usb gamer", IconKey: "Ico.Mic"));

        return list;
    }

    public static string SocketName(string socket) => socket switch
    {
        "LGA1151-2" => "LGA1151 (8ª/9ª geração)",
        _ => socket,
    };

    private static int? Gain(double before, double after) =>
        before <= 0 ? null : (int)Math.Round((after / before - 1) * 100);

    /// <summary>
    /// Processadores para acompanhar a placa: primeiro do MESMO soquete (troca só o processador). Até 3: entrada,
    /// equilíbrio (o primeiro que alcança a placa) e o máximo do soquete. Se o soquete não alcança, mostra também
    /// opções que pedem placa-mãe nova, avisando.
    /// </summary>
    private static IReadOnlyList<Suggestion> PickCpus(CpuModel current, double gpuNeed, string? boardModel)
    {
        double now = Math.Min(current.Score, gpuNeed);
        var same = Cpus.Where(c => c.Suggest && c.Socket == current.Socket && c.Score >= current.Score * 1.12)
                       .OrderBy(c => c.Score).ToList();
        string fit = $"Mesmo soquete {SocketName(current.Socket)}: troca só o processador";
        string? check = string.IsNullOrWhiteSpace(boardModel)
            ? "Confira no site da sua placa-mãe se ela aceita este processador (às vezes pede atualizar a BIOS)."
            : $"Confira no site da sua placa-mãe ({boardModel}) se ela aceita este processador (às vezes pede atualizar a BIOS).";
        var picks = new List<Suggestion>();
        Suggestion Make(CpuModel c, string label, string fitText, string? note) =>
            new(c.Name, true, label, fitText, note, Gain(now, Math.Min(c.Score, gpuNeed)), c.Score);

        // Equilíbrio ideal = o primeiro que tira o gargalo de vez (alcança o que a placa pede).
        int ideal = same.FindIndex(c => c.Score >= gpuNeed);
        if (ideal >= 0)
        {
            if (ideal > 0) picks.Add(Make(same[ideal - 1], "Opção de entrada", fit, check));
            picks.Add(Make(same[ideal], "Equilíbrio ideal", fit, check));
            // O topo do soquete só entra se render mais que o equilíbrio com esta placa (sem empurrar peça cara à toa).
            if (same.Count - 1 > ideal && Math.Min(same[^1].Score, gpuNeed) > Math.Min(same[ideal].Score, gpuNeed))
                picks.Add(Make(same[^1], "Máximo desempenho", fit, check));
            return picks;
        }
        // O soquete não alcança a placa: o melhor dele (se houver) + plataforma nova.
        if (same.Count > 0) picks.Add(Make(same[^1], "Melhor no seu soquete", fit, check));
        var fresh = Cpus.Where(c => c.Suggest && c.Socket == "AM5" && c.Score >= gpuNeed).OrderBy(c => c.Score).ToList();
        if (fresh.Count == 0) fresh = Cpus.Where(c => c.Suggest && c.Socket == "AM5").OrderByDescending(c => c.Score).Take(1).ToList();
        foreach (var c in fresh.Take(picks.Count == 0 ? 2 : 1))
            picks.Add(Make(c, picks.Count == 0 ? "Equilíbrio ideal" : "Plataforma nova",
                "Precisa de placa-mãe AM5 e memória DDR5", null));
        return picks;
    }

    /// <summary>
    /// Placas que o processador aguenta sem gargalo nesta resolução e que são ao menos 25% melhores que a atual.
    /// Até 3: entrada, meio e a que usa o processador por inteiro.
    /// </summary>
    private static IReadOnlyList<Suggestion> PickGpus(double cpuScore, double currentGpu, double f)
    {
        var list = Gpus.Where(g => g.Suggest && g.Score >= currentGpu * 1.25 && g.Score * f <= cpuScore * 1.1)
                       .OrderBy(g => g.Score).ToList();
        if (list.Count == 0) return Array.Empty<Suggestion>();
        var chosen = list.Count <= 3 ? list : new List<GpuModel> { list[0], list[list.Count / 2], list[^1] };
        double now = Math.Min(cpuScore, currentGpu * f);
        string[] labels = chosen.Count switch
        {
            1 => new[] { "Equilíbrio ideal" },
            2 => new[] { "Opção de entrada", "Equilíbrio ideal" },
            _ => new[] { "Opção de entrada", "Bom custo-benefício", "Equilíbrio ideal" },
        };
        return chosen.Select((g, i) => new Suggestion(g.Name, false, labels[i],
                "Seu processador aguenta esta placa sem gargalo",
                // Espaço que não quebra entre o número e o W ("550 W" nunca se separa na linha).
                g.PsuWatts > 0 ? $"Fonte recomendada pelo fabricante: {g.PsuWatts} W." : null,
                Gain(now, Math.Min(cpuScore, g.Score * f)), g.Score)).ToList();
    }

    /// <summary>"+35% de FPS (estimado)"; a partir de 3x vira multiplicador inteiro: "Cerca de 5x o FPS (estimado)".</summary>
    public static string GainText(int? gain) => gain switch
    {
        null => "",
        >= 200 => $"Cerca de {(int)Math.Round(1 + gain.Value / 100.0)}x o FPS (estimado)",
        _ => $"+{gain}% de FPS (estimado)",
    };
}

/// <summary>Uma loja do painel "Ver nas lojas".</summary>
/// <param name="Template">Busca da loja com {slug} (nome-com-hifens), {q} (nome%20com%20espaços) ou {plus} (nome+com+mais).</param>
/// <param name="Affiliate">
/// Link de afiliado que embrulha a busca, com {url} onde vai o endereço da busca (já codificado). Nulo = busca direta.
/// Com um preenchido, o painel avisa que a loja pode pagar comissão.
/// </param>
public sealed record PartStore(string Name, string Background, string Foreground, string Template, string? Affiliate = null);

/// <summary>
/// As 4 lojas do painel. Só o nome da peça vai no endereço; nada da pessoa.
/// PARA O DONO: quando a Awin aprovar uma loja, pegue o número dela (awinmid, aparece no link do Criador de links)
/// e troque o "Affiliate: null" daquela loja por <c>Affiliate: Awin("número")</c>.
/// </summary>
public static class PartStores
{
    /// <summary>Conta de afiliado do dono na Awin (publisher 3176093, criada em 3 Dez 2026).</summary>
    public const string AwinPublisherId = "3176093";

    /// <summary>Link de afiliado da Awin que leva para a busca da loja (ued = destino).</summary>
    public static string Awin(string advertiserId) =>
        $"https://www.awin1.com/cread.php?awinmid={advertiserId}&awinaffid={AwinPublisherId}&ued={{url}}";

    public static readonly IReadOnlyList<PartStore> All = new[]
    {
        // KaBuM BR: pedido feito na Awin em 3 Dez 2026, esperando aprovação → Affiliate: Awin("<awinmid da KaBuM>")
        new PartStore("KaBuM!", "#FF6500", "#FFFFFF", "https://www.kabum.com.br/busca/{slug}", Affiliate: null),
        new PartStore("Terabyte", "#111827", "#FFFFFF", "https://www.terabyteshop.com.br/busca?str={plus}", Affiliate: null),
        // Mercado Livre tem programa próprio (Afiliados Mercado Livre), fora da Awin.
        new PartStore("Mercado Livre", "#FFE600", "#2D3277", "https://lista.mercadolivre.com.br/{slug}", Affiliate: null),
        new PartStore("Pichau", "#E30613", "#FFFFFF", "https://www.pichau.com.br/search?q={q}", Affiliate: null),
    };

    public static bool AnyAffiliate => All.Any(s => s.Affiliate is not null);

    public static string Url(PartStore store, string part)
    {
        var clean = Regex.Replace(part.Trim(), @"\s+", " ");
        var search = store.Template
            .Replace("{slug}", Uri.EscapeDataString(clean.Replace(' ', '-').ToLowerInvariant()))
            .Replace("{plus}", string.Join("+", clean.Split(' ').Select(Uri.EscapeDataString)))
            .Replace("{q}", Uri.EscapeDataString(clean));
        return store.Affiliate is null ? search : store.Affiliate.Replace("{url}", Uri.EscapeDataString(search));
    }
}
