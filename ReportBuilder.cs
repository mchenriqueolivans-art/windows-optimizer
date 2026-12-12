using System.Net;
using System.Text;
using System.Text.Json;

namespace ResetExplode;

public sealed record ReportNode(string Name, string? Value, List<ReportNode>? Children);
public sealed record ReportDisk(string Name, string Details, string Verdict, string Reasons, List<KeyValuePair<string, string>> Metrics);
public sealed record ReportGpu(string Name, string Subtitle, List<ReportNode> Sections);

/// <summary>Um ajuste aplicado pelo otimizador, com o valor de antes e o de depois. O diário de mudanças vai preencher isto.</summary>
public sealed record ReportOptimizationEntry(string Title, string? Before, string? After, DateTime? When);

/// <summary>Um achado do Diagnóstico. Severity: <see cref="ReportBuilder.Critical"/>, Warning, Ok, Unread ou Info.</summary>
public sealed record ReportFinding(string Title, string Detail, string Severity, string? HowTo);

/// <summary>Uma peça ou acessório recomendado (como aparece no fim do Diagnóstico).</summary>
public sealed record ReportPick(string Name, string Label, string Fit, string? Note, string? Gain);

/// <summary>"Peças recomendadas" do Diagnóstico: o veredito do gargalo e as listas.</summary>
public sealed record ReportParts(string Verdict, string Headline, string Detail, string? Footnote, string Cpu, string Gpu,
    List<ReportPick> CpuPicks, List<ReportPick> GpuPicks, List<ReportPick> Extras, string? CpuEmpty = null, string? GpuEmpty = null);

/// <summary>O número da etiqueta do PC (Service Tag na Dell), em destaque no topo: com ele o site do fabricante mostra as peças exatas.</summary>
public sealed record ReportSerial(string Label, string Value, string Where, string Use);

/// <summary>Tudo que entra no relatório exportado.</summary>
public sealed class ReportData
{
    public DateTime Date { get; init; } = DateTime.Now;
    public string Machine { get; init; } = Environment.MachineName;
    public string AppVersion { get; init; } = "";
    public string? LogoBase64 { get; init; }
    public List<ReportNode> System { get; init; } = new();
    public List<ReportGpu> Gpus { get; init; } = new();
    public List<ReportDisk> Disks { get; init; } = new();
    public List<ReportDisk> Power { get; init; } = new();
    public List<ReportDisk> Network { get; init; } = new();
    /// <summary>O que o otimizador aplicou. Vazio = nada aplicado ainda.</summary>
    public List<ReportOptimizationEntry> Optimizations { get; init; } = new();
    /// <summary>Nota do PC (0–100) e a faixa em texto, como no Dashboard. Nulo = diagnóstico ainda não lido.</summary>
    public int? HealthScore { get; init; }
    public string? HealthBand { get; init; }
    /// <summary>Achados do Diagnóstico (problemas e o que foi conferido).</summary>
    public List<ReportFinding> Findings { get; init; } = new();
    /// <summary>Peças recomendadas e acessórios. Nulo = não lido.</summary>
    public ReportParts? Parts { get; init; }
    /// <summary>Modelo do PC, telas e teclado/mouse (<see cref="Peripherals.ToNodes"/>).</summary>
    public List<ReportNode> Peripherals { get; init; } = new();
    /// <summary>Número da etiqueta do PC. É o único número de série que o relatório mostra (pedido do dono, 3 Dez 2026).</summary>
    public ReportSerial? Serial { get; init; }
}

/// <summary>
/// Gera o relatório em PDF (pelo HTML), TXT (texto simples para colar numa IA ou mandar ao suporte), HTML ou JSON.
/// Números de série e identificadores do hardware e da rede ficam de fora. Os textos passam pelo tradutor do app
/// (em português nada muda).
/// </summary>
public static class ReportBuilder
{
    /// <summary>Info = lido, mas só informa (ex.: gráficos do VALORANT): bolinha cinza, nunca o verde de "em ordem".</summary>
    public const string Critical = "CRÍTICO", Warning = "ATENÇÃO", Ok = "OK", Unread = "NÃO LIDO", Info = "INFO";

    private static string T(string? s) => Loc.T(s);

    public static ReportNode? ToNode(InfoNode n)
    {
        string h = n.Header ?? "";
        // privacidade: o relatório costuma ser enviado a terceiros
        if (h.Contains("série", StringComparison.OrdinalIgnoreCase) || h.Contains("serial", StringComparison.OrdinalIgnoreCase)) return null;
        var kids = n.Children.Select(ToNode).Where(k => k != null).Cast<ReportNode>().ToList();
        return new ReportNode(h, string.IsNullOrEmpty(n.Value) ? null : n.Value, kids.Count > 0 ? kids : null);
    }

    /// <summary>JSON sem nome do PC nem identificadores (MAC, IP, GUID, ids PCI), como o TXT (auditoria M5).</summary>
    public static string Json(ReportData data) => JsonForSanitized(Sanitize(data));

