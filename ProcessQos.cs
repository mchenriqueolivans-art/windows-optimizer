using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;

namespace ResetExplode;

/// <summary>
/// Chamadas ao Windows do modo leve (<see cref="BackgroundModeRules"/>). Só tocam o processo do próprio Hermes.
///
/// Timer fino: no Windows 11, quando a janela de um processo está minimizada ou escondida, o sistema pode IGNORAR o
/// pedido de timer desse processo (economia de energia). O Hermes passa a maior parte do tempo na bandeja enquanto o
/// usuário joga, então avisamos o Windows para sempre respeitar o nosso pedido de 0,5 ms
/// (PROCESS_POWER_THROTTLING_IGNORE_TIMER_RESOLUTION no ControlMask e fora do StateMask, como manda a documentação).
/// </summary>
public static class ProcessQos
{
    private const int ProcessPowerThrottling = 4;
    private const uint ThrottleExecutionSpeed = 0x1;
    private const uint ThrottleIgnoreTimerResolution = 0x4;

    private static readonly object Gate = new();
    private static bool _eco;

    /// <summary>Verdadeiro enquanto o Hermes está no modo de eficiência (minimizado ou na bandeja, parado).</summary>
    public static bool IsEco => _eco;

    /// <summary>Liga/desliga o modo de eficiência do próprio processo. Falha de API não quebra nada.</summary>
    public static void SetEco(bool eco)
    {
        lock (Gate)
        {
            _eco = eco;
            ApplyThrottling();
            try { Process.GetCurrentProcess().PriorityClass = eco ? ProcessPriorityClass.Idle : ProcessPriorityClass.Normal; }
            catch (Exception) { /* sem permissão para mudar a prioridade: segue só com o EcoQoS */ }
        }
    }

    /// <summary>Na abertura: garante que o Windows respeite o timer fino mesmo com a janela escondida.</summary>
    public static void HonorTimerResolution()
    {
        lock (Gate) ApplyThrottling();
    }

    private static void ApplyThrottling()
    {
        var state = new PowerThrottlingState
        {
            Version = 1,
            // Timer: sempre "não ignorar". Velocidade: limitada só no modo leve; fora dele o Windows decide sozinho.
            ControlMask = ThrottleIgnoreTimerResolution | (_eco ? ThrottleExecutionSpeed : 0),
            StateMask = _eco ? ThrottleExecutionSpeed : 0,
        };
        try
        {
            if (Set(ref state)) return;
            // Windows 10 não conhece o bit do timer (lá o pedido já vale para o sistema todo): só a velocidade.
            state.ControlMask &= ~ThrottleIgnoreTimerResolution;
            if (state.ControlMask != 0) Set(ref state);
        }
        catch (Exception) { /* kernel32 sem a função (Windows antigo): sem modo de eficiência, nada quebra */ }
    }

    private static bool Set(ref PowerThrottlingState state) =>
        SetProcessInformation(GetCurrentProcess(), ProcessPowerThrottling, ref state, (uint)Marshal.SizeOf<PowerThrottlingState>());

    /// <summary>
    /// Devolve ao Windows a memória que a janela escondida não está usando: coleta o lixo do .NET (compactando) e corta
    /// o conjunto de trabalho do PRÓPRIO processo. O que for preciso de novo volta sozinho quando a janela reabrir.
    /// </summary>
    public static void TrimOwnMemory()
    {
        try
        {
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            SetProcessWorkingSetSize(GetCurrentProcess(), -1, -1);
        }
        catch (Exception) { /* sem corte: só fica com a memória de antes */ }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerThrottlingState
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessInformation(IntPtr process, int informationClass, ref PowerThrottlingState information, uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessWorkingSetSize(IntPtr process, nint minimum, nint maximum);
}
