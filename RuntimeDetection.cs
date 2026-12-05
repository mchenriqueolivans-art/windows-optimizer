using System.Globalization;
using System.Text.RegularExpressions;

namespace ResetExplode;

/// <summary>
/// Visual C++ 2005–2013 no passo 1.3 (dono, 5 Dez 2026: "coloque" — muitos jogos ainda pedem esses DLLs). O Windows não
/// guarda um marcador confiável deles (as chaves VC\Runtimes faltam ou ficam só na visão de 32 bits), então o Hermes
/// procura o nome que o instalador oficial grava em Programas e Recursos, nas duas visões do registro.
/// Só instala o que FALTA: qualquer versão já instalada conta, para nunca mexer no que o PC já tem (a revisão de 5 Dez
/// mostrou que "atualizar" pelo winget desinstala a versão antiga antes e pode deixar o PC sem nenhuma). Exceção: o 2008
/// só conta a partir do 9.0.30729.6161. As versões do 2008 convivem lado a lado (código de atualização diferente) e o
/// winget instala direto (--force), então o 6161 entra AO LADO da antiga sem tirar nada. Jogo feito para o 4148/6161 não
/// abre só com o 30729.17 (segunda revisão, 5 Dez).
/// 2005–2010: conta a entrada "Redistributable" (é o próprio MSI com os DLLs). 2012–2013: os DLLs vêm só dos MSIs
/// "Minimum Runtime" + "Additional Runtime"; a entrada "Redistributable" é só o registro do pacote e pode sobrar
/// sozinha, então conta o par. "Debug Runtime" e "ATL Update" nunca contam. Puro e testado; quem lê o registro é o
/// WindowsTweakSystem.
/// </summary>
public static class RuntimeDetection
{
    private const string Prefix = "microsoft visual c++ ";
    private const int FirstYearWithRuntimePair = 2012;

    private enum Part { Full, Minimum, Additional }

    /// <summary>O 2008 abaixo deste build não conta (ver o resumo da classe).</summary>
    private static readonly Version Floor2008 = new(9, 0, 30729, 6161);

    private static readonly Dictionary<string, (int Year, bool X64)> Legacy = new(StringComparer.Ordinal)
    {
        ["vcredist-2013-x64"] = (2013, true),
        ["vcredist-2013-x86"] = (2013, false),
        ["vcredist-2012-x64"] = (2012, true),
        ["vcredist-2012-x86"] = (2012, false),
        ["vcredist-2010-x64"] = (2010, true),
        ["vcredist-2010-x86"] = (2010, false),
        ["vcredist-2008-x64"] = (2008, true),
        ["vcredist-2008-x86"] = (2008, false),
        ["vcredist-2005-x64"] = (2005, true),
        ["vcredist-2005-x86"] = (2005, false),
    };

    private static readonly Regex Separators = new("[^a-z0-9]+", RegexOptions.CultureInvariant);

    public static IReadOnlyCollection<string> LegacyIds => Legacy.Keys;

    public static bool IsLegacy(string runtimeId) => Legacy.ContainsKey(runtimeId);

    /// <param name="displayNames">O DisplayName de cada entrada de Programas e Recursos (as duas visões do registro).</param>
    public static bool LegacyInstalled(string runtimeId, IEnumerable<string?> displayNames)
    {
        if (!Legacy.TryGetValue(runtimeId, out var wanted)) return false;
        bool full = false, minimum = false, additional = false;
        foreach (var name in displayNames)
        {
            if (Read(name) is not { } found || found.Year != wanted.Year || found.X64 != wanted.X64) continue;
            if (wanted.Year == 2008 && (found.Version is null || found.Version < Floor2008)) continue;
            switch (found.Part)
            {
                case Part.Full: full = true; break;
                case Part.Minimum: minimum = true; break;
                case Part.Additional: additional = true; break;
            }
        }
        return wanted.Year >= FirstYearWithRuntimePair ? minimum && additional : full;
    }

    private static (int Year, bool X64, Part Part, Version? Version)? Read(string? displayName)
    {
        // Minúsculas e espaços juntados: o 2010 grava "2010  x64" (dois espaços).
        var name = string.Join(' ', (displayName ?? "").ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (!name.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        var rest = name[Prefix.Length..];
        // Ano de 4 dígitos e espaço: "2015-2022" nunca casa com um ano antigo.
        if (rest.Length < 5 || rest[4] != ' ' ||
            !int.TryParse(rest[..4], NumberStyles.None, CultureInfo.InvariantCulture, out var year)) return null;

        Part part;
        if (rest.Contains("redistributable", StringComparison.Ordinal)) part = Part.Full;
        else if (rest.Contains("minimum runtime", StringComparison.Ordinal)) part = Part.Minimum;
        else if (rest.Contains("additional runtime", StringComparison.Ordinal)) part = Part.Additional;
        else return null;

        var words = Separators.Split(rest);
        var x64 = words.Contains("x64") || words.Contains("amd64");
        var x86 = words.Contains("x86");
        if ((x64 && x86) || words.Contains("ia64") || words.Contains("arm64") || words.Contains("arm")) return null;
        // Versão no fim do nome ("... - x86 9.0.30729.6161"); nem todo ano grava.
        var last = rest[(rest.LastIndexOf(' ') + 1)..];
        var version = last.Contains('.') && Version.TryParse(last, out var parsed) ? parsed : null;
        // Sem arquitetura no nome é o 2005 de 32 bits ("Microsoft Visual C++ 2005 Redistributable").
        return (year, x64, part, version);
    }
}
