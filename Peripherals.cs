using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ResetExplode;

/// <summary>O que o EDID da tela diz (o número de série fica de fora de propósito).</summary>
/// <param name="Texts">Textos livres do fabricante (no notebook, costuma trazer o código do painel, ex.: NV156FHM-NX4).</param>
/// <param name="DisplayPort">Entrada DisplayPort (numa tela interna = eDP).</param>
public sealed record EdidInfo(string MakerCode, int ProductCode, int Year, int WidthMm, int HeightMm, int NativeWidth, int NativeHeight,
    string? Name, IReadOnlyList<string> Texts, bool DisplayPort);

/// <summary>Uma tela ligada agora: EDID + o que o Windows informa (nome, conexão, modo em uso).</summary>
/// <param name="Connection">VideoOutputTechnology do Windows (0x80000000 = tela interna). Nulo = não lido.</param>
public sealed record ScreenReading(EdidInfo? Edid, string? WmiName, string? WmiMakerCode, int WmiYear, uint? Connection,
    int Width, int Height, int Hz, int MaxHz, bool Primary);

public enum InputBus { Usb, Bluetooth, BuiltIn, Ps2 }

/// <summary>Teclado ou mouse ligado agora (vários registros do mesmo aparelho já juntados).</summary>
/// <param name="UsbCode">"258A:002A" (fabricante:modelo do USB). Identifica o MODELO, não a unidade.</param>
public sealed record InputDeviceReading(string Name, bool Keyboard, bool Mouse, InputBus Bus, string? UsbCode);

/// <summary>Fabricante e modelo do PC (notebook ou montado).</summary>
/// <param name="Serial">Número da etiqueta do PC (Service Tag na Dell). O dono quer ele em destaque no relatório (3 Dez 2026).</param>
public sealed record PcModelReading(string? Maker, string? Model, string? CommercialName, bool Laptop, string? Serial = null);

public sealed record PeripheralsReading(PcModelReading? Pc, IReadOnlyList<ScreenReading> Screens,
    IReadOnlyList<InputDeviceReading> Inputs, string? KeyboardLayout);

/// <summary>
/// Telas, teclados e mouses para o relatório (parte PURA: recebe leituras e devolve as linhas). Pedido do dono (3 Dez 2026):
/// quem for trocar a tela ou o teclado precisa saber o modelo exato. Sem número de série, sem nada inventado.
/// </summary>
public static class Peripherals
{
    // ---------------- EDID ----------------

    /// <summary>Lê o bloco base do EDID (128 bytes). Nulo = não é EDID. O descritor 0xFF (série) é ignorado.</summary>
    public static EdidInfo? ParseEdid(byte[]? e)
    {
        if (e is null || e.Length < 128) return null;
        if (e[0] != 0 || e[7] != 0 || e[1] != 0xFF || e[6] != 0xFF) return null;
        int m = (e[8] << 8) | e[9];
        string maker = new(new[] { Letter(m >> 10), Letter(m >> 5), Letter(m) });
        int product = e[10] | (e[11] << 8);
        int year = e[17] > 0 ? 1990 + e[17] : 0;
        int wmm = e[21] * 10, hmm = e[22] * 10;
        int nw = 0, nh = 0;
        string? name = null;
        var texts = new List<string>();
        for (int o = 54; o <= 108; o += 18)
        {
            if (e[o] == 0 && e[o + 1] == 0)
            {
                byte tag = e[o + 3];
                if (tag is not (0xFC or 0xFE)) continue; // 0xFF = número de série: fica de fora
                var s = DescriptorText(e, o + 5);
                if (s.Length == 0) continue;
                if (tag == 0xFC) name = name is null ? s : name + s; // nome longo vem em dois blocos
                else texts.Add(s);
            }
            else if (nw == 0)
            {
                nw = e[o + 2] | ((e[o + 4] & 0xF0) << 4);
                nh = e[o + 5] | ((e[o + 7] & 0xF0) << 4);
                int w = e[o + 12] | ((e[o + 14] & 0xF0) << 4), h = e[o + 13] | ((e[o + 14] & 0x0F) << 8);
                if (w is > 50 and < 3000 && h is > 50 and < 3000) { wmm = w; hmm = h; } // em mm: mais preciso que o cm do cabeçalho
            }
        }
        bool dp = (e[20] & 0x80) != 0 && (e[20] & 0x0F) == 5;
        return new EdidInfo(maker, product, year, wmm, hmm, nw, nh, name, texts, dp);
    }

