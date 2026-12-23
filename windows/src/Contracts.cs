// Edge Control for Windows - shared contracts between modules (C# 5).
using System;
using System.Diagnostics;

namespace EdgeControl
{
    /// <summary>One finger contact from a precision touchpad, normalized to the pad surface.</summary>
    public struct TouchContact
    {
        public int Id;          // contact identifier, stable while the finger is down
        public float X;         // 0 = left edge, 1 = right edge
        public float Y;         // 0 = BOTTOM edge, 1 = TOP edge (y-up, like macOS)
        public bool Tip;        // true while the finger touches the surface
        public bool Confident;  // false when the touchpad flags the contact as a palm / unintentional
    }

    /// <summary>
    /// Side effects requested by the gesture engine. Implementations MUST return immediately
    /// (queue work to their own threads) because calls arrive on the touch input thread.
    /// </summary>
    public interface IEdgeActions
    {
        // One detent; fine = PreciseSliding. These two play their own tick sound (the engine does not call Tick()
        // for them): a tick per step that moves the level, a single sound on reaching 0% / 100%, then silence.
        void StepVolume(bool up, bool fine);
        void StepBrightness(bool up, bool fine);
        void BeginSeek();                          // media slide engaged (slide-to-seek mode)
        void SeekBy(double seconds);               // relative seek delta, may be called per frame
        void EndSeek();                            // finger lifted / gesture cancelled
        void SkipTrack(bool forward);
        void PlayPause();
        void RunCornerAction(CornerAction action, Corner corner);   // which corner fired (custom targets are per corner)
        void Tick();                               // one tick sound for seek / skip / tap / corner feedback; engine rate-limits calls
    }

    /// <summary>Monotonic clock in seconds, shared by input thread and engine.</summary>
    public static class Clock
    {
        private static readonly Stopwatch sw = Stopwatch.StartNew();
        public static double Now { get { return sw.Elapsed.TotalSeconds; } }
    }

    /// <summary>Snapshot shown by the settings window status line.</summary>
    public sealed class StatusInfo
    {
        public int TouchpadCount;            // precision touchpads currently detected
        public bool? BrightnessSupported;    // null = still probing
        public bool? MediaSessionSupported;  // null = still probing
    }

    // ------------------------------------------------------------------ HUD contracts

    /// <summary>Icons the HUD and the settings preview can draw (glyphs live in Icons.cs).</summary>
    public enum HudIcon
    {
        None,
        Volume,        // speaker with waves (full)
        VolumeLow,     // speaker, no waves (the small icon at the left end of the volume slider)
        VolumeMute,    // speaker with slash
        Brightness,    // big sun (right end of the brightness slider)
        BrightnessLow, // small sun (left end)
        Play,
        Pause,
        Next,          // skip forward (|>>)
        Previous,      // skip back
        Forward,       // fast-forward (>>) used by seek
        Backward,      // rewind (<<)
        Lock,
        Moon,          // dark mode
        Sun,           // light mode
        TaskView,
        Desktop,
        Start,
        Notifications,
        QuickSettings,
        Search,
        Folder,        // File Explorer
        Screenshot,
        Display,       // turn off display / monitor
        Keyboard,      // custom shortcut
        Link,          // open URL
        App,           // open app
        Edge           // generic "edge control" glyph (fallback)
    }

    /// <summary>Which of the four HUD layouts to use.</summary>
    public enum HudKind
    {
        Slider,   // 268x60: Title (left) + ValueText (right), LeftIcon, track with 16 tick dots, RightIcon
        Media,    // ~258x64: Artwork, Title, Subtitle, rounded button with Icon on the right
        Seek,     // ~300x70: Artwork, Title + ValueText (offset), LeftText, track, RightText
        Square    // 120x120: Icon, Title (bold), Subtitle (gray)
    }

    /// <summary>One HUD frame. Treated as immutable once passed to IHudSink.Show.</summary>
    public sealed class HudInfo
    {
        public HudKind Kind;
        /// <summary>Stable key of the logical HUD ("volume", "brightness", "seek", "media", "square:..."). When the
        /// HUD is already visible with the same Kind+Id it is updated in place (no re-animation) and the 2.5 s timer restarts.</summary>
        public string Id;
        public string Title;        // slider: device / "Display"; media+seek: track title; square: headline ("Appearance")
        public string Subtitle;     // media: "Artist · Next"; square: "Dark On"
        public double Value;        // 0..1: slider fill (muted volume = 0) / seek progress
        public string ValueText;    // slider: "69%"; seek: "+18.0s"
        public string LeftText;     // seek: elapsed "1:50"
        public string RightText;    // seek: duration "4:05"
        public HudIcon Icon;        // media: button glyph; square: big glyph
        public HudIcon LeftIcon;    // slider
        public HudIcon RightIcon;   // slider
        public byte[] Artwork;      // encoded image (JPEG/PNG/BMP) or null
    }

    /// <summary>Receives HUD frames from any thread; implementation marshals to the UI thread.</summary>
    public interface IHudSink
    {
        void Show(HudInfo info);
    }

    /// <summary>Cached, non-blocking system levels for the settings preview (never blocks the UI thread).</summary>
    public interface ILevels
    {
        double Volume { get; }       // 0..1, or -1 if unknown
        bool Muted { get; }
        double Brightness { get; }   // 0..1, or -1 if unsupported/unknown
    }
}
