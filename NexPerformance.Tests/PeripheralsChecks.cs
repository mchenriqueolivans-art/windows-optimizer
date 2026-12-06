using ResetExplode;

/// <summary>Telas (EDID), teclado/mouse e o relatório completo (diagnóstico, peças, modelo do PC).</summary>
public static class PeripheralsChecks
{
    /// <summary>EDID de um painel de notebook como o BOE NV156FHM-NX4 (com série, que precisa sumir).</summary>
    private static byte[] Edid(string? name = null)
    {
        var e = new byte[128];
        new byte[] { 0, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0 }.CopyTo(e, 0);
        int m = ((('B' - 'A' + 1) & 31) << 10) | ((('O' - 'A' + 1) & 31) << 5) | (('E' - 'A' + 1) & 31);
        e[8] = (byte)(m >> 8); e[9] = (byte)m;
        e[10] = 0xCC; e[11] = 0x0A;           // produto 0ACC
        e[16] = 2; e[17] = 30;                // 2020
        e[20] = 0x80 | 5;                     // digital, DisplayPort
        e[21] = 34; e[22] = 19;               // cm
        // Modo nativo 1920x1080, 344 x 194 mm
        e[54] = 0x01; e[55] = 0x1D;           // pixel clock (não zero)
        e[56] = 0x80; e[58] = 0x70;           // 0x780 = 1920
        e[59] = 0x38; e[61] = 0x40;           // 0x438 = 1080
        e[66] = 344 & 0xFF; e[67] = 194; e[68] = (byte)(((344 >> 8) << 4) | (194 >> 8));
        void Text(int o, byte tag, string s)
        {
            e[o + 3] = tag;
            var b = System.Text.Encoding.ASCII.GetBytes(s.PadRight(13).Substring(0, 13));
            b.CopyTo(e, o + 5);
            if (s.Length < 13) e[o + 5 + s.Length] = 0x0A;
        }
        Text(72, 0xFF, "SN123456789");
        Text(90, 0xFE, "BOE CQ");
        Text(108, name is null ? (byte)0xFE : (byte)0xFC, name ?? "NV156FHM-NX4");
        return e;
    }

