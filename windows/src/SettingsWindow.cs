// Edge Control for Windows - settings window controller (C# 5).
// The window is defined in ui/SettingsWindow.xaml (embedded as EdgeControl.SettingsWindow.xaml) and
// loaded with XamlReader. Controls with Tag="FieldName" are bound by reflection to Settings fields
// (CheckBox/bool, Slider/double, ComboBox/enum, TextBox/string).
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;

namespace EdgeControl
{
    public sealed class SettingsWindowController
    {
        private const string ResourceName = "EdgeControl.SettingsWindow.xaml";
        private const string IdleHint = "Slide an edge or double-tap a corner";
        private const double ActivityHold = 1.5, ActivityFade = 0.35;
        private const double WheelFactor = 0.28;      // DIPs per wheel delta unit (one 120 notch = ~34 px)
        private const double ScrollDuration = 0.16;   // seconds, ease-out
        private const double PillThumb = 44;
        private static readonly string[] CornerTitles = { "Top left", "Top right", "Bottom left", "Bottom right" };
        private static readonly string[] CornerSuffix = { "TopLeft", "TopRight", "BottomLeft", "BottomRight" };

        private sealed class FieldBinding
        {
            public FrameworkElement Control;
            public FieldInfo Field;
        }

        private sealed class CornerBlock
        {
            public Corner Corner;
            public FrameworkElement ShortcutRow, UrlRow, AppRow;
            public TextBox[] Slots;          // one captured key per box
            public TextBlock ShortcutHint;
            public FieldInfo ShortcutField;
        }

        private sealed class Pill
        {
            public Slider Slider;
            public Grid Host;
            public TextBlock Icon, Label, Value;
        }

        private readonly Settings settings;
        private readonly GestureEngine engine;
        private readonly Func<StatusInfo> status;
        private readonly Action quit;
        private readonly IHudSink hud;
        private readonly ILevels levels;
        private readonly Updater updater;

        private Window window;
        private IntPtr hwnd;
        private bool exiting, syncing, micaActive, themeApplied, lastDark;
        private Color lastAccent;
        private Dictionary<string, Color> palette;
        private readonly List<FieldBinding> bindings = new List<FieldBinding>();
        private readonly List<Border> dependents = new List<Border>();
        private readonly List<CornerBlock> cornerBlocks = new List<CornerBlock>();
        private readonly List<Pill> pills = new List<Pill>();
        private DispatcherTimer timer;
        private EventHandler settingsChangedHandler, updaterHandler;
        private UserPreferenceChangedEventHandler prefHandler;

        // named elements
        private TextBlock statusText, caption, legend, mediaStripDesc;
        private TextBlock leftEdgeIcon, leftEdgeTitle, leftEdgeDesc, rightEdgeIcon, rightEdgeTitle, rightEdgeDesc;
        private TextBlock updateVersion, updateMessage;
        private Button checkButton, installButton;
        private ProgressBar updateProgress;
        private Border updatesCard;
        private Ellipse statusDot;
        private Canvas pad;
        private Border padBorder;
        private ScrollViewer scroller;

        // preview shapes
        private Rectangle leftZone, rightZone, stripZone, leftFill, rightFill;
        private readonly Rectangle[] cornerZones = new Rectangle[4];
        private readonly TextBlock[] cornerIcons = new TextBlock[4];
        private readonly TextBlock[] stripIcons = new TextBlock[3];
        private TextBlock leftIcon, rightIcon, leftPct, rightPct;
        private Ellipse finger;
        private readonly Dictionary<Shape, string> currentFill = new Dictionary<Shape, string>();
        private string layoutKey;
        private double barTop, barHeight, lastLevelAt = -100, leftLevel = -2, rightLevel = -2;
        private string lastActivity;
        private double lastActivityAt = -100;
        private int captionMode = -1; // 0 = hint, 1 = activity

        // smooth scrolling
        private bool scrollAnimating;
        private double scrollFrom, scrollTo, scrollStart;

        // shortcut capture
        private const int SlotCount = 3;
        private TextBox capturingBox;

        public SettingsWindowController(Settings settings, GestureEngine engine, Func<StatusInfo> status, Action quit,
                                        IHudSink hud, ILevels levels, Updater updater)
        {
            if (settings == null) throw new ArgumentNullException("settings");
            this.settings = settings;
            this.engine = engine;
            this.status = status;
            this.quit = quit;
            this.hud = hud;
            this.levels = levels;
            this.updater = updater;
        }

        // ------------------------------------------------------------------ public API

        /// <summary>UI thread. Creates the window on first use, restores it if minimized and activates it.</summary>
        public void Show()
        {
            if (exiting) return;
            if (window == null) Create();
            SyncFromSettings();
            RefreshStatus();
            RefreshUpdater();
            if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
            window.Show();
            if (!window.Activate())
            {
                window.Topmost = true;
                window.Topmost = false;
                window.Activate();
            }
        }

        /// <summary>UI thread. Recomputes the status line from the status callback.</summary>
        public void RefreshStatus()
        {
            if (window == null || statusText == null) return;
            StatusInfo si = null;
            try { if (status != null) si = status(); }
            catch (Exception) { }

            string text, dot;
            if (!settings.Enabled)
            {
                text = "Paused";
                dot = "TextTertiary";
            }
            else if (si == null)
            {
                text = "Running";
                dot = "Success";
            }
            else if (si.TouchpadCount > 0)
            {
                text = si.TouchpadCount == 1 ? "Precision touchpad connected"
                    : si.TouchpadCount.ToString(CultureInfo.CurrentCulture) + " precision touchpads connected";
                dot = "Success";
            }
            else
            {
                text = "No precision touchpad found — a Windows Precision Touchpad is required";
                dot = "Caution";
            }
            if (si != null && settings.Enabled)
            {
                if (si.BrightnessSupported == false) text += " · brightness not supported on this display";
                if (si.MediaSessionSupported == false) text += " · media seek unavailable";
            }
            statusText.Text = text;
            if (statusDot != null) statusDot.SetResourceReference(Shape.FillProperty, dot);
        }

        /// <summary>Really closes the window (application exit).</summary>
        public void CloseForExit()
        {
            exiting = true;
            Detach();
            if (window != null)
            {
                try { window.Close(); }
                catch (Exception) { }
            }
        }

        // ------------------------------------------------------------------ creation

