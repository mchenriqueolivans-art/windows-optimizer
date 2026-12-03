using System.Management;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace ResetExplode;

/// <summary>
/// Lê do Windows o modelo do PC, as telas (EDID + modo em uso) e os teclados/mouses. Só leitura, sem administrador.
/// Cada parte falha sozinha (fica de fora do relatório). O único número de série que sai daqui é o da etiqueta do PC
/// (o dono pediu em destaque, para achar peças); série da tela e ids de instância dos aparelhos nunca.
/// </summary>
public static class PeripheralsCollector
{
    public static PeripheralsReading Read()
    {
        var pc = Try(ReadPc);
        var screens = Try(ReadScreens) ?? new List<ScreenReading>();
        var inputs = Try(() => ReadInputs(pc?.Laptop == true)) ?? new List<InputDeviceReading>();
        return new PeripheralsReading(pc, screens, inputs, Try(ReadLayout));
    }

    private static T? Try<T>(Func<T?> f) where T : class
    {
        try { return f(); } catch (Exception) { return null; }
    }

    // ---------------- Modelo do PC ----------------

    private static PcModelReading ReadPc()
    {
        string? maker = null, model = null, version = null;
        bool laptop = false;
        using (var s = new ManagementObjectSearcher("SELECT Manufacturer, Model, PCSystemType FROM Win32_ComputerSystem"))
            foreach (ManagementObject o in s.Get())
                using (o)
                {
                    maker = o["Manufacturer"]?.ToString();
                    model = o["Model"]?.ToString();
                    laptop = Convert.ToInt32(o["PCSystemType"] ?? 0) == 2;
                }
        try
        {
            // Lenovo guarda o nome comercial aqui (o Model é o código da máquina, ex.: 20W0...).
            using var s = new ManagementObjectSearcher("SELECT Version FROM Win32_ComputerSystemProduct");
            foreach (ManagementObject o in s.Get()) using (o) version = o["Version"]?.ToString();
        }
        catch (Exception) { }
        if (!laptop)
            try
            {
                using var s = new ManagementObjectSearcher("SELECT DeviceID FROM Win32_Battery");
                foreach (ManagementObject o in s.Get()) using (o) { laptop = true; break; }
            }
            catch (Exception) { }
        // Número da etiqueta (Service Tag na Dell): fica no BIOS; algumas marcas só preenchem o do produto.
        string? serial = null;
        try
        {
            using var s = new ManagementObjectSearcher("SELECT SerialNumber FROM Win32_BIOS");
            foreach (ManagementObject o in s.Get()) using (o) serial ??= Peripherals.RealSerial(o["SerialNumber"]?.ToString());
        }
        catch (Exception) { }
        if (serial is null)
            try
            {
                using var s = new ManagementObjectSearcher("SELECT IdentifyingNumber FROM Win32_ComputerSystemProduct");
                foreach (ManagementObject o in s.Get()) using (o) serial ??= Peripherals.RealSerial(o["IdentifyingNumber"]?.ToString());
            }
            catch (Exception) { }
        return new PcModelReading(maker, model, version, laptop, serial);
    }

    // ---------------- Telas ----------------

    private sealed record Mode(int Width, int Height, int Hz, int MaxHz, bool Primary);

    private static List<ScreenReading> ReadScreens()
    {
        var modes = ReadModes();
        var wmi = new Dictionary<string, (string? Name, string? Maker, int Year)>(StringComparer.OrdinalIgnoreCase);
        var conn = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var s = new ManagementObjectSearcher(@"root\wmi", "SELECT InstanceName, Active, UserFriendlyName, ManufacturerName, YearOfManufacture FROM WmiMonitorID");
            foreach (ManagementObject o in s.Get())
                using (o)
                {
                    if (o["Active"] is false) continue;
                    var id = Instance(o["InstanceName"]?.ToString());
                    if (id is null) continue;
                    wmi[id] = (Chars(o["UserFriendlyName"]), Chars(o["ManufacturerName"]), Convert.ToInt32(o["YearOfManufacture"] ?? 0));
                }
            using var c = new ManagementObjectSearcher(@"root\wmi", "SELECT InstanceName, VideoOutputTechnology FROM WmiMonitorConnectionParams");
            foreach (ManagementObject o in c.Get())
                using (o)
                    if (Instance(o["InstanceName"]?.ToString()) is { } id && o["VideoOutputTechnology"] is { } t)
                        conn[id] = Convert.ToUInt32(t);
        }
        catch (Exception) { }

