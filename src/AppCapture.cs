// GlumberLordSoundCombine - capture ONE app's sound (e.g. Spotify) with Windows'
// process-loopback API (Windows 10 build 20348+ / Windows 11). The app keeps playing
// to your headset as normal; we just get a private copy of its audio.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace GlumberLord
{
    [ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IActivateAudioInterfaceCompletionHandler
    {
        [PreserveSig] int ActivateCompleted(IActivateAudioInterfaceAsyncOperation op);
    }

    [ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IActivateAudioInterfaceAsyncOperation
    {
        [PreserveSig] int GetActivateResult(out int hr, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
    }

    [ComImport, Guid("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IAgileObject { }

    [ClassInterface(ClassInterfaceType.None), ComVisible(true)]
    public class ActivationHandler : IActivateAudioInterfaceCompletionHandler, IAgileObject
    {
        public readonly ManualResetEvent Done = new ManualResetEvent(false);
        public int ActivateCompleted(IActivateAudioInterfaceAsyncOperation op) { Done.Set(); return 0; }
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionManager2
    {
        [PreserveSig] int GetAudioSessionControl(IntPtr a, int b, out IntPtr c);
        [PreserveSig] int GetSimpleAudioVolume(IntPtr a, int b, out IntPtr c);
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator e);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetSession(int index, out IAudioSessionControl2 session);
    }

    [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionControl2
    {
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName(out IntPtr name);
        [PreserveSig] int SetDisplayName(IntPtr a, IntPtr b);
        [PreserveSig] int GetIconPath(out IntPtr path);
        [PreserveSig] int SetIconPath(IntPtr a, IntPtr b);
        [PreserveSig] int GetGroupingParam(out Guid g);
        [PreserveSig] int SetGroupingParam(IntPtr a, IntPtr b);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr a);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr a);
        [PreserveSig] int GetSessionIdentifier(out IntPtr id);
        [PreserveSig] int GetSessionInstanceIdentifier(out IntPtr id);
        [PreserveSig] int GetProcessId(out uint pid);
        [PreserveSig] int IsSystemSoundsSession();
    }

    public static class AppCapture
    {
        const string ProcessLoopbackPath = "VAD\\Process_Loopback";
        public const int StreamFlagsEventCallback = 0x00040000;

        [DllImport("Mmdevapi.dll", ExactSpelling = true)]
        static extern int ActivateAudioInterfaceAsync([MarshalAs(UnmanagedType.LPWStr)] string path, ref Guid riid,
            IntPtr activationParams, IActivateAudioInterfaceCompletionHandler handler, out IActivateAudioInterfaceAsyncOperation op);

        [DllImport("kernel32.dll")] static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32FirstW(IntPtr snap, ref ProcessEntry e);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32NextW(IntPtr snap, ref ProcessEntry e);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct ProcessEntry
        {
            public uint dwSize, cntUsage, th32ProcessID;
            public IntPtr th32DefaultHeapID;
            public uint th32ModuleID, cntThreads, th32ParentProcessID;
            public int pcPriClassBase;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
        }

        static readonly Guid IID_IAudioSessionManager2 = new Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F");

        /// <summary>Per-app capture needs Windows 10 build 20348+ (all of Windows 11).</summary>
        public static bool Supported
        {
            get
            {
                try
                {
                    var v = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuildNumber", "0") as string;
                    int b;
                    return int.TryParse(v, out b) && b >= 20348;
                }
                catch { return false; }
            }
        }

        static readonly string[] Never = { "discord", "discordptb", "discordcanary", "glumberlordsoundcombine", "audiodg", "svchost" };

        /// <summary>Process names of apps that currently have a sound session (Spotify, chrome, ...).</summary>
        public static List<string> ListAudioApps()
        {
            var names = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (uint pid in SessionPids())
            {
                try
                {
                    using (var p = Process.GetProcessById((int)pid))
                    {
                        string name = p.ProcessName;
                        if (Array.IndexOf(Never, name.ToLowerInvariant()) < 0 && seen.Add(name)) names.Add(name);
                    }
                }
                catch { }
            }
            names.Sort(StringComparer.OrdinalIgnoreCase);
            return names;
        }

        /// <summary>PIDs that own an audio session on any output (not system sounds, not us).</summary>
        static HashSet<uint> SessionPids()
        {
            var pids = new HashSet<uint>();
            uint self = (uint)Process.GetCurrentProcess().Id;
            foreach (var dev in Wasapi.ListDevices(EDataFlow.Render))
            {
                IAudioSessionManager2 mgr = null;
                IAudioSessionEnumerator en = null;
                try
                {
                    mgr = (IAudioSessionManager2)Wasapi.ActivateOn(dev.Id, IID_IAudioSessionManager2);
                    if (mgr.GetSessionEnumerator(out en) < 0 || en == null) continue;
                    int n;
                    if (en.GetCount(out n) < 0) continue;
                    for (int i = 0; i < n; i++)
                    {
                        IAudioSessionControl2 s;
                        if (en.GetSession(i, out s) < 0 || s == null) continue;
                        try
                        {
                            uint pid;
                            bool system = s.IsSystemSoundsSession() == 0;
                            if (s.GetProcessId(out pid) >= 0 && pid != 0 && !system && pid != self) pids.Add(pid);
                        }
                        catch { }
                        finally { try { Marshal.ReleaseComObject(s); } catch { } }
                    }
                }
                catch { }
                finally
                {
                    if (en != null) try { Marshal.ReleaseComObject(en); } catch { }
                    if (mgr != null) try { Marshal.ReleaseComObject(mgr); } catch { }
                }
            }
            return pids;
        }

        public class OpenApp { public string Process; public string Display; public bool Playing; }

        static readonly string[] Hidden = { "explorer", "textinputhost", "applicationframehost", "systemsettings", "shellexperiencehost",
            "searchhost", "startmenuexperiencehost", "lockapp", "widgets", "msedgewebview2", "taskmgr", "windowsterminal", "conhost" };

        /// <summary>Every app with a window (plus anything playing sound), playing ones first.</summary>
        public static List<OpenApp> ListOpenApps()
        {
            var playing = new HashSet<string>(ListAudioApps(), StringComparer.OrdinalIgnoreCase);
            var seen = new Dictionary<string, OpenApp>(StringComparer.OrdinalIgnoreCase);
            int self = Process.GetCurrentProcess().Id;
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    string n = p.ProcessName, low = n.ToLowerInvariant();
                    if (p.Id == self || seen.ContainsKey(n) || Array.IndexOf(Never, low) >= 0 || Array.IndexOf(Hidden, low) >= 0) continue;
                    bool windowed = p.MainWindowHandle != IntPtr.Zero && !string.IsNullOrEmpty(p.MainWindowTitle);
                    if (!windowed && !playing.Contains(n) && low != "spotify") continue;
                    seen[n] = new OpenApp { Process = n, Playing = playing.Contains(n) };
                }
                catch { }
                finally { p.Dispose(); }
            }
            foreach (var a in seen.Values) a.Display = Describe(a.Process);
            return seen.Values.OrderByDescending(a => a.Playing).ThenBy(a => a.Display, StringComparer.OrdinalIgnoreCase).ToList();
        }

        static readonly Dictionary<string, string> names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Friendly app name ("Google Chrome" instead of "chrome").</summary>
        public static string Describe(string process)
        {
            string d;
            lock (names) if (names.TryGetValue(process, out d)) return d;
            d = null;
            try
            {
                string path = GetExePath(process);
                if (path != null) d = FileVersionInfo.GetVersionInfo(path).FileDescription;
            }
            catch { }
            if (string.IsNullOrWhiteSpace(d) || d.Length > 40) d = char.ToUpperInvariant(process[0]) + process.Substring(1);
            else { d = d.Trim(); lock (names) names[process] = d; }
            return d;
        }

        /// <summary>Finds the top process of an app (e.g. the main Spotify.exe) so its whole tree is captured.</summary>
        public static int FindRootProcess(string name)
        {
            var parent = new Dictionary<uint, uint>();
            var exe = new Dictionary<uint, string>();
            IntPtr snap = CreateToolhelp32Snapshot(2, 0);
            if (snap == IntPtr.Zero || snap == new IntPtr(-1)) return 0;
            try
            {
                var e = new ProcessEntry { dwSize = (uint)Marshal.SizeOf(typeof(ProcessEntry)) };
                if (Process32FirstW(snap, ref e))
                    do
                    {
                        parent[e.th32ProcessID] = e.th32ParentProcessID;
                        exe[e.th32ProcessID] = System.IO.Path.GetFileNameWithoutExtension(e.szExeFile ?? "");
                    } while (Process32NextW(snap, ref e));
            }
            finally { CloseHandle(snap); }

            uint first = 0;
            var roots = new List<uint>();
            foreach (var kv in exe)
            {
                if (!string.Equals(kv.Value, name, StringComparison.OrdinalIgnoreCase)) continue;
                if (first == 0) first = kv.Key;
                uint p;
                string pexe;
                if (!parent.TryGetValue(kv.Key, out p) || !exe.TryGetValue(p, out pexe) ||
                    !string.Equals(pexe, name, StringComparison.OrdinalIgnoreCase))
                    roots.Add(kv.Key);
            }
            if (roots.Count == 0) return (int)first;
            if (roots.Count == 1) return (int)roots[0];

            // several separate instances: prefer the one that is actually making sound
            try
            {
                var rootSet = new HashSet<uint>(roots);
                foreach (uint pid in SessionPids())
                {
                    uint cur = pid;
                    for (int hop = 0; hop < 64 && cur != 0; hop++)
                    {
                        if (rootSet.Contains(cur)) return (int)cur;
                        uint up;
                        if (!parent.TryGetValue(cur, out up) || up == cur) break;
                        cur = up;
                    }
                }
            }
            catch { }
            return (int)roots[roots.Count - 1];
        }

        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageNameW(IntPtr h, int flags, StringBuilder sb, ref int size);

        /// <summary>Full path of an app's exe (for its icon), or null.</summary>
        public static string GetExePath(string name)
        {
            int pid = FindRootProcess(name);
            if (pid == 0) return null;
            IntPtr h = OpenProcess(0x1000, false, pid);
            if (h == IntPtr.Zero) return null;
            try
            {
                var sb = new StringBuilder(1024);
                int size = sb.Capacity;
                return QueryFullProcessImageNameW(h, 0, sb, ref size) ? sb.ToString() : null;
            }
            finally { CloseHandle(h); }
        }

        // requests Windows never answered: their memory and callback must stay alive forever (see below)
        static readonly List<object> stuck = new List<object>();

        /// <summary>Activates an IAudioClient that captures only the given process tree.</summary>
        internal static IAudioClient ActivateProcessLoopback(int pid)
        {
            IntPtr blob = Marshal.AllocHGlobal(12);
            IntPtr pv = Marshal.AllocHGlobal(24);
            bool pending = false;
            IActivateAudioInterfaceAsyncOperation op = null;
            try
            {
                Marshal.WriteInt32(blob, 0, 1);    // AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK
                Marshal.WriteInt32(blob, 4, pid);  // TargetProcessId
                Marshal.WriteInt32(blob, 8, 0);    // PROCESS_LOOPBACK_MODE_INCLUDE_TARGET_PROCESS_TREE
                for (int i = 0; i < 24; i += 4) Marshal.WriteInt32(pv, i, 0);
                Marshal.WriteInt16(pv, 0, 65);     // VT_BLOB
                Marshal.WriteInt32(pv, 8, 12);     // blob.cbSize
                Marshal.WriteIntPtr(pv, IntPtr.Size == 8 ? 16 : 12, blob);

                var handler = new ActivationHandler();
                Guid iid = Wasapi.IID_IAudioClient;
                Wasapi.Check(ActivateAudioInterfaceAsync(ProcessLoopbackPath, ref iid, pv, handler, out op), "ActivateAudioInterfaceAsync");
                pending = true;
                if (!handler.Done.WaitOne(10000))
                {
                    // Windows may still read the request later: freeing it now would crash the whole app.
                    lock (stuck) stuck.Add(handler);
                    op = null;
                    throw new TimeoutException("Windows didn't answer the app-capture request");
                }
                pending = false;
                int hr;
                object o;
                Wasapi.Check(op.GetActivateResult(out hr, out o), "GetActivateResult");
                Wasapi.Check(hr, "Process loopback activation");
                var client = o as IAudioClient;
                if (client == null) throw new InvalidOperationException("App capture returned no audio client");
                return client;
            }
            finally
            {
                if (op != null) try { Marshal.ReleaseComObject(op); } catch { }
                if (!pending)
                {
                    Marshal.FreeHGlobal(pv);
                    Marshal.FreeHGlobal(blob);
                }
            }
        }
        /// <summary>Allocates a WAVEFORMATEX (caller frees with FreeHGlobal).</summary>
        internal static IntPtr MakeFormat(bool useFloat, int rate)
        {
            IntPtr p = Marshal.AllocHGlobal(18);
            int bits = useFloat ? 32 : 16, block = 2 * bits / 8;
            Marshal.WriteInt16(p, 0, (short)(useFloat ? 3 : 1));
            Marshal.WriteInt16(p, 2, 2);
            Marshal.WriteInt32(p, 4, rate);
            Marshal.WriteInt32(p, 8, rate * block);
            Marshal.WriteInt16(p, 12, (short)block);
            Marshal.WriteInt16(p, 14, (short)bits);
            Marshal.WriteInt16(p, 16, 0);
            return p;
        }
    }
}
