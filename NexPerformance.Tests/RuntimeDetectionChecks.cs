using ResetExplode;

/// <summary>
/// Visual C++ 2005–2013 no passo 1.3 (dono, 5 Dez 2026): a detecção lê Programas e Recursos pelo nome que o instalador
/// oficial grava. Os nomes abaixo são os reais de um PC com tudo instalado (espaços e maiúsculas como estão).
/// </summary>
static class RuntimeDetectionChecks
{
    private static readonly string?[] RealPc =
    {
        "Microsoft Visual C++ 2005 Redistributable",
        "Microsoft Visual C++ 2005 Redistributable (x64)",
        "Microsoft Visual C++ 2008 Redistributable - x64 9.0.30729.6161",
        "Microsoft Visual C++ 2008 Redistributable - x86 9.0.30729.6161",
        "Microsoft Visual C++ 2010  x64 Redistributable - 10.0.40219",
        "Microsoft Visual C++ 2010  x86 Redistributable - 10.0.40219",
        "Microsoft Visual C++ 2012 Redistributable (x64) - 11.0.61030",
        "Microsoft Visual C++ 2012 Redistributable (x86) - 11.0.61030",
        "Microsoft Visual C++ 2012 x64 Additional Runtime - 11.0.61030",
        "Microsoft Visual C++ 2012 x64 Minimum Runtime - 11.0.61030",
        "Microsoft Visual C++ 2012 x86 Additional Runtime - 11.0.61030",
        "Microsoft Visual C++ 2012 x86 Minimum Runtime - 11.0.61030",
        "Microsoft Visual C++ 2013 Redistributable (x64) - 12.0.40664",
        "Microsoft Visual C++ 2013 Redistributable (x86) - 12.0.40664",
        "Microsoft Visual C++ 2013 x64 Additional Runtime - 12.0.40664",
        "Microsoft Visual C++ 2013 x64 Minimum Runtime - 12.0.40664",
        "Microsoft Visual C++ 2013 x86 Additional Runtime - 12.0.40664",
        "Microsoft Visual C++ 2013 x86 Minimum Runtime - 12.0.40664",
        "Microsoft Visual C++ 2015-2022 Redistributable (x64) - 14.51.36231",
        "Microsoft Visual C++ 2015-2022 Redistributable (x86) - 14.51.36231",
        "Microsoft Visual C++ 2022 X64 Additional Runtime - 14.51.36231",
        "Microsoft Visual C++ 2022 X64 Debug Runtime - 14.44.35211",
        "Microsoft Visual C++ 2022 X64 Minimum Runtime - 14.51.36231",
        "Microsoft Visual C++ 2022 X86 Additional Runtime - 14.51.36231",
        "Microsoft Visual C++ 2022 X86 Debug Runtime - 14.44.35211",
        "Microsoft Visual C++ 2022 X86 Minimum Runtime - 14.51.36231",
        "NVIDIA Graphics Driver 581.57",
        null,
    };

