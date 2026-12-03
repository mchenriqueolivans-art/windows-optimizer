using System.Net;
using System.Text;
using System.Text.Json;

namespace ResetExplode;

public sealed record ReportNode(string Name, string? Value, List<ReportNode>? Children);
public sealed record ReportDisk(string Name, string Details, string Verdict, string Reasons, List<KeyValuePair<string, string>> Metrics);
public sealed record ReportGpu(string Name, string Subtitle, List<ReportNode> Sections);

/// <summary>Um ajuste aplicado pelo otimizador, com o valor de antes e o de depois. O diário de mudanças vai preencher isto.</summary>
public sealed record ReportOptimizationEntry(string Title, string? Before, string? After, DateTime? When);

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
}

/// <summary>
/// Gera o relatório em TXT (padrão: texto simples para colar numa IA ou mandar ao suporte), HTML (arquivo único) ou JSON.
/// Números de série ficam de fora; no TXT, também os demais identificadores do hardware e da rede.
/// </summary>
public static class ReportBuilder
{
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

    private static string JsonForSanitized(ReportData d) => JsonSerializer.Serialize(new
    {
        gerado_em = d.Date.ToString("s"),
        versao_do_programa = d.AppVersion,
        sistema = d.System,
        placas_de_video = d.Gpus,
        discos = d.Disks.Select(x => new
        {
            x.Name, x.Details, saude = x.Verdict, x.Reasons,
            metricas = x.Metrics.ToDictionary(m => m.Key, m => m.Value)
        }),
        energia = d.Power.Select(x => new { x.Name, x.Details, estado = x.Verdict, x.Reasons, metricas = x.Metrics.ToDictionary(m => m.Key, m => m.Value) }),
        rede = d.Network.Select(x => new { x.Name, x.Details, estado = x.Verdict, x.Reasons, metricas = x.Metrics.ToDictionary(m => m.Key, m => m.Value) }),
        otimizacao_aplicada = d.Optimizations.Select(o => new { ajuste = o.Title, antes = o.Before, depois = o.After, quando = o.When?.ToString("s") }),
    },new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    private static void Section(StringBuilder sb, string title, List<ReportDisk> items)
    {
        if (items.Count == 0) return;
        sb.Append($"<section><h2>{E(title)}</h2>");
        foreach (var disk in items)
        {
            string cls = disk.Verdict switch { "SAUDÁVEL" or "ESTÁVEL" or "EM USO" => "ok", "SEM DADOS" => "na", _ => "bad" };
            sb.Append($"<div class=\"card\"><div class=\"row\"><b>{E(disk.Name)}</b><span class=\"badge {cls}\">{E(disk.Verdict)}</span></div>");
            if (disk.Details.Length > 0) sb.Append($"<p class=\"muted\">{E(disk.Details)}</p>");
            sb.Append($"<p>{E(disk.Reasons)}</p>");
            if (disk.Metrics.Count > 0)
            {
                sb.Append("<table>");
                foreach (var m in disk.Metrics) sb.Append($"<tr><td class=\"k\">{E(m.Key)}</td><td>{E(m.Value)}</td></tr>");
                sb.Append("</table>");
            }
            sb.Append("</div>");
        }
        sb.Append("</section>");
    }

    private static string E(string? s) => WebUtility.HtmlEncode(s ?? "");

    private const string Omitted = "(omitido)";

    /// <summary>
    /// Cópia dos dados sem o nome do PC e sem nada que <see cref="IsIdentifier"/> reconheça (MAC, IP, GUID, ids PCI,
    /// série): a mesma regra do TXT vale para o HTML e o JSON (auditoria M5).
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
    };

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

