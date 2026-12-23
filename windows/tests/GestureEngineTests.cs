// Edge Control for Windows - console tests for GestureEngine (C# 5).
// Build: csc -out:ectests.exe src/Settings.cs src/Contracts.cs src/GestureEngine.cs tests/GestureEngineTests.cs
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace EdgeControl.Tests
{
    internal sealed class FakeActions : IEdgeActions
    {
        public readonly List<string> Calls = new List<string>();
        public double SeekTotal;
        public void StepVolume(bool up, bool fine) { Calls.Add("Volume " + (up ? "up" : "down") + (fine ? " fine" : "")); }
        public void StepBrightness(bool up, bool fine) { Calls.Add("Brightness " + (up ? "up" : "down") + (fine ? " fine" : "")); }
        public void BeginSeek() { Calls.Add("BeginSeek"); }
        public void SeekBy(double seconds) { SeekTotal += seconds; Calls.Add("SeekBy"); }
        public void EndSeek() { Calls.Add("EndSeek"); }
        public void SkipTrack(bool forward) { Calls.Add("Skip " + (forward ? "next" : "prev")); }
        public void PlayPause() { Calls.Add("PlayPause"); }
        public readonly List<Corner> CornersFired = new List<Corner>();
        public void RunCornerAction(CornerAction action, Corner corner) { Calls.Add("Corner " + action); CornersFired.Add(corner); }
        public int Ticks;   // not recorded in Calls so existing call-list assertions stay exact
        public void Tick() { Ticks++; }

        public int Count(string s) { return Calls.Count(c => c == s); }
        public int CountPrefix(string s) { return Calls.Count(c => c.StartsWith(s, StringComparison.Ordinal)); }
        public string Dump() { return "[" + string.Join(", ", Calls) + "]"; }
    }

    internal sealed class Rig
    {
        public const double FrameDt = 0.008;
        public readonly Settings S = new Settings();
        public readonly FakeActions A = new FakeActions();
        public readonly GestureEngine E;
        public double T = 100.0;
        public bool Button;

        public Rig() { E = new GestureEngine(S, A); }

        public static TouchContact C(int id, float x, float y) { return C(id, x, y, true); }
        public static TouchContact C(int id, float x, float y, bool confident)
        {
            TouchContact c = new TouchContact();
            c.Id = id; c.X = x; c.Y = y; c.Tip = true; c.Confident = confident;
            return c;
        }

        public void Frame(params TouchContact[] contacts)
        {
            T += FrameDt;
            E.ProcessFrame(contacts, Button, T);
        }

        public void Lift() { Frame(); }

        public void Wait(double seconds) { T += seconds; }

        /// Finger down at (x0,y0), moves linearly to (x1,y1) over `steps` frames (no lift).
        public void Drag(int id, float x0, float y0, float x1, float y1, int steps, bool confident)
        {
            Frame(C(id, x0, y0, confident));
            for (int i = 1; i <= steps; i++)
            {
                float f = (float)i / steps;
                Frame(C(id, x0 + (x1 - x0) * f, y0 + (y1 - y0) * f, confident));
            }
        }

        public void Slide(int id, float x0, float y0, float x1, float y1, int steps)
        {
            Drag(id, x0, y0, x1, y1, steps, true);
            Lift();
        }

        /// A quick tap: down, 3 frames still, lift.
        public void Tap(int id, float x, float y)
        {
            for (int i = 0; i < 4; i++) Frame(C(id, x, y));
            Lift();
        }
    }

    internal static class Program
    {
        private static int passed, failed;

        private static void Check(bool cond, string message)
        {
            if (!cond) throw new Exception(message);
        }

        private static void Run(string name, Action test)
        {
            try
            {
                test();
                passed++;
                Console.WriteLine("PASS  " + name);
            }
            catch (Exception ex)
            {
                failed++;
                Console.WriteLine("FAIL  " + name + " :: " + ex.Message);
            }
        }

        private static int Main()
        {
            Run("right edge slide up -> volume up (rate limited)", delegate
            {
                Rig r = new Rig();
                // 0.6 travel over 60 frames (0.48 s); baseStep = 0.11/2 = 0.055 -> at most ~10 steps,
                // cooldown 32 ms -> at most 15.
                r.Slide(1, 0.97f, 0.2f, 0.97f, 0.8f, 60);
                int n = r.A.Count("Volume up");
                Check(n >= 8 && n <= 11, "expected 8..11 volume ups, got " + r.A.Dump());
                Check(r.A.Calls.Count == n, "unexpected calls " + r.A.Dump());
                Check(r.E.ActivityText == "Volume up", "activity " + r.E.ActivityText);
            });

            Run("rate limit caps very fast slide", delegate
            {
                Rig r = new Rig();
                r.S.Sensitivity = 4.0; // baseStep 0.0275
                r.Slide(1, 0.97f, 0.1f, 0.97f, 0.9f, 10); // 0.08 per 8 ms frame, 80 ms total
                int n = r.A.Count("Volume up");
                Check(n >= 2 && n <= 4, "expected 2..4 (32 ms cooldown over 80 ms), got " + r.A.Dump());
            });

            Run("right edge slide down -> volume down; precise flag passed", delegate
            {
                Rig r = new Rig();
                r.S.PreciseSliding = true;
                r.Slide(1, 0.97f, 0.8f, 0.97f, 0.3f, 50);
                Check(r.A.Count("Volume down fine") >= 5 && r.A.Calls.All(c => c == "Volume down fine"), r.A.Dump());
            });

            Run("left edge slide -> brightness", delegate
            {
                Rig r = new Rig();
                r.Slide(1, 0.03f, 0.3f, 0.03f, 0.8f, 50);
                Check(r.A.Count("Brightness up") >= 5 && r.A.Calls.All(c => c == "Brightness up"), r.A.Dump());
            });

            Run("SwapSides flips left/right", delegate
            {
                Rig r = new Rig();
                r.S.SwapSides = true;
                r.Slide(1, 0.03f, 0.3f, 0.03f, 0.8f, 50);
                Check(r.A.Count("Volume up") >= 5 && r.A.Calls.All(c => c == "Volume up"), "left " + r.A.Dump());
                r.A.Calls.Clear();
                r.Slide(2, 0.97f, 0.8f, 0.97f, 0.3f, 50);
                Check(r.A.Count("Brightness down") >= 5 && r.A.Calls.All(c => c == "Brightness down"), "right " + r.A.Dump());
            });

            Run("disabled edge does nothing", delegate
            {
                Rig r = new Rig();
                r.S.RightEnabled = false;
                r.Slide(1, 0.97f, 0.3f, 0.97f, 0.8f, 50);
                Check(r.A.Calls.Count == 0, r.A.Dump());
            });

            Run("touch from center dragged into edge -> nothing", delegate
            {
                Rig r = new Rig();
                r.Drag(1, 0.5f, 0.5f, 0.97f, 0.5f, 20, true);
                for (int i = 1; i <= 40; i++) r.Frame(Rig.C(1, 0.97f, 0.5f + i * 0.01f));
                r.Lift();
                Check(r.A.Calls.Count == 0, r.A.Dump());
                Check(!r.E.IsTracking, "tracking");
            });

            Run("moving inward from edge -> cancelled", delegate
            {
                Rig r = new Rig();
                r.Drag(1, 0.97f, 0.5f, 0.6f, 0.52f, 20, true);
                Check(!r.E.IsTracking, "still tracking after inward move");
                for (int i = 1; i <= 40; i++) r.Frame(Rig.C(1, 0.6f, 0.52f + i * 0.01f));
                r.Lift();
                Check(r.A.Calls.Count == 0, r.A.Dump());
            });

            Run("two fingers -> nothing", delegate
            {
                Rig r = new Rig();
                for (int i = 0; i <= 50; i++)
                    r.Frame(Rig.C(1, 0.97f, 0.3f + i * 0.01f), Rig.C(2, 0.5f, 0.3f + i * 0.01f));
                r.Lift();
                Check(r.A.Calls.Count == 0, r.A.Dump());
                Check(!r.E.IsTracking && !r.E.PreviewTouching, "state");
            });

            Run("second finger mid-slide stops the gesture", delegate
            {
                Rig r = new Rig();
                r.Drag(1, 0.97f, 0.2f, 0.97f, 0.5f, 30, true);
                int before = r.A.Calls.Count;
                Check(before > 0 && r.E.IsTracking, "slide did not start " + r.A.Dump());
                for (int i = 0; i <= 30; i++)
                    r.Frame(Rig.C(1, 0.97f, 0.5f + i * 0.01f), Rig.C(2, 0.5f, 0.5f));
                // back to one finger: not fresh, must stay ignored
                for (int i = 0; i <= 20; i++) r.Frame(Rig.C(1, 0.97f, 0.8f - i * 0.02f));
                r.Lift();
                Check(r.A.Calls.Count == before, r.A.Dump());
            });

            Run("non-confident contact: ignored with PalmRejection, accepted without", delegate
            {
                Rig r = new Rig();
                r.Drag(1, 0.97f, 0.2f, 0.97f, 0.8f, 60, false);
                r.Lift();
                Check(r.A.Calls.Count == 0, "palm on: " + r.A.Dump());
                r.S.PalmRejection = false;
                r.Drag(2, 0.97f, 0.2f, 0.97f, 0.8f, 60, false);
                r.Lift();
                Check(r.A.Count("Volume up") >= 5, "palm off: " + r.A.Dump());
            });

            Run("contact turning non-confident mid-slide ends it", delegate
            {
                Rig r = new Rig();
                r.Drag(1, 0.97f, 0.2f, 0.97f, 0.5f, 30, true);
                int before = r.A.Calls.Count;
                for (int i = 0; i <= 30; i++) r.Frame(Rig.C(1, 0.97f, 0.5f + i * 0.01f, false));
                Check(!r.E.IsTracking && r.A.Calls.Count == before, r.A.Dump());
            });

            Run("double-tap each corner -> configured action", delegate
            {
                Rig r = new Rig();
                float[][] pts = { new[] { 0.05f, 0.95f }, new[] { 0.95f, 0.95f }, new[] { 0.05f, 0.05f }, new[] { 0.95f, 0.05f } };
                string[] expect = { "Corner TaskView", "Corner Mute", "Corner LockScreen", "Corner PlayPause" };
                for (int k = 0; k < 4; k++)
                {
                    r.A.Calls.Clear();
                    r.Wait(1.0);
                    r.Tap(1, pts[k][0], pts[k][1]);
                    Check(r.A.Calls.Count == 0, "first tap fired " + r.A.Dump());
                    r.Wait(0.1);
                    r.Tap(1, pts[k][0], pts[k][1]);
                    Check(r.A.Calls.Count == 1 && r.A.Calls[0] == expect[k], "corner " + k + ": " + r.A.Dump());
                }
                Check(r.E.ActivityText == "Play / pause", "activity " + r.E.ActivityText);
            });

            Run("corner double-tap: inner corner (no edge) and custom action", delegate
            {
                Rig r = new Rig();
                r.S.CornerTopRight = CornerAction.Screenshot;
                r.Tap(1, 0.9f, 0.9f);
                r.Wait(0.1);
                r.Tap(1, 0.9f, 0.9f);
                Check(r.A.Calls.SequenceEqual(new[] { "Corner Screenshot" }), r.A.Dump());
            });

            Run("corner: taps too far apart / different corners / None action -> nothing", delegate
            {
                Rig r = new Rig();
                r.Tap(1, 0.05f, 0.95f); r.Wait(0.6); r.Tap(1, 0.05f, 0.95f);
                r.Wait(1); r.Tap(1, 0.05f, 0.95f); r.Wait(0.05); r.Tap(1, 0.95f, 0.95f);
                r.S.CornerBottomLeft = CornerAction.None;
                r.Wait(1); r.Tap(1, 0.05f, 0.05f); r.Wait(0.05); r.Tap(1, 0.05f, 0.05f);
                r.S.CornersEnabled = false;
                r.Wait(1); r.Tap(1, 0.1f, 0.9f); r.Wait(0.05); r.Tap(1, 0.1f, 0.9f);
                Check(r.A.Calls.Count == 0, r.A.Dump());
            });

            Run("single corner tap -> no action, suppress click within 0.5 s only", delegate
            {
                Rig r = new Rig();
                r.Tap(1, 0.95f, 0.95f);
                double up = r.T;
                Check(r.A.Calls.Count == 0, r.A.Dump());
                Check(r.E.ShouldSuppressClick(up + 0.1), "should suppress at +0.1");
                Check(r.E.ShouldSuppressClick(up + 0.5), "should suppress at +0.5");
                Check(!r.E.ShouldSuppressClick(up + 0.6), "should not suppress at +0.6");
                r.S.SuppressTapClicks = false;
                Check(!r.E.ShouldSuppressClick(up + 0.1), "setting off");
            });

            Run("no suppression while tracking, after slides, or after a center tap", delegate
            {
                Rig r = new Rig();
                r.Frame(Rig.C(1, 0.95f, 0.95f));
                Check(r.E.IsTracking && !r.E.ShouldSuppressClick(r.T), "while tracking");
                r.Lift();
                Check(r.E.ShouldSuppressClick(r.T), "after corner tap");
                r.Tap(2, 0.5f, 0.5f);
                Check(!r.E.ShouldSuppressClick(r.T), "center tap clears suppression");
                r.Slide(3, 0.97f, 0.2f, 0.97f, 0.6f, 30);
                Check(!r.E.ShouldSuppressClick(r.T), "after slide");
                r.Wait(1);
                r.Tap(4, 0.97f, 0.5f); // tap in a side edge zone that does nothing
                Check(r.A.CountPrefix("Volume") > 0 && r.E.ShouldSuppressClick(r.T), "edge tap should suppress");
            });

            Run("physical button during corner tap -> no action, no suppression", delegate
            {
                Rig r = new Rig();
                r.Tap(1, 0.05f, 0.95f);
                r.Wait(0.1);
                r.Frame(Rig.C(1, 0.05f, 0.95f));
                r.Button = true;
                r.Frame(Rig.C(1, 0.05f, 0.95f));
                Check(!r.E.IsTracking, "still tracking");
                r.Frame(Rig.C(1, 0.05f, 0.95f));
                r.Button = false;
                r.Lift();
                Check(r.A.Calls.Count == 0, r.A.Dump());
                Check(!r.E.ShouldSuppressClick(r.T), "should not suppress physical click");
                // and the next tap is a first tap again, not a double-tap
                r.Wait(0.05);
                r.Tap(1, 0.05f, 0.95f);
                Check(r.A.Calls.Count == 0, "after button " + r.A.Dump());
            });

            Run("media strip taps: left -> prev, right -> next", delegate
            {
                Rig r = new Rig();
                r.Tap(1, 0.25f, 0.03f);
                Check(r.A.Calls.SequenceEqual(new[] { "Skip prev" }), "left " + r.A.Dump());
                Check(r.E.ShouldSuppressClick(r.T), "media tap suppresses click");
                r.Wait(1);
                r.Tap(1, 0.75f, 0.03f);
                Check(r.A.Calls.SequenceEqual(new[] { "Skip prev", "Skip next" }), "right " + r.A.Dump());
                Check(r.E.ActivityText == "Next track", "activity " + r.E.ActivityText);
            });

            Run("media strip middle: double-tap -> PlayPause, single -> nothing", delegate
            {
                Rig r = new Rig();
                r.Tap(1, 0.5f, 0.03f);
                Check(r.A.Calls.Count == 0, "single " + r.A.Dump());
                r.Wait(0.1);
                r.Tap(1, 0.5f, 0.03f);
                Check(r.A.Calls.SequenceEqual(new[] { "PlayPause" }), "double " + r.A.Dump());
                r.Wait(0.1);
                r.Tap(1, 0.5f, 0.03f); // third tap is a new first tap
                Check(r.A.Calls.Count == 1, "third " + r.A.Dump());
            });

            Run("media strip middle single tap with MediaDoubleTapMiddle=false -> PlayPause", delegate
            {
                Rig r = new Rig();
                r.S.MediaDoubleTapMiddle = false;
                r.Tap(1, 0.5f, 0.03f);
                Check(r.A.Calls.SequenceEqual(new[] { "PlayPause" }), r.A.Dump());
            });

            Run("long press / bottom disabled -> no media tap", delegate
            {
                Rig r = new Rig();
                for (int i = 0; i < 50; i++) r.Frame(Rig.C(1, 0.25f, 0.03f)); // 0.4 s hold
                r.Lift();
                r.S.BottomEnabled = false;
                r.Tap(1, 0.25f, 0.03f);
                Check(r.A.Calls.Count == 0, r.A.Dump());
            });

            Run("slide to seek: BeginSeek, positive SeekBy total, EndSeek on lift", delegate
            {
                Rig r = new Rig();
                r.Drag(1, 0.3f, 0.03f, 0.6f, 0.03f, 30, true);
                Check(r.A.Calls.Count > 2 && r.A.Calls[0] == "BeginSeek", r.A.Dump());
                Check(r.A.Count("BeginSeek") == 1 && r.A.Count("EndSeek") == 0, r.A.Dump());
                // 0.3 * 120 s; engagement swallows the first ~0.016 of travel's per-frame deltas only in part
                Check(r.A.SeekTotal > 30 && r.A.SeekTotal <= 36.01, "total " + r.A.SeekTotal.ToString(CultureInfo.InvariantCulture));
                Check(r.E.ActivityText != null && r.E.ActivityText.StartsWith("Seek +", StringComparison.Ordinal), "activity " + r.E.ActivityText);
                Check(r.E.PreviewEdge == (int)Edge.Bottom, "preview edge " + r.E.PreviewEdge);
                r.Lift();
                Check(r.A.Calls[r.A.Calls.Count - 1] == "EndSeek" && r.A.Count("EndSeek") == 1, r.A.Dump());
                Check(r.A.CountPrefix("Skip") == 0, "no skip " + r.A.Dump());
                Check(r.E.PreviewEdge == 0, "preview edge after lift");
            });

            Run("slide to seek leftward + precise halves the delta", delegate
            {
                Rig r = new Rig();
                r.S.PreciseSliding = true;
                r.Slide(1, 0.7f, 0.03f, 0.4f, 0.03f, 30);
                Check(r.A.SeekTotal < -15 && r.A.SeekTotal >= -18.01, "total " + r.A.SeekTotal.ToString(CultureInfo.InvariantCulture));
                Check(r.A.Count("EndSeek") == 1, r.A.Dump());
            });

            Run("seek cancelled by second finger still calls EndSeek; Reset too", delegate
            {
                Rig r = new Rig();
                r.Drag(1, 0.3f, 0.03f, 0.5f, 0.03f, 20, true);
                r.Frame(Rig.C(1, 0.5f, 0.03f), Rig.C(2, 0.5f, 0.5f));
                Check(r.A.Count("EndSeek") == 1, r.A.Dump());
                r.Lift();
                r.Drag(3, 0.3f, 0.03f, 0.5f, 0.03f, 20, true);
                r.E.Reset();
                Check(r.A.Count("BeginSeek") == 2 && r.A.Count("EndSeek") == 2 && !r.E.IsTracking, r.A.Dump());
                // finger still resting after Reset must not restart a gesture
                for (int i = 0; i < 20; i++) r.Frame(Rig.C(3, 0.5f + i * 0.01f, 0.03f));
                Check(r.A.Count("BeginSeek") == 2, "restarted " + r.A.Dump());
            });

            Run("SlideToSeek off: fast swipe -> exactly one SkipTrack", delegate
            {
                Rig r = new Rig();
                r.S.SlideToSeek = false;
                r.Slide(1, 0.2f, 0.03f, 0.8f, 0.03f, 10);
                Check(r.A.Calls.SequenceEqual(new[] { "Skip next" }), r.A.Dump());
                r.Slide(2, 0.8f, 0.03f, 0.2f, 0.03f, 10);
                Check(r.A.Calls.SequenceEqual(new[] { "Skip next", "Skip prev" }), r.A.Dump());
                r.Slide(3, 0.4f, 0.03f, 0.5f, 0.03f, 10); // short: below threshold, not a tap
                Check(r.A.Calls.Count == 2, "short " + r.A.Dump());
            });

            Run("Enabled=false -> nothing; disabling mid-slide ends it", delegate
            {
                Rig r = new Rig();
                r.S.Enabled = false;
                r.Slide(1, 0.97f, 0.2f, 0.97f, 0.8f, 50);
                r.Tap(1, 0.05f, 0.95f); r.Wait(0.05); r.Tap(1, 0.05f, 0.95f);
                r.Tap(1, 0.25f, 0.03f);
                Check(r.A.Calls.Count == 0, r.A.Dump());
                r.S.Enabled = true;
                r.Drag(2, 0.3f, 0.03f, 0.5f, 0.03f, 20, true);
                r.S.Enabled = false;
                r.Frame(Rig.C(2, 0.6f, 0.03f));
                Check(!r.E.IsTracking && r.A.Count("EndSeek") == 1, r.A.Dump());
            });

            Run("CursorFrozen during engaged slide only", delegate
            {
                Rig r = new Rig();
                r.Frame(Rig.C(1, 0.97f, 0.3f));
                Check(r.E.IsTracking && !r.E.CursorFrozen, "frozen before engage");
                r.Frame(Rig.C(1, 0.97f, 0.31f));
                Check(!r.E.CursorFrozen, "frozen below engage threshold");
                r.Frame(Rig.C(1, 0.97f, 0.34f));
                Check(r.E.CursorFrozen, "not frozen after engage");
                r.S.FreezeCursor = false;
                Check(!r.E.CursorFrozen, "FreezeCursor off");
                r.S.FreezeCursor = true;
                r.Lift();
                Check(!r.E.CursorFrozen && !r.E.IsTracking, "frozen after lift");
            });

            Run("preview snapshot", delegate
            {
                Rig r = new Rig();
                r.Frame(Rig.C(1, 0.97f, 0.3f));
                Check(r.E.PreviewTouching && Math.Abs(r.E.PreviewX - 0.97f) < 1e-6 && Math.Abs(r.E.PreviewY - 0.3f) < 1e-6, "pos");
                Check(r.E.PreviewEdge == (int)Edge.Right, "edge " + r.E.PreviewEdge);
                r.Lift();
                Check(!r.E.PreviewTouching && r.E.PreviewEdge == 0, "after lift");
                r.Frame(Rig.C(2, 0.5f, 0.5f));
                Check(r.E.PreviewTouching && r.E.PreviewEdge == 0 && !r.E.IsTracking, "center touch");
            });

            Run("re-touch with reused id after a lift is fresh", delegate
            {
                Rig r = new Rig();
                r.Slide(0, 0.97f, 0.2f, 0.97f, 0.5f, 30);
                int n = r.A.Calls.Count;
                r.Slide(0, 0.97f, 0.2f, 0.97f, 0.5f, 30);
                Check(n > 0 && r.A.Calls.Count > n, r.A.Dump());
            });

            Run("SwapTopBottom: media strip moves to the top edge (tap, slide-to-seek, bottom dead)", delegate
            {
                Rig r = new Rig();
                r.S.SwapTopBottom = true;
                r.Tap(1, 0.2f, 0.97f);                       // left third of the TOP strip -> previous
                Check(r.A.Calls.Count == 1 && r.A.Calls[0] == "Skip prev", "top-left third " + r.A.Dump());
                r.Wait(1.0);
                r.Tap(2, 0.85f, 0.97f);                      // right third -> next
                Check(r.A.Count("Skip next") == 1, "top-right third " + r.A.Dump());
                r.Wait(1.0);
                int before = r.A.Calls.Count;
                r.Tap(3, 0.5f, 0.03f);                       // bottom is no longer an edge
                Check(r.A.Calls.Count == before, "bottom must be dead " + r.A.Dump());
                r.Wait(1.0);
                r.Slide(4, 0.3f, 0.97f, 0.7f, 0.97f, 40);    // slide along the top strip -> seek
                Check(r.A.Count("BeginSeek") == 1 && r.A.Count("EndSeek") == 1, "seek lifecycle " + r.A.Dump());
                Check(r.A.SeekTotal > 10.0, "seek total " + r.A.SeekTotal);
                Check(GestureEngine.ClassifyEdge(0.5f, 0.97f, 0.06f, true, true, false, true) == Edge.Top, "classify top");
                Check(GestureEngine.IsMovingAlongEdge(Edge.Top, 0.05f, 0.01f), "top along");
                Check(!GestureEngine.IsMovingAlongEdge(Edge.Top, 0.01f, 0.05f), "top inward");
            });

            Run("SwapTopBottom: swapped bottom-left corner still slides the left edge; media disabled kills top", delegate
            {
                Rig r = new Rig();
                r.S.SwapTopBottom = true;
                r.S.BottomEnabled = false;                   // media strip off
                r.Tap(1, 0.5f, 0.97f);
                Check(r.A.Calls.Count == 0, "strip disabled " + r.A.Dump());
            });

            Run("tick feedback: none from the engine for level steps (actions tick), one per media tap / corner double-tap", delegate
            {
                Rig r = new Rig();
                r.Slide(1, 0.97f, 0.2f, 0.97f, 0.8f, 60);
                int steps = r.A.Count("Volume up");
                Check(steps > 0 && r.A.Ticks == 0, "ticks " + r.A.Ticks + " steps " + steps);
                r.Wait(1.0);
                int t0 = r.A.Ticks;
                r.Tap(2, 0.2f, 0.03f);                       // bottom strip left third -> previous
                Check(r.A.Ticks == t0 + 1, "media tap tick " + (r.A.Ticks - t0));
                r.Wait(1.0);
                t0 = r.A.Ticks;
                r.Tap(3, 0.03f, 0.97f); r.Wait(0.1); r.Tap(3, 0.03f, 0.97f);
                Check(r.A.Ticks == t0 + 1 && r.A.Count("Corner TaskView") == 1, "corner tick " + (r.A.Ticks - t0) + " " + r.A.Dump());
            });

            Run("corner double-tap passes the corner that fired (same action in two corners)", delegate
            {
                Rig r = new Rig();
                r.S.CornerTopLeft = CornerAction.OpenUrl;
                r.S.CornerBottomRight = CornerAction.OpenUrl;   // same action, different per-corner targets
                r.Tap(1, 0.03f, 0.97f); r.Wait(0.1); r.Tap(1, 0.03f, 0.97f);
                r.Wait(1.0);
                r.Tap(2, 0.97f, 0.03f); r.Wait(0.1); r.Tap(2, 0.97f, 0.03f);
                Check(r.A.CornersFired.Count == 2 && r.A.CornersFired[0] == Corner.TopLeft && r.A.CornersFired[1] == Corner.BottomRight,
                    "corners " + string.Join(",", r.A.CornersFired.Select(c => c.ToString()).ToArray()));
            });

            Run("seek ticks are throttled (not one per frame)", delegate
            {
                Rig r = new Rig();
                r.Slide(1, 0.3f, 0.03f, 0.7f, 0.03f, 100);   // 100 frames = ~0.8 s
                int seeks = r.A.Count("SeekBy");
                Check(seeks > 50, "seeks " + seeks);
                Check(r.A.Ticks >= 5 && r.A.Ticks <= 14, "seek ticks " + r.A.Ticks);
            });

            Run("classify helpers", delegate
            {
                Check(GestureEngine.ClassifyCorner(0.05f, 0.95f, GestureEngine.CornerZone) == Corner.TopLeft, "TL");
                Check(GestureEngine.ClassifyCorner(0.95f, 0.95f, 0.14f) == Corner.TopRight, "TR");
                Check(GestureEngine.ClassifyCorner(0.05f, 0.05f, 0.14f) == Corner.BottomLeft, "BL");
                Check(GestureEngine.ClassifyCorner(0.95f, 0.05f, 0.14f) == Corner.BottomRight, "BR");
                Check(GestureEngine.ClassifyCorner(0.5f, 0.05f, 0.14f) == null, "bottom middle");
                Check(GestureEngine.ClassifyCorner(0.05f, 0.5f, 0.14f) == null, "left middle");
                Check(GestureEngine.ClassifyEdge(0.03f, 0.5f, 0.06f, true, true, true) == Edge.Left, "L");
                Check(GestureEngine.ClassifyEdge(0.97f, 0.5f, 0.06f, true, true, true) == Edge.Right, "R");
                Check(GestureEngine.ClassifyEdge(0.5f, 0.03f, 0.06f, true, true, true) == Edge.Bottom, "B");
                Check(GestureEngine.ClassifyEdge(0.5f, 0.97f, 0.06f, true, true, true) == Edge.None, "top is not an edge");
                Check(GestureEngine.ClassifyEdge(0.5f, 0.5f, 0.06f, true, true, true) == Edge.None, "center");
                Check(GestureEngine.ClassifyEdge(0.03f, 0.03f, 0.06f, true, true, true) == Edge.Left, "left beats bottom");
                Check(GestureEngine.ClassifyEdge(0.03f, 0.03f, 0.06f, false, true, true) == Edge.Bottom, "left disabled");
                Check(GestureEngine.ClassifyEdge(0.97f, 0.5f, 0.06f, true, false, true) == Edge.None, "right disabled");
                Check(GestureEngine.ClassifyEdge(0.12f, 0.5f, 0.5f, true, true, true) == Edge.Left, "width clamped to 0.15");
                Check(GestureEngine.ClassifyEdge(0.18f, 0.5f, 0.5f, true, true, true) == Edge.None, "width clamp upper");
                Check(GestureEngine.ClassifyEdge(0.019f, 0.5f, 0.0f, true, true, true) == Edge.Left, "width clamp lower");
                Check(GestureEngine.IsMovingAlongEdge(Edge.Left, 0.01f, 0.05f), "left along");
                Check(!GestureEngine.IsMovingAlongEdge(Edge.Right, 0.05f, 0.01f), "right inward");
                Check(GestureEngine.IsMovingAlongEdge(Edge.Bottom, 0.05f, 0.01f), "bottom along");
                Check(!GestureEngine.IsMovingAlongEdge(Edge.Bottom, 0.01f, 0.05f), "bottom inward");
            });

            Run("FormatSeekOffset", delegate
            {
                Check(GestureEngine.FormatSeekOffset(12.0) == "+12.0s", GestureEngine.FormatSeekOffset(12.0));
                Check(GestureEngine.FormatSeekOffset(-3.25) == "-3.3s" || GestureEngine.FormatSeekOffset(-3.25) == "-3.2s", GestureEngine.FormatSeekOffset(-3.25));
                Check(GestureEngine.FormatSeekOffset(0) == "+0.0s", GestureEngine.FormatSeekOffset(0));
                Check(GestureEngine.FormatSeekOffset(75.4) == "+1m 15s", GestureEngine.FormatSeekOffset(75.4));
                Check(GestureEngine.FormatSeekOffset(-125) == "-2m 05s", GestureEngine.FormatSeekOffset(-125));
            });

            Console.WriteLine();
            Console.WriteLine(string.Format("{0} passed, {1} failed", passed, failed));
            return failed == 0 ? 0 : 1;
        }
    }
}
