using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ResetExplode;

/// <summary>Um idioma da interface: código guardado nas configurações, nome no próprio idioma e cultura de datas/números.</summary>
public sealed record UiLanguage(string Code, string NativeName, string Culture);

/// <summary>
/// Tradutor da interface (pedido do dono, 3 Dez 2026: Português, English, Español, हिन्दी, 日本語, 한국어).
/// O app continua escrito em português; cada texto é trocado pela tradução no momento em que aparece na tela.
/// Primeiro procura o texto inteiro no dicionário; se não achar, tenta os modelos com lacunas ("Lido em {0}, {1}")
/// e traduz cada pedaço encaixado. O que não estiver no dicionário fica como está (nunca inventa).
/// O dicionário fica embutido no app (Lang/&lt;código&gt;.json: português → tradução).
/// </summary>
public static partial class Loc
{
    public static readonly IReadOnlyList<UiLanguage> Languages = new[]
    {
        new UiLanguage("pt", "Português", "pt-BR"),
        new UiLanguage("en", "English", "en-US"),
        new UiLanguage("es", "Español", "es-ES"),
        new UiLanguage("hi", "हिन्दी", "hi-IN"),
        new UiLanguage("ja", "日本語", "ja-JP"),
        new UiLanguage("ko", "한국어", "ko-KR"),
    };

    private static Catalog _catalog = Catalog.Empty;

    public static string Current { get; private set; } = "pt";

    public static event Action? LanguageChanged;

    public static UiLanguage Info(string? code) => Languages.FirstOrDefault(l => l.Code == code) ?? Languages[0];

    /// <summary>Código válido ou "pt" (configuração antiga, vazia ou corrompida).</summary>
    public static string Normalize(string? code) => Info(code).Code;

    /// <summary>Troca o idioma: carrega o dicionário, acerta datas/números e retraduz o que já está na tela.</summary>
    public static void SetLanguage(string? code)
    {
        var info = Info(code);
        _catalog = info.Code == "pt" ? Catalog.Empty : Catalog.FromJson(ReadEmbedded(info.Code));
        Current = info.Code;
        try
        {
            var culture = CultureInfo.GetCultureInfo(info.Culture);
            CultureInfo.CurrentCulture = culture;
            CultureInfo.DefaultThreadCurrentCulture = culture;
        }
        catch (CultureNotFoundException) { /* sem a cultura no Windows: datas e números ficam no formato do sistema */ }
        OnLanguageSwitched();
        LanguageChanged?.Invoke();
    }

    /// <summary>Tradução de um texto feito em português (dicionário + modelos). Em português devolve o próprio texto.</summary>
    public static string T(string? text) => text is null ? "" : _catalog.Translate(text);

    /// <summary>Para testes: traduz com um dicionário passado direto, sem mexer no idioma do app.</summary>
    public static string TranslateWith(string json, string text) => Catalog.FromJson(json).Translate(text);

    private static string ReadEmbedded(string code)
    {
        var asm = typeof(Loc).Assembly;
        var name = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith(".Lang." + code + ".json", StringComparison.OrdinalIgnoreCase));
        if (name is null) return "{}";
        using var stream = asm.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    // ---------------- Dicionário ----------------

    private sealed class Catalog
    {
        public static readonly Catalog Empty = new(new(), new(), new());

        private readonly Dictionary<string, string> _exact;
        private readonly Dictionary<string, string> _upper;
        private readonly List<Template> _templates;
        private readonly Dictionary<string, string> _memo = new(StringComparer.Ordinal);

        private Catalog(Dictionary<string, string> exact, Dictionary<string, string> upper, List<Template> templates)
        {
            _exact = exact;
            _upper = upper;
            _templates = templates;
        }

        public bool IsEmpty => _exact.Count == 0 && _templates.Count == 0;

