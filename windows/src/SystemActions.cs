// Edge Control for Windows - system side effects (volume, brightness, media, corner actions, HUD feedback). C# 5.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Management;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;
using Windows.Foundation;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace EdgeControl
{
    /// <summary>
    /// Implements IEdgeActions. Every interface method returns immediately; work runs on background workers:
    /// action (SendInput etc.), audio (Core Audio COM, MTA), brightness (WMI), media (WinRT), hud (IHudSink.Show).
    /// </summary>
    public sealed class SystemActions : IEdgeActions, ILevels, IDisposable
    {
        private readonly Settings settings;

        private readonly BlockingCollection<Action> actionQueue = new BlockingCollection<Action>();
        private readonly BlockingCollection<BrightReq> brightnessQueue = new BlockingCollection<BrightReq>();
        private readonly BlockingCollection<Action> mediaQueue = new BlockingCollection<Action>();
        private readonly BlockingCollection<Action> audioQueue = new BlockingCollection<Action>();
        private readonly BlockingCollection<HudInfo> hudQueue = new BlockingCollection<HudInfo>();

        private readonly Thread actionThread;
        private readonly Thread brightnessThread;
        private readonly Thread mediaThread;
        private readonly Thread audioThread;
        private readonly Thread hudThread;

        private volatile bool disposed;
        private volatile IHudSink hud;

        // Capabilities: 0 = unknown, 1 = supported, 2 = unsupported.
        private volatile int brightnessState;
        private volatile int mediaState;

        // Brightness (worker state is touched by the brightness thread only).
        private sealed class BrightReq { public bool Refresh; public bool Up; public bool Fine; }
        private readonly List<ManagementObject> brightnessMethods = new List<ManagementObject>();
        // The level WE are driving, in exact percent (e.g. 56.25). While a gesture is in progress this is the
        // source of truth: panels round / lag the value they report, and stepping from the read-back value
        // made every step land on the same level ("only moves one step").
        private double brightExact = -1;
        private int brightLastStepTick = Environment.TickCount - 100000;
        private bool brightLimitSounded;
        private volatile int brightnessLevel = -1;     // last known level (percent) for ILevels / HUD
        private int brightnessReadTick = Environment.TickCount;
        private int brightRefreshPending;

        // Audio worker state (audio thread only) + cached levels for ILevels.
        private AudioEndpoint audio;
        private double lastKnownVolume = 0.5;
        private bool volLimitSounded;
        private int volLastStepTick = Environment.TickCount - 100000;
        private bool fallbackMuted;
        private readonly object levelLock = new object();
        private double cVolume = -1;
        private bool cMuted;
        private int cTick = Environment.TickCount - 100000;
        private int audioRefreshPending;

        // Media worker state (media thread only).
        private MediaSeekController media;

        private readonly HashSet<Timer> timers = new HashSet<Timer>();

        public event EventHandler CapabilitiesChanged;

        public SystemActions(Settings settings)
        {
            this.settings = settings;

            actionThread = StartThread(ActionLoop, "EdgeControl.Actions", false);
            audioThread = StartThread(AudioLoop, "EdgeControl.Audio", true);
            hudThread = StartThread(HudLoop, "EdgeControl.HudPump", false);
            brightnessThread = StartThread(BrightnessLoop, "EdgeControl.Brightness", false);
            mediaThread = StartThread(MediaLoop, "EdgeControl.Media", true);

            if (settings != null && settings.TickSoundEnabled) TickSound.Prewarm();
        }

        private static Thread StartThread(ThreadStart body, string name, bool mta)
        {
            Thread t = new Thread(body);
            t.IsBackground = true;
            t.Name = name;
            if (mta) t.SetApartmentState(ApartmentState.MTA);
            t.Start();
            return t;
        }

        public IHudSink Hud
        {
            get { return hud; }
            set { hud = value; }
        }

        internal Settings Config { get { return settings; } }

        public bool? BrightnessSupported
        {
            get { int s = brightnessState; return s == 0 ? (bool?)null : s == 1; }
        }

        public bool? MediaSessionSupported
        {
            get { int s = mediaState; return s == 0 ? (bool?)null : s == 1; }
        }

        // ------------------------------------------------------------------ ILevels (cached, never blocks)

        public double Volume
        {
            get { RequestAudioRefresh(); lock (levelLock) { return cVolume; } }
        }

        public bool Muted
        {
            get { RequestAudioRefresh(); lock (levelLock) { return cMuted; } }
        }

        public double Brightness
        {
            get
            {
                if (BrightnessSupported != true) return -1;
                int l = brightnessLevel;
                if (l < 0) return -1;
                if (Environment.TickCount - brightnessReadTick > 500 && Interlocked.Exchange(ref brightRefreshPending, 1) == 0)
                {
                    BrightReq r = new BrightReq(); r.Refresh = true;
                    TryAdd(brightnessQueue, r);
                }
                return l / 100.0;
            }
        }

        private void RequestAudioRefresh()
        {
            if (disposed || Environment.TickCount - cTick <= 500) return;
            if (Interlocked.Exchange(ref audioRefreshPending, 1) != 0) return;
            EnqueueAudio(delegate
            {
                try { RefreshAudioCache(); }
                finally { Interlocked.Exchange(ref audioRefreshPending, 0); }
            });
        }

        private void RefreshAudioCache()
        {
            float level; bool muted; string name;
            if (audio != null && audio.GetState(out level, out muted, out name))
            {
                lastKnownVolume = level;
                UpdateCache(level, muted);
            }
            else
            {
                lock (levelLock) { cVolume = -1; cMuted = false; cTick = Environment.TickCount; }
            }
        }

        private void UpdateCache(double level, bool muted)
        {
            lock (levelLock) { cVolume = level; cMuted = muted; cTick = Environment.TickCount; }
        }

        // ------------------------------------------------------------------ IEdgeActions

        public void Tick()
        {
            try { if (settings != null && settings.TickSoundEnabled) TickSound.Play(); }
            catch (Exception) { }
        }

        public void StepVolume(bool up, bool fine)
        {
            EnqueueAudio(delegate { DoStepVolume(up, fine); });
        }

        public void StepBrightness(bool up, bool fine)
        {
            if (brightnessState != 1) return;     // unsupported, or still probing
            BrightReq r = new BrightReq();
            r.Up = up; r.Fine = fine;
            TryAdd(brightnessQueue, r);           // the worker steps, ticks, shows the HUD and sets the panel
        }

        /// <summary>
        /// Tick feedback for one volume/brightness step. A step that moves the level ticks. Once the level is at
        /// 0% or 100% exactly ONE sound is played (the step that arrives there, or the first push when already
        /// there) and further steps against the limit are silent.
        /// </summary>
        private void StepFeedback(bool changed, bool atLimit, ref bool limitSounded)
        {
            if (changed)
            {
                Tick();
                limitSounded = atLimit;
            }
            else if (atLimit)
            {
                if (!limitSounded) { limitSounded = true; Tick(); }
            }
            else
            {
                Tick();
            }
        }

        public void BeginSeek()
        {
            EnqueueMedia(delegate { if (media != null) media.Begin(); });
        }

        public void SeekBy(double seconds)
        {
            if (seconds == 0 || double.IsNaN(seconds) || double.IsInfinity(seconds)) return;
            EnqueueMedia(delegate { if (media != null) media.Add(seconds); });
        }

        public void EndSeek()
        {
            EnqueueMedia(delegate { if (media != null) media.End(); });
        }

        public void SkipTrack(bool forward)
        {
            EnqueueMedia(delegate
            {
                if (media != null) { media.Skip(forward); return; }
                SysKeys.Tap(forward ? SysNative.VK_MEDIA_NEXT_TRACK : SysNative.VK_MEDIA_PREV_TRACK, 1);
                string a = forward ? "Next" : "Previous";
                Publish(MediaCard(null, a, null, a, forward ? HudIcon.Next : HudIcon.Previous, null));
            });
        }

        public void PlayPause()
        {
            EnqueueMedia(delegate
            {
                if (media != null) { media.TogglePlayPause(); return; }
                SysKeys.Tap(SysNative.VK_MEDIA_PLAY_PAUSE, 1);
                Publish(MediaCard(null, "Play / Pause", null, "Play / Pause", HudIcon.Play, null));
            });
        }

        /// <summary>The corner that fired is passed by the engine (custom shortcut / URL / app targets are per corner).</summary>
        public void RunCornerAction(CornerAction action, Corner corner)
        {
            if (action == CornerAction.None) return;
            switch (action)
            {
                case CornerAction.Mute: EnqueueAudio(delegate { DoMute(); }); return;
                case CornerAction.PlayPause: PlayPause(); return;
                case CornerAction.NextTrack: SkipTrack(true); return;
                case CornerAction.PreviousTrack: SkipTrack(false); return;
            }
            EnqueueAction(delegate { RunCornerActionNow(action, corner); });
        }

        // ------------------------------------------------------------------ volume (Core Audio)

        private void DoStepVolume(bool up, bool fine)
        {
            int nowTick = Environment.TickCount;
            if (nowTick - volLastStepTick > 1000) volLimitSounded = false;   // a new gesture may sound the limit again
            volLastStepTick = nowTick;

            float level; bool muted; string name;
            if (audio != null && audio.GetState(out level, out muted, out name))
            {
                float before = level;
                float target = AudioEndpoint.StepLevel(level, up, fine);
                bool nowMuted = muted;
                if (up && muted && audio.SetMute(false)) nowMuted = false;   // raising the volume unmutes
                if (audio.SetVolume(target)) level = target;
                bool changed = Math.Abs(level - before) > 0.0005f || nowMuted != muted;
                StepFeedback(changed, level <= 0.0005f || level >= 0.9995f, ref volLimitSounded);
                lastKnownVolume = level;
                UpdateCache(level, nowMuted);
                PublishVolume(level, nowMuted, name);
                return;
            }
            // No usable endpoint (no audio device?): fall back to the volume keys, HUD from the last known level.
            SysKeys.Tap(up ? SysNative.VK_VOLUME_UP : SysNative.VK_VOLUME_DOWN, fine ? 1 : 2);
            double step = fine ? 1.0 / 32.0 : 1.0 / 16.0;
            double v = Math.Max(0, Math.Min(1, lastKnownVolume + (up ? step : -step)));
            StepFeedback(Math.Abs(v - lastKnownVolume) > 0.0005, v <= 0.0005 || v >= 0.9995, ref volLimitSounded);
            lastKnownVolume = v;
            if (up) fallbackMuted = false;
            PublishVolume(v, fallbackMuted, null);
        }

        private void DoMute()
        {
            float level; bool muted; string name;
            if (audio != null && audio.GetState(out level, out muted, out name) && audio.SetMute(!muted))
            {
                lastKnownVolume = level;
                UpdateCache(level, !muted);
                PublishVolume(level, !muted, name);
                return;
            }
            SysKeys.Tap(SysNative.VK_VOLUME_MUTE, 1);
            fallbackMuted = !fallbackMuted;
            PublishVolume(lastKnownVolume, fallbackMuted, null);
        }

        private void PublishVolume(double level, bool muted, string deviceName)
        {
            HudInfo i = new HudInfo();
            i.Kind = HudKind.Slider;
            i.Id = "volume";
            i.Title = string.IsNullOrEmpty(deviceName) ? "Volume" : deviceName;
            i.Value = muted ? 0 : level;
            i.ValueText = muted ? "Muted" : Percent(level);
            i.LeftIcon = muted ? HudIcon.VolumeMute : HudIcon.VolumeLow;
            i.RightIcon = HudIcon.Volume;
            Publish(i);
        }

        private void PublishBrightness(int percent)
        {
            HudInfo i = new HudInfo();
            i.Kind = HudKind.Slider;
            i.Id = "brightness";
            i.Title = "Display";
            i.Value = Math.Max(0, Math.Min(100, percent)) / 100.0;
            i.ValueText = percent.ToString(CultureInfo.InvariantCulture) + "%";
            i.LeftIcon = HudIcon.BrightnessLow;
            i.RightIcon = HudIcon.Brightness;
            Publish(i);
        }

        private static string Percent(double level)
        {
            return ((int)Math.Round(Math.Max(0, Math.Min(1, level)) * 100)).ToString(CultureInfo.InvariantCulture) + "%";
        }

        // ------------------------------------------------------------------ HUD publishing

        /// <summary>Queues a HUD frame for the pump thread; never blocks, never throws.</summary>
        internal void Publish(HudInfo info)
        {
            if (info == null || disposed || hud == null) return;
            TryAdd(hudQueue, info);
        }

        private void HudLoop()
        {
            try
            {
                foreach (HudInfo info in hudQueue.GetConsumingEnumerable())
                {
                    IHudSink h = hud;
                    if (h == null) continue;
                    try { h.Show(info); } catch (Exception) { }
                }
            }
            catch (Exception) { }
        }

        internal static HudInfo MediaCard(string title, string fallbackTitle, string artist, string action, HudIcon icon, byte[] art)
        {
            HudInfo i = new HudInfo();
            i.Kind = HudKind.Media;
            i.Id = "media";
            i.Title = string.IsNullOrEmpty(title) ? fallbackTitle : title;
            i.Subtitle = string.IsNullOrEmpty(artist) ? action : artist + " · " + action;
            i.Icon = icon;
            i.Artwork = art;
            return i;
        }

        private void PublishSquare(CornerAction action, string title, string subtitle, HudIcon icon)
        {
            HudInfo i = new HudInfo();
            i.Kind = HudKind.Square;
            i.Id = "square:" + action;
            i.Title = title;
            i.Subtitle = subtitle;
            i.Icon = icon;
            Publish(i);
        }

        // ------------------------------------------------------------------ corner actions

        private void RunCornerActionNow(CornerAction action, Corner corner)
        {
            string label = CornerActions.Label(action);
            switch (action)
            {
                case CornerAction.TaskView:
                    PublishSquare(action, label, "Opened", HudIcon.TaskView);
                    SysKeys.Combo(SysNative.VK_TAB, SysNative.VK_LWIN); break;
                case CornerAction.ShowDesktop:
                    PublishSquare(action, label, "Shown", HudIcon.Desktop);
                    SysKeys.Combo(0x44 /* D */, SysNative.VK_LWIN); break;
                case CornerAction.StartMenu:
                    PublishSquare(action, label, "Opened", HudIcon.Start);
                    SysKeys.Tap(SysNative.VK_LWIN, 1); break;
                case CornerAction.NotificationCenter:
                    PublishSquare(action, label, "Opened", HudIcon.Notifications);
                    SysKeys.Combo(0x4E /* N */, SysNative.VK_LWIN); break;
                case CornerAction.QuickSettings:
                    PublishSquare(action, label, "Opened", HudIcon.QuickSettings);
                    SysKeys.Combo(0x41 /* A */, SysNative.VK_LWIN); break;
                case CornerAction.Search:
                    PublishSquare(action, label, "Opened", HudIcon.Search);
                    SysKeys.Combo(0x53 /* S */, SysNative.VK_LWIN); break;
                case CornerAction.FileExplorer:
                    PublishSquare(action, label, "Opened", HudIcon.Folder);
                    SysKeys.Combo(0x45 /* E */, SysNative.VK_LWIN); break;
                case CornerAction.Screenshot:   // no HUD: keep the screen clear for the snipping UI
                    SysKeys.Combo(0x53 /* S */, SysNative.VK_LWIN, SysNative.VK_LSHIFT); break;
                case CornerAction.LockScreen:
                    PublishSquare(action, "Screen", "Locked", HudIcon.Lock);
                    After(350, delegate { SysNative.LockWorkStation(); });
                    break;
                case CornerAction.TurnOffDisplay:
                    PublishSquare(action, "Display", "Off", HudIcon.Display);
                    After(350, delegate
                    {
                        SysNative.PostMessage(SysNative.HWND_BROADCAST, SysNative.WM_SYSCOMMAND,
                            new IntPtr(SysNative.SC_MONITORPOWER), new IntPtr(2));
                    });
                    break;
                case CornerAction.ToggleDarkMode:
                    {
                        bool dark = ToggleDarkMode();
                        PublishSquare(action, "Appearance", dark ? "Dark On" : "Light On", dark ? HudIcon.Moon : HudIcon.Sun);
                        break;
                    }
                case CornerAction.CustomShortcut:
                    {
                        ushort[] keys = CustomActions.ParseShortcut(settings.ShortcutFor(corner));
                        if (keys == null) { PublishSquare(action, "No Shortcut", "Not Set", HudIcon.Keyboard); break; }
                        PublishSquare(action, CustomActions.FormatShortcut(keys), "Shortcut", HudIcon.Keyboard);
                        CustomActions.SendShortcut(keys);
                        break;
                    }
                case CornerAction.OpenUrl:
                    {
                        string url = settings.UrlFor(corner);
                        string host = CustomActions.UrlDisplayName(url);
                        bool ok = host != null && CustomActions.OpenUrl(url);
                        PublishSquare(action, host ?? "No URL", ok ? "Opened URL" : "Invalid URL", HudIcon.Link);
                        break;
                    }
                case CornerAction.OpenApp:
                    {
                        string app = settings.AppFor(corner);
                        string name = CustomActions.AppDisplayName(app);
                        bool ok = CustomActions.AppExists(app) && CustomActions.OpenApp(app);
                        PublishSquare(action, name ?? "No App", ok ? "Opened" : "Not Found", HudIcon.App);
                        break;
                    }
            }
        }

        /// <summary>Flips the registry theme values and broadcasts the change; returns true when dark mode is now ON.</summary>
        private static bool ToggleDarkMode()
        {
            const string path = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
            int next;
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(path))
            {
                if (key == null) return false;
                int current = 1;
                object v = key.GetValue("AppsUseLightTheme");
                if (v is int) current = (int)v;
                next = current == 0 ? 1 : 0;
                key.SetValue("AppsUseLightTheme", next, RegistryValueKind.DWord);
                key.SetValue("SystemUsesLightTheme", next, RegistryValueKind.DWord);
            }
            UIntPtr result;
            SysNative.SendMessageTimeout(SysNative.HWND_BROADCAST, SysNative.WM_SETTINGCHANGE, UIntPtr.Zero,
                "ImmersiveColorSet", SysNative.SMTO_ABORTIFHUNG, 200, out result);
            return next == 0;
        }

        /// <summary>Runs a callback once after a delay without occupying a worker thread.</summary>
        private void After(int ms, Action a)
        {
            if (disposed) return;
            Timer t = null;
            lock (timers)
            {
                t = new Timer(delegate
                {
                    try { a(); } catch (Exception) { }
                    lock (timers) { timers.Remove(t); }
                    try { t.Dispose(); } catch (Exception) { }
                }, null, Timeout.Infinite, Timeout.Infinite);
                timers.Add(t);
            }
            t.Change(ms, Timeout.Infinite);
        }

        // ------------------------------------------------------------------ queues

        private void EnqueueAction(Action a) { TryAdd(actionQueue, a); }
        private void EnqueueMedia(Action a) { TryAdd(mediaQueue, a); }
        private void EnqueueAudio(Action a) { TryAdd(audioQueue, a); }

        private static void TryAdd<T>(BlockingCollection<T> q, T item)
        {
            try { if (!q.IsAddingCompleted) q.Add(item); }
            catch (InvalidOperationException) { }   // completed concurrently / disposed
        }

        private void RaiseCapabilitiesChanged()
        {
            EventHandler h = CapabilitiesChanged;
            if (h == null) return;
            try { h(this, EventArgs.Empty); } catch (Exception) { }
        }

        // ------------------------------------------------------------------ workers

        private void ActionLoop()
        {
            try
            {
                foreach (Action a in actionQueue.GetConsumingEnumerable())
                {
                    try { a(); } catch (Exception) { }
                }
            }
            catch (Exception) { }
        }

        private void AudioLoop()
        {
            try
            {
                audio = new AudioEndpoint();
                try { RefreshAudioCache(); } catch (Exception) { }
                foreach (Action a in audioQueue.GetConsumingEnumerable())
                {
                    try { a(); } catch (Exception) { }
                }
            }
            catch (Exception) { }
            try { if (audio != null) audio.Dispose(); } catch (Exception) { }
            audio = null;
        }

        // ------------------------------------------------------------------ brightness worker

        private void BrightnessLoop()
        {
            ProbeBrightness();
            try
            {
                foreach (BrightReq first in brightnessQueue.GetConsumingEnumerable())
                {
                    List<BrightReq> batch = new List<BrightReq>();
                    batch.Add(first);
                    BrightReq more;
                    while (brightnessQueue.TryTake(out more)) batch.Add(more);
                    try { if (brightnessState == 1) ProcessBrightness(batch); }
                    catch (Exception) { }
                    Interlocked.Exchange(ref brightRefreshPending, 0);
                }
            }
            catch (Exception) { }
            foreach (ManagementObject mo in brightnessMethods) { try { mo.Dispose(); } catch (Exception) { } }
            brightnessMethods.Clear();
        }

        private void ProbeBrightness()
        {
            bool ok = false;
            try
            {
                int level = ReadBrightness();
                if (level >= 0)
                {
                    using (ManagementObjectSearcher s = new ManagementObjectSearcher(@"root\WMI",
                        "SELECT * FROM WmiMonitorBrightnessMethods"))
                    {
                        foreach (ManagementBaseObject o in s.Get())
                        {
                            ManagementObject mo = o as ManagementObject;
                            if (mo != null) brightnessMethods.Add(mo); else o.Dispose();
                        }
                    }
                    ok = brightnessMethods.Count > 0;
                }
            }
            catch (Exception) { ok = false; }   // ManagementException, COMException, UnauthorizedAccess...
            brightnessState = ok ? 1 : 2;
            RaiseCapabilitiesChanged();
        }

        /// <summary>Reads CurrentBrightness of the first active monitor; -1 if unavailable.</summary>
        private int ReadBrightness()
        {
            int level = -1;
            using (ManagementObjectSearcher s = new ManagementObjectSearcher(@"root\WMI",
                "SELECT CurrentBrightness, Active FROM WmiMonitorBrightness"))
            {
                foreach (ManagementBaseObject o in s.Get())
                {
                    using (o)
                    {
                        if (level >= 0) continue;
                        object active = null;
                        try { active = o["Active"]; } catch (Exception) { }
                        if (active is bool && !(bool)active) continue;
                        object cb = o["CurrentBrightness"];
                        if (cb != null) level = Convert.ToInt32(cb);
                    }
                }
            }
            if (level >= 0)
            {
                brightnessLevel = level;
                brightnessReadTick = Environment.TickCount;
            }
            return level;
        }

        private void ProcessBrightness(List<BrightReq> batch)
        {
            bool anyStep = false;
            foreach (BrightReq r in batch) if (!r.Refresh) anyStep = true;
            int now = Environment.TickCount;
            bool gestureActive = now - brightLastStepTick <= 2000;
            if (!anyStep)
            {
                // Preview refresh. While we are driving the level, the panel's read-back lags/rounds: keep ours.
                if (!gestureActive) { try { ReadBrightness(); } catch (Exception) { } }
                else brightnessReadTick = now;
                return;
            }
            if (!gestureActive || brightExact < 0)
            {
                // New gesture: start from the real level (the user may have used the hardware keys meanwhile).
                int real = -1;
                try { real = ReadBrightness(); } catch (Exception) { }
                if (real < 0) real = brightnessLevel;
                if (real < 0) return;
                brightExact = real;
                brightLimitSounded = false;
            }
            foreach (BrightReq r in batch)
            {
                if (r.Refresh) continue;
                double next = AudioEndpoint.StepLevel((float)(brightExact / 100.0), r.Up, r.Fine) * 100.0;
                next = Math.Max(0, Math.Min(100, next));
                StepFeedback(Math.Abs(next - brightExact) > 0.01, next <= 0.01 || next >= 99.99, ref brightLimitSounded);
                brightExact = next;
            }
            int target = Math.Max(0, Math.Min(100, (int)Math.Round(brightExact)));
            brightLastStepTick = Environment.TickCount;
            brightnessLevel = target;
            brightnessReadTick = brightLastStepTick;
            PublishBrightness(target);            // HUD first; the WMI call below can take a few tens of ms
            bool applied = false;
            foreach (ManagementObject mo in brightnessMethods)
            {
                try
                {
                    using (ManagementBaseObject inParams = mo.GetMethodParameters("WmiSetBrightness"))
                    {
                        inParams["Timeout"] = (uint)1;
                        inParams["Brightness"] = (byte)target;
                        using (mo.InvokeMethod("WmiSetBrightness", inParams, null)) { }
                    }
                    applied = true;
                }
                catch (Exception) { }
            }
            if (!applied) brightExact = -1;       // could not set: re-read the real level on the next step
            brightLastStepTick = Environment.TickCount;
        }

        // ------------------------------------------------------------------ media worker

        private void MediaLoop()
        {
            ProbeMedia();
            try
            {
                while (!mediaQueue.IsCompleted)
                {
                    Action a;
                    bool got = false;
                    try { got = mediaQueue.TryTake(out a, 30); }
                    catch (InvalidOperationException) { break; }   // includes ObjectDisposedException
                    if (got)
                    {
                        try { a(); } catch (Exception) { }
                    }
                    if (media != null && !disposed)
                    {
                        try { media.Tick(); } catch (Exception) { }
                    }
                }
            }
            catch (Exception) { }
        }

        private void ProbeMedia()
        {
            bool ok = false;
            try
            {
                MediaSeekController c = MediaSeekController.TryCreate(this);
                if (c != null) { media = c; ok = c.HasManager; }
            }
            catch (Exception) { ok = false; }   // TypeLoadException on older Windows, COMException...
            mediaState = ok ? 1 : 2;
            RaiseCapabilitiesChanged();
        }

        internal bool IsDisposed { get { return disposed; } }

        // ------------------------------------------------------------------ dispose

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            try { actionQueue.CompleteAdding(); } catch (Exception) { }
            try { brightnessQueue.CompleteAdding(); } catch (Exception) { }
            try { mediaQueue.CompleteAdding(); } catch (Exception) { }
            try { audioQueue.CompleteAdding(); } catch (Exception) { }
            try { hudQueue.CompleteAdding(); } catch (Exception) { }
            lock (timers)
            {
                foreach (Timer t in timers) { try { t.Dispose(); } catch (Exception) { } }
                timers.Clear();
            }
            JoinQuietly(actionThread, 1000);
            JoinQuietly(audioThread, 1000);
            JoinQuietly(hudThread, 500);
            JoinQuietly(brightnessThread, 1500);
            JoinQuietly(mediaThread, 1500);
            TickSound.Dispose();
        }

        private static void JoinQuietly(Thread t, int ms)
        {
            try { if (t != null && t.IsAlive && t != Thread.CurrentThread) t.Join(ms); } catch (Exception) { }
        }
    }

    /// <summary>
    /// WinRT media control: slide-to-seek, skip, play/pause, track metadata + artwork for the HUD.
    /// Lives entirely on the media worker thread. Isolated in its own class so a missing
    /// Windows.Media.Control (older Windows) surfaces as a catchable TypeLoadException.
    /// </summary>
    internal sealed class MediaSeekController
    {
        private const int ThrottleMs = 120;
        private const int HudThrottleMs = 70;
        private const int OpTimeoutMs = 2000;
        private const int MaxArtworkBytes = 3 * 1024 * 1024;

        private readonly SystemActions owner;
        private readonly GlobalSystemMediaTransportControlsSessionManager manager;

        // seek state
        private GlobalSystemMediaTransportControlsSession session;
        private bool seeking;
        private TimeSpan basePos;
        private TimeSpan startTime;
        private TimeSpan endTime;
        private bool endKnown;
        private double offset;
        private double appliedOffset;
        private bool dirty;
        private bool hudDirty;
        private DateTime lastApplyUtc = DateTime.MinValue;
        private DateTime lastHudUtc = DateTime.MinValue;

        // metadata of the current track (artwork cached per title+artist)
        private string title;
        private string artist;
        private string artKey;
        private byte[] artwork;

        // delayed metadata refresh after a skip
        private DateTime refreshDue = DateTime.MaxValue;
        private string refreshAction;
        private HudIcon refreshIcon;

        private MediaSeekController(SystemActions owner, GlobalSystemMediaTransportControlsSessionManager manager)
        {
            this.owner = owner;
            this.manager = manager;
        }

        public bool HasManager { get { return manager != null; } }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static MediaSeekController TryCreate(SystemActions owner)
        {
            IAsyncOperation<GlobalSystemMediaTransportControlsSessionManager> op =
                GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            GlobalSystemMediaTransportControlsSessionManager m = MediaAsync.Wait(op, 5000, owner);
            return new MediaSeekController(owner, m);   // m may be null: HUD/skip fallbacks still work
        }

        private GlobalSystemMediaTransportControlsSession Current()
        {
            if (manager == null) return null;
            try { return manager.GetCurrentSession(); } catch (Exception) { return null; }
        }

        // ---------------------------------------------------------------- seek

        public void Begin()
        {
            session = null;
            seeking = true;
            offset = 0; appliedOffset = 0; dirty = false; hudDirty = false;
            endKnown = false; basePos = TimeSpan.Zero; startTime = TimeSpan.Zero; endTime = TimeSpan.Zero;
            GlobalSystemMediaTransportControlsSession s = Current();
            if (s == null) { ClearMeta(); return; }
            try
            {
                Refresh(s);
                GlobalSystemMediaTransportControlsSessionPlaybackInfo info = s.GetPlaybackInfo();
                if (info == null || info.Controls == null || !info.Controls.IsPlaybackPositionEnabled) return;

                GlobalSystemMediaTransportControlsSessionTimelineProperties tl = s.GetTimelineProperties();
                if (tl == null) return;
                TimeSpan pos = tl.Position;
                if (info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing
                    && tl.LastUpdatedTime.Year > 1601)
                {
                    TimeSpan elapsed = DateTimeOffset.Now - tl.LastUpdatedTime;
                    if (elapsed > TimeSpan.Zero && elapsed < TimeSpan.FromHours(24)) pos += elapsed;
                }
                startTime = tl.StartTime;
                endTime = tl.EndTime;
                endKnown = endTime > startTime;
                basePos = pos;
                lastApplyUtc = DateTime.MinValue;
                session = s;
            }
            catch (Exception) { session = null; }
        }

        public void Add(double seconds)
        {
            if (!seeking) Begin();
            offset += seconds;
            hudDirty = true;
            if (session != null) dirty = true;
        }

        /// <summary>Called by the worker loop every ~30 ms: throttled seeks, throttled HUD, delayed card refresh.</summary>
        public void Tick()
        {
            DateTime now = DateTime.UtcNow;
            if (now >= refreshDue) RefreshCard();
            if (!seeking) return;
            if (hudDirty && (now - lastHudUtc).TotalMilliseconds >= HudThrottleMs) PublishSeek();
            if (session != null && dirty && (now - lastApplyUtc).TotalMilliseconds >= ThrottleMs) Apply();
        }

        public void End()
        {
            try { if (session != null && dirty) Apply(); }
            catch (Exception) { }
            if (seeking && hudDirty) PublishSeek();
            seeking = false;
            session = null;
            dirty = false;
        }

        private void Apply()
        {
            GlobalSystemMediaTransportControlsSession s = session;
            if (s == null) return;
            dirty = false;
            if (offset == appliedOffset) return;
            TimeSpan target;
            try { target = basePos + TimeSpan.FromSeconds(offset); }
            catch (OverflowException) { return; }
            TimeSpan lower = startTime > TimeSpan.Zero ? startTime : TimeSpan.Zero;
            if (target < lower) target = lower;
            if (endKnown && target > endTime) target = endTime;
            lastApplyUtc = DateTime.UtcNow;
            appliedOffset = offset;
            try
            {
                IAsyncOperation<bool> op = s.TryChangePlaybackPositionAsync(target.Ticks);
                MediaAsync.Wait(op, OpTimeoutMs, owner);
            }
            catch (Exception) { }   // app vanished mid-seek
            lastApplyUtc = DateTime.UtcNow;
        }

        private void PublishSeek()
        {
            lastHudUtc = DateTime.UtcNow;
            hudDirty = false;
            double value;
            string left = "", right = "";
            if (session != null && endKnown)
            {
                TimeSpan lower = startTime > TimeSpan.Zero ? startTime : TimeSpan.Zero;
                TimeSpan target = basePos;
                try { target = basePos + TimeSpan.FromSeconds(offset); } catch (OverflowException) { }
                if (target < lower) target = lower;
                if (target > endTime) target = endTime;
                double dur = (endTime - lower).TotalSeconds;
                double el = (target - lower).TotalSeconds;
                value = dur > 0 ? el / dur : 0;
                left = FormatTime(el);
                right = FormatTime(dur);
            }
            else
            {
                double range = Math.Max(1.0, owner.Config.SeekSecondsPerSwipe);
                value = 0.5 + offset / range;
            }
            HudInfo i = new HudInfo();
            i.Kind = HudKind.Seek;
            i.Id = "seek";
            i.Title = string.IsNullOrEmpty(title) ? "Seek" : title;
            i.ValueText = GestureEngine.FormatSeekOffset(offset);
            i.Value = Math.Max(0, Math.Min(1, value));
            i.LeftText = left;
            i.RightText = right;
            i.Artwork = artwork;
            owner.Publish(i);
        }

        internal static string FormatTime(double seconds)
        {
            if (seconds < 0 || double.IsNaN(seconds)) seconds = 0;
            int t = (int)seconds;
            int h = t / 3600, m = (t / 60) % 60, s = t % 60;
            return h > 0
                ? h.ToString(CultureInfo.InvariantCulture) + ":" + m.ToString("00", CultureInfo.InvariantCulture) + ":" + s.ToString("00", CultureInfo.InvariantCulture)
                : m.ToString(CultureInfo.InvariantCulture) + ":" + s.ToString("00", CultureInfo.InvariantCulture);
        }

        // ---------------------------------------------------------------- skip / play-pause

        public void Skip(bool forward)
        {
            GlobalSystemMediaTransportControlsSession s = Current();
            bool ok = false;
            if (s != null)
            {
                try
                {
                    Refresh(s);
                    IAsyncOperation<bool> op = forward ? s.TrySkipNextAsync() : s.TrySkipPreviousAsync();
                    ok = MediaAsync.Wait(op, OpTimeoutMs, owner);
                }
                catch (Exception) { ok = false; }
            }
            else ClearMeta();
            if (!ok) SysKeys.Tap(forward ? SysNative.VK_MEDIA_NEXT_TRACK : SysNative.VK_MEDIA_PREV_TRACK, 1);

            string action = forward ? "Next" : "Previous";
            HudIcon icon = forward ? HudIcon.Next : HudIcon.Previous;
            owner.Publish(SystemActions.MediaCard(title, action, artist, action, icon, artwork));
            if (s != null)
            {
                refreshDue = DateTime.UtcNow.AddMilliseconds(350);   // pick up the new track's title/artwork
                refreshAction = action;
                refreshIcon = icon;
            }
        }

        public void TogglePlayPause()
        {
            GlobalSystemMediaTransportControlsSession s = Current();
            bool ok = false;
            bool? nowPlaying = null;
            if (s != null)
            {
                try
                {
                    Refresh(s);
                    GlobalSystemMediaTransportControlsSessionPlaybackInfo info = s.GetPlaybackInfo();
                    bool wasPlaying = info != null &&
                        info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                    ok = MediaAsync.Wait(s.TryTogglePlayPauseAsync(), OpTimeoutMs, owner);
                    nowPlaying = !wasPlaying;
                }
                catch (Exception) { ok = false; }
            }
            else ClearMeta();
            if (!ok) SysKeys.Tap(SysNative.VK_MEDIA_PLAY_PAUSE, 1);

            string action = nowPlaying == null ? "Play / Pause" : (nowPlaying.Value ? "Playing" : "Paused");
            HudIcon icon = nowPlaying != null && !nowPlaying.Value ? HudIcon.Pause : HudIcon.Play;
            owner.Publish(SystemActions.MediaCard(title, "Play / Pause", artist, action, icon, artwork));
        }

        private void RefreshCard()
        {
            refreshDue = DateTime.MaxValue;
            GlobalSystemMediaTransportControlsSession s = Current();
            if (s == null) return;
            Refresh(s);
            owner.Publish(SystemActions.MediaCard(title, refreshAction, artist, refreshAction, refreshIcon, artwork));
        }

        // ---------------------------------------------------------------- metadata

        private void ClearMeta()
        {
            title = null; artist = null; artKey = null; artwork = null;
        }

        private void Refresh(GlobalSystemMediaTransportControlsSession s)
        {
            GlobalSystemMediaTransportControlsSessionMediaProperties props = null;
            try { props = MediaAsync.Wait(s.TryGetMediaPropertiesAsync(), OpTimeoutMs, owner); }
            catch (Exception) { }
            if (props == null) { ClearMeta(); return; }
            string t = props.Title ?? "";
            string a = props.Artist ?? "";
            string key = t + "\u0001" + a;
            title = t;
            artist = a;
            if (key != artKey)
            {
                artKey = key;
                artwork = null;
                try { artwork = ReadArtwork(props.Thumbnail); } catch (Exception) { artwork = null; }
            }
        }

        private byte[] ReadArtwork(IRandomAccessStreamReference thumb)
        {
            if (thumb == null) return null;
            IRandomAccessStreamWithContentType stream = MediaAsync.Wait(thumb.OpenReadAsync(), OpTimeoutMs, owner);
            if (stream == null) return null;
            try
            {
                ulong size = stream.Size;
                if (size == 0 || size > MaxArtworkBytes) return null;
                DataReader reader = new DataReader(stream);
                try
                {
                    IAsyncOperation<uint> load = reader.LoadAsync((uint)size);
                    uint got = MediaAsync.Wait(load, OpTimeoutMs, owner);
                    if (got == 0) return null;
                    byte[] bytes = new byte[got];
                    reader.ReadBytes(bytes);
                    return bytes;
                }
                finally { try { ((IDisposable)reader).Dispose(); } catch (Exception) { } }
            }
            finally { try { ((IDisposable)stream).Dispose(); } catch (Exception) { } }
        }
    }

    /// <summary>Polls WinRT async operations (no AsTask/await, see BRIEF).</summary>
    internal static class MediaAsync
    {
        public static T Wait<T>(IAsyncOperation<T> op, int timeoutMs, SystemActions owner)
        {
            if (op == null) return default(T);
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (op.Status == AsyncStatus.Started)
            {
                if (DateTime.UtcNow > deadline || (owner != null && owner.IsDisposed))
                {
                    try { op.Cancel(); } catch (Exception) { }
                    return default(T);
                }
                Thread.Sleep(5);
            }
            if (op.Status != AsyncStatus.Completed) return default(T);
            return op.GetResults();
        }
    }

    /// <summary>Keyboard injection via SendInput.</summary>
    internal static class SysKeys
    {
        public static void Tap(ushort vk, int count)
        {
            if (count < 1) return;
            SysNative.INPUT[] inputs = new SysNative.INPUT[count * 2];
            for (int i = 0; i < count; i++)
            {
                inputs[i * 2] = Key(vk, false);
                inputs[i * 2 + 1] = Key(vk, true);
            }
            Send(inputs);
        }

        /// <summary>Modifiers down (in order), key down/up, modifiers up in reverse - one SendInput.</summary>
        public static bool Combo(ushort vk, params ushort[] modifiers)
        {
            List<SysNative.INPUT> list = new List<SysNative.INPUT>();
            foreach (ushort m in modifiers) list.Add(Key(m, false));
            list.Add(Key(vk, false));
            list.Add(Key(vk, true));
            for (int i = modifiers.Length - 1; i >= 0; i--) list.Add(Key(modifiers[i], true));
            return Send(list.ToArray());
        }

        private static bool Send(SysNative.INPUT[] inputs)
        {
            return SysNative.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(SysNative.INPUT))) == (uint)inputs.Length;
        }

        private static SysNative.INPUT Key(ushort vk, bool up)
        {
            SysNative.INPUT inp = new SysNative.INPUT();
            inp.type = SysNative.INPUT_KEYBOARD;
            inp.u.ki.wVk = vk;
            inp.u.ki.wScan = (ushort)SysNative.MapVirtualKey(vk, 0 /* MAPVK_VK_TO_VSC */);
            uint flags = 0;
            if (IsExtended(vk)) flags |= SysNative.KEYEVENTF_EXTENDEDKEY;
            if (up) flags |= SysNative.KEYEVENTF_KEYUP;
            inp.u.ki.dwFlags = flags;
            inp.u.ki.time = 0;
            inp.u.ki.dwExtraInfo = new IntPtr(SysNative.InjectedSignature);
            return inp;
        }

        private static bool IsExtended(ushort vk)
        {
            if (vk >= 0x21 && vk <= 0x28) return true;            // PgUp PgDn End Home arrows
            if (vk == 0x2D || vk == 0x2E || vk == 0x6F) return true; // Ins Del Numpad-divide
            if (vk == 0x5B || vk == 0x5C || vk == 0xA3 || vk == 0xA5) return true; // Win keys, right Ctrl/Alt
            if (vk >= 0xAD && vk <= 0xB3) return true;            // volume + media keys
            return false;
        }
    }

    internal static class SysNative
    {
        /// <summary>dwExtraInfo marker on every event we inject ("EDGE").</summary>
        public const int InjectedSignature = 0x45444745;

        public const uint INPUT_KEYBOARD = 1;
        public const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
        public const uint KEYEVENTF_KEYUP = 0x0002;

        public const ushort VK_TAB = 0x09;
        public const ushort VK_LWIN = 0x5B;
        public const ushort VK_LSHIFT = 0xA0;
        public const ushort VK_VOLUME_MUTE = 0xAD;
        public const ushort VK_VOLUME_DOWN = 0xAE;
        public const ushort VK_VOLUME_UP = 0xAF;
        public const ushort VK_MEDIA_NEXT_TRACK = 0xB0;
        public const ushort VK_MEDIA_PREV_TRACK = 0xB1;
        public const ushort VK_MEDIA_PLAY_PAUSE = 0xB3;

        public static readonly IntPtr HWND_BROADCAST = new IntPtr(0xFFFF);
        public const uint WM_SYSCOMMAND = 0x0112;
        public const uint WM_SETTINGCHANGE = 0x001A;
        public const int SC_MONITORPOWER = 0xF170;
        public const uint SMTO_ABORTIFHUNG = 0x0002;

        [StructLayout(LayoutKind.Sequential)]
        public struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Explicit)]
        public struct InputUnion
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct INPUT
        {
            public uint type;
            public InputUnion u;
        }

        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint SendInput(uint nInputs, [In] INPUT[] pInputs, int cbSize);

        [DllImport("user32.dll")]
        public static extern uint MapVirtualKey(uint uCode, uint uMapType);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool LockWorkStation();

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, UIntPtr wParam, string lParam,
            uint fuFlags, uint uTimeout, out UIntPtr lpdwResult);
    }
}
