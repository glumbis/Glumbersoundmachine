// GlumberLordSoundCombine - tiny diagnostics log so crashes on other PCs leave evidence.
// %LOCALAPPDATA%\GlumberLordSoundCombine\log.txt (rotates at 512 KB)
using System;
using System.IO;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace GlumberLord
{
    public static class Log
    {
        public static readonly string Dir = Path.Combine(
            System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "GlumberLordSoundCombine");
        public static readonly string FilePath = Path.Combine(Dir, "log.txt");
        static readonly object gate = new object();

        public static void Write(string msg)
        {
            try
            {
                lock (gate)
                {
                    Directory.CreateDirectory(Dir);
                    var fi = new FileInfo(FilePath);
                    if (fi.Exists && fi.Length > 512 * 1024)
                    {
                        string old = FilePath + ".old";
                        if (File.Exists(old)) File.Delete(old);
                        File.Move(FilePath, old);
                    }
                    string who = Thread.CurrentThread.Name ?? ("t" + Thread.CurrentThread.ManagedThreadId);
                    File.AppendAllText(FilePath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " [" + who + "] " + msg + "\r\n");
                }
            }
            catch { }
        }

        public static void Crash(string where, object ex)
        {
            Write("!!! ERROR in " + where + ": " + ex);
        }

        public static string Tail(int lines)
        {
            try
            {
                lock (gate)
                {
                    if (!File.Exists(FilePath)) return "(no log yet)";
                    var all = File.ReadAllLines(FilePath);
                    int from = Math.Max(0, all.Length - lines);
                    return string.Join("\r\n", all, from, all.Length - from);
                }
            }
            catch (Exception ex) { return "(log unreadable: " + ex.Message + ")"; }
        }

        /// <summary>Everything useful for debugging someone else's PC.</summary>
        public static string Environment(string version)
        {
            var sb = new StringBuilder();
            sb.AppendLine("GlumberLordSoundCombine " + version);
            try
            {
                const string k = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion";
                sb.AppendLine("Windows: " + Registry.GetValue(k, "ProductName", "?") + " " + Registry.GetValue(k, "DisplayVersion", "") +
                              " build " + Registry.GetValue(k, "CurrentBuildNumber", "?") + "." + Registry.GetValue(k, "UBR", "?") +
                              (System.Environment.Is64BitOperatingSystem ? " x64" : " x86"));
            }
            catch { }
            sb.AppendLine(".NET CLR " + System.Environment.Version + ", " + System.Environment.ProcessorCount + " CPU threads");
            sb.AppendLine("App capture supported: " + AppCapture.Supported + ", noise model: " + (Rnnoise.Available ? "ok" : "unavailable (" + Rnnoise.Error + ")"));
            try
            {
                foreach (var flow in new[] { EDataFlow.Capture, EDataFlow.Render })
                    foreach (var d in Wasapi.ListDevices(flow))
                        sb.AppendLine((flow == EDataFlow.Capture ? "  in:  " : "  out: ") + d.Name + "  [" + Wasapi.DescribeFormat(d.Id) + "]");
            }
            catch (Exception ex) { sb.AppendLine("  devices: " + ex.Message); }
            try { sb.AppendLine("Apps with sound: " + string.Join(", ", AppCapture.ListAudioApps().ToArray())); } catch { }
            try
            {
                foreach (var name in new[] { "Spotify" })
                    sb.AppendLine(name + ": pid " + AppCapture.FindRootProcess(name) + " " + (AppCapture.GetExePath(name) ?? "(not running)"));
            }
            catch { }
            return sb.ToString();
        }
    }
}
