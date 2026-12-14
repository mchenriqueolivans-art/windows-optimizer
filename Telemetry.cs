using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ResetExplode;

/// <summary>Resumo do PC que vai na telemetria (sem nome do PC, sem número de série).</summary>
public sealed record TelemetrySummary(string Windows, string Build, string Cpu, IReadOnlyList<string> Gpus, int RamGb, string Language);

/// <summary>Um arquivo de erro do HIDRA (pasta erros) já lido.</summary>
public sealed record TelemetryErrorFile(string Name, DateTime WrittenUtc, string Text);

/// <summary>
/// Telemetria opcional (dono, 14 Dez 2026: "Ativar Telemetria" em Configurações). Desligada por padrão.
/// Ligada, manda para a equipe os erros do próprio HIDRA, a lista do que ele mudou no PC (sem os valores) e o modelo
/// do PC/versão do Windows. Antes de sair, o texto perde o nome de usuário, o nome do PC, as pastas de perfil e os
/// IDs (SID) da conta do Windows. Só o que é novo desde o último envio; no máximo de 6 em 6 horas.
/// </summary>
public static class Telemetry
{
    public const int MaxErrors = 10;
    public const int MaxErrorChars = 8000;
    public const int MaxChanges = 200;
    public const int MaxField = 300;
    /// <summary>O site aceita até 160 KB; o app manda no máximo isto (com folga para o "pc").</summary>
    public const int MaxBytes = 140 * 1024;

    static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// JSON do envio (acentos sem \uXXXX; o site escapa tudo antes de mostrar). Passou de <see cref="MaxBytes"/>:
    /// tira as mudanças mais antigas e depois os erros mais antigos até caber (nunca trava no 413 do site).
    /// </summary>
    public static string Serialize(Dictionary<string, object?> report, int maxBytes = MaxBytes)
    {
        var body = new Dictionary<string, object?>(report);
        var changes = body.TryGetValue("mudancas", out var c) && c is List<object?> cl ? new List<object?>(cl) : new List<object?>();
        var errors = body.TryGetValue("erros", out var e) && e is List<string> el ? new List<string>(el) : new List<string>();
        while (true)
        {
            body["mudancas"] = changes;
            body["erros"] = errors;
            var text = JsonSerializer.Serialize(body, Json);
            if (System.Text.Encoding.UTF8.GetByteCount(text) <= maxBytes) return text;
            if (changes.Count > 0) changes.RemoveRange(Math.Max(0, changes.Count - Math.Max(1, changes.Count / 4)), Math.Max(1, changes.Count / 4));
            else if (errors.Count > 0) errors.RemoveAt(errors.Count - 1);
            else return text; // só o resumo (pequeno): manda assim mesmo
        }
    }
    public static readonly TimeSpan MinInterval = TimeSpan.FromHours(6);

    static readonly Regex ProfilePath = new(@"([A-Za-z]:\\+Users\\+)[^\\/\r\n""'<>|]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex AccountSid = new(@"S-1-5-21(-\d+){3,4}", RegexOptions.CultureInvariant);

    /// <summary>Tira do texto o que identifica a pessoa ou o PC.</summary>
    public static string Scrub(string? text, string? userName, string? computerName)
    {
        var s = text ?? "";
        s = ProfilePath.Replace(s, "$1<usuario>");
        s = AccountSid.Replace(s, "S-1-5-21-<conta>");
        // Nomes curtos demais (ex.: "a") apagariam letras soltas do texto: só a partir de 3 letras.
        if (!string.IsNullOrWhiteSpace(userName) && userName.Trim().Length >= 3)
            s = s.Replace(userName.Trim(), "<usuario>", StringComparison.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(computerName) && computerName.Trim().Length >= 3)
            s = s.Replace(computerName.Trim(), "<pc>", StringComparison.OrdinalIgnoreCase);
        return s;
    }

    static string Cut(string s, int max) => s.Length > max ? s[..max] : s;

    /// <summary>Hora de mandar? Desligada nunca; ligada, no máximo de 6 em 6 h (ao ligar, manda na hora).</summary>
    public static bool Due(bool enabled, DateTime? lastSentUtc, DateTime nowUtc, bool force = false) =>
        enabled && (force || lastSentUtc is null || nowUtc - lastSentUtc.Value >= MinInterval || lastSentUtc.Value > nowUtc);

    /// <summary>
    /// Monta o corpo do envio. Primeiro envio (sem data): o resumo, os erros e as mudanças que existirem.
    /// Depois: só erros/mudanças mais novos que <paramref name="sinceUtc"/>; nada novo = nulo (não manda).
    /// </summary>
    public static Dictionary<string, object?>? Build(TelemetrySummary summary, IEnumerable<TelemetryErrorFile> errors,
        IEnumerable<ChangeEntry> changes, DateTime? sinceUtc, string? userName, string? computerName, string version)
    {
        string S(string? v, int max) => Cut(Scrub(v, userName, computerName), max);
        var newErrors = errors
            .Where(e => sinceUtc is null || e.WrittenUtc > sinceUtc.Value)
            .OrderByDescending(e => e.WrittenUtc)
            .Take(MaxErrors)
            .Select(e => S(e.Text, MaxErrorChars))
            .Where(t => t.Length > 0)
            .ToList();
        var newChanges = changes
            .Where(c => sinceUtc is null || c.TimestampUtc.UtcDateTime > sinceUtc.Value)
            .OrderByDescending(c => c.Sequence).ThenByDescending(c => c.TimestampUtc)
            .Take(MaxChanges)
            .Select(c => (object?)new Dictionary<string, object?>
            {
                // Só o QUE mudou e como terminou; os valores (antes/depois) ficam no PC.
                ["acao"] = S(c.ActionId, 80),
                ["titulo"] = S(c.Title, MaxField),
                ["tipo"] = c.Target.Kind.ToString(),
                ["alvo"] = S(c.Target.Describe(), MaxField),
                ["status"] = c.Status.ToString(),
                ["quando"] = c.TimestampUtc.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                ["nota"] = S(c.Note, MaxField),
            })
            .ToList();
        if (sinceUtc is not null && newErrors.Count == 0 && newChanges.Count == 0) return null;
        return new Dictionary<string, object?>
        {
            ["versao"] = Cut(version ?? "", 24),
            ["resumo"] = new Dictionary<string, object?>
            {
                ["windows"] = S(summary.Windows, 120),
                ["build"] = S(summary.Build, 40),
                ["cpu"] = S(summary.Cpu, 120),
                ["gpu"] = summary.Gpus.Take(4).Select(g => S(g, 120)).Where(g => g.Length > 0).ToList(),
                ["ram_gb"] = Math.Clamp(summary.RamGb, 0, 4096),
                ["idioma"] = Cut(summary.Language ?? "", 10),
            },
            ["erros"] = newErrors,
            ["mudancas"] = newChanges,
        };
    }
}
