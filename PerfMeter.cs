using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace ResetExplode;

/// <summary>
/// Mede o PC de verdade e devolve um <see cref="PerfSnapshot"/> — só I/O (lê o sistema ao vivo). A matemática
/// (percentis, índice, comparação) fica em <see cref="BenchmarkReport"/>. Pensado para rodar fora da thread da janela.
/// A MESMA rotina roda no "antes" e no "depois", então a comparação é justa.
/// </summary>
public static class PerfMeter
{
    public static PerfSnapshot Measure(CancellationToken ct = default)
    {
        double cpu = SampleCpuBusy(TimeSpan.FromSeconds(3), ct);
        var (usedMb, totalMb) = ReadMemory();
        int procs = CountProcesses();
        double timer = TimerResolutionMs();
        var jitter = SampleJitterUs(samples: 200, ct);
        return new PerfSnapshot(
            DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            cpu, usedMb, totalMb, procs, timer,
            BenchmarkReport.Percentile(jitter, 50),
            BenchmarkReport.Percentile(jitter, 99));
    }

    /// <summary>CPU em uso com o PC "parado", amostrada ao longo de alguns segundos (quanto menor, melhor).</summary>
    private static double SampleCpuBusy(TimeSpan duration, CancellationToken ct)
    {
        if (!GetSystemTimes(out long i0, out long k0, out long u0)) return 0;
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < duration && !ct.IsCancellationRequested) Thread.Sleep(100);
        if (!GetSystemTimes(out long i1, out long k1, out long u1)) return 0;
        double idle = i1 - i0;
        double total = (k1 - k0) + (u1 - u0); // o tempo de kernel já inclui o ocioso
        if (total <= 0) return 0;
        return Math.Clamp(100.0 * (1.0 - idle / total), 0, 100);
    }

    private static (int usedMb, int totalMb) ReadMemory()
    {
        var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (!GlobalMemoryStatusEx(ref m) || m.ullTotalPhys == 0) return (0, 0);
        int total = (int)(m.ullTotalPhys / (1024 * 1024));
        int free = (int)(m.ullAvailPhys / (1024 * 1024));
        return (Math.Max(0, total - free), total);
    }

    private static int CountProcesses()
    {
        try { return Process.GetProcesses().Length; }
        catch (Exception) { return 0; }
    }

    /// <summary>Resolução atual do timer do sistema em ms (~0,5 ótimo; 15,6 ruim). Falhou: devolve o padrão grosso.</summary>
    private static double TimerResolutionMs()
    {
        try
        {
            if (NtQueryTimerResolution(out _, out _, out uint current) == 0 && current > 0)
                return current / 10000.0; // unidades de 100 ns -> ms
        }
        catch (Exception) { /* ntdll indisponível: cai no padrão */ }
        return 15.6;
    }

    /// <summary>
    /// O quanto um <c>Sleep(1)</c> passa de 1 ms, em microssegundos. Sob carga ou com timer grosso, passa muito;
    /// com o PC leve e o timer fino, quase nada. É o "engasgo" que a pessoa sente no jogo, medido de forma reproduzível.
    /// </summary>
    private static double[] SampleJitterUs(int samples, CancellationToken ct)
    {
        var result = new List<double>(samples);
        double freq = Stopwatch.Frequency;
        for (int i = 0; i < samples && !ct.IsCancellationRequested; i++)
        {
            long a = Stopwatch.GetTimestamp();
            Thread.Sleep(1);
            long b = Stopwatch.GetTimestamp();
            double ms = (b - a) * 1000.0 / freq;
            result.Add(Math.Max(0, ms - 1.0) * 1000.0); // acima de 1 ms, em µs
        }
        return result.ToArray();
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out long lpIdleTime, out long lpKernelTime, out long lpUserTime);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    [DllImport("ntdll.dll")]
    private static extern int NtQueryTimerResolution(out uint max, out uint min, out uint current);

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }
}
