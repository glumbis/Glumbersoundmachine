// GlumberLordSoundCombine - the brown, floppa-infested, streamlined user interface.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Text;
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
        public static readonly Color CreamDim = Color.FromArgb(226, 205, 174);
        public static readonly Color Ink = Color.FromArgb(52, 30, 14);
        public static readonly Color Muted = Color.FromArgb(128, 98, 70);
        public static readonly Color Glow = Color.FromArgb(255, 196, 92);
        public static readonly Color Live = Color.FromArgb(178, 72, 36);

        public static Image Res(string name)
        {
            var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
            return s == null ? new Bitmap(8, 8) : Image.FromStream(s);
        }

        public static GraphicsPath Pill(RectangleF r)
        {
            float d = r.Height;
            var p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 90, 180);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 180);
            p.CloseFigure();
            return p;
        }
    }

    /// <summary>Brown on/off switch.</summary>
    class ToggleSwitch : Control
    {
        bool on;
        public event EventHandler CheckedChanged;
        public ToggleSwitch()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                     ControlStyles.SupportsTransparentBackColor, true);
            Size = new Size(46, 26);
            Cursor = Cursors.Hand;
        }
        public bool Checked
        {
            get { return on; }
            set { if (on == value) return; on = value; Invalidate(); var h = CheckedChanged; if (h != null) h(this, EventArgs.Empty); }
        }
        protected override void OnClick(EventArgs e) { Checked = !Checked; base.OnClick(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(1, 1, Width - 3, Height - 3);
            using (var path = Theme.Pill(r))
            using (var b = new SolidBrush(on ? Theme.Mid : Theme.CreamDim))
            using (var pen = new Pen(on ? Theme.Brown : Theme.Caramel, 1.5f))
            {
                g.FillPath(b, path);
                g.DrawPath(pen, path);
            }
            float d = r.Height - 6;
            float x = on ? r.Right - d - 3 : r.X + 3;
            using (var k = new SolidBrush(on ? Theme.Glow : Color.White))
                g.FillEllipse(k, x, r.Y + 3, d, d);
        }
    }

    /// <summary>Thin rounded level meter.</summary>
    class LevelMeter : Control
    {
        float value;
        public Color Track = Theme.CreamDim;
        public LevelMeter()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            Height = 8;
        }
        public float Value
        {
            get { return value; }
            set { float v = Math.Max(0f, Math.Min(1f, value)); if (Math.Abs(v - this.value) < 0.004f) return; this.value = v; Invalidate(); }
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Cream);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var full = new RectangleF(0, 0, Width - 1, Height - 1);
            using (var p = Theme.Pill(full)) using (var b = new SolidBrush(Track)) g.FillPath(b, p);
            float w = (Width - 1) * value;
            if (w >= Height)
                using (var p = Theme.Pill(new RectangleF(0, 0, w, Height - 1)))
                using (var b = new LinearGradientBrush(new Rectangle(0, 0, Width, Height), Theme.Caramel, Theme.Live, 0f))
                    g.FillPath(b, p);
        }
    }

    enum SourceKind { Input, App, Device }

    class SourceRow
    {
        public SourceKind Kind;
        public string Key;         // settings key
        public string Id;          // device id (Input/Device)
        public string App;         // process name (App)
        public string Name;
        public ToggleSwitch Toggle;
        public TrackBar Volume;
        public LevelMeter Meter;
        public SourceConfig Live;
    }

    public class MainForm : Form
    {
        readonly Mixer mixer = new Mixer();
        readonly List<SourceRow> rows = new List<SourceRow>();
        readonly List<SourceRow> liveRows = new List<SourceRow>();
        readonly Timer uiTimer = new Timer { Interval = 50 };
        readonly Image floppa = Theme.Res("floppa.jpg");
        readonly Image floppaFace = Theme.Res("floppa-face.png");
        readonly Image glumbus = Theme.Res("glumbus.png");
        readonly string settingsPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GlumberLordSoundCombine", "settings.txt");
        readonly bool appsSupported = AppCapture.Supported;

        Panel banner;
        Label bannerText;
        LinkLabel bannerAction;
        FlowLayoutPanel list;
        ComboBox outputBox;
        TrackBar masterVol;
        LevelMeter masterMeter;
        Button goButton;
        Label status;
        CheckBox autoStart;
        bool showAdvanced;
        bool loading;
        string signature = "";
        Dictionary<string, string> settings = new Dictionary<string, string>();

        public MainForm()
        {
            Text = "GlumberLordSoundCombine";
            ClientSize = new Size(720, 704);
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
            BuildBanner();
            BuildList();
            BuildBottom();

            mixer.Message += m => UI(() => SetStatus(m));
            mixer.Failed += m => UI(() => { SetStatus("Stopped: " + m); SetRunning(false); });
            uiTimer.Tick += (s, e) => UpdateMeters();
            uiTimer.Start();

            settings = LoadSettings();
            RefreshSources(true);
            Shown += (s, e) =>
            {
                if (autoStart.Checked && !mixer.Running && outputBox.SelectedItem != null) StartMixer();
            };
            // came back from starting Spotify etc.? pick up new apps/devices automatically
            Activated += (s, e) => RefreshSources(false);
        }

        // ================= layout =================

        Image MakeWallpaper(Size size)
        {
            var bmp = new Bitmap(size.Width, size.Height);
            using (var g = Graphics.FromImage(bmp))
            using (var ia = new ImageAttributes())
            {
                g.Clear(Theme.Dark);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                ia.SetColorMatrix(new ColorMatrix { Matrix33 = 0.3f });
                var rnd = new Random(1337);
                int cell = 84, row = 0;
                for (int y = -30; y < size.Height + cell; y += cell, row++)
                    for (int x = (row % 2) * cell / 2 - 40, col = 0; x < size.Width + cell; x += cell, col++)
                    {
                        Image img = ((col + row) % 2 == 0) ? floppaFace : glumbus;
                        int w = 52, h = img == glumbus ? 65 : 52;
                        var st = g.Save();
                        g.TranslateTransform(x + w / 2, y + h / 2);
                        g.RotateTransform(rnd.Next(-25, 26));
                        g.DrawImage(img, new Rectangle(-w / 2, -h / 2, w, h), 0, 0, img.Width, img.Height, GraphicsUnit.Pixel, ia);
                        g.Restore(st);
                    }
            }
            return bmp;
        }

        void BuildHeader()
        {
            var header = new Panel { Location = new Point(0, 0), Size = new Size(ClientSize.Width, 96), BackColor = Theme.Brown };
            header.Controls.Add(new PictureBox
            {
                Image = glumbus, SizeMode = PictureBoxSizeMode.Zoom, Location = new Point(14, 8), Size = new Size(64, 80), BackColor = Theme.Brown
            });
            header.Controls.Add(new PictureBox
            {
                Image = floppa, SizeMode = PictureBoxSizeMode.Zoom, Location = new Point(ClientSize.Width - 162, 8), Size = new Size(148, 80), BackColor = Theme.Brown
            });
            header.Controls.Add(new Label
            {
                Text = "GlumberLordSoundCombine", Location = new Point(86, 14), AutoSize = true,
                Font = new Font("Segoe UI Black", 20f, FontStyle.Bold), ForeColor = Theme.Glow, BackColor = Theme.Brown
            });
            header.Controls.Add(new Label
            {
                Text = "turn things on, press start, pick CABLE Output in discord. done.", Location = new Point(90, 58), AutoSize = true,
                Font = new Font("Segoe UI", 10f, FontStyle.Italic), ForeColor = Theme.Cream, BackColor = Theme.Brown
            });
            Controls.Add(header);
        }

        void BuildBanner()
        {
            banner = new Panel { Location = new Point(16, 108), Size = new Size(ClientSize.Width - 32, 46), BackColor = Theme.Glow };
            banner.Controls.Add(new PictureBox
            {
                Image = floppaFace, SizeMode = PictureBoxSizeMode.Zoom, Location = new Point(6, 5), Size = new Size(36, 36), BackColor = Color.Transparent
            });
            bannerText = new Label
            {
                Location = new Point(48, 0), Size = new Size(banner.Width - 230, 46), TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = Theme.Ink, BackColor = Color.Transparent, Font = new Font("Segoe UI", 10f, FontStyle.Bold), UseMnemonic = false
            };
            bannerAction = new LinkLabel
            {
                Location = new Point(banner.Width - 178, 0), Size = new Size(170, 46), TextAlign = ContentAlignment.MiddleRight,
                BackColor = Color.Transparent, LinkColor = Theme.Ink, ActiveLinkColor = Theme.Live, Font = new Font("Segoe UI", 10f, FontStyle.Bold | FontStyle.Underline),
                LinkBehavior = LinkBehavior.NeverUnderline
            };
            bannerAction.LinkClicked += (s, e) =>
            {
                if (HasCable()) { Clipboard.SetText("CABLE Output (VB-Audio Virtual Cable)"); SetStatus("Copied \"CABLE Output\" - floppa wishes you a good call."); }
                else Process.Start("https://vb-audio.com/Cable/");
            };
            banner.Controls.Add(bannerText);
            banner.Controls.Add(bannerAction);
            Controls.Add(banner);
        }

        void BuildList()
        {
            var card = new Panel { Location = new Point(16, 166), Size = new Size(ClientSize.Width - 32, 384), BackColor = Theme.Cream };
            card.Paint += (s, e) => { using (var pen = new Pen(Theme.Mid, 3)) e.Graphics.DrawRectangle(pen, 1, 1, card.Width - 3, card.Height - 3); };
            list = new FlowLayoutPanel
            {
                Location = new Point(4, 4), Size = new Size(card.Width - 8, card.Height - 8), AutoScroll = true,
                FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Cream, Padding = new Padding(8, 4, 0, 8)
            };
            card.Controls.Add(list);
            Controls.Add(card);
        }

        void BuildBottom()
        {
            var bar = new Panel { Location = new Point(16, 560), Size = new Size(ClientSize.Width - 32, 40), BackColor = Theme.Brown };
            bar.Controls.Add(new Label { Text = "Volume", Location = new Point(10, 11), AutoSize = true, ForeColor = Theme.Cream, BackColor = Theme.Brown, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) });
            masterVol = new TrackBar { Minimum = 0, Maximum = 200, Value = 100, TickStyle = TickStyle.None, Location = new Point(66, 8), Width = 150, BackColor = Theme.Brown, AutoSize = false, Height = 26 };
            masterVol.ValueChanged += (s, e) => { mixer.MasterVolume = masterVol.Value / 100f; };
            new ToolTip().SetToolTip(masterVol, "Overall volume of what your friends hear");
            bar.Controls.Add(masterVol);
            masterMeter = new LevelMeter { Location = new Point(222, 16), Width = 120, Track = Theme.Dark };
            bar.Controls.Add(masterMeter);
            bar.Controls.Add(new Label { Text = "Send to", Location = new Point(360, 11), AutoSize = true, ForeColor = Theme.Cream, BackColor = Theme.Brown, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) });
            outputBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(424, 8), Width = bar.Width - 434, FlatStyle = FlatStyle.Flat, BackColor = Theme.Cream, ForeColor = Theme.Ink };
            outputBox.SelectedIndexChanged += (s, e) => { UpdateBanner(); if (!loading && mixer.Running) Restart(); };
            bar.Controls.Add(outputBox);
            Controls.Add(bar);

            goButton = new Button
            {
                Text = "START", Location = new Point(16, 610), Size = new Size(ClientSize.Width - 32 - 64, 60),
                FlatStyle = FlatStyle.Flat, BackColor = Theme.Mid, ForeColor = Color.White,
                Font = new Font("Segoe UI Black", 18f, FontStyle.Bold), Cursor = Cursors.Hand
            };
            goButton.FlatAppearance.BorderColor = Theme.Glow;
            goButton.FlatAppearance.BorderSize = 2;
            goButton.Click += (s, e) => { if (mixer.Running) StopMixer(); else StartMixer(); };
            Controls.Add(goButton);

            var refresh = new Button
            {
                Text = "↻", Location = new Point(ClientSize.Width - 16 - 56, 610), Size = new Size(56, 60),
                FlatStyle = FlatStyle.Flat, BackColor = Theme.Brown, ForeColor = Theme.Cream, Font = new Font("Segoe UI Symbol", 18f, FontStyle.Bold), Cursor = Cursors.Hand
            };
            refresh.FlatAppearance.BorderColor = Theme.Caramel;
            new ToolTip().SetToolTip(refresh, "Look for new devices and apps");
            refresh.Click += (s, e) => { RefreshSources(true); };
            Controls.Add(refresh);

            status = new Label
            {
                Location = new Point(16, 676), Size = new Size(ClientSize.Width - 32 - 190, 22), ForeColor = Theme.Cream, BackColor = Theme.Brown,
                TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(6, 0, 0, 0), AutoEllipsis = true, UseMnemonic = false
            };
            Controls.Add(status);
            autoStart = new CheckBox
            {
                Text = "Auto-start next time", Location = new Point(ClientSize.Width - 16 - 182, 676), Size = new Size(182, 22),
                ForeColor = Theme.Cream, BackColor = Theme.Brown, Padding = new Padding(6, 0, 0, 0), Cursor = Cursors.Hand
            };
            autoStart.CheckedChanged += (s, e) => { if (!loading) SaveSettings(); };
            Controls.Add(autoStart);
        }

        // ================= sources =================

        static bool IsCable(string name)
        {
            string n = name.ToLowerInvariant();
            return n.Contains("cable") || n.Contains("vb-audio") || n.Contains("voicemeeter");
        }

        bool HasCable()
        {
            var sel = outputBox.SelectedItem as AudioDeviceInfo;
            return sel != null && IsCable(sel.Name);
        }

        /// <summary>Rebuilds the source list. With force=false it only rebuilds when something changed.</summary>
        void RefreshSources(bool force)
        {
            List<AudioDeviceInfo> inputs, outs;
            List<string> apps;
            try
            {
                inputs = Wasapi.ListDevices(EDataFlow.Capture);
                outs = Wasapi.ListDevices(EDataFlow.Render);
                apps = appsSupported ? AppCapture.ListAudioApps() : new List<string>();
            }
            catch (Exception ex) { SetStatus("Could not list audio devices: " + ex.Message); return; }

            // keep apps you turned on before, even if they're closed right now
            foreach (var kv in settings)
                if (kv.Key.StartsWith("src:A|") && kv.Value.StartsWith("1"))
                {
                    string name = kv.Key.Substring(6);
                    if (!apps.Exists(a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase))) apps.Add(name);
                }
            apps.Sort(StringComparer.OrdinalIgnoreCase);

            var sig = new StringBuilder();
            foreach (var d in inputs) sig.Append(d.Id).Append(';');
            foreach (var d in outs) sig.Append(d.Id).Append(';');
            foreach (var a in apps) sig.Append(a.ToLowerInvariant()).Append(';');
            if (!force && sig.ToString() == signature) return;
            signature = sig.ToString();

            bool wasRunning = mixer.Running;
            if (rows.Count > 0) SaveSettings();
            settings = LoadSettings();
            loading = true;
            bool firstRun = !settings.ContainsKey("any");
            string defMic = Wasapi.DefaultDeviceId(EDataFlow.Capture, ERole.Communications);

            list.SuspendLayout();
            list.Controls.Clear();
            rows.Clear();

            AddHeader("YOUR VOICE + INSTRUMENTS", "mics, guitar / line inputs, audio interfaces");
            foreach (var d in inputs)
                if (!IsCable(d.Name))
                    AddRow(SourceKind.Input, "M|" + d.Id, d.Id, null, d.Name, "Microphone / input", firstRun && d.Id == defMic);

            AddHeader("APPS", appsSupported ? "only that app's sound - Discord voices never get mixed in" : "needs Windows 11");
            if (appsSupported)
            {
                foreach (var a in apps)
                    AddRow(SourceKind.App, "A|" + a.ToLowerInvariant(), null, a, Pretty(a), "App sound",
                        firstRun && a.ToLowerInvariant() == "spotify");
                if (apps.Count == 0) AddHint("Play something in Spotify (or any app) and it shows up here.");
            }

            bool anyDeviceOn = false;
            foreach (var d in outs)
            {
                string v;
                if (settings.TryGetValue("src:L|" + d.Id, out v) && v.StartsWith("1")) anyDeviceOn = true;
            }
            if (anyDeviceOn) showAdvanced = true;
            AddAdvancedHeader();
            if (showAdvanced)
                foreach (var d in outs)
                    if (!IsCable(d.Name))
                        AddRow(SourceKind.Device, "L|" + d.Id, d.Id, null, d.Name, "Everything this device plays (can echo Discord voices)", false);
            list.ResumeLayout();

            // output: saved choice, else the virtual cable
            outputBox.Items.Clear();
            foreach (var d in outs) outputBox.Items.Add(d);
            string savedOut;
            settings.TryGetValue("out", out savedOut);
            int pick = outs.FindIndex(d => d.Id == savedOut);
            if (pick < 0) pick = outs.FindIndex(d => IsCable(d.Name) && d.Name.ToLowerInvariant().Contains("input"));
            if (pick < 0) pick = outs.FindIndex(d => IsCable(d.Name));
            if (pick < 0 && outs.Count > 0) pick = 0;
            if (pick >= 0) outputBox.SelectedIndex = pick;

            string mv;
            int iv;
            if (settings.TryGetValue("master", out mv) && int.TryParse(mv, out iv)) masterVol.Value = Math.Max(0, Math.Min(200, iv));
            string au;
            autoStart.Checked = settings.TryGetValue("autostart", out au) && au == "1";
            loading = false;

            UpdateBanner();
            if (wasRunning) Restart();
            else SetStatus(inputs.Count + " input(s), " + apps.Count + " app(s), " + outs.Count + " output(s). Floppa is ready.");
        }

        static string Pretty(string proc)
        {
            if (string.IsNullOrEmpty(proc)) return proc;
            return char.ToUpperInvariant(proc[0]) + proc.Substring(1);
        }

        void AddHeader(string title, string sub)
        {
            var p = new Panel { Size = new Size(RowWidth(), 34), Margin = new Padding(0, 6, 0, 0), BackColor = Theme.Cream };
            p.Controls.Add(new Label
            {
                Text = title, Location = new Point(2, 12), AutoSize = true, ForeColor = Theme.Mid, BackColor = Theme.Cream,
                Font = new Font("Segoe UI", 9f, FontStyle.Bold)
            });
            p.Controls.Add(new Label
            {
                Text = sub, Location = new Point(TextRenderer.MeasureText(title, new Font("Segoe UI", 9f, FontStyle.Bold)).Width + 6, 12),
                AutoSize = true, ForeColor = Theme.Muted, BackColor = Theme.Cream, Font = new Font("Segoe UI", 8.5f, FontStyle.Italic)
            });
            list.Controls.Add(p);
        }

        void AddHint(string text)
        {
            list.Controls.Add(new Label
            {
                Text = text, Size = new Size(RowWidth(), 30), Margin = new Padding(0), ForeColor = Theme.Muted, BackColor = Theme.Cream,
                TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(60, 0, 0, 0)
            });
        }

        void AddAdvancedHeader()
        {
            var link = new LinkLabel
            {
                Text = (showAdvanced ? "▾ " : "▸ ") + "Advanced: capture a whole speaker / headset",
                Size = new Size(RowWidth(), 34), Margin = new Padding(0, 8, 0, 0), TextAlign = ContentAlignment.MiddleLeft,
                LinkColor = Theme.Muted, ActiveLinkColor = Theme.Mid, BackColor = Theme.Cream, LinkBehavior = LinkBehavior.HoverUnderline,
                Font = new Font("Segoe UI", 9f, FontStyle.Bold)
            };
            link.LinkClicked += (s, e) => { showAdvanced = !showAdvanced; RefreshSources(true); };
            list.Controls.Add(link);
        }

        int RowWidth() { return list.Width - list.Padding.Horizontal - SystemInformation.VerticalScrollBarWidth - 6; }

        void AddRow(SourceKind kind, string key, string id, string app, string name, string sub, bool defaultOn)
        {
            var row = new SourceRow { Kind = kind, Key = key, Id = id, App = app, Name = name };
            var panel = new Panel { Size = new Size(RowWidth(), 52), Margin = new Padding(0), BackColor = Theme.Cream };
            panel.Paint += (s, e) => { using (var pen = new Pen(Theme.CreamDim)) e.Graphics.DrawLine(pen, 0, panel.Height - 1, panel.Width, panel.Height - 1); };

            row.Toggle = new ToggleSwitch { Location = new Point(4, 13), BackColor = Theme.Cream };
            var title = new Label
            {
                Text = name, Location = new Point(60, 7), Size = new Size(panel.Width - 60 - 250, 20), AutoEllipsis = true, UseMnemonic = false,
                ForeColor = Theme.Ink, BackColor = Theme.Cream, Font = new Font("Segoe UI", 10f, FontStyle.Bold), Cursor = Cursors.Hand
            };
            var subtitle = new Label
            {
                Text = sub, Location = new Point(61, 28), Size = new Size(panel.Width - 60 - 250, 18), AutoEllipsis = true, UseMnemonic = false,
                ForeColor = Theme.Muted, BackColor = Theme.Cream, Font = new Font("Segoe UI", 8.5f), Cursor = Cursors.Hand
            };
            title.Click += (s, e) => row.Toggle.Checked = !row.Toggle.Checked;
            subtitle.Click += (s, e) => row.Toggle.Checked = !row.Toggle.Checked;
            row.Volume = new TrackBar
            {
                Minimum = 0, Maximum = 200, Value = 100, TickStyle = TickStyle.None, AutoSize = false, Height = 26,
                Location = new Point(panel.Width - 244, 8), Width = 140, BackColor = Theme.Cream
            };
            new ToolTip().SetToolTip(row.Volume, "Volume (0-200%)");
            row.Meter = new LevelMeter { Location = new Point(panel.Width - 98, 22), Width = 92 };

            bool on = defaultOn;
            string val;
            if (settings.TryGetValue("src:" + key, out val))
            {
                var parts = val.Split('|');
                on = parts[0] == "1";
                int v;
                if (parts.Length > 1 && int.TryParse(parts[1], out v)) row.Volume.Value = Math.Max(0, Math.Min(200, v));
            }
            row.Toggle.Checked = on;
            row.Toggle.CheckedChanged += (s, e) =>
            {
                if (loading) return;
                SaveSettings();
                if (mixer.Running) Restart();
            };
            row.Volume.ValueChanged += (s, e) => { if (row.Live != null) row.Live.Volume = row.Volume.Value / 100f; };

            panel.Controls.Add(row.Toggle);
            panel.Controls.Add(title);
            panel.Controls.Add(subtitle);
            panel.Controls.Add(row.Volume);
            panel.Controls.Add(row.Meter);
            list.Controls.Add(panel);
            rows.Add(row);
        }

        void UpdateBanner()
        {
            if (outputBox.Items.Count > 0 && HasCable())
            {
                banner.BackColor = Theme.Glow;
                bannerText.Text = "Fake mic ready. In Discord set Input Device to \"CABLE Output\".";
                bannerAction.Text = "Copy name";
            }
            else
            {
                banner.BackColor = Theme.Caramel;
                bannerText.Text = "One-time setup: install the free VB-CABLE driver (it's the fake mic).";
                bannerAction.Text = "Get VB-CABLE →";
            }
        }

        // ================= run =================

        void StartMixer()
        {
            var sel = outputBox.SelectedItem as AudioDeviceInfo;
            if (sel == null) { SetStatus("No output device found."); return; }

            liveRows.Clear();
            var cfgs = new List<SourceConfig>();
            foreach (var r in rows)
            {
                r.Live = null;
                r.Meter.Value = 0;
                if (!r.Toggle.Checked) continue;
                r.Live = new SourceConfig
                {
                    Id = r.Id, App = r.App, Name = r.Name, Loopback = r.Kind == SourceKind.Device, Volume = r.Volume.Value / 100f
                };
                cfgs.Add(r.Live);
                liveRows.Add(r);
            }
            if (cfgs.Count == 0) { SetStatus("Turn on at least one thing first."); SetRunning(false); return; }

            SaveSettings();
            mixer.MasterVolume = masterVol.Value / 100f;
            mixer.Start(cfgs, sel.Id);
            SetRunning(true);
        }

        void StopMixer()
        {
            mixer.Stop();
            SetRunning(false);
            SetStatus("Stopped. Floppa is resting.");
        }

        void Restart()
        {
            mixer.Stop();
            StartMixer();
        }

        void SetRunning(bool on)
        {
            goButton.Text = on ? "■  STOP" : "START";
            goButton.BackColor = on ? Theme.Live : Theme.Mid;
            if (!on) foreach (var r in rows) { r.Live = null; r.Meter.Value = 0; }
        }

        void UpdateMeters()
        {
            if (!mixer.Running) { masterMeter.Value *= 0.7f; return; }
            var lv = mixer.TakeLevels();
            for (int i = 0; i < liveRows.Count && i < lv.Length; i++)
                liveRows[i].Meter.Value = Math.Max(Shape(lv[i]), liveRows[i].Meter.Value * 0.8f);
            if (lv.Length > 0) masterMeter.Value = Math.Max(Shape(lv[lv.Length - 1]), masterMeter.Value * 0.8f);
        }

        static float Shape(float peak)
        {
            if (peak <= 0.0001f) return 0f;
            double db = 20 * Math.Log10(peak);   // -60..0 dB -> 0..1
            return (float)Math.Max(0, (db + 60) / 60);
        }

        void SetStatus(string s) { status.Text = s; }

        void UI(Action a)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(a); } catch (InvalidOperationException) { }
        }

        // ================= settings =================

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
                }
                d["any"] = "1";
            }
            catch { }
            return d;
        }

        void SaveSettings()
        {
            try
            {
                // keep remembered sources that aren't in the list right now (unplugged device, hidden advanced rows)
                var merged = new Dictionary<string, string>(settings);
                merged.Remove("any");
                var sel = outputBox.SelectedItem as AudioDeviceInfo;
                if (sel != null) merged["out"] = sel.Id;
                merged["master"] = masterVol.Value.ToString();
                merged["autostart"] = autoStart.Checked ? "1" : "0";
                foreach (var r in rows) merged["src:" + r.Key] = (r.Toggle.Checked ? "1" : "0") + "|" + r.Volume.Value;
                Directory.CreateDirectory(Path.GetDirectoryName(settingsPath));
                var lines = new List<string>();
                foreach (var kv in merged) lines.Add(kv.Key + "=" + kv.Value);
                File.WriteAllLines(settingsPath, lines.ToArray());
                settings = merged;
                settings["any"] = "1";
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
