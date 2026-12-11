using ResetExplode;

/// <summary>Tema Singularity (3 Dez 2026): a conversão das cores do Hermes para o escuro.</summary>
static class ThemeChecks
{
    static double L(byte r, byte g, byte b) => ThemeColors.ToHsl(r, g, b).L;
    static double H(byte r, byte g, byte b) => ThemeColors.ToHsl(r, g, b).H;

    public static void Run(Action<bool, string> check)
    {
        check(ThemeColors.Normalize("SINGULARITY") == "singularity" && ThemeColors.Normalize(null) == "hidra" &&
              ThemeColors.Normalize("qualquer") == "hidra" && ThemeColors.Normalize("hermes") == "hidra" &&
              ThemeColors.Toggle("hidra") == "singularity" && ThemeColors.Toggle("singularity") == "hidra",
            "Theme: saved value is normalized (the old white 'hermes' opens HIDRA) and the logo click toggles HIDRA/Singularity");

        var hWhite = ThemeColors.ToHidra(0xFF, 0xFF, 0xFF, 0xFF, ColorRole.Background);
        var hBlue = ThemeColors.ToHidra(0xFF, 0x25, 0x63, 0xEB, ColorRole.Background);
        var hText = ThemeColors.ToHidra(0xFF, 0x17, 0x20, 0x33, ColorRole.Foreground);
        var hPurple = ThemeColors.ToHidra(0xFF, 0x7C, 0x3A, 0xED, ColorRole.Background);
        var hRed = ThemeColors.ToHidra(0xFF, 0xDC, 0x26, 0x26, ColorRole.Foreground);
        check(L(hWhite.R, hWhite.G, hWhite.B) < 0.06 && Math.Abs(H(hBlue.R, hBlue.G, hBlue.B) - 160) < 8 &&
              L(hText.R, hText.G, hText.B) > 0.80 && Math.Abs(H(hPurple.R, hPurple.G, hPurple.B) - 172) < 6 &&
              (H(hRed.R, hRed.G, hRed.B) < 10 || H(hRed.R, hRed.G, hRed.B) > 350),
            "Theme HIDRA: white becomes near-black, blue becomes emerald, purple becomes turquoise, text turns light, red stays red");

        var white = ThemeColors.ToSingularity(0xFF, 0xFF, 0xFF, 0xFF, ColorRole.Background);
        var page = ThemeColors.ToSingularity(0xFF, 0xF3, 0xF6, 0xFB, ColorRole.Background);
        check(L(white.R, white.G, white.B) < 0.06 && L(page.R, page.G, page.B) < 0.10 && white.A == 0xFF,
            "Theme: white cards and the light page become near-black surfaces");

        var text = ThemeColors.ToSingularity(0xFF, 0x17, 0x20, 0x33, ColorRole.Foreground);
        var onButton = ThemeColors.ToSingularity(0xFF, 0xFF, 0xFF, 0xFF, ColorRole.Foreground);
        check(L(text.R, text.G, text.B) > 0.80 && onButton == (0xFF, 0xFF, 0xFF, 0xFF),
            "Theme: dark text turns light; white text on a colored button stays white");

        var blue = ThemeColors.ToSingularity(0xFF, 0x25, 0x63, 0xEB, ColorRole.Background);
        var blueText = ThemeColors.ToSingularity(0xFF, 0x25, 0x63, 0xEB, ColorRole.Foreground);
        var hb = H(blue.R, blue.G, blue.B);
        check(hb > 255 && hb < 285 && L(blueText.R, blueText.G, blueText.B) >= 0.69,
            "Theme: Hermes blue becomes violet, and blue text becomes bright neon violet");

        var green = ThemeColors.ToSingularity(0xFF, 0x16, 0xA3, 0x4A, ColorRole.Foreground);
        var red = ThemeColors.ToSingularity(0xFF, 0xDC, 0x26, 0x26, ColorRole.Foreground);
        check(Math.Abs(H(green.R, green.G, green.B) - 142) < 6 && (H(red.R, red.G, red.B) < 10 || H(red.R, red.G, red.B) > 350),
            "Theme: warning colors keep their meaning (green stays green, red stays red)");

        var shadow = ThemeColors.ToSingularity(0x22, 0x00, 0x00, 0x00, ColorRole.Background);
        var sheen = ThemeColors.ToSingularity(0x40, 0xFF, 0xFF, 0xFF, ColorRole.Background);
        var line = ThemeColors.ToSingularity(0xFF, 0xE6, 0xEB, 0xF2, ColorRole.Border);
        check(shadow == (0x22, 0, 0, 0) && sheen.A < 0x20 && sheen.R == 0xFF && line.A < 0x30 && line.R == 0xFF,
            "Theme: shadows stay, glass sheen gets subtler, light borders become thin light lines");

        check(ThemeColors.RoleForKey("C.fg.FF172033") == ColorRole.Foreground && ThemeColors.RoleForKey("B.bd.FFE6EBF2") == ColorRole.Border &&
              ThemeColors.RoleForKey("Muted") == ColorRole.Foreground && ThemeColors.RoleForKey("GlassEdge") == ColorRole.Border &&
              ThemeColors.RoleForKey("Card") == ColorRole.Background && ThemeColors.RoleForKey("BlueShadow") == ColorRole.Glow,
            "Theme: palette keys carry their role (text, border, glow, background)");

        var rt = ThemeColors.Rgb(0xFF, 266, 0.8, 0.5);
        var back = ThemeColors.ToHsl(rt.R, rt.G, rt.B);
        check(Math.Abs(back.H - 266) < 1.5 && Math.Abs(back.S - 0.8) < 0.02 && Math.Abs(back.L - 0.5) < 0.01,
            "Theme: HSL conversion round-trips");
    }
}
