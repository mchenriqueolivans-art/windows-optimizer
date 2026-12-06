using ResetExplode;

/// <summary>Relatório do PC em TXT: estrutura, omissão de identificadores, "Indisponível", otimização aplicada e saída estável.</summary>
public static class ReportTextChecks
{
    private static ReportNode N(string name, string? value = null) => new(name, value, null);
    private static ReportNode G(string name, params ReportNode[] kids) => new(name, null, kids.ToList());

    private static ReportData Sample(List<ReportOptimizationEntry>? optimizations = null) => new()
    {
        Date = new DateTime(2026, 11, 22, 14, 5, 0),
        Machine = "PC-DO-HENRIQUE",
        AppVersion = "1.0.0",
        System = new()
        {
            G("Sistema operacional", N("Nome", "Microsoft Windows 11 Pro"), N("Versão", "10.0.26100"), N("Build", "26100"), N("Nome do computador", "PC-DO-HENRIQUE")),
            G("Placa-mãe e BIOS",
                G("Placa-mãe", N("Fabricante", "ASUSTeK"), N("Modelo", "ROG STRIX B550-F"), N("Nº de série", "MB-SERIAL-123456")),
                G("BIOS", N("Fabricante", "American Megatrends"), N("Versão", "3002"), N("Data", "—"))),
            G("Processador", G("AMD Ryzen 7 5800X3D", N("Núcleos físicos", "8"), N("Threads (lógicos)", "16"), N("Clock base/máx. declarado", "— MHz"))),
            G("Memória RAM", N("Total instalado", "32 GB"),
                G("Slot A2", N("Capacidade", "16 GB"), N("Nº de série", "RAM-SERIAL-ABCDEF"), N("Part number", "F4-3600C16-16GVKC"))),
            G("Placa de vídeo", G("NVIDIA GeForce RTX 4070", N("Versão do driver", "32.0.15.6094"))),
            G("Armazenamento", G("Samsung SSD 980 1TB", N("Capacidade", "931.51 GB"), N("Interface", "SCSI"), N("Nº de série", "S6B2NX0T123456"), N("Firmware", "3B4QFXO7"))),
        },
        Gpus = new()
        {
            new ReportGpu("NVIDIA GeForce RTX 4070", "AD104", new()
            {
                G("IDENTIFICAÇÃO", N("Nome", "NVIDIA GeForce RTX 4070"), N("Device ID", "10DE 2786 · 1043 8899"), N("Chip", "AD104")),
                G("UNIDADES DE PROCESSAMENTO", N("FP32 (teórico)", "29.15 TFLOPS")),
                G("MEMÓRIA", N("Tamanho", "12 GB"), N("Tipo", "—")),
                G("BARRAMENTO", N("Interface", "PCIe 4.0 x16"), N("Localização", "PCI bus 1, device 0, function 0")),
                G("DRIVER E BIOS", N("Versão do driver", "566.36 (32.0.15.6636)"), N("Instance path", @"PCI\VEN_10DE&DEV_2786&SUBSYS_88991043")),
            }),
        },
        Disks = new() { new ReportDisk("Samsung SSD 980 1TB", "NVMe · 1 TB", "SAUDÁVEL", "Nenhum problema encontrado.",
            new() { new("Temperatura", "41 °C"), new("Desgaste", "—"), new("Firmware", "3B4QFXO7") }) },
        Power = new() { new ReportDisk("Energia", "Fonte, plano e consumo", "EM USO", "", new() { new("Fonte de energia", "Tomada (PC de mesa)"), new("Plano de energia", "Alto desempenho") }) },
        Network = new() { new ReportDisk("Diagnóstico de rede", "Ethernet · testado às 14:04:10", "ESTÁVEL", "Conexão boa.",
            new() { new("Download", "300 Mbps"), new("IP / Gateway / DNS", "192.168.0.10 / 192.168.0.1 / 1.1.1.1"), new("Adaptador", "Realtek PCIe 2.5GbE · MAC 00-1A-2B-3C-4D-5E") }) },
        Optimizations = optimizations ?? new(),
    };

