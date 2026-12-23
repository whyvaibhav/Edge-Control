// Edge Control for Windows - Windows 11 theme helpers (light/dark, accent, Mica, title bar). C# 5.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Media;
using Microsoft.Win32;

namespace EdgeControl
{
    /// <summary>System theme information, reusable by the tray menu and the settings window.</summary>
    public static class Theme
    {
        /// <summary>Testing hook: when set, IsDarkMode() returns this value instead of reading the registry.</summary>
        public static bool? DarkModeOverride;

        /// <summary>True when apps should use the dark theme (HKCU ...\Themes\Personalize AppsUseLightTheme == 0).</summary>
        public static bool IsDarkMode()
        {
            if (DarkModeOverride.HasValue) return DarkModeOverride.Value;
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    if (k == null) return false;
                    object v = k.GetValue("AppsUseLightTheme");
                    if (v is int) return (int)v == 0;
                }
            }
            catch (Exception) { }
            return false;
        }

        /// <summary>
        /// The system accent color suitable for the given theme: AccentPalette entry 1 ("Light2") in dark
        /// mode, entry 4 ("Dark1") in light mode. Falls back to the default Windows blue.
        /// </summary>
        public static Color AccentColor(bool dark)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent"))
                {
                    if (k != null)
                    {
                        byte[] p = k.GetValue("AccentPalette") as byte[];
                        if (p != null && p.Length >= 32)
                        {
                            int i = (dark ? 1 : 4) * 4;
                            return Color.FromRgb(p[i], p[i + 1], p[i + 2]);
                        }
                    }
                }
            }
            catch (Exception) { }
            return dark ? Color.FromRgb(0x60, 0xCD, 0xFF) : Color.FromRgb(0x00, 0x78, 0xD4);
        }

        /// <summary>Windows 11 (WinUI) inspired color tokens for the given theme, keyed by resource name.</summary>
        public static Dictionary<string, Color> Palette(bool dark)
        {
            Color accent = AccentColor(dark);
            Dictionary<string, Color> d = new Dictionary<string, Color>();
            if (dark)
            {
                d["WindowFill"] = C(0xFF, 0x20, 0x20, 0x20);
                d["Text"] = C(0xFF, 0xFF, 0xFF, 0xFF);
                d["TextSecondary"] = C(0xC8, 0xFF, 0xFF, 0xFF);
                d["TextTertiary"] = C(0x8B, 0xFF, 0xFF, 0xFF);
                d["CardFill"] = C(0x0D, 0xFF, 0xFF, 0xFF);
                d["CardStroke"] = C(0x30, 0x00, 0x00, 0x00);
                d["ControlFill"] = C(0x0F, 0xFF, 0xFF, 0xFF);
                d["ControlFillHover"] = C(0x18, 0xFF, 0xFF, 0xFF);
                d["ControlFillPressed"] = C(0x08, 0xFF, 0xFF, 0xFF);
                d["ControlStroke"] = C(0x17, 0xFF, 0xFF, 0xFF);
                d["FlyoutFill"] = C(0xFF, 0x2C, 0x2C, 0x2C);
                d["FlyoutStroke"] = C(0xFF, 0x43, 0x43, 0x43);
                d["ItemHover"] = C(0x14, 0xFF, 0xFF, 0xFF);
                d["SliderTrack"] = C(0x8B, 0xFF, 0xFF, 0xFF);
                d["ThumbFill"] = C(0xFF, 0x45, 0x45, 0x45);
                d["ThumbStroke"] = C(0xFF, 0x50, 0x50, 0x50);
                d["ToggleOffStroke"] = C(0x9E, 0xFF, 0xFF, 0xFF);
                d["ToggleOffKnob"] = C(0xCD, 0xFF, 0xFF, 0xFF);
                d["ScrollThumb"] = C(0x8B, 0xFF, 0xFF, 0xFF);
                d["PadFill"] = C(0xFF, 0x2B, 0x2B, 0x2B);
                d["PadStroke"] = C(0xFF, 0x48, 0x48, 0x48);
                d["ZoneFill"] = C(0x24, accent.R, accent.G, accent.B);
                d["ZoneStroke"] = C(0x50, accent.R, accent.G, accent.B);
                d["ZoneActiveFill"] = C(0x80, accent.R, accent.G, accent.B);
                d["ZoneIcon"] = C(0xB0, 0xFF, 0xFF, 0xFF);
                d["PillTrack"] = C(0x1C, 0xFF, 0xFF, 0xFF);
                d["PillStroke"] = C(0x22, 0xFF, 0xFF, 0xFF);
                d["Success"] = C(0xFF, 0x6C, 0xCB, 0x5F);
                d["Caution"] = C(0xFF, 0xFC, 0xE1, 0x00);
            }
            else
            {
                d["WindowFill"] = C(0xFF, 0xF3, 0xF3, 0xF3);
                d["Text"] = C(0xE4, 0x00, 0x00, 0x00);
                d["TextSecondary"] = C(0xA8, 0x00, 0x00, 0x00);
                d["TextTertiary"] = C(0x72, 0x00, 0x00, 0x00);
                d["CardFill"] = C(0xB3, 0xFF, 0xFF, 0xFF);
                d["CardStroke"] = C(0x14, 0x00, 0x00, 0x00);
                d["ControlFill"] = C(0xB3, 0xFF, 0xFF, 0xFF);
                d["ControlFillHover"] = C(0xD8, 0xF9, 0xF9, 0xF9);
                d["ControlFillPressed"] = C(0x4D, 0xF9, 0xF9, 0xF9);
                d["ControlStroke"] = C(0x24, 0x00, 0x00, 0x00);
                d["FlyoutFill"] = C(0xFF, 0xF9, 0xF9, 0xF9);
                d["FlyoutStroke"] = C(0xFF, 0xD6, 0xD6, 0xD6);
                d["ItemHover"] = C(0x0A, 0x00, 0x00, 0x00);
                d["SliderTrack"] = C(0x72, 0x00, 0x00, 0x00);
                d["ThumbFill"] = C(0xFF, 0xFF, 0xFF, 0xFF);
                d["ThumbStroke"] = C(0xFF, 0xD0, 0xD0, 0xD0);
                d["ToggleOffStroke"] = C(0x72, 0x00, 0x00, 0x00);
                d["ToggleOffKnob"] = C(0xA0, 0x00, 0x00, 0x00);
                d["ScrollThumb"] = C(0x72, 0x00, 0x00, 0x00);
                d["PadFill"] = C(0xFF, 0xFB, 0xFB, 0xFB);
                d["PadStroke"] = C(0xFF, 0xD4, 0xD4, 0xD4);
                d["ZoneFill"] = C(0x1E, accent.R, accent.G, accent.B);
                d["ZoneStroke"] = C(0x48, accent.R, accent.G, accent.B);
                d["ZoneActiveFill"] = C(0x70, accent.R, accent.G, accent.B);
                d["ZoneIcon"] = C(0xA0, 0x00, 0x00, 0x00);
                d["PillTrack"] = C(0x14, 0x00, 0x00, 0x00);
                d["PillStroke"] = C(0x1E, 0x00, 0x00, 0x00);
                d["Success"] = C(0xFF, 0x0F, 0x7B, 0x0F);
                d["Caution"] = C(0xFF, 0x9D, 0x5D, 0x00);
            }
            d["Accent"] = accent;
            d["AccentText"] = AccentTextColor(accent);
            return d;
        }

        /// <summary>Switches the window's title bar between light and dark (DWMWA_USE_IMMERSIVE_DARK_MODE).</summary>
        public static void SetTitleBarDark(IntPtr hwnd, bool dark)
        {
            if (hwnd == IntPtr.Zero) return;
            try
            {
                int v = dark ? 1 : 0;
                if (ThemeNative.DwmSetWindowAttribute(hwnd, ThemeNative.DWMWA_USE_IMMERSIVE_DARK_MODE, ref v, 4) != 0)
                    ThemeNative.DwmSetWindowAttribute(hwnd, ThemeNative.DWMWA_USE_IMMERSIVE_DARK_MODE_OLD, ref v, 4);
            }
            catch (Exception) { }
        }

        /// <summary>
        /// Extends the frame into the client area and requests the Mica system backdrop
        /// (Windows 11 22H2+). Returns false when the backdrop is unavailable (e.g. Windows 10).
        /// </summary>
        public static bool TryEnableMica(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return false;
            try
            {
                ThemeNative.MARGINS m = new ThemeNative.MARGINS();
                m.Left = m.Right = m.Top = m.Bottom = -1;
                if (ThemeNative.DwmExtendFrameIntoClientArea(hwnd, ref m) != 0) return false;
                int type = ThemeNative.DWMSBT_MAINWINDOW;
                return ThemeNative.DwmSetWindowAttribute(hwnd, ThemeNative.DWMWA_SYSTEMBACKDROP_TYPE, ref type, 4) == 0;
            }
            catch (Exception) { return false; }
        }

        /// <summary>Black or white, whichever reads better on top of the accent color.</summary>
        public static Color AccentTextColor(Color accent)
        {
            double lum = (0.299 * accent.R + 0.587 * accent.G + 0.114 * accent.B) / 255.0;
            return lum > 0.6 ? Color.FromRgb(0, 0, 0) : Color.FromRgb(255, 255, 255);
        }

        private static Color C(byte a, byte r, byte g, byte b) { return Color.FromArgb(a, r, g, b); }
    }

    internal static class ThemeNative
    {
        public const int DWMWA_USE_IMMERSIVE_DARK_MODE_OLD = 19;
        public const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        public const int DWMWA_SYSTEMBACKDROP_TYPE = 38;
        public const int DWMSBT_MAINWINDOW = 2; // Mica
        public const int WM_SETTINGCHANGE = 0x001A;
        public const int WM_DWMCOLORIZATIONCOLORCHANGED = 0x0320;

        [StructLayout(LayoutKind.Sequential)]
        public struct MARGINS { public int Left, Right, Top, Bottom; }

        [DllImport("dwmapi.dll")]
        public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        [DllImport("dwmapi.dll")]
        public static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS margins);
    }
}