        var ids = wmi.Keys.Union(modes.Keys, StringComparer.OrdinalIgnoreCase).ToList();
        var list = new List<ScreenReading>();
        foreach (var id in ids)
        {
            EdidInfo? edid = null;
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Enum\{id}\Device Parameters");
                edid = Peripherals.ParseEdid(key?.GetValue("EDID") as byte[]);
            }
            catch (Exception) { }
            wmi.TryGetValue(id, out var w);
            modes.TryGetValue(id, out var m);
            list.Add(new ScreenReading(edid, w.Name, w.Maker, w.Year, conn.TryGetValue(id, out var t) ? t : null,
                m?.Width ?? 0, m?.Height ?? 0, m?.Hz ?? 0, m?.MaxHz ?? 0, m?.Primary ?? false));
        }
        return list;
    }

    /// <summary>"DISPLAY\BOE0ACC\4&amp;3b88f39d&amp;3&amp;UID8388688_0" → sem o "_0" (é a chave do registro).</summary>
    private static string? Instance(string? wmiInstance)
    {
        if (string.IsNullOrWhiteSpace(wmiInstance)) return null;
        var s = wmiInstance.Trim();
        int u = s.LastIndexOf('_');
        return u > 0 && s[(u + 1)..].All(char.IsDigit) ? s[..u] : s;
    }

    private static string? Chars(object? v)
    {
        if (v is not ushort[] a) return null;
        var s = new string(a.TakeWhile(c => c != 0).Select(c => (char)c).ToArray()).Trim();
        return s.Length == 0 ? null : s;
    }

    /// <summary>Modo em uso e o maior Hz na mesma resolução, por tela (chave = instância do monitor no registro).</summary>
    private static Dictionary<string, Mode> ReadModes()
    {
        var result = new Dictionary<string, Mode>(StringComparer.OrdinalIgnoreCase);
        for (uint i = 0; i < 16; i++)
        {
            var adapter = new DisplayDevice { cb = Marshal.SizeOf<DisplayDevice>() };
            if (!EnumDisplayDevices(null, i, ref adapter, 0)) break;
            if ((adapter.StateFlags & 1) == 0) continue; // não ligada à área de trabalho
            var cur = new DevMode { Size = (short)Marshal.SizeOf<DevMode>() };
            if (!EnumDisplaySettings(adapter.DeviceName, -1, ref cur)) continue;
            int max = 0;
            var mode = new DevMode { Size = (short)Marshal.SizeOf<DevMode>() };
            for (int k = 0; k < 3000 && EnumDisplaySettings(adapter.DeviceName, k, ref mode); k++)
                if (mode.PelsWidth == cur.PelsWidth && mode.PelsHeight == cur.PelsHeight && mode.DisplayFrequency > max) max = mode.DisplayFrequency;
            bool primary = (adapter.StateFlags & 4) != 0;
            for (uint j = 0; j < 4; j++)
            {
                var mon = new DisplayDevice { cb = Marshal.SizeOf<DisplayDevice>() };
                if (!EnumDisplayDevices(adapter.DeviceName, j, ref mon, 1 /* EDD_GET_DEVICE_INTERFACE_NAME */)) break;
                // \\?\DISPLAY#BOE0ACC#4&3b88f39d&3&UID8388688#{e6f07b5f-...} → DISPLAY\BOE0ACC\4&3b88f39d&3&UID8388688
                var parts = (mon.DeviceID ?? "").Replace(@"\\?\", "").Split('#');
                if (parts.Length < 3) continue;
                result[$@"{parts[0]}\{parts[1]}\{parts[2]}"] = new Mode(cur.PelsWidth, cur.PelsHeight, cur.DisplayFrequency, max, primary);
            }
        }
        return result;
    }

    // ---------------- Teclado e mouse ----------------

    private static readonly Regex UsbIds = new(@"VID_([0-9A-F]{4})&PID_([0-9A-F]{4})", RegexOptions.IgnoreCase);
    private static readonly Regex BtIds = new(@"VID&[0-9A-F]{4}([0-9A-F]{4})_PID&([0-9A-F]{4})", RegexOptions.IgnoreCase);

    private sealed class Acc { public string Name = ""; public bool Kb, Mouse; public InputBus Bus; public string? Code; }

    private static List<InputDeviceReading> ReadInputs(bool laptop)
    {
        var groups = new Dictionary<string, Acc>(StringComparer.OrdinalIgnoreCase);
        using var s = new ManagementObjectSearcher("SELECT DeviceID, PNPClass, Present FROM Win32_PnPEntity WHERE PNPClass = 'Keyboard' OR PNPClass = 'Mouse'");
        foreach (ManagementObject o in s.Get())
            using (o)
            {
                if (o["Present"] is false) continue;
                var id = o["DeviceID"]?.ToString() ?? "";
                bool kb = string.Equals(o["PNPClass"]?.ToString(), "Keyboard", StringComparison.OrdinalIgnoreCase);
                if (id.Length == 0 || id.Contains("CONVERTEDDEVICE", StringComparison.OrdinalIgnoreCase)
                    || Regex.IsMatch(id, @"^(ROOT|SWD|TERMINPUT|VMBUS|RDP)", RegexOptions.IgnoreCase)) continue;

                // Sobe pela árvore de dispositivos até o aparelho de verdade (o USB "raiz" ou o Bluetooth).
                string key, name = "";
                InputBus bus;
                string? code = null;
                var chain = Ancestors(id);
                var usbRoot = chain.FirstOrDefault(a => a.Id.StartsWith(@"USB\VID_", StringComparison.OrdinalIgnoreCase)
                                                        && !a.Id.Contains("&MI_", StringComparison.OrdinalIgnoreCase));
                var bt = chain.FirstOrDefault(a => a.Id.StartsWith("BTH", StringComparison.OrdinalIgnoreCase));
                if (usbRoot.Id is not null)
                {
                    bus = InputBus.Usb;
                    var m = UsbIds.Match(usbRoot.Id);
                    code = m.Success ? $"{m.Groups[1].Value.ToUpperInvariant()}:{m.Groups[2].Value.ToUpperInvariant()}" : null;
                    key = "usb:" + usbRoot.Id;
                    name = DeviceName(usbRoot.Inst);
                }
                else if (bt.Id is not null || id.Contains("{00001124", StringComparison.OrdinalIgnoreCase) || id.Contains("{00001812", StringComparison.OrdinalIgnoreCase))
                {
                    bus = InputBus.Bluetooth;
                    var m = BtIds.Match(id);
                    code = m.Success ? $"{m.Groups[1].Value.ToUpperInvariant()}:{m.Groups[2].Value.ToUpperInvariant()}" : null;
                    // O nome dado pelo aparelho fica num dos pais (o primeiro que não for genérico).
                    name = chain.Select(a => DeviceName(a.Inst)).FirstOrDefault(n => !Peripherals.IsGenericName(n) && !IsBtService(n)) ?? "";
                    key = "bt:" + (code ?? name);
                }
                else
                {
                    bool acpiKeyboard = id.StartsWith("ACPI\\", StringComparison.OrdinalIgnoreCase);
                    bus = laptop || !acpiKeyboard ? InputBus.BuiltIn : InputBus.Ps2;
                    key = (bus == InputBus.BuiltIn ? "in:" : "ps2:") + (kb ? "kb" : "mouse");
                }
                if (!groups.TryGetValue(key, out var acc)) groups[key] = acc = new Acc { Bus = bus, Code = code };
                if (acc.Name.Length == 0 || Peripherals.IsGenericName(acc.Name)) acc.Name = name;
                acc.Kb |= kb;
                acc.Mouse |= !kb;
            }
        return groups.Values.Select(a => new InputDeviceReading(
            Peripherals.IsGenericName(a.Name) ? (a.Bus == InputBus.Bluetooth ? "Aparelho Bluetooth" : "Aparelho USB sem nome") : a.Name.Trim(),
            a.Kb, a.Mouse, a.Bus, a.Code)).ToList();
    }

    private static bool IsBtService(string n) =>
        Regex.IsMatch(n, @"bluetooth|servi[cç]o|service|gatt|enumerador|enumerator", RegexOptions.IgnoreCase);

    /// <summary>O próprio dispositivo e os pais (até 6 níveis).</summary>
    private static List<(string Id, uint Inst)> Ancestors(string id)
    {
        var list = new List<(string, uint)>();
        if (CM_Locate_DevNodeW(out uint inst, id, 0) != 0) return list;
        for (int i = 0; i < 7; i++)
        {
            var buf = new char[400];
            if (CM_Get_Device_IDW(inst, buf, buf.Length, 0) != 0) break;
            list.Add((new string(buf).TrimEnd('\0'), inst));
            if (CM_Get_Parent(out uint parent, inst, 0) != 0) break;
            inst = parent;
        }
        return list;
    }

    private static readonly DevPropKey BusReportedDesc = new(new Guid("540b947e-8b40-45bc-a8a2-6a0b894cbda2"), 4);
    private static readonly DevPropKey FriendlyName = new(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 14);
    private static readonly DevPropKey DeviceDesc = new(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 2);

    /// <summary>O nome que o próprio aparelho informa ("Gaming KB"); senão o nome amigável; senão a descrição do Windows.</summary>
    private static string DeviceName(uint inst)
    {
        foreach (var key in new[] { BusReportedDesc, FriendlyName, DeviceDesc })
            if (StringProperty(inst, key) is { Length: > 0 } s && !Peripherals.IsGenericName(s)) return s.Trim();
        return StringProperty(inst, DeviceDesc)?.Trim() ?? "";
    }

    private static string? StringProperty(uint inst, DevPropKey key)
    {
        uint size = 0;
        var k = key;
        CM_Get_DevNode_PropertyW(inst, ref k, out _, null, ref size, 0);
        if (size == 0 || size > 4096) return null;
        var buf = new byte[size];
        if (CM_Get_DevNode_PropertyW(inst, ref k, out uint type, buf, ref size, 0) != 0 || type != 0x12 /* DEVPROP_TYPE_STRING */) return null;
        var s = System.Text.Encoding.Unicode.GetString(buf).TrimEnd('\0').Trim();
        return s.Length == 0 ? null : s;
    }

    // ---------------- Layout do teclado ----------------

    /// <summary>"Português (Brasil ABNT)": o nome do layout ativo como o Windows mostra.</summary>
    private static string? ReadLayout()
    {
        var sb = new System.Text.StringBuilder(16);
        if (!GetKeyboardLayoutName(sb)) return null;
        var klid = sb.ToString();
        using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Control\Keyboard Layouts\{klid}");
        if (key is null) return null;
        if (key.GetValue("Layout Display Name") is string res && res.StartsWith('@'))
        {
            var outBuf = new System.Text.StringBuilder(256);
            if (SHLoadIndirectString(res, outBuf, outBuf.Capacity, IntPtr.Zero) == 0 && outBuf.Length > 0) return outBuf.ToString();
        }
        return key.GetValue("Layout Text") as string;
    }

    // ---------------- Windows ----------------

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct DevPropKey
    {
        public readonly Guid Fmtid;
        public readonly uint Pid;
        public DevPropKey(Guid fmtid, uint pid) { Fmtid = fmtid; Pid = pid; }
    }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Locate_DevNodeW(out uint devInst, string deviceId, uint flags);

    [DllImport("cfgmgr32.dll")]
    private static extern int CM_Get_Parent(out uint parent, uint devInst, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Get_Device_IDW(uint devInst, [Out] char[] buffer, int length, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Get_DevNode_PropertyW(uint devInst, ref DevPropKey key, out uint type, byte[]? buffer, ref uint size, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetKeyboardLayoutName(System.Text.StringBuilder name);

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int SHLoadIndirectString(string source, System.Text.StringBuilder outBuf, int outBufSize, IntPtr reserved);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public int StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        public short SpecVersion, DriverVersion, Size, DriverExtra;
        public int Fields, PositionX, PositionY, DisplayOrientation, DisplayFixedOutput;
        public short Color, Duplex, YResolution, TTOption, Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string FormName;
        public short LogPixels;
        public int BitsPerPel, PelsWidth, PelsHeight, DisplayFlags, DisplayFrequency;
        public int ICMMethod, ICMIntent, MediaType, DitherType, Reserved1, Reserved2, PanningWidth, PanningHeight;
    }

    [DllImport("user32.dll", EntryPoint = "EnumDisplayDevicesW", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplayDevices(string? device, uint devNum, ref DisplayDevice displayDevice, uint flags);

    [DllImport("user32.dll", EntryPoint = "EnumDisplaySettingsW", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(string deviceName, int modeNum, ref DevMode devMode);
}
