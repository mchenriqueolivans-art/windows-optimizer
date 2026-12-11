using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace ResetExplode;

/// <summary>Item de uma pasta lida pelo handle (o nome é só o último componente).</summary>
public sealed record NoFollowEntry(string Name, bool IsDirectory, bool IsReparsePoint, long Length, DateTime LastWriteTimeUtc);

/// <summary>
/// Pasta aberta por HANDLE, sem nunca seguir redirecionamento (auditoria R1/R2/R3). Cada nível abaixo da pasta de
/// partida é aberto relativo ao handle do nível de cima (<c>NtCreateFile</c> com <c>RootDirectory</c>,
/// <c>OBJ_DONT_REPARSE</c> e <c>FILE_OPEN_REPARSE_POINT</c>); um nível que seja junção ou link simbólico é recusado.
/// Tudo o que se cria, lê, renomeia ou apaga depois é relativo ao handle da pasta — trocar uma pasta do caminho por
/// uma junção depois da conferência não muda o objeto em que o administrador mexe.
/// </summary>
public sealed class NoFollowDirectory : IDisposable
{
    private readonly SafeFileHandle _handle;

    /// <summary>Caminho real (GetFinalPathNameByHandle: nomes longos, sem 8.3), sem <c>\\?\</c>.</summary>
    public string FinalPath { get; }

    private NoFollowDirectory(SafeFileHandle handle)
    {
        _handle = handle;
        try { FinalPath = NoFollowNative.FinalPath(handle); }
        catch { handle.Dispose(); throw; }
    }

    public void Dispose() => _handle.Dispose();

