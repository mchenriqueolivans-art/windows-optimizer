namespace ResetExplode;

/// <summary>Estimativa por tarefa. O limite reserva o próximo passo e os 100% para a confirmação.</summary>
internal sealed class OptimizationProgress
{
    private int _last;
    private TimeSpan _changed;
    public int Start { get; }
    public int Target { get; }
    public int Limit { get; }

    public OptimizationProgress(int index, int count)
    {
        Start = _last = 100 * index / count;
        Limit = Math.Max(Start, 100 * (index + 1) / count - 1);
        Target = Math.Max(Start + 1, Limit - 2);
        Target = Math.Min(Target, Limit);
    }

    public int Observe(int displayed, TimeSpan elapsed)
    {
        if (displayed > _last)
        {
            _last = Math.Min(displayed, Limit);
            _changed = elapsed;
        }
        if (_last < Limit && elapsed - _changed >= TimeSpan.FromSeconds(30))
        {
            _last++;
            _changed = elapsed;
        }
        return _last;
    }
}
