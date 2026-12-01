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
        public volatile bool Dead;
        public volatile bool Waiting;     // app source not connected: the opener thread keeps trying
        public volatile bool Ready;       // opener finished connecting; audio thread takes over
        public bool Primed;
        public string LastError;
        public string FormatText { get { return fmt == null ? "?" : fmt.ToString(); } }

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
            int flags = Wasapi.StreamFlagsLoopback | AppCapture.StreamFlagsEventCallback;
            int hr = 0;
            // try float at the output rate, then 16-bit at the output rate, then 16-bit 48 kHz;
            // each attempt gets a fresh client (a client that failed Initialize can't be reused)
            var attempts = new[] { new { F = true, R = outRate }, new { F = false, R = outRate }, new { F = false, R = 48000 } };
            foreach (var at in attempts)
            {
                if (client != null) { try { Marshal.ReleaseComObject(client); } catch { } client = null; }
                client = AppCapture.ActivateProcessLoopback(pid);
                IntPtr pf = AppCapture.MakeFormat(at.F, at.R);
                try
                {
                    hr = client.Initialize(Wasapi.ShareModeShared, flags, 2000000, 0, pf, IntPtr.Zero);
                    if (hr >= 0) { fmt = SampleFormat.FromPointer(pf); break; }
                    Log.Write("app capture '" + Config.App + "' rejected " + (at.F ? "float" : "16-bit") + " " + at.R + " Hz (0x" + hr.ToString("X8") + ")");
                }
                finally { Marshal.FreeHGlobal(pf); }
            }
            Wasapi.Check(hr, "Initialize app capture '" + Config.App + "'");
            // event mode is required for process loopback; we still just poll, the event is only signalled
            wakeEvent = CreateEvent(IntPtr.Zero, false, false, null);
            if (wakeEvent == IntPtr.Zero) throw new InvalidOperationException("CreateEvent failed");
            Wasapi.Check(client.SetEventHandle(wakeEvent), "SetEventHandle");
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
            // bounded: a device that keeps reporting packets must never trap the audio thread
            for (int guard = 0; guard < 64; guard++)
            {
                uint packet;
                Wasapi.Check(capture.GetNextPacketSize(out packet), "GetNextPacketSize");
                if (packet == 0) break;
                IntPtr data; uint frames, flags; ulong a, b;
                int hr = capture.GetBuffer(out data, out frames, out flags, out a, out b);
                Wasapi.Check(hr, "GetBuffer");
                if (hr == 0x08890001 || frames == 0) { if (frames > 0) capture.ReleaseBuffer(frames); break; } // AUDCLNT_S_BUFFER_EMPTY
                if (data == IntPtr.Zero && (flags & Wasapi.BufferFlagsSilent) == 0) { capture.ReleaseBuffer(frames); break; }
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
            if (Rnnoise.Available) { var d = new Denoiser(); if (d.Ok) denoiser = d; }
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
            if (fmt.IsFloat) return fmt.BytesPerSample == 8 ? (float)*(double*)q : *(float*)q;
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
            try { if (capture != null) Marshal.ReleaseComObject(capture); } catch { }
            capture = null;
            try { if (client != null) Marshal.ReleaseComObject(client); } catch { }
            client = null;
            // the event is closed only after the client that signals it is gone
            if (wakeEvent != IntPtr.Zero) { CloseHandle(wakeEvent); wakeEvent = IntPtr.Zero; }
            try { if (denoiser != null) denoiser.Dispose(); } catch { }
            denoiser = null;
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

        /// <summary>Everything one engine run owns. A run that is slow to stop can never touch the next one.</summary>
        class RunState
        {
            public volatile bool Active = true;
            public List<SourceConfig> Configs;
            public string OutputId;
            public float[] Levels;
            public Thread Thread;
            public float BassL, BassR;
        }

        RunState current;
        readonly object levelGate = new object();

        public bool Running { get { var r = current; return r != null && r.Active; } }

        public void Start(List<SourceConfig> sources, string outputDeviceId)
        {
            if (Running) return;
            var r = new RunState
            {
                Configs = new List<SourceConfig>(sources),
                OutputId = outputDeviceId,
                Levels = new float[sources.Count + 1]
            };
            r.Thread = new Thread(() => RunSafe(r)) { IsBackground = true, Name = "GlumberMixer", Priority = ThreadPriority.Highest };
            r.Thread.SetApartmentState(ApartmentState.MTA);
            current = r;
            r.Thread.Start();
        }

        /// <summary>Signals the run to stop. Waits briefly; a slow run finishes on its own and can't affect the next.</summary>
        public void Stop(int waitMs = 400)
        {
            var r = current;
            current = null;
            if (r == null) return;
            r.Active = false;
            if (!r.Thread.Join(waitMs)) Log.Write("previous engine run still stopping in the background");
        }

        /// <summary>Peak levels since last call: one per source, then master.</summary>
        public float[] TakeLevels()
        {
            var r = current;
            if (r == null) return new float[0];
            lock (levelGate)
            {
                var copy = (float[])r.Levels.Clone();
                Array.Clear(r.Levels, 0, r.Levels.Length);
                return copy;
            }
        }

        void Say(RunState r, string s)
        {
            Log.Write(s);
            if (current != r) return;
            var h = Message;
            if (h != null) try { h(s); } catch (Exception ex) { Log.Crash("Message handler", ex); }
        }

        void RunSafe(RunState r)
        {
            string error = null;
            try { Run(r); }
            catch (Exception ex) { Log.Crash("mixer", ex); error = ex.Message; }
            r.Active = false;
            if (error != null && current == r)
            {
                var h = Failed;
                if (h != null) try { h(error); } catch (Exception ex) { Log.Crash("Failed handler", ex); }
            }
        }

        /// <summary>Connects app sources (Spotify...) in the background so the audio thread never blocks on it.</summary>
        void AppOpener(RunState r, List<CaptureSource> sources, int rate)
        {
            try
            {
                while (r.Active)
                {
                    foreach (var s in sources)
                    {
                        if (!r.Active) break;
                        if (!s.Waiting || s.Ready) continue;
                        try
                        {
                            s.Open(rate);
                            s.Waiting = false;
                            s.LastError = null;
                            s.Ready = true;              // hand over to the audio thread
                            Log.Write("connected to app '" + s.Config.App + "' (" + s.FormatText + ")");
                        }
                        catch (Exception ex)
                        {
                            s.Close();
                            if (s.LastError != ex.Message) { s.LastError = ex.Message; Log.Write("app '" + s.Config.App + "' not connected yet: " + ex.Message); }
                        }
                    }
                    for (int i = 0; i < 20 && r.Active; i++) Thread.Sleep(100);
                }
            }
            catch (Exception ex) { Log.Crash("app opener", ex); }
        }

        unsafe void Run(RunState r)
        {
            timeBeginPeriod(1);
            var sources = new List<CaptureSource>();
            IAudioClient outClient = null;
            IAudioRenderClient render = null;
            Thread opener = null;
            try
            {
                outClient = Wasapi.ActivateClient(r.OutputId);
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
                Log.Write("output ready: " + ofmt + ", buffer " + bufFrames + " frames, " + r.Configs.Count + " source(s)");

                int rate = ofmt.SampleRate;
                bool anyApp = false;
                foreach (var cfg in r.Configs)
                {
                    var cs = new CaptureSource(cfg);
                    sources.Add(cs);
                    if (cfg.Loopback && cfg.Id == r.OutputId)
                    {
                        cs.Dead = true;
                        Say(r, "Skipped '" + cfg.Name + "': it's the output device itself (that would echo forever).");
                        continue;
                    }
                    if (cfg.App != null) { cs.Dead = true; cs.Waiting = true; anyApp = true; continue; }
                    try { cs.Open(rate); Log.Write("opened '" + cfg.Name + "' (" + cs.FormatText + ")"); }
                    catch (Exception ex)
                    {
                        cs.Dead = true; cs.Close();
                        Say(r, "Could not open '" + cfg.Name + "': " + ex.Message);
                    }
                }
                if (anyApp)
                {
                    opener = new Thread(() => AppOpener(r, sources, rate)) { IsBackground = true, Name = "GlumberAppOpener" };
                    opener.SetApartmentState(ApartmentState.MTA);
                    opener.Start();
                }

                Wasapi.Check(outClient.Start(), "Start output");
                Say(r, "Live! Mixing " + sources.Count + " source(s) into your fake mic (" + ofmt + ").");

                int target = Math.Max(1, rate * 50 / 1000);   // keep ~50 ms queued at the output
                int prime = rate * 25 / 1000;                  // per-source jitter cushion
                int tooMuch = rate * 200 / 1000;               // drift guard
                var mix = new float[(int)bufFrames * 2];

                while (r.Active)
                {
                    foreach (var s in sources)
                    {
                        if (s.Ready) { s.Primed = false; s.Ready = false; s.Dead = false; }
                        if (s.Dead) continue;
                        try { s.Pump(); }
                        catch (Exception ex)
                        {
                            s.Dead = true;
                            s.Close();
                            if (s.Config.App != null) { Log.Write("lost app '" + s.Config.App + "': " + ex.Message + " (will reconnect)"); s.Waiting = true; }
                            else Say(r, "Lost '" + s.Config.Name + "': " + ex.Message);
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
                                if ((i & 1) == 0) { r.BassL += 0.02f * (v - r.BassL); v += r.BassL * 5f; }
                                else { r.BassR += 0.02f * (v - r.BassR); v += r.BassR * 5f; }
                                v *= 16f;                                   // +24 dB
                                if (v > 1f) v = 1f; else if (v < -1f) v = -1f;
                                v = (float)Math.Round(v * 12f) / 12f;        // crunchy bitcrush
                                v *= 0.95f;
                            }
                            if (v > 1f) v = 1f; else if (v < -1f) v = -1f;
                            if (float.IsNaN(v)) v = 0f;
                            mix[i] = v;
                            float a = v < 0 ? -v : v;
                            if (a > mpeak) mpeak = a;
                        }
                        peaks[sources.Count] = mpeak;
                        lock (levelGate)
                            for (int i = 0; i < peaks.Length && i < r.Levels.Length; i++)
                                if (peaks[i] > r.Levels[i]) r.Levels[i] = peaks[i];

                        IntPtr dst;
                        Wasapi.Check(render.GetBuffer((uint)toWrite, out dst), "GetBuffer(render)");
                        WriteOut((byte*)dst, mix, toWrite, ofmt);
                        render.ReleaseBuffer((uint)toWrite, 0);
                    }
                    Thread.Sleep(3);
                }
            }
            finally
            {
                r.Active = false;
                // never close app sources while the opener may still be connecting one
                bool openerDone = opener == null || opener.Join(15000);
                if (!openerDone) Log.Write("app opener did not finish; leaving app sources to it");
                foreach (var s in sources) if (s.Config.App == null || openerDone) s.Close();
                if (outClient != null) { try { outClient.Stop(); } catch { } }
                if (render != null) try { Marshal.ReleaseComObject(render); } catch { }
                if (outClient != null) try { Marshal.ReleaseComObject(outClient); } catch { }
                timeEndPeriod(1);
                Log.Write("engine run ended");
            }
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
                    if (f.IsFloat) { if (bps == 8) *(double*)q = v; else *(float*)q = v; }
                    else if (bps == 2) *(short*)q = (short)(v * 32767f);
                    else if (bps == 4) *(int*)q = (int)(v * 2147483647.0);
                    else if (bps == 3)
                    {
                        int s = (int)(v * 8388607f);
                        q[0] = (byte)s; q[1] = (byte)(s >> 8); q[2] = (byte)(s >> 16);
                    }
                    else if (bps == 1) *q = (byte)(128 + (int)(v * 127f));
                }
            }
        }
    }
}
