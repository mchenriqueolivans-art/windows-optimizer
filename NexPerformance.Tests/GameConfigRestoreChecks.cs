using ResetExplode;

/// <summary>
/// Desfazer da config dos jogos (dono, 14 Dez 2026): volta só o que o HIDRA mudou e ainda está como ele deixou, guarda
/// uma cópia por arquivo (trocar de conta Riot não perde o original) e aceita o arquivo de qualquer conta do VALORANT.
/// </summary>
public static class GameConfigRestoreChecks
{
    public static void Run(Action<bool, string> check)
    {
        const string original = "\uFEFF[ScalabilityGroups]\r\nsg.ResolutionQuality=100.000000\r\nsg.ShadowQuality=3\r\nsg.TextureQuality=0\r\nsg.EffectsQuality=2\r\nsg.FoliageQuality=4\r\n\r\n[/Script/ShooterGame.ShooterGameUserSettings]\r\nbUseVSync=True\r\nResolutionSizeX=1920\r\n";
        var hidra = GameConfigTweaks.Edit(GameConfigTweaks.Valorant, original, out _, out _);
        // Depois do botão 2 o jogador mudou os efeitos para 3 e a resolução para 2560: isso fica.
        var later = hidra.Replace("sg.EffectsQuality=1", "sg.EffectsQuality=3").Replace("ResolutionSizeX=1920", "ResolutionSizeX=2560");
        var back = GameConfigTweaks.RestoreText(GameConfigTweaks.Valorant, original, later, out var restored);
        check(restored == 3
              && back.Contains("sg.ShadowQuality=3\r\n") && back.Contains("sg.FoliageQuality=4\r\n") && back.Contains("bUseVSync=True\r\n")
              && back.Contains("sg.EffectsQuality=3\r\n") && back.Contains("ResolutionSizeX=2560\r\n")
              && back.Contains("sg.TextureQuality=0\r\n") && back.Contains("sg.ResolutionQuality=100.000000\r\n")
              && back.StartsWith("\uFEFF[ScalabilityGroups]\r\n"),
            "Game config undo: only keys still at the value HIDRA wrote go back; what the player changed later stays");

        var untouched = GameConfigTweaks.RestoreText(GameConfigTweaks.Valorant, original, original, out var none);
        var playerVsync = GameConfigTweaks.RestoreText(GameConfigTweaks.Valorant, original, hidra.Replace("bUseVSync=False", "bUseVSync=True"), out var noVsync);
        check(none == 0 && untouched == original && noVsync == 3 && playerVsync.Contains("bUseVSync=True\r\n"),
            "Game config undo: a file HIDRA never changed stays byte for byte; VSync the player turned back on is not counted");

        const string fnOriginal = "[/Script/FortniteGame.FortGameUserSettings]\nbUseVSync=True\nFrameRateLimit=60.000000\n[ScalabilityGroups]\nsg.ViewDistanceQuality=3\nsg.ShadowQuality=1\n";
        var fnHidra = GameConfigTweaks.Edit(GameConfigTweaks.Fortnite, fnOriginal, out _, out _);
        var fnBack = GameConfigTweaks.RestoreText(GameConfigTweaks.Fortnite, fnOriginal, fnHidra.Replace("FrameRateLimit=60.000000", "FrameRateLimit=144.000000"), out var fnRestored);
        check(fnRestored == 2 && fnBack == fnOriginal.Replace("FrameRateLimit=60.000000", "FrameRateLimit=144.000000"),
            "Game config undo (Fortnite): graphics and VSync go back, the FPS limit the player set later stays, line endings kept");

        const string root = @"C:\Users\x\AppData\Local\VALORANT\Saved\Config";
        check(GameConfigTweaks_AccountFile(root + @"\a-br\WindowsClient\GameUserSettings.ini", root) == root + @"\a-br\WindowsClient\GameUserSettings.ini"
              && GameConfigTweaks_AccountFile(root + @"\b-na\WindowsClient\gameusersettings.ini", root) == root + @"\b-na\WindowsClient\GameUserSettings.ini"
              && GameConfigTweaks_AccountFile(root + @"\a-br\..\..\x\WindowsClient\GameUserSettings.ini", root) is null
              && GameConfigTweaks_AccountFile(root + @"\a-br\x\WindowsClient\GameUserSettings.ini", root) is null
              && GameConfigTweaks_AccountFile(root + @"\WindowsClient\GameUserSettings.ini", root) is null
              && GameConfigTweaks_AccountFile(root + @"\a-br\WindowsClient\RiotUserSettings.ini", root) is null
              && GameConfigTweaks_AccountFile(@"C:\Windows\System32\drivers\etc\hosts", root) is null,
            "Game config undo: any VALORANT account file is accepted, nothing outside <root>\\<account>\\WindowsClient\\GameUserSettings.ini");

        const string bdir = @"C:\Users\x\AppData\Roaming\NexPerformance\jogos-backup";
        var accountA = root + @"\a-br\WindowsClient\GameUserSettings.ini";
        var accountB = root + @"\b-br\WindowsClient\GameUserSettings.ini";
        var list = new List<GameConfigBackup> { new("VALORANT", accountA, bdir + @"\VALORANT-20261214010203.ini", default) };
        var kept = GameConfigTweaks.BackupsAfterNewCopy(list, new("VALORANT", accountB, bdir + @"\VALORANT-20261214020304.ini", default));
        var replaced = GameConfigTweaks.BackupsAfterNewCopy(kept, new("VALORANT", accountA, bdir + @"\VALORANT-20261214030405.ini", default));
        check(kept.Count == 2 && kept.Any(b => b.FilePath == accountA) && kept.Any(b => b.FilePath == accountB)
              && replaced.Count == 2 && replaced.Single(b => b.FilePath == accountA).BackupPath.EndsWith("030405.ini"),
            "Game config: switching Riot account keeps the first account's original copy; one copy per file");
    }

    private static string? GameConfigTweaks_AccountFile(string path, string root) => ValorantConfig.AccountGameFile(path, root);
}