    public static void Run(Action<bool, string> check)
    {
        string text = ReportBuilder.Text(Sample());
        string[] lines = text.Split("\r\n");
        if (Environment.GetEnvironmentVariable("NEX_SHOW_REPORT") == "1") Console.WriteLine(text);

        check(lines[0] == "Hermes Optimizer · RELATÓRIO DO PC" && lines[1] == "Gerado em 22 Nov 2026, 14:05 · Hermes Optimizer v1.0.0", "TXT report is branded Hermes Optimizer with a short date");
        string[] sections = { "== SISTEMA ==", "== PROCESSADOR ==", "== MEMÓRIA ==", "== PLACA DE VÍDEO ==", "== ARMAZENAMENTO ==", "== ENERGIA ==", "== REDE ==", "== OTIMIZAÇÃO APLICADA ==" };
        var positions = sections.Select(s => Array.IndexOf(lines, s)).ToList();
        check(positions.All(p => p > 0) && positions.SequenceEqual(positions.OrderBy(p => p)), "TXT report has every section in order");
        check(text.Contains("Nome: Microsoft Windows 11 Pro") && text.Contains("  Fabricante: ASUSTeK") && text.Contains("Núcleos físicos: 8") && text.Contains("Total instalado: 32 GB"),
            "TXT report carries the system, processor and memory readings");
        check(text.Contains("Saúde · Samsung SSD 980 1TB: SAUDÁVEL") && text.Contains("Temperatura: 41 °C") && text.Contains("Plano de energia: Alto desempenho") && text.Contains("Download: 300 Mbps"),
            "TXT report carries storage health, energy and network");
        check(text.Contains("Versão do driver: 566.36 (32.0.15.6636)"), "Driver versions are not mistaken for network addresses");

        // Identificadores
        string[] secrets = { "MB-SERIAL-123456", "RAM-SERIAL-ABCDEF", "S6B2NX0T123456", "PC-DO-HENRIQUE", "192.168.0.10", "1.1.1.1", "00-1A-2B-3C-4D-5E", "VEN_10DE", "10DE 2786", "PCI bus 1" };
        check(secrets.All(s => !text.Contains(s, StringComparison.OrdinalIgnoreCase)), "TXT report never contains serial numbers, PC name, IP, MAC or PCI ids");
        check(!text.Contains("série", StringComparison.OrdinalIgnoreCase) || text.Contains("Números de série e identificadores"), "TXT report has no serial-number fields");
        check(!text.Contains("FP32") && !text.Contains("TFLOPS"), "TXT report stays short: theoretical GPU units are left out");
        check(ReportBuilder.IsIdentifier("Nº de série", "X") && ReportBuilder.IsIdentifier("SerialNumber", "X") && ReportBuilder.IsIdentifier("UUID", "x")
              && ReportBuilder.IsIdentifier("Qualquer", "3f2504e0-4f89-11d3-9a0c-0305e82c3301") && ReportBuilder.IsIdentifier("Endereço", "fe80::1c2b:3d4e:5f60:7a8b")
              && !ReportBuilder.IsIdentifier("Tipo", "DDR4") && !ReportBuilder.IsIdentifier("Chip", "AD104") && !ReportBuilder.IsIdentifier("Versão", "10.0.26100.1"),
            "Identifier filter catches serial-like keys and values but keeps ordinary readings");
        string json = ReportBuilder.Json(Sample()), html = ReportBuilder.Html(Sample());
        check(!json.Contains("sensores") && !json.Contains("benchmarks") && !html.Contains("Sensores") && !html.Contains("Benchmark"), "HTML and JSON no longer have benchmark or live-sensor sections");
        check(html.Contains("Otimização aplicada") && json.Contains("otimizacao_aplicada"), "HTML and JSON include the applied-optimisation section");

        // Indisponível
        check(text.Contains("Data: Indisponível") && text.Contains("Clock base/máx. declarado: Indisponível") && text.Contains("Desgaste: Indisponível") && text.Contains("Tipo: Indisponível"),
            "Missing readings show Indisponível, never a dash or zero");
        check(!lines.Any(l => l.TrimEnd().EndsWith(": —") || l.Contains("— MHz")), "TXT report never prints a dash as a reading");
        string empty = ReportBuilder.Text(new ReportData { Date = new DateTime(2026, 1, 5, 9, 0, 0) });
        string[] emptyLines = empty.Split("\r\n");
        check(new[] { "== SISTEMA ==", "== PROCESSADOR ==", "== MEMÓRIA ==", "== PLACA DE VÍDEO ==", "== ARMAZENAMENTO ==" }
                  .All(s => emptyLines[Array.IndexOf(emptyLines, s) + 1] == "Indisponível"),
            "Empty report marks every core section as Indisponível");
        check(!empty.Contains("== ENERGIA ==") && !empty.Contains("== REDE ==") && empty.Contains("Gerado em 5 Jan 2026, 09:00"), "Energy and network appear only when available");

        // Otimização aplicada
        check(text.Contains("== OTIMIZAÇÃO APLICADA ==\r\n" + ReportBuilder.NothingApplied), "Without entries the report says nothing was applied yet");
        var withEntries = ReportBuilder.Text(Sample(new()
        {
            new("Plano de energia", "Equilibrado", "Alto desempenho", new DateTime(2026, 11, 20, 10, 0, 0)),
            new("Game DVR", "Ligado", null, null),
            new("DNS", "192.168.0.1", "1.1.1.1", new DateTime(2026, 12, 10)),
        }));
        check(withEntries.Contains("- Plano de energia (20 Nov 2026)\r\n  Antes: Equilibrado\r\n  Depois: Alto desempenho") && withEntries.Contains("- Game DVR\r\n  Antes: Ligado\r\n  Depois: Indisponível")
              && !withEntries.Contains(ReportBuilder.NothingApplied), "Applied optimisations list title, before, after and short date");
        check(withEntries.Contains("- DNS (10 Dez 2026)\r\n  Antes: (omitido)\r\n  Depois: (omitido)"), "Network addresses inside optimisation entries are omitted");

        // Estável
        check(ReportBuilder.Text(Sample()) == text, "TXT report output is stable for the same input");
        check(ReportBuilder.ShortDate(new DateTime(2026, 12, 10)) == "10 Dez 2026" && ReportBuilder.ShortDate(new DateTime(2027, 1, 5)) == "5 Jan 2027", "Report dates use the short format");
    }
}
