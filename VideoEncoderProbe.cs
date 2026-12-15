using System.Runtime.InteropServices;

namespace ResetExplode;

/// <summary>
/// Confere se o Windows tem compressão de vídeo H.264 feita pela PLACA (NVIDIA NVENC, AMD VCE/VCN, Intel Quick Sync).
/// É o que transmissões usam (HIDRA CORE, Discord, OBS). Pergunta ao Media Foundation do Windows quais compressores de
/// hardware estão registrados; o driver da placa é quem registra. Só leitura: não abre nem muda nada.
/// </summary>
public static class VideoEncoderProbe
{
    private static readonly Guid VideoEncoderCategory = new("f79eac7d-e545-4387-bdee-d647d7bde42a"); // MFT_CATEGORY_VIDEO_ENCODER
    private static readonly Guid MediaTypeVideo = new("73646976-0000-0010-8000-00aa00389b71");       // MFMediaType_Video
    private static readonly Guid FormatH264 = new("34363248-0000-0010-8000-00aa00389b71");           // MFVideoFormat_H264
    private const uint MfVersion = 0x00020070;
    private const uint MfStartupLite = 1;
    private const uint EnumHardware = 0x4, EnumSortAndFilter = 0x40;

    [StructLayout(LayoutKind.Sequential)]
    private struct TypeInfo { public Guid Major; public Guid Sub; }

    [DllImport("mfplat.dll")] private static extern int MFStartup(uint version, uint flags);
    [DllImport("mfplat.dll")] private static extern int MFShutdown();
    [DllImport("mfplat.dll")]
    private static extern int MFTEnumEx(Guid category, uint flags, IntPtr input, ref TypeInfo output, out IntPtr activates, out uint count);

    /// <summary>Quantos compressores H.264 de hardware o Windows tem; nulo = não deu para perguntar (ex.: Windows "N").</summary>
    public static int? HardwareH264Count()
    {
        try
        {
            if (MFStartup(MfVersion, MfStartupLite) < 0) return null;
            try
            {
                var output = new TypeInfo { Major = MediaTypeVideo, Sub = FormatH264 };
                if (MFTEnumEx(VideoEncoderCategory, EnumHardware | EnumSortAndFilter, IntPtr.Zero, ref output, out var array, out var count) < 0)
                    return null;
                for (int i = 0; i < count; i++)
                {
                    var p = Marshal.ReadIntPtr(array, i * IntPtr.Size);
                    if (p != IntPtr.Zero) Marshal.Release(p);
                }
                if (array != IntPtr.Zero) Marshal.FreeCoTaskMem(array);
                return (int)count;
            }
            finally { MFShutdown(); }
        }
        catch { return null; }
    }
}
