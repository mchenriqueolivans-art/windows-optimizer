using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Text.RegularExpressions;

namespace ResetExplode;

/// <summary>
/// Leituras da faixa do Dashboard: rede (Wi-Fi pelo "netsh wlan", senão cabo), ping real e textos de monitor/GPU.
/// Nada é estimado: o que não deu para ler volta como null e a tela mostra "Indisp.".
/// </summary>
public static class DashNetwork
{
    public sealed record Wlan(string Ssid, int? Signal);

    /// <summary>
    /// Lê a saída de "netsh wlan show interfaces" (em português ou inglês). Só devolve rede quando está conectada:
    /// precisa da linha "SSID" (não "BSSID") com nome. O sinal vem da linha com "%" ("Sinal"/"Signal").
    /// </summary>
    public static Wlan? ParseWlan(string? output)
    {
        if (string.IsNullOrWhiteSpace(output)) return null;
        string? ssid = null;
        int? signal = null;
        foreach (var raw in output.Split('\n'))
        {
            var line = raw.Trim();
            var ssidMatch = Regex.Match(line, @"^SSID\s*:\s*(.+)$");
            if (ssidMatch.Success && ssid is null) ssid = ssidMatch.Groups[1].Value.Trim();
            var sig = Regex.Match(line, @"^(Sinal|Signal)\s*:\s*(\d{1,3})\s*%");
            if (sig.Success && int.TryParse(sig.Groups[2].Value, out var s) && s is >= 0 and <= 100) signal = s;
        }
        return string.IsNullOrWhiteSpace(ssid) ? null : new Wlan(ssid, signal);
    }

    public static string SignalWord(int signal) => signal switch
    {
        >= 80 => "forte",
        >= 50 => "bom",
        >= 30 => "fraco",
        _ => "muito fraco",
    };

    public static string PingWord(int ms) => ms switch
    {
        <= 30 => "Excelente",
        <= 60 => "Bom",
        <= 100 => "Razoável",
        _ => "Alto",
    };

    /// <summary>Wi-Fi conectado agora (roda netsh, ~100 ms). Null se não há Wi-Fi conectado ou o comando falhou.</summary>
    public static Wlan? ReadWlan()
    {
        try
        {
            var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "netsh.exe"), "wlan show interfaces")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                CreateNoWindow = true,
            };
            using var p = Process.Start(psi);
            if (p is null) return null;
            var text = p.StandardOutput.ReadToEnd();
            p.WaitForExit(3000);
            return ParseWlan(text);
        }
        catch { return null; }
    }

    /// <summary>Há cabo de rede ligado e funcionando (Ethernet "Up")?</summary>
    public static bool EthernetUp()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces().Any(n =>
                n.OperationalStatus == OperationalStatus.Up &&
                n.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet);
        }
        catch { return false; }
    }

    /// <summary>Ping real (média de 3 respostas) até 1.1.1.1. Null sem resposta.</summary>
    public static async Task<int?> PingAsync()
    {
        try
        {
            using var ping = new Ping();
            var times = new List<long>();
            for (int i = 0; i < 3; i++)
            {
                var reply = await ping.SendPingAsync("1.1.1.1", 1500);
                if (reply.Status == IPStatus.Success) times.Add(reply.RoundtripTime);
            }
            return times.Count == 0 ? null : (int)Math.Round(times.Average());
        }
        catch { return null; }
    }
}
