using System.Runtime.InteropServices;

namespace ResetExplode;

/// <summary>
/// Segura o timer do sistema numa resolução fina (0,5 ms) enquanto o app roda — ganho real de responsividade
/// (menos engasgo/latência), não maquiagem. Some sozinho quando o app fecha, e o "Desfazer otimização" solta na
/// hora. As decisões ficam em <see cref="TimerTuningPlan"/>; aqui só a chamada ao Windows.
/// </summary>
public static class TimerTuning
{
    private static bool _on;

    /// <summary>Verdadeiro enquanto o app está segurando o timer fino.</summary>
    public static bool IsOn => _on;

    /// <summary>Liga (segura 0,5 ms) ou desliga (solta). Idempotente; falha de API não quebra nada.</summary>
    public static void Apply(bool on)
    {
        if (on == _on) return;
        try
        {
            NtSetTimerResolution(TimerTuningPlan.TargetHundredNs, setResolution: on, out _);
            _on = on;
        }
        catch (Exception) { /* ntdll indisponível: segue sem o ajuste, nada quebra */ }
    }

    [DllImport("ntdll.dll")]
    private static extern int NtSetTimerResolution(uint desiredResolution, bool setResolution, out uint currentResolution);
}