    public static void Run(Action<bool, string> check)
    {
        bool Has(string id, params string?[] names) => RuntimeDetection.LegacyInstalled(id, names);
        var ids = RuntimeDetection.LegacyIds.ToArray();

        check(ids.Length == 10 && ids.All(id => Has(id, RealPc)),
            "Old Visual C++: 2005, 2008, 2010, 2012 and 2013 (x64 and x86) are all found among the real entries of a PC that has them");
        // Tirando só as entradas de um ano/arquitetura, só aquele passa a faltar: prende cada id ao seu ano e arquitetura.
        static bool Owns(string id, string? name)
        {
            var year = id.Substring("vcredist-".Length, 4);
            var arch = id[^3..];
            if (name is null || !name.Contains("C++ " + year + " ", StringComparison.Ordinal)) return false;
            // O 2005 de 32 bits não traz a arquitetura no nome.
            return year == "2005" && arch == "x86"
                ? !name.Contains("x64", StringComparison.OrdinalIgnoreCase)
                : name.Contains(arch, StringComparison.OrdinalIgnoreCase);
        }
        check(ids.All(id => RealPc.Where(name => !Owns(id, name)).ToArray() is var reduced &&
                            reduced.Length < RealPc.Length && !Has(id, reduced) &&
                            ids.Where(other => other != id).All(other => Has(other, reduced))),
            "Old Visual C++: removing one year/architecture makes exactly that one missing (each id is tied to its own year and architecture)");
        var modern = RealPc.Where(name => name?.Contains("2015-2022") == true || name?.Contains("2022 X") == true).ToArray();
        check(modern.Length == 8 && ids.All(id => !Has(id, modern)),
            "Old Visual C++: the 2015-2022 entries never count as any old year");

        // 2012/2013: os DLLs vêm do par Minimum + Additional; o "Redistributable" sozinho é só o registro do pacote.
        const string bundle = "Microsoft Visual C++ 2013 Redistributable (x64) - 12.0.40664";
        const string min64 = "Microsoft Visual C++ 2013 x64 Minimum Runtime - 12.0.40664";
        const string add64 = "Microsoft Visual C++ 2013 x64 Additional Runtime - 12.0.40664";
        const string add86 = "Microsoft Visual C++ 2013 x86 Additional Runtime - 12.0.40664";
        check(!Has("vcredist-2013-x64", bundle) && !Has("vcredist-2013-x64", bundle, min64) && Has("vcredist-2013-x64", min64, add64) &&
              !Has("vcredist-2013-x64", min64, add86) && !Has("vcredist-2013-x86", min64, add64) &&
              !Has("vcredist-2012-x64", "Microsoft Visual C++ 2012 Redistributable (x64) - 11.0.61030"),
            "Old Visual C++ 2012/2013: the Minimum + Additional pair of the same architecture counts; the package entry alone (DLLs gone) does not");
        check(!Has("vcredist-2008-x86", "Microsoft Visual C++ 2008 ATL Update kb973924 - x86 9.0.30729.4148") &&
              !Has("vcredist-2013-x64", "Microsoft Visual C++ 2013 x64 Debug Runtime - 12.0.40664", add64) &&
              !Has("vcredist-2005-x86", "Microsoft Visual C++ 2005 ATL Update kb973923 - x86 8.0.50727.4053") &&
              !Has("vcredist-2010-x64", "Microsoft Visual C++ 2010  x64 Minimum Runtime - 10.0.40219"),
            "Old Visual C++: ATL Update and Debug Runtime entries never count; 2005-2010 need their Redistributable entry");

        check(Has("vcredist-2005-x86", "Microsoft Visual C++ 2005 Redistributable") && !Has("vcredist-2005-x64", "Microsoft Visual C++ 2005 Redistributable") &&
              Has("vcredist-2005-x64", "Microsoft Visual C++ 2005 Redistributable (x64)") && !Has("vcredist-2005-x86", "Microsoft Visual C++ 2005 Redistributable (x64)"),
            "Old Visual C++: the 32-bit 2005 entry has no architecture in its name and counts only as x86");
        check(Has("vcredist-2010-x64", "MICROSOFT VISUAL C++ 2010   X64 REDISTRIBUTABLE - 10.0.40219") &&
              !Has("vcredist-2010-x86", "Microsoft Visual C++ 2010  x64 Redistributable - 10.0.40219"),
            "Old Visual C++: case and repeated spaces do not matter, the architecture does");

        // Só o que FALTA é instalado: versão antiga já instalada conta (o Hermes nunca troca o que o PC já tem)...
        check(Has("vcredist-2010-x64", "Microsoft Visual C++ 2010  x64 Redistributable - 10.0.30319") &&
              Has("vcredist-2013-x64", "Microsoft Visual C++ 2013 x64 Minimum Runtime - 12.0.30501", "Microsoft Visual C++ 2013 x64 Additional Runtime - 12.0.30501") &&
              Has("vcredist-2005-x86", "Microsoft Visual C++ 2005 Redistributable"),
            "Old Visual C++: an older build already installed counts as installed (only missing runtimes are installed; nothing is replaced)");
        // ...menos o 2008: as versões convivem lado a lado, então abaixo do 6161 o 6161 entra AO LADO (nada é trocado).
        check(!Has("vcredist-2008-x86", "Microsoft Visual C++ 2008 Redistributable - x86 9.0.30729.17") &&
              !Has("vcredist-2008-x86", "Microsoft Visual C++ 2008 Redistributable - x86 9.0.21022") &&
              !Has("vcredist-2008-x86", "Microsoft Visual C++ 2008 Redistributable - KB2467174 - x86 9.0.30729.5570") &&
              !Has("vcredist-2008-x64", "Microsoft Visual C++ 2008 Redistributable - x64 9.0.30729.4148") &&
              !Has("vcredist-2008-x86", "Microsoft Visual C++ 2008 Redistributable - x86") &&
              Has("vcredist-2008-x86", "Microsoft Visual C++ 2008 Redistributable - x86 9.0.30729.17", "Microsoft Visual C++ 2008 Redistributable - x86 9.0.30729.6161") &&
              Has("vcredist-2008-x64", "Microsoft Visual C++ 2008 Redistributable - KB2538243 - x64 9.0.30729.6161") &&
              !Has("vcredist-2008-x64", "Microsoft Visual C++ 2008 Redistributable - x86 9.0.30729.6161"),
            "Old Visual C++ 2008: only 9.0.30729.6161 or newer counts (older side-by-side builds get 6161 next to them)");
        check(!Has("vcredist-2005-x86", "Microsoft Visual C++ 2005 Redistributable (IA64)") &&
              !Has("vcredist-2005-x64", "Microsoft Visual C++ 2005 Redistributable (IA64)") &&
              !Has("vcredist-2010-x64", "Microsoft Visual C++ 2010  arm64 Redistributable - 10.0.40219") &&
              !Has("vcredist-2013-x64", "Microsoft Visual Studio 2013 x64 Minimum Runtime", "Microsoft Visual Studio 2013 x64 Additional Runtime") &&
              !Has("vcredist-2010-x64", "Microsoft Visual C++ 20105 x64 Redistributable") &&
              !Has("vcredist-2010-x64", (string?)null) && !Has("vcredist-2010-x64"),
            "Old Visual C++: IA64/ARM64 entries, other products, empty names and an empty list never count");
        check(!RuntimeDetection.IsLegacy("vcredist-x64") && !RuntimeDetection.IsLegacy("directx") &&
              !Has("directx", RealPc) && !Has("vcredist-2014-x64", RealPc),
            "Old Visual C++: the 2015-2022 and DirectX ids keep their own detection; unknown ids are never installed");

        // ---- o catálogo: cada pacote uma vez, só pelo winget, instalação direta com os argumentos fixos ----
        var packages = TweakCatalog.RuntimePackages;
        var legacy = packages.Where(package => RuntimeDetection.IsLegacy(package.Id)).ToArray();
        check(packages.Select(package => package.Id).Distinct().Count() == packages.Count &&
              packages.Select(package => package.PackageId).Distinct().Count() == packages.Count &&
              legacy.Select(package => package.Id).OrderBy(id => id, StringComparer.Ordinal).SequenceEqual(ids.OrderBy(id => id, StringComparer.Ordinal)) &&
              legacy.All(package => package.Id["vcredist-".Length..] is var yearArch &&
                                    package.PackageId == "Microsoft.VCRedist." + yearArch.Replace('-', '.') &&
                                    package.Title == "Visual C++ " + yearArch.Replace('-', ' ') && package.InstallerType is null),
            "Catalog: Visual C++ 2005-2013 (x64 and x86) are listed once each, with Microsoft's own winget package ids");
        var infos = packages.ToDictionary(package => package.Id, package => WingetLocator.InstallStartInfo(@"C:\x\winget.exe", package.PackageId).ArgumentList.ToArray());
        check(packages.All(package => infos[package.Id] is var args && args[2] == package.PackageId && args.Contains("--exact") &&
                                      args.Contains("--silent") && args.Contains("--force") && args.Contains("winget") && !args.Contains("--no-upgrade")),
            "Catalog: every component goes through winget's fixed silent install with --force (a direct install, never turned into an upgrade that uninstalls first)");
        check(infos["directx"].SkipWhile(arg => arg != "--installer-type").Skip(1).FirstOrDefault() == "exe" &&
              infos.Where(pair => pair.Key != "directx").All(pair => !pair.Value.Contains("--installer-type")),
            "Catalog: DirectX asks winget for Microsoft's exe installer (the store package does not put d3dx9_43.dll in Windows); the rest use the default");
        check(TweakCatalog.Prepare(TweakTestData.Desktop("NVIDIA")).Single(step => step.Id == "1.3").Expected == TimeSpan.FromMinutes(5),
            "Step 1.3 expects 5 minutes now that it checks 13 packages");
    }
}
