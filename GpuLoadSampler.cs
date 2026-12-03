using System.Runtime.InteropServices;

namespace ResetExplode;

/// <summary>
/// Uso da GPU como o Gerenciador de Tarefas mostra: contador "GPU Engine\Utilization Percentage" (PDH, sem admin),
/// somado por motor de cada placa (3D, cópia, vídeo…) e o mais ocupado é a porcentagem. Nulo quando o Windows
/// não oferece o contador ou ainda não há intervalo para medir (primeira leitura).
/// </summary>
public sealed class GpuLoadSampler : IDisposable
{
    private const uint PdhFmtDouble = 0x00000200;
    private const uint PdhMoreData = 0x800007D2;
    private const uint PdhCstatusValidData = 0, PdhCstatusNewData = 1;

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhOpenQueryW(string? source, IntPtr user, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhAddEnglishCounterW(IntPtr query, string path, IntPtr user, out IntPtr counter);
    [DllImport("pdh.dll")] private static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint bufferSize, out uint itemCount, IntPtr buffer);
    [DllImport("pdh.dll")] private static extern uint PdhCloseQuery(IntPtr query);

    private IntPtr _query, _counter;
    private bool _failed;
    private readonly object _gate = new();

    /// <summary>Porcentagem desde a leitura anterior (0–100); nulo quando não deu para medir.</summary>
    public double? Sample()
    {
        lock (_gate)
        {
            if (_failed) return null;
            try
            {
                if (_query == IntPtr.Zero)
                {
                    if (PdhOpenQueryW(null, IntPtr.Zero, out _query) != 0 ||
                        PdhAddEnglishCounterW(_query, @"\GPU Engine(*)\Utilization Percentage", IntPtr.Zero, out _counter) != 0)
                    {
                        Close();
                        _failed = true;
                        return null;
                    }
                    PdhCollectQueryData(_query); // primeira coleta: só abre o intervalo
                    return null;
                }
                if (PdhCollectQueryData(_query) != 0) return null;

                uint size = 0;
                uint status = PdhGetFormattedCounterArrayW(_counter, PdhFmtDouble, ref size, out _, IntPtr.Zero);
                if (status != PdhMoreData || size == 0) return status == 0 ? 0 : null;
                var buffer = Marshal.AllocHGlobal((int)size);
                try
                {
                    if (PdhGetFormattedCounterArrayW(_counter, PdhFmtDouble, ref size, out uint count, buffer) != 0) return null;
                    // PDH_FMT_COUNTERVALUE_ITEM_W: nome (ponteiro), CStatus em +8, double em +16; 24 bytes em x64 e x86.
                    const int itemSize = 24;
                    var perEngine = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < count; i++)
                    {
                        var item = buffer + i * itemSize;
                        uint cstatus = (uint)Marshal.ReadInt32(item, 8);
                        if (cstatus != PdhCstatusValidData && cstatus != PdhCstatusNewData) continue;
                        double value = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(item, 16));
                        string name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(item)) ?? "";
                        string key = EngineKey(name);
                        perEngine[key] = perEngine.GetValueOrDefault(key) + value;
                    }
                    return perEngine.Count == 0 ? 0 : Math.Clamp(perEngine.Values.Max(), 0, 100);
                }
                finally { Marshal.FreeHGlobal(buffer); }
            }
            catch (Exception) { return null; }
        }
    }

    /// <summary>"pid_123_luid_0x0_0x1A2B_phys_0_eng_0_engtype_3D" → "luid_0x0_0x1A2B_phys_0_eng_0_engtype_3D": um motor de uma placa, somando todos os processos.</summary>
    internal static string EngineKey(string instance)
    {
        int luid = instance.IndexOf("luid_", StringComparison.OrdinalIgnoreCase);
        return luid >= 0 ? instance[luid..] : instance;
    }

    private void Close()
    {
        if (_query != IntPtr.Zero) PdhCloseQuery(_query);
        _query = _counter = IntPtr.Zero;
    }

    public void Dispose()
    {
        lock (_gate) Close();
    }
}
