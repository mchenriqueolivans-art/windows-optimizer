using System.Runtime.InteropServices;
using System.Threading;

namespace ResetExplode;

/// <summary>
/// Segura o timer do sistema numa resolução fina (0,5 ms) enquanto o app roda — ganho real de responsividade
/// (menos engasgo/latência), não maquiagem. Some sozinho quando o app fecha, e o "Desfazer otimização" solta na
/// hora. As decisões ficam em <see cref="TimerTuningPlan"/>; aqui só a chamada ao Windows.
///
/// Por que uma thread dedicada: num processo WPF cheio (UI, sensores, GC), um único NtSetTimerResolution na thread
/// da janela não se mantém — o pedido é derrubado em segundos e os 0,5 ms não chegam ao sistema (os jogos). Uma
/// thread própria que seta e RE-AFIRMA o pedido (como fazem os utilitários de timer) mantém os 0,5 ms de verdade,
/// inclusive em segundo plano, enquanto o app estiver aberto.
/// </summary>
public static class TimerTuning
{
    private static readonly object Gate = new();
    private static Thread? _holder;
    private static volatile bool _want;
    private static volatile bool _onBattery;

    /// <summary>Intervalo de renovação do pedido de timer fino (ms).</summary>
    private const int ReassertMs = 500;

    /// <summary>Verdadeiro enquanto o app quer o timer fino (ligado pela otimização).</summary>
    public static bool IsOn => _want;

    /// <summary>Verdadeiro enquanto os 0,5 ms estão valendo de fato (ligado e não na bateria).</summary>
    public static bool IsHolding => TimerTuningPlan.ShouldHold(_want, _onBattery);

    /// <summary>Notebook tirado da tomada: solta o timer até voltar (<see cref="TimerTuningPlan.ShouldHold"/>).</summary>
    public static void SetOnBattery(bool onBattery) => _onBattery = onBattery;

    /// <summary>Liga (segura 0,5 ms numa thread dedicada) ou desliga (solta). Idempotente; falha de API não quebra nada.</summary>
    public static void Apply(bool on)
    {
        lock (Gate)
        {
            _want = on;
            if (on && _holder is null)
            {
                _holder = new Thread(HoldLoop) { IsBackground = true, Name = "BlackHoleTimerHold" };
                _holder.Start();
            }
        }
    }

    /// <summary>Thread dedicada: mantém e re-afirma os 0,5 ms enquanto o app quiser; solta e encerra quando desligam.</summary>
    private static void HoldLoop()
    {
        bool applied = false;
        try
        {
            while (_want)
            {
                try
                {
                    if (TimerTuningPlan.ShouldHold(_want, _onBattery))
                    {
                        NtSetTimerResolution(TimerTuningPlan.TargetHundredNs, setResolution: true, out _);
                        applied = true;
                    }
                    else if (applied)
                    {
                        // Na bateria: solta até voltar para a tomada.
                        NtSetTimerResolution(TimerTuningPlan.TargetHundredNs, setResolution: false, out _);
                        applied = false;
                    }
                }
                catch (Exception) { return; } // ntdll indisponível: segue sem o ajuste, nada quebra
                Thread.Sleep(ReassertMs); // algo no processo derruba o pedido; renovamos para manter de verdade.
            }
        }
        finally
        {
            if (applied) { try { NtSetTimerResolution(TimerTuningPlan.TargetHundredNs, setResolution: false, out _); } catch { } }
            lock (Gate) { _holder = null; }
        }
    }

    [DllImport("ntdll.dll")]
    private static extern int NtSetTimerResolution(uint desiredResolution, bool setResolution, out uint currentResolution);
}
