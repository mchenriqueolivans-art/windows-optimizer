using System.Net.NetworkInformation;

namespace ResetExplode;

/// <summary>
/// Leituras da faixa do Dashboard: ping real e a palavra que o descreve.
/// Nada é estimado: o que não deu para ler volta como null e a tela mostra "Indisp.".
/// </summary>
public static class DashNetwork
{
    public static string PingWord(int ms) => ms switch
    {
        <= 30 => "Excelente",
        <= 60 => "Bom",
        <= 100 => "Razoável",
        _ => "Alto",
    };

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
