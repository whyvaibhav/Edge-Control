// Edge Control for Windows - single-finger edge / media strip / corner double-tap recognizer (C# 5).
// Port of the macOS reference GestureEngine.swift. Pure logic: no P/Invoke, no UI, no threads.
// Time always comes from the caller (`now`, seconds, monotonic).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;

namespace EdgeControl
{
    public sealed class GestureEngine
    {
        public const float CornerZone = 0.14f;
        private const double DoubleTapInterval = 0.40;
        private const float TapMoveTolerance = 0.06f;
        private const double TapMaxDuration = 0.30;
        private const float MediaSwipeThreshold = 0.14f;
        private const float SlideEngageThreshold = 0.016f;
        private const double MinTickInterval = 0.032;
        private const double SuppressClickWindow = 0.5;
        private const double SeekTickInterval = 0.07;

        private readonly Settings settings;
        private readonly IEdgeActions actions;

        // Active single-finger gesture state
        private volatile int trackedID = -1;
        private int ignoredID = -1;
        private Edge activeEdge = Edge.None;
        private float startX, startY, lastX, lastY;
        private double touchStartTime;
        private float deltaAccumulator;
        private double lastTickTime = double.NegativeInfinity;
        private double lastSeekTickTime = double.NegativeInfinity;
        private volatile bool engagedSlide;
        private bool didSkipThisTouch;
        private bool seekBegun;
        private double seekTotalSeconds;

        // Double-tap tracking (corners + media middle)
        private Corner? lastCornerTapCorner;
        private double lastCornerTapTime;
        private double lastMediaMiddleTapTime = double.NegativeInfinity;

        // Tap-click suppression (read from other threads)
        private double lastZoneTapEndTime = double.NegativeInfinity;

        // Fresh touch-down detection
        private HashSet<int> prevTouching = new HashSet<int>();
        private HashSet<int> curTouching = new HashSet<int>();

        // Live snapshot for the UI preview
        public volatile bool PreviewTouching;
        public volatile float PreviewX, PreviewY;
        public volatile int PreviewEdge;
        public volatile string ActivityText;

        public GestureEngine(Settings settings, IEdgeActions actions)
        {
            if (settings == null) throw new ArgumentNullException("settings");
            if (actions == null) throw new ArgumentNullException("actions");
            this.settings = settings;
            this.actions = actions;
        }

        public bool IsTracking { get { return trackedID != -1; } }

        public bool CursorFrozen { get { return engagedSlide && settings.FreezeCursor && trackedID != -1; } }

        public bool ShouldSuppressClick(double now)
        {
            if (!settings.SuppressTapClicks) return false;
            if (trackedID != -1) return false;
            double t = Volatile.Read(ref lastZoneTapEndTime);
            return now - t <= SuppressClickWindow;
        }

        // ------------------------------------------------------------------ pure helpers

        public static Corner? ClassifyCorner(float x, float y, float zone)
        {
            bool inLeft = x <= zone;
            bool inRight = x >= 1.0f - zone;
            bool inBottom = y <= zone;
            bool inTop = y >= 1.0f - zone;
            if (inLeft && inTop) return Corner.TopLeft;
            if (inRight && inTop) return Corner.TopRight;
            if (inLeft && inBottom) return Corner.BottomLeft;
            if (inRight && inBottom) return Corner.BottomRight;
            return null;
        }

        public static Edge ClassifyEdge(float x, float y, float edgeWidth, bool left, bool right, bool bottom)
        {
            return ClassifyEdge(x, y, edgeWidth, left, right, bottom, false);
        }

        public static Edge ClassifyEdge(float x, float y, float edgeWidth, bool left, bool right, bool bottom, bool top)
        {
            float w = Math.Max(0.02f, Math.Min(0.15f, edgeWidth));
            if (left && x <= w) return Edge.Left;
            if (right && x >= 1.0f - w) return Edge.Right;
            if (top && y >= 1.0f - w) return Edge.Top;
            if (bottom && y <= w) return Edge.Bottom;
            return Edge.None;
        }