        private void Create()
        {
            Assembly asm = typeof(SettingsWindowController).Assembly;
            using (Stream s = asm.GetManifestResourceStream(ResourceName))
            {
                if (s == null) throw new InvalidOperationException("Missing embedded resource " + ResourceName);
                window = (Window)XamlReader.Load(s);
            }

            double maxH = Math.Max(300, SystemParameters.WorkArea.Height - 8);
            window.MaxHeight = maxH;
            if (window.Height > maxH) window.Height = maxH;
            window.MinHeight = Math.Min(window.MinHeight, maxH);

            statusText = Find<TextBlock>("StatusText");
            statusDot = Find<Ellipse>("StatusDot");
            caption = Find<TextBlock>("ActivityCaption");
            legend = Find<TextBlock>("LegendText");
            mediaStripDesc = Find<TextBlock>("MediaStripDesc");
            leftEdgeIcon = Find<TextBlock>("LeftEdgeIcon");
            leftEdgeTitle = Find<TextBlock>("LeftEdgeTitle");
            leftEdgeDesc = Find<TextBlock>("LeftEdgeDesc");
            rightEdgeIcon = Find<TextBlock>("RightEdgeIcon");
            rightEdgeTitle = Find<TextBlock>("RightEdgeTitle");
            rightEdgeDesc = Find<TextBlock>("RightEdgeDesc");
            pad = Find<Canvas>("PadCanvas");
            padBorder = Find<Border>("Pad");
            scroller = Find<ScrollViewer>("Scroller");

            TextBlock version = Find<TextBlock>("VersionText");
            if (version != null) version.Text = "Version " + SafeVersion();
            Button quitButton = Find<Button>("QuitButton");
            if (quitButton != null)
                quitButton.Click += delegate { if (quit != null) quit(); };

            BuildCorners();
            BuildHudButtons();
            BuildPills();
            BuildUpdates();
            Walk(window);
            BuildPreview();
            HookScrolling();
            ApplyTheme(true);

            window.SourceInitialized += OnSourceInitialized;
            window.Closing += OnClosing;
            window.IsVisibleChanged += delegate { UpdateTimer(); };
            window.StateChanged += delegate { UpdateTimer(); };

            timer = new DispatcherTimer(DispatcherPriority.Render, window.Dispatcher);
            timer.Interval = TimeSpan.FromMilliseconds(33);
            timer.Tick += delegate { UpdatePreview(); };

            if (engine != null) lastActivity = engine.ActivityText;

            Dispatcher d = window.Dispatcher;
            settingsChangedHandler = delegate
            {
                d.BeginInvoke(new Action(delegate
                {
                    if (window == null || exiting) return;
                    SyncFromSettings();
                    RefreshStatus();
                }));
            };
            settings.Changed += settingsChangedHandler;

            if (updater != null)
            {
                updaterHandler = delegate
                {
                    d.BeginInvoke(new Action(delegate
                    {
                        if (window == null || exiting) return;
                        RefreshUpdater();
                    }));
                };
                updater.Changed += updaterHandler;
            }

            prefHandler = delegate { d.BeginInvoke(new Action(delegate { ApplyTheme(false); })); };
            SystemEvents.UserPreferenceChanged += prefHandler;

            SyncFromSettings();
            RefreshUpdater();
        }

        private T Find<T>(string name) where T : class
        {
            return window.FindName(name) as T;
        }

        private static string SafeVersion()
        {
            try { return Updater.CurrentVersion; }
            catch (Exception) { return "1.0.0"; }
        }

        private void Detach()
        {
            if (timer != null) timer.Stop();
            StopScrollAnimation();
            if (settingsChangedHandler != null) { settings.Changed -= settingsChangedHandler; settingsChangedHandler = null; }
            if (updaterHandler != null && updater != null) { updater.Changed -= updaterHandler; updaterHandler = null; }
            if (prefHandler != null) { SystemEvents.UserPreferenceChanged -= prefHandler; prefHandler = null; }
        }

        private void OnClosing(object sender, CancelEventArgs e)
        {
            if (!exiting)
            {
                e.Cancel = true;
                window.Hide();
            }
        }

        private void UpdateTimer()
        {
            if (timer == null) return;
            bool run = !exiting && window.IsVisible && window.WindowState != WindowState.Minimized;
            if (run && !timer.IsEnabled) { UpdatePreview(); timer.Start(); }
            else if (!run && timer.IsEnabled) timer.Stop();
        }

        // ------------------------------------------------------------------ theme / backdrop

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            hwnd = new WindowInteropHelper(window).Handle;
            HwndSource src = HwndSource.FromHwnd(hwnd);
            if (src != null)
            {
                src.AddHook(WndProc);
                src.CompositionTarget.BackgroundColor = Colors.Transparent;
                window.Background = Brushes.Transparent;
                micaActive = Theme.TryEnableMica(hwnd);
                if (!micaActive)
                {
                    src.CompositionTarget.BackgroundColor = lastDark ? Color.FromRgb(0x20, 0x20, 0x20) : Color.FromRgb(0xF3, 0xF3, 0xF3);
                    window.SetResourceReference(Control.BackgroundProperty, "WindowFill");
                }
            }
            Theme.SetTitleBarDark(hwnd, lastDark);
        }

