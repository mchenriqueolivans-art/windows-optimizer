using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace ResetExplode;

/// <summary>Cópia do arquivo original de configuração de um jogo, guardada antes da Etapa 2 mexer nele (o Desfazer volta).</summary>
public sealed record GameConfigBackup(string Game, string FilePath, string BackupPath, DateTime AppliedUtc);

/// <summary>Resultado de um jogo na Etapa 2.</summary>
public sealed record GameConfigOutcome(string Game, string Text, bool Warn);

/// <summary>
/// Dono (14 Dez 2026): no botão 2, o HIDRA entra no Saved do VALORANT e do Fortnite, põe os grupos de gráfico em 1
/// (o que estiver acima de 1 desce para 1; o que já está em 0 fica) e desliga o VSync. Nunca mexe na escala de
/// resolução (sg.ResolutionQuality é porcentagem), em resolução, tela ou limite de FPS. Só com o jogo fechado, só em
/// chave que já existe, mantendo quebra de linha e BOM. Antes, guarda a cópia do original; o Desfazer devolve.
/// Arquivo marcado como somente leitura fica como está (o jogador travou de propósito).
/// </summary>
public static class GameConfigTweaks
{
    public const string Valorant = "VALORANT";
    public const string Fortnite = "Fortnite";

    /// <summary>Muda chaves existentes de uma seção; o resto do texto fica byte a byte igual. Puro.</summary>
    public static string EditSection(string text, string section, Func<string, string, string?> change, out int changed)
    {
        changed = 0;
        var sb = new StringBuilder(text.Length);
        bool inside = false;
        int pos = 0;
        while (pos < text.Length)
        {
            int nl = text.IndexOf('\n', pos);
            int end = nl < 0 ? text.Length : nl + 1;
            string line = text[pos..end];
            string body = line.TrimEnd('\r', '\n');
            string ending = line[body.Length..];
            string trimmed = body.Trim().TrimStart('\uFEFF');
            if (trimmed.Length > 1 && trimmed[0] == '[' && trimmed[^1] == ']')
                inside = string.Equals(trimmed[1..^1].Trim(), section, StringComparison.OrdinalIgnoreCase);
            else if (inside && trimmed.Length > 0 && trimmed[0] != ';' && trimmed[0] != '#')
            {
                int eq = body.IndexOf('=');
                if (eq > 0)
                {
                    var key = body[..eq].Trim();
                    var value = body[(eq + 1)..].Trim();
                    if (change(key, value) is { } next && next != value)
                    {
                        line = body[..(eq + 1)] + next + ending;
                        changed++;
                    }
                }
            }
            sb.Append(line);
            pos = end;
        }
        return sb.ToString();
    }