        public static Catalog FromJson(string json)
        {
            var map = JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? new();
            var exact = new Dictionary<string, string>(StringComparer.Ordinal);
            var upper = new Dictionary<string, string>(StringComparer.Ordinal);
            var templates = new List<Template>();
            foreach (var (key, value) in map)
            {
                if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(value)) continue;
                if (Template.HasHoles(key))
                {
                    if (Template.TryCreate(key, value, out var t)) templates.Add(t);
                    // Pedaço que o código cola depois de um " · " (" · {0}% de carga"): vale também sozinho,
                    // para quando a linha inteira é traduzida pedaço a pedaço.
                    var lead = LeadingSeparator.Match(key);
                    var leadValue = LeadingSeparator.Match(value);
                    if (lead.Success && leadValue.Success &&
                        Template.TryCreate(key[lead.Length..], value[leadValue.Length..], out var bare)) templates.Add(bare);
                    continue;
                }
                var k = Template.Unescape(key).Trim();
                var v = Template.Unescape(value).Trim();
                if (k.Length == 0) continue;
                exact[k] = v;
                // Textos que o app mostra em CAIXA ALTA a partir do original ("Ativo" → "ATIVO").
                var up = k.ToUpper(PtBr);
                if (up != k) upper.TryAdd(up, v);
            }
            // O modelo mais específico (mais texto fixo) primeiro.
            templates.Sort((a, b) => b.LiteralLength.CompareTo(a.LiteralLength));
            return new Catalog(exact, upper, templates);
        }

        public string Translate(string text) => IsEmpty ? text : Translate(text, 0);

        private string Translate(string text, int depth)
        {
            if (text.Length == 0 || !HasLetters(text)) return text;
            lock (_memo) if (_memo.TryGetValue(text, out var cached)) return cached;

            // Espaços nas pontas ficam como estão ("Clique em " antes de um negrito).
            int start = 0, end = text.Length;
            while (start < end && char.IsWhiteSpace(text[start])) start++;
            while (end > start && char.IsWhiteSpace(text[end - 1])) end--;
            var core = text[start..end];
            var result = TranslateCore(core, depth);
            if (result is not null) result = text[..start] + result + text[end..];
            else result = text;

            lock (_memo)
            {
                if (_memo.Count > 20000) _memo.Clear();
                _memo[text] = result;
            }
            return result;
        }

        private string? TranslateCore(string core, int depth)
        {
            if (_exact.TryGetValue(core, out var v)) return v;
            if (IsUpper(core) && _upper.TryGetValue(core, out var u)) return u.ToUpper(CultureInfo.CurrentCulture);
            if (depth >= 4) return null;
            foreach (var t in _templates)
            {
                if (!t.MayMatch(core)) continue;
                var m = t.Regex.Match(core);
                if (!m.Success) continue;
                // Modelo curto ("{0} de {1}"): só vale quando cada lacuna é um número ("13,8 GB de 15,7 GB").
                if (t.NumbersOnly && Enumerable.Range(0, t.HoleCount).Any(i => !m.Groups["h" + i].Value.Any(char.IsDigit))) continue;
                var parts = new string[t.HoleCount];
                for (int i = 0; i < t.HoleCount; i++) parts[i] = Translate(m.Groups["h" + i].Value, depth + 1);
                return t.Fill(parts);
            }
            // Texto montado em pedaços ("4 de 4 feitas · 890 MB liberados"): traduz pedaço a pedaço.
            var pieces = Separators.Split(core);
            if (pieces.Length > 1)
            {
                bool changed = false;
                for (int i = 0; i < pieces.Length; i += 2)
                {
                    var p = Translate(pieces[i], depth + 1);
                    changed |= p != pieces[i];
                    pieces[i] = p;
                }
                if (changed) return string.Concat(pieces);
            }
            return null;
        }

        private static readonly Regex LeadingSeparator = new(@"^\s*[·•]\s*", RegexOptions.Compiled);

        /// <summary>Separadores que o app usa para juntar pedaços numa linha (mantidos no resultado).</summary>
        private static readonly Regex Separators = new(@"(\s+[·•]\s+|\n)", RegexOptions.Compiled);

