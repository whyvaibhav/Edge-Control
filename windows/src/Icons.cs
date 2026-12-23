// Edge Control for Windows - HUD icon glyphs (Segoe Fluent Icons / Segoe MDL2 Assets), C# 5.
using System;

namespace EdgeControl
{
    public static class Icons
    {
        /// <summary>WPF font family string: Fluent icons on Windows 11, MDL2 on Windows 10.</summary>
        public const string FontFamily = "Segoe Fluent Icons, Segoe MDL2 Assets";

        /// <summary>Private-use glyph for the generic music note (artwork placeholder).</summary>
        public const string MusicNote = "";

        /// <summary>One-character glyph string for the icon; "" for None.</summary>
        public static string Glyph(HudIcon icon)
        {
            switch (icon)
            {
                case HudIcon.Volume: return "";
                case HudIcon.VolumeLow: return "";       // speaker without waves
                case HudIcon.VolumeMute: return "";
                case HudIcon.Brightness: return "";      // large sun
                case HudIcon.BrightnessLow: return "";   // small dotted sun
                case HudIcon.Play: return "";
                case HudIcon.Pause: return "";
                case HudIcon.Next: return "";            // skip forward |>
                case HudIcon.Previous: return "";        // skip back <|
                case HudIcon.Forward: return "";         // fast forward >>
                case HudIcon.Backward: return "";        // rewind <<
                case HudIcon.Lock: return "";
                case HudIcon.Moon: return "";
                case HudIcon.Sun: return "";
                case HudIcon.TaskView: return "";
                case HudIcon.Desktop: return "";        // monitor
                case HudIcon.Start: return "";          // four tiles (no Windows logo glyph exists)
                case HudIcon.Notifications: return "";  // bell
                case HudIcon.QuickSettings: return "";  // sliders
                case HudIcon.Search: return "";
                case HudIcon.Folder: return "";
                case HudIcon.Screenshot: return "";     // dashed snip rectangle with scissors
                case HudIcon.Display: return "";        // laptop/display
                case HudIcon.Keyboard: return "";
                case HudIcon.Link: return "";
                case HudIcon.App: return "";            // open-in-new-window
                case HudIcon.Edge: return "";           // gear
                default: return "";
            }
        }

        public static HudIcon ForAction(CornerAction a)
        {
            switch (a)
            {
                case CornerAction.Mute: return HudIcon.VolumeMute;
                case CornerAction.PlayPause: return HudIcon.Play;
                case CornerAction.NextTrack: return HudIcon.Next;
                case CornerAction.PreviousTrack: return HudIcon.Previous;
                case CornerAction.TaskView: return HudIcon.TaskView;
                case CornerAction.ShowDesktop: return HudIcon.Desktop;
                case CornerAction.StartMenu: return HudIcon.Start;
                case CornerAction.NotificationCenter: return HudIcon.Notifications;
                case CornerAction.QuickSettings: return HudIcon.QuickSettings;
                case CornerAction.Search: return HudIcon.Search;
                case CornerAction.FileExplorer: return HudIcon.Folder;
                case CornerAction.Screenshot: return HudIcon.Screenshot;
                case CornerAction.LockScreen: return HudIcon.Lock;
                case CornerAction.TurnOffDisplay: return HudIcon.Display;
                case CornerAction.ToggleDarkMode: return HudIcon.Moon;
                case CornerAction.CustomShortcut: return HudIcon.Keyboard;
                case CornerAction.OpenApp: return HudIcon.App;
                case CornerAction.OpenUrl: return HudIcon.Link;
                default: return HudIcon.None;
            }
        }

        /// <summary>Icon for what an edge does: volume or brightness (volumeOnLeft = SwapSides); top/bottom = media.</summary>
        public static HudIcon EdgeIcon(Edge e, bool volumeOnLeft)
        {
            switch (e)
            {
                case Edge.Left: return volumeOnLeft ? HudIcon.Volume : HudIcon.Brightness;
                case Edge.Right: return volumeOnLeft ? HudIcon.Brightness : HudIcon.Volume;
                case Edge.Top:
                case Edge.Bottom: return HudIcon.Forward;
                default: return HudIcon.Edge;
            }
        }
    }
}
