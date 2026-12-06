using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ResetExplode;

/// <summary>
/// Ícone do executável de um jogo em 48 px (a lista de ícones grande do Windows), com 32 px de reserva.
/// Só lê o arquivo; guarda na memória para a biblioteca e o painel não lerem de novo.
/// </summary>
public static class GameIcons
{
    private static readonly Dictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static ImageSource? Read(string? exe)
    {
        if (string.IsNullOrWhiteSpace(exe)) return null;
        lock (Cache)
            if (Cache.TryGetValue(exe, out var cached)) return cached;
        ImageSource? image = null;
        try
        {
            if (File.Exists(exe)) image = ReadLarge(exe) ?? ReadSmall(exe);
        }
        catch (Exception) { image = null; }
        lock (Cache) Cache[exe] = image;
        return image;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileInfo
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string path, uint attributes, ref ShFileInfo info, uint size, uint flags);

    [DllImport("shell32.dll", EntryPoint = "#727")]
    private static extern int SHGetImageList(int list, ref Guid riid, out IImageList images);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);

    [ComImport, Guid("46EB5926-582E-4017-9FDF-E8998DAA0950"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IImageList
    {
        [PreserveSig] int Add(IntPtr image, IntPtr mask, ref int index);
        [PreserveSig] int ReplaceIcon(int i, IntPtr icon, ref int index);
        [PreserveSig] int SetOverlayImage(int image, int overlay);
        [PreserveSig] int Replace(int i, IntPtr image, IntPtr mask);
        [PreserveSig] int AddMasked(IntPtr image, int mask, ref int index);
        [PreserveSig] int Draw(IntPtr parameters);
        [PreserveSig] int Remove(int i);
        [PreserveSig] int GetIcon(int i, int flags, ref IntPtr icon);
    }

    private const uint SysIconIndex = 0x4000, IconFlag = 0x100, LargeIcon = 0x0;
    private const int ExtraLarge = 0x2, Transparent = 0x1;

    private static ImageSource? ReadLarge(string path)
    {
        var info = new ShFileInfo();
        if (SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<ShFileInfo>(), SysIconIndex) == IntPtr.Zero) return null;
        var iid = typeof(IImageList).GUID;
        if (SHGetImageList(ExtraLarge, ref iid, out var list) != 0 || list is null) return null;
        var icon = IntPtr.Zero;
        try
        {
            if (list.GetIcon(info.iIcon, Transparent, ref icon) != 0 || icon == IntPtr.Zero) return null;
            return ToImage(icon);
        }
        finally
        {
            if (icon != IntPtr.Zero) DestroyIcon(icon);
            Marshal.ReleaseComObject(list);
        }
    }

    private static ImageSource? ReadSmall(string path)
    {
        var info = new ShFileInfo();
        try
        {
            if (SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<ShFileInfo>(), IconFlag | LargeIcon) == IntPtr.Zero || info.hIcon == IntPtr.Zero)
                return null;
            return ToImage(info.hIcon);
        }
        finally
        {
            if (info.hIcon != IntPtr.Zero) DestroyIcon(info.hIcon);
        }
    }

    private static ImageSource ToImage(IntPtr icon)
    {
        var image = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        image.Freeze();
        return image;
    }
}
