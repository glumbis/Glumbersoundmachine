// GlumberLordSoundCombine - raw WASAPI interop (no NuGet, no drivers, just Windows)
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace GlumberLord
{
    public enum EDataFlow { Render = 0, Capture = 1, All = 2 }
    public enum ERole { Console = 0, Multimedia = 1, Communications = 2 }

    [StructLayout(LayoutKind.Sequential)]
    public struct PropertyKey
    {
        public Guid fmtid;
        public int pid;
        public PropertyKey(Guid f, int p) { fmtid = f; pid = p; }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PropVariant
    {
        public ushort vt;
        public ushort r1, r2, r3;
        public IntPtr p;
        public IntPtr p2;
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    class MMDeviceEnumeratorComObject { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(EDataFlow dataFlow, int stateMask, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(EDataFlow dataFlow, ERole role, out IMMDevice endpoint);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr client);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr client);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int Item(int index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
        [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore props);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out int state);
    }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetAt(int index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
        [PreserveSig] int SetValue(ref PropertyKey key, ref PropVariant value);
        [PreserveSig] int Commit();
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioClient
    {
        [PreserveSig] int Initialize(int shareMode, int streamFlags, long bufferDuration, long periodicity, IntPtr format, IntPtr sessionGuid);
        [PreserveSig] int GetBufferSize(out uint frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint frames);
        [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closest);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr handle);
        [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong devicePosition, out ulong qpcPosition);
        [PreserveSig] int ReleaseBuffer(uint frames);
        [PreserveSig] int GetNextPacketSize(out uint frames);
    }

    [ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioRenderClient
    {
        [PreserveSig] int GetBuffer(uint frames, out IntPtr data);
        [PreserveSig] int ReleaseBuffer(uint frames, uint flags);
    }

    public class AudioDeviceInfo
    {
        public string Id;
        public string Name;
        public EDataFlow Flow;
        public override string ToString() { return Name; }
    }

    /// <summary>Describes a WAVEFORMATEX(TENSIBLE) in a way the mixer can use.</summary>
    public class SampleFormat
    {
        public int Channels;
        public int SampleRate;
        public int BlockAlign;
        public int BytesPerSample;
        public bool IsFloat;

        public static SampleFormat FromPointer(IntPtr p)
        {
            var f = new SampleFormat();
            int tag = (ushort)Marshal.ReadInt16(p, 0);
            f.Channels = Marshal.ReadInt16(p, 2);
            f.SampleRate = Marshal.ReadInt32(p, 4);
            f.BlockAlign = Marshal.ReadInt16(p, 12);
            int bits = Marshal.ReadInt16(p, 14);
            f.BytesPerSample = f.Channels > 0 ? f.BlockAlign / f.Channels : bits / 8;
            if (tag == 0xFFFE) // WAVE_FORMAT_EXTENSIBLE: SubFormat.Data1 at offset 24
                tag = Marshal.ReadInt32(p, 24);
            f.IsFloat = tag == 3;
            if (!f.IsFloat && tag != 1)
                throw new NotSupportedException("Unsupported sample format tag " + tag);
            return f;
        }

        public override string ToString()
        {
            return SampleRate + " Hz, " + Channels + " ch, " + (IsFloat ? "float" : (BytesPerSample * 8) + "-bit");
        }
    }

    public static class Wasapi
    {
        public const int ShareModeShared = 0;
        public const int StreamFlagsLoopback = 0x00020000;
        public const int DeviceStateActive = 1;
        public const int ClsCtxAll = 23;
        public const uint BufferFlagsSilent = 2;

        public static readonly Guid IID_IAudioClient = new Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");
        public static readonly Guid IID_IAudioCaptureClient = new Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317");
        public static readonly Guid IID_IAudioRenderClient = new Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2");
        static readonly PropertyKey PKEY_Device_FriendlyName =
            new PropertyKey(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 14);

        [DllImport("ole32.dll")] static extern int PropVariantClear(ref PropVariant pv);
        [DllImport("ole32.dll")] public static extern void CoTaskMemFree(IntPtr p);

        public static void Check(int hr, string what)
        {
            if (hr < 0)
                throw new InvalidOperationException(what + " failed (HRESULT 0x" + hr.ToString("X8") + ")");
        }

        static IMMDeviceEnumerator NewEnumerator()
        {
            return (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
        }

        public static List<AudioDeviceInfo> ListDevices(EDataFlow flow)
        {
            var list = new List<AudioDeviceInfo>();
            var en = NewEnumerator();
            IMMDeviceCollection col;
            Check(en.EnumAudioEndpoints(flow, DeviceStateActive, out col), "EnumAudioEndpoints");
            int n;
            col.GetCount(out n);
            for (int i = 0; i < n; i++)
            {
                IMMDevice dev;
                if (col.Item(i, out dev) < 0) continue;
                string id;
                dev.GetId(out id);
                list.Add(new AudioDeviceInfo { Id = id, Name = FriendlyName(dev), Flow = flow });
                Marshal.ReleaseComObject(dev);
            }
            Marshal.ReleaseComObject(col);
            Marshal.ReleaseComObject(en);
            return list;
        }

        public static string DefaultDeviceId(EDataFlow flow, ERole role)
        {
            try
            {
                var en = NewEnumerator();
                IMMDevice dev;
                if (en.GetDefaultAudioEndpoint(flow, role, out dev) < 0) return null;
                string id;
                dev.GetId(out id);
                Marshal.ReleaseComObject(dev);
                Marshal.ReleaseComObject(en);
                return id;
            }
            catch { return null; }
        }

        static string FriendlyName(IMMDevice dev)
        {
            IPropertyStore store;
            if (dev.OpenPropertyStore(0, out store) < 0) return "(unknown device)";
            var key = PKEY_Device_FriendlyName;
            PropVariant pv;
            string name = "(unknown device)";
            if (store.GetValue(ref key, out pv) >= 0)
            {
                if (pv.vt == 31 && pv.p != IntPtr.Zero) name = Marshal.PtrToStringUni(pv.p);
                PropVariantClear(ref pv);
            }
            Marshal.ReleaseComObject(store);
            return name;
        }

        /// <summary>Mix format of a device as text, for the diagnostics log.</summary>
        public static string DescribeFormat(string deviceId)
        {
            IAudioClient c = null;
            try
            {
                c = ActivateClient(deviceId);
                IntPtr pf;
                if (c.GetMixFormat(out pf) < 0) return "no mix format";
                try
                {
                    int tag = (ushort)Marshal.ReadInt16(pf, 0);
                    string fmt;
                    try { fmt = SampleFormat.FromPointer(pf).ToString(); } catch (Exception ex) { fmt = ex.Message; }
                    return fmt + ", tag 0x" + tag.ToString("X") + ", block " + Marshal.ReadInt16(pf, 12);
                }
                finally { CoTaskMemFree(pf); }
            }
            catch (Exception ex) { return "error: " + ex.Message; }
            finally { if (c != null) try { Marshal.ReleaseComObject(c); } catch { } }
        }

        internal static IAudioClient ActivateClient(string deviceId)
        {
            return (IAudioClient)ActivateOn(deviceId, IID_IAudioClient);
        }

        internal static object ActivateOn(string deviceId, Guid iid)
        {
            var en = NewEnumerator();
            IMMDevice dev;
            Check(en.GetDevice(deviceId, out dev), "GetDevice");
            object o;
            Check(dev.Activate(ref iid, ClsCtxAll, IntPtr.Zero, out o), "Activate");
            Marshal.ReleaseComObject(dev);
            Marshal.ReleaseComObject(en);
            return o;
        }
    }
}