        public static bool IsMovingAlongEdge(Edge edge, float dx, float dy)
        {
            float adx = Math.Abs(dx);
            float ady = Math.Abs(dy);
            switch (edge)
            {
                case Edge.Left:
                case Edge.Right:
                    return ady >= adx * 1.35f;
                case Edge.Bottom:
                case Edge.Top:
                    return adx >= ady * 1.35f;
            }
            return false;
        }

        public static string FormatSeekOffset(double seconds)
        {
            string sign = seconds >= 0 ? "+" : "-";
            double absSec = Math.Abs(seconds);
            if (absSec >= 60)
            {
                int mins = (int)absSec / 60;
                int rem = (int)Math.Round(absSec, MidpointRounding.AwayFromZero) % 60;
                return sign + mins.ToString(CultureInfo.InvariantCulture) + "m " +
                       rem.ToString("00", CultureInfo.InvariantCulture) + "s";
            }
            return sign + absSec.ToString("0.0", CultureInfo.InvariantCulture) + "s";
        }

        // ------------------------------------------------------------------ entry point

        public void ProcessFrame(IList<TouchContact> contacts, bool physicalButtonDown, double now)
        {
            // Snapshot which ids touch this frame; fresh = touching now but not in the previous frame.
            curTouching.Clear();
            int touchingCount = 0;
            TouchContact c = new TouchContact();
            if (contacts != null)
            {
                for (int i = 0; i < contacts.Count; i++)
                {
                    TouchContact tc = contacts[i];
                    if (!tc.Tip) continue;
                    touchingCount++;
                    curTouching.Add(tc.Id);
                    c = tc;
                }
            }
            bool fresh = touchingCount == 1 && !prevTouching.Contains(c.Id);
            HashSet<int> swap = prevTouching; prevTouching = curTouching; curTouching = swap;

            if (touchingCount == 1)
            {
                PreviewX = c.X;
                PreviewY = c.Y;
                PreviewTouching = true;
            }
            else
            {
                PreviewTouching = false;
            }

            ProcessCore(c, touchingCount, fresh, physicalButtonDown, now);

            PreviewEdge = trackedID != -1 ? (int)activeEdge : 0;
        }

        private void ProcessCore(TouchContact c, int touchingCount, bool fresh, bool physicalButtonDown, double now)
        {
            if (!settings.Enabled)
            {
                if (trackedID != -1) EndCurrentTouch();
                ignoredID = -1;
                return;
            }

            // Multi-finger: not ours (scroll, pinch, two-finger tap...)
            if (touchingCount > 1)
            {
                if (trackedID != -1) EndCurrentTouch();
                ignoredID = -1;
                Volatile.Write(ref lastZoneTapEndTime, double.NegativeInfinity);
                return;
            }

            // Finger lifted
            if (touchingCount == 0)
            {
                ignoredID = -1;
                if (trackedID != -1) HandleTouchUp(now);
                return;
            }

            int id = c.Id;
            if (id == ignoredID) return;

            // Palm rejection (checked at touch-down and continuously)
            if (settings.PalmRejection && !c.Confident)
            {
                if (trackedID != -1) EndCurrentTouch();
                ignoredID = id;
                return;
            }

            // Physical click on the pad: the user means to click, not to use a zone.
            if (physicalButtonDown)
            {
                if (trackedID != -1) EndCurrentTouch();
                ignoredID = id;
                lastCornerTapCorner = null;
                Volatile.Write(ref lastZoneTapEndTime, double.NegativeInfinity);
                return;
            }

            if (trackedID == -1)
            {
                // Only start on a FRESH touch-down inside a zone; fingers dragged in never trigger.
                if (!fresh)
                {
                    ignoredID = id;
                    return;
                }
                BeginTouch(c, now);
            }
            else if (id == trackedID)
            {
                ContinueTouch(c, now);
            }
            else
            {
                EndCurrentTouch();
                if (fresh) BeginTouch(c, now);
                else ignoredID = id;
            }
        }