    /// <summary>HTML sem nome do PC nem identificadores, como o TXT (auditoria M5).</summary>
    public static string Html(ReportData data)
    {
        var d = Sanitize(data);
        var sb = new StringBuilder(64 * 1024);
        sb.Append("<!doctype html><html lang=\"pt-BR\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">");
        sb.Append($"<title>Hermes Optimizer · Relatório</title><style>{Css}</style></head><body><div class=\"wrap\">");

        sb.Append("<header>");
        if (!string.IsNullOrEmpty(d.LogoBase64)) sb.Append($"<img class=\"logo\" alt=\"\" src=\"data:image/png;base64,{d.LogoBase64}\">");
        sb.Append($"<div><h1>Hermes Optimizer</h1><p class=\"sub\">Relatório de hardware · {d.Date:dd/MM/yyyy HH:mm}");
        if (d.AppVersion.Length > 0) sb.Append($" · v{E(d.AppVersion)}");
        sb.Append("</p></div></header>");
        sb.Append("<p class=\"note\">Números de série e identificadores do hardware e da rede (nome do PC, MAC, IP, GUID) foram omitidos.</p>");

        // Resumo dos discos no topo (o que mais interessa de imediato)
        Section(sb, "Saúde dos discos", d.Disks);
        Section(sb, "Bateria e energia", d.Power);
        Section(sb, "Teste de rede", d.Network);

        if (d.System.Count > 0)
        {
            sb.Append("<section><h2>Sistema</h2>");
            foreach (var n in d.System) { sb.Append($"<div class=\"card\"><h3>{E(n.Name)}</h3>"); Tree(sb, n.Children, 0); sb.Append("</div>"); }
            sb.Append("</section>");
        }

        foreach (var g in d.Gpus)
        {
            sb.Append($"<section><h2>Placa de vídeo · {E(g.Name)}</h2>");
            if (g.Subtitle.Length > 0) sb.Append($"<p class=\"muted\">{E(g.Subtitle)}</p>");
            foreach (var s in g.Sections) { sb.Append($"<div class=\"card\"><h3>{E(s.Name)}</h3>"); Tree(sb, s.Children, 0); sb.Append("</div>"); }
            sb.Append("</section>");
        }

        sb.Append("<section><h2>Otimização aplicada</h2><div class=\"card\">");
        if (d.Optimizations.Count == 0) sb.Append($"<p class=\"muted\">{E(NothingApplied)}</p>");
        else
        {
            sb.Append("<table><tr><th>Ajuste</th><th>Antes</th><th>Depois</th><th>Quando</th></tr>");
            foreach (var o in d.Optimizations)
                sb.Append($"<tr><td>{E(o.Title)}</td><td>{E(OrUnavailable(o.Before))}</td><td>{E(OrUnavailable(o.After))}</td><td class=\"muted\">{E(o.When is { } w ? ShortDate(w) : Unavailable)}</td></tr>");
            sb.Append("</table>");
        }
        sb.Append("</div></section>");

        sb.Append("<footer>Gerado pelo Hermes Optimizer. Dados lidos do Windows e do driver da placa de vídeo; podem variar conforme o hardware.</footer>");
        sb.Append("</div></body></html>");
        return sb.ToString();
    }

    private static void Tree(StringBuilder sb, List<ReportNode>? nodes, int depth)
    {
        if (nodes == null || nodes.Count == 0) return;
        sb.Append(depth == 0 ? "<table>" : "<table class=\"nested\">");
        foreach (var n in nodes)
        {
            if (n.Children != null)
            {
                sb.Append($"<tr><td colspan=\"2\" class=\"grp\">{E(n.Name)}{(n.Value != null ? " · " + E(n.Value) : "")}</td></tr><tr><td colspan=\"2\" class=\"inner\">");
                Tree(sb, n.Children, depth + 1);
                sb.Append("</td></tr>");
            }
            else sb.Append($"<tr><td class=\"k\">{E(n.Name)}</td><td>{E(n.Value)}</td></tr>");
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
    /// Texto simples, curto e em seções, para colar numa IA ou mandar ao suporte. Sem números de série nem identificadores
    /// do hardware ou da rede. Leitura ausente aparece como "Indisponível". Mesma entrada, mesmo texto.
    /// </summary>
    public static string Text(ReportData d)
    {
        var sb = new StringBuilder(16 * 1024);
        void Line(string s = "") => sb.Append(s).Append("\r\n");
        void Header(string title) { Line(); Line("== " + title + " =="); }

        Line("Hermes Optimizer · RELATÓRIO DO PC");
        Line($"Gerado em {ShortDate(d.Date)}, {d.Date:HH:mm}" + (string.IsNullOrWhiteSpace(d.AppVersion) ? "" : $" · Hermes Optimizer v{d.AppVersion.Trim()}"));
        Line("Números de série e identificadores do hardware e da rede foram omitidos.");

        var roots = d.System ?? new List<ReportNode>();
        ReportNode? Root(string name) => roots.FirstOrDefault(n => string.Equals(n.Name, name, StringComparison.OrdinalIgnoreCase));
        void Roots(params string[] names)
        {
            int written = 0;
            foreach (var name in names)
                if (Root(name) is { } node) written += Node(sb, node, 0, names.Length > 1);
            if (written == 0) Line(Unavailable);
        }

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
                Line(string.IsNullOrWhiteSpace(g.Name) ? Unavailable : g.Name.Trim());
                int written = 0;
                foreach (var s in g.Sections ?? new List<ReportNode>())
                {
                    if (SkippedGpuSections.Contains(s.Name.Trim(), StringComparer.OrdinalIgnoreCase)) continue;
                    written += Node(sb, s, 1, true);
                }
                if (written == 0) Line("  " + Unavailable);
            }
        }

        Header("ARMAZENAMENTO");
        int storage = Root("Armazenamento") is { } disksNode ? Node(sb, disksNode, 0, false) : 0;
        foreach (var disk in d.Disks ?? new List<ReportDisk>()) storage += Card(sb, disk, "Saúde");
        if (storage == 0) Line(Unavailable);

        if (d.Power is { Count: > 0 })
        {
            Header("ENERGIA");
            int n = 0;
            foreach (var p in d.Power) n += Card(sb, p, null);
            if (n == 0) Line(Unavailable);
        }
        if (d.Network is { Count: > 0 })
        {
            Header("REDE");
            int n = 0;
            foreach (var p in d.Network) n += Card(sb, p, null);
            if (n == 0) Line(Unavailable);
        }

        Header("OTIMIZAÇÃO APLICADA");
        var opts = (d.Optimizations ?? new List<ReportOptimizationEntry>()).Where(o => o != null && !string.IsNullOrWhiteSpace(o.Title)).ToList();
        if (opts.Count == 0) Line(NothingApplied);
        foreach (var o in opts)
        {
            Line("- " + o.Title.Trim() + (o.When is { } w ? $" ({ShortDate(w)})" : ""));
            Line("  Antes: " + (IsIdentifier(null, o.Before) ? "(omitido)" : OrUnavailable(o.Before)));
            Line("  Depois: " + (IsIdentifier(null, o.After) ? "(omitido)" : OrUnavailable(o.After)));
        }

        Line();
        Line("Gerado pelo Hermes Optimizer com dados lidos do Windows e do driver da placa de vídeo.");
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
            if (withTitle) sb.Append(pad).Append(node.Name.Trim()).Append(IsMissing(node.Value) ? "" : ": " + node.Value!.Trim()).Append("\r\n");
            sb.Append(inner);
            return count;
        }
        if (string.IsNullOrWhiteSpace(node.Name)) return 0;
        sb.Append(pad).Append(node.Name.Trim()).Append(": ").Append(OrUnavailable(node.Value)).Append("\r\n");
        return 1;
    }

