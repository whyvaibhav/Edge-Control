// Edge Control for Windows - custom corner actions: keyboard shortcut, open URL, open app. C# 5.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace EdgeControl
{
    /// <summary>
    /// Pure parsing/formatting helpers for shortcuts plus the side-effecting senders. Nothing here throws;
    /// every sender returns true on success.
    /// </summary>
    public static class CustomActions
    {
        private const ushort VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12, VK_LWIN = 0x5B, VK_RWIN = 0x5C;

        private struct NamedKey
        {
            public string Name; public ushort Vk;
            public NamedKey(string n, ushort v) { Name = n; Vk = v; }
        }

        // First entry per VK is the canonical display name.
        private static readonly NamedKey[] Named = new NamedKey[]
        {
            new NamedKey("Enter", 0x0D), new NamedKey("Return", 0x0D),
            new NamedKey("Esc", 0x1B), new NamedKey("Escape", 0x1B),
            new NamedKey("Tab", 0x09), new NamedKey("Space", 0x20),
            new NamedKey("Backspace", 0x08), new NamedKey("Bksp", 0x08),
            new NamedKey("Delete", 0x2E), new NamedKey("Del", 0x2E),
            new NamedKey("Insert", 0x2D), new NamedKey("Ins", 0x2D),
            new NamedKey("Home", 0x24), new NamedKey("End", 0x23),
            new NamedKey("PageUp", 0x21), new NamedKey("PgUp", 0x21),
            new NamedKey("PageDown", 0x22), new NamedKey("PgDn", 0x22),
            new NamedKey("Up", 0x26), new NamedKey("Down", 0x28), new NamedKey("Left", 0x25), new NamedKey("Right", 0x27),
            new NamedKey("PrintScreen", 0x2C), new NamedKey("PrtSc", 0x2C), new NamedKey("PrtScn", 0x2C),
            new NamedKey(",", 0xBC), new NamedKey("Comma", 0xBC),
            new NamedKey(".", 0xBE), new NamedKey("Period", 0xBE),
            new NamedKey("-", 0xBD), new NamedKey("Minus", 0xBD),
            new NamedKey("=", 0xBB), new NamedKey("Equals", 0xBB), new NamedKey("Plus", 0xBB),
            new NamedKey(";", 0xBA), new NamedKey("Semicolon", 0xBA),
            new NamedKey("/", 0xBF), new NamedKey("Slash", 0xBF),
            new NamedKey("`", 0xC0), new NamedKey("Backtick", 0xC0), new NamedKey("Grave", 0xC0),
            new NamedKey("[", 0xDB), new NamedKey("]", 0xDD), new NamedKey("\\", 0xDC), new NamedKey("'", 0xDE),
            new NamedKey("VolumeUp", 0xAF), new NamedKey("VolumeDown", 0xAE), new NamedKey("VolumeMute", 0xAD),
            new NamedKey("MediaNext", 0xB0), new NamedKey("MediaPrevious", 0xB1), new NamedKey("MediaPrev", 0xB1),
            new NamedKey("MediaPlayPause", 0xB3), new NamedKey("MediaStop", 0xB2),
        };

        private static bool IsModifierVk(ushort vk)
        {
            return (vk >= 0x10 && vk <= 0x12) || vk == VK_LWIN || vk == VK_RWIN || (vk >= 0xA0 && vk <= 0xA5);
        }

        /// <summary>Returns the canonical modifier VK (Ctrl/Alt/Shift/Win) for a modifier token, or 0.</summary>
        private static ushort ModifierFromName(string t)
        {
            switch (t.ToLowerInvariant())
            {
                case "ctrl": case "control": case "ctl": return VK_CONTROL;
                case "alt": case "option": case "opt": return VK_MENU;
                case "shift": return VK_SHIFT;
                case "win": case "windows": case "super": case "cmd": case "command": case "meta": return VK_LWIN;
            }
            return 0;
        }

        private static ushort CanonicalModifier(ushort vk)
        {
            switch (vk)
            {
                case 0x10: case 0xA0: case 0xA1: return VK_SHIFT;
                case 0x11: case 0xA2: case 0xA3: return VK_CONTROL;
                case 0x12: case 0xA4: case 0xA5: return VK_MENU;
                case 0x5B: case 0x5C: return VK_LWIN;
            }
            return 0;
        }

        private static ushort KeyFromName(string t)
        {
            if (t.Length == 1)
            {
                char c = char.ToUpperInvariant(t[0]);
                if (c >= 'A' && c <= 'Z') return (ushort)c;
                if (c >= '0' && c <= '9') return (ushort)c;
            }
            if ((t[0] == 'F' || t[0] == 'f') && t.Length >= 2 && t.Length <= 3)
            {
                int n;
                if (int.TryParse(t.Substring(1), System.Globalization.NumberStyles.None,
                        System.Globalization.CultureInfo.InvariantCulture, out n) && n >= 1 && n <= 24)
                    return (ushort)(0x70 + n - 1);
            }
            foreach (NamedKey k in Named)
                if (string.Equals(k.Name, t, StringComparison.OrdinalIgnoreCase)) return k.Vk;

            // Fallback: WPF Key enum names (NumPad5, CapsLock, Pause, Apps, ...).
            if (char.IsLetter(t[0]))
            {
                try
                {
                    object o = Enum.Parse(typeof(System.Windows.Input.Key), t, true);
                    if (Enum.IsDefined(typeof(System.Windows.Input.Key), o))
                    {
                        int vk = System.Windows.Input.KeyInterop.VirtualKeyFromKey((System.Windows.Input.Key)o);
                        if (vk > 0 && vk < 0xFF && !IsModifierVk((ushort)vk)) return (ushort)vk;
                    }
                }
                catch (Exception) { }
            }
            return 0;
        }

        /// <summary>
        /// Parses "Ctrl+Alt+T" into virtual-key codes: canonical modifiers first (Ctrl, Alt, Shift, Win)
        /// then exactly one non-modifier key. Returns null when invalid or empty.
        /// </summary>
        public static ushort[] ParseShortcut(string text)
        {
            try
            {
                if (text == null) return null;
                string s = text.Trim();
                if (s.Length == 0) return null;
                string[] tokens = s.Split('+');
                bool ctrl = false, alt = false, shift = false, win = false;
                ushort key = 0;
                foreach (string raw in tokens)
                {
                    string t = raw.Trim();
                    if (t.Length == 0) return null;
                    ushort m = ModifierFromName(t);
                    if (m != 0)
                    {
                        if (m == VK_CONTROL) ctrl = true;
                        else if (m == VK_MENU) alt = true;
                        else if (m == VK_SHIFT) shift = true;
                        else win = true;
                        continue;
                    }
                    if (key != 0) return null;           // more than one non-modifier key
                    key = KeyFromName(t);
                    if (key == 0) return null;
                }
                if (key == 0) return null;               // modifiers only
                List<ushort> list = new List<ushort>(5);
                if (ctrl) list.Add(VK_CONTROL);
                if (alt) list.Add(VK_MENU);
                if (shift) list.Add(VK_SHIFT);
                if (win) list.Add(VK_LWIN);
                list.Add(key);
                return list.ToArray();
            }
            catch (Exception) { return null; }
        }

        /// <summary>Canonical text for a VK list (modifiers in Ctrl, Alt, Shift, Win order, key last); "" when empty.</summary>
        public static string FormatShortcut(ushort[] vkeys)
        {
            try
            {
                if (vkeys == null || vkeys.Length == 0) return "";
                bool ctrl = false, alt = false, shift = false, win = false;
                ushort key = 0;
                foreach (ushort vk in vkeys)
                {
                    ushort m = CanonicalModifier(vk);
                    if (m == VK_CONTROL) ctrl = true;
                    else if (m == VK_MENU) alt = true;
                    else if (m == VK_SHIFT) shift = true;
                    else if (m == VK_LWIN) win = true;
                    else key = vk;
                }
                StringBuilder sb = new StringBuilder();
                if (ctrl) sb.Append("Ctrl+");
                if (alt) sb.Append("Alt+");
                if (shift) sb.Append("Shift+");
                if (win) sb.Append("Win+");
                if (key != 0) sb.Append(KeyName(key)); else if (sb.Length > 0) sb.Length -= 1;
                return sb.ToString();
            }
            catch (Exception) { return ""; }
        }

        /// <summary>Canonical text of a shortcut string ("ctrl + alt+t" -> "Ctrl+Alt+T"), or null when it does not parse.</summary>
        public static string Normalize(string text)
        {
            ushort[] v = ParseShortcut(text);
            return v == null ? null : FormatShortcut(v);
        }

        private static string KeyName(ushort vk)
        {
            if ((vk >= 0x41 && vk <= 0x5A) || (vk >= 0x30 && vk <= 0x39)) return ((char)vk).ToString();
            if (vk >= 0x70 && vk <= 0x87) return "F" + (vk - 0x70 + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            foreach (NamedKey k in Named) if (k.Vk == vk) return k.Name;
            try { return System.Windows.Input.KeyInterop.KeyFromVirtualKey(vk).ToString(); }
            catch (Exception) { return "0x" + vk.ToString("X2"); }
        }

        /// <summary>Modifiers down, key down/up, modifiers up (reverse) - in one SendInput call.</summary>
        public static bool SendShortcut(ushort[] vkeys)
        {
            try
            {
                if (vkeys == null || vkeys.Length == 0) return false;
                int n = vkeys.Length - 1;
                ushort[] mods = new ushort[n];
                Array.Copy(vkeys, mods, n);
                return SysKeys.Combo(vkeys[n], mods);
            }
            catch (Exception) { return false; }
        }

        /// <summary>Adds https:// when there is no scheme; returns the absolute URI string or null if invalid.</summary>
        public static string NormalizeUrl(string url)
        {
            try
            {
                if (url == null) return null;
                string s = url.Trim();
                if (s.Length == 0) return null;
                bool hasScheme = s.IndexOf("://", StringComparison.Ordinal) > 0
                    || s.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)
                    || s.StartsWith("tel:", StringComparison.OrdinalIgnoreCase);
                if (!hasScheme) s = "https://" + s;
                Uri u;
                if (!Uri.TryCreate(s, UriKind.Absolute, out u)) return null;
                if ((u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps) && string.IsNullOrEmpty(u.Host)) return null;
                return u.AbsoluteUri;
            }
            catch (Exception) { return null; }
        }

        /// <summary>Host (or address for mailto:/tel:) for display; null if the URL is invalid.</summary>
        public static string UrlDisplayName(string url)
        {
            string n = NormalizeUrl(url);
            if (n == null) return null;
            try
            {
                Uri u = new Uri(n);
                if (!string.IsNullOrEmpty(u.Host)) return u.Host;
                string p = u.AbsolutePath;
                return string.IsNullOrEmpty(p) ? n : Uri.UnescapeDataString(p);
            }
            catch (Exception) { return null; }
        }

        public static bool OpenUrl(string url)
        {
            try
            {
                string n = NormalizeUrl(url);
                if (n == null) return false;
                ProcessStartInfo psi = new ProcessStartInfo(n);
                psi.UseShellExecute = true;
                using (Process p = Process.Start(psi)) { }
                return true;
            }
            catch (Exception) { return false; }
        }

        /// <summary>Expands environment variables and strips quotes; null when empty.</summary>
        public static string ExpandAppPath(string path)
        {
            try
            {
                if (path == null) return null;
                string p = path.Trim().Trim('"').Trim();
                if (p.Length == 0) return null;
                return Environment.ExpandEnvironmentVariables(p);
            }
            catch (Exception) { return null; }
        }

        public static bool AppExists(string path)
        {
            try
            {
                string p = ExpandAppPath(path);
                return p != null && (File.Exists(p) || Directory.Exists(p));
            }
            catch (Exception) { return false; }
        }

        /// <summary>File name without extension (folder name for directories) for display; null when empty.</summary>
        public static string AppDisplayName(string path)
        {
            try
            {
                string p = ExpandAppPath(path);
                if (p == null) return null;
                string n = Path.GetFileNameWithoutExtension(p.TrimEnd('\\', '/'));
                return string.IsNullOrEmpty(n) ? p : n;
            }
            catch (Exception) { return null; }
        }

        public static bool OpenApp(string path)
        {
            try
            {
                string p = ExpandAppPath(path);
                if (p == null) return false;
                bool isFile = File.Exists(p);
                if (!isFile && !Directory.Exists(p)) return false;
                ProcessStartInfo psi = new ProcessStartInfo(p);
                psi.UseShellExecute = true;
                string dir = isFile ? Path.GetDirectoryName(Path.GetFullPath(p)) : Path.GetFullPath(p);
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) psi.WorkingDirectory = dir;
                using (Process proc = Process.Start(psi)) { }
                return true;
            }
            catch (Exception) { return false; }
        }
    }
}