    private static string JsonForSanitized(ReportData d) => JsonSerializer.Serialize(JsonCampos.De(
        ("gerado_em", d.Date.ToString("s")),
        ("versao_do_programa", d.AppVersion),
        ("numero_da_etiqueta", d.Serial is null ? null : JsonCampos.De(("nome", d.Serial.Label), ("numero", d.Serial.Value), ("onde_fica", d.Serial.Where), ("para_que_serve", d.Serial.Use))),
        ("nota_do_pc", d.HealthScore),
        ("faixa_da_nota", d.HealthBand),
        ("diagnostico", d.Findings.Select(f => JsonCampos.De(("gravidade", f.Severity), ("titulo", f.Title), ("detalhe", f.Detail), ("como_resolver", f.HowTo)))),
        ("modelo_telas_teclado_mouse", d.Peripherals),
        ("sistema", d.System),
        ("placas_de_video", d.Gpus),
        ("discos", d.Disks.Select(x => JsonCampos.De(("Name", x.Name), ("Details", x.Details), ("saude", x.Verdict), ("Reasons", x.Reasons), ("metricas", x.Metrics.ToDictionary(m => m.Key, m => m.Value))))),
        ("energia", d.Power.Select(x => JsonCampos.De(("Name", x.Name), ("Details", x.Details), ("estado", x.Verdict), ("Reasons", x.Reasons), ("metricas", x.Metrics.ToDictionary(m => m.Key, m => m.Value))))),
        ("rede", d.Network.Select(x => JsonCampos.De(("Name", x.Name), ("Details", x.Details), ("estado", x.Verdict), ("Reasons", x.Reasons), ("metricas", x.Metrics.ToDictionary(m => m.Key, m => m.Value))))),
        ("pecas_recomendadas", d.Parts),
        ("otimizacao_aplicada", d.Optimizations.Select(o => JsonCampos.De(("ajuste", o.Title), ("antes", o.Before), ("depois", o.After), ("quando", o.When?.ToString("s")))))
    ), new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    // Só os caracteres especiais do HTML (o WebUtility também trocava "ç"/"ã" por códigos numéricos).
    private static string E(string? s) => (s ?? "").Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&#39;");

    private const string Omitted = "(omitido)";

    /// <summary>
    /// Cópia dos dados sem o nome do PC e sem nada que <see cref="IsIdentifier"/> reconheça (MAC, IP, GUID, ids PCI,
    /// série): a mesma regra do TXT vale para o HTML, o PDF e o JSON (auditoria M5).
    /// </summary>
    public static ReportData Sanitize(ReportData d) => new()
    {
        Date = d.Date,
        Machine = "",
        AppVersion = d.AppVersion,
        LogoBase64 = d.LogoBase64,
        System = CleanNodes(d.System),
        Gpus = (d.Gpus ?? new()).Where(g => g != null)
            .Select(g => new ReportGpu(g.Name ?? "", IsIdentifier(null, g.Subtitle) ? "" : g.Subtitle ?? "", CleanNodes(g.Sections))).ToList(),
        Disks = CleanCards(d.Disks),
        Power = CleanCards(d.Power),
        Network = CleanCards(d.Network),
        Optimizations = (d.Optimizations ?? new()).Where(o => o != null).Select(o => o with
        {
            Before = IsIdentifier(null, o.Before) ? Omitted : o.Before,
            After = IsIdentifier(null, o.After) ? Omitted : o.After,
        }).ToList(),
        HealthScore = d.HealthScore,
        HealthBand = d.HealthBand,
        Findings = (d.Findings ?? new()).Where(f => f != null && !string.IsNullOrWhiteSpace(f.Title))
            .Select(f => f with { Detail = IsIdentifier(null, f.Detail) ? "" : f.Detail ?? "" }).ToList(),
        Parts = d.Parts,
        Peripherals = CleanNodes(d.Peripherals),
        // Passa de propósito: o número da etiqueta é o que acha a peça certa no site do fabricante.
        Serial = d.Serial,
    };

    private static string PrivacyNote(ReportData d, bool full) => d.Serial is null
        ? T(full ? "Números de série e identificadores do hardware e da rede (nome do PC, MAC, IP, GUID) foram omitidos."
                 : "Números de série e identificadores do hardware e da rede foram omitidos.")
        : T(full ? "Fora o número da etiqueta do PC, números de série e identificadores do hardware e da rede (nome do PC, MAC, IP, GUID) foram omitidos."
                 : "Fora o número da etiqueta do PC, números de série e identificadores do hardware e da rede foram omitidos.");

    private static List<ReportNode> CleanNodes(List<ReportNode>? nodes)
    {
        var result = new List<ReportNode>();
        foreach (var node in nodes ?? new List<ReportNode>())
        {
            if (node is null || IsIdentifier(node.Name, node.Value)) continue;
            var children = node.Children is null ? null : CleanNodes(node.Children);
            if (node.Children is { Count: > 0 } && children!.Count == 0 && string.IsNullOrEmpty(node.Value)) continue;
            result.Add(node with { Children = children is { Count: > 0 } ? children : null });
        }
        return result;
    }

    private static List<ReportDisk> CleanCards(List<ReportDisk>? cards) =>
        (cards ?? new()).Where(card => card != null).Select(card => card with
        {
            Name = IsIdentifier(null, card.Name) ? Omitted : card.Name,
            Details = IsIdentifier(null, card.Details) ? "" : card.Details ?? "",
            Reasons = IsIdentifier(null, card.Reasons) ? "" : card.Reasons ?? "",
            Metrics = (card.Metrics ?? new()).Where(m => !string.IsNullOrWhiteSpace(m.Key) && !IsIdentifier(m.Key, m.Value)).ToList(),
        }).ToList();

    // ================= HTML (também vira o PDF) =================

    private static ReportNode? Find(List<ReportNode>? roots, string name) =>
        roots?.FirstOrDefault(n => string.Equals(n.Name, name, StringComparison.OrdinalIgnoreCase));

    private static string? Leaf(ReportNode? n, string name) =>
        n?.Children?.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase))?.Value;

    /// <summary>Relatório bonito para ler ou imprimir (o PDF é ele impresso). Sem nome do PC nem identificadores (auditoria M5).</summary>
    public static string Html(ReportData data)
    {
        var d = Sanitize(data);
        var sb = new StringBuilder(96 * 1024);
        string lang = Loc.Info(Loc.Current).Culture;
        sb.Append($"<!doctype html><html lang=\"{lang}\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">");
        sb.Append($"<title>HIDRA Optimizer · {E(T("Relatório do PC"))}</title><style>{Css}</style></head><body><div class=\"wrap\">");

        // Cabeçalho
        sb.Append("<header class=\"top\">");
        if (!string.IsNullOrEmpty(d.LogoBase64)) sb.Append($"<img class=\"logo\" alt=\"\" src=\"data:image/png;base64,{d.LogoBase64}\">");
        sb.Append($"<div class=\"brand\"><div class=\"eyebrow\">HIDRA Optimizer</div><h1>{E(T("Relatório do PC"))}</h1>");
        sb.Append($"<p class=\"sub\">{E(T("Gerado em"))} {E(ShortDate(d.Date))}, {d.Date:HH:mm}");
        if (d.AppVersion.Length > 0) sb.Append($" · v{E(d.AppVersion)}");
        sb.Append("</p></div></header>");

        // Número da etiqueta em destaque (pedido do dono): é ele que acha a peça exata no site do fabricante.
        if (d.Serial is { } serial)
            sb.Append($"<div class=\"serial\"><div class=\"sl\">{E(T(serial.Label))}</div><div class=\"sv\">{E(serial.Value)}</div>" +
                      $"<div class=\"sh\"><b>{E(T(serial.Where))}</b> {E(T(serial.Use))}</div></div>");

        // Resumo
        var pc = Find(d.Peripherals, "Modelo do PC");
        var screens = Find(d.Peripherals, "Telas e monitores");
        var cpuRoot = Find(d.System, "Processador");
        var ram = Find(d.System, "Memória RAM");
        var tiles = new List<(string Label, string Value, string? Sub)>();
        if (d.HealthScore is int score) tiles.Add((T("Nota do PC"), $"{score}<small>/100</small>", d.HealthBand));
        string? pcName = Leaf(pc, "Nome comercial") ?? Leaf(pc, "Modelo");
        if (pcName is not null) tiles.Add((T(Leaf(pc, "Tipo") ?? "Modelo do PC"), E(pcName), Leaf(pc, "Fabricante")));
        if (cpuRoot?.Children?.FirstOrDefault() is { } cpu) tiles.Add((T("Processador"), E(cpu.Name), null));
        if (d.Gpus.FirstOrDefault() is { } g0) tiles.Add((T("Placa de vídeo"), E(g0.Name), d.Gpus.Count > 1 ? $"+{d.Gpus.Count - 1}" : null));
        if (Leaf(ram, "Total instalado") is { } ramTotal) tiles.Add((T("Memória RAM"), E(ramTotal), null));
        if (screens?.Children?.FirstOrDefault() is { } scr)
            tiles.Add((T(scr.Name), E(Leaf(scr, "Código do painel") ?? Leaf(scr, "Modelo") ?? Leaf(scr, "Resolução nativa") ?? ""), Leaf(scr, "Tamanho")));
        if (tiles.Count > 0)
        {
            sb.Append("<div class=\"tiles\">");
            foreach (var (label, value, sub) in tiles)
                sb.Append($"<div class=\"tile\"><div class=\"tl\">{E(label)}</div><div class=\"tv\">{value}</div>{(sub is null ? "" : $"<div class=\"ts\">{E(T(sub))}</div>")}</div>");
            sb.Append("</div>");
        }
        sb.Append($"<p class=\"note\">{E(PrivacyNote(d, true))}</p>");

        // Diagnóstico
        // Pedido do dono (3 Dez 2026): os cartões de problema com "Como resolver" não vão para o PDF/HTML;
        // ficam no app (Diagnóstico) e no texto para IA. Aqui sai só o que foi conferido.
        var good = d.Findings.Where(f => f.Severity is Ok or Unread or Info).ToList();
        if (good.Count > 0)
        {
            sb.Append($"<section><h2>{E(T("Diagnóstico"))}</h2>");
            sb.Append($"<h3 class=\"h3\">{E(T("Conferido neste PC"))}</h3><div class=\"card\"><table>");
            foreach (var f in good)
                sb.Append($"<tr><td class=\"k\"><span class=\"dot {(f.Severity == Ok ? "ok" : "na")}\"></span>{E(T(f.Title))}</td><td>{E(T(f.Detail))}</td></tr>");
            sb.Append("</table></div>");
            sb.Append("</section>");
        }

        // Modelo, telas, teclado e mouse
        NodeSection(sb, pc);
        // Todas as seções do Sistema, menos as que têm lugar próprio mais abaixo (vídeo e armazenamento).
        foreach (var root in d.System.Where(n => n.Name is not ("Placa de vídeo" or "Armazenamento")))
            NodeSection(sb, root);

        foreach (var g in d.Gpus)
        {
            sb.Append($"<section><h2>{E(T("Placa de vídeo"))} · {E(g.Name)}</h2>");
            // "keep": o subtítulo não fica sozinho no fim da página, longe do primeiro cartão.
            if (g.Subtitle.Length > 0) sb.Append($"<p class=\"muted keep\">{E(T(g.Subtitle))}</p>");
            foreach (var s in g.Sections.Where(s => s.Children is { Count: > 0 })) { sb.Append($"<div class=\"card\"><h3>{E(T(s.Name))}</h3>"); Tree(sb, s.Children, 0); sb.Append("</div>"); }
            sb.Append("</section>");
        }
        if (d.Gpus.Count == 0) NodeSection(sb, Find(d.System, "Placa de vídeo"));

        NodeSection(sb, screens);
        NodeSection(sb, Find(d.Peripherals, "Teclado e mouse"));
        NodeSection(sb, Find(d.System, "Armazenamento"));
        Section(sb, "Saúde dos discos", d.Disks);
        Section(sb, "Bateria e energia", d.Power);
        Section(sb, "Teste de rede", d.Network);

        if (d.Parts is { } parts) PartsHtml(sb, parts);

        sb.Append($"<section><h2>{E(T("Otimização aplicada"))}</h2><div class=\"card\">");
        if (d.Optimizations.Count == 0) sb.Append($"<p class=\"muted\">{E(T(NothingApplied))}</p>");
        else
        {
            sb.Append($"<table><tr><th>{E(T("Ajuste"))}</th><th>{E(T("Antes"))}</th><th>{E(T("Depois"))}</th><th>{E(T("Quando"))}</th></tr>");
            foreach (var o in d.Optimizations)
                sb.Append($"<tr><td>{E(T(o.Title))}</td><td>{E(T(OrUnavailable(o.Before)))}</td><td>{E(T(OrUnavailable(o.After)))}</td><td class=\"muted\">{E(o.When is { } w ? ShortDate(w) : T(Unavailable))}</td></tr>");
            sb.Append("</table>");
        }
        sb.Append("</div></section>");

        sb.Append($"<footer>{E(T("Gerado pelo HIDRA Optimizer. Dados lidos do Windows e do driver da placa de vídeo; podem variar conforme o hardware."))}</footer>");
        sb.Append("</div></body></html>");
        return sb.ToString();
    }

    /// <summary>Uma seção com o título do nó e um cartão por filho com filhos (ou uma tabela das folhas).</summary>
    private static void NodeSection(StringBuilder sb, ReportNode? root)
    {
        if (root?.Children is not { Count: > 0 } kids) return;
        sb.Append($"<section><h2>{E(T(root.Name))}</h2>");
        // Na ordem dos dados: linhas soltas seguidas viram um cartão; cada grupo vira o seu.
        var leaves = new List<ReportNode>();
        void Flush()
        {
            if (leaves.Count == 0) return;
            sb.Append("<div class=\"card\">"); Tree(sb, leaves, 0); sb.Append("</div>");
            leaves = new List<ReportNode>();
        }
        foreach (var k in kids)
        {
            if (k.Children is null) { leaves.Add(k); continue; }
            Flush();
            sb.Append($"<div class=\"card\"><h3>{E(T(k.Name))}{(k.Value != null ? " · " + E(T(k.Value)) : "")}</h3>");
            Tree(sb, k.Children, 0);
            sb.Append("</div>");
        }
        Flush();
        sb.Append("</section>");
    }

    private static void PartsHtml(StringBuilder sb, ReportParts p)
    {
        sb.Append($"<section><h2>{E(T("Peças recomendadas"))}</h2><div class=\"card\">");
        sb.Append($"<div class=\"row\"><b>{E(T(p.Headline))}</b><span class=\"badge info\">{E(T(p.Verdict))}</span></div>");
        if (p.Detail.Length > 0) sb.Append($"<p>{E(T(p.Detail))}</p>");
        sb.Append($"<table><tr><td class=\"k\">{E(T("Processador"))}</td><td>{E(p.Cpu)}</td></tr><tr><td class=\"k\">{E(T("Placa de vídeo"))}</td><td>{E(p.Gpu)}</td></tr></table>");
        if (!string.IsNullOrWhiteSpace(p.Footnote)) sb.Append($"<p class=\"muted small\">{E(T(p.Footnote))}</p>");
        sb.Append("</div>");
        void Picks(string title, List<ReportPick> picks, string? empty)
        {
            if (picks.Count == 0 && string.IsNullOrWhiteSpace(empty)) return;
            sb.Append($"<h3 class=\"h3\">{E(T(title))}</h3><div class=\"card\">");
            if (picks.Count == 0) sb.Append($"<p class=\"muted\">{E(T(empty))}</p>");
            else
            {
                sb.Append("<table>");
                foreach (var x in picks)
                {
                    sb.Append($"<tr><td class=\"k\"><b>{E(T(x.Name))}</b><br><span class=\"badge info sm\">{E(T(x.Label))}</span></td><td>{E(T(x.Fit))}");
                    if (!string.IsNullOrWhiteSpace(x.Note)) sb.Append($"<br><span class=\"muted\">{E(T(x.Note))}</span>");
                    if (!string.IsNullOrWhiteSpace(x.Gain)) sb.Append($"<br><b class=\"gain\">{E(T(x.Gain))}</b>");
                    sb.Append("</td></tr>");
                }
                sb.Append("</table>");
            }
            sb.Append("</div>");
        }
        Picks("Processadores sugeridos", p.CpuPicks, p.CpuEmpty);
        Picks("Placas de vídeo sugeridas", p.GpuPicks, p.GpuEmpty);
        Picks("Acessórios e upgrades recomendados", p.Extras, null);
        sb.Append("</section>");
    }

    private static void Section(StringBuilder sb, string title, List<ReportDisk> items)
    {
        if (items.Count == 0) return;
        sb.Append($"<section><h2>{E(T(title))}</h2>");
        foreach (var disk in items)
        {
            string cls = disk.Verdict switch { "SAUDÁVEL" or "ESTÁVEL" or "EM USO" => "ok", "SEM DADOS" => "na", _ => "warn" };
            sb.Append($"<div class=\"card\"><div class=\"row\"><b>{E(T(disk.Name))}</b><span class=\"badge {cls}\">{E(T(disk.Verdict))}</span></div>");
            if (disk.Details.Length > 0) sb.Append($"<p class=\"muted\">{E(T(disk.Details))}</p>");
            if (disk.Reasons.Length > 0) sb.Append($"<p>{E(T(disk.Reasons))}</p>");
            if (disk.Metrics.Count > 0)
            {
                sb.Append("<table>");
                foreach (var m in disk.Metrics) sb.Append($"<tr><td class=\"k\">{E(T(m.Key))}</td><td>{E(T(m.Value))}</td></tr>");
                sb.Append("</table>");
            }
            sb.Append("</div>");
        }
        sb.Append("</section>");
    }

    private static void Tree(StringBuilder sb, List<ReportNode>? nodes, int depth)
    {
        if (nodes == null || nodes.Count == 0) return;
        sb.Append(depth == 0 ? "<table>" : "<table class=\"nested\">");
        foreach (var n in nodes)
        {
            if (n.Children != null)
            {
                sb.Append($"<tr><td colspan=\"2\" class=\"grp\">{E(T(n.Name))}{(n.Value != null ? " · " + E(T(n.Value)) : "")}</td></tr><tr><td colspan=\"2\" class=\"inner\">");
                Tree(sb, n.Children, depth + 1);
                sb.Append("</td></tr>");
            }
            else sb.Append($"<tr><td class=\"k\">{E(T(n.Name))}</td><td>{E(T(OrUnavailable(n.Value)))}</td></tr>");
        }
        sb.Append("</table>");
    }

    // ================= TXT =================

    public const string Unavailable = "Indisponível";
    public const string NothingApplied = "Nenhuma otimização aplicada ainda.";

    private static readonly string[] MonthAbbrev = { "Jan", "Fev", "Mar", "Abr", "Mai", "Jun", "Jul", "Ago", "Set", "Out", "Nov", "Dez" };

    /// <summary>Data curta do produto: "22 Nov 2026".</summary>
    public static string ShortDate(DateTime d) => $"{d.Day} {MonthAbbrev[d.Month - 1]} {d.Year}";

    private static string OrUnavailable(string? value) => IsMissing(value) ? Unavailable : value!.Trim();

    /// <summary>Leitura ausente: vazio, travessão, "Sem dados", "N/A" ou um número que não veio (ex.: "— MHz").</summary>
    public static bool IsMissing(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return true;
        string v = value.Trim();
        return v.StartsWith('—') || v == "-" || v.Equals("Sem dados", StringComparison.OrdinalIgnoreCase) || v.Equals("N/A", StringComparison.OrdinalIgnoreCase)
            || v.Equals(Unavailable, StringComparison.OrdinalIgnoreCase) || v.Equals("Indisponivel", StringComparison.OrdinalIgnoreCase);
    }

    private static readonly string[] IdentifierWords = { "pnp", "mac", "ip", "ipv4", "ipv6", "sid", "imei" };
    private static readonly string[] IdentifierPhrases =
    {
        "série", "serie", "serial", "uuid", "guid", "hwid", "device id", "deviceid", "id do dispositivo", "instance", "instância", "endereço físico", "endereco fisico", "nome do computador", "computador",
        "localização", "localizacao", "product key", "chave do produto", "gateway", "id da placa", "número de identificação",
    };
    private static readonly System.Text.RegularExpressions.Regex HardwareIdValue = new(
        @"([0-9A-Fa-f]{2}[:-]){5}[0-9A-Fa-f]{2}" +                                    // MAC
        @"|[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}" + // GUID/UUID
        @"|(VEN|DEV|SUBSYS|REV)_[0-9A-Fa-f]{2,8}",                                     // ids PCI
        System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    private static readonly System.Text.RegularExpressions.Regex NetworkAddressValue = new(
        @"(?<![\d.])\d{1,3}(\.\d{1,3}){3}(?![\d.])" +                                  // IPv4
        @"|(?<![\w:])[0-9A-Fa-f]{1,4}(:[0-9A-Fa-f]{0,4}){3,7}(?![\w:])",              // IPv6
        System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    private static readonly string[] VersionWords = { "versão", "versao", "version", "driver", "build", "firmware", "bios", "vbios" };

    /// <summary>Chave ou valor que identifica a máquina, a peça ou a rede (número de série, MAC, IP, GUID, ids PCI, nome do PC).</summary>
    public static bool IsIdentifier(string? key, string? value)
    {
        string k = (key ?? "").Trim().ToLowerInvariant();
        var words = System.Text.RegularExpressions.Regex.Split(k, @"[^\p{L}\p{Nd}]+").Where(w => w.Length > 0).ToList();
        if (words.Any(w => IdentifierWords.Contains(w))) return true;
        if (IdentifierPhrases.Any(p => k.Contains(p, StringComparison.Ordinal))) return true;
        if (string.IsNullOrEmpty(value)) return false;
        if (HardwareIdValue.IsMatch(value)) return true;
        // "31.0.101.5592" é versão de driver, não endereço: nas chaves de versão o teste de IP não vale.
        return !words.Any(w => VersionWords.Contains(w)) && NetworkAddressValue.IsMatch(value);
    }

    private static readonly string[] SkippedGpuSections = { "UNIDADES DE PROCESSAMENTO", "TECNOLOGIAS" };

    /// <summary>
    /// Texto simples, em seções, para colar numa IA ou mandar ao suporte. Sem números de série nem identificadores
    /// do hardware ou da rede. Leitura ausente aparece como "Indisponível". Mesma entrada, mesmo texto.
    /// </summary>
    public static string Text(ReportData d)
    {
        var sb = new StringBuilder(24 * 1024);
        void Line(string s = "") => sb.Append(s).Append("\r\n");
        void Header(string title) { Line(); Line("== " + T(title) + " =="); }

        Line("HIDRA Optimizer · " + T("RELATÓRIO DO PC"));
        Line($"{T("Gerado em")} {ShortDate(d.Date)}, {d.Date:HH:mm}" + (string.IsNullOrWhiteSpace(d.AppVersion) ? "" : $" · HIDRA Optimizer v{d.AppVersion.Trim()}"));
        if (d.Serial is { } serial)
        {
            Line();
            Line($"{T(serial.Label)}: {serial.Value}");
            Line($"{T(serial.Where)} {T(serial.Use)}");
        }
        Line(PrivacyNote(d, false));

        // Diagnóstico (a nota e o que precisa de atenção vêm primeiro: é o que a IA ou o técnico mais precisa)
        var findings = (d.Findings ?? new()).Where(f => f != null && !string.IsNullOrWhiteSpace(f.Title)).ToList();
        if (d.HealthScore is not null || findings.Count > 0)
        {
            Header("DIAGNÓSTICO");
            if (d.HealthScore is int score)
                Line($"{T("Nota do PC")}: {score}/100" + (string.IsNullOrWhiteSpace(d.HealthBand) ? "" : $" ({T(d.HealthBand)})"));
            var problems = findings.Where(f => f.Severity is Critical or Warning).ToList();
            Line(problems.Count == 0 ? T("Nenhum problema encontrado.") : T("Problemas encontrados") + ":");
            foreach (var f in problems)
            {
                Line($"- [{T(f.Severity)}] {T(f.Title)}");
                if (!IsIdentifier(null, f.Detail) && !string.IsNullOrWhiteSpace(f.Detail)) Line("  " + T(f.Detail));
                if (!string.IsNullOrWhiteSpace(f.HowTo)) Line($"  {T("Como resolver")}: {T(f.HowTo)}");
            }
            var good = findings.Where(f => f.Severity is Ok or Unread or Info).ToList();
            if (good.Count > 0)
            {
                Line(T("Conferido neste PC") + ":");
                foreach (var f in good) Line($"- {T(f.Title)}: {T(f.Detail)}");
            }
        }

        var roots = d.System ?? new List<ReportNode>();
        var extra = d.Peripherals ?? new List<ReportNode>();
        ReportNode? Root(string name) => Find(roots, name);
        void Roots(params string[] names)
        {
            int written = 0;
            foreach (var name in names)
                if (Root(name) is { } node) written += Node(sb, node, 0, names.Length > 1);
            if (written == 0) Line(T(Unavailable));
        }
        void Optional(string rootName, string title)
        {
            if (Find(extra, rootName) is not { } node) return;
            var inner = new StringBuilder();
            if (Node(inner, node, 0, false) == 0) return;
            Header(title);
            sb.Append(inner);
        }

        Optional("Modelo do PC", "MODELO DO PC");
        Header("SISTEMA");
        Roots("Sistema operacional", "Placa-mãe e BIOS");
        Header("PROCESSADOR");
        Roots("Processador");
        Header("MEMÓRIA");
        Roots("Memória RAM");

        Header("PLACA DE VÍDEO");
        var gpus = (d.Gpus ?? new List<ReportGpu>()).Where(g => g != null).ToList();
        if (gpus.Count == 0) Roots("Placa de vídeo");
        else
        {
            foreach (var g in gpus)
            {
                Line(string.IsNullOrWhiteSpace(g.Name) ? T(Unavailable) : g.Name.Trim());
                int written = 0;
                foreach (var s in g.Sections ?? new List<ReportNode>())
                {
                    if (SkippedGpuSections.Contains(s.Name.Trim(), StringComparer.OrdinalIgnoreCase)) continue;
                    written += Node(sb, s, 1, true);
                }
                if (written == 0) Line("  " + T(Unavailable));
            }
        }

        Optional("Telas e monitores", "TELAS E MONITORES");
        Optional("Teclado e mouse", "TECLADO E MOUSE");

        Header("ARMAZENAMENTO");
        int storage = Root("Armazenamento") is { } disksNode ? Node(sb, disksNode, 0, false) : 0;
        foreach (var disk in d.Disks ?? new List<ReportDisk>()) storage += Card(sb, disk, T("Saúde"));
        if (storage == 0) Line(T(Unavailable));

        if (d.Power is { Count: > 0 })
        {
            Header("ENERGIA");
            int n = 0;
            foreach (var p in d.Power) n += Card(sb, p, null);
            if (n == 0) Line(T(Unavailable));
        }
        if (d.Network is { Count: > 0 })
        {
            Header("REDE");
            int n = 0;
            foreach (var p in d.Network) n += Card(sb, p, null);
            if (n == 0) Line(T(Unavailable));
        }

        if (d.Parts is { } parts)
        {
            Header("PEÇAS RECOMENDADAS");
            Line($"{T(parts.Verdict)}: {T(parts.Headline)}");
            if (!string.IsNullOrWhiteSpace(parts.Detail)) Line(T(parts.Detail));
            Line($"{T("Processador")}: {OrUnavailable(parts.Cpu)} · {T("Placa de vídeo")}: {OrUnavailable(parts.Gpu)}");
            void Picks(string title, List<ReportPick> picks, string? empty)
            {
                if (picks.Count == 0 && string.IsNullOrWhiteSpace(empty)) return;
                Line(T(title) + ":");
                if (picks.Count == 0) Line("  " + T(empty));
                foreach (var x in picks)
                {
                    Line($"- {T(x.Name)} ({T(x.Label)})" + (string.IsNullOrWhiteSpace(x.Gain) ? "" : $" · {T(x.Gain)}"));
                    Line("  " + T(x.Fit));
                    if (!string.IsNullOrWhiteSpace(x.Note)) Line("  " + T(x.Note));
                }
            }
            Picks("Processadores sugeridos", parts.CpuPicks, parts.CpuEmpty);
            Picks("Placas de vídeo sugeridas", parts.GpuPicks, parts.GpuEmpty);
            Picks("Acessórios e upgrades recomendados", parts.Extras, null);
            if (!string.IsNullOrWhiteSpace(parts.Footnote)) Line(T(parts.Footnote));
        }

        Header("OTIMIZAÇÃO APLICADA");
        var opts = (d.Optimizations ?? new List<ReportOptimizationEntry>()).Where(o => o != null && !string.IsNullOrWhiteSpace(o.Title)).ToList();
        if (opts.Count == 0) Line(T(NothingApplied));
        foreach (var o in opts)
        {
            Line("- " + T(o.Title.Trim()) + (o.When is { } w ? $" ({ShortDate(w)})" : ""));
            Line($"  {T("Antes")}: " + (IsIdentifier(null, o.Before) ? T(Omitted) : T(OrUnavailable(o.Before))));
            Line($"  {T("Depois")}: " + (IsIdentifier(null, o.After) ? T(Omitted) : T(OrUnavailable(o.After))));
        }

        Line();
        Line(T("Gerado pelo HIDRA Optimizer com dados lidos do Windows e do driver da placa de vídeo."));
        return sb.ToString();
    }

    /// <summary>Escreve um nó (sem o próprio título quando <paramref name="withTitle"/> é falso). Devolve quantas linhas de dado escreveu.</summary>
    private static int Node(StringBuilder sb, ReportNode node, int depth, bool withTitle)
    {
        if (IsIdentifier(node.Name, node.Value)) return 0;
        string pad = new(' ', depth * 2);
        if (node.Children is { Count: > 0 })
        {
            var inner = new StringBuilder();
            int count = 0;
            foreach (var c in node.Children) count += Node(inner, c, withTitle ? depth + 1 : depth, true);
            if (count == 0) return 0;
            if (withTitle) sb.Append(pad).Append(T(node.Name.Trim())).Append(IsMissing(node.Value) ? "" : ": " + T(node.Value!.Trim())).Append("\r\n");
            sb.Append(inner);
            return count;
        }
        if (string.IsNullOrWhiteSpace(node.Name)) return 0;
        sb.Append(pad).Append(T(node.Name.Trim())).Append(": ").Append(T(OrUnavailable(node.Value))).Append("\r\n");
        return 1;
    }

    private static int Card(StringBuilder sb, ReportDisk card, string? label)
    {
        if (card == null) return 0;
        string title = string.IsNullOrWhiteSpace(card.Name) ? T(Unavailable) : T(card.Name.Trim());
        string verdict = IsMissing(card.Verdict) ? T(Unavailable) : T(card.Verdict.Trim());
        sb.Append(label != null ? $"{label} · {title}: {verdict}" : $"{title}: {verdict}").Append("\r\n");
        if (!IsMissing(card.Details) && !IsIdentifier(null, card.Details)) sb.Append("  ").Append(T(card.Details.Trim())).Append("\r\n");
        if (!IsMissing(card.Reasons) && !IsIdentifier(null, card.Reasons)) sb.Append("  ").Append(T(card.Reasons.Trim())).Append("\r\n");
        foreach (var m in card.Metrics ?? new List<KeyValuePair<string, string>>())
        {
            if (string.IsNullOrWhiteSpace(m.Key) || IsIdentifier(m.Key, m.Value)) continue;
            sb.Append("  ").Append(T(m.Key.Trim())).Append(": ").Append(T(OrUnavailable(m.Value))).Append("\r\n");
        }
        return 1;
    }

    // Visual Hermes (branco e azul). Feito para A4: cartões não quebram no meio da página.
    private const string Css = @"
:root{--ink:#0F1B33;--muted:#5B6B85;--faint:#8A97AD;--line:#E3E9F3;--card:#FFFFFF;--bg:#F4F7FC;--blue:#2563EB;--blue2:#1D4ED8;--wash:#EAF1FF;
--ok:#15803D;--okw:#E8F8EE;--warn:#B45309;--warnw:#FEF5E1;--crit:#B91C1C;--critw:#FDECEC}
*{box-sizing:border-box;-webkit-print-color-adjust:exact;print-color-adjust:exact}
body{margin:0;background:var(--bg);color:var(--ink);font:13px/1.5 'Segoe UI',system-ui,sans-serif}
.wrap{max-width:900px;margin:0 auto;padding:28px 22px 48px}
header.top{display:flex;gap:16px;align-items:center;padding:18px 20px;border-radius:14px;color:#fff;
background:linear-gradient(120deg,#0B2A6F 0%,#1D4ED8 55%,#3B82F6 100%)}
.logo{width:48px;height:48px;border-radius:12px;background:#fff;padding:4px}
.eyebrow{font-size:11px;letter-spacing:1.6px;text-transform:uppercase;opacity:.85}
h1{margin:0;font-size:24px;letter-spacing:.2px}.top .sub{margin:2px 0 0;opacity:.9}
h2{margin:26px 0 10px;font-size:16px;color:var(--blue2);border-bottom:2px solid var(--wash);padding-bottom:5px;break-after:avoid}
h3{margin:0 0 8px;font-size:13.5px}.h3{margin:14px 0 8px;font-size:13px;color:var(--muted);text-transform:uppercase;letter-spacing:.8px}
.tiles{display:grid;grid-template-columns:repeat(3,1fr);gap:10px;margin:14px 0 6px}
.tile{background:var(--card);border:1px solid var(--line);border-radius:12px;padding:10px 13px;break-inside:avoid}
.tl{font-size:10.5px;letter-spacing:.8px;text-transform:uppercase;color:var(--faint)}
.tv{font-size:15px;font-weight:600;margin-top:2px;word-break:break-word}.tv small{font-size:11px;color:var(--faint);font-weight:400}
.ts{font-size:11.5px;color:var(--muted)}
.serial{display:grid;grid-template-columns:auto 1fr;column-gap:18px;row-gap:2px;align-items:center;margin:14px 0 0;padding:14px 18px;border:2px solid var(--blue2);border-radius:14px;background:var(--wash);break-inside:avoid}
.serial .sl{font-size:11px;letter-spacing:1.4px;text-transform:uppercase;color:var(--blue2);font-weight:700;grid-column:1}
.serial .sv{font-size:28px;font-weight:800;letter-spacing:3px;font-family:Consolas,'Courier New',monospace;color:var(--ink);grid-column:1}
.serial .sh{grid-column:2;grid-row:1/span 2;font-size:12.5px;color:var(--muted);border-left:1px solid var(--line);padding-left:18px}.serial .sh b{color:var(--ink);display:block;margin-bottom:2px}
.muted{color:var(--muted)}.keep{break-after:avoid}.small{font-size:11.5px}.note{color:var(--faint);font-size:11px;margin:6px 0 0}
.card{background:var(--card);border:1px solid var(--line);border-radius:12px;padding:12px 15px;margin:0 0 10px;break-inside:avoid}
.card p{margin:6px 0 0}.okcard{background:var(--okw);border-color:#BDE5CB;color:var(--ok)}
.find.crit{border-left:4px solid var(--crit)}.find.warn{border-left:4px solid var(--warn)}.how{color:var(--muted)}
.row{display:flex;justify-content:space-between;gap:12px;align-items:center}
.badge{font-size:10.5px;font-weight:700;letter-spacing:.6px;padding:3px 9px;border-radius:999px;white-space:nowrap}
.badge.ok{background:var(--okw);color:var(--ok)}.badge.warn{background:var(--warnw);color:var(--warn)}.badge.crit{background:var(--critw);color:var(--crit)}
.badge.na{background:#EEF1F6;color:var(--muted)}.badge.info{background:var(--wash);color:var(--blue2)}.badge.sm{font-size:9.5px;padding:2px 7px}
.dot{display:inline-block;width:8px;height:8px;border-radius:50%;margin-right:7px;vertical-align:1px}.dot.ok{background:#22C55E}.dot.na{background:#A3B0C4}
.gain{color:var(--ok)}
table{width:100%;border-collapse:collapse}td,th{padding:5px 8px;border-bottom:1px solid var(--line);vertical-align:top;text-align:left}
tr:last-child>td{border-bottom:0}th{color:var(--muted);font-weight:600;font-size:11.5px}
.k{color:var(--muted);width:36%}.grp{font-weight:600;padding-top:10px;color:var(--ink)}.inner{padding:0 0 0 14px;border-bottom:0}.nested td{font-size:12.5px}
footer{margin-top:18px;break-before:avoid;color:var(--faint);font-size:11px;text-align:center}
@page{size:A4;margin:12mm 11mm 13mm}
@media print{body{background:#fff}.wrap{padding:0;max-width:none}section{break-inside:auto}}
";
}
