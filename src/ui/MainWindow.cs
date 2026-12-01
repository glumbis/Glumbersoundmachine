// GlumberLordSoundCombine - WPF user interface.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace GlumberLord
{
    static class Program
    {
        public const string Version = "1.3.1";
        public static readonly string SafeGraphicsFlag = System.IO.Path.Combine(Log.Dir, "safe-graphics");

        [STAThread]
        static void Main()
        {
            Thread.CurrentThread.Name = "UI";
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                Log.Crash("fatal", e.ExceptionObject);
                try { MessageBox.Show("GlumberLordSoundCombine hit an error it couldn't recover from and has to close.\n\nDetails were saved to:\n" + Log.FilePath, "GlumberLordSoundCombine", MessageBoxButton.OK, MessageBoxImage.Error); } catch { }
            };
            if (File.Exists(SafeGraphicsFlag)) RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
            ThreadPool.QueueUserWorkItem(_ => Log.Write("==== start ====\r\n" + Log.Environment(Version) + (File.Exists(SafeGraphicsFlag) ? "safe graphics: on\r\n" : "")));
            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            app.DispatcherUnhandledException += (s, e) =>
            {
                Log.Crash("UI", e.Exception);
                e.Handled = true;
                string m = e.Exception.ToString();
                if (m.Contains("UCEERR") || m.Contains("RenderThread") || m.Contains("0x88980406") || m.Contains("0x8898009B"))
                {
                    // graphics driver gave up: come back in software rendering
                    try { File.WriteAllText(SafeGraphicsFlag, "1"); } catch { }
                    try { Process.Start(System.Reflection.Assembly.GetExecutingAssembly().Location); } catch { }
                    Environment.Exit(0);
                }
                var w = app.MainWindow as MainWindow;
                if (w != null) w.Notify("Oops, something glitched. It's saved in the log (Settings 2192 Troubleshooting). Floppa kept the app alive.");
            };
            app.Resources.MergedDictionaries.Add((ResourceDictionary)LoadXaml("Theme.xaml"));
            app.Resources["FloppaFace"] = Img("floppa-face.png");
            app.Resources["Glumbus"] = Img("glumbus.png");
            app.Resources["Floppa"] = Img("floppa.jpg");
            app.Run(new MainWindow());
        }

        public static Stream Res(string name)
        {
            return Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
        }

        public static object LoadXaml(string name)
        {
            using (var s = Res(name)) return XamlReader.Load(s);
        }

        public static BitmapImage Img(string name)
        {
            var bi = new BitmapImage();
            using (var s = Res(name))
            {
                bi.BeginInit();
                bi.StreamSource = s;
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.EndInit();
            }
            bi.Freeze();
            return bi;
        }
    }

    enum SourceKind { Input, App, Device }

    class Row
    {
        public SourceKind Kind;
        public string Key, Id, App, Name;
        public Border Card, Details;
        public CheckBox Switch, Nc;
        public Slider Volume;
        public Border MeterFill;
        public double Level;
        public SourceConfig Live;
    }

    public class MainWindow : Window
    {
        static readonly Color SurfaceC = Color.FromRgb(0x27, 0x19, 0x10);
        static readonly Color SurfaceHoverC = Color.FromRgb(0x30, 0x20, 0x15);
        const double MeterWidth = 56;

        readonly Mixer mixer = new Mixer();
        readonly List<Row> rows = new List<Row>();
        readonly List<Row> liveRows = new List<Row>();
        readonly List<AudioDeviceInfo> outputs = new List<AudioDeviceInfo>();
        readonly Dictionary<string, ImageSource> iconCache = new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);
        readonly string settingsPath = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GlumberLordSoundCombine", "settings.txt");
        readonly bool appsSupported = AppCapture.Supported;
        readonly DispatcherTimer restartTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(160) };
        readonly DispatcherTimer pollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        readonly DispatcherTimer toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.6) };

        Dictionary<string, string> settings = new Dictionary<string, string>();
        string selectedOutput;
        string signature = "";
        bool loading, live, advancedOpen, sheetOpen, pickerOpen;
        double masterLevel;

        readonly Grid root;
        Grid body, powerButton;
        Canvas wallpaper;
        ScaleTransform rootScale, powerScale, glowScale, faceScale;
        RotateTransform ringSpin, chevronRotate;
        Ellipse glow, ring, faceDim;
        Border powerBadge, micChip, micChipIconBg, dim, sheet, toast;
        TextBlock powerIcon, stateText, stateSub, micChipIcon, micChipTitle, micChipSub, masterText, toastText, versionText;
        Button micChipAction;
        StackPanel voiceList, appList, deviceList, outputList;
        StackPanel pickerList;
        CheckBox earrapeToggle;
        TranslateTransform faceShake;
        Brush glowNormal;
        bool earrape;
        readonly Random shakeRnd = new Random();
        Border picker;
        TranslateTransform pickerY;
        Slider masterSlider;
        CheckBox autoStart;
        TranslateTransform sheetX, toastY;

        public MainWindow()
        {
            Title = "GlumberLordSoundCombine";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.CanMinimize;
            Width = 468;
            Height = Math.Min(846, SystemParameters.WorkArea.Height - 20);
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Icon = (ImageSource)Application.Current.Resources["FloppaFace"];
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            root = (Grid)Program.LoadXaml("MainWindow.xaml");
            Content = root;
            Wire();

            mixer.Message += m => Dispatcher.BeginInvoke(new Action(() => { if (!m.StartsWith("Live!")) ShowToast(m); }));
            mixer.Failed += m => Dispatcher.BeginInvoke(new Action(() => { ShowToast("Stopped: " + m); SetLive(false); }));
            restartTimer.Tick += (s, e) => { restartTimer.Stop(); if (live) StartMixer(); };
            pollTimer.Tick += (s, e) => { if (IsActive) PollInBackground(); };
            toastTimer.Tick += (s, e) => { toastTimer.Stop(); HideToast(); };
            CompositionTarget.Rendering += OnFrame;

            settings = LoadSettings();
            RefreshSources(true);

            Loaded += (s, e) =>
            {
                BuildWallpaper();
                Animate(root, UIElement.OpacityProperty, 1, 380);
                Animate(rootScale, ScaleTransform.ScaleXProperty, 1, 420);
                Animate(rootScale, ScaleTransform.ScaleYProperty, 1, 420);
                pollTimer.Start();
                string au;
                if (settings.TryGetValue("autostart", out au) && au == "1") GoLive();
            };
            Activated += (s, e) => PollInBackground();
        }

        T F<T>(string name) where T : class { return root.FindName(name) as T; }

        void Wire()
        {
            body = F<Grid>("Body");
            wallpaper = F<Canvas>("Wallpaper");
            rootScale = F<ScaleTransform>("RootScale");
            powerButton = F<Grid>("PowerButton");
            powerScale = F<ScaleTransform>("PowerScale");
            glowScale = F<ScaleTransform>("GlowScale");
            faceScale = F<ScaleTransform>("FaceScale");
            faceShake = F<TranslateTransform>("FaceShake");
            earrapeToggle = F<CheckBox>("EarrapeToggle");
            ringSpin = F<RotateTransform>("RingSpin");
            chevronRotate = F<RotateTransform>("ChevronRotate");
            glow = F<Ellipse>("Glow");
            ring = F<Ellipse>("Ring");
            faceDim = F<Ellipse>("FaceDim");
            powerBadge = F<Border>("PowerBadge");
            powerIcon = F<TextBlock>("PowerIcon");
            stateText = F<TextBlock>("StateText");
            stateSub = F<TextBlock>("StateSub");
            micChip = F<Border>("MicChip");
            micChipIconBg = F<Border>("MicChipIconBg");
            micChipIcon = F<TextBlock>("MicChipIcon");
            micChipTitle = F<TextBlock>("MicChipTitle");
            micChipSub = F<TextBlock>("MicChipSub");
            micChipAction = F<Button>("MicChipAction");
            voiceList = F<StackPanel>("VoiceList");
            appList = F<StackPanel>("AppList");
            deviceList = F<StackPanel>("DeviceList");
            outputList = F<StackPanel>("OutputList");
            masterSlider = F<Slider>("MasterSlider");
            masterText = F<TextBlock>("MasterText");
            autoStart = F<CheckBox>("AutoStart");
            dim = F<Border>("Dim");
            sheet = F<Border>("Sheet");
            sheetX = F<TranslateTransform>("SheetX");
            picker = F<Border>("Picker");
            pickerY = F<TranslateTransform>("PickerY");
            pickerList = F<StackPanel>("PickerList");
            toast = F<Border>("Toast");
            toastY = F<TranslateTransform>("ToastY");
            toastText = F<TextBlock>("ToastText");
            versionText = F<TextBlock>("VersionText");
            versionText.Text = "GlumberLordSoundCombine " + Program.Version;

            body.SizeChanged += (s, e) => body.Clip = new RectangleGeometry(new Rect(body.RenderSize), 20, 20);
            F<Grid>("TitleBar").MouseLeftButtonDown += (s, e) =>
            {
                // DragMove throws if the button is already up (touch, pen, very quick clicks)
                if (e.ClickCount == 1 && e.LeftButton == MouseButtonState.Pressed) try { DragMove(); } catch (InvalidOperationException) { }
            };
            F<Button>("CloseButton").Click += (s, e) => Close();
            F<Button>("MinButton").Click += (s, e) => WindowState = WindowState.Minimized;
            F<Button>("SettingsButton").Click += (s, e) => OpenSheet(true);
            F<Button>("SheetClose").Click += (s, e) => OpenSheet(false);
            dim.MouseLeftButtonDown += (s, e) => { OpenSheet(false); OpenPicker(false); };
            F<Button>("AddAppButton").Click += (s, e) => OpenPicker(true);
            F<Button>("PickerClose").Click += (s, e) => OpenPicker(false);

            powerButton.MouseEnter += (s, e) => Pop(powerScale, 1.04);
            powerButton.MouseLeave += (s, e) => Pop(powerScale, 1.0);
            powerButton.MouseLeftButtonDown += (s, e) => Pop(powerScale, 0.94);
            powerButton.MouseLeftButtonUp += (s, e) =>
            {
                Pop(powerScale, powerButton.IsMouseOver ? 1.04 : 1.0);
                if (live) GoOff(); else GoLive();
            };

            micChipAction.Click += (s, e) =>
            {
                if (HasCable())
                {
                    try { Clipboard.SetText("CABLE Output (VB-Audio Virtual Cable)"); ShowToast("Copied \"CABLE Output\". Paste it into Discord's Input Device search."); }
                    catch { ShowToast("In Discord pick: CABLE Output (VB-Audio Virtual Cable)"); }
                }
                else Open("https://vb-audio.com/Cable/");
            };

            earrapeToggle.Checked += (s, e) => SetEarrape(true);
            earrapeToggle.Unchecked += (s, e) => SetEarrape(false);
            SourceInitialized += (s, e) => RegisterEarrapeHotkey();

            F<Button>("AdvancedToggle").Click += (s, e) =>
            {
                advancedOpen = !advancedOpen;
                deviceList.Visibility = advancedOpen ? Visibility.Visible : Visibility.Collapsed;
                Animate(chevronRotate, RotateTransform.AngleProperty, advancedOpen ? 90 : 0, 200);
            };

            masterSlider.ValueChanged += (s, e) =>
            {
                masterText.Text = (int)masterSlider.Value + "%";
                mixer.MasterVolume = (float)(masterSlider.Value / 100);
                if (!loading) SaveSettingsSoon();
            };
            autoStart.Checked += (s, e) => { if (!loading) SaveSettings(); };
            autoStart.Unchecked += (s, e) => { if (!loading) SaveSettings(); };
            F<Button>("OpenDiscordConnections").Click += (s, e) => Open("discord://");
            F<Button>("WebsiteLink").Click += (s, e) => Open("https://glumbis.github.io/Glumbersoundmachine/");
            F<Button>("LicenseLink").Click += (s, e) => ShowLicenses();
            F<Button>("CopyDebug").Click += (s, e) => CopyDebugInfo();
            F<Button>("OpenLogs").Click += (s, e) => { try { System.IO.Directory.CreateDirectory(Log.Dir); } catch { } Open(Log.Dir); };
            var safe = F<CheckBox>("SafeGraphics");
            safe.IsChecked = File.Exists(Program.SafeGraphicsFlag);
            RoutedEventHandler safeChanged = (s, e) =>
            {
                try
                {
                    if (safe.IsChecked == true) File.WriteAllText(Program.SafeGraphicsFlag, "1");
                    else if (File.Exists(Program.SafeGraphicsFlag)) File.Delete(Program.SafeGraphicsFlag);
                    ShowToast("Saved. Restart the app to apply it.");
                }
                catch (Exception ex) { ShowToast("Couldn't save: " + ex.Message); }
            };
            safe.Checked += safeChanged;
            safe.Unchecked += safeChanged;
        }

        // =================== sources ===================

        static bool IsCable(string name)
        {
            string n = name.ToLowerInvariant();
            return n.Contains("cable") || n.Contains("vb-audio") || n.Contains("voicemeeter");
        }

        bool HasCable()
        {
            var o = outputs.FirstOrDefault(d => d.Id == selectedOutput);
            return o != null && IsCable(o.Name);
        }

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
            catch (Exception ex) { ShowToast("Couldn't list audio devices: " + ex.Message); return; }

            var runningApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in Process.GetProcesses()) { try { runningApps.Add(p.ProcessName); } catch { } finally { p.Dispose(); } }
            apps = MergeApps(apps, SavedApps());
            string sigNow = Signature(inputs, outs, apps);
            if (!force && sigNow == signature) return;
            signature = sigNow;

            if (rows.Count > 0) SaveSettings();
            settings = LoadSettings();
            loading = true;
            bool firstRun = !settings.ContainsKey("any");
            string defMic = Wasapi.DefaultDeviceId(EDataFlow.Capture, ERole.Communications);

            rows.Clear();
            voiceList.Children.Clear();
            appList.Children.Clear();
            deviceList.Children.Clear();

            foreach (var d in inputs)
                if (!IsCable(d.Name))
                {
                    bool micLike = LooksLikeMic(d.Name);
                    AddRow(voiceList, SourceKind.Input, "M|" + d.Id, d.Id, null, d.Name,
                        micLike ? "Microphone" : "Line in / instrument", micLike ? "" : "", null,
                        firstRun && d.Id == defMic, micLike);
                }
            if (voiceList.Children.Count == 0) voiceList.Children.Add(Empty("No microphones or inputs found."));

            if (!appsSupported) appList.Children.Add(Empty("Capturing a single app needs Windows 11."));
            else
            {
                foreach (var a in apps)
                    AddRow(appList, SourceKind.App, "A|" + a.ToLowerInvariant(), null, a, AppCapture.Describe(a),
                        runningApps.Contains(a) ? "Only this app's sound" : "Not running · connects when it starts", "", AppIcon(a), firstRun && a.ToLowerInvariant() == "spotify", false);
                if (apps.Count == 0) appList.Children.Add(Empty("Apps pop up here when they play. Or tap Add app to pick any open app."));
            }

            foreach (var d in outs)
                if (!IsCable(d.Name))
                    AddRow(deviceList, SourceKind.Device, "L|" + d.Id, d.Id, null, d.Name,
                        "Everything it plays, incl. Discord voices", "", null, false, false);
            bool anyDeviceOn = rows.Exists(r => r.Kind == SourceKind.Device && r.Switch.IsChecked == true);
            if (anyDeviceOn && !advancedOpen)
            {
                advancedOpen = true;
                deviceList.Visibility = Visibility.Visible;
                chevronRotate.Angle = 90;
            }

            // output
            outputs.Clear();
            outputs.AddRange(outs);
            string savedOut;
            settings.TryGetValue("out", out savedOut);
            var pick = outs.FirstOrDefault(d => d.Id == savedOut)
                    ?? outs.FirstOrDefault(d => IsCable(d.Name) && d.Name.ToLowerInvariant().Contains("input"))
                    ?? outs.FirstOrDefault(d => IsCable(d.Name))
                    ?? outs.FirstOrDefault();
            selectedOutput = pick == null ? null : pick.Id;
            BuildOutputList();

            string mv;
            int iv;
            masterSlider.Value = settings.TryGetValue("master", out mv) && int.TryParse(mv, out iv) ? Math.Max(0, Math.Min(200, iv)) : 100;
            masterText.Text = (int)masterSlider.Value + "%";
            string au;
            autoStart.IsChecked = settings.TryGetValue("autostart", out au) && au == "1";
            loading = false;

            UpdateMicChip();
            UpdateStateText();
            if (live) StartMixer();
        }

        static bool LooksLikeMic(string name)
        {
            string n = name.ToLowerInvariant();
            return n.Contains("mic") || n.Contains("headset") || n.Contains("webcam") || n.Contains("camera") || n.Contains("array");
        }

        static string Pretty(string proc)
        {
            if (string.IsNullOrEmpty(proc)) return proc;
            return char.ToUpperInvariant(proc[0]) + proc.Substring(1);
        }

        ImageSource AppIcon(string app)
        {
            ImageSource img;
            lock (iconCache) if (iconCache.TryGetValue(app, out img)) return img;
            img = LoadIcon(app);
            if (img != null) lock (iconCache) iconCache[app] = img;
            return img;
        }

        /// <summary>Thread-safe: extracts and freezes an app's icon (null if not possible).</summary>
        static ImageSource LoadIcon(string app)
        {
            try
            {
                string path = AppCapture.GetExePath(app);
                if (path == null) return null;
                using (var ico = System.Drawing.Icon.ExtractAssociatedIcon(path))
                {
                    if (ico == null) return null;
                    var bs = Imaging.CreateBitmapSourceFromHIcon(ico.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    bs.Freeze();
                    return bs;
                }
            }
            catch { return null; }
        }

        // ---- background refresh: enumerate devices/apps off the UI thread, rebuild only on change ----
        volatile bool polling;

        void PollInBackground()
        {
            if (polling || sheetOpen || pickerOpen) return;
            polling = true;
            var saved = SavedApps();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string sig = null;
                try
                {
                    var inputs = Wasapi.ListDevices(EDataFlow.Capture);
                    var outs = Wasapi.ListDevices(EDataFlow.Render);
                    var apps = appsSupported ? AppCapture.ListAudioApps() : new List<string>();
                    sig = Signature(inputs, outs, MergeApps(apps, saved));
                }
                catch (Exception ex) { Log.Crash("background refresh", ex); }
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    polling = false;
                    if (sig != null && sig != signature) RefreshSources(true);
                }));
            });
        }

        List<string> SavedApps()
        {
            var list = new List<string>();
            foreach (var kv in settings)
                if (kv.Key.StartsWith("src:A|") && kv.Value.StartsWith("1")) list.Add(kv.Key.Substring(6));
            return list;
        }

        static List<string> MergeApps(List<string> apps, List<string> saved)
        {
            var all = new List<string>(apps);
            foreach (var name in saved)
                if (!all.Exists(a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase))) all.Add(name);
            all.Sort(StringComparer.OrdinalIgnoreCase);
            return all;
        }

        static string Signature(List<AudioDeviceInfo> inputs, List<AudioDeviceInfo> outs, List<string> apps)
        {
            var sig = new StringBuilder();
            foreach (var d in inputs) sig.Append(d.Id).Append(';');
            foreach (var d in outs) sig.Append(d.Id).Append(';');
            foreach (var a in apps) sig.Append(a.ToLowerInvariant()).Append(';');
            return sig.ToString();
        }

        UIElement Empty(string text)
        {
            var b = new Border
            {
                CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 12, 14, 12), Margin = new Thickness(0, 0, 0, 8),
                BorderBrush = Res("Line"), BorderThickness = new Thickness(1)
            };
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(new Image { Source = (ImageSource)Obj("Glumbus"), Height = 30, Margin = new Thickness(0, 0, 12, 0), Opacity = 0.85 });
            sp.Children.Add(new TextBlock { Text = text, Foreground = Res("Muted"), FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxWidth = 300, VerticalAlignment = VerticalAlignment.Center });
            b.Child = sp;
            return b;
        }

        void AddRow(StackPanel list, SourceKind kind, string key, string id, string app, string name, string sub,
                    string glyph, ImageSource icon, bool defaultOn, bool ncDefault)
        {
            var row = new Row { Kind = kind, Key = key, Id = id, App = app, Name = name };
            var card = new Border
            {
                CornerRadius = new CornerRadius(14), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 0, 0, 8),
                Background = new SolidColorBrush(SurfaceC)
            };
            row.Card = card;
            var stack = new StackPanel();
            card.Child = stack;

            // --- top line: avatar, name, switch ---
            var top = new Grid { Background = Brushes.Transparent, Cursor = Cursors.Hand };
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var avatar = new Border { Width = 36, Height = 36, CornerRadius = new CornerRadius(18), Background = Res("Surface2") };
            if (icon != null) avatar.Child = new Image { Source = icon, Width = 22, Height = 22 };
            else avatar.Child = new TextBlock
            {
                Text = glyph, FontFamily = (FontFamily)Obj("Icons"), FontSize = 15, Foreground = Res("Accent"),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
            top.Children.Add(avatar);

            var texts = new StackPanel { Margin = new Thickness(12, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            texts.Children.Add(new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, FontSize = 13.5, TextTrimming = TextTrimming.CharacterEllipsis });
            texts.Children.Add(new TextBlock { Text = sub, Foreground = Res("Muted"), FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 0) });
            Grid.SetColumn(texts, 1);
            top.Children.Add(texts);

            row.Switch = new CheckBox { Style = (Style)Obj("Switch") };
            Grid.SetColumn(row.Switch, 2);
            top.Children.Add(row.Switch);
            top.MouseLeftButtonUp += (s, e) => { if (!row.Switch.IsMouseOver) row.Switch.IsChecked = row.Switch.IsChecked != true; };
            stack.Children.Add(top);

            // --- details (shown when on) ---
            var details = new StackPanel { Margin = new Thickness(48, 10, 0, 0) };
            var volLine = new Grid();
            volLine.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            volLine.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            volLine.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            volLine.Children.Add(new TextBlock
            {
                Text = "", FontFamily = (FontFamily)Obj("Icons"), FontSize = 13, Foreground = Res("Muted"), VerticalAlignment = VerticalAlignment.Center
            });
            row.Volume = new Slider { Style = (Style)Obj("Slim"), Minimum = 0, Maximum = 200, Value = 100, Margin = new Thickness(10, 0, 12, 0), ToolTip = "Volume" };
            Grid.SetColumn(row.Volume, 1);
            volLine.Children.Add(row.Volume);
            var meter = new Grid { Width = MeterWidth, Height = 6, VerticalAlignment = VerticalAlignment.Center };
            meter.Children.Add(new Border { CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(Color.FromRgb(0x4A, 0x33, 0x24)) });
            row.MeterFill = new Border
            {
                CornerRadius = new CornerRadius(3), Width = 0, HorizontalAlignment = HorizontalAlignment.Left,
                Background = new LinearGradientBrush(Color.FromRgb(0xE9, 0xA7, 0x5A), Color.FromRgb(0xFF, 0xD3, 0x8A), 0)
            };
            meter.Children.Add(row.MeterFill);
            Grid.SetColumn(meter, 2);
            volLine.Children.Add(meter);
            details.Children.Add(volLine);

            if (kind == SourceKind.Input)
            {
                var nc = new Grid { Margin = new Thickness(0, 10, 0, 0) };
                var t = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 50, 0) };
                t.Children.Add(new TextBlock { Text = "Noise cancellation", FontSize = 12.5, FontWeight = FontWeights.SemiBold });
                t.Children.Add(new TextBlock
                {
                    Text = Rnnoise.Available ? "AI removes keyboard, fans and hum. Off for guitars." : "Unavailable: " + Rnnoise.Error,
                    FontSize = 11, Foreground = Res("Muted"), TextWrapping = TextWrapping.Wrap
                });
                nc.Children.Add(t);
                row.Nc = new CheckBox { Style = (Style)Obj("Switch"), HorizontalAlignment = HorizontalAlignment.Right, IsEnabled = Rnnoise.Available };
                nc.Children.Add(row.Nc);
                details.Children.Add(nc);
            }
            if (kind == SourceKind.App && app != null && app.ToLowerInvariant() == "spotify")
            {
                var tip = new Button { Style = (Style)Obj("Link"), Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
                tip.Content = new TextBlock { Text = "Spotify pausing by itself? Here's the fix →", FontSize = 11.5 };
                tip.Click += (s, e) => OpenSheet(true);
                details.Children.Add(tip);
            }
            if (kind == SourceKind.Device)
                details.Children.Add(new TextBlock
                {
                    Text = "Friends will hear themselves if Discord plays on this device.", FontSize = 11, Foreground = Res("Warn"),
                    Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap
                });

            row.Details = new Border { Child = details, ClipToBounds = true, Height = 0, Opacity = 0 };
            stack.Children.Add(row.Details);

            // --- restore settings ---
            bool on = defaultOn, ncOn = ncDefault;
            string val;
            if (settings.TryGetValue("src:" + key, out val))
            {
                var parts = val.Split('|');
                on = parts[0] == "1";
                int v;
                if (parts.Length > 1 && int.TryParse(parts[1], out v)) row.Volume.Value = Math.Max(0, Math.Min(200, v));
            }
            if (settings.TryGetValue("nc:" + key, out val)) ncOn = val == "1";
            row.Switch.IsChecked = on;
            if (row.Nc != null) row.Nc.IsChecked = ncOn && Rnnoise.Available;
            if (on) ExpandNow(row);

            // --- behaviour ---
            row.Switch.Checked += (s, e) => OnRowToggled(row, true);
            row.Switch.Unchecked += (s, e) => OnRowToggled(row, false);
            row.Volume.ValueChanged += (s, e) =>
            {
                if (row.Live != null) row.Live.Volume = (float)(row.Volume.Value / 100);
                if (!loading) SaveSettingsSoon();
            };
            if (row.Nc != null)
            {
                RoutedEventHandler ncChanged = (s, e) =>
                {
                    if (row.Live != null) row.Live.NoiseCancel = row.Nc.IsChecked == true;
                    if (!loading) SaveSettings();
                };
                row.Nc.Checked += ncChanged;
                row.Nc.Unchecked += ncChanged;
            }
            card.MouseEnter += (s, e) => ((SolidColorBrush)card.Background).BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(SurfaceHoverC, Dur(150)));
            card.MouseLeave += (s, e) => ((SolidColorBrush)card.Background).BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(SurfaceC, Dur(200)));

            // entrance
            card.Opacity = 0;
            card.RenderTransform = new TranslateTransform(0, 8);
            int delay = rows.Count * 35;
            Animate(card, UIElement.OpacityProperty, 1, 300, delay);
            Animate(card.RenderTransform, TranslateTransform.YProperty, 0, 340, delay);

            list.Children.Add(card);
            rows.Add(row);
        }

        double DetailsHeight(Row row)
        {
            var c = (FrameworkElement)row.Details.Child;
            c.Measure(new Size(330, double.PositiveInfinity));
            return c.DesiredSize.Height;
        }

        void ExpandNow(Row row)
        {
            row.Details.Height = DetailsHeight(row);
            row.Details.Opacity = 1;
        }

        void OnRowToggled(Row row, bool on)
        {
            Animate(row.Details, HeightProperty, on ? DetailsHeight(row) : 0, 260);
            Animate(row.Details, UIElement.OpacityProperty, on ? 1 : 0, on ? 320 : 160);
            if (loading) return;
            SaveSettings();
            UpdateStateText();
            if (live) { restartTimer.Stop(); restartTimer.Start(); }
        }

        void BuildOutputList()
        {
            outputList.Children.Clear();
            foreach (var d in outputs)
            {
                var dev = d;
                bool sel = d.Id == selectedOutput;
                var b = new Border
                {
                    CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 0, 0, 6), Cursor = Cursors.Hand,
                    Background = sel ? Res("AccentSoft") : Res("Surface2"), BorderBrush = sel ? Res("Accent") : Brushes.Transparent, BorderThickness = new Thickness(1)
                };
                var g = new Grid();
                g.Children.Add(new TextBlock
                {
                    Text = d.Name, FontSize = 12.5, FontWeight = sel ? FontWeights.SemiBold : FontWeights.Normal,
                    TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 24, 0), VerticalAlignment = VerticalAlignment.Center
                });
                if (sel) g.Children.Add(new TextBlock
                {
                    Text = "", FontFamily = (FontFamily)Obj("Icons"), Foreground = Res("Accent"), FontSize = 12,
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center
                });
                b.Child = g;
                b.MouseLeftButtonUp += (s, e) =>
                {
                    selectedOutput = dev.Id;
                    BuildOutputList();
                    UpdateMicChip();
                    SaveSettings();
                    if (live) StartMixer();
                };
                outputList.Children.Add(b);
            }
        }

        void UpdateMicChip()
        {
            if (HasCable())
            {
                micChipIconBg.Background = Res("GoodSoft");
                micChipIcon.Text = "";
                micChipIcon.Foreground = Res("Good");
                micChipTitle.Text = "Discord mic ready";
                micChipSub.Text = "In Discord pick Input Device: CABLE Output";
                micChipAction.Content = "Copy name";
            }
            else
            {
                micChipIconBg.Background = Res("AccentSoft");
                micChipIcon.Text = "";
                micChipIcon.Foreground = Res("Warn");
                micChipTitle.Text = "One-time setup needed";
                micChipSub.Text = "Install free VB-CABLE: it becomes your Discord mic";
                micChipAction.Content = "Get it";
            }
        }

        // =================== live ===================

        void GoLive()
        {
            if (!rows.Exists(r => r.Switch.IsChecked == true)) { ShowToast("Turn on your mic or an app first."); return; }
            if (selectedOutput == null) { ShowToast("No output device found."); return; }
            SetLive(true);
            StartMixer();
        }

        void GoOff()
        {
            restartTimer.Stop();
            mixer.Stop();
            SetLive(false);
        }

        void StartMixer()
        {
            mixer.Stop();
            liveRows.Clear();
            var cfgs = new List<SourceConfig>();
            foreach (var r in rows)
            {
                r.Live = null;
                if (r.Switch.IsChecked != true) continue;
                r.Live = new SourceConfig
                {
                    Id = r.Id, App = r.App, Name = r.Name, Loopback = r.Kind == SourceKind.Device,
                    Volume = (float)(r.Volume.Value / 100), NoiseCancel = r.Nc != null && r.Nc.IsChecked == true
                };
                cfgs.Add(r.Live);
                liveRows.Add(r);
            }
            UpdateStateText();
            if (cfgs.Count == 0) return; // stays "live" but silent until something is switched on
            mixer.MasterVolume = (float)(masterSlider.Value / 100);
            mixer.Start(cfgs, selectedOutput);
        }

        void SetLive(bool on)
        {
            live = on;
            Animate(faceDim, UIElement.OpacityProperty, on ? 0 : 1, 400);
            Animate(glow, UIElement.OpacityProperty, on ? 1 : 0, 500);
            powerBadge.Background = on ? Res("Accent") : Res("Surface2");
            powerIcon.Foreground = on ? Res("AccentText") : Res("Text");
            if (on)
            {
                ring.Stroke = RingBrush();
                ringSpin.BeginAnimation(RotateTransform.AngleProperty,
                    new DoubleAnimation(0, 360, TimeSpan.FromSeconds(2.4)) { RepeatBehavior = RepeatBehavior.Forever });
            }
            else
            {
                ringSpin.BeginAnimation(RotateTransform.AngleProperty, null);
                ring.Stroke = Res("Line");
                foreach (var r in rows) { r.Live = null; r.Level = 0; r.MeterFill.Width = 0; }
            }
            UpdateStateText();
        }

        void UpdateStateText()
        {
            int n = rows.Count(r => r.Switch.IsChecked == true);
            string title = live ? (earrape ? "EARRAPE" : "Live") : "Off";
            string sub = live
                ? (n == 0 ? "Nothing switched on yet" : "Discord hears " + n + (n == 1 ? " source" : " sources"))
                : "Tap floppa to go live";
            if (stateText.Text != title)
            {
                stateText.Text = title;
                stateText.Foreground = live ? (earrape ? new SolidColorBrush(Color.FromRgb(0xFF, 0x6A, 0x4A)) : Res("Accent")) : Res("Text");
                stateText.Opacity = 0;
                Animate(stateText, UIElement.OpacityProperty, 1, 300);
            }
            stateSub.Text = sub;
        }

        bool frameErrorLogged;
        void OnFrame(object sender, EventArgs e)
        {
            try { Frame(); }
            catch (Exception ex) { if (!frameErrorLogged) { frameErrorLogged = true; Log.Crash("frame", ex); } }
        }

        void Frame()
        {
            if (!live || !mixer.Running)
            {
                masterLevel *= 0.85;
                if (faceScale.ScaleX != 1) { faceScale.ScaleX = faceScale.ScaleY = 1; }
                if (faceShake.X != 0) { faceShake.X = faceShake.Y = 0; }
                return;
            }
            var lv = mixer.TakeLevels();
            for (int i = 0; i < liveRows.Count && i < lv.Length; i++)
            {
                var r = liveRows[i];
                r.Level = Math.Max(Shape(lv[i]), r.Level * 0.86);
                r.MeterFill.Width = MeterWidth * r.Level;
            }
            if (lv.Length > 0) masterLevel = Math.Max(Shape(lv[lv.Length - 1]), masterLevel * 0.9);
            glowScale.ScaleX = glowScale.ScaleY = 0.86 + masterLevel * 0.22;
            faceScale.ScaleX = faceScale.ScaleY = 1 + masterLevel * 0.045;
            if (earrape)
            {
                double amp = 2 + masterLevel * 6;
                faceShake.X = (shakeRnd.NextDouble() * 2 - 1) * amp;
                faceShake.Y = (shakeRnd.NextDouble() * 2 - 1) * amp;
            }
        }

        static double Shape(float peak)
        {
            if (peak <= 0.0001f) return 0;
            double db = 20 * Math.Log10(peak);   // -50..0 dB -> 0..1
            return Math.Max(0, Math.Min(1, (db + 50) / 50));
        }

        // =================== earrape ===================

        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        const int HotkeyId = 0x4752;

        void RegisterEarrapeHotkey()
        {
            var h = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(h).AddHook(HotkeyHook);
            // Ctrl+Shift+E, works while you're in a game
            if (!RegisterHotKey(h, HotkeyId, 0x0002 | 0x0004 | 0x4000, 0x45))
                earrapeToggle.ToolTip = "Bass boost + way too much gain. (Ctrl+Shift+E is taken by another app.)";
        }

        IntPtr HotkeyHook(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (msg == 0x0312 && w.ToInt32() == HotkeyId)
            {
                earrapeToggle.IsChecked = earrapeToggle.IsChecked != true;
                handled = true;
            }
            return IntPtr.Zero;
        }

        void SetEarrape(bool on)
        {
            earrape = on;
            mixer.Earrape = on;
            if (glowNormal == null) glowNormal = glow.Fill;
            if (on)
            {
                var red = new RadialGradientBrush();
                red.GradientStops.Add(new GradientStop(Color.FromArgb(0xCC, 0xE2, 0x49, 0x2A), 0.55));
                red.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0xE2, 0x49, 0x2A), 1));
                glow.Fill = red;
            }
            else glow.Fill = glowNormal;
            if (live) ring.Stroke = RingBrush();
            stateText.Text = "";
            UpdateStateText();
            if (on) ShowToast(live ? "EARRAPE ON. Floppa is screaming. Ctrl+Shift+E to stop." : "Earrape armed. It kicks in when you go live.");
            else ShowToast("Earrape off. Peace restored.");
        }

        Brush RingBrush()
        {
            return earrape
                ? new LinearGradientBrush(Color.FromRgb(0xFF, 0x8A, 0x6A), Color.FromArgb(0, 0xE2, 0x49, 0x2A), 0)
                : new LinearGradientBrush(Color.FromRgb(0xFF, 0xD3, 0x8A), Color.FromArgb(0, 0xE9, 0xA7, 0x5A), 0);
        }

        // =================== sheet / toast ===================

        void OpenSheet(bool open)
        {
            sheetOpen = open;
            if (open)
            {
                dim.Visibility = Visibility.Visible;
                sheet.Visibility = Visibility.Visible;
            }
            if (open || !pickerOpen) Animate(dim, UIElement.OpacityProperty, open ? 1 : 0, 250);
            var a = new DoubleAnimation(open ? 0 : 360, Dur(open ? 320 : 240)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            if (!open) a.Completed += (s, e) => { if (!sheetOpen) { sheet.Visibility = Visibility.Collapsed; if (!pickerOpen) dim.Visibility = Visibility.Collapsed; } };
            sheetX.BeginAnimation(TranslateTransform.XProperty, a);
        }

        void OpenPicker(bool open)
        {
            pickerOpen = open;
            if (open)
            {
                BuildPicker();
                dim.Visibility = Visibility.Visible;
                picker.Visibility = Visibility.Visible;
                Animate(dim, UIElement.OpacityProperty, 1, 250);
            }
            else if (!sheetOpen) Animate(dim, UIElement.OpacityProperty, 0, 250);
            var a = new DoubleAnimation(open ? 0 : 560, Dur(open ? 340 : 240)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            if (!open) a.Completed += (s, e) => { if (!pickerOpen) { picker.Visibility = Visibility.Collapsed; if (!sheetOpen) dim.Visibility = Visibility.Collapsed; } };
            pickerY.BeginAnimation(TranslateTransform.YProperty, a);
        }

        void BuildPicker()
        {
            pickerList.Children.Clear();
            pickerList.Children.Add(new TextBlock { Text = "Looking for open apps…", Foreground = Res("Muted"), FontSize = 12, Margin = new Thickness(4, 6, 0, 0) });
            // enumerating processes + icons can be slow: do it off the UI thread
            ThreadPool.QueueUserWorkItem(_ =>
            {
                List<AppCapture.OpenApp> apps = null;
                string error = null;
                var icons = new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    apps = AppCapture.ListOpenApps();
                    foreach (var a in apps)
                    {
                        ImageSource cached;
                        lock (iconCache) iconCache.TryGetValue(a.Process, out cached);
                        icons[a.Process] = cached ?? LoadIcon(a.Process);
                    }
                }
                catch (Exception ex) { error = ex.Message; Log.Crash("app picker", ex); }
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (!pickerOpen) return;
                    lock (iconCache) foreach (var kv in icons) if (kv.Value != null) iconCache[kv.Key] = kv.Value;
                    FillPicker(apps, error);
                }));
            });
        }

        void FillPicker(List<AppCapture.OpenApp> apps, string error)
        {
            pickerList.Children.Clear();
            if (error != null) { pickerList.Children.Add(Empty("Couldn't list apps: " + error)); return; }
            if (apps.Count == 0) pickerList.Children.Add(Empty("No open apps found."));
            int i = 0;
            foreach (var app in apps)
            {
                var a = app;
                string key = "A|" + a.Process.ToLowerInvariant();
                bool added = rows.Exists(r => r.Key == key && r.Switch.IsChecked == true);
                var b = new Border
                {
                    CornerRadius = new CornerRadius(12), Padding = new Thickness(10, 8, 12, 8), Margin = new Thickness(0, 0, 0, 6),
                    Background = new SolidColorBrush(Color.FromRgb(0x34, 0x22, 0x16)), Cursor = added ? Cursors.Arrow : Cursors.Hand
                };
                var g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var icon = AppIcon(a.Process);
                var av = new Border { Width = 32, Height = 32, CornerRadius = new CornerRadius(16), Background = Res("Surface") };
                if (icon != null) av.Child = new Image { Source = icon, Width = 20, Height = 20 };
                else av.Child = new TextBlock { Text = "\uE8D6", FontFamily = (FontFamily)Obj("Icons"), FontSize = 13, Foreground = Res("Accent"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                g.Children.Add(av);
                var name = new TextBlock { Text = a.Display, FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 10, 0) };
                Grid.SetColumn(name, 1);
                g.Children.Add(name);
                var tag = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 2, 8, 3), VerticalAlignment = VerticalAlignment.Center,
                    Background = added ? Res("GoodSoft") : a.Playing ? Res("AccentSoft") : Brushes.Transparent };
                tag.Child = new TextBlock { Text = added ? "Added" : a.Playing ? "Playing" : "Open", FontSize = 11, FontWeight = FontWeights.SemiBold,
                    Foreground = added ? Res("Good") : a.Playing ? Res("Accent") : Res("Muted") };
                Grid.SetColumn(tag, 2);
                g.Children.Add(tag);
                b.Child = g;
                if (!added)
                {
                    var bg = (SolidColorBrush)b.Background;
                    b.MouseEnter += (s, e) => bg.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(Color.FromRgb(0x42, 0x2C, 0x1D), Dur(120)));
                    b.MouseLeave += (s, e) => bg.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(Color.FromRgb(0x34, 0x22, 0x16), Dur(180)));
                    b.MouseLeftButtonUp += (s, e) => AddApp(a);
                }
                b.Opacity = 0;
                Animate(b, UIElement.OpacityProperty, 1, 260, Math.Min(i++, 12) * 25);
                pickerList.Children.Add(b);
            }
        }

        void AddApp(AppCapture.OpenApp a)
        {
            string key = "A|" + a.Process.ToLowerInvariant();
            string old;
            int vol = 100, v;
            if (settings.TryGetValue("src:" + key, out old) && old.Contains("|") && int.TryParse(old.Split('|')[1], out v)) vol = v;
            var existing = rows.Find(r => r.Key == key);
            if (existing != null)
            {
                OpenPicker(false);
                existing.Switch.IsChecked = true;
                ShowToast(a.Display + " switched on.");
                return;
            }
            settings["src:" + key] = "1|" + vol;
            OpenPicker(false);
            RefreshSources(true);
            ShowToast(a.Display + " added." + (a.Playing ? "" : " It joins the mix as soon as it plays."));
        }

        void ShowToast(string text)
        {
            toastText.Text = text;
            Animate(toast, UIElement.OpacityProperty, 1, 220);
            Animate(toastY, TranslateTransform.YProperty, 0, 280);
            toastTimer.Stop();
            toastTimer.Start();
        }

        void HideToast()
        {
            Animate(toast, UIElement.OpacityProperty, 0, 260);
            Animate(toastY, TranslateTransform.YProperty, 20, 300);
        }

        void BuildWallpaper()
        {
            wallpaper.Children.Clear();
            var rnd = new Random(1337);
            var face = (ImageSource)Obj("FloppaFace");
            var glum = (ImageSource)Obj("Glumbus");
            double cell = 74, w = ActualWidth, h = ActualHeight;
            int row = 0;
            for (double y = -20; y < h; y += cell, row++)
                for (double x = (row % 2) * cell / 2 - 20; x < w; x += cell)
                {
                    bool f = ((int)(x / cell) + row) % 2 == 0;
                    var img = new Image { Source = f ? face : glum, Width = 44, Height = f ? 44 : 55, RenderTransformOrigin = new Point(0.5, 0.5) };
                    img.RenderTransform = new RotateTransform(rnd.Next(-25, 26));
                    Canvas.SetLeft(img, x);
                    Canvas.SetTop(img, y);
                    wallpaper.Children.Add(img);
                }
        }

        public void Notify(string text) { ShowToast(text); }

        void CopyDebugInfo()
        {
            try
            {
                string info = Log.Environment(Program.Version) + "\r\n--- recent log ---\r\n" + Log.Tail(150);
                Clipboard.SetText(info);
                ShowToast("Debug info copied. Paste it in a message to whoever gave you the app.");
            }
            catch (Exception ex) { ShowToast("Couldn't copy: " + ex.Message); }
        }

        void ShowLicenses()
        {
            try
            {
                string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "GlumberLordSoundCombine-licenses.txt");
                using (var s = Program.Res("THIRD-PARTY-LICENSES.txt"))
                using (var f = File.Create(path)) s.CopyTo(f);
                Open(path);
            }
            catch (Exception ex) { ShowToast("Couldn't open licenses: " + ex.Message); }
        }

        static void Open(string target)
        {
            try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); } catch { }
        }

        // =================== helpers ===================

        static Brush Res(string key) { return (Brush)Application.Current.Resources[key]; }
        static object Obj(string key) { return Application.Current.Resources[key]; }
        static Duration Dur(int ms) { return new Duration(TimeSpan.FromMilliseconds(ms)); }

        static void Animate(IAnimatable target, DependencyProperty prop, double to, int ms, int delayMs = 0)
        {
            var a = new DoubleAnimation(to, Dur(ms))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                BeginTime = TimeSpan.FromMilliseconds(delayMs)
            };
            target.BeginAnimation(prop, a);
        }

        static void Pop(ScaleTransform t, double to)
        {
            Animate(t, ScaleTransform.ScaleXProperty, to, 160);
            Animate(t, ScaleTransform.ScaleYProperty, to, 160);
        }

        // =================== settings ===================

        Dictionary<string, string> LoadSettings()
        {
            var d = new Dictionary<string, string>();
            try
            {
                if (!File.Exists(settingsPath)) return d;
                foreach (var line in File.ReadAllLines(settingsPath))
                {
                    int eq = line.IndexOf('=');
                    if (eq > 0) d[line.Substring(0, eq)] = line.Substring(eq + 1);
                }
                d["any"] = "1";
            }
            catch { }
            return d;
        }

        DispatcherTimer saveTimer;
        void SaveSettingsSoon()
        {
            if (saveTimer == null)
            {
                saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
                saveTimer.Tick += (s, e) => { saveTimer.Stop(); SaveSettings(); };
            }
            saveTimer.Stop();
            saveTimer.Start();
        }

        void SaveSettings()
        {
            try
            {
                var merged = new Dictionary<string, string>(settings);
                merged.Remove("any");
                if (selectedOutput != null) merged["out"] = selectedOutput;
                merged["master"] = ((int)masterSlider.Value).ToString();
                merged["autostart"] = autoStart.IsChecked == true ? "1" : "0";
                foreach (var r in rows)
                {
                    merged["src:" + r.Key] = (r.Switch.IsChecked == true ? "1" : "0") + "|" + (int)r.Volume.Value;
                    if (r.Nc != null) merged["nc:" + r.Key] = r.Nc.IsChecked == true ? "1" : "0";
                }
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(settingsPath));
                File.WriteAllLines(settingsPath, merged.Select(kv => kv.Key + "=" + kv.Value).ToArray());
                settings = merged;
                settings["any"] = "1";
            }
            catch { }
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            if (rows.Count > 0) SaveSettings();
            mixer.Stop(3000);
            CompositionTarget.Rendering -= OnFrame;
            try { UnregisterHotKey(new WindowInteropHelper(this).Handle, HotkeyId); } catch { }
            base.OnClosing(e);
        }
    }
}