        private IntPtr WndProc(IntPtr h, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == ThemeNative.WM_SETTINGCHANGE || msg == ThemeNative.WM_DWMCOLORIZATIONCOLORCHANGED)
                window.Dispatcher.BeginInvoke(new Action(delegate { ApplyTheme(false); }));
            return IntPtr.Zero;
        }

        private void ApplyTheme(bool force)
        {
            if (window == null || exiting) return;
            bool dark = Theme.IsDarkMode();
            Dictionary<string, Color> pal = Theme.Palette(dark);
            Color accent = pal["Accent"];
            if (!force && themeApplied && dark == lastDark && accent == lastAccent) return;
            foreach (KeyValuePair<string, Color> kv in pal)
            {
                SolidColorBrush b = new SolidColorBrush(kv.Value);
                b.Freeze();
                window.Resources[kv.Key] = b;
            }
            palette = pal;
            lastDark = dark;
            lastAccent = accent;
            themeApplied = true;
            if (hwnd != IntPtr.Zero)
            {
                Theme.SetTitleBarDark(hwnd, dark);
                if (!micaActive)
                {
                    HwndSource src = HwndSource.FromHwnd(hwnd);
                    if (src != null) src.CompositionTarget.BackgroundColor = pal["WindowFill"];
                }
            }
            UpdatePills();
        }

        // ------------------------------------------------------------------ reflection binding

        private void Walk(object node)
        {
            DependencyObject d = node as DependencyObject;
            if (d == null) return;
            FrameworkElement fe = d as FrameworkElement;
            if (fe != null)
            {
                string tag = fe.Tag as string;
                if (!string.IsNullOrEmpty(tag) && (fe is CheckBox || fe is Slider || fe is ComboBox || fe is TextBox))
                {
                    FieldInfo f = typeof(Settings).GetField(tag, BindingFlags.Public | BindingFlags.Instance);
                    if (f != null) Bind(fe, f);
                }
                Border b = fe as Border;
                if (b != null && !string.IsNullOrEmpty(b.Uid)) dependents.Add(b);
            }
            foreach (object child in LogicalTreeHelper.GetChildren(d)) Walk(child);
        }

        private void Bind(FrameworkElement control, FieldInfo field)
        {
            CheckBox cb = control as CheckBox;
            Slider sl = control as Slider;
            ComboBox combo = control as ComboBox;
            TextBox tb = control as TextBox;
            if (cb != null && field.FieldType == typeof(bool))
            {
                cb.Checked += delegate { Write(field, true); };
                cb.Unchecked += delegate { Write(field, false); };
            }
            else if (sl != null && field.FieldType == typeof(double))
            {
                sl.ValueChanged += delegate { Write(field, Math.Round(sl.Value, 3)); };
            }
            else if (tb != null && field.FieldType == typeof(string))
            {
                // commit on LostFocus / Enter, never per keystroke
                tb.LostFocus += delegate { Write(field, tb.Text.Trim()); };
                tb.PreviewKeyDown += delegate(object s, KeyEventArgs e)
                {
                    if (e.Key == Key.Enter || e.Key == Key.Return) Write(field, tb.Text.Trim());
                };
            }
            else if (combo != null && field.FieldType.IsEnum)
            {
                if (combo.Items.Count == 0)
                {
                    if (field.FieldType == typeof(CornerAction))
                    {
                        foreach (CornerAction a in CornerActions.All)
                            combo.Items.Add(new ComboBoxItem { Content = CornerActions.Label(a), Tag = a });
                    }
                    else
                    {
                        foreach (object v in Enum.GetValues(field.FieldType))
                            combo.Items.Add(new ComboBoxItem { Content = v.ToString(), Tag = v });
                    }
                }
                combo.SelectionChanged += delegate
                {
                    ComboBoxItem item = combo.SelectedItem as ComboBoxItem;
                    if (item != null && item.Tag != null) Write(field, item.Tag);
                };
            }
            else return;
            FieldBinding bnd = new FieldBinding();
            bnd.Control = control;
            bnd.Field = field;
            bindings.Add(bnd);
        }

        private void Write(FieldInfo field, object value)
        {
            if (syncing) return;
            try
            {
                object old = field.GetValue(settings);
                if (object.Equals(old, value)) { UpdateDerived(); return; }
                field.SetValue(settings, value);
                settings.Clamp();
            }
            catch (Exception) { return; }
            UpdateDerived();
            if (field.Name == "Enabled") RefreshStatus();
            settings.NotifyChanged();
        }

        private void SyncFromSettings()
        {
            if (window == null) return;
            syncing = true;
            try
            {
                foreach (FieldBinding b in bindings)
                {
                    object v = b.Field.GetValue(settings);
                    CheckBox cb = b.Control as CheckBox;
                    Slider sl = b.Control as Slider;
                    ComboBox combo = b.Control as ComboBox;
                    TextBox tb = b.Control as TextBox;
                    if (cb != null) cb.IsChecked = (bool)v;
                    else if (sl != null) sl.Value = (double)v;
                    else if (tb != null)
                    {
                        string text = (v as string) ?? "";
                        if (!tb.IsKeyboardFocusWithin && tb.Text != text) tb.Text = text;
                    }
                    else if (combo != null)
                    {
                        foreach (object o in combo.Items)
                        {
                            ComboBoxItem item = o as ComboBoxItem;
                            if (item != null && object.Equals(item.Tag, v)) { combo.SelectedItem = item; break; }
                        }
                    }
                }
                foreach (CornerBlock cbk in cornerBlocks) RefreshShortcutBox(cbk);
            }
            finally { syncing = false; }
            UpdateDerived();
        }

        /// <summary>Dependent rows, value labels, corner detail rows and side-dependent labels.</summary>
        private void UpdateDerived()
        {
            foreach (Border b in dependents)
            {
                bool on = true;
                foreach (string part in b.Uid.Split(','))
                {
                    FieldInfo f = typeof(Settings).GetField(part.Trim(), BindingFlags.Public | BindingFlags.Instance);
                    if (f != null && f.FieldType == typeof(bool) && !(bool)f.GetValue(settings)) on = false;
                }
                b.IsEnabled = on;
            }

            foreach (CornerBlock cb in cornerBlocks)
            {
                CornerAction a = settings.ActionFor(cb.Corner);
                SetVisible(cb.ShortcutRow, a == CornerAction.CustomShortcut);
                SetVisible(cb.UrlRow, a == CornerAction.OpenUrl);
                SetVisible(cb.AppRow, a == CornerAction.OpenApp);
            }

            UpdatePills();

            bool swap = settings.SwapSides, swapTb = settings.SwapTopBottom;
            SetEdgeRow(leftEdgeIcon, leftEdgeTitle, leftEdgeDesc, "Left edge", !swap);
            SetEdgeRow(rightEdgeIcon, rightEdgeTitle, rightEdgeDesc, "Right edge", swap);
            if (mediaStripDesc != null)
                mediaStripDesc.Text = "Control music and video from the " + (swapTb ? "top" : "bottom") + " edge";
            if (legend != null)
                legend.Text = "Left: " + (swap ? "Volume" : "Brightness") + "   ·   Right: " + (swap ? "Brightness" : "Volume")
                    + "   ·   " + (swapTb ? "Top" : "Bottom") + ": Media";
        }

        private static void SetVisible(FrameworkElement e, bool visible)
        {
            if (e != null) e.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        }

        private static void SetEdgeRow(TextBlock icon, TextBlock title, TextBlock desc, string side, bool brightness)
        {
            if (icon != null) icon.Text = Icons.Glyph(brightness ? HudIcon.Brightness : HudIcon.Volume);
            if (title != null) title.Text = side + " · " + (brightness ? "Brightness" : "Volume");
            if (desc != null) desc.Text = brightness ? "Slide up or down to change screen brightness" : "Slide up or down to change the volume";
        }

        private static string FormatSeconds(double s)
        {
            int secs = (int)Math.Round(s);
            if (secs < 60) return secs + " s";
            if (secs % 60 == 0) return (secs / 60) + " min";
            return (secs / 60.0).ToString("0.#", CultureInfo.CurrentCulture) + " min";
        }

        // ------------------------------------------------------------------ corner blocks

        private void BuildCorners()
        {
            StackPanel host = Find<StackPanel>("CornersHost");
            if (host == null) return;
            Style card = (Style)window.FindResource("Card");
            Style rowTitle = (Style)window.FindResource("RowTitle");
            for (int i = 0; i < 4; i++)
            {
                string suf = CornerSuffix[i];
                CornerBlock block = new CornerBlock();
                block.Corner = (Corner)i;

                Border cardBorder = new Border();
                cardBorder.Style = card;
                cardBorder.Uid = "CornersEnabled";
                cardBorder.MinHeight = 54;
                cardBorder.Padding = new Thickness(16, 8, 16, 8);
                StackPanel body = new StackPanel();
                cardBorder.Child = body;

                Grid head = new Grid();
                head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                Grid glyph = new Grid { Width = 20, Height = 15, Margin = new Thickness(4, 0, 18, 0), VerticalAlignment = VerticalAlignment.Center };
                Border outline = new Border { BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(3) };
                outline.SetResourceReference(Border.BorderBrushProperty, "TextSecondary");
                Border dot = new Border { Width = 6, Height = 5, CornerRadius = new CornerRadius(1), Margin = new Thickness(3) };
                dot.SetResourceReference(Border.BackgroundProperty, "Accent");
                dot.HorizontalAlignment = (i == 1 || i == 3) ? HorizontalAlignment.Right : HorizontalAlignment.Left;
                dot.VerticalAlignment = i >= 2 ? VerticalAlignment.Bottom : VerticalAlignment.Top;
                glyph.Children.Add(outline);
                glyph.Children.Add(dot);
                head.Children.Add(glyph);

                TextBlock title = new TextBlock { Text = CornerTitles[i], Style = rowTitle, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(title, 1);
                head.Children.Add(title);

                ComboBox combo = new ComboBox();
                combo.Tag = "Corner" + suf;
                Grid.SetColumn(combo, 2);
                head.Children.Add(combo);
                body.Children.Add(head);

                // details: shortcut capture / URL / app (only the one the action needs is visible)
                StackPanel details = new StackPanel { Margin = new Thickness(38, 0, 0, 0) };
                body.Children.Add(details);

                // Shortcut: up to three keys, each captured in its own box (like the Mac app's three key slots).
                StackPanel scPanel = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
                Grid scRow = new Grid();
                block.Slots = new TextBox[SlotCount];
                for (int k = 0; k < SlotCount; k++)
                {
                    if (k > 0)
                    {
                        scRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                        TextBlock plus = new TextBlock { Text = "+", Margin = new Thickness(8, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
                        plus.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
                        Grid.SetColumn(plus, scRow.ColumnDefinitions.Count - 1);
                        scRow.Children.Add(plus);
                    }
                    scRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    TextBox slot = new TextBox();
                    slot.IsReadOnly = true;
                    slot.IsReadOnlyCaretVisible = false;
                    slot.Cursor = Cursors.Hand;
                    slot.TextAlignment = TextAlignment.Center;
                    AutomationProperties.SetHelpText(slot, "Click, then press one key");
                    AutomationProperties.SetName(slot, CornerTitles[i] + " shortcut key " + (k + 1));
                    Grid.SetColumn(slot, scRow.ColumnDefinitions.Count - 1);
                    scRow.Children.Add(slot);
                    block.Slots[k] = slot;
                    HookSlot(block, k);
                }
                scPanel.Children.Add(scRow);
                TextBlock hint = new TextBlock { Margin = new Thickness(2, 6, 0, 0), FontSize = 12, TextWrapping = TextWrapping.Wrap };
                hint.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
                scPanel.Children.Add(hint);
                block.ShortcutHint = hint;
                block.ShortcutField = typeof(Settings).GetField("Shortcut" + suf);
                block.ShortcutRow = scPanel;
                details.Children.Add(scPanel);

                TextBox url = new TextBox();
                url.Tag = "Url" + suf;
                url.Margin = new Thickness(0, 8, 0, 0);
                AutomationProperties.SetHelpText(url, "https://example.com");
                AutomationProperties.SetName(url, CornerTitles[i] + " URL");
                block.UrlRow = url;
                details.Children.Add(url);

                Grid appRow = new Grid { Margin = new Thickness(0, 8, 0, 0) };
                appRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                appRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                TextBox app = new TextBox();
                app.Tag = "App" + suf;
                AutomationProperties.SetHelpText(app, "Path to an app or shortcut");
                AutomationProperties.SetName(app, CornerTitles[i] + " app");
                Button browse = new Button { Content = "Browse…", Margin = new Thickness(8, 0, 0, 0), Height = 32 };
                Grid.SetColumn(browse, 1);
                FieldInfo appField = typeof(Settings).GetField("App" + suf);
                browse.Click += delegate { BrowseForApp(app, appField); };
                appRow.Children.Add(app);
                appRow.Children.Add(browse);
                block.AppRow = appRow;
                details.Children.Add(appRow);

                SetVisible(block.ShortcutRow, false);
                SetVisible(block.UrlRow, false);
                SetVisible(block.AppRow, false);
                cornerBlocks.Add(block);
                host.Children.Add(cardBorder);
            }
        }

        private void BrowseForApp(TextBox box, FieldInfo field)
        {
            try
            {
                OpenFileDialog dlg = new OpenFileDialog();
                dlg.Title = "Choose an app or shortcut";
                dlg.Filter = "Apps and shortcuts (*.exe;*.lnk)|*.exe;*.lnk|All files (*.*)|*.*";
                dlg.CheckFileExists = true;
                string cur = box.Text;
                try
                {
                    if (!string.IsNullOrEmpty(cur) && File.Exists(cur)) dlg.InitialDirectory = System.IO.Path.GetDirectoryName(cur);
                }
                catch (Exception) { }
                bool? r = window.IsVisible ? dlg.ShowDialog(window) : dlg.ShowDialog();
                if (r == true)
                {
                    box.Text = dlg.FileName;
                    Write(field, dlg.FileName);
                }
            }
            catch (Exception) { }
        }

        // ---- shortcut capture: three boxes, each records ONE key press (modifier or normal key)

        private void HookSlot(CornerBlock block, int index)
        {
            TextBox box = block.Slots[index];
            box.GotKeyboardFocus += delegate { BeginCapture(block, index); };
            box.LostKeyboardFocus += delegate { EndCapture(block, index); };
            box.PreviewKeyDown += delegate(object s, KeyEventArgs e) { OnSlotKey(block, index, e); };
        }

        /// <summary>The stored shortcut ("Ctrl+Alt+T") split into its key tokens, in slot order (always SlotCount long).</summary>
        internal static string[] SplitSlots(string stored)
        {
            string[] slots = new string[SlotCount];
            for (int i = 0; i < SlotCount; i++) slots[i] = "";
            if (string.IsNullOrEmpty(stored)) return slots;
            int n = 0;
            foreach (string raw in stored.Split('+'))
            {
                string t = raw.Trim();
                if (t.Length == 0) continue;
                if (n >= SlotCount) break;
                slots[n++] = t;
            }
            return slots;
        }

        /// <summary>Joins the non-empty slots back into the stored form, keeping their order.</summary>
        internal static string JoinSlots(string[] slots)
        {
            StringBuilder sb = new StringBuilder();
            foreach (string s in slots)
            {
                if (string.IsNullOrEmpty(s)) continue;
                if (sb.Length > 0) sb.Append('+');
                sb.Append(s);
            }
            return sb.ToString();
        }

        /// <summary>Token for one pressed key: "Ctrl"/"Alt"/"Shift"/"Win" or a key name such as "T", "F5"; null if unsupported.</summary>
        internal static string TokenForKey(Key key)
        {
            switch (key)
            {
                case Key.LeftCtrl: case Key.RightCtrl: return "Ctrl";
                case Key.LeftAlt: case Key.RightAlt: return "Alt";
                case Key.LeftShift: case Key.RightShift: return "Shift";
                case Key.LWin: case Key.RWin: return "Win";
            }
            try
            {
                int vk = KeyInterop.VirtualKeyFromKey(key);
                if (vk <= 0 || vk > 0xFE) return null;
                string name = CustomActions.FormatShortcut(new ushort[] { (ushort)vk });
                if (string.IsNullOrEmpty(name) || CustomActions.ParseShortcut(name) == null) return null;
                return name;
            }
            catch (Exception) { return null; }
        }

        private string[] SlotsOf(CornerBlock block)
        {
            return SplitSlots(block.ShortcutField.GetValue(settings) as string);
        }

        private void BeginCapture(CornerBlock block, int index)
        {
            TextBox box = block.Slots[index];
            capturingBox = box;
            box.Text = "Press a key…";
            box.SetResourceReference(Control.ForegroundProperty, "TextSecondary");
        }

        private void EndCapture(CornerBlock block, int index)
        {
            if (capturingBox == block.Slots[index]) capturingBox = null;
            RefreshShortcutBox(block);
        }

        private void RefreshShortcutBox(CornerBlock block)
        {
            if (block.Slots == null || block.ShortcutField == null) return;
            string[] slots = SlotsOf(block);
            for (int i = 0; i < SlotCount; i++)
            {
                TextBox box = block.Slots[i];
                if (capturingBox == box) continue;
                if (slots[i].Length > 0)
                {
                    box.SetResourceReference(Control.ForegroundProperty, "Text");
                    box.Text = slots[i];
                }
                else
                {
                    box.SetResourceReference(Control.ForegroundProperty, "TextSecondary");
                    box.Text = "Key " + (i + 1);
                }
            }
            if (block.ShortcutHint != null)
            {
                string joined = JoinSlots(slots);
                if (joined.Length == 0)
                    block.ShortcutHint.Text = "Click a box and press one key. Use up to three, for example Ctrl + Alt + T.";
                else if (CustomActions.ParseShortcut(joined) == null)
                    block.ShortcutHint.Text = "Not usable yet: a shortcut needs exactly one normal key (a letter, number, F-key…) plus optional Ctrl, Alt, Shift or Win.";
                else
                    block.ShortcutHint.Text = "Shortcut: " + CustomActions.Normalize(joined) + ". Backspace clears a box.";
            }
        }

        private void OnSlotKey(CornerBlock block, int index, KeyEventArgs e)
        {
            Key key = e.Key;
            if (key == Key.System) key = e.SystemKey;
            else if (key == Key.ImeProcessed) key = e.ImeProcessedKey;
            if (key == Key.Tab) return;                       // keep keyboard navigation working
            if (key == Key.None || key == Key.DeadCharProcessed) return;
            e.Handled = true;
            if (e.IsRepeat) return;
            TextBox box = block.Slots[index];

            if (key == Key.Escape)
            {
                LeaveCapture(block, index);
                return;
            }
            string[] slots = SlotsOf(block);
            if (key == Key.Back || key == Key.Delete)
            {
                slots[index] = "";
                CommitSlots(block, slots);
                LeaveCapture(block, index);
                return;
            }
            string token = TokenForKey(key);
            if (token == null)
            {
                box.Text = "Unsupported key";
                return;
            }
            // The same key twice makes no sense: move it to this box.
            for (int i = 0; i < SlotCount; i++)
                if (i != index && string.Equals(slots[i], token, StringComparison.OrdinalIgnoreCase)) slots[i] = "";
            slots[index] = token;
            CommitSlots(block, slots);

            // Continue with the next empty box so three keys can be pressed one after another.
            int next = -1;
            for (int i = index + 1; i < SlotCount; i++) if (slots[i].Length == 0) { next = i; break; }
            capturingBox = null;
            RefreshShortcutBox(block);
            if (next >= 0) block.Slots[next].Focus();
            else LeaveCapture(block, index);
        }

        /// <summary>Stores the slots as typed (order kept). Incomplete combinations are saved too; they just don't fire.</summary>
        private void CommitSlots(CornerBlock block, string[] slots)
        {
            Write(block.ShortcutField, JoinSlots(slots));
        }

        private void LeaveCapture(CornerBlock block, int index)
        {
            capturingBox = null;
            RefreshShortcutBox(block);
            if (window != null && block.Slots[index].IsKeyboardFocused) window.Focus();
        }

        // ------------------------------------------------------------------ HUD preview buttons

        private void BuildHudButtons()
        {
            WrapPanel panel = Find<WrapPanel>("HudSamplesPanel");
            if (panel == null) return;
            Style pill = (Style)window.FindResource("PillButton");
            IList<KeyValuePair<string, HudInfo>> samples = null;
            try { samples = HudSamples.All(); }
            catch (Exception) { }
            if (samples == null) return;
            foreach (KeyValuePair<string, HudInfo> kv in samples)
            {
                HudInfo info = kv.Value;
                Button b = new Button { Content = kv.Key, Style = pill };
                b.Click += delegate
                {
                    try { if (hud != null) hud.Show(info); }
                    catch (Exception) { }
                };
                panel.Children.Add(b);
            }
        }

        // ------------------------------------------------------------------ pill sliders

        private void BuildPills()
        {
            string[] names = { "EdgeWidth", "Sensitivity", "Seek" };
            foreach (string n in names)
            {
                Pill p = new Pill();
                p.Slider = Find<Slider>(n + "Slider");
                p.Icon = Find<TextBlock>(n + "Icon");
                p.Label = Find<TextBlock>(n + "Label");
                p.Value = Find<TextBlock>(n + "Value");
                if (p.Slider == null) continue;
                p.Host = p.Slider.Parent as Grid;
                pills.Add(p);
                Pill pp = p;
                p.Slider.SizeChanged += delegate { UpdatePillText(pp); };
                p.Slider.ValueChanged += delegate { UpdatePillText(pp); };
                if (p.Icon != null) p.Icon.SizeChanged += delegate { UpdatePillText(pp); };
                if (p.Label != null) p.Label.SizeChanged += delegate { UpdatePillText(pp); };
                if (p.Value != null) p.Value.SizeChanged += delegate { UpdatePillText(pp); };
            }
        }

        private string PillValueText(Pill p)
        {
            string tag = p.Slider.Tag as string;
            if (tag == "EdgeWidthPercent") return settings.EdgeWidthPercent.ToString("0.#", CultureInfo.CurrentCulture) + "%";
            if (tag == "Sensitivity") return settings.Sensitivity.ToString("0.0", CultureInfo.CurrentCulture) + "×";
            if (tag == "SeekSecondsPerSwipe") return FormatSeconds(settings.SeekSecondsPerSwipe);
            return "";
        }

        private void UpdatePills()
        {
            foreach (Pill p in pills)
            {
                if (p.Value != null) p.Value.Text = PillValueText(p);
                UpdatePillText(p);
            }
        }

        /// <summary>Icon, label and value sit on top of the pill: accent-contrast text over the filled part, normal text elsewhere.</summary>
        private void UpdatePillText(Pill p)
        {
            if (palette == null || p.Host == null) return;
            double w = p.Slider.ActualWidth;
            if (w <= PillThumb) return;
            double range = p.Slider.Maximum - p.Slider.Minimum;
            double frac = range > 0 ? (p.Slider.Value - p.Slider.Minimum) / range : 0;
            double fillX = PillThumb + frac * (w - PillThumb);
            Color onFill = palette["AccentText"], normal = palette["Text"];
            normal.A = 0xFF;
            if (!lastDark) normal = Color.FromRgb(0x1B, 0x1B, 0x1B);
            ApplyPillBrush(p.Icon, p.Host, fillX, onFill, normal);
            ApplyPillBrush(p.Label, p.Host, fillX, onFill, normal);
            ApplyPillBrush(p.Value, p.Host, fillX, onFill, normal);
        }

        private static void ApplyPillBrush(TextBlock t, Visual host, double fillX, Color onFill, Color normal)
        {
            if (t == null) return;
            double tw = t.ActualWidth;
            if (tw <= 0) return;
            double left;
            try { left = t.TransformToAncestor(host).Transform(new Point(0, 0)).X; }
            catch (Exception) { return; }
            double tt = (fillX - left) / tw;
            if (tt <= 0) { t.Foreground = new SolidColorBrush(normal); return; }
            if (tt >= 1) { t.Foreground = new SolidColorBrush(onFill); return; }
            LinearGradientBrush g = new LinearGradientBrush();
            g.StartPoint = new Point(0, 0);
            g.EndPoint = new Point(1, 0);
            g.GradientStops.Add(new GradientStop(onFill, 0));
            g.GradientStops.Add(new GradientStop(onFill, tt));
            g.GradientStops.Add(new GradientStop(normal, tt));
            g.GradientStops.Add(new GradientStop(normal, 1));
            t.Foreground = g;
        }

        // ------------------------------------------------------------------ updates card

        private void BuildUpdates()
        {
            updatesCard = Find<Border>("UpdatesCard");
            updateVersion = Find<TextBlock>("UpdateVersion");
            updateMessage = Find<TextBlock>("UpdateMessage");
            checkButton = Find<Button>("CheckUpdatesButton");
            installButton = Find<Button>("InstallUpdateButton");
            updateProgress = Find<ProgressBar>("UpdateProgress");
            if (updater == null)
            {
                SetVisible(updatesCard, false);
                return;
            }
            if (updateVersion != null) updateVersion.Text = "Version " + SafeVersion();
            if (checkButton != null)
                checkButton.Click += delegate { try { updater.CheckAsync(true); } catch (Exception) { } };
            if (installButton != null)
                installButton.Click += delegate { try { updater.InstallAsync(); } catch (Exception) { } };
        }

        private void RefreshUpdater()
        {
            if (updater == null || window == null) return;
            UpdateState st = updater.State;
            if (updateMessage != null) updateMessage.Text = updater.Message ?? "";
            bool busy = st == UpdateState.Checking || st == UpdateState.Downloading || st == UpdateState.Installing;
            if (checkButton != null) checkButton.IsEnabled = !busy;
            if (installButton != null)
            {
                installButton.Visibility = st == UpdateState.Available ? Visibility.Visible : Visibility.Collapsed;
                string latest = updater.LatestVersion;
                installButton.Content = string.IsNullOrEmpty(latest) ? "Update and restart" : "Update to v" + latest.TrimStart('v', 'V') + " and restart";
                installButton.IsEnabled = !busy;
            }
            if (updateProgress != null)
            {
                bool show = st == UpdateState.Downloading || st == UpdateState.Installing;
                updateProgress.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                updateProgress.Value = Math.Max(0, Math.Min(1, updater.Progress));
            }
        }

        // ------------------------------------------------------------------ smooth scrolling

        private void HookScrolling()
        {
            if (scroller == null) return;
            scroller.PreviewMouseWheel += OnPageWheel;
            scroller.PreviewMouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                // grabbing the scroll bar must take over from any running animation
                DependencyObject d = e.OriginalSource as DependencyObject;
                while (d != null && d != scroller)
                {
                    if (d is ScrollBar) { StopScrollAnimation(); break; }
                    d = (d is Visual || d is System.Windows.Media.Media3D.Visual3D) ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
                }
            };
            window.PreviewKeyDown += delegate { StopScrollAnimation(); };
        }

        private bool AnyComboOpen()
        {
            foreach (FieldBinding b in bindings)
            {
                ComboBox c = b.Control as ComboBox;
                if (c != null && c.IsDropDownOpen) return true;
            }
            return false;
        }

        private void OnPageWheel(object sender, MouseWheelEventArgs e)
        {
            if (scroller == null || AnyComboOpen()) return;
            e.Handled = true; // sliders and closed combo boxes must not swallow (or act on) the wheel
            double now = Clock.Now;
            double current = scrollAnimating ? CurrentScrollValue(now) : scroller.VerticalOffset;
            double basis = scrollAnimating ? scrollTo : scroller.VerticalOffset;
            double max = Math.Max(0, scroller.ScrollableHeight);
            double target = Math.Max(0, Math.Min(max, basis - e.Delta * WheelFactor));
            if (!scrollAnimating && Math.Abs(target - current) < 0.01) return;
            scrollFrom = current;
            scrollTo = target;
            scrollStart = now;
            if (!scrollAnimating)
            {
                scrollAnimating = true;
                CompositionTarget.Rendering += OnScrollFrame;
            }
        }

        private double CurrentScrollValue(double now)
        {
            double t = (now - scrollStart) / ScrollDuration;
            if (t >= 1) return scrollTo;
            if (t <= 0) return scrollFrom;
            double inv = 1 - t;
            double ease = 1 - inv * inv * inv; // cubic ease-out
            return scrollFrom + (scrollTo - scrollFrom) * ease;
        }

        private void OnScrollFrame(object sender, EventArgs e)
        {
            if (!scrollAnimating || scroller == null) { StopScrollAnimation(); return; }
            double now = Clock.Now;
            scroller.ScrollToVerticalOffset(CurrentScrollValue(now));
            if (now - scrollStart >= ScrollDuration) StopScrollAnimation();
        }

        private void StopScrollAnimation()
        {
            if (!scrollAnimating) return;
            scrollAnimating = false;
            CompositionTarget.Rendering -= OnScrollFrame;
        }

        // ------------------------------------------------------------------ live preview

        private void BuildPreview()
        {
            if (pad == null) return;
            leftZone = AddZone();
            rightZone = AddZone();
            stripZone = AddZone();
            for (int i = 0; i < 4; i++) cornerZones[i] = AddZone();
            leftFill = AddFill();
            rightFill = AddFill();
            leftIcon = AddGlyph(13);
            rightIcon = AddGlyph(13);
            leftPct = AddPct();
            rightPct = AddPct();
            for (int i = 0; i < 4; i++) cornerIcons[i] = AddGlyph(15);
            for (int i = 0; i < 3; i++) stripIcons[i] = AddGlyph(12);

            finger = new Ellipse();
            finger.Width = finger.Height = 20;
            finger.SetResourceReference(Shape.FillProperty, "Accent");
            finger.SetResourceReference(Shape.StrokeProperty, "PadFill");
            finger.StrokeThickness = 2;
            finger.IsHitTestVisible = false;
            finger.Visibility = Visibility.Hidden;
            pad.Children.Add(finger);

            pad.SizeChanged += delegate
            {
                pad.Clip = new RectangleGeometry(new Rect(0, 0, pad.ActualWidth, pad.ActualHeight), 13, 13);
                UpdatePreview();
            };
        }

        private Rectangle AddZone()
        {
            Rectangle r = new Rectangle();
            r.RadiusX = r.RadiusY = 4;
            r.StrokeThickness = 1;
            r.SetResourceReference(Shape.StrokeProperty, "ZoneStroke");
            SetFill(r, "ZoneFill");
            r.IsHitTestVisible = false;
            pad.Children.Add(r);
            return r;
        }

        private Rectangle AddFill()
        {
            Rectangle r = new Rectangle();
            r.RadiusX = r.RadiusY = 3;
            r.SetResourceReference(Shape.FillProperty, "Accent");
            r.IsHitTestVisible = false;
            r.Visibility = Visibility.Collapsed;
            pad.Children.Add(r);
            return r;
        }

        private TextBlock AddGlyph(double size)
        {
            TextBlock t = new TextBlock();
            t.FontFamily = new FontFamily(Icons.FontFamily);
            t.FontSize = size;
            t.TextAlignment = TextAlignment.Center;
            t.SetResourceReference(TextBlock.ForegroundProperty, "ZoneIcon");
            t.IsHitTestVisible = false;
            t.Visibility = Visibility.Collapsed;
            pad.Children.Add(t);
            return t;
        }

        private TextBlock AddPct()
        {
            TextBlock t = new TextBlock();
            t.FontSize = 10.5;
            t.FontWeight = FontWeights.SemiBold;
            t.Width = 30;
            t.TextAlignment = TextAlignment.Center;
            t.SetResourceReference(TextBlock.ForegroundProperty, "ZoneIcon");
            t.IsHitTestVisible = false;
            t.Visibility = Visibility.Collapsed;
            pad.Children.Add(t);
            return t;
        }

        private void SetFill(Shape s, string key)
        {
            string cur;
            if (currentFill.TryGetValue(s, out cur) && cur == key) return;
            currentFill[s] = key;
            s.SetResourceReference(Shape.FillProperty, key);
        }

        private static void Place(FrameworkElement e, bool visible, double x, double y, double w, double h)
        {
            e.Visibility = visible && w > 0.5 && h > 0.5 ? Visibility.Visible : Visibility.Collapsed;
            if (e.Visibility != Visibility.Visible) return;
            Canvas.SetLeft(e, x);
            Canvas.SetTop(e, y);
            e.Width = w;
            e.Height = h;
        }

        private static void PlaceGlyph(TextBlock t, bool visible, string glyph, double size, double cx, double cy)
        {
            if (!visible || string.IsNullOrEmpty(glyph)) { t.Visibility = Visibility.Collapsed; return; }
            t.Visibility = Visibility.Visible;
            t.Text = glyph;
            t.FontSize = size;
            t.Width = size * 1.8;
            t.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(t, cx - t.Width / 2);
            Canvas.SetTop(t, cy - t.DesiredSize.Height / 2);
        }

        /// <summary>Recomputes all static geometry of the preview (only when size or relevant settings change).</summary>
        private void LayoutPreview(double W, double H)
        {
            double ew = Math.Max(2, Math.Min(15, settings.EdgeWidthPercent)) / 100.0;
            double sw = Math.Max(6, ew * W), sh = Math.Max(5, ew * H);
            bool left = settings.LeftEnabled, right = settings.RightEnabled, strip = settings.BottomEnabled;
            bool swapSides = settings.SwapSides, top = settings.SwapTopBottom;
            bool corners = settings.CornersEnabled;
            double cz = GestureEngine.CornerZone;
            double cw = cz * W, ch = cz * H, gap = 3;

            double sideTop = corners ? ch + gap : 0, sideBottom = corners ? H - ch - gap : H;
            Place(leftZone, left, 0, sideTop, sw, sideBottom - sideTop);
            Place(rightZone, right, W - sw, sideTop, sw, sideBottom - sideTop);
            double bx0 = corners ? cw + gap : (left ? sw : 0);
            double bx1 = corners ? W - cw - gap : (right ? W - sw : W);
            double by = top ? 0 : H - sh;
            Place(stripZone, strip, bx0, by, bx1 - bx0, sh);

            // vertical level bars (brightness / volume), pct label above, icon below
            barTop = sideTop + 15;
            barHeight = Math.Max(0, sideBottom - 18 - barTop);
            double inset = 2, fw = Math.Max(3, sw - 2 * inset);
            Place(leftFill, left && barHeight > 4, inset, barTop, fw, barHeight);
            Place(rightFill, right && barHeight > 4, W - sw + inset, barTop, fw, barHeight);
            double lcx = Math.Max(sw / 2, 15), rcx = W - Math.Max(sw / 2, 15);
            PlaceGlyph(leftIcon, left, Icons.Glyph(swapSides ? HudIcon.Volume : HudIcon.Brightness), 13, lcx, sideBottom - 9);
            PlaceGlyph(rightIcon, right, Icons.Glyph(swapSides ? HudIcon.Brightness : HudIcon.Volume), 13, rcx, sideBottom - 9);
            PlaceTextAt(leftPct, left, lcx, sideTop + 7);
            PlaceTextAt(rightPct, right, rcx, sideTop + 7);
            leftLevel = rightLevel = -2; // force the next level refresh to redraw

            // media strip: previous / play / next at the centers of its thirds
            double sx = bx0, sWidth = bx1 - bx0;
            bool icons = strip && sh >= 12 && sWidth > 60;
            double isz = Math.Min(13, sh - 3);
            HudIcon[] media = { HudIcon.Previous, HudIcon.Play, HudIcon.Next };
            for (int i = 0; i < 3; i++)
                PlaceGlyph(stripIcons[i], icons, Icons.Glyph(media[i]), isz, sx + sWidth * (i * 2 + 1) / 6.0, by + sh / 2);

            // corners with the icon of their configured action
            for (int i = 0; i < 4; i++)
            {
                double x = (i == 1 || i == 3) ? W - cw : 0;
                double y = (i >= 2) ? H - ch : 0;
                Place(cornerZones[i], corners, x, y, cw, ch);
                CornerAction a = settings.ActionFor((Corner)i);
                bool has = corners && a != CornerAction.None;
                cornerZones[i].Opacity = has ? 1.0 : 0.4;
                PlaceGlyph(cornerIcons[i], has, Icons.Glyph(Icons.ForAction(a)), 15, x + cw / 2, y + ch / 2);
            }
            padBorder.Opacity = settings.Enabled ? 1.0 : 0.45;
        }

        private static void PlaceTextAt(TextBlock t, bool visible, double cx, double cy)
        {
            t.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            if (!visible) return;
            t.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(t, cx - t.Width / 2);
            Canvas.SetTop(t, cy - t.DesiredSize.Height / 2);
        }

        private void UpdateLevels()
        {
            double lv = -1, rv = -1;
            bool muted = false;
            if (levels != null)
            {
                try
                {
                    double vol = levels.Volume, br = levels.Brightness;
                    muted = levels.Muted;
                    bool swap = settings.SwapSides;
                    lv = swap ? vol : br;
                    rv = swap ? br : vol;
                }
                catch (Exception) { lv = rv = -1; }
            }
            bool swapped = settings.SwapSides;
            ApplyLevel(leftFill, leftPct, ref leftLevel, lv);
            ApplyLevel(rightFill, rightPct, ref rightLevel, rv);
            if (leftIcon != null && leftIcon.Visibility == Visibility.Visible)
                leftIcon.Text = Icons.Glyph(swapped ? (muted ? HudIcon.VolumeMute : HudIcon.Volume) : HudIcon.Brightness);
            if (rightIcon != null && rightIcon.Visibility == Visibility.Visible)
                rightIcon.Text = Icons.Glyph(swapped ? HudIcon.Brightness : (muted ? HudIcon.VolumeMute : HudIcon.Volume));
        }

        private void ApplyLevel(Rectangle fill, TextBlock pct, ref double last, double level)
        {
            if (fill == null) return;
            double lv = level < 0 ? -1 : Math.Max(0, Math.Min(1, level));
            if (Math.Abs(lv - last) < 0.0005) return;
            last = lv;
            if (fill.Visibility != Visibility.Visible && fill.Visibility != Visibility.Hidden) { pct.Text = ""; return; }
            if (lv < 0)
            {
                fill.Height = 0;
                pct.Text = "";
                return;
            }
            double h = Math.Max(3, lv * barHeight);
            fill.Height = lv <= 0 ? 0 : h;
            Canvas.SetTop(fill, barTop + barHeight - fill.Height);
            pct.Text = ((int)Math.Round(lv * 100)).ToString(CultureInfo.CurrentCulture);
        }

        private void UpdatePreview()
        {
            if (pad == null || window == null) return;
            double W = pad.ActualWidth, H = pad.ActualHeight;
            if (W < 10 || H < 10) return;

            string key = string.Format(CultureInfo.InvariantCulture, "{0:0.#}|{1:0.#}|{2}|{3}{4}{5}{6}{7}{8}{9}|{10}|{11}|{12}|{13}",
                W, H, settings.EdgeWidthPercent, settings.LeftEnabled ? 1 : 0, settings.RightEnabled ? 1 : 0,
                settings.BottomEnabled ? 1 : 0, settings.SwapSides ? 1 : 0, settings.SwapTopBottom ? 1 : 0,
                settings.CornersEnabled ? 1 : 0, settings.Enabled ? 1 : 0,
                settings.CornerTopLeft, settings.CornerTopRight, settings.CornerBottomLeft, settings.CornerBottomRight);
            if (key != layoutKey)
            {
                layoutKey = key;
                LayoutPreview(W, H);
            }
            double now = Clock.Now;
            if (now - lastLevelAt >= 0.25 || leftLevel == -2)
            {
                lastLevelAt = now;
                UpdateLevels();
            }

            bool touching = false;
            float fx = 0, fy = 0;
            int activeEdge = 0;
            string activity = null;
            if (engine != null)
            {
                touching = engine.PreviewTouching;
                fx = engine.PreviewX;
                fy = engine.PreviewY;
                activeEdge = engine.PreviewEdge;
                activity = engine.ActivityText;
            }
            if (!touching) activeEdge = 0;

            SetFill(leftZone, activeEdge == (int)Edge.Left ? "ZoneActiveFill" : "ZoneFill");
            SetFill(rightZone, activeEdge == (int)Edge.Right ? "ZoneActiveFill" : "ZoneFill");
            int stripEdge = settings.SwapTopBottom ? (int)Edge.Top : (int)Edge.Bottom;
            SetFill(stripZone, activeEdge == stripEdge ? "ZoneActiveFill" : "ZoneFill");

            double cz = GestureEngine.CornerZone;
            int activeCorner = -1;
            if (touching && activeEdge == 0)
            {
                bool inL = fx <= cz, inR = fx >= 1 - cz, inB = fy <= cz, inT = fy >= 1 - cz;
                if (inL && inT) activeCorner = 0;
                else if (inR && inT) activeCorner = 1;
                else if (inL && inB) activeCorner = 2;
                else if (inR && inB) activeCorner = 3;
            }
            for (int i = 0; i < 4; i++)
                SetFill(cornerZones[i], i == activeCorner ? "ZoneActiveFill" : "ZoneFill");

            if (touching)
            {
                double px = Math.Max(0, Math.Min(1, fx)) * W, py = (1 - Math.Max(0, Math.Min(1, fy))) * H;
                Canvas.SetLeft(finger, px - finger.Width / 2);
                Canvas.SetTop(finger, py - finger.Height / 2);
                finger.Visibility = Visibility.Visible;
            }
            else finger.Visibility = Visibility.Hidden;

            UpdateCaption(activity, touching);
        }

        private void UpdateCaption(string activity, bool touching)
        {
            if (caption == null) return;
            double now = Clock.Now;
            if (activity != null && activity != lastActivity) { lastActivity = activity; lastActivityAt = now; }
            else if (activity != null && touching) lastActivityAt = now;

            double age = now - lastActivityAt;
            if (lastActivity != null && age < ActivityHold + ActivityFade)
            {
                if (captionMode != 1)
                {
                    captionMode = 1;
                    caption.SetResourceReference(TextBlock.ForegroundProperty, "Text");
                    caption.FontWeight = FontWeights.SemiBold;
                }
                caption.Text = lastActivity;
                caption.Opacity = age <= ActivityHold ? 1.0 : Math.Max(0, 1 - (age - ActivityHold) / ActivityFade);
            }
            else if (captionMode != 0)
            {
                captionMode = 0;
                caption.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
                caption.FontWeight = FontWeights.Normal;
                caption.Text = settings.Enabled ? IdleHint : "Edge Control is paused";
                caption.Opacity = 1;
            }
            else
            {
                string hint = settings.Enabled ? IdleHint : "Edge Control is paused";
                if (caption.Text != hint) caption.Text = hint;
            }
        }
    }
}
