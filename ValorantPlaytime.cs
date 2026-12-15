using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace ResetExplode;

/// <summary>Quanto a pessoa jogou de VALORANT. Nulo no perfil = não deu para ler (trata como "não joga").</summary>
public sealed record ValorantPlay(double HoursLast7Days, int DaysLast7Days, int SessionsLast14Days, DateTime? LastPlayed)
{
    /// <summary>
    /// Regra do dono (15 Dez 2026): quem joga VALORANT não perde a Integridade de Memória, porque o Vanguard barra a conta
    /// sem ela ("VAN: Restriction"). Uma partida nos últimos 14 dias já conta: sem a HVCI a pessoa não joga nem uma.
    /// </summary>
    public bool KeepsMemoryIntegrity => SessionsLast14Days > 0;

    public string Describe() =>
        string.Format(CultureInfo.GetCultureInfo("pt-BR"), "{0:0.#} h de VALORANT nos últimos 7 dias, em {1} {2}",
            HoursLast7Days, DaysLast7Days, DaysLast7Days == 1 ? "dia" : "dias");
}

/// <summary>
/// Tempo de jogo do VALORANT (dono, 15 Dez 2026): lido dos logs que SÓ o jogo de verdade (VALORANT-Win64-Shipping.exe)
/// grava em %LOCALAPPDATA%\VALORANT\Saved\Logs — um arquivo por vez que o jogo abre. O Riot Client e o Vanguard não
/// escrevem ali, então abrir só o cliente da Riot não conta. Início = 1ª linha ("Log file open, 12/13/26 17:12:31",
/// hora local); fim = última gravação do arquivo. Só leitura.
/// </summary>
public static class ValorantPlaytime
{
    public const string ProcessName = "VALORANT-Win64-Shipping";

    public static string LogFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VALORANT", "Saved", "Logs");

    public sealed record Session(DateTime Start, DateTime End);

    /// <summary>Lê a pasta de logs. Nulo quando não há pasta (VALORANT nunca abriu neste usuário) ou não deu para ler.</summary>
    public static ValorantPlay? Read(DateTime? now = null, string? folder = null, bool? runningNow = null)
    {
        try
        {
            folder ??= LogFolder;
            if (!Directory.Exists(folder)) return null;
            var sessions = new List<Session>();
            foreach (var file in Directory.EnumerateFiles(folder, "ShooterGame*.log"))
            {
                var info = new FileInfo(file);
                string? first = null;
                try
                {
                    using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    using var reader = new StreamReader(stream);
                    first = reader.ReadLine();
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                var start = ParseStart(first) ?? info.CreationTime;
                sessions.Add(new Session(start, info.LastWriteTime));
            }
            bool running = runningNow ?? IsRunning();
            var clock = now ?? DateTime.Now;
            if (running) sessions.Add(new Session(clock, clock));
            return Summarize(sessions, clock);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return null; }
    }

    /// <summary>"Log file open, 12/13/26 17:12:31" → data local. Puro.</summary>
    public static DateTime? ParseStart(string? firstLine)
    {
        if (string.IsNullOrWhiteSpace(firstLine)) return null;
        var text = firstLine.Trim().TrimStart('﻿');
        const string prefix = "Log file open,";
        if (!text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
        var value = text[prefix.Length..].Trim();
        return DateTime.TryParseExact(value, new[] { "MM/dd/yy HH:mm:ss", "M/d/yy H:mm:ss", "MM/dd/yyyy HH:mm:ss" },
            CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var at) ? at : null;
    }

    /// <summary>Horas e dias dos últimos 7 dias e sessões dos últimos 14. Sessão estranha (fim antes do início, &gt;16 h) é cortada. Puro.</summary>
    public static ValorantPlay Summarize(IEnumerable<Session> sessions, DateTime now)
    {
        var weekStart = now.AddDays(-7);
        var twoWeeks = now.AddDays(-14);
        double hours = 0;
        var days = new HashSet<DateTime>();
        int recent = 0;
        DateTime? last = null;
        foreach (var s in sessions)
        {
            var end = s.End < s.Start ? s.Start : s.End;
            if (end - s.Start > TimeSpan.FromHours(16)) end = s.Start.AddHours(16);
            if (end > now) end = now;
            if (last is null || end > last) last = end;
            if (end >= twoWeeks) recent++;
            if (end < weekStart) continue;
            var from = s.Start < weekStart ? weekStart : s.Start;
            hours += Math.Max(0, (end - from).TotalHours);
            days.Add(from.Date);
        }
        return new ValorantPlay(Math.Round(hours, 1), days.Count, recent, last);
    }

    private static bool IsRunning()
    {
        try
        {
            var found = System.Diagnostics.Process.GetProcessesByName(ProcessName);
            foreach (var p in found) p.Dispose();
            return found.Length > 0;
        }
        catch { return false; }
    }
}
