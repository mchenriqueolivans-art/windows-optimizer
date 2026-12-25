using System.Runtime.InteropServices;

namespace ResetExplode;

/// <summary>
/// Teste de Som e Teste de Voz (pedido do dono, 16 Dez 2026), direto pelo áudio do Windows (winmm), sem biblioteca de fora.
/// Som: tons gerados na hora em um lado só ou nos dois, grave e agudo, no dispositivo de saída padrão.
/// Voz: lê o microfone padrão, mede o volume de verdade (pico e média em dBFS), devolve a voz no fone ao vivo
/// e grava 5 s para ouvir depois. Nada vai para o disco nem para a internet.
/// </summary>
public static class AudioTest
{
    public const int Rate = 48000;

    // ---------------- winmm ----------------

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    internal struct WaveFormat
    {
        public short Tag, Channels;
        public int SamplesPerSec, AvgBytesPerSec;
        public short BlockAlign, BitsPerSample, Size;

        public static WaveFormat Pcm16(int channels) => new()
        {
            Tag = 1, Channels = (short)channels, SamplesPerSec = Rate, BitsPerSample = 16,
            BlockAlign = (short)(channels * 2), AvgBytesPerSec = Rate * channels * 2,
        };
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct WaveHdr
    {
        public IntPtr Data;
        public uint BufferLength, BytesRecorded;
        public IntPtr User;
        public uint Flags, Loops;
        public IntPtr Next, Reserved;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WaveInCaps
    {
        public short Mid, Pid;
        public int DriverVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        public int Formats;
        public short Channels, Reserved;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WaveOutCaps
    {
        public short Mid, Pid;
        public int DriverVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        public int Formats;
        public short Channels, Reserved;
        public int Support;
    }

    internal const uint WaveMapper = 0xFFFFFFFF;
    internal const uint Done = 1;
    private const uint PreferredGet = 0x2015; // DRVM_MAPPER_PREFERRED_GET

    [DllImport("winmm.dll")] internal static extern int waveInOpen(out IntPtr h, uint dev, ref WaveFormat f, IntPtr cb, IntPtr inst, uint flags);
    [DllImport("winmm.dll")] internal static extern int waveInPrepareHeader(IntPtr h, IntPtr hdr, int size);
    [DllImport("winmm.dll")] internal static extern int waveInUnprepareHeader(IntPtr h, IntPtr hdr, int size);
    [DllImport("winmm.dll")] internal static extern int waveInAddBuffer(IntPtr h, IntPtr hdr, int size);
    [DllImport("winmm.dll")] internal static extern int waveInStart(IntPtr h);
    [DllImport("winmm.dll")] internal static extern int waveInReset(IntPtr h);
    [DllImport("winmm.dll")] internal static extern int waveInClose(IntPtr h);
    [DllImport("winmm.dll")] internal static extern int waveOutOpen(out IntPtr h, uint dev, ref WaveFormat f, IntPtr cb, IntPtr inst, uint flags);
    [DllImport("winmm.dll")] internal static extern int waveOutPrepareHeader(IntPtr h, IntPtr hdr, int size);
    [DllImport("winmm.dll")] internal static extern int waveOutUnprepareHeader(IntPtr h, IntPtr hdr, int size);
    [DllImport("winmm.dll")] internal static extern int waveOutWrite(IntPtr h, IntPtr hdr, int size);
    [DllImport("winmm.dll")] internal static extern int waveOutReset(IntPtr h);
    [DllImport("winmm.dll")] internal static extern int waveOutClose(IntPtr h);
    [DllImport("winmm.dll")] private static extern int waveInGetNumDevs();
    [DllImport("winmm.dll")] private static extern int waveOutGetNumDevs();
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] private static extern int waveInGetDevCapsW(UIntPtr dev, ref WaveInCaps caps, int size);
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] private static extern int waveOutGetDevCapsW(UIntPtr dev, ref WaveOutCaps caps, int size);
    [DllImport("winmm.dll")] private static extern int waveInMessage(IntPtr dev, uint msg, out uint p1, out uint p2);
    [DllImport("winmm.dll")] private static extern int waveOutMessage(IntPtr dev, uint msg, out uint p1, out uint p2);

    internal static readonly int HdrSize = Marshal.SizeOf<WaveHdr>();
    private static readonly int FlagsOffset = (int)Marshal.OffsetOf<WaveHdr>(nameof(WaveHdr.Flags));
    private static readonly int RecordedOffset = (int)Marshal.OffsetOf<WaveHdr>(nameof(WaveHdr.BytesRecorded));

    internal static uint Flags(IntPtr hdr) => (uint)Marshal.ReadInt32(hdr, FlagsOffset);
    internal static int Recorded(IntPtr hdr) => Marshal.ReadInt32(hdr, RecordedOffset);

    /// <summary>Buffer de áudio com cabeçalho em memória fixa (o Windows escreve nele enquanto o app segue).</summary>
    internal sealed class Buffer : IDisposable
    {
        public readonly IntPtr Hdr;
        public readonly IntPtr Data;
        public readonly int Bytes;

        public Buffer(int bytes)
        {
            Bytes = bytes;
            Data = Marshal.AllocHGlobal(bytes);
            Hdr = Marshal.AllocHGlobal(HdrSize);
            Marshal.StructureToPtr(new WaveHdr { Data = Data, BufferLength = (uint)bytes }, Hdr, false);
        }

        public void Dispose()
        {
            Marshal.FreeHGlobal(Data);
            Marshal.FreeHGlobal(Hdr);
        }
    }

    // ---------------- dispositivos ----------------

    /// <summary>Nome do dispositivo de saída padrão (o Windows corta em 31 letras), ou null se não houver nenhum.</summary>
    public static string? OutputName()
    {
        try
        {
            if (waveOutGetNumDevs() == 0) return null;
            uint id = waveOutMessage(new IntPtr(0xFFFFFFFFL), PreferredGet, out var d, out _) == 0 ? d : 0;
            var caps = new WaveOutCaps();
            return waveOutGetDevCapsW((UIntPtr)id, ref caps, Marshal.SizeOf<WaveOutCaps>()) == 0 ? caps.Name.Trim() : null;
        }
        catch (Exception) { return null; }
    }

    /// <summary>Nome do microfone padrão, ou null se não houver nenhum.</summary>
    public static string? InputName()
    {
        try
        {
            if (waveInGetNumDevs() == 0) return null;
            uint id = waveInMessage(new IntPtr(0xFFFFFFFFL), PreferredGet, out var d, out _) == 0 ? d : 0;
            var caps = new WaveInCaps();
            return waveInGetDevCapsW((UIntPtr)id, ref caps, Marshal.SizeOf<WaveInCaps>()) == 0 ? caps.Name.Trim() : null;
        }
        catch (Exception) { return null; }
    }

    // ---------------- Teste de Som ----------------

    public enum Tone { Left, Right, Both, Bass, Treble }

    /// <summary>Amostras estéreo intercaladas (esq, dir, esq, dir…) do tom pedido. Volume baixo de propósito (fone no ouvido).</summary>
    public static short[] Make(Tone tone)
    {
        // Esquerda/Direita/Ambos: três bipes de 660 Hz, como passos; Grave 60 Hz; Agudo 10 kHz.
        (double freq, double secs, bool beeps, double vol) = tone switch
        {
            Tone.Bass => (60.0, 2.0, false, 0.45),
            Tone.Treble => (10000.0, 1.6, false, 0.10),
            _ => (660.0, 1.5, true, 0.22),
        };
        bool left = tone != Tone.Right, right = tone != Tone.Left;
        int n = (int)(secs * Rate);
        var pcm = new short[n * 2];
        int fade = Rate / 100; // 10 ms sem estalo
        for (int i = 0; i < n; i++)
        {
            double t = (double)i / Rate;
            double env = 1;
            if (beeps)
            {
                double inBeep = t % 0.5; // bipe de 0,3 s a cada 0,5 s
                if (inBeep > 0.3) continue;
                int k = (int)(inBeep * Rate);
                env = Math.Min(1, Math.Min(k, (int)(0.3 * Rate) - k) / (double)fade);
            }
            else env = Math.Min(1, Math.Min(i, n - i) / (double)(fade * 3));
            short s = (short)(Math.Sin(2 * Math.PI * freq * t) * vol * env * short.MaxValue);
            if (left) pcm[i * 2] = s;
            if (right) pcm[i * 2 + 1] = s;
        }
        return pcm;
    }

    /// <summary>Toca amostras PCM 16 bits no dispositivo padrão e espera terminar (ou cancelar).</summary>
    public static Task Play(short[] samples, int channels, CancellationToken ct) => Task.Run(() =>
    {
        if (ct.IsCancellationRequested) return;
        if (channels == 2 && StereoOutput.TryRaw(samples, ct)) return;
        if (ct.IsCancellationRequested) return;
        var fmt = WaveFormat.Pcm16(channels);
        int err = waveOutOpen(out var h, WaveMapper, ref fmt, IntPtr.Zero, IntPtr.Zero, 0);
        if (err != 0) throw new InvalidOperationException("Nenhuma saída de som respondeu (fone ou caixa desconectado?).");
        using var buf = new Buffer(samples.Length * 2);
        try
        {
            Marshal.Copy(samples, 0, buf.Data, samples.Length);
            if (waveOutPrepareHeader(h, buf.Hdr, HdrSize) != 0 || waveOutWrite(h, buf.Hdr, HdrSize) != 0)
                throw new InvalidOperationException("Não foi possível reproduzir o teste.");
            while ((Flags(buf.Hdr) & Done) == 0 && !ct.IsCancellationRequested) Thread.Sleep(20);
        }
        finally
        {
            waveOutReset(h);
            waveOutUnprepareHeader(h, buf.Hdr, HdrSize);
            waveOutClose(h);
        }
    });

    // ---------------- Teste de Voz: medidas ----------------

    /// <summary>Nível em dBFS (0 = máximo). Silêncio absoluto vira -96.</summary>
    public static double Db(double linear) => linear <= 0.0000158 ? -96 : 20 * Math.Log10(linear);

    /// <summary>Resultado da gravação de 5 s: pico, voz (trechos mais altos) e ruído de fundo (trechos mais baixos).</summary>
    public sealed record VoiceResult(double PeakDb, double VoiceDb, double NoiseDb, bool Clipped, bool AllSilent)
    {
        public string Verdict => AllSilent ? "Só silêncio. Confira se o microfone está ligado e liberado em Configurações do Windows > Privacidade > Microfone."
            : Clipped ? "Sua voz está estourando (passa do máximo). Baixe o volume do microfone no Windows ou no Discord."
            : VoiceDb < -38 ? "Sua voz chega muito baixa. Aproxime o microfone ou suba o volume dele no Windows."
            : NoiseDb > -45 ? "Tem muito ruído de fundo (ventilador, ar, rua). Ligue a supressão de ruído do Discord ou afaste o microfone da fonte."
            : "Microfone ok: voz em bom volume e pouco ruído de fundo.";

        public bool Ok => !AllSilent && !Clipped && VoiceDb >= -38 && NoiseDb <= -45;
    }

    /// <summary>Analisa a gravação em blocos de 50 ms: o ruído é o bloco mais baixo (10%), a voz é o mais alto (90%).</summary>
    public static VoiceResult Analyze(IReadOnlyList<short> s)
    {
        int block = Rate / 20;
        var rms = new List<double>();
        int peak = 0, clip = 0;
        for (int b = 0; b + block <= s.Count; b += block)
        {
            double sum = 0;
            for (int i = b; i < b + block; i++)
            {
                int v = Math.Abs((int)s[i]);
                if (v > peak) peak = v;
                if (v >= 32700) clip++;
                sum += (double)s[i] * s[i];
            }
            rms.Add(Math.Sqrt(sum / block) / 32768.0);
        }
        if (rms.Count == 0) return new VoiceResult(-96, -96, -96, false, true);
        rms.Sort();
        double noise = rms[(int)(rms.Count * 0.1)], voice = rms[Math.Min(rms.Count - 1, (int)(rms.Count * 0.9))];
        return new VoiceResult(Db(peak / 32768.0), Db(voice), Db(noise), clip > Rate / 100, peak < 4);
    }
}

/// <summary>
/// Microfone aberto: lê em blocos de 20 ms, guarda o pico para a barra de volume, devolve a voz no fone
/// quando <see cref="Monitor"/> está ligado e grava quando pedido. Uma linha própria cuida de tudo; Dispose fecha.
/// </summary>
public sealed class MicSession : IDisposable
{
    private const int Block = AudioTest.Rate / 50; // 20 ms
    private const int InCount = 6, OutCount = 10;