    private static char Letter(int v) => (char)('A' - 1 + (v & 31));

    private static string DescriptorText(byte[] e, int start)
    {
        var sb = new StringBuilder();
        for (int i = start; i < start + 13 && i < e.Length; i++)
        {
            byte b = e[i];
            if (b == 0x0A) break;
            if (b is >= 0x20 and < 0x7F) sb.Append((char)b);
        }
        return sb.ToString().Trim();
    }

    private static readonly double[] MarketSizes =
        { 10.1, 11.6, 12.5, 13.3, 13.4, 14, 15.6, 16, 17.3, 18, 19.5, 21.5, 23.8, 24, 24.5, 25, 27, 28, 31.5, 32, 34, 38, 43, 49 };

    /// <summary>Diagonal em polegadas, no tamanho como é vendido (15,55" → 15,6"). 0 = sem medida.</summary>
    public static double Inches(int widthMm, int heightMm)
    {
        if (widthMm <= 0 || heightMm <= 0) return 0;
        double d = Math.Sqrt((double)widthMm * widthMm + (double)heightMm * heightMm) / 25.4;
        double best = MarketSizes.OrderBy(s => Math.Abs(s - d)).First();
        return Math.Abs(best - d) <= 0.3 ? best : Math.Round(d, 1);
    }

    private static readonly Dictionary<string, string> PanelMakers = new(StringComparer.OrdinalIgnoreCase)
    {
        ["AUO"] = "AU Optronics", ["BOE"] = "BOE", ["CMN"] = "Innolux", ["CSO"] = "CSOT", ["IVO"] = "InfoVision", ["LGD"] = "LG Display",
        ["LPL"] = "LG Display", ["SDC"] = "Samsung Display", ["SHP"] = "Sharp", ["CHI"] = "Chimei", ["HSD"] = "HannStar", ["NCP"] = "NCP",
        ["LEN"] = "Lenovo", ["AUS"] = "ASUS", ["ACR"] = "Acer", ["AOC"] = "AOC", ["BNQ"] = "BenQ", ["DEL"] = "Dell", ["GSM"] = "LG",
        ["SAM"] = "Samsung", ["HWP"] = "HP", ["HPN"] = "HP", ["PHL"] = "Philips", ["MSI"] = "MSI", ["GBT"] = "Gigabyte", ["VSC"] = "ViewSonic",
        ["HKC"] = "HKC", ["KTC"] = "KTC", ["SNY"] = "Sony", ["XMI"] = "Xiaomi", ["APP"] = "Apple", ["MEI"] = "Panasonic", ["EIZ"] = "EIZO",
        ["NEC"] = "NEC", ["IOC"] = "iiyama", ["TCL"] = "TCL", ["HIQ"] = "Hyundai", ["PGS"] = "Pichau", ["MZI"] = "Mizu",
    };

    /// <summary>"BOE", "LG" etc. pelo código de 3 letras do EDID; sem cadastro, o próprio código.</summary>
    public static string MakerName(string code) => PanelMakers.TryGetValue(code, out var n) ? n : code;

    /// <summary>Tipo de conexão pelo VideoOutputTechnology do Windows (com o EDID para dizer se a tela interna é eDP).</summary>
    public static string ConnectionName(uint? tech, bool displayPort) => tech switch
    {
        null => "",
        0x80000000 => displayPort ? "Interna (eDP)" : "Interna",
        0 => "VGA",
        4 => "DVI",
        5 => "HDMI",
        6 => "Interna (LVDS)",
        10 => "DisplayPort",
        11 => "Interna (eDP)",
        13 => "Interna",
        15 => "Sem fio (Miracast)",
        16 => "USB / adaptador",
        _ => "",
    };

