using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using ResetExplode;

/// <summary>Testes dos idiomas: o tradutor (dicionário + modelos), as datas curtas e os dicionários de verdade (Lang/*.json).</summary>
static class LocChecks
{
    public static void Run(Action<bool, string> check)
    {
        const string json = """
        {
          "Lido em {0}, {1}": "Read on {0}, {1}",
          "Conectado, {0}  •  {1}%": "Connected, {0}  •  {1}%",
          "forte": "strong",
          "Ativo": "Active",
          "Clique em": "Click",
          "{0} de {1}": "{0} of {1}",
          "{0} livres de {1}": "{0} free of {1}",
          " · {0}% de carga": " · {0}% charged"
        }
        """;
        check(Loc.TranslateWith(json, "Lido em Dec 3, 12:04") == "Read on Dec 3, 12:04", "Idioma: modelo com lacunas encaixa o texto pronto");
        check(Loc.TranslateWith(json, "Conectado, forte  •  100%") == "Connected, strong  •  100%", "Idioma: pedaço encaixado também é traduzido");
        check(Loc.TranslateWith(json, "ATIVO") == "ACTIVE", "Idioma: texto em caixa alta usa a tradução em caixa alta");
        check(Loc.TranslateWith(json, "Clique em ") == "Click ", "Idioma: espaço nas pontas fica como estava");
        check(Loc.TranslateWith(json, "Gerenciador de Dispositivos") == "Gerenciador de Dispositivos",
            "Idioma: modelo genérico demais ({0} de {1}) não é usado");
        check(Loc.TranslateWith(json, "93,1 GB livres de 444,1 GB") == "93,1 GB free of 444,1 GB", "Idioma: modelo específico é usado");
        check(Loc.TranslateWith(json, "13,8 GB de 15,7 GB") == "13,8 GB of 15,7 GB", "Idioma: modelo curto vale quando as lacunas são números");
        check(Loc.TranslateWith(json, "Ativo · forte") == "Active · strong", "Idioma: linha montada com · é traduzida pedaço a pedaço");
        check(Loc.TranslateWith(json, "BYD · 100% de carga") == "BYD · 100% charged", "Idioma: pedaço que começa com · vale também no meio da linha");
        check(Loc.TranslateWith(json, "Realtek 8821CE Wireless") == "Realtek 8821CE Wireless", "Idioma: texto sem tradução fica igual (nada inventado)");
        check(Loc.T("Ativo") == "Ativo", "Idioma: em português nada muda");

        var d = new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);
        var ref26 = new DateTimeOffset(2026, 11, 23, 0, 0, 0, TimeSpan.Zero);
        var next = new DateTimeOffset(2027, 1, 5, 12, 0, 0, TimeSpan.Zero);
        check(ShortDate.Day(d, ref26, "pt") == "10 Dez" && ShortDate.Day(d, ref26, "en") == "Dec 10" && ShortDate.Day(d, ref26, "es") == "10 dic"
              && ShortDate.Day(d, ref26, "hi") == "10 दिस॰" && ShortDate.Day(d, ref26, "ja") == "12月10日" && ShortDate.Day(d, ref26, "ko") == "12월 10일",
            "Idioma: data curta em cada idioma");
        check(ShortDate.Day(next, ref26, "en") == "Jan 5, 2027" && ShortDate.Day(next, ref26, "ja") == "2027年1月5日",
            "Idioma: data de outro ano leva o ano");