    /// <summary>sg.* (menos ResolutionQuality) acima de 1 → 1. Puro.</summary>
    public static string? GraphicsToOne(string key, string value) =>
        key.StartsWith("sg.", StringComparison.OrdinalIgnoreCase) &&
        !key.Equals("sg.ResolutionQuality", StringComparison.OrdinalIgnoreCase) &&
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var level) && level is > 1 and <= 4
            ? "1" : null;

    public static string? VSyncOff(string key, string value) =>
        key.Equals("bUseVSync", StringComparison.OrdinalIgnoreCase) && value.Equals("True", StringComparison.OrdinalIgnoreCase) ? "False" : null;

    /// <summary>Aplica gráficos em 1 + VSync desligado no texto do jogo. Puro.</summary>
    public static string Edit(string game, string text, out int graphics, out bool vsync)
    {
        var settings = game == Valorant ? ValorantConfig.ShooterSection : FortniteConfig.SettingsSection;
        var result = EditSection(text, ValorantConfig.ScalabilitySection, GraphicsToOne, out graphics);
        result = EditSection(result, settings, VSyncOff, out var v);
        vsync = v > 0;
        return result;
    }

    private static string BackupDir => Path.Combine(ProtectedFolders.ProgramData, "BlackHole", "jogos-backup");

    private static readonly (string Game, string Process)[] Games =
    {
        (Valorant, "VALORANT-Win64-Shipping"),
        (Fortnite, "FortniteClient-Win64-Shipping"),
    };

    private static string? FileOf(string game) => game == Valorant ? ValorantConfig.ActiveGameFile() : FortniteConfig.DefaultFile;

    private static bool Running(string process)
    {
        var list = Process.GetProcessesByName(process);
        foreach (var p in list) p.Dispose();
        return list.Length > 0;
    }

    /// <summary>Etapa 2: aplica nos jogos instalados. Jogo sem configuração neste PC não aparece no relatório.</summary>
    public static IReadOnlyList<GameConfigOutcome> Apply(AppSettings settings)
    {
        var outcomes = new List<GameConfigOutcome>();
        foreach (var (game, process) in Games)
        {
            try
            {
                var file = FileOf(game);
                if (file is null || !File.Exists(file)) continue;
                if (Running(process)) { outcomes.Add(new(game, string.Format("{0}: jogo aberto, configuração não mexida. Feche o jogo e rode o botão 2 de novo.", game), true)); continue; }
                var info = new FileInfo(file);
                if (info.IsReadOnly) { outcomes.Add(new(game, string.Format("{0}: arquivo travado como somente leitura; ficou como você deixou.", game), false)); continue; }
                var bytes = File.ReadAllBytes(file);
                bool bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
                var text = Encoding.UTF8.GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0));
                var edited = Edit(game, text, out var graphics, out var vsync);
                if (edited == text) { outcomes.Add(new(game, string.Format("{0}: gráficos já em 1 ou menos e VSync desligado.", game), false)); continue; }
                if (!settings.GameConfigBackups.Any(b => string.Equals(b.FilePath, file, StringComparison.OrdinalIgnoreCase)))
                {
                    Directory.CreateDirectory(BackupDir);
                    var backup = Path.Combine(BackupDir, $"{game}-{DateTime.UtcNow:yyyyMMddHHmmss}.ini");
                    File.WriteAllBytes(backup, bytes);
                    settings.GameConfigBackups.Add(new GameConfigBackup(game, file, backup, DateTime.UtcNow));
                    settings.Save();
                }
                var output = (bom ? Encoding.UTF8.GetPreamble() : Array.Empty<byte>()).Concat(Encoding.UTF8.GetBytes(edited)).ToArray();
                DurableFile.WriteAllBytes(file, output);
                var line = graphics > 0 && vsync ? string.Format("{0}: {1} grupos de gráfico em 1 e VSync desligado.", game, graphics)
                    : graphics > 0 ? string.Format("{0}: {1} grupos de gráfico em 1.", game, graphics)
                    : string.Format("{0}: VSync desligado.", game);
                outcomes.Add(new(game, line, false));
            }
            catch (Exception ex) { outcomes.Add(new(game, string.Format("{0}: não deu para mexer na configuração ({1}).", game, ex.Message), true)); }
        }
        return outcomes;
    }

    /// <summary>Desfazer: devolve o arquivo original de cada jogo. Jogo aberto fica para o próximo Desfazer.</summary>
    public static IReadOnlyList<string> Restore(AppSettings settings)
    {
        var notes = new List<string>();
        foreach (var backup in settings.GameConfigBackups.ToList())
        {
            try
            {
                var process = Games.FirstOrDefault(g => g.Game == backup.Game).Process;
                if (process is not null && Running(process)) { notes.Add(string.Format("{0}: feche o jogo e desfaça de novo para voltar a configuração dele.", backup.Game)); continue; }
                if (File.Exists(backup.BackupPath))
                {
                    if (File.Exists(backup.FilePath) && new FileInfo(backup.FilePath).IsReadOnly) File.SetAttributes(backup.FilePath, File.GetAttributes(backup.FilePath) & ~FileAttributes.ReadOnly);
                    DurableFile.WriteAllBytes(backup.FilePath, File.ReadAllBytes(backup.BackupPath));
                    File.Delete(backup.BackupPath);
                }
                settings.GameConfigBackups.Remove(backup);
                notes.Add(string.Format("{0}: configuração original de volta.", backup.Game));
            }
            catch (Exception ex) { notes.Add(string.Format("{0}: a configuração não voltou ({1}).", backup.Game, ex.Message)); }
        }
        if (notes.Count > 0) try { settings.Save(); } catch { }
        return notes;
    }
}