    /// <summary>
    /// Pasta de partida cujo caminho vem do próprio Windows (perfil, Arquivos de Programas, ProgramData): os níveis
    /// ACIMA dela só um administrador muda, então são resolvidos normalmente; a própria pasta não pode ser um redirecionamento.
    /// </summary>
    public static NoFollowDirectory OpenTrusted(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal))
            throw new IOException("Pasta de partida inválida: " + path);
        var handle = NoFollowNative.CreateFileW(Path.GetFullPath(path), NoFollowNative.DirectoryAccess, NoFollowNative.ShareAll, IntPtr.Zero,
            NoFollowNative.OpenExisting, NoFollowNative.FlagBackupSemantics | NoFollowNative.FlagOpenReparsePoint, IntPtr.Zero);
        if (handle.IsInvalid) throw NoFollowNative.Win32Failure("A pasta " + path + " não pôde ser aberta");
        RequireRealDirectory(handle, path);
        return new NoFollowDirectory(handle);
    }

    /// <summary>
    /// Abre <paramref name="path"/> partindo de <paramref name="container"/> nível por nível, sem seguir nenhum
    /// redirecionamento. Os caminhos são comparados em nome longo (um 8.3 vale o mesmo). Com <paramref name="create"/>,
    /// os níveis que faltam são criados (relativos ao handle de cima).
    /// </summary>
    public static NoFollowDirectory OpenWithin(NoFollowDirectory container, string containerPath, string path, bool create)
    {
        var segments = SegmentsBelow(containerPath, path);
        var current = container.OpenChildOrSelf(segments, create);
        if (!IsSameOrInside(current.FinalPath, container.FinalPath))
        {
            current.Dispose();
            throw new IOException("O caminho real da pasta saiu da pasta permitida; nada foi feito.");
        }
        return current;
    }

    /// <summary>Atalho: abre a pasta de partida e, dentro dela, o caminho pedido.</summary>
    public static NoFollowDirectory OpenWithin(string containerPath, string path, bool create)
    {
        using var container = OpenTrusted(containerPath);
        return OpenWithin(container, containerPath, path, create);
    }

    /// <summary>Componentes de <paramref name="path"/> abaixo de <paramref name="containerPath"/>; lança quando está fora.</summary>
    public static IReadOnlyList<string> SegmentsBelow(string containerPath, string path)
    {
        var root = Path.TrimEndingDirectorySeparator(LongPath(Path.GetFullPath(containerPath)));
        var full = Path.TrimEndingDirectorySeparator(LongPath(Path.GetFullPath(path)));
        if (string.Equals(full, root, StringComparison.OrdinalIgnoreCase)) return Array.Empty<string>();
        if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new IOException($"A pasta {path} não fica dentro de {containerPath}; nada foi feito.");
        var segments = full[(root.Length + 1)..].Split(Path.DirectorySeparatorChar);
        foreach (var segment in segments) RequireName(segment);
        return segments;
    }

    private NoFollowDirectory OpenChildOrSelf(IReadOnlyList<string> segments, bool create)
    {
        var current = OpenChildInternal(".", create: false, self: true);
        foreach (var segment in segments)
        {
            NoFollowDirectory next;
            try { next = current.OpenChild(segment, create); }
            finally { current.Dispose(); }
            current = next;
        }
        return current;
    }

    /// <summary>Subpasta direta, aberta relativa a este handle e sem seguir redirecionamento.</summary>
    public NoFollowDirectory OpenChild(string name, bool create) => OpenChildInternal(RequireName(name), create, self: false);

    /// <summary>Subpasta direta, ou nulo quando ela não existe.</summary>
    public NoFollowDirectory? TryOpenChild(string name)
    {
        try { return OpenChild(name, create: false); }
        catch (FileNotFoundException) { return null; }
    }

    private NoFollowDirectory OpenChildInternal(string name, bool create, bool self)
    {
        // "." não passa pelo NtCreateFile: reabrir a si mesmo é duplicar o handle.
        if (self)
        {
            var process = NoFollowNative.GetCurrentProcess();
            if (!NoFollowNative.DuplicateHandle(process, _handle, process, out var duplicate, 0, false, NoFollowNative.DuplicateSameAccess))
                throw NoFollowNative.Win32Failure("A pasta não pôde ser reaberta");
            return new NoFollowDirectory(duplicate);
        }
        var handle = NoFollowNative.OpenRelative(_handle, name, NoFollowNative.DirectoryAccess,
            create ? NoFollowNative.FileOpenIf : NoFollowNative.FileOpen, NoFollowNative.FileDirectoryFile, FinalPath);
        RequireRealDirectory(handle, Path.Combine(FinalPath, name));
        return new NoFollowDirectory(handle);
    }

    private static void RequireRealDirectory(SafeFileHandle handle, string what)
    {
        var info = NoFollowNative.Information(handle);
        if ((info.FileAttributes & NoFollowNative.AttributeReparsePoint) != 0)
        {
            handle.Dispose();
            throw new IOException($"{what} é um redirecionamento (junção ou link); nada foi feito.");
        }
        if ((info.FileAttributes & NoFollowNative.AttributeDirectory) == 0)
        {
            handle.Dispose();
            throw new IOException($"{what} não é uma pasta; nada foi feito.");
        }
    }

    /// <summary>Conteúdo direto, lido pelo handle (não pelo caminho).</summary>
    public IReadOnlyList<NoFollowEntry> List() => NoFollowNative.List(_handle);

    /// <summary>Verdadeiro quando existe um item com esse nome (arquivo, pasta ou link).</summary>
    public bool Exists(string name) =>
        List().Any(entry => string.Equals(entry.Name, RequireName(name), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Abre um arquivo comum desta pasta. Recusa link, pasta e (com <paramref name="singleLink"/>) arquivo com outros
    /// nomes (link físico: o conteúdo seria de outro arquivo). <paramref name="mode"/>: Open, CreateNew ou OpenOrCreate.
    /// </summary>
    public FileStream OpenFile(string name, FileMode mode, FileAccess access, bool singleLink = true, bool delete = false)
    {
        RequireName(name);
        uint disposition = mode switch
        {
            FileMode.Open => NoFollowNative.FileOpen,
            FileMode.CreateNew => NoFollowNative.FileCreate,
            FileMode.OpenOrCreate => NoFollowNative.FileOpenIf,
            _ => throw new ArgumentOutOfRangeException(nameof(mode)),
        };
        uint desired = NoFollowNative.FileReadAttributes | NoFollowNative.Synchronize;
        if (access.HasFlag(FileAccess.Read)) desired |= NoFollowNative.GenericRead;
        if (access.HasFlag(FileAccess.Write)) desired |= NoFollowNative.GenericWrite;
        if (delete) desired |= NoFollowNative.Delete;
        var handle = NoFollowNative.OpenRelative(_handle, name, desired, disposition, NoFollowNative.FileNonDirectoryFile, FinalPath,
            share: access.HasFlag(FileAccess.Write) ? 0u : NoFollowNative.ShareRead);
        try
        {
            var info = NoFollowNative.Information(handle);
            if ((info.FileAttributes & (NoFollowNative.AttributeReparsePoint | NoFollowNative.AttributeDirectory)) != 0)
                throw new IOException($"{name} é um redirecionamento ou uma pasta; nada foi feito.");
            if (singleLink && info.NumberOfLinks != 1)
                throw new IOException($"{name} tem outros nomes (link físico); nada foi feito.");
            if (!IsSameOrInside(NoFollowNative.FinalPath(handle), FinalPath))
                throw new IOException($"O caminho real de {name} saiu da pasta; nada foi feito.");
            return new FileStream(handle, access);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    /// <summary>Lê um arquivo comum inteiro (até <paramref name="maxBytes"/>).</summary>
    public byte[] ReadAllBytes(string name, long maxBytes = 64L * 1024 * 1024)
    {
        using var stream = OpenFile(name, FileMode.Open, FileAccess.Read);
        if (stream.Length > maxBytes) throw new IOException($"{name} é grande demais; nada foi lido.");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    /// <summary>Cria um arquivo novo (falha se já existe qualquer coisa com o nome) com o conteúdo, já gravado em disco.</summary>
    public void CreateNew(string name, ReadOnlySpan<byte> bytes)
    {
        using var stream = OpenFile(name, FileMode.CreateNew, FileAccess.Write);
        stream.Write(bytes);
        stream.Flush(flushToDisk: true);
    }

    /// <summary>Grava de forma atômica: temporário novo nesta pasta, flush, e troca pelo nome (relativa ao handle).</summary>
    public void WriteAtomic(string name, ReadOnlySpan<byte> bytes)
    {
        RequireName(name);
        var temporary = name + "." + Guid.NewGuid().ToString("N") + ".tmp";
        using var stream = OpenFile(temporary, FileMode.CreateNew, FileAccess.Write, delete: true);
        try
        {
            stream.Write(bytes);
            stream.Flush(flushToDisk: true);
            NoFollowNative.Rename(stream.SafeFileHandle, _handle, name, replace: true);
        }
        catch
        {
            try { NoFollowNative.MarkForDeletion(stream.SafeFileHandle); } catch (IOException) { }
            throw;
        }
    }

    /// <summary>Renomeia um item desta pasta para <paramref name="newName"/> em <paramref name="destination"/> (ou nesta), pelo handle.</summary>
    public void Rename(string name, string newName, bool replace, NoFollowDirectory? destination = null)
    {
        RequireName(newName);
        using var handle = OpenAny(name, NoFollowNative.Delete | NoFollowNative.FileReadAttributes | NoFollowNative.Synchronize);
        NoFollowNative.Rename(handle, (destination ?? this)._handle, newName, replace);
    }

    /// <summary>
    /// Apaga um item desta pasta. Link (junção ou simbólico): só o link some, o destino nunca é tocado. Pasta: precisa estar vazia.
    /// </summary>
    public void DeleteEntry(string name)
    {
        using var handle = OpenAny(name, NoFollowNative.Delete | NoFollowNative.FileReadAttributes | NoFollowNative.Synchronize);
        NoFollowNative.MarkForDeletion(handle);
    }

    /// <summary>
    /// Apaga a subpasta inteira, de baixo para cima, sempre pelo handle: links de dentro são apagados como links, sem
    /// entrar neles. Devolve quantos arquivos comuns foram apagados.
    /// </summary>
    public int DeleteTree(string name)
    {
        var files = 0;
        var entry = List().FirstOrDefault(item => string.Equals(item.Name, RequireName(name), StringComparison.OrdinalIgnoreCase))
            ?? throw new FileNotFoundException(name + " não existe.");
        if (entry.IsReparsePoint || !entry.IsDirectory)
        {
            DeleteEntry(entry.Name);
            return entry.IsReparsePoint ? 0 : 1;
        }
        using (var child = OpenChild(entry.Name, create: false))
            foreach (var item in child.List())
            {
                if (item.IsDirectory && !item.IsReparsePoint) files += child.DeleteTree(item.Name);
                else
                {
                    child.DeleteEntry(item.Name);
                    if (!item.IsReparsePoint) files++;
                }
            }
        DeleteEntry(entry.Name);
        return files;
    }

    private SafeFileHandle OpenAny(string name, uint access)
    {
        var handle = NoFollowNative.OpenRelative(_handle, RequireName(name), access, NoFollowNative.FileOpen, 0, FinalPath);
        try
        {
            var final = NoFollowNative.FinalPath(handle);
            if (!IsSameOrInside(final, FinalPath) || string.Equals(NoFollowNative.UnvirtualizedPackagePath(final), FinalPath, StringComparison.OrdinalIgnoreCase))
                throw new IOException($"O caminho real de {name} saiu da pasta; nada foi feito.");
            return handle;
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    /// <summary>Um único nome de item: sem barras, dois-pontos (fluxo alternativo), ".", "..", controle ou ponto/espaço no fim.</summary>
    public static string RequireName(string name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > 255 || name is "." or ".." ||
            name.IndexOfAny(new[] { '\\', '/', ':', '*', '?', '"', '<', '>', '|' }) >= 0 || name.Any(char.IsControl) ||
            name.EndsWith('.') || name.EndsWith(' '))
            throw new IOException($"Nome de item inválido: '{name}'.");
        return name;
    }

    public static bool IsSameOrInside(string candidate, string root)
    {
        // Cópia virtualizada pelo Windows (app aberto por um app de pacote/MSIX) conta como o caminho original.
        var c = Path.TrimEndingDirectorySeparator(NoFollowNative.UnvirtualizedPackagePath(candidate));
        var r = Path.TrimEndingDirectorySeparator(root);
        return string.Equals(c, r, StringComparison.OrdinalIgnoreCase) ||
               c.StartsWith(r.EndsWith(Path.DirectorySeparatorChar) ? r : r + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Nome longo de um caminho existente (8.3 expandido, sem resolver junções); o próprio caminho quando não dá.</summary>
    public static string LongPath(string path)
    {
        var buffer = new char[1024];
        var length = NoFollowNative.GetLongPathNameW(path, buffer, (uint)buffer.Length);
        return length == 0 || length >= buffer.Length ? path : new string(buffer, 0, (int)length);
    }

    /// <summary>Caminho real de uma pasta existente (seguindo o que houver no caminho), para comparar com o esperado.</summary>
    public static string FinalPathOf(string directory)
    {
        using var handle = NoFollowNative.CreateFileW(Path.GetFullPath(directory), NoFollowNative.FileReadAttributes, NoFollowNative.ShareAll,
            IntPtr.Zero, NoFollowNative.OpenExisting, NoFollowNative.FlagBackupSemantics, IntPtr.Zero);
        if (handle.IsInvalid) throw NoFollowNative.Win32Failure("A pasta " + directory + " não pôde ser aberta");
        return NoFollowNative.FinalPath(handle);
    }
}

/// <summary>Pastas conhecidas pelo próprio Windows (SHGetKnownFolderPath), nunca por variável de ambiente.</summary>
public static class KnownFolders
{
    private static readonly Guid ProfileId = new("5E6C858F-0E22-4760-9AFE-EA3317B67173");
    private static readonly Guid LocalAppDataId = new("F1B32785-6FBA-4FCF-9D55-7B8E7F157091");
    private static readonly Guid RoamingAppDataId = new("3EB685DB-65F9-4CF6-A03A-E3EF65729F3D");
    private static readonly Guid UserProfilesId = new("0762D272-C50A-4BB0-A382-697DCD729B80");

    /// <summary>Pasta do perfil (vem de HKLM\...\ProfileList, que só administrador muda).</summary>
    public static string Profile => Get(ProfileId);
    /// <summary>AppData\Local (a pessoa pode redirecionar em "User Shell Folders": por isso tudo é conferido dentro do perfil).</summary>
    public static string LocalAppData => Get(LocalAppDataId);
    public static string RoamingAppData => Get(RoamingAppDataId);
    /// <summary>C:\Users (pasta dos perfis, só administrador muda).</summary>
    public static string UserProfiles => Get(UserProfilesId);
    /// <summary>Temporários do usuário: <c>LocalAppData\Temp</c> (auditoria R1: nunca a variável TEMP).</summary>
    public static string UserTemp => Path.Combine(LocalAppData, "Temp");

    private static string Get(Guid id)
    {
        var result = SHGetKnownFolderPath(id, 0, IntPtr.Zero, out var pointer);
        try
        {
            if (result != 0 || pointer == IntPtr.Zero) throw new IOException($"O Windows não informou a pasta conhecida {id} (0x{result:X8}).");
            return Marshal.PtrToStringUni(pointer) ?? throw new IOException("Pasta conhecida vazia.");
        }
        finally { if (pointer != IntPtr.Zero) Marshal.FreeCoTaskMem(pointer); }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);
}

/// <summary>
/// Gravações do app elevado em pastas do PERFIL do usuário (configurações, relatórios, registro de erros): sempre
/// pelo handle de uma pasta aberta sem seguir redirecionamento e conferida dentro do perfil (auditoria R2). Um
/// caminho fora do perfil é recusado — nunca vira uma gravação de administrador em outro lugar.
/// </summary>
public static class SafeUserFiles
{
    /// <summary>Pasta de partida; os testes usam o perfil real (as pastas temporárias ficam dentro dele).</summary>
    public static Func<string> ProfileFolder { get; set; } = () => KnownFolders.Profile;

    public static NoFollowDirectory OpenFolder(string directory, bool create) =>
        NoFollowDirectory.OpenWithin(ProfileFolder(), Path.GetFullPath(directory), create);

    public static void WriteAllText(string path, string contents) => WriteAllBytes(path, new UTF8Encoding(false).GetBytes(contents));

    public static void WriteAllBytes(string path, byte[] bytes)
    {
        var (directory, name) = Split(path);
        using var folder = OpenFolder(directory, create: true);
        folder.WriteAtomic(name, bytes);
    }

    /// <summary>Cria um arquivo NOVO (nunca sobrescreve nada, nem um link plantado com o mesmo nome).</summary>
    public static void CreateNew(string path, byte[] bytes)
    {
        var (directory, name) = Split(path);
        using var folder = OpenFolder(directory, create: true);
        folder.CreateNew(name, bytes);
    }

    /// <summary>Cópia na mesma pasta (ex.: settings.json → settings.json.copia): lê pelo handle, grava atômico.</summary>
    public static void CopyWithinFolder(string source, string destination)
    {
        var (directory, name) = Split(source);
        var (destinationDirectory, destinationName) = Split(destination);
        if (!string.Equals(Path.TrimEndingDirectorySeparator(directory), Path.TrimEndingDirectorySeparator(destinationDirectory), StringComparison.OrdinalIgnoreCase))
            throw new IOException("A cópia precisa ficar na mesma pasta.");
        using var folder = OpenFolder(directory, create: false);
        folder.WriteAtomic(destinationName, folder.ReadAllBytes(name));
    }

    /// <summary>Renomeia na mesma pasta, pelo handle (nunca sobrescreve).</summary>
    public static void RenameWithinFolder(string source, string newName)
    {
        var (directory, name) = Split(source);
        using var folder = OpenFolder(directory, create: false);
        folder.Rename(name, NoFollowDirectory.RequireName(newName), replace: false);
    }

    private static (string Directory, string Name) Split(string path)
    {
        var full = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(full) ?? throw new IOException("Caminho inválido: " + path);
        return (directory, NoFollowDirectory.RequireName(Path.GetFileName(full)));
    }
}

internal static class NoFollowNative
{
    public const uint Synchronize = 0x00100000;
    public const uint Delete = 0x00010000;
    public const uint GenericRead = 0x80000000;
    public const uint GenericWrite = 0x40000000;
    public const uint FileListDirectory = 0x0001;
    public const uint FileTraverse = 0x0020;
    public const uint FileReadAttributes = 0x0080;
    public const uint DirectoryAccess = FileListDirectory | FileTraverse | FileReadAttributes | Synchronize;
    public const uint ShareRead = 0x1;
    public const uint ShareAll = 0x1 | 0x2 | 0x4;
    public const uint OpenExisting = 3;
    public const uint FlagOpenReparsePoint = 0x00200000;
    public const uint FlagBackupSemantics = 0x02000000;
    public const uint AttributeDirectory = 0x10;
    public const uint AttributeReparsePoint = 0x400;
    public const uint DuplicateSameAccess = 0x2;

    public const uint FileOpen = 1;
    public const uint FileCreate = 2;
    public const uint FileOpenIf = 3;
    public const uint FileDirectoryFile = 0x00000001;
    public const uint FileNonDirectoryFile = 0x00000040;
    private const uint FileSynchronousIoNonAlert = 0x00000020;
    private const uint FileOpenReparsePointOption = 0x00200000;
    private const uint ObjCaseInsensitive = 0x40;
    private const uint ObjDontReparse = 0x1000;
    private const int StatusObjectNameNotFound = unchecked((int)0xC0000034);
    private const int StatusObjectPathNotFound = unchecked((int)0xC000003A);
    private const int StatusObjectNameCollision = unchecked((int)0xC0000035);
    private const int StatusReparsePointEncountered = unchecked((int)0xC000050B);

    [StructLayout(LayoutKind.Sequential)]
    private struct UnicodeString
    {
        public ushort Length;
        public ushort MaximumLength;
        public IntPtr Buffer;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ObjectAttributes
    {
        public int Length;
        public IntPtr RootDirectory;
        public IntPtr ObjectName;
        public uint Attributes;
        public IntPtr SecurityDescriptor;
        public IntPtr SecurityQualityOfService;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoStatusBlock
    {
        public IntPtr Status;
        public IntPtr Information;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ByHandleFileInformation
    {
        public uint FileAttributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime, LastAccessTime, LastWriteTime;
        public uint VolumeSerialNumber, FileSizeHigh, FileSizeLow, NumberOfLinks, FileIndexHigh, FileIndexLow;
    }

    /// <summary>Abre <paramref name="name"/> relativo ao handle da pasta, sem seguir nenhum redirecionamento.</summary>
    public static SafeFileHandle OpenRelative(SafeFileHandle directory, string name, uint access, uint disposition, uint options, string where,
        uint share = ShareAll)
    {
        var nameBuffer = Marshal.StringToHGlobalUni(name);
        var unicode = Marshal.AllocHGlobal(Marshal.SizeOf<UnicodeString>());
        var added = false;
        try
        {
            directory.DangerousAddRef(ref added);
            Marshal.StructureToPtr(new UnicodeString
            {
                Length = (ushort)(name.Length * 2), MaximumLength = (ushort)(name.Length * 2 + 2), Buffer = nameBuffer,
            }, unicode, false);
            var attributes = new ObjectAttributes
            {
                Length = Marshal.SizeOf<ObjectAttributes>(),
                RootDirectory = directory.DangerousGetHandle(),
                ObjectName = unicode,
                Attributes = ObjCaseInsensitive | ObjDontReparse,
            };
            var status = NtCreateFile(out var handle, access | Synchronize, ref attributes, out _, IntPtr.Zero, 0, share, disposition,
                options | FileSynchronousIoNonAlert | FileOpenReparsePointOption, IntPtr.Zero, 0);
            if (status >= 0) return handle;
            if (status == StatusReparsePointEncountered)
            {
                // Pasta virtualizada pelo Windows (apps de pacote/MSIX, filtro bindflt): o OBJ_DONT_REPARSE recusa até
                // o redirecionamento do próprio sistema. Segunda tentativa sem ele, mas o item continua aberto SEM seguir
                // link (FILE_OPEN_REPARSE_POINT) e só vale se o caminho real ficou exatamente dentro da mesma pasta.
                handle.Dispose();
                attributes.Attributes = ObjCaseInsensitive;
                var retry = NtCreateFile(out handle, access | Synchronize, ref attributes, out _, IntPtr.Zero, 0, share, disposition,
                    options | FileSynchronousIoNonAlert | FileOpenReparsePointOption, IntPtr.Zero, 0);
                if (retry >= 0)
                {
                    if (StaysDirectlyInside(directory, handle, name)) return handle;
                    handle.Dispose();
                    throw new IOException(Path.Combine(where, name) + " é um redirecionamento; nada foi feito.");
                }
                status = retry;
            }
            handle.Dispose();
            var message = $"{Path.Combine(where, name)}: {new Win32Exception((int)RtlNtStatusToDosError(status)).Message}";
            throw status switch
            {
                StatusObjectNameNotFound or StatusObjectPathNotFound => new FileNotFoundException(message),
                StatusReparsePointEncountered => new IOException(Path.Combine(where, name) + " é um redirecionamento; nada foi feito."),
                StatusObjectNameCollision => new IOException(Path.Combine(where, name) + " já existe; nada foi sobrescrito."),
                _ => new IOException(message),
            };
        }
        finally
        {
            if (added) directory.DangerousRelease();
            Marshal.FreeHGlobal(unicode);
            Marshal.FreeHGlobal(nameBuffer);
        }
    }

    /// <summary>O item aberto é um filho direto da pasta (pelos caminhos reais) e não é um link.</summary>
    private static bool StaysDirectlyInside(SafeFileHandle directory, SafeFileHandle item, string name)
    {
        try
        {
            if (name.Contains('\\') || name.Contains('/') || name is "." or "..") return false;
            if (GetFileInformationByHandle(item, out var info) && (info.FileAttributes & AttributeReparsePoint) != 0) return false;
            var parent = FinalPath(directory).TrimEnd('\\');
            var child = FinalPath(item);
            var childParent = Path.GetDirectoryName(child)?.TrimEnd('\\') ?? "";
            return string.Equals(childParent, parent, StringComparison.OrdinalIgnoreCase)
                || string.Equals(UnvirtualizedPackagePath(childParent), parent, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception) { return false; }
    }

    /// <summary>
    /// App aberto por um app de pacote (MSIX, ex.: da Microsoft Store): o Windows grava a cópia em
    /// AppData\Local\Packages\&lt;pacote&gt;\LocalCache\Local|Roaming\... Devolve o caminho original; outro caminho volta igual.
    /// </summary>
    internal static string UnvirtualizedPackagePath(string path)
    {
        var m = System.Text.RegularExpressions.Regex.Match(path,
            @"^(?<root>.+\\AppData)\\Local\\Packages\\[^\\]+\\LocalCache\\(?<kind>Local|Roaming|LocalLow)(?<rest>\\.*)?$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return m.Success ? m.Groups["root"].Value + "\\" + m.Groups["kind"].Value + m.Groups["rest"].Value : path;
    }

    public static ByHandleFileInformation Information(SafeFileHandle handle)
    {
        if (!GetFileInformationByHandle(handle, out var info)) throw Win32Failure("O item não pôde ser conferido");
        return info;
    }

    public static string FinalPath(SafeFileHandle handle)
    {
        var buffer = new char[2048];
        var length = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Length, 0);
        if (length == 0 || length >= buffer.Length) throw Win32Failure("O caminho real não pôde ser lido");
        var text = new string(buffer, 0, (int)length);
        if (text.StartsWith(@"\\?\UNC\", StringComparison.Ordinal)) throw new IOException("Pasta em rede; nada foi feito.");
        return text.StartsWith(@"\\?\", StringComparison.Ordinal) ? text[4..] : text;
    }

    /// <summary>Renomeia pelo handle para <paramref name="newName"/> dentro de <paramref name="directory"/> (FileRenameInformation com RootDirectory).</summary>
    public static void Rename(SafeFileHandle file, SafeFileHandle directory, string newName, bool replace)
    {
        var nameBytes = Encoding.Unicode.GetBytes(newName);
        var size = 20 + nameBytes.Length + 2;
        var buffer = Marshal.AllocHGlobal(size);
        var added = false;
        try
        {
            directory.DangerousAddRef(ref added);
            for (var i = 0; i < size; i++) Marshal.WriteByte(buffer, i, 0);
            Marshal.WriteByte(buffer, 0, replace ? (byte)1 : (byte)0);
            Marshal.WriteIntPtr(buffer, 8, directory.DangerousGetHandle());
            Marshal.WriteInt32(buffer, 16, nameBytes.Length);
            Marshal.Copy(nameBytes, 0, buffer + 20, nameBytes.Length);
            var status = NtSetInformationFile(file, out _, buffer, (uint)size, 10 /* FileRenameInformation */);
            if (status < 0)
                throw new IOException($"Não foi possível renomear para {newName}: {new Win32Exception((int)RtlNtStatusToDosError(status)).Message}");
        }
        finally
        {
            if (added) directory.DangerousRelease();
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>Apaga o objeto do handle (POSIX: o nome some na hora; ignora somente-leitura).</summary>
    public static void MarkForDeletion(SafeFileHandle handle)
    {
        var flags = 0x1 | 0x2 | 0x10; // DELETE | POSIX_SEMANTICS | IGNORE_READONLY_ATTRIBUTE
        if (SetFileInformationByHandle(handle, 21 /* FileDispositionInfoEx */, ref flags, sizeof(int))) return;
        var dispose = 1;
        if (!SetFileInformationByHandle(handle, 4 /* FileDispositionInfo */, ref dispose, sizeof(int)))
            throw Win32Failure("O Windows não apagou o item");
    }

    public static IReadOnlyList<NoFollowEntry> List(SafeFileHandle directory)
    {
        var entries = new List<NoFollowEntry>();
        var buffer = Marshal.AllocHGlobal(64 * 1024);
        try
        {
            var infoClass = 15; // FileFullDirectoryRestartInfo
            while (true)
            {
                if (!GetFileInformationByHandleEx(directory, infoClass, buffer, 64 * 1024))
                {
                    var error = Marshal.GetLastWin32Error();
                    if (error == 18 /* ERROR_NO_MORE_FILES */) break;
                    throw new IOException("A pasta não pôde ser lida: " + new Win32Exception(error).Message);
                }
                infoClass = 14; // FileFullDirectoryInfo
                var offset = 0;
                while (true)
                {
                    var entry = buffer + offset;
                    var next = Marshal.ReadInt32(entry, 0);
                    var lastWrite = Marshal.ReadInt64(entry, 24);
                    var length = Marshal.ReadInt64(entry, 40);
                    var attributes = (uint)Marshal.ReadInt32(entry, 56);
                    var nameLength = Marshal.ReadInt32(entry, 60);
                    var name = Marshal.PtrToStringUni(entry + 68, nameLength / 2);
                    if (name is not ("." or ".."))
                        entries.Add(new NoFollowEntry(name, (attributes & AttributeDirectory) != 0, (attributes & AttributeReparsePoint) != 0,
                            length, DateTime.FromFileTimeUtc(lastWrite)));
                    if (next == 0) break;
                    offset += next;
                }
            }
        }
        finally { Marshal.FreeHGlobal(buffer); }
        return entries;
    }

    public static IOException Win32Failure(string what) =>
        new(what + ": " + new Win32Exception(Marshal.GetLastWin32Error()).Message);

    [DllImport("ntdll.dll")]
    private static extern int NtCreateFile(out SafeFileHandle handle, uint access, ref ObjectAttributes attributes, out IoStatusBlock status,
        IntPtr allocationSize, uint fileAttributes, uint share, uint disposition, uint options, IntPtr eaBuffer, uint eaLength);

    [DllImport("ntdll.dll")]
    private static extern int NtSetInformationFile(SafeFileHandle handle, out IoStatusBlock status, IntPtr information, uint length, int informationClass);

    [DllImport("ntdll.dll")]
    private static extern uint RtlNtStatusToDosError(int status);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out ByHandleFileInformation information);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int informationClass, IntPtr buffer, uint size);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, [Out] char[] path, uint length, uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern uint GetLongPathNameW(string shortPath, [Out] char[] longPath, uint length);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle file, int informationClass, ref int information, int size);

    [DllImport("kernel32.dll")]
    public static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool DuplicateHandle(IntPtr sourceProcess, SafeFileHandle source, IntPtr targetProcess, out SafeFileHandle target,
        uint access, bool inherit, uint options);
}