    public static bool IsInternal(ScreenReading s) => s.Connection is 0x80000000 or 6 or 11 or 13;

    // Código de painel: letras e números com pelo menos 3 dígitos (NV156FHM-NX4, B156HAN02.1, LP156WFC-SPD1).
    private static readonly Regex PanelCode = new(@"^(?=(?:.*\d){3})[A-Z0-9][A-Z0-9.\-]{5,}$", RegexOptions.CultureInvariant);

    /// <summary>O código do painel nos textos livres do EDID (o vendido como peça de reposição), ou nulo.</summary>
    public static string? PanelCodeOf(EdidInfo? e) =>
        e?.Texts.Select(t => t.Trim()).Where(t => PanelCode.IsMatch(t)).OrderByDescending(t => t.Length).FirstOrDefault();

    // ---------------- Linhas do relatório ----------------

    private static readonly Regex Placeholder = new(
        @"^(to be filled.*|system (product name|manufacturer|version)|default string|not applicable|none|o\.?e\.?m\.?|n/?a|\s*)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Nome de fábrica de verdade (não "To Be Filled By O.E.M." nem vazio).</summary>
    public static string? Real(string? s) => string.IsNullOrWhiteSpace(s) || Placeholder.IsMatch(s.Trim()) ? null : s.Trim();

    private static ReportNode N(string name, string value) => new(name, value, null);

    /// <summary>"Notebook Dell Inspiron 15 3520" (ou nulo, sem fabricante/modelo de verdade). Usado na dica de troca.</summary>
    public static string? PcName(PcModelReading? pc)
    {
        if (pc is null) return null;
        var maker = Real(pc.Maker);
        var model = Real(pc.CommercialName) ?? Real(pc.Model);
        if (model is null) return null;
        maker = maker?.Replace(" Inc.", "").Replace(" Inc", "").Replace(" Corporation", "").Replace("ASUSTeK COMPUTER INC.", "ASUS").Trim();
        return maker is null || model.StartsWith(maker.Split(' ')[0], StringComparison.OrdinalIgnoreCase) ? model : $"{maker} {model}";
    }

    // Números de série de mentira que as placas trazem de fábrica.
    private static readonly Regex FakeSerial = new(
        @"^(system serial number|chassis serial number|serial ?number|default string|to be filled.*|o\.?e\.?m\.?|none|n/?a|123456789\d*|0+|x+|\.+|-+)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>O número da etiqueta, se for de verdade (não "Default string", "0", "123456789"...).</summary>
    public static string? RealSerial(string? s)
    {
        var v = s?.Trim();
        if (string.IsNullOrEmpty(v) || v.Length < 4 || FakeSerial.IsMatch(v) || v.Distinct().Count() == 1) return null;
        return v;
    }

    private static readonly (string Key, string Name, string Site)[] SupportSites =
    {
        ("dell", "Dell", "dell.com/support"),
        ("lenovo", "Lenovo", "pcsupport.lenovo.com"),
        ("hp", "HP", "support.hp.com"),
        ("hewlett", "HP", "support.hp.com"),
        ("asus", "ASUS", "asus.com/support"),
        ("acer", "Acer", "acer.com/support"),
        ("samsung", "Samsung", "samsung.com/br/support"),
        ("positivo", "Positivo", "meupositivo.com.br"),
        ("vaio", "VAIO", "br.vaio.com/suporte"),
        ("msi", "MSI", "msi.com/support"),
        ("gigabyte", "Gigabyte", "gigabyte.com/support"),
        ("microsoft", "Microsoft", "support.microsoft.com/surface"),
        ("apple", "Apple", "checkcoverage.apple.com"),
    };

    /// <summary>
    /// O número da etiqueta para o destaque do relatório: o nome que o fabricante usa, o número e onde usar.
    /// Nulo quando o Windows não tem um número de verdade (PC montado costuma vir "Default string").
    /// </summary>
    public static ReportSerial? SerialOf(PcModelReading? pc)
    {
        if (pc is null || RealSerial(pc.Serial) is not { } serial) return null;
        string maker = (pc.Maker ?? "").ToLowerInvariant();
        var site = SupportSites.FirstOrDefault(s => System.Text.RegularExpressions.Regex.IsMatch(maker, $@"\b{s.Key}"));
        string label = site.Key == "dell" ? "Service Tag" : "Número de série (S/N)";
        string where = pc.Laptop ? "Está na etiqueta embaixo do notebook." : "Está na etiqueta do gabinete (atrás ou do lado).";
        string use = site.Key is null
            ? "Use no site de suporte do fabricante para ver as peças exatas e a garantia deste aparelho."
            : string.Format(Loc.T("Digite no suporte da {0} ({1}) para ver as peças exatas e a garantia deste aparelho."), site.Name, site.Site);
        return new ReportSerial(label, serial, where, use);
    }

    public static List<ReportNode> ToNodes(PeripheralsReading r)
    {
        var roots = new List<ReportNode>();
        bool laptop = r.Pc?.Laptop == true;
        string? pcName = PcName(r.Pc);

        // Modelo do PC
        if (r.Pc is { } pc)
        {
            var kids = new List<ReportNode> { N("Tipo", laptop ? "Notebook" : "PC de mesa") };
            if (Real(pc.Maker) is { } mk) kids.Add(N("Fabricante", mk));
            if (Real(pc.Model) is { } md) kids.Add(N("Modelo", md));
            if (Real(pc.CommercialName) is { } cn && !string.Equals(cn, Real(pc.Model), StringComparison.OrdinalIgnoreCase)) kids.Add(N("Nome comercial", cn));
            if (!laptop && Real(pc.Model) is null) kids.Add(N("Observação", "PC montado: o modelo de cada peça está nas seções abaixo."));
            roots.Add(new ReportNode("Modelo do PC", null, kids));
        }

        // Telas
        var screens = r.Screens.OrderByDescending(s => IsInternal(s)).ThenByDescending(s => s.Primary).ToList();
        if (screens.Count > 0)
        {
            var list = new List<ReportNode>();
            int external = 0, externals = screens.Count(s => !IsInternal(s));
            foreach (var s in screens)
            {
                bool inside = IsInternal(s);
                string title = inside ? (laptop ? "Tela do notebook" : "Tela interna")
                                      : externals > 1 ? $"Monitor externo {++external}" : "Monitor externo";
                var e = s.Edid;
                var kids = new List<ReportNode>();
                var makerCode = e?.MakerCode ?? s.WmiMakerCode;
                if (!string.IsNullOrWhiteSpace(makerCode)) kids.Add(N(inside ? "Fabricante do painel" : "Fabricante", MakerName(makerCode!)));
                var name = e?.Name ?? s.WmiName;
                if (!string.IsNullOrWhiteSpace(name)) kids.Add(N("Modelo", name!.Trim()));
                var panel = PanelCodeOf(e);
                if (panel is not null) kids.Add(N("Código do painel", panel));
                double inches = e is null ? 0 : Inches(e.WidthMm, e.HeightMm);
                if (inches > 0)
                    kids.Add(N("Tamanho", string.Format(CultureInfo.CurrentCulture, "{0} polegadas ({1} x {2} cm)",
                        inches.ToString("0.#", CultureInfo.CurrentCulture),
                        (e!.WidthMm / 10.0).ToString("0.#", CultureInfo.CurrentCulture), (e.HeightMm / 10.0).ToString("0.#", CultureInfo.CurrentCulture))));
                if (e is { NativeWidth: > 0, NativeHeight: > 0 }) kids.Add(N("Resolução nativa", $"{e.NativeWidth} x {e.NativeHeight}"));
                if (s.Width > 0 && s.Height > 0)
                    kids.Add(N("Em uso", s.Hz > 1 ? $"{s.Width} x {s.Height} a {s.Hz} Hz" : $"{s.Width} x {s.Height}"));
                if (s.MaxHz > 1) kids.Add(N("Taxa máxima nessa resolução", $"{s.MaxHz} Hz"));
                var conn = ConnectionName(s.Connection, e?.DisplayPort == true);
                if (conn.Length > 0) kids.Add(N("Conexão", conn));
                int year = e?.Year > 0 ? e.Year : s.WmiYear;
                if (year > 1990) kids.Add(N("Fabricado em", year.ToString(CultureInfo.InvariantCulture)));
                if (e is not null) kids.Add(N("Código do produto", $"{e.MakerCode} {e.ProductCode:X4}"));
                if (inside && laptop)
                    kids.Add(N("Para trocar", panel is not null
                        ? $"Procure pelo código do painel {panel}. Outro painel serve se tiver o mesmo tamanho, resolução, conector e número de pinos."
                        : pcName is not null ? $"Procure pela tela do {pcName}, com o mesmo tamanho e resolução."
                                             : "Procure pelo modelo do notebook, com o mesmo tamanho e resolução."));
                list.Add(new ReportNode(title, null, kids));
            }
            roots.Add(new ReportNode("Telas e monitores", null, list));
        }

        // Teclado e mouse
        var inputs = r.Inputs.Where(i => i.Keyboard || i.Mouse).ToList();
        if (inputs.Count > 0 || !string.IsNullOrWhiteSpace(r.KeyboardLayout))
        {
            var list = new List<ReportNode>();
            foreach (var i in inputs.OrderBy(i => i.Bus == InputBus.BuiltIn ? 0 : 1).ThenByDescending(i => i.Keyboard))
            {
                string name = i.Bus == InputBus.BuiltIn
                    ? (i.Keyboard ? (laptop ? "Teclado do notebook" : "Teclado embutido") : laptop ? "Touchpad do notebook" : "Mouse embutido")
                    : i.Bus == InputBus.Ps2 ? (i.Keyboard ? "Teclado PS/2" : "Mouse PS/2") : i.Name;
                var kids = new List<ReportNode>
                {
                    N("Tipo", i.Keyboard && i.Mouse ? "Teclado e mouse (o Windows vê as duas funções)" : i.Keyboard ? "Teclado" : "Mouse"),
                    N("Conexão", i.Bus switch
                    {
                        InputBus.Usb => "USB",
                        InputBus.Bluetooth => "Bluetooth",
                        InputBus.Ps2 => "PS/2",
                        _ => laptop ? "Embutido no notebook" : "Embutido",
                    }),
                };
                if (i.UsbCode is { Length: > 0 } code) kids.Add(N("Código USB", code));
                if (i.Bus == InputBus.BuiltIn && i.Keyboard && laptop)
                    kids.Add(N("Para trocar", pcName is null
                        ? "Procure pelo modelo do notebook e pelo mesmo layout de teclado."
                        : string.IsNullOrWhiteSpace(r.KeyboardLayout)
                            ? $"Procure por teclado do {pcName}."
                            : $"Procure por teclado do {pcName}, layout {r.KeyboardLayout!.Trim()}."));
                list.Add(new ReportNode(name, null, kids));
            }
            if (!string.IsNullOrWhiteSpace(r.KeyboardLayout)) list.Add(N("Layout do teclado no Windows", r.KeyboardLayout!.Trim()));
            roots.Add(new ReportNode("Teclado e mouse", null, list));
        }
        return roots;
    }

    // ---------------- Teclado e mouse (puro) ----------------

    private static readonly Regex Generic = new(
        @"^(usb (composite|input) device|dispositivo (composto|de entrada) usb|dispositivo usb composto|hid[- ].*|.*compat[ií]vel com hid|hid-compliant.*|dispositivo de teclado hid|teclado padr[aã]o.*)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Nome genérico do Windows ("Dispositivo de Entrada USB"), que não ajuda a achar o modelo.</summary>
    public static bool IsGenericName(string? name) => string.IsNullOrWhiteSpace(name) || Generic.IsMatch(name.Trim());
}