        public void Reset()
        {
            if (trackedID != -1) EndCurrentTouch();
            ignoredID = -1;
            lastCornerTapCorner = null;
            lastMediaMiddleTapTime = double.NegativeInfinity;
            Volatile.Write(ref lastZoneTapEndTime, double.NegativeInfinity);
            PreviewTouching = false;
            PreviewEdge = 0;
            // prevTouching is intentionally kept: a finger still resting on the pad must not be
            // mistaken for a fresh touch-down when frames resume.
        }

        // ------------------------------------------------------------------ gesture phases

        private float EdgeWidth()
        {
            double w = settings.EdgeWidthPercent / 100.0;
            return (float)Math.Max(0.02, Math.Min(0.15, w));
        }

        private void BeginTouch(TouchContact t, double now)
        {
            // The media strip is the bottom edge, or the top edge when SwapTopBottom is on.
            bool swap = settings.SwapTopBottom;
            Edge edge = ClassifyEdge(t.X, t.Y, EdgeWidth(), settings.LeftEnabled, settings.RightEnabled,
                settings.BottomEnabled && !swap, settings.BottomEnabled && swap);
            Corner? corner = settings.CornersEnabled ? ClassifyCorner(t.X, t.Y, CornerZone) : null;
            if (edge == Edge.None && !corner.HasValue)
            {
                ignoredID = t.Id;
                // A plain touch elsewhere: its own tap-click must not be swallowed.
                Volatile.Write(ref lastZoneTapEndTime, double.NegativeInfinity);
                return;
            }

            activeEdge = edge;
            startX = t.X; startY = t.Y;
            lastX = t.X; lastY = t.Y;
            touchStartTime = now;
            deltaAccumulator = 0;
            engagedSlide = false;
            didSkipThisTouch = false;
            seekBegun = false;
            seekTotalSeconds = 0;
            trackedID = t.Id;
        }

        private void ContinueTouch(TouchContact t, double now)
        {
            float dx = t.X - lastX;
            float dy = t.Y - lastY;
            lastX = t.X;
            lastY = t.Y;

            Edge edge = activeEdge;
            if (edge == Edge.None) return;

            float totalDX = t.X - startX;
            float totalDY = t.Y - startY;

            if (!engagedSlide)
            {
                float movement = Math.Max(Math.Abs(totalDX), Math.Abs(totalDY));
                if (movement < SlideEngageThreshold) return;

                // Must move predominantly ALONG the edge, not inward toward the center.
                if (!IsMovingAlongEdge(edge, totalDX, totalDY))
                {
                    ignoredID = trackedID;
                    EndCurrentTouch();
                    return;
                }

                engagedSlide = true;
                lastCornerTapCorner = null;
            }

            float precision = settings.PreciseSliding ? 0.5f : 1.0f;
            float baseStep = (float)(0.11 / Math.Max(0.4, settings.Sensitivity));

            switch (edge)
            {
                case Edge.Left:
                    deltaAccumulator += dy;
                    ProcessRateLimitedStep(baseStep, now, settings.SwapSides);
                    break;
                case Edge.Right:
                    deltaAccumulator += dy;
                    ProcessRateLimitedStep(baseStep, now, !settings.SwapSides);
                    break;
                case Edge.Bottom:
                case Edge.Top:
                    HandleMediaSlide(dx, totalDX, precision, now);
                    break;
            }
        }

        private void HandleTouchUp(double now)
        {
            float moved = Math.Max(Math.Abs(lastX - startX), Math.Abs(lastY - startY));
            double elapsed = now - touchStartTime;

            if (!engagedSlide && moved <= TapMoveTolerance && elapsed < TapMaxDuration)
            {
                // Any tap that started in a zone: Windows' tap-to-click for it should be swallowed.
                Volatile.Write(ref lastZoneTapEndTime, now);

                Corner? corner = settings.CornersEnabled ? ClassifyCorner(startX, startY, CornerZone) : null;
                if (corner.HasValue)
                {
                    if (lastCornerTapCorner.HasValue && lastCornerTapCorner.Value == corner.Value &&
                        now - lastCornerTapTime <= DoubleTapInterval)
                    {
                        lastCornerTapCorner = null;
                        CornerAction action = settings.ActionFor(corner.Value);
                        if (action != CornerAction.None)
                        {
                            actions.Tick();
                            actions.RunCornerAction(action, corner.Value);
                            ActivityText = CornerActions.Label(action);
                        }
                    }
                    else
                    {
                        lastCornerTapCorner = corner;
                        lastCornerTapTime = now;
                    }
                }
                else if ((activeEdge == Edge.Bottom || activeEdge == Edge.Top) && settings.BottomEnabled)
                {
                    HandleMediaStripTap(startX, now);
                }
            }

            EndCurrentTouch();
        }

