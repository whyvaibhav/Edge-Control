// Edge Control for Windows - macOS-style top-middle HUD (C# 5, WPF built in code).
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace EdgeControl
{
    internal static class HudNative
    {
        public const int GWL_EXSTYLE = -20;
        public const int WS_EX_TRANSPARENT = 0x20;
        public const int WS_EX_TOPMOST = 0x8;
        public const int WS_EX_TOOLWINDOW = 0x80;
        public const int WS_EX_NOACTIVATE = 0x08000000;
        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        public const uint SWP_NOACTIVATE = 0x10;
        public const uint SWP_SHOWWINDOW = 0x40;
        public const uint MONITOR_DEFAULTTONEAREST = 2;

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        public struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT pt);
        [DllImport("user32.dll")] public static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
        [DllImport("user32.dll")] public static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO mi);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll", EntryPoint = "GetWindowLong")] private static extern int GetWindowLong32(IntPtr hWnd, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLong")] private static extern int SetWindowLong32(IntPtr hWnd, int index, int value);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")] private static extern IntPtr GetWindowLong64(IntPtr hWnd, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")] private static extern IntPtr SetWindowLong64(IntPtr hWnd, int index, IntPtr value);

        public static long GetExStyle(IntPtr h)
        {
            if (IntPtr.Size == 8) return GetWindowLong64(h, GWL_EXSTYLE).ToInt64();
            return GetWindowLong32(h, GWL_EXSTYLE);
        }

        public static void SetExStyle(IntPtr h, long v)
        {
            if (IntPtr.Size == 8) SetWindowLong64(h, GWL_EXSTYLE, new IntPtr(v));
            else SetWindowLong32(h, GWL_EXSTYLE, (int)v);
        }
    }

    /// <summary>Labelled sample frames for every HUD layout/action (settings preview).</summary>
    public static class HudSamples
    {
        private static HudInfo Square(string id, HudIcon icon, string title, string sub)
        {
            return new HudInfo { Kind = HudKind.Square, Id = "square:" + id, Icon = icon, Title = title, Subtitle = sub };
        }

        private static HudInfo Media(HudIcon icon, string title, string sub)
        {
            return new HudInfo { Kind = HudKind.Media, Id = "media", Icon = icon, Title = title, Subtitle = sub };
        }

        public static IList<KeyValuePair<string, HudInfo>> All()
        {
            List<KeyValuePair<string, HudInfo>> l = new List<KeyValuePair<string, HudInfo>>();
            l.Add(new KeyValuePair<string, HudInfo>("Volume", new HudInfo
            {
                Kind = HudKind.Slider, Id = "volume", Title = "Speakers", Value = 0.69, ValueText = "69%",
                LeftIcon = HudIcon.VolumeLow, RightIcon = HudIcon.Volume
            }));
            l.Add(new KeyValuePair<string, HudInfo>("Display Brightness", new HudInfo
            {
                Kind = HudKind.Slider, Id = "brightness", Title = "Display", Value = 0.75, ValueText = "75%",
                LeftIcon = HudIcon.BrightnessLow, RightIcon = HudIcon.Brightness
            }));
            l.Add(new KeyValuePair<string, HudInfo>("Playback Seek", new HudInfo
            {
                Kind = HudKind.Seek, Id = "seek", Title = "Midnight City", ValueText = "+18.0s",
                LeftText = "1:50", RightText = "4:05", Value = 110.0 / 245.0
            }));
            l.Add(new KeyValuePair<string, HudInfo>("Mute", Square("mute", HudIcon.VolumeMute, "Volume", "Muted")));
            l.Add(new KeyValuePair<string, HudInfo>("Play / Pause (Play)", Media(HudIcon.Play, "Midnight City", "M83 · Playing")));
            l.Add(new KeyValuePair<string, HudInfo>("Play / Pause (Pause)", Media(HudIcon.Pause, "Midnight City", "M83 · Paused")));
            l.Add(new KeyValuePair<string, HudInfo>("Next Track", Media(HudIcon.Next, "Midnight City", "M83 · Next")));
            l.Add(new KeyValuePair<string, HudInfo>("Previous Track", Media(HudIcon.Previous, "Blinding Lights", "The Weeknd · Previous")));
            l.Add(new KeyValuePair<string, HudInfo>("Dark Mode", Square("darkmode", HudIcon.Moon, "Appearance", "Dark On")));
            l.Add(new KeyValuePair<string, HudInfo>("Lock Screen", Square("lock", HudIcon.Lock, "Screen", "Locked")));
            l.Add(new KeyValuePair<string, HudInfo>("Task View", Square("taskview", HudIcon.TaskView, "Task View", "Opened")));
            l.Add(new KeyValuePair<string, HudInfo>("Keyboard Shortcut", Square("shortcut", HudIcon.Keyboard, "Ctrl+Alt+T", "Shortcut")));
            l.Add(new KeyValuePair<string, HudInfo>("Open URL", Square("url", HudIcon.Link, "Open URL", "example.com")));
            l.Add(new KeyValuePair<string, HudInfo>("Open App", Square("app", HudIcon.App, "Open App", "Notepad")));
            return l;
        }
    }

    /// <summary>
    /// The HUD. Construct on the UI thread. Show() is safe from any thread and coalesces bursts.
    /// Phases: Hidden -> SlidingIn -> Visible -> SlidingOut -> Hidden.
    /// </summary>
    public sealed class HudController : IHudSink, IDisposable
    {
        public const double DwellSeconds = 2.5;

        private const double M = 36;          // transparent margin around the card (drop shadow room)
        private const double TopGap = 12;     // card top = work area top + 12 DIP
        private const double SlideInMs = 300, SlideOutMs = 240, FillMs = 90;

        private enum Phase { Hidden, SlidingIn, Visible, SlidingOut }

        private static readonly FontFamily TextFont = new FontFamily("Segoe UI Variable Text, Segoe UI");
        private static readonly FontFamily IconFont = new FontFamily(Icons.FontFamily);
        // Theme brushes: mutable (UI thread only); recolored from the Windows theme by ApplyTheme() each time the HUD appears.
        private static readonly SolidColorBrush PrimaryBrush = new SolidColorBrush(ColorOf("#FFFFFF"));
        private static readonly SolidColorBrush SecondaryBrush = new SolidColorBrush(ColorOf("#C8FFFFFF"));
        private static readonly SolidColorBrush CardFillBrush = new SolidColorBrush(ColorOf("#2C2C2C"));
        private static readonly SolidColorBrush CardStrokeBrush = new SolidColorBrush(ColorOf("#434343"));
        private static readonly SolidColorBrush TrackBrush = new SolidColorBrush(ColorOf("#8BFFFFFF"));
        private static readonly SolidColorBrush FillBrush = new SolidColorBrush(ColorOf("#60CDFF"));
        private static readonly SolidColorBrush DotBrush = new SolidColorBrush(ColorOf("#5CFFFFFF"));
        private static readonly SolidColorBrush ButtonBrush = new SolidColorBrush(ColorOf("#22FFFFFF"));

        private readonly Settings settings;
        private readonly Dispatcher dispatcher;
        private readonly object gate = new object();
        private HudInfo pending;
        private bool scheduled;
        private bool disposed;

        private Window win;
        private IntPtr hwnd;
        private Grid root;
        private TranslateTransform slide;
        private DispatcherTimer timer;
        private Phase phase = Phase.Hidden;
        private int gen;
        private bool haveKind;
        private HudKind curKind;
        private string curId;

        private Card slider, square, media, seek;
        private Card active;

        // slider
        private TextBlock sTitle, sValue;
        private Icon sLeft, sRight;
        private Border sFill;
        // square
        private Icon qIcon;
        private TextBlock qTitle, qSub;
        // media
        private Art mArt;
        private TextBlock mTitle, mSub;
        private Icon mIcon;
        // seek
        private Art kArt;
        private TextBlock kTitle, kValue, kLeft, kRight;
        private Border kFill;

        private byte[] lastArtBytes;
        private ImageSource lastArtImage;

        private const double SliderTrackW = 188, SeekTrackW = 136;

        public HudController(Settings settings)
        {
            this.settings = settings;
            dispatcher = Dispatcher.CurrentDispatcher;
            // Pre-create the (hidden) window when the UI thread is idle so the first Show is not slow.
            try { dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(Preload)); } catch (Exception) { }
        }

        private void Preload()
        {
            if (disposed || win != null) return;
            try { EnsureWindow(); } catch (Exception) { }
        }

        // ------------------------------------------------------------------ public API

        public void Show(HudInfo info)
        {
            if (info == null || disposed) return;
            lock (gate)
            {
                pending = info;
                if (scheduled) return;
                scheduled = true;
            }
            try { dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(Drain)); }
            catch (Exception) { lock (gate) { scheduled = false; } }
        }

        public void HideNow()
        {
            lock (gate) { pending = null; }
            if (dispatcher.CheckAccess()) HideCore();
            else { try { dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(HideCore)); } catch (Exception) { } }
        }

        public void Dispose()
        {
            disposed = true;
            lock (gate) { pending = null; }
            Action close = delegate
            {
                try
                {
                    if (timer != null) timer.Stop();
                    if (win != null) { win.Close(); win = null; }
                }
                catch (Exception) { }
            };
            try
            {
                if (dispatcher.CheckAccess()) close();
                else dispatcher.BeginInvoke(DispatcherPriority.Normal, close);
            }
            catch (Exception) { }
        }

        // ------------------------------------------------------------------ UI thread

        private void Drain()
        {
            HudInfo info;
            lock (gate) { info = pending; pending = null; scheduled = false; }
            if (info == null || disposed) return;
            try { Apply(info); }
            catch (Exception) { /* a HUD failure must never take the app down */ }
        }

        private void Apply(HudInfo info)
        {
            if (!settings.HudEnabled) { HideCore(); return; }
            EnsureWindow();
            if (phase == Phase.Hidden) ApplyTheme();   // follow Windows light/dark mode and accent color

            bool sameLogical = phase != Phase.Hidden && haveKind && curKind == info.Kind && curId == info.Id;
            bool kindChanged = !haveKind || curKind != info.Kind || phase == Phase.Hidden;

            Card target = CardFor(info.Kind);
            if (kindChanged || active != target)
            {
                if (active != null && active != target) active.Root.Visibility = Visibility.Collapsed;
                target.Root.Visibility = Visibility.Visible;
                active = target;
            }
            Update(info, sameLogical);
            curKind = info.Kind; curId = info.Id; haveKind = true;

            if (kindChanged) Place();

            if (phase == Phase.Hidden)
            {
                root.BeginAnimation(UIElement.OpacityProperty, null);
                slide.BeginAnimation(TranslateTransform.YProperty, null);
                root.Opacity = 0;
                slide.Y = HiddenY();
                win.Show();
                Place();
                StartIn();
            }
            else if (phase == Phase.SlidingOut)
            {
                StartIn();   // reverse from the current position
            }
            RestartTimer();
        }

        /// <summary>Default Windows flyout colors: light/dark from the system theme, fill in the accent color.</summary>
        private static void ApplyTheme()
        {
            try
            {
                bool dark = Theme.IsDarkMode();
                Dictionary<string, Color> p = Theme.Palette(dark);
                Color text = p["Text"];
                PrimaryBrush.Color = text;
                SecondaryBrush.Color = p["TextSecondary"];
                CardFillBrush.Color = p["FlyoutFill"];
                CardStrokeBrush.Color = p["FlyoutStroke"];
                TrackBrush.Color = p["SliderTrack"];
                FillBrush.Color = p["Accent"];
                DotBrush.Color = Color.FromArgb(0x5C, text.R, text.G, text.B);
                ButtonBrush.Color = Color.FromArgb(dark ? (byte)0x22 : (byte)0x14, text.R, text.G, text.B);
            }
            catch (Exception) { /* keep the previous colors */ }
        }

        private double HiddenY() { return -(active.H + 2 * M + 4); }

        private void StartIn()
        {
            int g = ++gen;
            phase = Phase.SlidingIn;
            DoubleAnimation y = new DoubleAnimation(0, TimeSpan.FromMilliseconds(SlideInMs));
            y.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
            y.Completed += delegate
            {
                if (g != gen) return;
                phase = Phase.Visible;
                slide.BeginAnimation(TranslateTransform.YProperty, null);
                slide.Y = 0;
                root.BeginAnimation(UIElement.OpacityProperty, null);
                root.Opacity = 1;
            };
            DoubleAnimation o = new DoubleAnimation(1, TimeSpan.FromMilliseconds(SlideInMs * 0.7));
            o.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
            slide.BeginAnimation(TranslateTransform.YProperty, y);
            root.BeginAnimation(UIElement.OpacityProperty, o);
        }

        private void StartOut()
        {
            if (phase != Phase.Visible && phase != Phase.SlidingIn) return;
            int g = ++gen;
            phase = Phase.SlidingOut;
            DoubleAnimation y = new DoubleAnimation(HiddenY(), TimeSpan.FromMilliseconds(SlideOutMs));
            y.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn };
            y.Completed += delegate
            {
                if (g != gen) return;
                HideCore();
            };
            DoubleAnimation o = new DoubleAnimation(0, TimeSpan.FromMilliseconds(SlideOutMs));
            o.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn };
            slide.BeginAnimation(TranslateTransform.YProperty, y);
            root.BeginAnimation(UIElement.OpacityProperty, o);
        }

        private void HideCore()
        {
            gen++;
            if (timer != null) timer.Stop();
            phase = Phase.Hidden;
            haveKind = false;
            if (win == null) return;
            try
            {
                root.BeginAnimation(UIElement.OpacityProperty, null);
                slide.BeginAnimation(TranslateTransform.YProperty, null);
                root.Opacity = 0;
                win.Hide();
            }
            catch (Exception) { }
        }

        private void RestartTimer()
        {
            timer.Stop();
            timer.Interval = TimeSpan.FromSeconds(DwellSeconds);
            timer.Start();
        }

        private void OnTimer()
        {
            timer.Stop();
            StartOut();
        }

        // ------------------------------------------------------------------ positioning

        private void Place()
        {
            if (win == null || hwnd == IntPtr.Zero || active == null) return;
            double w = active.W + 2 * M, h = active.H + 2 * M;
            win.Width = w; win.Height = h;

            HudNative.POINT pt;
            HudNative.GetCursorPos(out pt);
            IntPtr mon = HudNative.MonitorFromPoint(pt, HudNative.MONITOR_DEFAULTTONEAREST);
            HudNative.MONITORINFO mi = new HudNative.MONITORINFO();
            mi.cbSize = Marshal.SizeOf(typeof(HudNative.MONITORINFO));
            if (!HudNative.GetMonitorInfo(mon, ref mi)) return;

            for (int pass = 0; pass < 2; pass++)
            {
                double scale = 1.0;
                try { scale = VisualTreeHelper.GetDpi(win).DpiScaleX; } catch (Exception) { }
                int pw = (int)Math.Round(w * scale), ph = (int)Math.Round(h * scale);
                int workW = mi.rcWork.Right - mi.rcWork.Left;
                int x = mi.rcWork.Left + (workW - pw) / 2;
                int y = mi.rcWork.Top + (int)Math.Round(TopGap * scale) - (int)Math.Round(M * scale);
                HudNative.SetWindowPos(hwnd, HudNative.HWND_TOPMOST, x, y, pw, ph, HudNative.SWP_NOACTIVATE);
                double after = 1.0;
                try { after = VisualTreeHelper.GetDpi(win).DpiScaleX; } catch (Exception) { }
                if (Math.Abs(after - scale) < 0.001) break;
            }
        }

        // ------------------------------------------------------------------ content

        private Card CardFor(HudKind k)
        {
            switch (k)
            {
                case HudKind.Slider: return slider;
                case HudKind.Media: return media;
                case HudKind.Seek: return seek;
                default: return square;
            }
        }

        private static string S(string s) { return s ?? ""; }

        private void Update(HudInfo i, bool animate)
        {
            switch (i.Kind)
            {
                case HudKind.Slider:
                    sTitle.Text = S(i.Title);
                    sValue.Text = S(i.ValueText);
                    sLeft.Set(i.LeftIcon);
                    sRight.Set(i.RightIcon);
                    SetWidth(sFill, SliderTrackW * Clamp01(i.Value), animate);
                    break;
                case HudKind.Square:
                    qIcon.Set(i.Icon);
                    qTitle.Text = S(i.Title);
                    qSub.Text = S(i.Subtitle);
                    break;
                case HudKind.Media:
                    mTitle.Text = S(i.Title);
                    mSub.Text = S(i.Subtitle);
                    mIcon.Set(i.Icon);
                    mArt.Set(Decode(i.Artwork), i.Artwork);
                    break;
                case HudKind.Seek:
                    kTitle.Text = S(i.Title);
                    kValue.Text = S(i.ValueText);
                    kLeft.Text = S(i.LeftText);
                    kRight.Text = S(i.RightText);
                    SetWidth(kFill, SeekTrackW * Clamp01(i.Value), animate);
                    kArt.Set(Decode(i.Artwork), i.Artwork);
                    break;
            }
        }

        private static double Clamp01(double v)
        {
            if (double.IsNaN(v)) return 0;
            return v < 0 ? 0 : (v > 1 ? 1 : v);
        }

        private static void SetWidth(FrameworkElement e, double w, bool animate)
        {
            if (animate)
            {
                DoubleAnimation a = new DoubleAnimation(w, TimeSpan.FromMilliseconds(FillMs));
                a.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
                e.BeginAnimation(FrameworkElement.WidthProperty, a);
            }
            else
            {
                e.BeginAnimation(FrameworkElement.WidthProperty, null);
                e.Width = w;
            }
        }

        private ImageSource Decode(byte[] data)
        {
            if (data == null || data.Length == 0) return null;
            if (ReferenceEquals(data, lastArtBytes)) return lastArtImage;
            ImageSource img = null;
            try
            {
                BitmapImage bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.StreamSource = new MemoryStream(data);
                bi.DecodePixelWidth = 128;
                bi.EndInit();
                bi.Freeze();
                img = bi;
            }
            catch (Exception) { img = null; }
            lastArtBytes = data;
            lastArtImage = img;
            return img;
        }

        // ------------------------------------------------------------------ visual tree

        private void EnsureWindow()
        {
            if (win != null) return;

            slide = new TranslateTransform();
            root = new Grid { RenderTransform = slide, Opacity = 0, SnapsToDevicePixels = true };
            Grid host = new Grid { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, M, 0, 0) };
            root.Children.Add(host);

            BuildSlider(); BuildSquare(); BuildMedia(); BuildSeek();
            Card[] all = new Card[] { slider, square, media, seek };
            foreach (Card c in all) { c.Root.Visibility = Visibility.Collapsed; host.Children.Add(c.Root); }

            win = new Window
            {
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                ShowInTaskbar = false,
                Topmost = true,
                ShowActivated = false,
                Focusable = false,
                ResizeMode = ResizeMode.NoResize,
                SizeToContent = SizeToContent.Manual,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -32000, Top = -32000, Width = 340, Height = 140,
                Content = root,
                UseLayoutRounding = true
            };
            TextOptions.SetTextFormattingMode(win, TextFormattingMode.Display);
            win.SourceInitialized += delegate
            {
                IntPtr h = new WindowInteropHelper(win).Handle;
                long ex = HudNative.GetExStyle(h);
                ex |= HudNative.WS_EX_NOACTIVATE | HudNative.WS_EX_TOOLWINDOW | HudNative.WS_EX_TRANSPARENT | HudNative.WS_EX_TOPMOST;
                HudNative.SetExStyle(h, ex);
            };
            hwnd = new WindowInteropHelper(win).EnsureHandle();

            timer = new DispatcherTimer(DispatcherPriority.Normal, dispatcher);
            timer.Interval = TimeSpan.FromSeconds(DwellSeconds);
            timer.Tick += delegate { OnTimer(); };
        }

        private sealed class Card
        {
            public Border Root;
            public Canvas C;
            public double W, H;
        }

        private sealed class Icon
        {
            public Grid Box;
            public TextBlock T;
            public void Set(HudIcon i)
            {
                string g = Icons.Glyph(i);
                T.Text = g;
                Box.Visibility = g.Length == 0 ? Visibility.Hidden : Visibility.Visible;
            }
        }

        private sealed class Art
        {
            public Border Tile;
            public TextBlock Note;
            private byte[] lastRef;
            private bool hasLast;

            public void Set(ImageSource img, byte[] src)
            {
                if (hasLast && ReferenceEquals(src, lastRef)) return;
                hasLast = true; lastRef = src;
                if (img != null)
                {
                    ImageBrush b = new ImageBrush(img) { Stretch = Stretch.UniformToFill };
                    Tile.Background = b;
                    Note.Visibility = Visibility.Collapsed;
                }
                else
                {
                    Tile.Background = Placeholder();
                    Note.Visibility = Visibility.Visible;
                }
            }

            private static Brush Placeholder()
            {
                LinearGradientBrush g = new LinearGradientBrush();
                g.StartPoint = new Point(0, 1); g.EndPoint = new Point(1, 0);
                g.GradientStops.Add(new GradientStop(Colors.Black, 0));
                g.GradientStops.Clear();
                g.GradientStops.Add(new GradientStop(ColorOf("#3FB59A"), 0.0));
                g.GradientStops.Add(new GradientStop(ColorOf("#2C6FCB"), 0.6));
                g.GradientStops.Add(new GradientStop(ColorOf("#4C57C9"), 1.0));
                g.Freeze();
                return g;
            }
        }

        private static Color ColorOf(string hex) { return (Color)ColorConverter.ConvertFromString(hex); }

        private static Brush Br(string hex)
        {
            SolidColorBrush b = new SolidColorBrush(ColorOf(hex));
            b.Freeze();
            return b;
        }

        private static Card NewCard(double w, double h, double radius)
        {
            Card c = new Card { W = w, H = h };
            c.C = new Canvas { Width = w - 2, Height = h - 2 };
            Border highlight = new Border
            {
                CornerRadius = new CornerRadius(radius - 1),
                IsHitTestVisible = false,
                Background = new LinearGradientBrush(new GradientStopCollection {
                    new GradientStop(ColorOf("#18FFFFFF"), 0.0),
                    new GradientStop(ColorOf("#00FFFFFF"), 0.55) }, 90)
            };
            Grid inner = new Grid();
            inner.Children.Add(highlight);
            inner.Children.Add(c.C);
            c.Root = new Border
            {
                Width = w, Height = h,
                CornerRadius = new CornerRadius(radius),
                Background = CardFillBrush,
                BorderBrush = CardStrokeBrush,
                BorderThickness = new Thickness(1),
                SnapsToDevicePixels = true,
                Child = inner,
                Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    BlurRadius = 24, ShadowDepth = 8, Direction = 270, Opacity = 0.4, Color = Colors.Black
                }
            };
            return c;
        }

        private static TextBlock Text(Canvas cv, double size, FontWeight weight, Brush brush, double left, double top, double width, TextAlignment align)
        {
            TextBlock t = new TextBlock
            {
                FontFamily = TextFont, FontSize = size, FontWeight = weight, Foreground = brush,
                Width = width, TextAlignment = align, TextTrimming = TextTrimming.CharacterEllipsis,
                TextWrapping = TextWrapping.NoWrap
            };
            TextOptions.SetTextFormattingMode(t, TextFormattingMode.Display);
            Canvas.SetLeft(t, left); Canvas.SetTop(t, top);
            cv.Children.Add(t);
            return t;
        }

        private static Icon MakeIcon(Canvas cv, double size, double boxSize, Brush brush, double left, double top)
        {
            Icon ic = new Icon();
            ic.Box = new Grid { Width = boxSize, Height = boxSize };
            ic.T = new TextBlock
            {
                FontFamily = IconFont, FontSize = size, Foreground = brush,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
            TextOptions.SetTextFormattingMode(ic.T, TextFormattingMode.Display);
            ic.Box.Children.Add(ic.T);
            Canvas.SetLeft(ic.Box, left); Canvas.SetTop(ic.Box, top);
            cv.Children.Add(ic.Box);
            return ic;
        }

        private static Art MakeArt(Canvas cv, double size, double left, double top)
        {
            Art a = new Art();
            a.Tile = new Border
            {
                Width = size, Height = size, CornerRadius = new CornerRadius(10),
                BorderBrush = Br("#33FFFFFF"), BorderThickness = new Thickness(1)
            };
            a.Note = new TextBlock
            {
                Text = Icons.MusicNote, FontFamily = IconFont, FontSize = size * 0.45,
                Foreground = Br("#CCFFFFFF"),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
            a.Tile.Child = a.Note;
            Canvas.SetLeft(a.Tile, left); Canvas.SetTop(a.Tile, top);
            cv.Children.Add(a.Tile);
            a.Set(null, null);
            return a;
        }

        private static Border Bar(Canvas cv, double left, double top, double w, double h, Brush fill)
        {
            Border b = new Border { Width = w, Height = h, CornerRadius = new CornerRadius(h / 2), Background = fill };
            Canvas.SetLeft(b, left); Canvas.SetTop(b, top);
            cv.Children.Add(b);
            return b;
        }

        private void BuildSlider()
        {
            slider = NewCard(268, 60, 16);
            Canvas c = slider.C;
            sTitle = Text(c, 13, FontWeights.SemiBold, SecondaryBrush, 15, 8, 160, TextAlignment.Left);
            sValue = Text(c, 13, FontWeights.SemiBold, SecondaryBrush, 175, 8, 77, TextAlignment.Right);
            sLeft = MakeIcon(c, 13, 18, SecondaryBrush, 14, 27);
            sRight = MakeIcon(c, 15, 18, SecondaryBrush, 235, 27);
            Bar(c, 39, 33, SliderTrackW, 7, TrackBrush);
            sFill = Bar(c, 39, 33, 0, 7, FillBrush);
            Brush dot = DotBrush;
            for (int k = 0; k < 16; k++)
            {
                Border d = new Border { Width = 3, Height = 3, CornerRadius = new CornerRadius(1.5), Background = dot };
                Canvas.SetLeft(d, 39 + k * (SliderTrackW - 3) / 15.0);
                Canvas.SetTop(d, 45);
                c.Children.Add(d);
            }
        }

        private void BuildSquare()
        {
            square = NewCard(120, 120, 24);
            Canvas c = square.C;
            qIcon = MakeIcon(c, 34, 44, PrimaryBrush, 36, 18);
            qTitle = Text(c, 15, FontWeights.Bold, PrimaryBrush, 6, 68, 106, TextAlignment.Center);
            qSub = Text(c, 14, FontWeights.SemiBold, SecondaryBrush, 6, 88, 106, TextAlignment.Center);
        }

        private void BuildMedia()
        {
            media = NewCard(258, 64, 20);
            Canvas c = media.C;
            mArt = MakeArt(c, 42, 11, 10);
            mTitle = Text(c, 15, FontWeights.Bold, PrimaryBrush, 64, 10, 136, TextAlignment.Left);
            mSub = Text(c, 13, FontWeights.Normal, SecondaryBrush, 64, 32, 136, TextAlignment.Left);
            Border btn = new Border { Width = 36, Height = 36, CornerRadius = new CornerRadius(10), Background = ButtonBrush };
            Canvas.SetLeft(btn, 209); Canvas.SetTop(btn, 13);
            c.Children.Add(btn);
            mIcon = MakeIcon(c, 16, 36, PrimaryBrush, 209, 13);
        }

        private void BuildSeek()
        {
            seek = NewCard(300, 70, 20);
            Canvas c = seek.C;
            kArt = MakeArt(c, 46, 11, 11);
            kTitle = Text(c, 15, FontWeights.Bold, PrimaryBrush, 69, 10, 150, TextAlignment.Left);
            kValue = Text(c, 14, FontWeights.SemiBold, SecondaryBrush, 219, 11, 65, TextAlignment.Right);
            kLeft = Text(c, 13, FontWeights.Normal, SecondaryBrush, 69, 38, 36, TextAlignment.Left);
            Bar(c, 107, 46, SeekTrackW, 5, TrackBrush);
            kFill = Bar(c, 107, 46, 0, 5, FillBrush);
            kRight = Text(c, 13, FontWeights.Normal, SecondaryBrush, 248, 38, 36, TextAlignment.Right);
        }
    }
}