    public static void Run(Action<bool, string> check)
    {
        var edid = Peripherals.ParseEdid(Edid());
        check(edid is { MakerCode: "BOE", ProductCode: 0x0ACC, Year: 2020, NativeWidth: 1920, NativeHeight: 1080, WidthMm: 344, HeightMm: 194, DisplayPort: true },
            "Telas: EDID lido (fabricante, produto, ano, resolução nativa e tamanho em mm)");
        check(edid!.Texts.Contains("NV156FHM-NX4") && !edid.Texts.Any(t => t.Contains("SN123")) && edid.Name is null,
            "Telas: número de série do EDID fica de fora");
        check(Peripherals.PanelCodeOf(edid) == "NV156FHM-NX4", "Telas: código do painel encontrado (não o texto 'BOE CQ')");
        check(Peripherals.ParseEdid(new byte[10]) is null && Peripherals.ParseEdid(new byte[128]) is null, "Telas: bytes que não são EDID não viram tela");
        check(Peripherals.Inches(344, 194) == 15.6 && Peripherals.Inches(597, 336) == 27 && Peripherals.Inches(527, 296) == 23.8 && Peripherals.Inches(0, 0) == 0,
            "Telas: polegadas no tamanho em que a tela é vendida");
        check(Peripherals.ConnectionName(0x80000000, true) == "Interna (eDP)" && Peripherals.ConnectionName(5, false) == "HDMI" && Peripherals.ConnectionName(null, false) == "",
            "Telas: tipo de conexão");
        check(Peripherals.Real("To Be Filled By O.E.M.") is null && Peripherals.Real("System Product Name") is null && Peripherals.Real("Inspiron 15 3520") == "Inspiron 15 3520",
            "Modelo do PC: nome de fábrica genérico não conta");
        check(Peripherals.IsGenericName("Dispositivo de Entrada USB") && Peripherals.IsGenericName("Mouse compatível com HID") && !Peripherals.IsGenericName("Gaming KB"),
            "Teclado e mouse: nome genérico do Windows reconhecido");

        var laptop = new PeripheralsReading(
            new PcModelReading("Dell Inc.", "Inspiron 15 3520", null, true),
            new[] { new ScreenReading(edid, null, "BOE", 2020, 0x80000000, 1920, 1080, 144, 144, true),
                    new ScreenReading(Peripherals.ParseEdid(Edid("LG ULTRAGEAR")), null, null, 0, 10, 2560, 1440, 60, 165, false) },
            new[] { new InputDeviceReading("x", true, false, InputBus.BuiltIn, null), new InputDeviceReading("x", false, true, InputBus.BuiltIn, null),
                    new InputDeviceReading("Gaming KB", true, true, InputBus.Usb, "258A:002A") },
            "Português (Brasil ABNT2)");
        var nodes = Peripherals.ToNodes(laptop);
        var text = ReportBuilder.Text(new ReportData { Peripherals = nodes, Date = new DateTime(2026, 12, 3, 10, 0, 0) });
        check(text.Contains("== MODELO DO PC ==") && text.Contains("Modelo: Inspiron 15 3520") && text.Contains("Tipo: Notebook"), "Relatório: modelo do notebook");
        check(text.Contains("Tela do notebook") && text.Contains("Código do painel: NV156FHM-NX4") && text.Contains("1920 x 1080 a 144 Hz") && text.Contains("Interna (eDP)")
              && text.Contains("Procure pelo código do painel NV156FHM-NX4"), "Relatório: tela do notebook com código do painel e como trocar");
        check(text.Contains("Monitor externo") && text.Contains("Modelo: LG ULTRAGEAR") && text.Contains("Taxa máxima nessa resolução: 165 Hz") && text.Contains("Conexão: DisplayPort"),
            "Relatório: monitor externo com modelo e taxa máxima");
        check(text.Contains("Teclado do notebook") && text.Contains("Procure por teclado do Dell Inspiron 15 3520, layout Português (Brasil ABNT2).")
              && text.Contains("Touchpad do notebook") && text.Contains("Gaming KB") && text.Contains("Código USB: 258A:002A"),
            "Relatório: teclado do notebook com modelo e layout para troca, e o teclado USB pelo nome");
        check(!text.Contains("SN123"), "Relatório: série da tela nunca aparece");
        var html = ReportBuilder.Html(new ReportData { Peripherals = nodes });
        check(html.Contains("NV156FHM-NX4") && html.Contains("Teclado e mouse") && !html.Contains("SN123"), "Relatório HTML/PDF: telas e teclado incluídos");

        // Diagnóstico e peças no relatório
        var full = new ReportData
        {
            Date = new DateTime(2026, 12, 3, 10, 0, 0),
            HealthScore = 67,
            HealthBand = "Razoável  •  Há o que melhorar",
            Findings = new()
            {
                new("Memória abaixo da velocidade nominal", "A RAM roda a 2667 de 3200 MT/s.", ReportBuilder.Warning, "Confira no BIOS/UEFI se o perfil XMP/EXPO está ligado."),
                new("Monitor", "144 Hz em 1920 x 1080.", ReportBuilder.Ok, null),
            },
            Parts = new ReportParts("NOTEBOOK", "Notebook: processador e placa de vídeo não são trocáveis", "Detalhe.", null, "Core i5-1235U", "Iris Xe Graphics",
                new(), new(), new() { new("Base cooler turbo para notebook gamer", "Para notebook", "Ajuda o notebook a ficar mais frio.", null, null) }),
        };
        var t2 = ReportBuilder.Text(full);
        check(t2.Contains("== DIAGNÓSTICO ==") && t2.Contains("Nota do PC: 67/100") && t2.Contains("- [ATENÇÃO] Memória abaixo da velocidade nominal")
              && t2.Contains("Como resolver: Confira no BIOS/UEFI") && t2.Contains("- Monitor: 144 Hz em 1920 x 1080."),
            "Relatório: nota, problemas com como resolver e o que foi conferido");
        check(t2.Contains("== PEÇAS RECOMENDADAS ==") && t2.Contains("Base cooler turbo para notebook gamer (Para notebook)"), "Relatório: peças e acessórios recomendados");
        check(t2.IndexOf("== DIAGNÓSTICO ==") < t2.IndexOf("== SISTEMA ==") && t2.IndexOf("== PEÇAS RECOMENDADAS ==") < t2.IndexOf("== OTIMIZAÇÃO APLICADA =="),
            "Relatório: diagnóstico no começo, peças antes da otimização");
        var h2 = ReportBuilder.Html(full);
        check(h2.Contains("67<small>/100</small>") && !h2.Contains("Como resolver") && !h2.Contains("Memória abaixo da velocidade nominal")
              && h2.Contains("Conferido neste PC") && h2.Contains("Base cooler turbo"), "Relatório HTML/PDF: nota, conferidos e peças, sem os cartões de problema");
        check(ReportBuilder.Json(full).Contains("\"nota_do_pc\": 67"), "Relatório JSON: nota do PC");

        // Número da etiqueta (Service Tag) em destaque
        check(Peripherals.RealSerial("Default string") is null && Peripherals.RealSerial("System Serial Number") is null && Peripherals.RealSerial("0") is null
              && Peripherals.RealSerial("123456789") is null && Peripherals.RealSerial("00000000") is null && Peripherals.RealSerial(" 7XK2QF3 ") == "7XK2QF3",
            "Etiqueta: número de fábrica falso não conta");
        var dell = Peripherals.SerialOf(new PcModelReading("Dell Inc.", "Inspiron 15 3520", null, true, "7XK2QF3"));
        check(dell is { Label: "Service Tag", Value: "7XK2QF3" } && dell.Where.Contains("embaixo do notebook") && dell.Use.Contains("dell.com/support"),
            "Etiqueta: Dell vira Service Tag com o site de suporte");
        var lenovo = Peripherals.SerialOf(new PcModelReading("LENOVO", "20W0", "ThinkPad T14", true, "PF2ABCDE"));
        check(lenovo is { Label: "Número de série (S/N)" } && lenovo.Use.Contains("pcsupport.lenovo.com"), "Etiqueta: Lenovo com o site certo");
        check(Peripherals.SerialOf(new PcModelReading("ASRock", "B550", null, false, "Default string")) is null
              && Peripherals.SerialOf(new PcModelReading("Dell Inc.", "X", null, true)) is null, "Etiqueta: sem número de verdade, sem destaque");
        var withTag = new ReportData { Date = new DateTime(2026, 12, 3, 10, 0, 0), Serial = dell, Peripherals = nodes };
        var th = ReportBuilder.Html(withTag);
        check(th.Contains("class=\"serial\"") && th.Contains("7XK2QF3") && th.IndexOf("7XK2QF3") < th.IndexOf("Telas e monitores")
              && th.Contains("Fora o número da etiqueta do PC"), "Relatório HTML/PDF: Service Tag em destaque no topo");
        var tt = ReportBuilder.Text(withTag);
        check(tt.Contains("Service Tag: 7XK2QF3") && tt.IndexOf("Service Tag") < tt.IndexOf("== MODELO DO PC =="), "Relatório TXT: Service Tag logo no começo");
        check(ReportBuilder.Json(withTag).Contains("\"numero\": \"7XK2QF3\""), "Relatório JSON: Service Tag");
        check(!ReportBuilder.Html(new ReportData { Peripherals = nodes }).Contains("class=\"serial\""), "Relatório: sem etiqueta, sem o quadro");
    }
}
