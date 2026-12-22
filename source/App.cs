using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using Ellipse = System.Windows.Shapes.Ellipse;
using Rectangle = System.Windows.Shapes.Rectangle;
using System.Windows.Threading;

[assembly: AssemblyTitle("Siphon")]
[assembly: AssemblyDescription("Grab video, audio, images and files from almost any link")]
[assembly: AssemblyVersion("1.1.0.0")]
[assembly: AssemblyFileVersion("1.1.0.0")]

namespace Siphon
{
    public class QueueItem : INotifyPropertyChanged
    {
        string title, state = "Ready", detail = "Waiting to download";
        public string Url { get; set; }
        public string FilePath { get; set; }
        public MediaInfo Info { get; set; }
        public string Title { get { return title; } set { title = value; Changed("Title"); } }
        public string State { get { return state; } set { state = value; Changed("State"); } }
        public string Detail { get { return detail; } set { detail = value; Changed("Detail"); } }
        public event PropertyChangedEventHandler PropertyChanged;
        void Changed(string name) { if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs(name)); }
    }

    /// <summary>Siphon's app icon: a rounded violet tile with a white download arrow. Drawn in code so it stays sharp at every size.</summary>
    public static class AppIcon
    {
        static Color C(string hex) { return (Color)ColorConverter.ConvertFromString(hex); }
        public static Grid Render(double s)
        {
            var root = new Grid { Width = s, Height = s };
            root.Children.Add(new Border { CornerRadius = new CornerRadius(s * .24), Margin = new Thickness(s * .04), Background = new LinearGradientBrush(C("#9C93FF"), C("#5544EE"), 45), BorderBrush = new SolidColorBrush(C("#40FFFFFF")), BorderThickness = new Thickness(Math.Max(.5, s / 64)) });
            var arrow = new System.Windows.Shapes.Path { Data = Geometry.Parse("M50,22 L50,62 M32,46 L50,64 L68,46 M28,78 L72,78"), Stroke = Brushes.White, StrokeThickness = 9, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, Stretch = Stretch.None };
            root.Children.Add(new Viewbox { Width = s, Height = s, Child = new Canvas { Width = 100, Height = 100, Children = { arrow } } });
            return root;
        }
        /// <summary>Writes a multi-size .ico (used for the app icon).</summary>
        public static void WriteIcon(string path)
        {
            int[] sizes = { 16, 24, 32, 48, 64, 128, 256 }; var pngs = new List<byte[]>();
            foreach (int size in sizes)
            {
                var host = Render(size);
                host.Measure(new Size(size, size)); host.Arrange(new Rect(0, 0, size, size)); host.UpdateLayout();
                var bmp = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32); bmp.Render(host);
                var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp)); using (var ms = new MemoryStream()) { enc.Save(ms); pngs.Add(ms.ToArray()); }
            }
            using (var w = new BinaryWriter(File.Create(path)))
            {
                w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)sizes.Length); int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++) { byte d = (byte)(sizes[i] >= 256 ? 0 : sizes[i]); w.Write(d); w.Write(d); w.Write((byte)0); w.Write((byte)0); w.Write((ushort)1); w.Write((ushort)32); w.Write(pngs[i].Length); w.Write(offset); offset += pngs[i].Length; }
                foreach (var p in pngs) w.Write(p);
            }
        }
    }

    public class SiphonApp
    {
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr handle, int attribute, ref int value, int size);
        public readonly Window Window;
        readonly ObservableCollection<QueueItem> items = new ObservableCollection<QueueItem>();
        readonly StringBuilder activity = new StringBuilder();
        readonly List<Action> ambientStops = new List<Action>();
        readonly TextBox links, folder;
        readonly ComboBox quality, format, profile, cookies;
        QueueItem currentItem;
        readonly TextBlock status, statusSub, profileHint, placeholder, hint;
        readonly ProgressBar progress, cardProgress;
        readonly CheckBox subtitles, thumbnail, motion, openWhenDone, automaticFormat, convertVideo, updateCheck;
        readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        readonly Dictionary<string, Task<MediaInfo>> detections = new Dictionary<string, Task<MediaInfo>>();
        readonly SemaphoreSlim detectionSlots = new SemaphoreSlim(2);
        readonly DispatcherTimer placeholderTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.4) };
        static readonly string[] PlaceholderLines = { "What should we grab today?", "Paste a YouTube video or Short…", "Drop a TikTok, Reel or X post…", "SoundCloud, Bandcamp or Mixcloud track…", "A Discord attachment link works too…", "Twitch clip, Vimeo, Reddit, Bilibili…", "Any page with a video, song or image…" };
        int placeholderIndex;
        CancellationTokenSource inputDelay;
        readonly Button start, stop;
        CancellationTokenSource cancellation;
        bool busy, closing, initializing = true, noSave, settingDetectedFormat, settingsOpen;
        string lastLog;
        double lastPercent;

        static Color C(string hex) { return (Color)ColorConverter.ConvertFromString(hex); }
        public SiphonApp(bool testMode)
        {
            noSave = testMode;
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Siphon.Ui.xaml")) Window = (Window)XamlReader.Load(stream);
            WindowChrome.SetWindowChrome(Window, new WindowChrome { CaptionHeight = 0, ResizeBorderThickness = new Thickness(20), GlassFrameThickness = new Thickness(0), CornerRadius = new CornerRadius(0) });
            try { Window.Icon = BitmapFrame.Create(new Uri(Path.Combine(AppPaths.Root, "app.ico"))); } catch { }
            Window.SourceInitialized += delegate { try { int dark = 1; DwmSetWindowAttribute(new WindowInteropHelper(Window).Handle, 20, ref dark, 4); int round = 2; DwmSetWindowAttribute(new WindowInteropHelper(Window).Handle, 33, ref round, 4); } catch { } };
            links = Find<TextBox>("Links"); folder = Find<TextBox>("Folder");
            quality = Find<ComboBox>("Quality"); format = Find<ComboBox>("Format"); profile = Find<ComboBox>("Profile"); cookies = Find<ComboBox>("Cookies");
            status = Find<TextBlock>("Status"); statusSub = Find<TextBlock>("StatusSub"); profileHint = Find<TextBlock>("ProfileHint"); placeholder = Find<TextBlock>("Placeholder"); hint = Find<TextBlock>("DetectionHint");
            progress = Find<ProgressBar>("Progress"); cardProgress = Find<ProgressBar>("CardProgress");
            subtitles = Find<CheckBox>("Subtitles"); thumbnail = Find<CheckBox>("Thumbnail"); motion = Find<CheckBox>("Motion"); openWhenDone = Find<CheckBox>("OpenWhenDone"); automaticFormat = Find<CheckBox>("AutomaticFormat"); convertVideo = Find<CheckBox>("ConvertVideo"); updateCheck = Find<CheckBox>("UpdateCheck");
            start = Find<Button>("Retry"); stop = Find<Button>("Stop");
            quality.ItemsSource = Engine.QualityNames; format.ItemsSource = Engine.Formats; cookies.ItemsSource = Engine.CookieSources;
            var prefs = AppPaths.Load(); folder.Text = prefs.Folder; quality.SelectedIndex = prefs.Quality; format.SelectedIndex = prefs.Format; cookies.SelectedIndex = prefs.Cookies;
            SetProfiles(prefs.Profile); subtitles.IsChecked = prefs.Subtitles; thumbnail.IsChecked = prefs.Thumbnail; motion.IsChecked = prefs.ReduceMotion;
            openWhenDone.IsChecked = prefs.OpenFolderWhenDone; automaticFormat.IsChecked = prefs.AutomaticFormat; convertVideo.IsChecked = prefs.ConvertVideo; updateCheck.IsChecked = !prefs.UpdateCheckOff;
            Hook(); initializing = false; RefreshSettings(); UpdateFolderChip();
            // Rounded, shadowed frame. Maximized windows drop the margin, corners and shadow.
            var shell = Find<Grid>("Shell"); var frameShadow = Find<Border>("FrameShadow"); var frameEdge = Find<Border>("FrameEdge");
            Action layoutFrame = delegate {
                bool max = Window.WindowState == WindowState.Maximized; var margin = new Thickness(max ? 7 : 14); double r = max ? 0 : 16;
                shell.Margin = margin; frameShadow.Margin = margin; frameShadow.Visibility = max ? Visibility.Collapsed : Visibility.Visible;
                frameShadow.CornerRadius = new CornerRadius(r); frameEdge.CornerRadius = new CornerRadius(r);
                shell.Clip = new RectangleGeometry(new Rect(0, 0, shell.ActualWidth, shell.ActualHeight), r, r);
            };
            shell.SizeChanged += delegate { layoutFrame(); }; Window.StateChanged += delegate { layoutFrame(); };
            Window.Loaded += delegate {
                if (!testMode) { Window.MaxHeight = SystemParameters.WorkArea.Height + 14; Window.MaxWidth = SystemParameters.WorkArea.Width + 14; }
                WireVisualEffects(); ConfigureMotion();
                Window.Dispatcher.BeginInvoke(new Action(delegate { MoveNavHighlight(Find<Button>("NavDownload"), false); }), DispatcherPriority.ContextIdle);
                try { Engine.CheckTools(); Entrance(); }
                catch (OperationCanceledException) { } catch (Exception ex) { SetStatus(ex.Message); }
                if (!testMode) { links.Focus(); Background(); }
            };
            Window.Closing += OnClosing;
        }
        T Find<T>(string name) where T : class { return (T)(object)Window.FindName(name); }
        void On(string name, RoutedEventHandler action) { var button = Find<Button>(name); if (button != null) button.Click += action; }
        bool MotionOn { get { return motion.IsChecked != true; } }
        Duration Ms(double ms) { return new Duration(TimeSpan.FromMilliseconds(MotionOn ? ms : 0)); }

        void Hook()
        {
            links.TextChanged += delegate { placeholder.Visibility = links.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; UpdateGoRing(); DetectInput(); };
            links.GotKeyboardFocus += delegate { PromptFocus(true); }; links.LostKeyboardFocus += delegate { PromptFocus(false); };
            On("Go", async delegate { await StartQueue(); });
            On("PasteChip", delegate { PasteClipboard(); });
            On("Retry", async delegate { await StartQueue(); });
            On("Stop", delegate { if (cancellation != null) { SetStatus("Stopping. You can resume with Retry."); stop.IsEnabled = false; cancellation.Cancel(); } });
            RoutedEventHandler browse = delegate { using (var picker = new System.Windows.Forms.FolderBrowserDialog { Description = "Save your downloads here", SelectedPath = folder.Text, ShowNewFolderButton = true }) if (picker.ShowDialog() == System.Windows.Forms.DialogResult.OK) folder.Text = picker.SelectedPath; };
            On("Browse", browse); On("FolderChip", browse);
            folder.TextChanged += delegate { UpdateFolderChip(); };
            On("NavDownload", delegate { SetSettings(false); Find<ScrollViewer>("MainScroll").ScrollToTop(); links.Focus(); });
            On("NavLibrary", delegate { OpenFolder(); });
            On("NavActivity", delegate { ShowLog(); }); On("OpenLogs", delegate { ShowLog(); });
            On("NavSettings", delegate { SetSettings(!settingsOpen); });
            On("Supported", delegate { Process.Start(new ProcessStartInfo("https://github.com/yt-dlp/yt-dlp/blob/master/supportedsites.md") { UseShellExecute = true }); });
            On("Update", async delegate { await UpdateEngine(); });
            On("CheckSiphon", async delegate { SetStatus("Checking for a new Siphon…"); if (!await CheckForUpdate(true)) SetStatus("Siphon " + AppUpdate.Current + " is the newest version."); });
            On("UpdateNow", async delegate { await InstallUpdate(); });
            On("UpdateLater", delegate { if (newVersion != null) { var s = AppUpdate.Load(); s.Skipped = newVersion.Version; AppUpdate.Save(s); } Fade(Find<Border>("UpdateBanner"), false, 180); });
            On("Minimize", delegate { Window.WindowState = WindowState.Minimized; });
            On("Maximize", delegate { Window.WindowState = Window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; });
            On("Close", delegate { Window.Close(); });
            On("ShowFile", delegate { ShowCurrentFile(); });
            Find<Border>("TitleBar").MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) { if (e.ClickCount == 2) Window.WindowState = Window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; else Window.DragMove(); };
            quality.SelectionChanged += delegate { RefreshSettings(); };
            format.SelectionChanged += delegate { if (!initializing) { if (!settingDetectedFormat && !busy) automaticFormat.IsChecked = format.SelectedIndex == Engine.Auto; SetProfiles(0); RefreshSettings(); } };
            profile.SelectionChanged += delegate { RefreshSettings(); };
            cookies.SelectionChanged += delegate { if (!initializing) { detections.Clear(); Save(); } };
            motion.Checked += delegate { if (!initializing) ConfigureMotion(); }; motion.Unchecked += delegate { if (!initializing) ConfigureMotion(); };
            foreach (var box in new [] { convertVideo, updateCheck }) { box.Checked += delegate { if (!initializing) Save(); }; box.Unchecked += delegate { if (!initializing) Save(); }; }
            Window.PreviewKeyDown += async delegate(object sender, KeyEventArgs e) {
                bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
                if (e.Key == Key.Enter && ctrl) { e.Handled = true; await StartQueue(); }
                else if (e.Key == Key.V && ctrl && !(Keyboard.FocusedElement is TextBox) && !busy) { e.Handled = true; PasteClipboard(); }
                else if (e.Key == Key.Escape && settingsOpen) { SetSettings(false); }
            };
            Window.StateChanged += delegate { var max = Find<Button>("Maximize"); max.Content = Window.WindowState == WindowState.Maximized ? "❐" : "▢"; };
            // Drag a link from a browser onto the window.
            var drop = Find<Border>("DropOverlay");
            DragEventHandler over = delegate(object s, DragEventArgs e) { e.Effects = DroppedText(e.Data) != null && !busy ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
            Window.PreviewDragOver += over;
            Window.PreviewDragEnter += delegate(object s, DragEventArgs e) { over(s, e); if (e.Effects != DragDropEffects.None) Fade(drop, true, 160); };
            Window.PreviewDragLeave += delegate(object s, DragEventArgs e) { var p = e.GetPosition(Window); if (p.X <= 0 || p.Y <= 0 || p.X >= Window.ActualWidth || p.Y >= Window.ActualHeight) Fade(drop, false, 160); };
            Window.PreviewDrop += delegate(object s, DragEventArgs e) { Fade(drop, false, 160); string text = DroppedText(e.Data); if (text != null && !busy) { e.Handled = true; links.Text = text; links.Focus(); links.CaretIndex = links.Text.Length; } };
            // Nav highlight follows the mouse and settles on the active tab.
            foreach (var name in new [] { "NavDownload", "NavLibrary", "NavActivity", "NavSettings" })
            {
                var b = Find<Button>(name);
                b.MouseEnter += delegate { MoveNavHighlight(b, true); };
                b.MouseLeave += delegate { MoveNavHighlight(Find<Button>(settingsOpen ? "NavSettings" : "NavDownload"), true); };
            }
            placeholderTimer.Tick += delegate { CyclePlaceholder(); };
        }
        static string DroppedText(IDataObject data)
        {
            try
            {
                string text = null;
                if (data.GetDataPresent("UniformResourceLocatorW")) { var s = data.GetData("UniformResourceLocatorW") as MemoryStream; if (s != null) text = Encoding.Unicode.GetString(s.ToArray()).TrimEnd('\0'); }
                if (String.IsNullOrWhiteSpace(text) && data.GetDataPresent(DataFormats.UnicodeText)) text = data.GetData(DataFormats.UnicodeText) as string;
                if (String.IsNullOrWhiteSpace(text) && data.GetDataPresent(DataFormats.Text)) text = data.GetData(DataFormats.Text) as string;
                if (String.IsNullOrWhiteSpace(text)) return null;
                var lines = text.Split(new [] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(Engine.Normalize).Where(Engine.ValidUrl).ToArray();
                return lines.Length > 0 ? String.Join(Environment.NewLine, lines) : null;
            }
            catch { return null; }
        }
        void PasteClipboard()
        {
            try
            {
                if (!Clipboard.ContainsText()) { SetStatus("The clipboard doesn't hold a link."); return; }
                string text = Clipboard.GetText().Trim(); links.Text = links.Text.Length > 0 ? links.Text.TrimEnd() + Environment.NewLine + text : text;
                links.Focus(); links.CaretIndex = links.Text.Length;
            }
            catch (Exception ex) { SetStatus(ex.Message); }
        }
        void UpdateFolderChip()
        {
            string f = (folder.Text ?? "").Trim().TrimEnd('\\', '/'); string name = f.Length == 0 ? "Choose folder" : Path.GetFileName(f); if (String.IsNullOrEmpty(name)) name = f;
            Find<TextBlock>("FolderChipText").Text = name; Find<Button>("FolderChip").ToolTip = "Saving to " + f + " (click to change)";
        }

        // ---------- Motion ----------
        bool effectsWired;
        void WireVisualEffects()
        {
            if (effectsWired) return; effectsWired = true;
            foreach (var button in Descendants(Window).OfType<Button>())
            {
                var b = button; if (new [] { "Minimize", "Maximize", "Close" }.Contains(b.Name) || b.Style == Window.FindResource("NavButton")) continue;
                b.RenderTransform = new ScaleTransform(1, 1); b.RenderTransformOrigin = new Point(.5, .5);
                double up = b.Name == "Go" ? 1.08 : 1.03, down = b.Name == "Go" ? .9 : .96;
                b.MouseEnter += delegate { AnimateScale(b, up); }; b.MouseLeave += delegate { AnimateScale(b, 1); };
                b.PreviewMouseLeftButtonDown += delegate { AnimateScale(b, down); }; b.PreviewMouseLeftButtonUp += delegate { AnimateScale(b, up); };
            }
            foreach (var control in Descendants(Window).OfType<Control>().Where(c => (c is ComboBox || c is Button) && c.Name != "Go" && !new [] { "Minimize", "Maximize", "Close" }.Contains(c.Name)))
            {
                var c = control; if (c is Button && ((Button)c).Style == Window.FindResource("NavButton")) continue;
                var glow = new DropShadowEffect { Color = C("#7C6CFF"), ShadowDepth = 0, BlurRadius = 16, Opacity = 0 }; c.Effect = glow;
                Action<double> change = opacity => glow.BeginAnimation(DropShadowEffect.OpacityProperty, new DoubleAnimation(opacity, Ms(200)));
                c.MouseEnter += delegate { change(.45); }; c.MouseLeave += delegate { change(c.IsKeyboardFocusWithin ? .5 : 0); };
                c.GotKeyboardFocus += delegate { change(.5); }; c.LostKeyboardFocus += delegate { change(c.IsMouseOver ? .45 : 0); };
            }
        }
        static IEnumerable<DependencyObject> Descendants(DependencyObject root)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) { var child = VisualTreeHelper.GetChild(root, i); yield return child; foreach (var c in Descendants(child)) yield return c; }
        }
        void AnimateScale(FrameworkElement b, double value)
        {
            var transform = b.RenderTransform as ScaleTransform; if (transform == null || transform.IsFrozen) return;
            var animation = new DoubleAnimation(MotionOn ? value : 1, Ms(180)) { EasingFunction = new BackEase { Amplitude = .4, EasingMode = EasingMode.EaseOut } };
            transform.BeginAnimation(ScaleTransform.ScaleXProperty, animation); transform.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
        }
        void Loop(Animatable target, DependencyProperty property, double from, double to, double seconds, double delay)
        {
            if (!MotionOn) return;
            target.BeginAnimation(property, new DoubleAnimation(from, to, TimeSpan.FromSeconds(seconds)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, BeginTime = TimeSpan.FromSeconds(delay), EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
            ambientStops.Add(delegate { target.BeginAnimation(property, null); });
        }
        void Loop(UIElement target, DependencyProperty property, double from, double to, double seconds, double delay)
        {
            if (!MotionOn) return;
            target.BeginAnimation(property, new DoubleAnimation(from, to, TimeSpan.FromSeconds(seconds)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, BeginTime = TimeSpan.FromSeconds(delay), EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
            ambientStops.Add(delegate { target.BeginAnimation(property, null); });
        }
        TranslateTransform Shift(UIElement e) { var t = e.RenderTransform as TranslateTransform; if (t == null || t.IsFrozen) { t = new TranslateTransform(); e.RenderTransform = t; } return t; }
        void ConfigureMotion()
        {
            foreach (var stop in ambientStops) stop(); ambientStops.Clear();
            var green = Find<Ellipse>("GlowGreen"); var purple = Find<Ellipse>("GlowPurple");
            Loop(green, UIElement.OpacityProperty, busy ? .75 : .55, busy ? 1 : .9, busy ? 1.1 : 4.2, 0);
            Loop(purple, UIElement.OpacityProperty, busy ? .8 : .6, 1, busy ? 1.3 : 5, 1.2);
            Loop(Shift(green), TranslateTransform.XProperty, -14, 18, 7, 0); Loop(Shift(green), TranslateTransform.YProperty, -8, 10, 9, .5);
            Loop(Shift(purple), TranslateTransform.XProperty, 16, -16, 8, .3); Loop(Shift(purple), TranslateTransform.YProperty, 10, -8, 6.5, 0);
            Loop(Shift(Find<Ellipse>("Smoke1")), TranslateTransform.XProperty, -40, 60, 16, 0); Loop(Shift(Find<Ellipse>("Smoke1")), TranslateTransform.YProperty, -20, 30, 19, 0);
            Loop(Shift(Find<Ellipse>("Smoke2")), TranslateTransform.XProperty, 50, -50, 18, 0); Loop(Shift(Find<Ellipse>("Smoke2")), TranslateTransform.YProperty, 20, -30, 14, 0);
            Loop(Find<Ellipse>("ReadyDot"), UIElement.OpacityProperty, 1, .25, busy ? .35 : 1.1, 0);
            Loop(Shift(Find<Border>("NavBar")), TranslateTransform.YProperty, 0, -3, 3.2, 0);
            UpdateGoRing();
            progress.IsIndeterminate = cardProgress.IsIndeterminate = busy && lastPercent < 0 && MotionOn;
            if (MotionOn) placeholderTimer.Start(); else placeholderTimer.Stop();
        }
        bool goRingOn;
        void UpdateGoRing()
        {
            var ring = Find<Ellipse>("GoRing"); var scale = (ScaleTransform)ring.RenderTransform; bool want = MotionOn && !busy && links.Text.Trim().Length > 0;
            if (want == goRingOn) return; goRingOn = want;
            if (!want) { ring.BeginAnimation(UIElement.OpacityProperty, null); scale.BeginAnimation(ScaleTransform.ScaleXProperty, null); scale.BeginAnimation(ScaleTransform.ScaleYProperty, null); ring.Opacity = 0; return; }
            var grow = new DoubleAnimation(1, 1.7, TimeSpan.FromSeconds(1.4)) { RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow); scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
            ring.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(.8, 0, TimeSpan.FromSeconds(1.4)) { RepeatBehavior = RepeatBehavior.Forever });
        }
        void Entrance()
        {
            int n = 0;
            foreach (string name in new [] { "NavBar", "Hero", "InputCard", "DetectionHint", "QueueCard" })
            {
                var e = Find<FrameworkElement>(name); if (e == null) continue;
                e.BeginAnimation(UIElement.OpacityProperty, null); e.Opacity = 1;
                if (!MotionOn) continue;
                var delay = TimeSpan.FromMilliseconds(n++ * 85);
                e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(520)) { BeginTime = delay, FillBehavior = FillBehavior.Stop });
                var t = e.RenderTransform as TranslateTransform;
                if (t != null && !t.IsFrozen && name != "NavBar") t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(22, 0, TimeSpan.FromMilliseconds(640)) { BeginTime = delay, EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut } });
            }
        }
        void Fade(FrameworkElement e, bool show, double ms)
        {
            if (show) { e.Visibility = Visibility.Visible; e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, Ms(ms))); return; }
            if (e.Visibility != Visibility.Visible) return;
            var a = new DoubleAnimation(0, Ms(ms)); a.Completed += delegate { if (e.Opacity < .01) { e.Visibility = Visibility.Collapsed; e.BeginAnimation(UIElement.OpacityProperty, null); e.Opacity = 1; } };
            e.BeginAnimation(UIElement.OpacityProperty, a);
        }
        void Pulse(FrameworkElement e)
        {
            if (!MotionOn) return; var s = new ScaleTransform(1, 1); e.RenderTransform = s; e.RenderTransformOrigin = new Point(.5, .5);
            var a = new DoubleAnimation(.86, 1, TimeSpan.FromMilliseconds(520)) { EasingFunction = new ElasticEase { Oscillations = 2, Springiness = 5 } };
            s.BeginAnimation(ScaleTransform.ScaleXProperty, a); s.BeginAnimation(ScaleTransform.ScaleYProperty, a);
        }
        void PromptFocus(bool on)
        {
            var card = Find<Border>("PromptCard"); var shadow = card.Effect as DropShadowEffect; if (shadow == null) return;
            shadow.BeginAnimation(DropShadowEffect.ColorProperty, new ColorAnimation(on ? C("#5B4BF0") : Colors.Black, Ms(300)));
            shadow.BeginAnimation(DropShadowEffect.OpacityProperty, new DoubleAnimation(on ? .45 : .55, Ms(300)));
        }
        void MoveNavHighlight(Button target, bool animate)
        {
            var track = Find<Grid>("NavTrack"); var hl = Find<Border>("NavHighlight"); if (target == null || !target.IsLoaded) return;
            double x = target.TranslatePoint(new Point(0, 0), track).X, w = target.ActualWidth;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            hl.BeginAnimation(FrameworkElement.MarginProperty, new ThicknessAnimation(new Thickness(x, 0, 0, 0), animate ? Ms(260) : new Duration(TimeSpan.Zero)) { EasingFunction = ease });
            hl.BeginAnimation(FrameworkElement.WidthProperty, new DoubleAnimation(w, animate ? Ms(260) : new Duration(TimeSpan.Zero)) { EasingFunction = ease });
            foreach (var name in new [] { "NavDownload", "NavLibrary", "NavActivity", "NavSettings" }) { var b = Find<Button>(name); b.Foreground = new SolidColorBrush(b == target ? C("#F2F4FA") : C("#959CB2")); }
        }
        void SetSettings(bool open)
        {
            if (open == settingsOpen) return; settingsOpen = open; var panel = Find<Border>("SettingsPanel");
            MoveNavHighlight(Find<Button>(open ? "NavSettings" : "NavDownload"), true);
            if (open)
            {
                panel.Visibility = Visibility.Visible;
                panel.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, Ms(260)));
                Shift(panel).BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-14, 0, Ms(360)) { EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut } });
                panel.Dispatcher.BeginInvoke(new Action(delegate { panel.BringIntoView(); }), DispatcherPriority.Loaded);
            }
            else Fade(panel, false, 180);
        }
        void CyclePlaceholder()
        {
            if (placeholder.Visibility != Visibility.Visible || links.IsKeyboardFocusWithin && placeholderIndex == 0) return;
            placeholderIndex = (placeholderIndex + 1) % PlaceholderLines.Length; string next = PlaceholderLines[placeholderIndex];
            var t = Shift(placeholder);
            var outA = new DoubleAnimation(0, TimeSpan.FromMilliseconds(180));
            outA.Completed += delegate {
                placeholder.Text = next;
                placeholder.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)));
                t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(8, 0, TimeSpan.FromMilliseconds(320)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            };
            placeholder.BeginAnimation(UIElement.OpacityProperty, outA);
            t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, -8, TimeSpan.FromMilliseconds(180)));
        }
        void SetReady(string text, string color)
        {
            Find<TextBlock>("ReadyText").Text = text; var dot = Find<Ellipse>("ReadyDot");
            dot.Fill = new SolidColorBrush(C(color)); var fx = dot.Effect as DropShadowEffect; if (fx != null && !fx.IsFrozen) fx.Color = C(color); else dot.Effect = new DropShadowEffect { Color = C(color), BlurRadius = 8, ShadowDepth = 0 };
        }
        void SetDetected(string text)
        {
            var chip = Find<Border>("DetectedChip");
            if (String.IsNullOrEmpty(text)) { Fade(chip, false, 150); return; }
            Find<TextBlock>("DetectedText").Text = text; if (chip.Visibility != Visibility.Visible) { Fade(chip, true, 220); Pulse(chip); }
        }
        void SetStateLook(string state)
        {
            string bg = "#1D2132", fg = "#9CA3B8";
            if (state == "Saved") { bg = "#12301F"; fg = "#4BE3A2"; } else if (state == "Failed") { bg = "#341A20"; fg = "#F27C8E"; } else if (state == "Stopped") { bg = "#2A2616"; fg = "#E2C26A"; }
            else if (state == "Downloading" || state == "Encoding" || state == "Finishing" || state == "Detecting") { bg = "#1C2148"; fg = "#AFB4FF"; }
            var pill = Find<Border>("StatePill"); var brush = pill.Background as SolidColorBrush; if (brush == null || brush.IsFrozen) { brush = new SolidColorBrush(C(bg)); pill.Background = brush; }
            brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(C(bg), Ms(260)));
            Find<TextBlock>("StateText").Foreground = new SolidColorBrush(C(fg));
        }
        void Celebrate(bool success)
        {
            var card = Find<Border>("CurrentDownload"); var fx = card.Effect as DropShadowEffect;
            if (fx != null && !fx.IsFrozen && MotionOn)
            {
                fx.Color = success ? C("#2DE2C0") : C("#F2546E");
                fx.BeginAnimation(DropShadowEffect.OpacityProperty, new DoubleAnimation(0, .75, TimeSpan.FromMilliseconds(260)) { AutoReverse = true, BeginTime = TimeSpan.Zero, FillBehavior = FillBehavior.Stop });
            }
            if (!success && MotionOn)
            {
                var shake = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(420), FillBehavior = FillBehavior.Stop };
                foreach (var v in new [] { 0.0, -8, 7, -5, 4, -2, 0 }) shake.KeyFrames.Add(new EasingDoubleKeyFrame(v));
                double step = 420.0 / 6; for (int i = 0; i < shake.KeyFrames.Count; i++) shake.KeyFrames[i].KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(step * i));
                var t = new TranslateTransform(); var group = new TransformGroup(); group.Children.Add(card.RenderTransform as ScaleTransform ?? new ScaleTransform()); group.Children.Add(t);
                card.RenderTransform = group; t.BeginAnimation(TranslateTransform.XProperty, shake);
            }
            SetReady(success ? "SAVED" : "FAILED", success ? "#2DE2C0" : "#F2546E");
        }

        // ---------- Settings ----------
        void SetProfiles(int selected) { profile.ItemsSource = Engine.Profiles[Math.Max(0, format.SelectedIndex)]; profile.SelectedIndex = Math.Min(selected, profile.Items.Count - 1); }
        void RefreshSettings()
        {
            if (initializing || format.SelectedIndex < 0 || profile.SelectedIndex < 0) return;
            profileHint.Text = Engine.Description(format.SelectedIndex, profile.SelectedIndex);
            quality.IsEnabled = !busy && !Engine.IsAudio(format.SelectedIndex);
            Find<TextBlock>("QualityHint").Text = Engine.IsAudio(format.SelectedIndex) ? "Audio only, so resolution is ignored." : "Resolution is a maximum. Smaller sources are never upscaled.";
        }

        // ---------- Detection ----------
        int CookieChoice { get { return Math.Max(0, cookies.SelectedIndex); } }
        async Task<MediaInfo> Probe(string url, int cookieChoice)
        {
            await detectionSlots.WaitAsync(lifetime.Token);
            try { return await Engine.Inspect(url, cookieChoice, lifetime.Token); }
            finally { detectionSlots.Release(); }
        }
        Task<MediaInfo> GetInfo(string url)
        {
            Task<MediaInfo> task; string key = CookieChoice + "|" + url;
            if (!detections.TryGetValue(key, out task) || task.IsFaulted || task.IsCanceled) { task = Probe(url, CookieChoice); detections[key] = task; }
            return task;
        }
        async Task<MediaInfo> WaitInfo(string url, CancellationToken token)
        {
            var task = GetInfo(url); var stopped = new TaskCompletionSource<bool>();
            using (token.Register(() => stopped.TrySetResult(true))) { if (await Task.WhenAny(task, stopped.Task) != task) token.ThrowIfCancellationRequested(); return await task; }
        }
        string[] InputLinks() { return links.Text.Split(new [] { '\r', '\n', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).Select(Engine.Normalize).Where(v => v.Length > 0).ToArray(); }
        async void DetectInput()
        {
            if (inputDelay != null) { inputDelay.Cancel(); inputDelay.Dispose(); }
            inputDelay = new CancellationTokenSource(); var delayToken = inputDelay.Token;
            string[] urls = InputLinks(); hint.ToolTip = null;
            if (urls.Length == 0) { if (!busy) { hint.Text = "Audio saves as MP3, video as MP4. Drag a link onto the window or press Ctrl+V anywhere."; SetDetected(null); } return; }
            if (urls.Any(url => !Engine.ValidUrl(url))) { hint.Text = "That doesn't look like a link yet. Paste a full address, one per line."; return; }
            SetDetected(Engine.PlatformFromUrl(urls[0]) + (urls.Length > 1 ? " +" + (urls.Length - 1) : ""));
            hint.Text = "Starting…";
            try { await Task.Delay(600, delayToken); delayToken.ThrowIfCancellationRequested(); if (!busy && !closing) await StartQueue(); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { if (!closing) SetStatus(ex.Message); }
        }
        public void AddLinks()
        {
            string[] values = InputLinks();
            if (values.Length == 0) { SetStatus("Paste a link first."); links.Focus(); return; }
            if (values.Any(s => !Engine.ValidUrl(s))) { SetStatus("Use full http:// or https:// links, one per line. Nothing was added."); return; }
            items.Clear(); foreach (string url in values.Distinct()) items.Add(new QueueItem { Url = url, Title = url, Detail = Engine.PlatformFromUrl(url) + " · Waiting" });
            DisplayItem(items.FirstOrDefault()); links.Clear();
        }
        void DisplayItem(QueueItem item)
        {
            bool changed = !Object.ReferenceEquals(item, currentItem); currentItem = item; var card = Find<Border>("CurrentDownload"); card.DataContext = item;
            if (changed && item != null)
            {
                SetThumbnail(null); SetStateLook(item.State);
                item.PropertyChanged += delegate(object s, PropertyChangedEventArgs e) { if (e.PropertyName == "State" && Object.ReferenceEquals(s, currentItem)) Ui(delegate { SetStateLook(((QueueItem)s).State); }); };
                if (MotionOn)
                {
                    card.RenderTransform = new ScaleTransform(1, 1); var s2 = (ScaleTransform)card.RenderTransform;
                    var pop = new DoubleAnimation(.965, 1, TimeSpan.FromMilliseconds(420)) { EasingFunction = new BackEase { Amplitude = .3, EasingMode = EasingMode.EaseOut } };
                    s2.BeginAnimation(ScaleTransform.ScaleXProperty, pop); s2.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
                    card.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(300)));
                }
            }
            RefreshQueue();
        }
        void SetThumbnail(string source)
        {
            var image = Find<Border>("ThumbImage"); var icon = Find<TextBlock>("ThumbIcon");
            if (String.IsNullOrEmpty(source)) { image.Background = null; image.Opacity = 0; icon.Text = currentItem != null && currentItem.Info != null && currentItem.Info.Kind == "Audio" ? "♪" : "▶"; return; }
            try
            {
                var bmp = new BitmapImage(); bmp.BeginInit(); bmp.UriSource = new Uri(source); bmp.DecodePixelWidth = 280; bmp.CacheOption = BitmapCacheOption.OnLoad; bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile; bmp.EndInit();
                Action show = delegate { image.Background = new ImageBrush(bmp) { Stretch = Stretch.UniformToFill }; image.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, Ms(380))); };
                if (bmp.IsDownloading) { bmp.DownloadCompleted += delegate { show(); }; bmp.DownloadFailed += delegate { }; } else show();
            }
            catch { }
        }
        void RefreshQueue()
        {
            Find<Grid>("EmptyQueue").Visibility = currentItem == null ? Visibility.Visible : Visibility.Collapsed;
            Find<Border>("CurrentDownload").Visibility = currentItem == null ? Visibility.Collapsed : Visibility.Visible;
            Find<Button>("ShowFile").Visibility = currentItem != null && currentItem.State == "Saved" ? Visibility.Visible : Visibility.Collapsed;
            start.Visibility = !busy && currentItem != null && (currentItem.State == "Failed" || currentItem.State == "Stopped" || currentItem.State == "Ready") ? Visibility.Visible : Visibility.Collapsed;
        }
        void SetStatus(string text) { status.Text = text; status.ToolTip = text; }
        void Ui(Action a) { if (!Window.Dispatcher.HasShutdownStarted) Window.Dispatcher.BeginInvoke(a); }
        void AnimateProgress(double percent)
        {
            lastPercent = percent;
            foreach (var bar in new [] { progress, cardProgress })
            {
                bar.IsIndeterminate = percent < 0 && MotionOn;
                if (percent >= 0) bar.BeginAnimation(System.Windows.Controls.Primitives.RangeBase.ValueProperty, new DoubleAnimation(Math.Max(0, Math.Min(100, percent)), Ms(320)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            }
        }
        DownloadOptions Options()
        {
            if (String.IsNullOrWhiteSpace(folder.Text)) throw new Exception("Choose a download folder first."); string path = Path.GetFullPath(folder.Text.Trim()); Directory.CreateDirectory(path);
            string probe = Path.Combine(path, ".siphon-write-" + Guid.NewGuid().ToString("N")); using (File.Create(probe)) { } File.Delete(probe);
            return new DownloadOptions { Folder = path, Quality = quality.SelectedIndex, Format = format.SelectedIndex, Profile = profile.SelectedIndex, Cookies = CookieChoice, Subtitles = subtitles.IsChecked == true, Thumbnail = thumbnail.IsChecked == true, ConvertVideo = convertVideo.IsChecked == true };
        }
        void Save()
        {
            if (!noSave) AppPaths.Save(new Preferences { Version = 5, Folder = folder.Text, Quality = quality.SelectedIndex, Format = format.SelectedIndex, Profile = profile.SelectedIndex, Cookies = CookieChoice, Subtitles = subtitles.IsChecked == true, Thumbnail = thumbnail.IsChecked == true, ReduceMotion = motion.IsChecked == true, OpenFolderWhenDone = openWhenDone.IsChecked == true, AutomaticFormat = automaticFormat.IsChecked == true, ConvertVideo = convertVideo.IsChecked == true, UpdateCheckOff = updateCheck.IsChecked != true });
        }
        void SetBusy(bool value)
        {
            busy = value; start.IsEnabled = !value; stop.IsEnabled = value; links.IsEnabled = !value; Find<Button>("Go").IsEnabled = !value; Find<Button>("PasteChip").IsEnabled = !value;
            foreach (string name in new [] { "AutomaticFormat", "Format", "Profile", "Folder", "Browse", "FolderChip", "Subtitles", "Thumbnail", "Update", "Cookies", "ConvertVideo", "UpdateNow" }) { var element = Find<UIElement>(name); if (element != null) element.IsEnabled = !value; }
            stop.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            RefreshSettings(); if (!value) { progress.IsIndeterminate = cardProgress.IsIndeterminate = false; } RefreshQueue(); ConfigureMotion();
            if (value) SetReady("WORKING", "#A39BFF");
        }
        void NewLog()
        {
            string dir = Path.Combine(AppPaths.Data, "logs"); Directory.CreateDirectory(dir); lastLog = Path.Combine(dir, DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss-fff") + ".log"); activity.Clear(); Log("Siphon " + typeof(SiphonApp).Assembly.GetName().Version.ToString(3) + " / " + DateTime.Now.ToString("f"));
            foreach (var old in new DirectoryInfo(dir).GetFiles("*.log").OrderByDescending(f => f.LastWriteTime).Skip(20)) { try { old.Delete(); } catch { } }
        }
        void Log(string line) { if (activity.Length > 200000) activity.Remove(0, 80000); activity.AppendLine(line); try { if (lastLog != null) File.AppendAllText(lastLog, line + Environment.NewLine, Encoding.UTF8); } catch { } }

        // ---------- Download queue ----------
        public async Task StartQueue()
        {
            if (busy) return;
            if (!engineRefresh.IsCompleted) { SetStatus("Finishing an engine update first…"); await engineRefresh; if (busy) return; }
            if (!String.IsNullOrWhiteSpace(links.Text)) { AddLinks(); if (!String.IsNullOrWhiteSpace(links.Text)) return; }
            QueueItem[] pending = items.Where(i => i.State != "Saved").ToArray(); if (pending.Length == 0) { SetStatus("Paste a new link to begin."); return; }
            DownloadOptions options;
            try { Engine.CheckTools(); options = Options(); Save(); NewLog(); } catch (Exception ex) { SetStatus(ex.Message); return; }
            bool chooseAutomatically = automaticFormat.IsChecked == true || options.Format == Engine.Auto;
            if (chooseAutomatically) { options.Format = Engine.Auto; options.Profile = 0; }
            cancellation = new CancellationTokenSource(); var token = cancellation.Token; SetBusy(true); int saved = 0, failed = 0;
            try
            {
                foreach (var item in pending)
                {
                    if (token.IsCancellationRequested) break;
                    DisplayItem(item); item.State = "Detecting"; item.Detail = Engine.PlatformFromUrl(item.Url) + " · Reading the link…"; item.FilePath = null; AnimateProgress(-1); RefreshQueue();
                    string counter = pending.Length > 1 ? " " + (saved + failed + 1) + " of " + pending.Length : "";
                    SetStatus("Reading link" + counter + "…"); hint.Text = Engine.PlatformFromUrl(item.Url) + " · Looking for video, audio or images…"; statusSub.Text = "";
                    Log("\r\nLINK: " + item.Url + "\r\nOPTIONS: " + Engine.QualityNames[options.Quality] + " / " + Engine.Formats[options.Format] + " / cookies " + Engine.CookieSources[options.Cookies]);
                    try
                    {
                        item.Info = await WaitInfo(item.Url, token);
                        var jobOptions = Engine.Resolve(options, item.Info);
                        if (!String.IsNullOrEmpty(item.Info.Title)) item.Title = item.Info.Title;
                        SetThumbnail(item.Info.Thumbnail);
                        if (chooseAutomatically && !Engine.SavesDirectly(jobOptions)) { settingDetectedFormat = true; try { format.SelectedIndex = jobOptions.Format; profile.SelectedIndex = jobOptions.Profile; } finally { settingDetectedFormat = false; } }
                        string output = Engine.OutputLabel(jobOptions);
                        SetDetected(item.Info.Label + " → " + output);
                        hint.Text = "Found: " + item.Info.Label + (String.IsNullOrEmpty(item.Info.Uploader) ? "" : " by " + item.Info.Uploader) + " → saving as " + output; hint.ToolTip = item.Info.Title;
                        item.State = "Downloading"; item.Detail = item.Info.Label + " · Starting…";
                        SetStatus("Downloading" + counter); statusSub.Text = item.Info.Label + " → " + output + (Engine.SavesDirectly(jobOptions) ? "" : " · " + Engine.Profiles[jobOptions.Format][jobOptions.Profile]);
                        Log("DETECTED: " + item.Info.Label + " → " + output + (item.Info.Direct ? " (direct: " + item.Info.DirectUrl + ")" : ""));
                        item.FilePath = await Engine.Download(item.Url, jobOptions, ev => Ui(delegate {
                            if (ev.Kind == "title") item.Title = ev.Text;
                            else if (ev.Kind == "progress" || ev.Kind == "encoding") { item.Detail = item.Info.Label + " · " + ev.Text; AnimateProgress(ev.Percent); if (ev.Kind == "encoding") item.State = "Encoding"; }
                            else if (ev.Kind == "phase") { item.State = "Encoding"; item.Detail = ev.Text; SetStatus(ev.Text); AnimateProgress(-1); }
                            else if (ev.Kind == "resolution") Log("Selected source: " + ev.Text);
                            else if (ev.Kind == "log") { Log(ev.Text); if (ev.Text.StartsWith("[Merger]") || ev.Text.StartsWith("[VideoRemuxer]") || ev.Text.StartsWith("[ExtractAudio]")) { item.State = "Finishing"; item.Detail = "Putting your file together…"; AnimateProgress(-1); } }
                        }), token);
                        item.State = "Saved"; item.Detail = item.Info.Label + " · " + Path.GetFileName(item.FilePath); saved++; Log("SAVED: " + item.FilePath); AnimateProgress(100);
                        if (item.Info.Kind == "Image" && File.Exists(item.FilePath) && new [] { ".jpg", ".jpeg", ".png", ".gif", ".bmp" }.Contains(Path.GetExtension(item.FilePath).ToLowerInvariant())) SetThumbnail(item.FilePath);
                        Celebrate(true);
                    }
                    catch (OperationCanceledException) { item.State = "Stopped"; item.Detail = "Press Retry to resume, or paste the link again."; break; }
                    catch (Exception ex) { item.State = "Failed"; item.Detail = ex.Message; failed++; Log("FAILED: " + ex.Message); Celebrate(false); SetDetected(null); }
                    RefreshQueue();
                }
                SetStatus(token.IsCancellationRequested ? "Stopped. Press Retry to resume." : failed == 0 ? (saved == 1 ? "Done. Saved to " + Path.GetFileName(folder.Text.TrimEnd('\\')) + "." : saved + " files saved.") : saved + " saved · " + failed + " failed. Activity has the details.");
                statusSub.Text = saved > 0 ? "Show file opens Explorer with your download selected." : "Press Retry or paste another link.";
                if (failed > 0 && saved == 0 && currentItem != null) hint.Text = currentItem.Detail;
                if (ShouldOpenFolder(openWhenDone.IsChecked == true, saved, token.IsCancellationRequested) && !closing) OpenCompletedFolder(items.Last(i => i.State == "Saved").FilePath);
            }
            finally { SetBusy(false); RefreshQueue(); cancellation.Dispose(); cancellation = null; if (token.IsCancellationRequested) SetReady("STOPPED", "#E2C26A"); else if (failed == 0) SetReady("READY", "#2DE2C0"); if (closing) Window.Close(); }
        }
        public static bool ShouldOpenFolder(bool enabled, int saved, bool canceled) { return enabled && saved > 0 && !canceled; }
        void OpenCompletedFolder(string path) { if (noSave) { Log("OPEN_FILE: " + path); return; } try { FileLocation.Show(path); } catch (Exception ex) { SetStatus("Saved, but could not show the file: " + ex.Message); Log(ex.Message); } }
        // ---------- Updates ----------
        NewVersion newVersion; Task engineRefresh = Task.FromResult(0);
        /// <summary>Quiet start-up work: remove the old version after an update, look for a new Siphon, and keep the download engine fresh (sites change often).</summary>
        async void Background()
        {
            try
            {
                await AppUpdate.CleanUp(Assembly.GetExecutingAssembly().Location); await Task.Delay(1500, lifetime.Token);
                var state = AppUpdate.Load();
                if (updateCheck.IsChecked == true && DateTime.UtcNow - state.Checked > TimeSpan.FromHours(12)) await CheckForUpdate(false);
                await Task.Delay(4000, lifetime.Token); state = AppUpdate.Load();
                if (!busy && DateTime.UtcNow - state.EngineChecked > TimeSpan.FromDays(3))
                {
                    state.EngineChecked = DateTime.UtcNow; AppUpdate.Save(state);
                    engineRefresh = RefreshEngine(); await engineRefresh;
                }
            }
            catch (Exception) { }
        }
        async Task RefreshEngine() { try { using (var limit = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token)) { limit.CancelAfter(90000); await Engine.Run(new List<string> { "--ignore-config", "--update" }, line => { }, limit.Token); } } catch (Exception) { } }
        async Task<bool> CheckForUpdate(bool asked)
        {
            try
            {
                var found = await AppUpdate.Check(lifetime.Token); var state = AppUpdate.Load(); state.Checked = DateTime.UtcNow; AppUpdate.Save(state);
                if (found == null || !AppUpdate.IsNewer(found.Version, AppUpdate.Current)) return false;
                if (!asked && state.Skipped == found.Version) return true;
                ShowUpdate(found); if (asked) { SetStatus("Siphon " + found.Version + " is out."); Find<ScrollViewer>("MainScroll").ScrollToTop(); } return true;
            }
            catch (OperationCanceledException) { return true; }
            catch (Exception ex) { if (asked) SetStatus("Couldn't check for updates. " + ex.Message); return asked; }
        }
        void ShowUpdate(NewVersion found)
        {
            newVersion = found; Find<TextBlock>("UpdateTitle").Text = "Siphon " + found.Version + " is out"; Find<TextBlock>("UpdateText").Text = "You have " + AppUpdate.Current + ". Takes a few seconds; your settings stay.";
            Fade(Find<Border>("UpdateBanner"), true, 260);
        }
        async Task InstallUpdate()
        {
            if (newVersion == null || busy) return; var button = Find<Button>("UpdateNow"); var text = Find<TextBlock>("UpdateText");
            if (!newVersion.CanInstall) { Process.Start(new ProcessStartInfo(newVersion.Page) { UseShellExecute = true }); return; }
            button.IsEnabled = false; string exe = Assembly.GetExecutingAssembly().Location;
            try
            {
                await AppUpdate.Install(newVersion, exe, pc => Ui(delegate { text.Text = "Downloading… " + pc.ToString("0") + "%"; }), lifetime.Token);
                text.Text = "Restarting…"; try { Save(); } catch { }
                Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = AppPaths.Root }); Window.Close();
            }
            catch (OperationCanceledException) { }
            catch (UnauthorizedAccessException) { text.Text = "Siphon can't write to its own folder. The download page is open instead."; Process.Start(new ProcessStartInfo(newVersion.Page) { UseShellExecute = true }); button.IsEnabled = true; }
            catch (Exception ex) { text.Text = ex.Message; button.IsEnabled = true; }
        }
        async Task UpdateEngine()
        {
            if (busy) return; try { Engine.CheckTools(); NewLog(); } catch (Exception ex) { SetStatus(ex.Message); return; }
            cancellation = new CancellationTokenSource(); SetBusy(true); AnimateProgress(-1); SetStatus("Checking for engine updates…");
            try { int code = await Engine.Run(new List<string> { "--ignore-config", "--update" }, line => Ui(delegate { Log(line); SetStatus(line); }), cancellation.Token); SetStatus(code == 0 ? "The download engine is up to date." : "Update failed. Activity has the details."); }
            catch (OperationCanceledException) { SetStatus("Update stopped."); } catch (Exception ex) { SetStatus(ex.Message); }
            finally { SetBusy(false); cancellation.Dispose(); cancellation = null; SetReady("READY", "#2DE2C0"); if (closing) Window.Close(); }
        }
        void ShowCurrentFile() { if (currentItem != null && !String.IsNullOrEmpty(currentItem.FilePath)) OpenCompletedFolder(currentItem.FilePath); }
        void OpenFolder()
        {
            if (currentItem != null && currentItem.State == "Saved") { ShowCurrentFile(); return; }
            try { string path = Path.GetFullPath(folder.Text.Trim()); Directory.CreateDirectory(path); Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
            catch (Exception ex) { SetStatus(ex.Message); }
        }
        void ShowLog()
        {
            var text = new TextBox { Text = activity.Length > 0 ? activity.ToString() : "Download details will appear here.\r\n\r\nLocal logs: " + Path.Combine(AppPaths.Data, "logs"), IsReadOnly = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12.5, Background = new SolidColorBrush(C("#0D0F17")), Foreground = new SolidColorBrush(C("#C0C5D6")), Padding = new Thickness(20), BorderThickness = new Thickness(0), Template = null };
            text.Template = (ControlTemplate)XamlReader.Parse("<ControlTemplate TargetType=\"TextBox\" xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"><Border Background=\"{TemplateBinding Background}\" Padding=\"{TemplateBinding Padding}\"><ScrollViewer x:Name=\"PART_ContentHost\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"/></Border></ControlTemplate>");
            var w = new Window { Title = "Siphon · Activity", Width = 900, Height = 560, Background = Brushes.Black, Content = text, Owner = Window, WindowStartupLocation = WindowStartupLocation.CenterOwner, Icon = Window.Icon };
            w.SourceInitialized += delegate { try { int dark = 1; DwmSetWindowAttribute(new WindowInteropHelper(w).Handle, 20, ref dark, 4); } catch { } };
            w.Show();
        }
        void OnClosing(object sender, CancelEventArgs e)
        {
            if (busy) { if (!closing && MessageBox.Show(Window, "Stop the current download and close Siphon?", "Download in progress", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) { e.Cancel = true; return; } e.Cancel = true; closing = true; if (cancellation != null) cancellation.Cancel(); return; }
            lifetime.Cancel(); if (inputDelay != null) inputDelay.Cancel(); placeholderTimer.Stop();
            try { Save(); } catch { }
        }
        // ---------- Test hooks ----------
        public async Task Preview(string path, string sampleTitle)
        {
            Entrance(); await Task.Delay(1500);
            if (sampleTitle != null)
            {
                var item = new QueueItem { Url = "https://example.org/preview", Title = sampleTitle, State = "Downloading", Detail = "YouTube · Video · 64%  ·  8.2 MB/s  ·  00:00:03 left" };
                items.Add(item); DisplayItem(item); SetDetected("YouTube · Video → MP4"); SetStateLook("Downloading"); AnimateProgress(64); SetStatus("Downloading"); statusSub.Text = "YouTube · Video → MP4 · Original / fastest";
                await Task.Delay(900);
            }
            Window.UpdateLayout(); Capture(path);
        }
        public async Task SettingsPreview(string path)
        {
            Entrance(); ShowUpdate(new NewVersion { Version = "9.9.9" }); await Task.Delay(900); Window.UpdateLayout(); Capture(path + ".banner.png"); SetSettings(true); await Task.Delay(700); Find<ScrollViewer>("MainScroll").ScrollToVerticalOffset(330); await Task.Delay(300); Window.UpdateLayout(); Capture(path);
        }
        public void Capture(string path)
        {
            var visual = Find<Grid>("Frame"); visual.UpdateLayout(); var bmp = new RenderTargetBitmap((int)Math.Ceiling(visual.ActualWidth), (int)Math.Ceiling(visual.ActualHeight), 96, 96, PixelFormats.Pbgra32); bmp.Render(visual);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bmp)); using (var stream = File.Create(path)) encoder.Save(stream);
        }
        async Task WaitForDownload(int seconds)
        {
            DateTime deadline = DateTime.UtcNow.AddSeconds(seconds);
            while (DateTime.UtcNow < deadline)
            {
                await Task.Delay(150);
                if (!busy && links.Text.Length == 0 && currentItem != null && (currentItem.State == "Saved" || currentItem.State == "Failed" || currentItem.State == "Stopped")) return;
            }
            throw new Exception("Automatic download did not finish: " + status.Text);
        }
        /// <summary>Pastes each link through the real input box (the same path as Ctrl+V) and records what happened.</summary>
        public async Task FlowTest(string[] urls, string output, string report)
        {
            folder.Text = output; format.SelectedIndex = Engine.Auto; automaticFormat.IsChecked = true; openWhenDone.IsChecked = true;
            var results = new List<object>(); int n = 0;
            foreach (var url in urls)
            {
                links.Text = url; await Task.Delay(250); if (busy && n == 0) throw new Exception("Debounce failed");
                await WaitForDownload(240);
                results.Add(new { url = url, state = currentItem.State, platform = currentItem.Info == null ? Engine.PlatformFromUrl(url) : currentItem.Info.Label, file = currentItem.FilePath, size = currentItem.FilePath != null && File.Exists(currentItem.FilePath) ? new FileInfo(currentItem.FilePath).Length : 0, detail = currentItem.Detail });
                if (n == 0) { Window.UpdateLayout(); Capture(report + ".png"); }
                n++;
            }
            File.WriteAllText(report, new JavaScriptSerializer().Serialize(results), Encoding.UTF8);
        }
    }
    public static class FileLocation
    {
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] static extern IntPtr ILCreateFromPathW(string path);
        [DllImport("shell32.dll", ExactSpelling = true)] static extern int SHOpenFolderAndSelectItems(IntPtr pidl, uint count, IntPtr children, uint flags);
        [DllImport("shell32.dll", ExactSpelling = true)] static extern void ILFree(IntPtr pidl);
        public static void Show(string path)
        {
            path = Path.GetFullPath(path);
            if (!File.Exists(path)) throw new FileNotFoundException("This file has been moved or deleted.", path);
            IntPtr pidl = ILCreateFromPathW(path);
            if (pidl == IntPtr.Zero) throw new IOException("Windows could not locate the downloaded file.");
            try { Marshal.ThrowExceptionForHR(SHOpenFolderAndSelectItems(pidl, 0, IntPtr.Zero, 0)); }
            finally { ILFree(pidl); }
        }
    }
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                if (args.Length > 0 && args[0] == "--self-test") { Tests.Run(args[1]); return 0; }
                if (args.Length > 0 && args[0] == "--icon") { AppIcon.WriteIcon(args[1]); return 0; }
                if (args.Length > 0 && args[0] == "--inspect-test")
                {
                    var lines = new List<string>();
                    foreach (var url in File.ReadAllLines(args[1]).Where(l => l.Trim().Length > 0 && !l.StartsWith("#")))
                    {
                        try { var info = Engine.Inspect(url.Trim(), 0, CancellationToken.None).GetAwaiter().GetResult(); lines.Add("OK   | " + info.Label + " | direct=" + info.Direct + " | " + info.Title + " | thumb=" + (info.Thumbnail != null) + " | " + url); }
                        catch (Exception ex) { lines.Add("FAIL | " + ex.Message + " | " + url); }
                    }
                    File.WriteAllLines(args[2], lines, Encoding.UTF8); return 0;
                }
                if (args.Length > 0 && args[0] == "--download-test")
                {
                    var o = new DownloadOptions { Folder = Path.GetFullPath(args[2]), Quality = Int32.Parse(args[3]), Format = Int32.Parse(args[4]), Profile = Int32.Parse(args[5]), ConvertVideo = args.Length > 7 && args[7] == "convert" }; var lines = new List<string>();
                    try { string result = Engine.Download(args[1], o, ev => { lock (lines) lines.Add(ev.Kind + ": " + ev.Text); }, CancellationToken.None).GetAwaiter().GetResult(); lines.Add("RESULT: " + result); }
                    catch (Exception ex) { lines.Add("ERROR: " + ex.Message); }
                    finally { File.WriteAllLines(args[6], lines, Encoding.UTF8); } return 0;
                }
                var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose }; bool test = args.Length > 0;
                var siphon = new SiphonApp(test); app.MainWindow = siphon.Window; int exit = 0;
                if (test) siphon.Window.Loaded += async delegate {
                    try
                    {
                        if (args[0] == "--preview") await siphon.Preview(args[1], args.Length > 2 ? args[2] : null);
                        else if (args[0] == "--settings-preview") await siphon.SettingsPreview(args[1]);
                        else if (args[0] == "--flow-test") await siphon.FlowTest(File.ReadAllLines(args[1]).Where(l => l.Trim().Length > 0 && !l.StartsWith("#")).ToArray(), args[2], args[3]);
                    }
                    catch (Exception ex) { File.WriteAllText(Path.Combine(AppPaths.Root, "test-error.txt"), ex.ToString()); exit = 1; }
                    finally { siphon.Window.Close(); }
                };
                app.Run(siphon.Window); return exit;
            }
            catch (Exception ex) { if (args.Length > 0) File.WriteAllText(Path.Combine(AppPaths.Root, "test-error.txt"), ex.ToString()); else MessageBox.Show(ex.Message, "Siphon", MessageBoxButton.OK, MessageBoxImage.Error); return 1; }
        }
    }
}
