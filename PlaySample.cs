namespace ResetExplode;

// Valores acumulados de _Total no mesmo relógio de 100 ns. Não representam duração por chamada.
internal readonly record struct DriverCounters(ulong Time, ulong Dpc, ulong Isr, ulong Queued)
{
    public string Summary(DriverCounters last)
    {
        if (last.Time <= Time || last.Dpc < Dpc || last.Isr < Isr || last.Queued < Queued) return "";
        double elapsed = last.Time - Time;
        double dpc = (last.Dpc - Dpc) * 100d / elapsed, isr = (last.Isr - Isr) * 100d / elapsed;
        if (dpc > 100 || isr > 100) return "";
        return $"Tempo de CPU em DPC · {dpc:F2}%   •   Interrupções · {isr:F2}%   •   DPCs enfileirados · {(last.Queued - Queued) * 10000000d / elapsed:N0}/s";
    }
}

// Uma linha por tipo de evento. O corte de 1 ms serve apenas para contar ocorrências.
// Resolve a imagem durante a coleta para não atribuir o pico a quem reutilizar o endereço.
internal sealed class DriverDurations
{
    private readonly Dictionary<string, int> _frequencies = new(StringComparer.OrdinalIgnoreCase);
    private const double CountFromMs = 1;
    private double _maxMs = -1;
    private string? _peakName;
    private int _longCalls;

    public void Add(double milliseconds, ulong routine, Dictionary<ulong, (int Size, string Name)> modules)
    {
        if (milliseconds < 0 || !double.IsFinite(milliseconds) ||
            (milliseconds <= _maxMs && milliseconds < CountFromMs)) return;

        string? name = null;
        foreach (var image in modules)
            if (image.Value.Size > 0 && routine >= image.Key && routine - image.Key < (ulong)image.Value.Size)
            {
                name = image.Value.Name;
                break;
            }
        if (milliseconds > _maxMs)
        {
            _maxMs = milliseconds;
            _peakName = name;
        }
        if (milliseconds < CountFromMs) return;
        _longCalls++;
        if (name != null) _frequencies[name] = _frequencies.GetValueOrDefault(name) + 1;
    }

    public string Summary(string title)
    {
        if (_maxMs < 0) return title + " · sem amostra";
        var summary = $"{title} · pico de {_maxMs * 1000:N0} µs • {_peakName ?? "driver não identificado"}";
        if (_longCalls == 0) return summary;
        summary += $" • Chamadas ≥ 1 ms · {_longCalls:N0}";
        if (_longCalls == 1) return summary;
        var repeated = _frequencies.Where(pair => pair.Value > 1).OrderByDescending(pair => pair.Value)
            .ThenBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase).Take(3)
            .Select(pair => $"{pair.Key} ({pair.Value:N0}×)");
        var names = string.Join(", ", repeated);
        return names.Length == 0 ? summary : summary + "\nRecorrências de 1 ms ou mais · " + names;
    }
}

internal sealed record PlayUsage(string Name, TimeSpan Cpu, long Ram);
internal sealed class PlaySample
{
    private readonly Dictionary<string, (double Seconds, long Ram)> _totals = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _limited = new(StringComparer.OrdinalIgnoreCase);
    private bool _thermal;

    public void AddZone(string? name, uint limit)
    {
        if (string.IsNullOrWhiteSpace(name) || name == "_Total" || limit > 100) return;
        _thermal = true;
        if (limit < 100) _limited.Add(name);
    }

    public string Thermal => _limited.Count > 0 ? "Limitação térmica sinalizada em " + string.Join(", ", _limited) :
        _thermal ? "Sem limitação nas zonas térmicas monitoradas." : "Limitação térmica indisponível. O Windows não forneceu dados das zonas térmicas.";

    // A primeira amostra de cada PID só serve de referência. PIDs reutilizados não herdam CPU.
    public void Add(Dictionary<(int, DateTime), PlayUsage> previous, Dictionary<(int, DateTime), PlayUsage> current)
    {
        foreach (var group in current.GroupBy(pair => pair.Value.Name, StringComparer.OrdinalIgnoreCase))
        {
            var old = _totals.GetValueOrDefault(group.Key);
            double seconds = group.Sum(pair => previous.TryGetValue(pair.Key, out var last)
                ? Math.Max(0, (pair.Value.Cpu - last.Cpu).TotalSeconds) : 0);
            _totals[group.Key] = (old.Seconds + seconds, Math.Max(old.Ram, group.Sum(pair => pair.Value.Ram)));
        }
    }

    public string Summary(double seconds, int processors)
    {
        if (_totals.Count == 0 || seconds <= 0 || processors <= 0) return "\nUso dos aplicativos indisponível.";
        double scale = 100 / (processors * seconds);
        var cpu = _totals.Where(x => x.Value.Seconds > 0).OrderByDescending(x => x.Value.Seconds).Take(3)
            .Select(x => $"{x.Key} {x.Value.Seconds * scale:F1}%");
        var ram = _totals.OrderByDescending(x => x.Value.Ram).Take(3)
            .Select(x => $"{x.Key} {x.Value.Ram / 1048576:N0} MB");
        return "\nCPU média estimada · " + string.Join("   •   ", cpu.DefaultIfEmpty("sem atividade medida")) +
            "\nPico de memória residente · " + string.Join("   •   ", ram);
    }
}