    private static int Card(StringBuilder sb, ReportDisk card, string? label)
    {
        if (card == null) return 0;
        string title = string.IsNullOrWhiteSpace(card.Name) ? Unavailable : card.Name.Trim();
        string verdict = IsMissing(card.Verdict) ? Unavailable : card.Verdict.Trim();
        sb.Append(label != null ? $"{label} · {title}: {verdict}" : $"{title}: {verdict}").Append("\r\n");
        if (!IsMissing(card.Details) && !IsIdentifier(null, card.Details)) sb.Append("  ").Append(card.Details.Trim()).Append("\r\n");
        if (!IsMissing(card.Reasons) && !IsIdentifier(null, card.Reasons)) sb.Append("  ").Append(card.Reasons.Trim()).Append("\r\n");
        foreach (var m in card.Metrics ?? new List<KeyValuePair<string, string>>())
        {
            if (string.IsNullOrWhiteSpace(m.Key) || IsIdentifier(m.Key, m.Value)) continue;
            sb.Append("  ").Append(m.Key.Trim()).Append(": ").Append(OrUnavailable(m.Value)).Append("\r\n");
        }
        return 1;
    }

    private const string Css = @"
:root{--bg:#fff;--fg:#111;--muted:#666;--line:#e3e3e3;--card:#fafafa;--ok:#111;--badbg:#111;--badfg:#fff}
@media (prefers-color-scheme:dark){:root{--bg:#000;--fg:#f2f2f2;--muted:#8c8c8c;--line:#222;--card:#0c0c0c;--ok:#f2f2f2;--badbg:#f2f2f2;--badfg:#000}}
*{box-sizing:border-box}body{margin:0;background:var(--bg);color:var(--fg);font:14px/1.5 'Segoe UI',system-ui,sans-serif}
.wrap{max-width:980px;margin:0 auto;padding:32px 20px 60px}
header{display:flex;gap:16px;align-items:center;margin-bottom:6px}.logo{width:44px;height:44px}
h1{margin:0;font-size:26px;letter-spacing:.5px}h2{margin:34px 0 12px;font-size:17px;letter-spacing:.4px}h3{margin:0 0 8px;font-size:14px}
.sub,.muted{color:var(--muted)}.sub{margin:2px 0 0}.note{color:var(--muted);font-size:12px;margin:0 0 4px}
.card{background:var(--card);border:1px solid var(--line);border-radius:6px;padding:14px 16px;margin:0 0 12px}
.row{display:flex;justify-content:space-between;gap:12px;align-items:center}
.badge{font-size:11px;font-weight:600;letter-spacing:.6px;padding:3px 10px;border-radius:3px;border:1px solid var(--ok);color:var(--ok)}
.badge.bad,.badge.na{background:var(--badbg);color:var(--badfg);border-color:var(--badbg)}.badge.na{opacity:.6}
table{width:100%;border-collapse:collapse}td,th{padding:5px 8px;border-bottom:1px solid var(--line);vertical-align:top;text-align:left}
th{color:var(--muted);font-weight:600;font-size:12px}.k{color:var(--muted);width:38%}.num{font-family:Consolas,monospace;text-align:right;white-space:nowrap}
.grp{font-weight:600;padding-top:12px}.inner{padding:0 0 0 14px;border-bottom:0}.nested td{font-size:13px}
footer{margin-top:40px;color:var(--muted);font-size:12px}
@media print{body{background:#fff;color:#000}.card{break-inside:avoid}}
";
}