        private void HandleMediaSlide(float dx, float totalDX, float precision, double now)
        {
            if (settings.SlideToSeek)
            {
                if (!seekBegun)
                {
                    seekBegun = true;
                    actions.BeginSeek();
                }
                if (Math.Abs(dx) <= 0.0005f) return;
                double range = Math.Max(20.0, Math.Min(600.0, settings.SeekSecondsPerSwipe));
                double delta = (double)dx * range * precision;
                seekTotalSeconds += delta;
                actions.SeekBy(delta);
                ActivityText = "Seek " + FormatSeekOffset(seekTotalSeconds);
                if (now - lastSeekTickTime >= SeekTickInterval)
                {
                    lastSeekTickTime = now;
                    actions.Tick();
                }
            }
            else if (!didSkipThisTouch)
            {
                if (Math.Abs(totalDX) >= MediaSwipeThreshold)
                {
                    didSkipThisTouch = true;
                    bool forward = totalDX > 0;
                    actions.Tick();
                    actions.SkipTrack(forward);
                    ActivityText = forward ? "Next track" : "Previous track";
                }
            }
        }

        private void HandleMediaStripTap(float x, double now)
        {
            if (x < 0.34f)
            {
                actions.Tick();
                actions.SkipTrack(false);
                ActivityText = "Previous track";
            }
            else if (x > 0.66f)
            {
                actions.Tick();
                actions.SkipTrack(true);
                ActivityText = "Next track";
            }
            else if (settings.MediaDoubleTapMiddle)
            {
                if (now - lastMediaMiddleTapTime <= DoubleTapInterval)
                {
                    lastMediaMiddleTapTime = double.NegativeInfinity;
                    actions.Tick();
                    actions.PlayPause();
                    ActivityText = "Play / pause";
                }
                else
                {
                    lastMediaMiddleTapTime = now;
                }
            }
            else
            {
                actions.Tick();
                actions.PlayPause();
                ActivityText = "Play / pause";
            }
        }

        private void EndCurrentTouch()
        {
            if (seekBegun)
            {
                seekBegun = false;
                actions.EndSeek();
            }
            trackedID = -1;
            activeEdge = Edge.None;
            engagedSlide = false;
            didSkipThisTouch = false;
            seekTotalSeconds = 0;
            deltaAccumulator = 0;
        }

        /// Fires at most one step per cooldown window so fast slides give distinct detents.
        private void ProcessRateLimitedStep(float deltaThreshold, double now, bool isVolume)
        {
            float t = Math.Max(0.008f, deltaThreshold);
            if (Math.Abs(deltaAccumulator) < t) return;

            if (now - lastTickTime < MinTickInterval)
            {
                // Clamp excess delta so ticks don't queue up and burst after the cooldown.
                deltaAccumulator = Math.Max(-t, Math.Min(t, deltaAccumulator));
                return;
            }

            bool up = deltaAccumulator > 0;
            deltaAccumulator = 0;
            lastTickTime = now;
            // No actions.Tick() here: StepVolume/StepBrightness tick themselves, because only they know when
            // the level has hit 0% / 100% (one last sound there, then silence).
            if (isVolume)
            {
                actions.StepVolume(up, settings.PreciseSliding);
                ActivityText = up ? "Volume up" : "Volume down";
            }
            else
            {
                actions.StepBrightness(up, settings.PreciseSliding);
                ActivityText = up ? "Brightness up" : "Brightness down";
            }
        }
    }
}