        // Os dicionários embutidos no app.
        var dir = FindLangDir();
        check(dir is not null, "Idioma: pasta Lang encontrada");
        if (dir is null) return;
        var holes = new Regex(@"\{\d+\}");
        string Holes(string s) => string.Join(",", holes.Matches(s).Select(m => m.Value).OrderBy(x => x));
        var script = new Dictionary<string, Regex>
        {
            ["hi"] = new(@"[ऀ-ॿ]"),
            ["ja"] = new(@"[぀-ヿ一-鿿]"),
            ["ko"] = new(@"[가-힯]"),
        };
        foreach (var code in new[] { "en", "es", "hi", "ja", "ko" })
        {
            var file = Path.Combine(dir, code + ".json");
            check(File.Exists(file), $"Idioma {code}: dicionário existe");
            if (!File.Exists(file)) continue;
            var map = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file))!;
            check(map.Count > 1500, $"Idioma {code}: dicionário completo ({map.Count} textos)");
            check(map.All(p => Holes(p.Key) == Holes(p.Value)), $"Idioma {code}: lacunas {{n}} iguais ao original");
            check(map.All(p => !string.IsNullOrWhiteSpace(p.Value) && !p.Value.Contains('�')), $"Idioma {code}: nenhum texto vazio ou com letra estragada");
            check(map.All(p => p.Key.Count(c => c == '\n') == p.Value.Count(c => c == '\n')), $"Idioma {code}: quebras de linha iguais");
            var nav = new[] { "Meu PC", "Diagnóstico", "Inicialização", "Manutenção", "Configurações", "OTIMIZAR AGORA" };
            // Em espanhol "Diagnóstico" se escreve igual (o dicionário só guarda o que muda).
            check(nav.All(k => map.ContainsKey(k) || code == "es" && k == "Diagnóstico"), $"Idioma {code}: menu e botão principal traduzidos");
            if (script.TryGetValue(code, out var letters))
                check(nav.All(k => letters.IsMatch(map[k]) || k == "Meu PC"), $"Idioma {code}: menu escrito na escrita do idioma");

            // Frases montadas na hora, passando pelo tradutor de verdade (a do monitor escapou uma vez).
            var raw = File.ReadAllText(file);
            string Tr(string s) => Loc.TranslateWith(raw, s);
            var monitor = Tr("144 Hz em 1920 x 1080, o máximo que ele aceita nessa resolução.");
            check(!monitor.Contains("aceita nessa") && monitor.Contains("144") && monitor.Contains("1920"), $"Idioma {code}: frase do monitor traduzida inteira ({monitor})");
            check(Tr("TPM 2.0 ativo e Secure Boot ligado.") != "TPM 2.0 ativo e Secure Boot ligado.", $"Idioma {code}: frase do TPM traduzida");
            var loss = Tr("Seu processador está segurando a placa de vídeo em cerca de 30%");
            check(loss.Contains("30") && !loss.Contains("segurando"), $"Idioma {code}: gargalo traduzido ({loss})");
            var fit = Tr("Mesmo soquete AM4: troca só o processador");
            check(fit.Contains("AM4") && !fit.Contains("soquete"), $"Idioma {code}: soquete traduzido ({fit})");
            check(Tr("EQUILÍBRIO IDEAL") != "EQUILÍBRIO IDEAL" || code == "es", $"Idioma {code}: selo em caixa alta traduzido");
            var psu = Tr("Fonte recomendada pelo fabricante: 550 W.");
            check(psu.Contains("550 W") && !psu.Contains("Fonte"), $"Idioma {code}: fonte traduzida com 550 W junto ({psu})");
            var ramName = Tr("Memória 8 GB DDR4 3200 (notebook)");
            check(ramName.Contains("DDR4 3200") && !ramName.Contains("(notebook)") && !ramName.Contains("Memória"), $"Idioma {code}: nome da memória traduzido ({ramName})");
            var mult = Tr("Cerca de 5x o FPS (estimado)");
            check(mult.Contains('5') && !mult.Contains("estimado") || code == "es" && mult.Contains("los FPS"), $"Idioma {code}: ganho em x traduzido ({mult})");
        }
    }

    private static string? FindLangDir()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            var candidate = Path.Combine(d.FullName, "Lang");
            if (File.Exists(Path.Combine(candidate, "en.json"))) return candidate;
        }
        return null;
    }
}
