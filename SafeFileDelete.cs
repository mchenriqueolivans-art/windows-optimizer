using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace ResetExplode;

/// <summary>
/// Apaga um arquivo de uma pasta que o usuário comum controla (ex.: %TEMP%) sem nunca alcançar outro lugar, mesmo com
/// o app como administrador (auditoria I4). O arquivo é aberto sem seguir redirecionamento; pelo próprio handle
/// confere-se que não é link nem tem outros nomes (link físico) e que o caminho REAL dele (GetFinalPathNameByHandle)
/// está dentro da pasta permitida; só então o handle é marcado para apagar. Trocar uma pasta por junção no meio do
/// caminho não adianta: o que é apagado é exatamente o objeto conferido.
/// </summary>
public static class SafeFileDelete
{
    private const uint Delete = 0x00010000;
    private const uint FileReadAttributes = 0x0080;
    private const uint ShareAll = 0x1 | 0x2 | 0x4;
    private const uint OpenExisting = 3;
    private const uint FlagOpenReparsePoint = 0x00200000;
    private const uint FlagBackupSemantics = 0x02000000;
    private const uint AttributeDirectory = 0x10;
    private const uint AttributeReparsePoint = 0x400;
    private const int FileDispositionInfo = 4;

    /// <summary>Apaga <paramref name="path"/> se ele for um arquivo comum dentro de <paramref name="root"/>; senão lança <see cref="IOException"/>.</summary>
    public static void DeleteWithin(string root, string path)
    {
        var realRoot = FinalPathOfDirectory(root);
        using var handle = CreateFileW(path, Delete | FileReadAttributes, ShareAll, IntPtr.Zero, OpenExisting,
            FlagOpenReparsePoint | FlagBackupSemantics, IntPtr.Zero);
        if (handle.IsInvalid) throw new IOException("Não foi possível abrir o arquivo para apagar: " + new Win32Exception(Marshal.GetLastWin32Error()).Message);
        if (!GetFileInformationByHandle(handle, out var info)) throw new IOException("Não foi possível conferir o arquivo antes de apagar.");
        if ((info.FileAttributes & (AttributeDirectory | AttributeReparsePoint)) != 0)
            throw new IOException("É uma pasta ou um redirecionamento; nada foi apagado.");
        if (info.NumberOfLinks != 1) throw new IOException("O arquivo tem outros nomes (link físico); nada foi apagado.");
        var real = FinalPath(handle);
        if (!SetupPaths.IsSameOrInside(real, realRoot) || string.Equals(Path.TrimEndingDirectorySeparator(real), realRoot, StringComparison.OrdinalIgnoreCase))
            throw new IOException("O arquivo real está fora da pasta permitida; nada foi apagado.");
        var dispose = 1;
        if (!SetFileInformationByHandle(handle, FileDispositionInfo, ref dispose, sizeof(int)))
            throw new IOException("O Windows não apagou o arquivo: " + new Win32Exception(Marshal.GetLastWin32Error()).Message);
    }

    /// <summary>
    /// Caminho real da pasta permitida. Auditoria R1: ele precisa ser IGUAL ao nome longo do caminho pedido — uma
    /// junção em qualquer nível ACIMA da pasta (ex.: <c>perfil\j\ProgramData</c> com <c>j</c> → <c>C:\</c>) faz o
    /// caminho real ser outro e a exclusão é recusada. Um 8.3 (<c>NOMELO~1</c>) vale o mesmo que o nome longo (R12).
    /// </summary>
    private static string FinalPathOfDirectory(string directory)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        using var handle = CreateFileW(full, FileReadAttributes, ShareAll, IntPtr.Zero, OpenExisting,
            FlagBackupSemantics | FlagOpenReparsePoint, IntPtr.Zero);
        if (handle.IsInvalid) throw new IOException("A pasta permitida não pôde ser aberta.");
        if (!GetFileInformationByHandle(handle, out var info) || (info.FileAttributes & AttributeReparsePoint) != 0 || (info.FileAttributes & AttributeDirectory) == 0)
            throw new IOException("A pasta permitida é um redirecionamento; nada foi apagado.");
        var real = Path.TrimEndingDirectorySeparator(FinalPath(handle));
        var expected = Path.TrimEndingDirectorySeparator(NoFollowDirectory.LongPath(full));
        if (!string.Equals(real, expected, StringComparison.OrdinalIgnoreCase))
            throw new IOException("A pasta permitida passa por um redirecionamento (o caminho real é " + real + "); nada foi apagado.");
        return real;
    }

    private static string FinalPath(SafeFileHandle handle)
    {
        var buffer = new char[1024];
        var length = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Length, 0);
        if (length == 0 || length >= buffer.Length) throw new IOException("Não foi possível ler o caminho real do arquivo.");
        var text = new string(buffer, 0, (int)length);
        if (text.StartsWith(@"\\?\UNC\", StringComparison.Ordinal)) throw new IOException("Arquivo em rede; nada foi apagado.");
        return text.StartsWith(@"\\?\", StringComparison.Ordinal) ? text[4..] : text;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ByHandleFileInformation
    {
        public uint FileAttributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime, LastAccessTime, LastWriteTime;
        public uint VolumeSerialNumber, FileSizeHigh, FileSizeLow, NumberOfLinks, FileIndexHigh, FileIndexLow;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out ByHandleFileInformation information);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, [Out] char[] path, uint length, uint flags);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle file, int informationClass, ref int information, int size);
}