        private static bool HasLetters(string s)
        {
            int run = 0;
            foreach (var c in s)
            {
                if (char.IsLetter(c)) { if (++run >= 2) return true; }
                else run = 0;
            }
            return false;
        }

        private static bool IsUpper(string s) => s.Any(char.IsLetter) && !s.Any(char.IsLower);
    }

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>Parte da tela (LocWpf.cs): retraduz o que já está aberto. Fora do app (testes) não faz nada.</summary>
    static partial void OnLanguageSwitched();

    /// <summary>Um texto com lacunas: "Lido em {0}, {1}" vira uma expressão que reconhece o texto pronto e devolve os pedaços.</summary>
    private sealed class Template
    {
        private static readonly Regex Token = new(@"\{\{|\}\}|\{(\d+)\}", RegexOptions.Compiled);

        public required Regex Regex { get; init; }
        public required int HoleCount { get; init; }
        public required int LiteralLength { get; init; }
        public required bool NumbersOnly { get; init; }
        public required string Anchor { get; init; }
        public required string Target { get; init; }

        public static bool HasHoles(string s) => Token.Matches(s).Any(m => m.Groups[1].Success);

        public static string Unescape(string s) => s.Replace("{{", "{").Replace("}}", "}");

        public bool MayMatch(string text) => text.Contains(Anchor, StringComparison.Ordinal);

        public static bool TryCreate(string key, string value, out Template template)
        {
            template = null!;
            var pattern = new StringBuilder("^");
            var literal = new StringBuilder();
            var chunks = new List<string>();
            var current = new StringBuilder();
            var seen = new HashSet<int>();
            int last = 0;
            foreach (Match m in Token.Matches(key))
            {
                var before = key[last..m.Index];
                pattern.Append(Regex.Escape(before));
                literal.Append(before);
                current.Append(before);
                if (m.Groups[1].Success)
                {
                    int n = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                    // A mesma lacuna duas vezes no modelo: confere só a primeira (raro; evita grupo repetido).
                    pattern.Append(seen.Add(n) ? $"(?<h{n}>.*?)" : ".*?");
                    chunks.Add(current.ToString());
                    current.Clear();
                }
                else
                {
                    var brace = m.Value[0].ToString();
                    pattern.Append(Regex.Escape(brace));
                    literal.Append(brace);
                    current.Append(brace);
                }
                last = m.Index + m.Length;
            }
            var tail = key[last..];
            pattern.Append(Regex.Escape(tail)).Append('$');
            literal.Append(tail);
            chunks.Add(current.Append(tail).ToString());

            // Lacunas 0..n-1 sem buraco. Pouco texto fixo ("{0} de {1}"): o modelo só vale com números nas lacunas.
            if (seen.Count == 0 || seen.Max() != seen.Count - 1) return false;
            int letters = literal.ToString().Count(char.IsLetter);
            if (letters == 0) return false;
            // A tradução precisa ter as mesmas lacunas (o verificador já garante; aqui por segurança).
            var targetHoles = Token.Matches(value).Where(t => t.Groups[1].Success).Select(t => int.Parse(t.Groups[1].Value, CultureInfo.InvariantCulture)).ToHashSet();
            if (!targetHoles.SetEquals(seen)) return false;

            var anchor = chunks.OrderByDescending(c => c.Trim().Length).First().Trim();
            template = new Template
            {
                Regex = new Regex(pattern.ToString(), RegexOptions.Singleline | RegexOptions.CultureInvariant),
                HoleCount = seen.Count,
                LiteralLength = literal.Length,
                NumbersOnly = letters < 4,
                Anchor = anchor,
                Target = value,
            };
            return true;
        }

        public string Fill(string[] parts) =>
            Token.Replace(Target, m => m.Groups[1].Success ? parts[int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)] : m.Value[0].ToString());
    }
}
