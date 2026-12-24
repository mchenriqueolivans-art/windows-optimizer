using System.Diagnostics;
using System.IO;
using System.Management;
using Microsoft.Diagnostics.Tracing.Session;
using Microsoft.Diagnostics.Tracing.Parsers;
using Microsoft.Diagnostics.Tracing.Parsers.Kernel;

namespace ResetExplode;

// Sessão ETW exclusiva desta medição. Sem arquivos ETL, argumentos, caminhos ou envio.
internal static class PlayDiagnostics
{
    private static string DriverSample(CancellationToken token)
    {
        try
        {
            if (token.IsCancellationRequested || TraceEventSession.IsElevated() == false)
                return "Duração individual de DPC e ISR indisponível sem administrador.";
            using var trace = new TraceEventSession("HIDRA-DPC-" + Guid.NewGuid().ToString("N"));
            var modules = new Dictionary<ulong, (int Size, string Name)>();
            trace.EnableKernelProvider(KernelTraceEventParser.Keywords.DeferedProcedureCalls |
                KernelTraceEventParser.Keywords.Interrupt | KernelTraceEventParser.Keywords.ImageLoad);
            var source = trace.Source;
            void Load(ImageLoadTraceData image)
            {
                if (image.FileName.EndsWith(".sys", StringComparison.OrdinalIgnoreCase))
                    modules[image.ImageBase] = (image.ImageSize, Path.GetFileName(image.FileName));
            }
            source.Kernel.ImageDCStart += Load;
            source.Kernel.ImageLoad += Load;
            source.Kernel.ImageUnload += image => modules.Remove(image.ImageBase);
            var dpc = new DriverDurations();
            var isr = new DriverDurations();
            void Sample(DPCTraceData e) => dpc.Add(e.ElapsedTimeMSec, e.Routine, modules);
            source.Kernel.PerfInfoDPC += Sample;
            source.Kernel.PerfInfoThreadedDPC += Sample;
            source.Kernel.PerfInfoTimerDPC += Sample;
            source.Kernel.PerfInfoISR += e => isr.Add(e.ElapsedTimeMSec, e.Routine, modules);
            using var stop = token.Register(() => { try { trace.Stop(true); } catch { source.StopProcessing(); } });
            if (!token.IsCancellationRequested) source.Process();
            return dpc.Summary("DPC") + "\n" + isr.Summary("Interrupções (ISR)") +
                (source.EventsLost > 0 ? "  •  Amostra parcial" : "") +
                "\nA duração das chamadas, sozinha, não confirma a causa de travamentos.";
        }
        catch { return "DPC e ISR indisponíveis. Confira a permissão de administrador e o suporte a rastreamento do Windows."; }
    }

    private static DriverCounters? Counters()
    {
        try
        {
            using var query = new ManagementObjectSearcher("SELECT Timestamp_Sys100NS, PercentDPCTime, PercentInterruptTime, DPCsQueuedPersec FROM Win32_PerfRawData_Counters_ProcessorInformation WHERE Name='_Total'");
            using var rows = query.Get();
            foreach (ManagementObject row in rows)
            using (row)
            {
                if (row["Timestamp_Sys100NS"] is ulong time && row["PercentDPCTime"] is ulong dpc &&
                    row["PercentInterruptTime"] is ulong isr && row["DPCsQueuedPersec"] is { } queued)
                    return new(time, dpc, isr, Convert.ToUInt64(queued));
            }
        }
        catch { }
        return null;
    }

    private static void Thermal(PlaySample sample)
    {
        try
        {
            using var query = new ManagementObjectSearcher("SELECT Name, PercentPassiveLimit FROM Win32_PerfFormattedData_Counters_ThermalZoneInformation");
            using var zones = query.Get();
            foreach (ManagementObject zone in zones)
            using (zone)
            {
                if (zone["PercentPassiveLimit"] is uint limit) sample.AddZone(zone["Name"] as string, limit);
            }
        }
        catch { }
    }

    private static Dictionary<(int, DateTime), PlayUsage> Snapshot()
    {
        var result = new Dictionary<(int,DateTime),PlayUsage>();
        using var self = Process.GetCurrentProcess();
        int session = self.SessionId;
        foreach (var p in Process.GetProcesses())
        using (p)
        {
            try
            {
                if (p.Id == self.Id || p.SessionId != session) continue;
                result[(p.Id, p.StartTime.ToUniversalTime())] = new(p.ProcessName, p.TotalProcessorTime, p.WorkingSet64);
            }
            catch { }
        }
        return result;
    }

    public static async Task<string> Run(string? game, CancellationToken token)
    {
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(token);
        timer.CancelAfter(TimeSpan.FromSeconds(30));
        var measurementToken = timer.Token;
        var drivers = Task.Run(() => DriverSample(measurementToken));
        var sample = new PlaySample();
        var initial = Counters();
        uint? cpuLimit = null;
        var previous = Snapshot();
        var clock = Stopwatch.StartNew();
        double sampledSeconds = 0;
        try
        {
            while (!timer.IsCancellationRequested)
            {
                Thermal(sample);
                try
                {
                    using var query = new ManagementObjectSearcher("SELECT PercentPerformanceLimit FROM Win32_PerfFormattedData_Counters_ProcessorInformation WHERE Name='_Total'");
                    using var processors = query.Get();
                    foreach (ManagementObject processor in processors)
                    using (processor)
                        if (processor["PercentPerformanceLimit"] is uint n && n is > 0 and <= 100)
                            cpuLimit = Math.Min(cpuLimit ?? 100u, n);
                }
                catch { }
                try { await Task.Delay(2500, timer.Token); }
                catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
                var current = Snapshot();
                sampledSeconds = clock.Elapsed.TotalSeconds;
                sample.Add(previous, current);
                previous = current;
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            timer.Cancel();
            // Uma nova medição só deve começar depois de a sessão ETW anterior sair.
            if (token.IsCancellationRequested)
                try { await drivers.WaitAsync(TimeSpan.FromSeconds(5)); }
                catch (TimeoutException) { }
        }
        token.ThrowIfCancellationRequested();
        string activity = initial is { } first && Counters() is { } last ? first.Summary(last) : "";
        string temperature = sample.Thermal;
        if (cpuLimit is < 100) temperature += $"\nLimite de desempenho da CPU chegou a {cpuLimit}%. Energia e temperatura podem influenciar esse valor.";
        string detailed;
        try { detailed = await drivers.WaitAsync(TimeSpan.FromSeconds(5)); }
        catch (TimeoutException) { detailed = "Tempo esgotado ao consultar as interrupções."; }
        token.ThrowIfCancellationRequested();
        return (string.IsNullOrWhiteSpace(game) ? "Sessão atual • nenhum jogo identificado ao iniciar" : "Jogo detectado ao iniciar • " + game) +
            "\n" + detailed + (activity.Length == 0 ? "" : "\n" + activity) + "\n" + temperature +
            sample.Summary(sampledSeconds, Environment.ProcessorCount);
    }
}
