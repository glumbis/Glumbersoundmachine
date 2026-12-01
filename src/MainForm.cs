// GlumberLordSoundCombine - the brown, floppa-infested user interface.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace GlumberLord
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }

    static class Theme
    {
        public static readonly Color Dark = Color.FromArgb(46, 28, 16);
        public static readonly Color Brown = Color.FromArgb(92, 58, 33);
        public static readonly Color Mid = Color.FromArgb(139, 90, 43);
        public static readonly Color Caramel = Color.FromArgb(196, 140, 78);
        public static readonly Color Cream = Color.FromArgb(244, 230, 208);
        public static readonly Color Ink = Color.FromArgb(52, 30, 14);
        public static readonly Color Glow = Color.FromArgb(255, 196, 92);

        public static Image Res(string name)
        {
            var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
            return s == null ? new Bitmap(8, 8) : Image.FromStream(s);
        }
    }

    /// <summary>Flat brown level meter.</summary>
    class LevelMeter : Control
    {
        float value;
        public LevelMeter() { DoubleBuffered = true; Height = 12; }
        public float Value
        {
            get { return value; }
            set { this.value = Math.Max(0f, Math.Min(1f, value)); Invalidate(); }
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Theme.Dark);
            int w = (int)(Width * value);
            if (w > 0)
                using (var b = new LinearGradientBrush(new Rectangle(0, 0, Width, Height), Theme.Caramel, Theme.Glow, 0f))
                    e.Graphics.FillRectangle(b, 0, 0, w, Height);
        }
    }

    class SourceRow
    {
        public AudioDeviceInfo Device;
        public bool Loopback;
        public CheckBox Check;
        public TrackBar Volume;
        public LevelMeter Meter;
        public SourceConfig Live;
    }

    public class MainForm : Form
    {
        readonly Mixer mixer = new Mixer();
        readonly List<SourceRow> rows = new List<SourceRow>();
        readonly List<SourceRow> liveRows = new List<SourceRow>();
        FlowLayoutPanel sourceList;
        ComboBox outputBox;
        TrackBar masterVol;
        LevelMeter masterMeter;
        Button goButton;
        Label status;
        LinkLabel cableLink;
        readonly Timer uiTimer = new Timer { Interval = 50 };
        readonly Image floppa = Theme.Res("floppa.jpg");
        readonly Image floppaFace = Theme.Res("floppa-face.png");
        readonly Image glumbus = Theme.Res("glumbus.png");
        readonly string settingsPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GlumberLordSoundCombine", "settings.txt");

        public MainForm()
        {
            Text = "GlumberLordSoundCombine";
            ClientSize = new Size(760, 760);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.Dark;
            Font = new Font("Segoe UI", 9.5f);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            BackgroundImage = MakeWallpaper(ClientSize);
            BackgroundImageLayout = ImageLayout.None;
            DoubleBuffered = true;

            BuildHeader();
            BuildSourcesCard();
            BuildOutputCard();
            BuildFooter();

            mixer.Message += m => UI(() => SetStatus(m));
            mixer.Failed += m => UI(() => { SetStatus("Stopped: " + m); SetRunning(false); });
            uiTimer.Tick += (s, e) => UpdateMeters();
            uiTimer.Start();

            LoadDevices();
        }

        // ---------- layout ----------

        Image MakeWallpaper(Size size)
        {
            var bmp = new Bitmap(size.Width, size.Height);
            using (var g = Graphics.FromImage(bmp))
            using (var ia = new ImageAttributes())
            {
                g.Clear(Theme.Dark);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                var cm = new ColorMatrix { Matrix33 = 0.3f };
                ia.SetColorMatrix(cm);
                var rnd = new Random(1337);
                int cell = 92, row = 0;
                for (int y = -30; y < size.Height + cell; y += cell, row++)
                    for (int x = (row % 2) * cell / 2 - 40; x < size.Width + cell; x += cell)
                    {
                        Image img = ((x / cell + row) % 2 == 0) ? floppaFace : glumbus;
                        int w = 58, h = img == glumbus ? 72 : 58;
                        var st = g.Save();
                        g.TranslateTransform(x + w / 2, y + h / 2);
                        g.RotateTransform(rnd.Next(-25, 26));
                        g.DrawImage(img, new Rectangle(-w / 2, -h / 2, w, h), 0, 0, img.Width, img.Height, GraphicsUnit.Pixel, ia);
                        g.Restore(st);
                    }
            }
            return bmp;
        }

        Panel Card(int x, int y, int w, int h, string title)
        {
            var p = new Panel { Location = new Point(x, y), Size = new Size(w, h), BackColor = Theme.Cream };
            p.Paint += (s, e) =>
            {
                using (var pen = new Pen(Theme.Mid, 3)) e.Graphics.DrawRectangle(pen, 1, 1, p.Width - 3, p.Height - 3);
            };
            p.Controls.Add(new Label
            {
                Text = title, Location = new Point(12, 8), AutoSize = true,
                Font = new Font("Segoe UI", 12f, FontStyle.Bold), ForeColor = Theme.Ink, BackColor = Color.Transparent
            });
            var sticker = new PictureBox
            {
                Image = (y < 300) ? floppaFace : glumbus, SizeMode = PictureBoxSizeMode.Zoom,
                Size = new Size(30, 34), Location = new Point(w - 44, 6), BackColor = Theme.Cream
            };
            p.Controls.Add(sticker);
            var sticker2 = new PictureBox
            {
                Image = (y < 300) ? glumbus : floppaFace, SizeMode = PictureBoxSizeMode.Zoom,
                Size = new Size(30, 34), Location = new Point(w - 80, 6), BackColor = Theme.Cream
            };
            p.Controls.Add(sticker2);
            Controls.Add(p);
            return p;
        }

        void BuildHeader()
        {
            var header = new Panel { Location = new Point(0, 0), Size = new Size(ClientSize.Width, 132), BackColor = Theme.Brown };
            header.Controls.Add(new PictureBox
            {
                Image = glumbus, SizeMode = PictureBoxSizeMode.Zoom, Location = new Point(14, 10), Size = new Size(90, 112), BackColor = Theme.Brown
            });
            header.Controls.Add(new PictureBox
            {
                Image = floppa, SizeMode = PictureBoxSizeMode.Zoom, Location = new Point(ClientSize.Width - 214, 12), Size = new Size(200, 108), BackColor = Theme.Brown
            });
            header.Controls.Add(new Label
            {
                Text = "GlumberLord\nSoundCombine", Location = new Point(116, 14), Size = new Size(420, 76),
                Font = new Font("Segoe UI Black", 22f, FontStyle.Bold), ForeColor = Theme.Glow, BackColor = Theme.Brown
            });
            header.Controls.Add(new Label
            {
                Text = "mic + pc sound = one glumbus-approved mic for discord", Location = new Point(119, 98), AutoSize = true,
                Font = new Font("Segoe UI", 10f, FontStyle.Italic), ForeColor = Theme.Cream, BackColor = Theme.Brown
            });
            Controls.Add(header);
        }

        void BuildSourcesCard()
        {
            var card = Card(16, 148, ClientSize.Width - 32, 296, "1.  Tick everything you want to combine");
            sourceList = new FlowLayoutPanel
            {
                Location = new Point(12, 40), Size = new Size(card.Width - 24, card.Height - 52),
                AutoScroll = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Cream
            };
            card.Controls.Add(sourceList);
        }

        void BuildOutputCard()
        {
            var card = Card(16, 456, ClientSize.Width - 32, 182, "2.  Send the combined sound to");
            outputBox = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(14, 42), Width = card.Width - 28,
                BackColor = Color.White, ForeColor = Theme.Ink
            };
            outputBox.SelectedIndexChanged += (s, e) => UpdateCableHint();
            card.Controls.Add(outputBox);

            card.Controls.Add(new Label
            {
                Text = "Pick \"CABLE Input\". Then in Discord: Settings > Voice && Video > Input Device > \"CABLE Output\".",
                Location = new Point(14, 76), Size = new Size(card.Width - 28, 22), ForeColor = Theme.Ink, BackColor = Color.Transparent
            });
            cableLink = new LinkLabel
            {
                Text = "No CABLE device? Get the free VB-CABLE driver (one-time install), then press Refresh.",
                Location = new Point(14, 98), Size = new Size(card.Width - 28, 22), BackColor = Color.Transparent,
                LinkColor = Theme.Mid, ActiveLinkColor = Theme.Brown
            };
            cableLink.LinkClicked += (s, e) => Process.Start("https://vb-audio.com/Cable/");
            card.Controls.Add(cableLink);

            card.Controls.Add(new Label
            {
                Text = "Master volume", Location = new Point(14, 134), AutoSize = true, ForeColor = Theme.Ink, BackColor = Color.Transparent,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
            });
            masterVol = new TrackBar
            {
                Minimum = 0, Maximum = 200, Value = 100, TickFrequency = 25, Location = new Point(120, 126), Width = 300, BackColor = Theme.Cream
            };
            masterVol.ValueChanged += (s, e) => mixer.MasterVolume = masterVol.Value / 100f;
            card.Controls.Add(masterVol);
            masterMeter = new LevelMeter { Location = new Point(436, 138), Width = card.Width - 452 };
            card.Controls.Add(masterMeter);
        }

        void BuildFooter()
        {
            goButton = new Button
            {
                Text = "START COMBINING", Location = new Point(16, 652), Size = new Size(520, 60),
                FlatStyle = FlatStyle.Flat, BackColor = Theme.Mid, ForeColor = Color.White,
                Font = new Font("Segoe UI Black", 16f, FontStyle.Bold), Cursor = Cursors.Hand
            };
            goButton.FlatAppearance.BorderColor = Theme.Glow;
            goButton.FlatAppearance.BorderSize = 2;
            goButton.Click += (s, e) => Toggle();
            Controls.Add(goButton);

            var refresh = new Button
            {
                Text = "Refresh devices", Location = new Point(548, 652), Size = new Size(196, 60),
                FlatStyle = FlatStyle.Flat, BackColor = Theme.Brown, ForeColor = Theme.Cream, Font = new Font("Segoe UI", 11f, FontStyle.Bold)
            };
            refresh.FlatAppearance.BorderColor = Theme.Caramel;
            refresh.Click += (s, e) => { if (!mixer.Running) LoadDevices(); else SetStatus("Stop combining first, then refresh."); };
            Controls.Add(refresh);

            status = new Label
            {
                Location = new Point(16, 722), Size = new Size(ClientSize.Width - 32, 26), ForeColor = Theme.Cream, BackColor = Theme.Brown,
                TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(6, 0, 0, 0)
            };
            Controls.Add(status);
        }

        // ---------- devices ----------

        void LoadDevices()
        {
            var saved = LoadSettings();
            sourceList.SuspendLayout();
            sourceList.Controls.Clear();
            rows.Clear();
            List<AudioDeviceInfo> mics, outs;
            try
            {
                mics = Wasapi.ListDevices(EDataFlow.Capture);
                outs = Wasapi.ListDevices(EDataFlow.Render);
            }
            catch (Exception ex)
            {
                SetStatus("Could not list audio devices: " + ex.Message);
                sourceList.ResumeLayout();
                return;
            }

            string defMic = Wasapi.DefaultDeviceId(EDataFlow.Capture, ERole.Communications);
            string defOut = Wasapi.DefaultDeviceId(EDataFlow.Render, ERole.Multimedia);
            bool anySaved = saved.ContainsKey("src");

            foreach (var d in mics)
            {
                if (IsCable(d.Name)) continue; // the cable's own output is what Discord listens to - never feed it back in
                AddRow(d, false, "Mic:  ", saved, anySaved ? false : d.Id == defMic);
            }
            foreach (var d in outs)
            {
                if (IsCable(d.Name)) continue;
                AddRow(d, true, "PC sound (what you hear):  ", saved, anySaved ? false : d.Id == defOut);
            }
            sourceList.ResumeLayout();

            outputBox.Items.Clear();
            foreach (var d in outs) outputBox.Items.Add(d);
            string savedOut;
            saved.TryGetValue("out", out savedOut);
            int pick = -1;
            for (int i = 0; i < outs.Count; i++)
                if (outs[i].Id == savedOut) pick = i;
            if (pick < 0)
                for (int i = 0; i < outs.Count; i++)
                    if (IsCable(outs[i].Name) && outs[i].Name.ToLowerInvariant().Contains("input")) { pick = i; break; }
            if (pick < 0)
                for (int i = 0; i < outs.Count; i++)
                    if (IsCable(outs[i].Name)) { pick = i; break; }
            if (pick < 0 && outs.Count > 0) pick = 0;
            if (pick >= 0) outputBox.SelectedIndex = pick;

            string mv;
            if (saved.TryGetValue("master", out mv)) { int v; if (int.TryParse(mv, out v)) masterVol.Value = Math.Max(0, Math.Min(200, v)); }

            UpdateCableHint();
            SetStatus("Found " + mics.Count + " mic(s) and " + outs.Count + " output(s). Floppa is ready.");
        }

        static bool IsCable(string name)
        {
            string n = name.ToLowerInvariant();
            return n.Contains("cable") || n.Contains("vb-audio") || n.Contains("voicemeeter");
        }

        void AddRow(AudioDeviceInfo d, bool loopback, string prefix, Dictionary<string, string> saved, bool defaultOn)
        {
            var row = new SourceRow { Device = d, Loopback = loopback };
            var panel = new Panel { Size = new Size(sourceList.Width - 28, 44), Margin = new Padding(0, 0, 0, 2), BackColor = Theme.Cream };
            row.Check = new CheckBox
            {
                Text = prefix + d.Name, Location = new Point(2, 4), Size = new Size(430, 36), ForeColor = Theme.Ink,
                AutoEllipsis = true, BackColor = Theme.Cream
            };
            row.Volume = new TrackBar
            {
                Minimum = 0, Maximum = 200, Value = 100, TickStyle = TickStyle.None, Location = new Point(436, 6), Width = 150, BackColor = Theme.Cream
            };
            row.Meter = new LevelMeter { Location = new Point(592, 16), Width = panel.Width - 598 };
            new ToolTip().SetToolTip(row.Volume, "Volume of this source (0-200%)");

            bool on = defaultOn;
            string key = (loopback ? "L|" : "M|") + d.Id;
            string val;
            if (saved.TryGetValue("src:" + key, out val))
            {
                var parts = val.Split('|');
                on = parts[0] == "1";
                int v;
                if (parts.Length > 1 && int.TryParse(parts[1], out v)) row.Volume.Value = Math.Max(0, Math.Min(200, v));
            }
            row.Check.Checked = on;
            row.Volume.ValueChanged += (s, e) => { if (row.Live != null) row.Live.Volume = row.Volume.Value / 100f; };

            panel.Controls.Add(row.Check);
            panel.Controls.Add(row.Volume);
            panel.Controls.Add(row.Meter);
            sourceList.Controls.Add(panel);
            rows.Add(row);
        }

        void UpdateCableHint()
        {
            var sel = outputBox.SelectedItem as AudioDeviceInfo;
            bool cable = sel != null && IsCable(sel.Name);
            cableLink.Font = new Font("Segoe UI", 9.5f, cable ? FontStyle.Regular : FontStyle.Bold);
            cableLink.Text = cable
                ? "Nice, a virtual cable. Glumbus approves."
                : "No CABLE device? Get the free VB-CABLE driver (one-time install), then press Refresh.";
        }

        // ---------- run ----------

        void Toggle()
        {
            if (mixer.Running)
            {
                mixer.Stop();
                SetRunning(false);
                SetStatus("Stopped. Floppa is resting.");
                return;
            }

            var sel = outputBox.SelectedItem as AudioDeviceInfo;
            if (sel == null) { SetStatus("Pick an output device first."); return; }

            liveRows.Clear();
            var cfgs = new List<SourceConfig>();
            foreach (var r in rows)
            {
                r.Live = null;
                if (!r.Check.Checked) continue;
                r.Live = new SourceConfig { Id = r.Device.Id, Name = r.Device.Name, Loopback = r.Loopback, Volume = r.Volume.Value / 100f };
                cfgs.Add(r.Live);
                liveRows.Add(r);
            }
            if (cfgs.Count == 0) { SetStatus("Tick at least one thing to combine."); return; }

            SaveSettings();
            mixer.MasterVolume = masterVol.Value / 100f;
            mixer.Start(cfgs, sel.Id);
            SetRunning(true);
        }

        void SetRunning(bool on)
        {
            goButton.Text = on ? "STOP COMBINING" : "START COMBINING";
            goButton.BackColor = on ? Color.FromArgb(160, 60, 30) : Theme.Mid;
            outputBox.Enabled = !on;
            foreach (var r in rows) r.Check.Enabled = !on;
            if (!on) foreach (var r in rows) { r.Live = null; r.Meter.Value = 0; }
        }

        void UpdateMeters()
        {
            if (!mixer.Running)
            {
                masterMeter.Value *= 0.7f;
                return;
            }
            var lv = mixer.TakeLevels();
            for (int i = 0; i < liveRows.Count && i < lv.Length; i++)
                liveRows[i].Meter.Value = Math.Max(Shape(lv[i]), liveRows[i].Meter.Value * 0.8f);
            if (lv.Length > 0) masterMeter.Value = Math.Max(Shape(lv[lv.Length - 1]), masterMeter.Value * 0.8f);
        }

        static float Shape(float peak)
        {
            if (peak <= 0.0001f) return 0f;
            double db = 20 * Math.Log10(peak);           // -60..0 dB -> 0..1
            return (float)Math.Max(0, (db + 60) / 60);
        }

        void SetStatus(string s) { status.Text = s; }

        void UI(Action a)
        {
            if (IsDisposed) return;
            try { BeginInvoke(a); } catch (InvalidOperationException) { }
        }

        // ---------- settings ----------

        Dictionary<string, string> LoadSettings()
        {
            var d = new Dictionary<string, string>();
            try
            {
                if (!File.Exists(settingsPath)) return d;
                foreach (var line in File.ReadAllLines(settingsPath))
                {
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    d[line.Substring(0, eq)] = line.Substring(eq + 1);
                    if (line.StartsWith("src:")) d["src"] = "1";
                }
            }
            catch { }
            return d;
        }

        void SaveSettings()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(settingsPath));
                var lines = new List<string>();
                var sel = outputBox.SelectedItem as AudioDeviceInfo;
                if (sel != null) lines.Add("out=" + sel.Id);
                lines.Add("master=" + masterVol.Value);
                foreach (var r in rows)
                    lines.Add("src:" + (r.Loopback ? "L|" : "M|") + r.Device.Id + "=" + (r.Check.Checked ? "1" : "0") + "|" + r.Volume.Value);
                File.WriteAllLines(settingsPath, lines.ToArray());
            }
            catch { }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (rows.Count > 0) SaveSettings();
            mixer.Stop();
            base.OnFormClosing(e);
        }
    }
}
