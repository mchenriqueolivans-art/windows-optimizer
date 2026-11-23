using System.Diagnostics;
using System.IO;

namespace ResetExplode;

/// <summary>The only place that restarts Windows. Called solely after the user clicks "Reiniciar agora".</summary>
public static class SystemRestart
{
    public static void Request()
    {
        var shutdown = Path.Combine(Environment.SystemDirectory, "shutdown.exe");
        using var process = Process.Start(new ProcessStartInfo(shutdown, "/r /t 0")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        });
    }
}
