namespace ResetExplode;

/// <summary>Nomes curtos de CPU e GPU para exibição.</summary>
public static class HardwareNames
{
    /// <summary>Nomes curtos: "RTX 5070", "Ryzen 7 7700X".</summary>
    public static string ShortGpuName(string name)
    {
        string s = name.Replace("(TM)", "").Replace("(R)", "");
        foreach (var w in new[] { "NVIDIA", "GeForce", "AMD", "Intel" }) s = s.Replace(w, "");
        if (s.Contains("Radeon RX")) s = s.Replace("Radeon", "");             // "Radeon RX 9070 XT" → "RX 9070 XT"
        s = string.Join(' ', s.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (s.StartsWith("Arc") && s.EndsWith(" Graphics")) s = s[..^9];        // "Arc B580 Graphics" → "Arc B580"
        return s;                                                              // iGPU AMD fica "Radeon Graphics"
    }

    /// <summary>
    /// Gráficos integrados reconhecidos pelo nome: Intel UHD/Iris/HD Graphics e "Arc Graphics" sem número,
    /// AMD "Radeon Graphics", "Radeon 780M", "Vega 8 Graphics". Placas dedicadas (GeForce, Radeon RX, Arc A/B) → false.
    /// Nome desconhecido → false (sem falso aviso).
    /// </summary>
    public static bool IsIntegratedGpu(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        var s = name.Replace("(TM)", "").Replace("(R)", "");
        const System.Text.RegularExpressions.RegexOptions ci = System.Text.RegularExpressions.RegexOptions.IgnoreCase;
        return System.Text.RegularExpressions.Regex.IsMatch(s, @"\b(UHD|Iris|HD)\b.*Graphics", ci)
            || System.Text.RegularExpressions.Regex.IsMatch(s, @"^\s*Intel\s+Arc\s+Graphics\s*$", ci)
            || System.Text.RegularExpressions.Regex.IsMatch(s, @"\bRadeon\s+(Graphics|Vega\b|\d{3}M\b)", ci)
            || System.Text.RegularExpressions.Regex.IsMatch(s, @"\bVega\s+\d+\s+Graphics", ci);
    }

    public static string ShortCpuName(string name)
    {
        string s = name.Replace("AMD", "").Replace("Intel(R)", "").Replace("(R)", "").Replace("(TM)", "").Replace("Core(TM)", "Core");
        int i = s.IndexOf("-Core", StringComparison.OrdinalIgnoreCase);
        if (i > 0) s = s[..s.LastIndexOf(' ', i)];       // "Ryzen 7 7700X 8-Core Processor" → "Ryzen 7 7700X"
        s = s.Replace("Processor", "").Replace("CPU", "");
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\d+th Gen\s*", ""); // "13th Gen Core i7-13700K"
        int at = s.IndexOf('@');
        if (at > 0) s = s[..at];                          // "Core i5-12400F CPU @ 2.50GHz"
        return string.Join(' ', s.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}
