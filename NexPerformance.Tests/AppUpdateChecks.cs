using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using ResetExplode;

/// <summary>Atualização automática (3 Dez 2026): oferta assinada, extração do pacote, sobras e linha de comando.</summary>
static class AppUpdateChecks
{
    public static void Run(Action<bool, string> check)
    {
        Offer(check);
        Package(check);
        CommandLine(check);
    }

    private static HermesUpdateJson Signed(ECDsa key, string version, long size, string sha, string notes = "Novidades")
    {
        var signature = key.SignData(Encoding.UTF8.GetBytes(AppUpdate.SignedText(version, size, sha)), HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return new HermesUpdateJson { Version = version, Size = size, Sha256 = sha, Notes = notes, PublisherSignature = Convert.ToBase64String(signature) };
    }

    private static void Offer(Action<bool, string> check)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var publicKey = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
        var sha = new string('a', 64);
        var good = Signed(key, "1.2.0", 75_000_000, sha);

        var offer = AppUpdate.Accept(good, "1.0.0", publicKey);
        check(offer is { Version: "1.2.0", Size: 75_000_000 } && offer.Sha256 == sha && offer.Notes == "Novidades",
            "Update: a newer version signed with the publisher key is offered");
        check(AppUpdate.Accept(good, "1.2.0", publicKey) is null && AppUpdate.Accept(good, "1.10.0", publicKey) is null,
            "Update: the same or a newer installed version gets no offer (1.10 > 1.2 compares as numbers)");
        check(AppUpdate.Accept(null, "1.0.0", publicKey) is null, "Update: no offer from the site → nothing");

        var tampered = new[]
        {
            new HermesUpdateJson { Version = "1.3.0", Size = good.Size, Sha256 = good.Sha256, PublisherSignature = good.PublisherSignature },
            new HermesUpdateJson { Version = good.Version, Size = good.Size + 1, Sha256 = good.Sha256, PublisherSignature = good.PublisherSignature },
            new HermesUpdateJson { Version = good.Version, Size = good.Size, Sha256 = new string('b', 64), PublisherSignature = good.PublisherSignature },
            new HermesUpdateJson { Version = good.Version, Size = good.Size, Sha256 = good.Sha256, PublisherSignature = "" },
            new HermesUpdateJson { Version = good.Version, Size = good.Size, Sha256 = good.Sha256, PublisherSignature = "não-é-base64" },
        };
        check(tampered.All(json => AppUpdate.Accept(json, "1.0.0", publicKey) is null),
            "Update: a changed version, size or hash, or a missing/broken signature, is refused");

        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        check(AppUpdate.Accept(Signed(other, "1.2.0", 75_000_000, sha), "1.0.0", publicKey) is null,
            "Update: an offer signed by another key is refused");
        check(AppUpdate.Accept(good, "1.0.0", "PLACEHOLDER") is null,
            "Update: with the placeholder public key nothing is ever offered");
        check(AppUpdate.Accept(Signed(key, "1.2.0", AppUpdate.MaxSize + 1, sha), "1.0.0", publicKey) is null &&
              AppUpdate.Accept(Signed(key, "1.2.0", 0, sha), "1.0.0", publicKey) is null &&
              AppUpdate.Accept(Signed(key, "1.2.0", 1000, "XYZ"), "1.0.0", publicKey) is null &&
              AppUpdate.Accept(Signed(key, "1.2", 1000, sha), "1.0.0", publicKey) is null &&
              AppUpdate.Accept(Signed(key, "1.2.0-beta", 1000, sha), "1.0.0", publicKey) is null,
            "Update: size over the cap or zero, a bad hash and a version outside x.y.z are refused even when signed");
        var upper = Signed(key, "1.2.0", 1000, sha);
        upper.Sha256 = sha.ToUpperInvariant();
        check(AppUpdate.Accept(upper, "1.0.0", publicKey) is { Sha256: var lower } && lower == sha,
            "Update: the hash is compared in lowercase (the site signs lowercase)");
        var noisy = AppUpdate.Accept(Signed(key, "1.2.0", 1000, sha, "linha 1\nlinha\u0007 2" + new string('x', 700)), "1.0.0", publicKey);
        check(noisy is not null && !noisy.Notes.Contains('\u0007') && noisy.Notes.Contains('\n') && noisy.Notes.Length <= 600,
            "Update: notes keep line breaks, lose control characters and are capped at 600");
        // Auditoria 11/12: só a assinatura da publicação (feita fora do servidor) vale. A "assinatura" antiga, que o
        // site fazia sozinho com a chave dos recibos, não abre atualização nenhuma.
        var legacyOnly = new HermesUpdateJson { Version = good.Version, Size = good.Size, Sha256 = good.Sha256, Signature = good.PublisherSignature };
        var siteSigned = new HermesUpdateJson { Version = good.Version, Size = good.Size, Sha256 = good.Sha256, Signature = good.PublisherSignature,
            PublisherSignature = Signed(other, good.Version, good.Size, sha).PublisherSignature };
        check(AppUpdate.Accept(legacyOnly, "1.0.0", publicKey) is null && AppUpdate.Accept(siteSigned, "1.0.0", publicKey) is null,
            "Update (11/12): the legacy site-made 'assinatura' is ignored; only 'assinaturaPublicacao' from the publisher key counts");
        var parsed = System.Text.Json.JsonSerializer.Deserialize<HermesUpdateJson>(
            "{\"versao\":\"1.2.0\",\"tamanho\":75000000,\"sha256\":\"" + sha + "\",\"assinatura\":\"x\",\"assinaturaPublicacao\":\"" + good.PublisherSignature + "\"}");
        check(parsed is not null && AppUpdate.Accept(parsed, "1.0.0", publicKey) is { Version: "1.2.0" },
            "Update (11/12): the offer's 'assinaturaPublicacao' JSON field is the one checked");

        using (var updateKey = ECDsa.Create())
        {
            updateKey.ImportSubjectPublicKeyInfo(Convert.FromBase64String(SubscriptionKeys.UpdatePublicKey), out _);
            check(updateKey.KeySize == 256 && updateKey.ExportParameters(false).Curve.Oid.Value == "1.2.840.10045.3.1.7" &&
                  SubscriptionKeys.UpdatePublicKey != SubscriptionKeys.ProductionPublicKey && !SubscriptionKeys.IsPlaceholder(SubscriptionKeys.UpdatePublicKey),
                "Update (11/12): the app embeds its own P-256 update key, separate from the receipt key");
        }
        var wiring = Fix2Checks.Source("MainWindow.Update.cs");
        check(wiring.Contains("AppUpdate.Accept(json, HermesAuth.AppVersion, SubscriptionKeys.UpdatePublicKey)", StringComparison.Ordinal) &&
              !wiring.Contains("ProductionPublicKey", StringComparison.Ordinal),
            "Update (11/12): the app checks offers only with UpdatePublicKey (never with the receipt key the server holds)");
        var script = Fix2Checks.Source("publish.ps1");
        var rehearsal = script.IndexOf("Get-UpdateSignature 'BLACKHOLE-ATUALIZACAO-v1-ensaio'", StringComparison.Ordinal);
        var build = script.IndexOf("& $dotnet publish", StringComparison.Ordinal);
        var signing = script.IndexOf("$updSignature = Get-UpdateSignature $signedText", StringComparison.Ordinal);
        var index = script.IndexOf("assinaturaPublicacao = $updSignature", StringComparison.Ordinal);
        var write = script.IndexOf("'HermesApp.json'", StringComparison.Ordinal);
        check(rehearsal > 0 && rehearsal < build && signing > build && signing < index && index < write &&
              script.Contains("dsaEncoding: 'ieee-p1363'", StringComparison.Ordinal) && script.Contains("UpdatePublicKey", StringComparison.Ordinal) &&
              script.Contains("'BLACKHOLE-ATUALIZACAO-v1', $plain", StringComparison.Ordinal) &&
              !System.Text.RegularExpressions.Regex.IsMatch(script, @"Get-Content[^\r\n]*updateKeyPath|ReadAll\w*\(\s*\$updateKeyPath"),
            "Update (11/12): publish.ps1 -Atualizacao signs the package locally (key checked against the app before building), " +
            "writes 'assinaturaPublicacao' into HermesApp.json, and never reads the private key itself");

        check(AppUpdate.IsNewer("1.0.10", "1.0.9") && !AppUpdate.IsNewer("1.0.9", "1.0.10") && AppUpdate.IsNewer("2.0.0", "garbage") &&
              !AppUpdate.IsNewer("garbage", "1.0.0"),
            "Update: version order is numeric; an unreadable offered version is never newer");
    }