    private readonly IntPtr _in;
    private IntPtr _out;
    private readonly AudioTest.Buffer[] _inBufs = new AudioTest.Buffer[InCount];
    private readonly AudioTest.Buffer[] _outBufs = new AudioTest.Buffer[OutCount];
    private readonly bool[] _outUsed = new bool[OutCount];
    private int _nextIn, _nextOut;
    private readonly Thread _thread;
    private volatile bool _stop;
    private readonly object _recLock = new();
    private List<short>? _rec;
    private int _recMax;

    /// <summary>Pico do último bloco, de 0 a 1.</summary>
    public volatile float Peak;
    /// <summary>Devolver a voz no fone ao vivo.</summary>
    public volatile bool Monitor;

    public MicSession()
    {
        var fmt = AudioTest.WaveFormat.Pcm16(1);
        int err = AudioTest.waveInOpen(out _in, AudioTest.WaveMapper, ref fmt, IntPtr.Zero, IntPtr.Zero, 0);
        if (err != 0)
            throw new InvalidOperationException(err == 2 || err == 6
                ? "Nenhum microfone encontrado."
                : "O Windows não liberou o microfone. Veja Configurações > Privacidade > Microfone e feche apps que usam ele com exclusividade.");
        for (int i = 0; i < InCount; i++)
        {
            _inBufs[i] = new AudioTest.Buffer(Block * 2);
            AudioTest.waveInPrepareHeader(_in, _inBufs[i].Hdr, AudioTest.HdrSize);
            AudioTest.waveInAddBuffer(_in, _inBufs[i].Hdr, AudioTest.HdrSize);
        }
        AudioTest.waveInStart(_in);
        _thread = new Thread(Loop) { IsBackground = true, Name = "HIDRA microfone", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    /// <summary>Começa a gravar (até <paramref name="seconds"/> s). <see cref="TakeRecording"/> devolve o que foi gravado.</summary>
    public void StartRecording(double seconds)
    {
        lock (_recLock) { _rec = new List<short>((int)(seconds * AudioTest.Rate)); _recMax = (int)(seconds * AudioTest.Rate); }
    }

    public List<short> TakeRecording()
    {
        lock (_recLock) { var r = _rec ?? new List<short>(); _rec = null; return r; }
    }

    private void Loop()
    {
        var tmp = new short[Block];
        while (!_stop)
        {
            var buf = _inBufs[_nextIn];
            if ((AudioTest.Flags(buf.Hdr) & AudioTest.Done) == 0) { Thread.Sleep(4); continue; }
            int n = Math.Min(Block, AudioTest.Recorded(buf.Hdr) / 2);
            Marshal.Copy(buf.Data, tmp, 0, n);
            int peak = 0;
            for (int i = 0; i < n; i++) { int v = Math.Abs((int)tmp[i]); if (v > peak) peak = v; }
            Peak = peak / 32768f;
            lock (_recLock)
            {
                if (_rec != null) for (int i = 0; i < n && _rec.Count < _recMax; i++) _rec.Add(tmp[i]);
            }
            if (Monitor) Echo(tmp, n); else CloseOut();
            // devolve o buffer ao Windows
            AudioTest.waveInUnprepareHeader(_in, buf.Hdr, AudioTest.HdrSize);
            Marshal.WriteInt32(buf.Hdr, (int)Marshal.OffsetOf<AudioTest.WaveHdr>(nameof(AudioTest.WaveHdr.Flags)), 0);
            AudioTest.waveInPrepareHeader(_in, buf.Hdr, AudioTest.HdrSize);
            AudioTest.waveInAddBuffer(_in, buf.Hdr, AudioTest.HdrSize);
            _nextIn = (_nextIn + 1) % InCount;
        }
    }

    private void Echo(short[] data, int n)
    {
        if (_out == IntPtr.Zero)
        {
            var fmt = AudioTest.WaveFormat.Pcm16(1);
            if (AudioTest.waveOutOpen(out _out, AudioTest.WaveMapper, ref fmt, IntPtr.Zero, IntPtr.Zero, 0) != 0) { _out = IntPtr.Zero; Monitor = false; return; }
            for (int i = 0; i < OutCount; i++) { _outBufs[i] = new AudioTest.Buffer(Block * 2); _outUsed[i] = false; }
            _nextOut = 0;
        }
        var ob = _outBufs[_nextOut];
        if (_outUsed[_nextOut])
        {
            if ((AudioTest.Flags(ob.Hdr) & AudioTest.Done) == 0) return; // fila cheia: pula o bloco em vez de atrasar a voz
            AudioTest.waveOutUnprepareHeader(_out, ob.Hdr, AudioTest.HdrSize);
        }
        Marshal.Copy(data, 0, ob.Data, n);
        Marshal.StructureToPtr(new AudioTest.WaveHdr { Data = ob.Data, BufferLength = (uint)(n * 2) }, ob.Hdr, false);
        AudioTest.waveOutPrepareHeader(_out, ob.Hdr, AudioTest.HdrSize);
        AudioTest.waveOutWrite(_out, ob.Hdr, AudioTest.HdrSize);
        _outUsed[_nextOut] = true;
        _nextOut = (_nextOut + 1) % OutCount;
    }

    private void CloseOut()
    {
        if (_out == IntPtr.Zero) return;
        AudioTest.waveOutReset(_out);
        for (int i = 0; i < OutCount; i++)
        {
            if (_outUsed[i]) AudioTest.waveOutUnprepareHeader(_out, _outBufs[i].Hdr, AudioTest.HdrSize);
            _outBufs[i].Dispose();
            _outUsed[i] = false;
        }
        AudioTest.waveOutClose(_out);
        _out = IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_stop) return;
        _stop = true;
        _thread.Join(1000);
        CloseOut();
        AudioTest.waveInReset(_in);
        foreach (var b in _inBufs)
        {
            AudioTest.waveInUnprepareHeader(_in, b.Hdr, AudioTest.HdrSize);
            b.Dispose();
        }
        AudioTest.waveInClose(_in);
    }
}
