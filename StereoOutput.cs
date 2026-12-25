using System.Runtime.InteropServices;

namespace ResetExplode;

// WASAPI compartilhado. Solicita RAW só para o fluxo de teste, sem alterar volume, driver ou efeitos globais.
internal static class StereoOutput
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class Devices { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevices
    {
        void EnumAudioEndpoints();
        void GetDefaultAudioEndpoint(int flow, int role, out IDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevice
    {
        void Activate(ref Guid iid, int context, IntPtr args, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Properties { public int Size, Offload, Category, Options; }

    [ComImport, Guid("726778CD-F60A-4eda-82DE-E47610CD78AA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IClient2
    {
        void Initialize(int mode, uint flags, long duration, long period, ref AudioTest.WaveFormat format, IntPtr session);
        void GetBufferSize(out uint frames);
        void GetStreamLatency();
        void GetCurrentPadding(out uint frames);
        void IsFormatSupported();
        void GetMixFormat();
        void GetDevicePeriod();
        void Start();
        void Stop();
        void Reset();
        void SetEventHandle();
        void GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
        void IsOffloadCapable();
        void SetClientProperties(ref Properties properties);
    }

    [ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IRender
    {
        void GetBuffer(uint frames, out IntPtr buffer);
        void ReleaseBuffer(uint frames, uint flags);
    }

    public static bool TryRaw(short[] pcm, CancellationToken ct)
    {
        IDevices? devices = null;
        IDevice? device = null;
        IClient2? client = null;
        IRender? render = null;
        bool started = false;
        try
        {
            devices = (IDevices)new Devices();
            devices.GetDefaultAudioEndpoint(0, 1, out device);
            var iid = typeof(IClient2).GUID;
            device.Activate(ref iid, 23, IntPtr.Zero, out var instance);
            client = (IClient2)instance;
            var props = new Properties { Size = Marshal.SizeOf<Properties>(), Options = 1 };
            client.SetClientProperties(ref props);
            var format = AudioTest.WaveFormat.Pcm16(2);
            client.Initialize(0, 0x80000000, 600000, 0, ref format, IntPtr.Zero);
            client.GetBufferSize(out var capacity);
            iid = typeof(IRender).GUID;
            client.GetService(ref iid, out var service);
            render = (IRender)service;
            int cursor = 0;
            long deadline = Environment.TickCount64 + 3000 + pcm.Length * 500L / AudioTest.Rate;
            while (!ct.IsCancellationRequested)
            {
                if (Environment.TickCount64 > deadline) throw new TimeoutException("A saída de áudio parou de responder.");
                client.GetCurrentPadding(out var queued);
                if (cursor == pcm.Length && queued == 0) break;
                uint count = Math.Min(capacity - queued, (uint)(pcm.Length - cursor) / 2);
                if (count > 0)
                {
                    render.GetBuffer(count, out var dst);
                    int samples = checked((int)count * 2);
                    Marshal.Copy(pcm, cursor, dst, samples);
                    render.ReleaseBuffer(count, 0);
                    cursor += samples;
                    if (!started) { client.Start(); started = true; }
                }
                Thread.Sleep(5);
            }
            return true;
        }
        catch (Exception ex) when (!started && ex is COMException or InvalidCastException or ArgumentException or NotSupportedException)
        {
            return false;
        }
        finally
        {
            if (started) { try { client!.Stop(); client.Reset(); } catch (COMException) { } }
            foreach (object? item in new object?[] { render, client, device, devices })
                if (item != null && Marshal.IsComObject(item)) Marshal.ReleaseComObject(item);
        }
    }
}