    private static void Package(Action<bool, string> check)
    {
        var root = Path.Combine(Path.GetTempPath(), "hermes-update-checks-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string MakeZip(string name, IEnumerable<string> entries)
            {
                var path = Path.Combine(root, name);
                using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
                foreach (var entry in entries)
                {
                    using var writer = new StreamWriter(zip.CreateEntry(entry).Open());
                    writer.Write("conteúdo de " + entry);
                }
                return path;
            }

            var full = MakeZip("full.zip", AppUpdate.PackageFiles.Concat(new[] { "extra.txt", "sub/" + AppUpdate.PackageFiles[0], "../fora.exe" }));
            var target = Path.Combine(root, "1.2.0");
            AppUpdate.Extract(full, target);
            var names = Directory.EnumerateFiles(target).Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            check(names.SetEquals(AppUpdate.PackageFiles) && !Directory.EnumerateDirectories(target).Any() &&
                  !File.Exists(Path.Combine(root, "fora.exe")),
                "Update: only the installer's files, at the zip root, are extracted (subfolders, unknown names and '..' are skipped)");

            var partial = MakeZip("partial.zip", AppUpdate.PackageFiles.Skip(1));
            var partialTarget = Path.Combine(root, "partial");
            var threw = false;
            try { AppUpdate.Extract(partial, partialTarget); }
            catch (InvalidDataException) { threw = true; }
            check(threw && !Directory.Exists(partialTarget),
                "Update: a package missing a file is refused before anything is extracted");

            check(AppUpdate.PackageFiles.Contains(SetupPaths.ExecutableName) && AppUpdate.PackageFiles.Contains(SetupPaths.CoreExecutableName) &&
                  InstallPayload.Companions.All(AppUpdate.PackageFiles.Contains),
                "Update: the package is exactly what the installer copies (launcher, core and companions)");
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }

        var stale = AppUpdate.StaleInstallFiles(new[] { "BlackHole.exe", "blackhole.core.exe", "ResetExplode.exe", "antigo.dll" }.Concat(InstallPayload.Companions));
        check(stale.SequenceEqual(new[] { "ResetExplode.exe", "antigo.dll" }),
            "Update: after installing over, only files that are not in the new package count as leftovers (case-insensitive)");
    }

    private static void CommandLine(Action<bool, string> check)
    {
        var update = SetupCommands.Parse(new[] { "--install", "--quiet", "--update" });
        check(update.Action == SetupAction.Install && update.Quiet && update.Update,
            "Update: '--install --quiet --update' is an update install");
        check(SetupCommands.Parse(new[] { "--install" }).Update == false,
            "Update: a plain --install is not an update");
        check(SetupCommands.Parse(new[] { "--uninstall", "--update" }).Action == SetupAction.Invalid &&
              SetupCommands.Parse(new[] { "--update" }).Action == SetupAction.None,
            "Update: --update with --uninstall is refused; alone it is not an installer command");
        check(AppUpdate.UpdateFlag == SetupCommands.UpdateFlag && AppUpdate.UpdatedFlag != AppUpdate.UpdateFlag &&
              HeadlessCommands.Parse(new[] { AppUpdate.UpdatedFlag }) == HeadlessCommand.None &&
              SetupCommands.Parse(new[] { AppUpdate.UpdatedFlag }).Action == SetupAction.None,
            "Update: the app opened with --atualizado starts normally (not a setup or headless command)");
    }
}
