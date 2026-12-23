// Edge Control for Windows - notification area (tray) icon, pure Win32 (C# 5, no WinForms).
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace EdgeControl
{
    /// <summary>
    /// Tray icon with a native popup menu. Must be created, used and disposed on the UI thread.
    /// Left click / keyboard select opens settings; right click shows Open / Enabled / Quit.
    /// </summary>
    internal sealed class TrayIcon : IDisposable
    {
        private const int CallbackMessage = TrayNative.WM_APP + 1;
        private const uint IconId = 1;

        private const int CmdOpen = 1;
        private const int CmdEnabled = 2;
        private const int CmdQuit = 3;

        private readonly Settings settings;
        private readonly Action openSettings;
        private readonly Action quit;
        private readonly int taskbarCreatedMsg;

        private HwndSource source;
        private IntPtr hIcon;
        private bool ownsIcon;
        private string tooltip = "Edge Control";
        private bool added;
        private bool disposed;

        public TrayIcon(Settings s, Action openSettings, Action quit)
        {
            if (s == null) throw new ArgumentNullException("s");
            settings = s;
            this.openSettings = openSettings;
            this.quit = quit;

            EnableDarkMenus();

            taskbarCreatedMsg = (int)TrayNative.RegisterWindowMessageW("TaskbarCreated");

            // A hidden top-level window (not message-only) so the "TaskbarCreated" broadcast reaches us.
            HwndSourceParameters p = new HwndSourceParameters("EdgeControl.TrayWindow");
            p.WindowStyle = unchecked((int)TrayNative.WS_POPUP);
            p.ExtendedWindowStyle = TrayNative.WS_EX_TOOLWINDOW;
            p.Width = 0;
            p.Height = 0;
            p.PositionX = 0;
            p.PositionY = 0;
            source = new HwndSource(p);
            source.AddHook(WndProc);

            // Allow the TaskbarCreated broadcast through UIPI filtering (harmless if not elevated).
            try { TrayNative.ChangeWindowMessageFilterEx(source.Handle, (uint)taskbarCreatedMsg, TrayNative.MSGFLT_ALLOW, IntPtr.Zero); }
            catch (Exception) { }

            LoadIcon();
            AddIcon();
        }

        /// <summary>Update the tooltip text (UI thread).</summary>
        public void Refresh(string tooltipText)
        {
            if (disposed) return;
            tooltip = string.IsNullOrEmpty(tooltipText) ? "Edge Control" : tooltipText;
            if (tooltip.Length > 127) tooltip = tooltip.Substring(0, 127);
            if (!added) { AddIcon(); return; }
            TrayNative.NOTIFYICONDATAW d = NewData();
            d.uFlags = TrayNative.NIF_TIP | TrayNative.NIF_SHOWTIP;
            d.szTip = tooltip;
            TrayNative.Shell_NotifyIconW(TrayNative.NIM_MODIFY, ref d);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            try
            {
                if (added)
                {
                    TrayNative.NOTIFYICONDATAW d = NewData();
                    TrayNative.Shell_NotifyIconW(TrayNative.NIM_DELETE, ref d);
                    added = false;
                }
            }
            catch (Exception) { }
            if (hIcon != IntPtr.Zero && ownsIcon) TrayNative.DestroyIcon(hIcon);
            hIcon = IntPtr.Zero;
            if (source != null)
            {
                source.RemoveHook(WndProc);
                source.Dispose();
                source = null;
            }
        }

        // ---------------------------------------------------------------- icon management

        private TrayNative.NOTIFYICONDATAW NewData()
        {
            TrayNative.NOTIFYICONDATAW d = new TrayNative.NOTIFYICONDATAW();
            d.cbSize = (uint)Marshal.SizeOf(typeof(TrayNative.NOTIFYICONDATAW));
            d.hWnd = source.Handle;
            d.uID = IconId;
            d.szTip = "";
            d.szInfo = "";
            d.szInfoTitle = "";
            return d;
        }

        private void AddIcon()
        {
            if (disposed || source == null) return;
            TrayNative.NOTIFYICONDATAW d = NewData();
            d.uFlags = TrayNative.NIF_MESSAGE | TrayNative.NIF_ICON | TrayNative.NIF_TIP | TrayNative.NIF_SHOWTIP;
            d.uCallbackMessage = CallbackMessage;
            d.hIcon = hIcon;
            d.szTip = tooltip;
            // Remove any stale icon with the same id first (e.g. after Explorer restart race).
            TrayNative.NOTIFYICONDATAW del = NewData();
            TrayNative.Shell_NotifyIconW(TrayNative.NIM_DELETE, ref del);
            added = TrayNative.Shell_NotifyIconW(TrayNative.NIM_ADD, ref d);
            if (added)
            {
                TrayNative.NOTIFYICONDATAW v = NewData();
                v.uTimeoutOrVersion = TrayNative.NOTIFYICON_VERSION_4;
                TrayNative.Shell_NotifyIconW(TrayNative.NIM_SETVERSION, ref v);
            }
        }

        private void LoadIcon()
        {
            IntPtr old = hIcon;
            bool oldOwned = ownsIcon;
            hIcon = IntPtr.Zero;
            ownsIcon = false;

            int cx = TrayNative.GetSystemMetrics(TrayNative.SM_CXSMICON);
            int cy = TrayNative.GetSystemMetrics(TrayNative.SM_CYSMICON);
            if (cx <= 0) cx = 16;
            if (cy <= 0) cy = 16;

            // 1) The exe's own icon (csc embeds /win32icon as resource id 32512), DPI-aware scaling.
            try
            {
                IntPtr h;
                IntPtr module = TrayNative.GetModuleHandleW(null);
                if (TrayNative.LoadIconWithScaleDown(module, new IntPtr(32512), cx, cy, out h) >= 0 && h != IntPtr.Zero)
                {
                    hIcon = h;
                    ownsIcon = true;
                }
            }
            catch (Exception) { }

            // 2) ExtractIconEx from the exe file.
            if (hIcon == IntPtr.Zero)
            {
                try
                {
                    string exe = Process.GetCurrentProcess().MainModule.FileName;
                    IntPtr[] large = new IntPtr[1];
                    IntPtr[] small = new IntPtr[1];
                    if (TrayNative.ExtractIconExW(exe, 0, large, small, 1) > 0)
                    {
                        if (large[0] != IntPtr.Zero) TrayNative.DestroyIcon(large[0]);
                        if (small[0] != IntPtr.Zero)
                        {
                            hIcon = small[0];
                            ownsIcon = true;
                        }
                    }
                }
                catch (Exception) { }
            }

            // 3) Generic application icon (shared; never destroyed).
            if (hIcon == IntPtr.Zero)
            {
                hIcon = TrayNative.LoadIconW(IntPtr.Zero, new IntPtr(TrayNative.IDI_APPLICATION));
                ownsIcon = false;
            }

            if (old != IntPtr.Zero && oldOwned) TrayNative.DestroyIcon(old);
        }

        // ---------------------------------------------------------------- messages

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == CallbackMessage)
            {
                int evt = (int)((long)lParam & 0xFFFF);
                switch (evt)
                {
                    case TrayNative.NIN_SELECT:
                    case TrayNative.NIN_KEYSELECT:
                        handled = true;
                        Invoke(openSettings);
                        break;
                    case TrayNative.WM_CONTEXTMENU:
                        handled = true;
                        long wp = (long)wParam;
                        int x = (short)(wp & 0xFFFF);
                        int y = (short)((wp >> 16) & 0xFFFF);
                        ShowMenu(x, y);
                        break;
                }
                return IntPtr.Zero;
            }
            if (taskbarCreatedMsg != 0 && msg == taskbarCreatedMsg)
            {
                // Explorer restarted: the icon is gone, re-add it (reload to pick up DPI changes).
                added = false;
                LoadIcon();
                AddIcon();
                return IntPtr.Zero;
            }
            if (msg == TrayNative.WM_DPICHANGED)
            {
                // DPI of our (hidden) window changed: reload the icon at the new small-icon size.
                if (added)
                {
                    LoadIcon();
                    TrayNative.NOTIFYICONDATAW d = NewData();
                    d.uFlags = TrayNative.NIF_ICON;
                    d.hIcon = hIcon;
                    TrayNative.Shell_NotifyIconW(TrayNative.NIM_MODIFY, ref d);
                }
            }
            return IntPtr.Zero;
        }

        private void ShowMenu(int x, int y)
        {
            IntPtr menu = TrayNative.CreatePopupMenu();
            if (menu == IntPtr.Zero) return;
            int cmd = 0;
            try
            {
                TrayNative.AppendMenuW(menu, TrayNative.MF_STRING, new IntPtr(CmdOpen), "Open Edge Control");
                TrayNative.AppendMenuW(menu, TrayNative.MF_STRING | (settings.Enabled ? TrayNative.MF_CHECKED : 0),
                    new IntPtr(CmdEnabled), "Enabled");
                TrayNative.AppendMenuW(menu, TrayNative.MF_SEPARATOR, IntPtr.Zero, null);
                TrayNative.AppendMenuW(menu, TrayNative.MF_STRING, new IntPtr(CmdQuit), "Quit");
                TrayNative.SetMenuDefaultItem(menu, CmdOpen, 0);

                if (x == 0 && y == 0)
                {
                    TrayNative.POINT pt;
                    if (TrayNative.GetCursorPos(out pt)) { x = pt.X; y = pt.Y; }
                }

                IntPtr hwnd = source.Handle;
                TrayNative.SetForegroundWindow(hwnd);
                cmd = TrayNative.TrackPopupMenuEx(menu,
                    TrayNative.TPM_RETURNCMD | TrayNative.TPM_RIGHTBUTTON | TrayNative.TPM_NONOTIFY,
                    x, y, hwnd, IntPtr.Zero);
                TrayNative.PostMessageW(hwnd, TrayNative.WM_NULL, IntPtr.Zero, IntPtr.Zero);
            }
            finally
            {
                TrayNative.DestroyMenu(menu);
            }

            switch (cmd)
            {
                case CmdOpen:
                    Invoke(openSettings);
                    break;
                case CmdEnabled:
                    settings.Enabled = !settings.Enabled;
                    settings.NotifyChanged();
                    break;
                case CmdQuit:
                    Invoke(quit);
                    break;
            }
        }

        private static void Invoke(Action a)
        {
            if (a != null) a();
        }

        // ---------------------------------------------------------------- dark menus

        private static bool darkMenusTried;

        private static void EnableDarkMenus()
        {
            if (darkMenusTried) return;
            darkMenusTried = true;
            try
            {
                if (Environment.OSVersion.Version.Major < 10 || Environment.OSVersion.Version.Build < 18362) return;
                IntPtr ux = TrayNative.LoadLibraryW("uxtheme.dll");
                if (ux == IntPtr.Zero) return;
                IntPtr pSet = TrayNative.GetProcAddress(ux, new IntPtr(135));
                IntPtr pFlush = TrayNative.GetProcAddress(ux, new IntPtr(136));
                if (pSet != IntPtr.Zero)
                {
                    TrayNative.SetPreferredAppModeFn set = (TrayNative.SetPreferredAppModeFn)
                        Marshal.GetDelegateForFunctionPointer(pSet, typeof(TrayNative.SetPreferredAppModeFn));
                    set(1); // AllowDark: menus follow the system app theme
                }
                if (pFlush != IntPtr.Zero)
                {
                    TrayNative.FlushMenuThemesFn flush = (TrayNative.FlushMenuThemesFn)
                        Marshal.GetDelegateForFunctionPointer(pFlush, typeof(TrayNative.FlushMenuThemesFn));
                    flush();
                }
            }
            catch (Exception) { }
        }
    }

    internal static class TrayNative
    {
        public const int WM_NULL = 0x0000;
        public const int WM_CONTEXTMENU = 0x007B;
        public const int WM_DPICHANGED = 0x02E0;
        public const int WM_APP = 0x8000;

        public const int NIN_SELECT = 0x0400;
        public const int NIN_KEYSELECT = 0x0401;

        public const uint NIM_ADD = 0x0;
        public const uint NIM_MODIFY = 0x1;
        public const uint NIM_DELETE = 0x2;
        public const uint NIM_SETVERSION = 0x4;

        public const uint NIF_MESSAGE = 0x01;
        public const uint NIF_ICON = 0x02;
        public const uint NIF_TIP = 0x04;
        public const uint NIF_SHOWTIP = 0x80;

        public const uint NOTIFYICON_VERSION_4 = 4;

        public const uint MF_STRING = 0x0000;
        public const uint MF_CHECKED = 0x0008;
        public const uint MF_SEPARATOR = 0x0800;

        public const uint TPM_RIGHTBUTTON = 0x0002;
        public const uint TPM_NONOTIFY = 0x0080;
        public const uint TPM_RETURNCMD = 0x0100;

        public const uint WS_POPUP = 0x80000000;
        public const int WS_EX_TOOLWINDOW = 0x00000080;

        public const int SM_CXSMICON = 49;
        public const int SM_CYSMICON = 50;
        public const int IDI_APPLICATION = 32512;

        public const uint MSGFLT_ALLOW = 1;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct NOTIFYICONDATAW
        {
            public uint cbSize;
            public IntPtr hWnd;
            public uint uID;
            public uint uFlags;
            public int uCallbackMessage;
            public IntPtr hIcon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string szTip;
            public uint dwState;
            public uint dwStateMask;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
            public string szInfo;
            public uint uTimeoutOrVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
            public string szInfoTitle;
            public uint dwInfoFlags;
            public Guid guidItem;
            public IntPtr hBalloonIcon;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X; public int Y; }

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        public delegate int SetPreferredAppModeFn(int mode);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        public delegate void FlushMenuThemesFn();

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool Shell_NotifyIconW(uint dwMessage, ref NOTIFYICONDATAW lpData);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        public static extern uint ExtractIconExW(string lpszFile, int nIconIndex, IntPtr[] phiconLarge, IntPtr[] phiconSmall, uint nIcons);

        [DllImport("comctl32.dll", CharSet = CharSet.Unicode)]
        public static extern int LoadIconWithScaleDown(IntPtr hinst, IntPtr pszName, int cx, int cy, out IntPtr phico);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr LoadIconW(IntPtr hInstance, IntPtr lpIconName);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("user32.dll")]
        public static extern int GetSystemMetrics(int nIndex);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern uint RegisterWindowMessageW(string lpString);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool ChangeWindowMessageFilterEx(IntPtr hwnd, uint message, uint action, IntPtr pChangeFilterStruct);

        [DllImport("user32.dll")]
        public static extern IntPtr CreatePopupMenu();

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool AppendMenuW(IntPtr hMenu, uint uFlags, IntPtr uIDNewItem, string lpNewItem);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetMenuDefaultItem(IntPtr hMenu, int uItem, int fByPos);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool DestroyMenu(IntPtr hMenu);

        [DllImport("user32.dll")]
        public static extern int TrackPopupMenuEx(IntPtr hMenu, uint uFlags, int x, int y, IntPtr hwnd, IntPtr lptpm);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool PostMessageW(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr GetModuleHandleW(string lpModuleName);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr LoadLibraryW(string lpFileName);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true)]
        public static extern IntPtr GetProcAddress(IntPtr hModule, IntPtr ordinal);
    }
}
