// GlumberLordSoundCombine - the mixing engine.
// Captures any number of mics + "what you hear" (WASAPI loopback) and plays the
// sum into one output device (e.g. VB-CABLE), which Discord then uses as a mic.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace GlumberLord
{
    public class SourceConfig
    {
        public string Id;
        public string Name;
        public bool Loopback;
        public string App;          // process name for per-app capture (e.g. "Spotify"); Id unused then
        public volatile float Volume = 1f;
        public volatile bool NoiseCancel;   // mics/inputs only; can be flipped live
    }

    /// <summary>Interleaved stereo float FIFO.</summary>
    class StereoRing
    {
        readonly float[] buf;
        int read, count; // in samples (2 per frame)
        readonly object gate = new object();

        public StereoRing(int frames) { buf = new float[frames * 2]; }

        public int Frames { get { lock (gate) return count / 2; } }

        public void Write(float[] src, int frames)
        {
            lock (gate)
            {
                int n = frames * 2;
                for (int i = 0; i < n; i++)
                {
                    if (count == buf.Length) { read = (read + 1) % buf.Length; count--; } // overflow: drop oldest
                    buf[(read + count) % buf.Length] = src[i];
                    count++;
                }
            }
        }

        /// <summary>Adds up to `frames` frames (scaled by gain) into dst. Returns peak.</summary>
        public float MixInto(float[] dst, int frames, float gain)
        {
            float peak = 0f;
            lock (gate)
            {
                int n = Math.Min(frames * 2, count);
                for (int i = 0; i < n; i++)
                {
                    float s = buf[read] * gain;
                    dst[i] += s;
                    float a = s < 0 ? -s : s;
                    if (a > peak) peak = a;
                    read = (read + 1) % buf.Length;
                }
                count -= n;
            }
            return peak;
        }

        public void Discard(int frames)
        {
            lock (gate)
            {
                int n = Math.Min(frames * 2, count);
                read = (read + n) % buf.Length;
                count -= n;
            }
        }
    }

    /// <summary>Tiny linear-interpolation resampler for interleaved stereo.</summary>
    class StereoResampler
    {
        readonly double step;
        double pos;
        float lastL, lastR;
        public readonly bool Passthrough;

        public StereoResampler(int inRate, int outRate)
        {
            step = (double)inRate / outRate;
            Passthrough = inRate == outRate;
        }

        public int MaxOut(int frames) { return (int)(frames / step) + 4; }

        public int Process(float[] input, int frames, float[] output)
        {
            if (Passthrough) { Array.Copy(input, output, frames * 2); return frames; }
            int o = 0;
            while (pos < frames)
            {
                int i = (int)pos;
                float f = (float)(pos - i);
                float aL = i == 0 ? lastL : input[(i - 1) * 2];
                float aR = i == 0 ? lastR : input[(i - 1) * 2 + 1];
                float bL = input[i * 2], bR = input[i * 2 + 1];
                output[o * 2] = aL + (bL - aL) * f;
                output[o * 2 + 1] = aR + (bR - aR) * f;
                o++;
                pos += step;
            }
            pos -= frames;
            if (frames > 0) { lastL = input[(frames - 1) * 2]; lastR = input[(frames - 1) * 2 + 1]; }
            return o;
        }
    }

    class CaptureSource
    {
        public readonly SourceConfig Config;
        public StereoRing Ring;
        public bool Dead;
        public bool Waiting;          // app not running yet: retried quietly
        public bool Primed;

        IAudioClient client;
        IAudioCaptureClient capture;
        SampleFormat fmt;
        StereoResampler resampler;
        float[] tmp = new float[0], res = new float[0];

        public CaptureSource(SourceConfig cfg) { Config = cfg; }

        public void Open(int outRate)
        {
            if (Config.App != null) { OpenApp(outRate); return; }
            client = Wasapi.ActivateClient(Config.Id);
            IntPtr pf;
            Wasapi.Check(client.GetMixFormat(out pf), "GetMixFormat");
            try
            {
                fmt = SampleFormat.FromPointer(pf);
                int flags = Config.Loopback ? Wasapi.StreamFlagsLoopback : 0;
                Wasapi.Check(client.Initialize(Wasapi.ShareModeShared, flags, 2000000, 0, pf, IntPtr.Zero),
                    "Initialize capture '" + Config.Name + "'");
            }
            finally { Wasapi.CoTaskMemFree(pf); }
            Guid iid = Wasapi.IID_IAudioCaptureClient;
            object o;
            Wasapi.Check(client.GetService(ref iid, out o), "GetService(capture)");
            capture = (IAudioCaptureClient)o;
            resampler = new StereoResampler(fmt.SampleRate, outRate);
            Ring = new StereoRing(outRate * 2); // 2 seconds max
            if (!Config.Loopback) SetupVoice(outRate);
            Wasapi.Check(client.Start(), "Start capture");
        }

        IntPtr wakeEvent;
        [DllImport("kernel32.dll")] static extern IntPtr CreateEvent(IntPtr a, bool manual, bool initial, string name);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

        void OpenApp(int outRate)
        {
            int pid = AppCapture.FindRootProcess(Config.App);
            if (pid == 0) throw new InvalidOperationException(Config.App + " isn't running");
            client = AppCapture.ActivateProcessLoopback(pid);
            int flags = Wasapi.StreamFlagsLoopback | AppCapture.StreamFlagsEventCallback;
            int hr = 0;
            foreach (bool useFloat in new[] { true, false })
            {
                IntPtr pf = AppCapture.MakeFormat(useFloat, outRate);
                try
                {
                    hr = client.Initialize(Wasapi.ShareModeShared, flags, 2000000, 0, pf, IntPtr.Zero);
                    if (hr >= 0) { fmt = SampleFormat.FromPointer(pf); break; }
                }
                finally { Marshal.FreeHGlobal(pf); }
            }
            Wasapi.Check(hr, "Initialize app capture '" + Config.App + "'");
            // event mode is required for process loopback; we still just poll, the event is only signalled
            wakeEvent = CreateEvent(IntPtr.Zero, false, false, null);
            client.SetEventHandle(wakeEvent);
            Guid iid = Wasapi.IID_IAudioCaptureClient;
            object o;
            Wasapi.Check(client.GetService(ref iid, out o), "GetService(app capture)");
            capture = (IAudioCaptureClient)o;
            resampler = new StereoResampler(fmt.SampleRate, outRate);
            Ring = new StereoRing(outRate * 2);
            Wasapi.Check(client.Start(), "Start app capture");
        }

        public unsafe void Pump()
        {
            if (Dead) return;
            while (true)
            {
                uint packet;
                Wasapi.Check(capture.GetNextPacketSize(out packet), "GetNextPacketSize");
                if (packet == 0) break;
                IntPtr data; uint frames, flags; ulong a, b;
                Wasapi.Check(capture.GetBuffer(out data, out frames, out flags, out a, out b), "GetBuffer");
                int n = (int)frames;
                if (tmp.Length < n * 2) tmp = new float[n * 2];
                if ((flags & Wasapi.BufferFlagsSilent) != 0) Array.Clear(tmp, 0, n * 2);
                else ToStereo((byte*)data, n);
                capture.ReleaseBuffer(frames);

                if (voice != null) { PumpVoice(n); continue; }
                int need = resampler.MaxOut(n) * 2;
                if (res.Length < need) res = new float[need];
                int outFrames = resampler.Process(tmp, n, res);
                Ring.Write(res, outFrames);
            }
        }

        // ---- mic / instrument path: 48 kHz -> mono -> (RNNoise) -> output rate ----
        StereoResampler voice;      // source rate -> 48 kHz
        StereoResampler voiceOut;   // 48 kHz -> output rate
        Denoiser denoiser;
        float[] v48 = new float[0], mono = new float[0], clean = new float[0], st48 = new float[0];
        double eL, eR;              // running channel energy, to pick the live side of one-sided inputs

        void SetupVoice(int outRate)
        {
            voice = new StereoResampler(fmt.SampleRate, 48000);
            voiceOut = new StereoResampler(48000, outRate);
            if (Rnnoise.Available) denoiser = new Denoiser();
        }

        void PumpVoice(int n)
        {
            int need = voice.MaxOut(n);
            if (v48.Length < need * 2) v48 = new float[need * 2];
            if (mono.Length < need) { mono = new float[need]; clean = new float[need + Rnnoise.FrameSize]; }
            int m = voice.Process(tmp, n, v48);

            // smart mono: a guitar plugged into only one side of an interface stays at full volume
            for (int i = 0; i < m; i++)
            {
                float L = v48[i * 2], R = v48[i * 2 + 1];
                eL = eL * 0.9995 + L * L;
                eR = eR * 0.9995 + R * R;
                if (eL > eR * 100) mono[i] = L;
                else if (eR > eL * 100) mono[i] = R;
                else mono[i] = (L + R) * 0.5f;
            }

            float[] src = mono;
            int cnt = m;
            if (Config.NoiseCancel && denoiser != null) { cnt = denoiser.Process(mono, m, clean); src = clean; }

            if (st48.Length < cnt * 2) st48 = new float[cnt * 2];
            for (int i = 0; i < cnt; i++) { st48[i * 2] = src[i]; st48[i * 2 + 1] = src[i]; }
            int outNeed = voiceOut.MaxOut(cnt) * 2;
            if (res.Length < outNeed) res = new float[outNeed];
            int outFrames = voiceOut.Process(st48, cnt, res);
            Ring.Write(res, outFrames);
        }

        unsafe void ToStereo(byte* p, int frames)
        {
            int ch = fmt.Channels;
            const float k = 0.7071f;
            for (int i = 0; i < frames; i++)
            {
                byte* fr = p + i * fmt.BlockAlign;
                float L, R;
                if (ch == 1) { L = R = Read(fr); }
                else
                {
                    L = Read(fr);
                    R = Read(fr + fmt.BytesPerSample);
                    if (ch > 2) // simple surround downmix: FL FR FC LFE BL BR SL SR
                    {
                        float c = Read(fr + 2 * fmt.BytesPerSample) * k;
                        L += c; R += c;
                        for (int j = 4; j < ch && j < 8; j++)
                        {
                            float s = Read(fr + j * fmt.BytesPerSample) * k;
                            if ((j & 1) == 0) L += s; else R += s;
                        }
                    }
                }
                tmp[i * 2] = L;
                tmp[i * 2 + 1] = R;
            }
        }

        unsafe float Read(byte* q)
        {
            if (fmt.IsFloat) return *(float*)q;
            switch (fmt.BytesPerSample)
            {
                case 2: return *(short*)q / 32768f;
                case 3: return ((q[0] << 8) | (q[1] << 16) | (q[2] << 24)) / 2147483648f;
                case 4: return *(int*)q / 2147483648f;
                default: return 0f;
            }
        }

        public void Close()
        {
            try { if (client != null) client.Stop(); } catch { }
            if (capture != null) { Marshal.ReleaseComObject(capture); capture = null; }
            if (client != null) { Marshal.ReleaseComObject(client); client = null; }
            if (wakeEvent != IntPtr.Zero) { CloseHandle(wakeEvent); wakeEvent = IntPtr.Zero; }
            if (denoiser != null) { denoiser.Dispose(); denoiser = null; }
        }
    }

    public class Mixer
    {
        [DllImport("winmm.dll")] static extern int timeBeginPeriod(int ms);
        [DllImport("winmm.dll")] static extern int timeEndPeriod(int ms);

        public event Action<string> Message;   // info / warnings
        public event Action<string> Failed;    // engine stopped because of an error
        public volatile float MasterVolume = 1f;
        public volatile bool Earrape;          // the funny button: bass boost + huge gain + hard clip + crunch
        float bassL, bassR;

        Thread thread;
        volatile bool running;
        List<SourceConfig> configs;
        string outputId;
        float[] levels = new float[0];
        readonly object levelGate = new object();

        public bool Running { get { return running; } }

        public void Start(List<SourceConfig> sources, string outputDeviceId)
        {
            if (running) return;
            configs = new List<SourceConfig>(sources);
            outputId = outputDeviceId;
            lock (levelGate) levels = new float[configs.Count + 1];
            running = true;
            thread = new Thread(Run) { IsBackground = true, Name = "GlumberMixer", Priority = ThreadPriority.Highest };
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
        }

        public void Stop()
        {
            running = false;
            if (thread != null) { thread.Join(2000); thread = null; }
        }

        /// <summary>Peak levels since last call: one per source, then master.</summary>
        public float[] TakeLevels()
        {
            lock (levelGate)
            {
                var copy = (float[])levels.Clone();
                Array.Clear(levels, 0, levels.Length);
                return copy;
            }
        }

        void Say(string s) { var h = Message; if (h != null) h(s); }

        unsafe void Run()
        {
            timeBeginPeriod(1);
            var sources = new List<CaptureSource>();
            IAudioClient outClient = null;
            IAudioRenderClient render = null;
            string error = null;
            try
            {
                outClient = Wasapi.ActivateClient(outputId);
                IntPtr pf;
                Wasapi.Check(outClient.GetMixFormat(out pf), "GetMixFormat(output)");
                SampleFormat ofmt;
                try
                {
                    ofmt = SampleFormat.FromPointer(pf);
                    Wasapi.Check(outClient.Initialize(Wasapi.ShareModeShared, 0, 1000000, 0, pf, IntPtr.Zero), "Initialize output");
                }
                finally { Wasapi.CoTaskMemFree(pf); }
                uint bufFrames;
                Wasapi.Check(outClient.GetBufferSize(out bufFrames), "GetBufferSize");
                Guid iid = Wasapi.IID_IAudioRenderClient;
                object o;
                Wasapi.Check(outClient.GetService(ref iid, out o), "GetService(render)");
                render = (IAudioRenderClient)o;

                int rate = ofmt.SampleRate;
                for (int i = 0; i < configs.Count; i++)
                {
                    var cs = new CaptureSource(configs[i]);
                    sources.Add(cs);
                    if (configs[i].Loopback && configs[i].Id == outputId)
                    {
                        cs.Dead = true;
                        Say("Skipped '" + configs[i].Name + "': it's the output device itself (that would echo forever).");
                        continue;
                    }
                    try { cs.Open(rate); }
                    catch (Exception ex)
                    {
                        cs.Dead = true; cs.Close();
                        if (configs[i].App != null) cs.Waiting = true;
                        else Say("Could not open '" + configs[i].Name + "': " + ex.Message);
                    }
                }

                Wasapi.Check(outClient.Start(), "Start output");
                Say("Live! Mixing " + sources.FindAll(s => !s.Dead).Count + " source(s) into your fake mic (" + ofmt + ").");

                int target = rate * 50 / 1000;        // keep ~50 ms queued at the output
                int prime = rate * 25 / 1000;         // per-source jitter cushion
                int tooMuch = rate * 200 / 1000;      // drift guard
                var mix = new float[(int)bufFrames * 2];
                int lastRetry = Environment.TickCount;

                while (running)
                {
                    foreach (var s in sources)
                    {
                        if (s.Dead) continue;
                        try { s.Pump(); }
                        catch (Exception ex)
                        {
                            s.Dead = true; s.Close();
                            if (s.Config.App != null) s.Waiting = true;   // app closed: wait for it to come back
                            else Say("Lost '" + s.Config.Name + "': " + ex.Message);
                        }
                    }

                    uint pad;
                    Wasapi.Check(outClient.GetCurrentPadding(out pad), "GetCurrentPadding");
                    int toWrite = Math.Min(target - (int)pad, (int)bufFrames - (int)pad);
                    if (toWrite > 0)
                    {
                        Array.Clear(mix, 0, toWrite * 2);
                        float[] peaks = new float[sources.Count + 1];
                        for (int i = 0; i < sources.Count; i++)
                        {
                            var s = sources[i];
                            if (s.Dead) continue;
                            int have = s.Ring.Frames;
                            if (!s.Primed && have >= prime) s.Primed = true;
                            if (!s.Primed) continue;
                            if (have > tooMuch) s.Ring.Discard(have - prime * 2);
                            if (have < toWrite) s.Primed = false; // ran dry: rebuild cushion after this read
                            peaks[i] = s.Ring.MixInto(mix, toWrite, s.Config.Volume);
                        }

                        float mv = MasterVolume, mpeak = 0f;
                        bool er = Earrape;
                        for (int i = 0; i < toWrite * 2; i++)
                        {
                            float v = mix[i] * mv;
                            if (er)
                            {
                                // ~150 Hz one-pole lowpass per channel = the bass we boost
                                if ((i & 1) == 0) { bassL += 0.02f * (v - bassL); v += bassL * 5f; }
                                else { bassR += 0.02f * (v - bassR); v += bassR * 5f; }
                                v *= 16f;                                   // +24 dB
                                if (v > 1f) v = 1f; else if (v < -1f) v = -1f;
                                v = (float)Math.Round(v * 12f) / 12f;        // crunchy bitcrush
                                v *= 0.95f;
                            }
                            if (v > 1f) v = 1f; else if (v < -1f) v = -1f;
                            mix[i] = v;
                            float a = v < 0 ? -v : v;
                            if (a > mpeak) mpeak = a;
                        }
                        peaks[sources.Count] = mpeak;
                        lock (levelGate)
                            for (int i = 0; i < peaks.Length && i < levels.Length; i++)
                                if (peaks[i] > levels[i]) levels[i] = peaks[i];

                        IntPtr dst;
                        Wasapi.Check(render.GetBuffer((uint)toWrite, out dst), "GetBuffer(render)");
                        WriteOut((byte*)dst, mix, toWrite, ofmt);
                        render.ReleaseBuffer((uint)toWrite, 0);
                    }
                    if (Environment.TickCount - lastRetry > 2000)
                    {
                        lastRetry = Environment.TickCount;
                        foreach (var s in sources)
                            if (s.Waiting)
                                try { s.Open(rate); s.Dead = false; s.Waiting = false; s.Primed = false; }
                                catch { s.Close(); }
                    }
                    Thread.Sleep(3);
                }
            }
            catch (Exception ex) { error = ex.Message; }
            finally
            {
                foreach (var s in sources) s.Close();
                if (outClient != null) { try { outClient.Stop(); } catch { } }
                if (render != null) Marshal.ReleaseComObject(render);
                if (outClient != null) Marshal.ReleaseComObject(outClient);
                timeEndPeriod(1);
                running = false;
            }
            if (error != null) { var h = Failed; if (h != null) h(error); }
        }

        static unsafe void WriteOut(byte* p, float[] mix, int frames, SampleFormat f)
        {
            int ch = f.Channels, bps = f.BytesPerSample;
            for (int i = 0; i < frames; i++)
            {
                float L = mix[i * 2], R = mix[i * 2 + 1];
                byte* fr = p + i * f.BlockAlign;
                for (int c = 0; c < ch; c++)
                {
                    float v = ch == 1 ? (L + R) * 0.5f : c == 0 ? L : c == 1 ? R : 0f;
                    byte* q = fr + c * bps;
                    if (f.IsFloat) *(float*)q = v;
                    else if (bps == 2) *(short*)q = (short)(v * 32767f);
                    else if (bps == 4) *(int*)q = (int)(v * 2147483647.0);
                    else if (bps == 3)
                    {
                        int s = (int)(v * 8388607f);
                        q[0] = (byte)s; q[1] = (byte)(s >> 8); q[2] = (byte)(s >> 16);
                    }
                }
            }
        }
    }
}
