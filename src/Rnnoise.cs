// GlumberLordSoundCombine - noise cancellation with RNNoise (BSD-3, Xiph.Org / Mozilla / Amazon).
// rnnoise.dll is embedded in the exe and unpacked to %LOCALAPPDATA% on first use.
using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace GlumberLord
{
    public static class Rnnoise
    {
        public const int FrameSize = 480; // 10 ms @ 48 kHz
        static bool? loaded;
        public static string Error;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr LoadLibraryW(string path);

        [DllImport("rnnoise.dll", CallingConvention = CallingConvention.Cdecl)] internal static extern IntPtr rnnoise_create(IntPtr model);
        [DllImport("rnnoise.dll", CallingConvention = CallingConvention.Cdecl)] internal static extern void rnnoise_destroy(IntPtr st);
        [DllImport("rnnoise.dll", CallingConvention = CallingConvention.Cdecl)] internal static extern float rnnoise_process_frame(IntPtr st, float[] output, float[] input);
        [DllImport("rnnoise.dll", CallingConvention = CallingConvention.Cdecl)] static extern int rnnoise_get_frame_size();

        static readonly object gate = new object();

        public static bool Available
        {
            get
            {
                lock (gate)
                {
                    if (loaded == null) loaded = Load();
                    return loaded.Value;
                }
            }
        }

        static bool Load()
        {
            try
            {
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("rnnoise.dll"))
                {
                    if (s == null) { Error = "noise model missing from build"; return false; }
                    string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "GlumberLordSoundCombine", "rnnoise-" + s.Length);
                    string path = Path.Combine(dir, "rnnoise.dll");
                    if (!File.Exists(path) || new FileInfo(path).Length != s.Length)
                    {
                        Directory.CreateDirectory(dir);
                        string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                        using (var f = File.Create(tmp)) s.CopyTo(f);
                        if (File.Exists(path)) File.Delete(path);
                        File.Move(tmp, path);
                    }
                    if (LoadLibraryW(path) == IntPtr.Zero) { Error = "could not load rnnoise.dll (" + Marshal.GetLastWin32Error() + ")"; return false; }
                }
                return rnnoise_get_frame_size() == FrameSize;
            }
            catch (Exception ex) { Error = ex.Message; return false; }
        }
    }

    /// <summary>Streams mono 48 kHz audio (range -1..1) through RNNoise in 10 ms frames.</summary>
    class Denoiser : IDisposable
    {
        IntPtr state;
        readonly float[] inFrame = new float[Rnnoise.FrameSize];
        readonly float[] outFrame = new float[Rnnoise.FrameSize];
        int fill;

        public Denoiser() { state = Rnnoise.rnnoise_create(IntPtr.Zero); }
        public bool Ok { get { return state != IntPtr.Zero; } }

        /// <summary>Returns how many samples were written to output (needs room for n + FrameSize).</summary>
        public int Process(float[] input, int n, float[] output)
        {
            if (state == IntPtr.Zero) { Array.Copy(input, output, n); return n; }
            int o = 0;
            for (int i = 0; i < n; i++)
            {
                inFrame[fill++] = input[i] * 32768f;
                if (fill == Rnnoise.FrameSize)
                {
                    Rnnoise.rnnoise_process_frame(state, outFrame, inFrame);
                    for (int k = 0; k < Rnnoise.FrameSize; k++) output[o++] = outFrame[k] * (1f / 32768f);
                    fill = 0;
                }
            }
            return o;
        }

        public void Dispose()
        {
            if (state != IntPtr.Zero) { Rnnoise.rnnoise_destroy(state); state = IntPtr.Zero; }
        }
    }
}
