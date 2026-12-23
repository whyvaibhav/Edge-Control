// Edge Control for Windows - precision touchpad input host (C# 5).
// Owns a dedicated input thread with a hidden window that receives raw HID input from Windows
// Precision Touchpads (usage page 0x0D / usage 0x05), parses contacts with hid.dll, feeds the
// GestureEngine, and optionally installs a low-level mouse hook to freeze the cursor and
// suppress tap-clicks while an edge gesture is active.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace EdgeControl
{
    public sealed class InputHost : IDisposable
    {
        private const int WM_DESTROY = 0x0002;
        private const int WM_CLOSE = 0x0010;
        private const int WM_INPUT_DEVICE_CHANGE = 0x00FE;
        private const int WM_INPUT = 0x00FF;
        private const int WM_MOUSEMOVE = 0x0200;
        private const int WM_LBUTTONDOWN = 0x0201;
        private const int WM_LBUTTONUP = 0x0202;
        private const int WM_RBUTTONDOWN = 0x0204;
        private const int WM_RBUTTONUP = 0x0205;
        private const int WM_APP = 0x8000;
        private const int WM_APP_APPLY = WM_APP + 1;
        private const int WM_APP_RESTORE_CURSOR = WM_APP + 2;

        private const int GIDC_REMOVAL = 2;

        private readonly Settings settings;
        private readonly GestureEngine engine;

        private Thread thread;
        private readonly ManualResetEvent ready = new ManualResetEvent(false);
        private volatile IntPtr hwnd = IntPtr.Zero;
        private volatile bool disposed;
        private volatile int touchpadCount;

        private string className;
        private IntPtr hInstance;
        private InputNative.WndProc wndProcDelegate;          // kept alive (not GC'd)
        private InputNative.LowLevelMouseProc hookDelegate;   // kept alive (not GC'd)
        private IntPtr hook = IntPtr.Zero;
        private bool rawRegistered;

        // Raw input buffer (input thread only)
        private IntPtr rawBuffer = IntPtr.Zero;
        private int rawBufferSize;
        private readonly int rawHeaderSize = 8 + 2 * IntPtr.Size;

        private readonly Dictionary<IntPtr, TouchpadDevice> devices = new Dictionary<IntPtr, TouchpadDevice>();
        private readonly ushort[] usageList = new ushort[32];

        // Gesture/cursor state (input thread only)
        private bool wasTracking;
        private bool wasFrozen;
        private InputNative.POINT savedCursor;
        private bool haveSavedCursor;
        private bool leftSuppressed;
        private bool rightSuppressed;

        public event EventHandler DevicesChanged;

        public InputHost(Settings settings, GestureEngine engine)
        {
            if (settings == null) throw new ArgumentNullException("settings");
            if (engine == null) throw new ArgumentNullException("engine");
            this.settings = settings;
            this.engine = engine;
        }

        public int TouchpadCount { get { return touchpadCount; } }

        public void Start()
        {
            if (disposed || thread != null) return;
            thread = new Thread(ThreadMain);
            thread.IsBackground = true;
            thread.Name = "EdgeControl touchpad input";
            thread.Start();
            ready.WaitOne(3000);
        }

        public void ApplySettings()
        {
            IntPtr h = hwnd;
            if (h != IntPtr.Zero) InputNative.PostMessage(h, WM_APP_APPLY, IntPtr.Zero, IntPtr.Zero);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            IntPtr h = hwnd;
            if (h != IntPtr.Zero) InputNative.PostMessage(h, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            Thread t = thread;
            if (t != null && t != Thread.CurrentThread)
            {
                try { t.Join(2000); } catch (Exception) { }
            }
        }

        // ------------------------------------------------------------------ thread / window

        private void ThreadMain()
        {
            try
            {
                if (!CreateWindow()) return;
                RegisterRawInput();
                RecountDevices();
                UpdateHook();
                ready.Set();

                // Dispose may have happened before the window existed.
                if (disposed) InputNative.PostMessage(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);

                InputNative.MSG msg;
                while (InputNative.GetMessage(out msg, IntPtr.Zero, 0, 0) > 0)
                {
                    InputNative.TranslateMessage(ref msg);
                    InputNative.DispatchMessage(ref msg);
                }
            }
            catch (Exception) { }
            finally
            {
                ready.Set();
                Cleanup();
            }
        }

        private bool CreateWindow()
        {
            hInstance = InputNative.GetModuleHandle(null);
            wndProcDelegate = WindowProc;
            hookDelegate = HookProc;
            className = "EdgeControl.InputHost." + Guid.NewGuid().ToString("N");

            InputNative.WNDCLASSEX wc = new InputNative.WNDCLASSEX();
            wc.cbSize = (uint)Marshal.SizeOf(typeof(InputNative.WNDCLASSEX));
            wc.lpfnWndProc = wndProcDelegate;
            wc.hInstance = hInstance;
            wc.lpszClassName = className;
            if (InputNative.RegisterClassEx(ref wc) == 0) return false;

            IntPtr h = InputNative.CreateWindowEx(InputNative.WS_EX_TOOLWINDOW, className, "Edge Control Input",
                InputNative.WS_POPUP, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, hInstance, IntPtr.Zero);
            if (h == IntPtr.Zero) return false;
            hwnd = h;
            return true;
        }

        private void RegisterRawInput()
        {
            InputNative.RAWINPUTDEVICE[] rid = new InputNative.RAWINPUTDEVICE[1];
            rid[0].usUsagePage = 0x0D;
            rid[0].usUsage = 0x05;
            rid[0].dwFlags = InputNative.RIDEV_INPUTSINK | InputNative.RIDEV_DEVNOTIFY;
            rid[0].hwndTarget = hwnd;
            rawRegistered = InputNative.RegisterRawInputDevices(rid, 1,
                (uint)Marshal.SizeOf(typeof(InputNative.RAWINPUTDEVICE)));
        }

        private void UnregisterRawInput()
        {
            if (!rawRegistered) return;
            rawRegistered = false;
            InputNative.RAWINPUTDEVICE[] rid = new InputNative.RAWINPUTDEVICE[1];
            rid[0].usUsagePage = 0x0D;
            rid[0].usUsage = 0x05;
            rid[0].dwFlags = InputNative.RIDEV_REMOVE;
            rid[0].hwndTarget = IntPtr.Zero;
            InputNative.RegisterRawInputDevices(rid, 1, (uint)Marshal.SizeOf(typeof(InputNative.RAWINPUTDEVICE)));
        }

        private void Cleanup()
        {
            try
            {
                RemoveHook();
                UnregisterRawInput();
                if (hwnd != IntPtr.Zero)
                {
                    InputNative.DestroyWindow(hwnd);
                    hwnd = IntPtr.Zero;
                }
                foreach (TouchpadDevice d in devices.Values) if (d != null) d.Free();
                devices.Clear();
                if (rawBuffer != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(rawBuffer);
                    rawBuffer = IntPtr.Zero;
                    rawBufferSize = 0;
                }
                if (className != null) InputNative.UnregisterClass(className, hInstance);
            }
            catch (Exception) { }
        }

        private IntPtr WindowProc(IntPtr h, uint msg, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                switch ((int)msg)
                {
                    case WM_INPUT:
                        HandleRawInput(lParam);
                        break; // fall through to DefWindowProc for cleanup
                    case WM_INPUT_DEVICE_CHANGE:
                        HandleDeviceChange(wParam.ToInt64(), lParam);
                        return IntPtr.Zero;
                    case WM_APP_APPLY:
                        if (!settings.Enabled) ResetEngine();
                        UpdateHook();
                        return IntPtr.Zero;
                    case WM_APP_RESTORE_CURSOR:
                        if (haveSavedCursor) InputNative.SetCursorPos(savedCursor.X, savedCursor.Y);
                        return IntPtr.Zero;
                    case WM_CLOSE:
                        InputNative.DestroyWindow(h);
                        return IntPtr.Zero;
                    case WM_DESTROY:
                        RemoveHook();
                        UnregisterRawInput();
                        hwnd = IntPtr.Zero;
                        InputNative.PostQuitMessage(0);
                        return IntPtr.Zero;
                }
            }
            catch (Exception) { }
            return InputNative.DefWindowProc(h, msg, wParam, lParam);
        }

        // ------------------------------------------------------------------ devices

        private void HandleDeviceChange(long change, IntPtr hDevice)
        {
            if (change == GIDC_REMOVAL)
            {
                TouchpadDevice d;
                if (devices.TryGetValue(hDevice, out d))
                {
                    if (d != null) d.Free();
                    devices.Remove(hDevice);
                }
                ResetEngine();
            }
            RecountDevices();
            UpdateHook();
            EventHandler ev = DevicesChanged;
            if (ev != null)
            {
                try { ev(this, EventArgs.Empty); } catch (Exception) { }
            }
        }

        private void RecountDevices()
        {
            int count = 0;
            try
            {
                uint size = (uint)Marshal.SizeOf(typeof(InputNative.RAWINPUTDEVICELIST));
                uint num = 0;
                if (InputNative.GetRawInputDeviceList(null, ref num, size) != 0 || num == 0)
                {
                    touchpadCount = 0;
                    return;
                }
                InputNative.RAWINPUTDEVICELIST[] list = new InputNative.RAWINPUTDEVICELIST[num + 8];
                num = (uint)list.Length;
                uint got = InputNative.GetRawInputDeviceList(list, ref num, size);
                if (got == uint.MaxValue)
                {
                    touchpadCount = 0;
                    return;
                }
                IntPtr info = Marshal.AllocHGlobal(64);
                try
                {
                    for (int i = 0; i < (int)got && i < list.Length; i++)
                    {
                        if (list[i].dwType != InputNative.RIM_TYPEHID) continue;
                        for (int b = 0; b < 64; b++) Marshal.WriteByte(info, b, 0);
                        Marshal.WriteInt32(info, 0, 32);      // RID_DEVICE_INFO.cbSize
                        uint sz = 32;
                        uint r = InputNative.GetRawInputDeviceInfo(list[i].hDevice, InputNative.RIDI_DEVICEINFO, info, ref sz);
                        if (r == uint.MaxValue || r == 0) continue;
                        if (Marshal.ReadInt32(info, 4) != InputNative.RIM_TYPEHID) continue;
                        // RID_DEVICE_INFO_HID: dwVendorId@8, dwProductId@12, dwVersionNumber@16, usUsagePage@20, usUsage@22
                        ushort page = (ushort)Marshal.ReadInt16(info, 20);
                        ushort usage = (ushort)Marshal.ReadInt16(info, 22);
                        if (page == 0x0D && usage == 0x05) count++;
                    }
                }
                finally { Marshal.FreeHGlobal(info); }
            }
            catch (Exception) { }
            touchpadCount = count;
        }

        private TouchpadDevice GetDevice(IntPtr hDevice)
        {
            TouchpadDevice d;
            if (devices.TryGetValue(hDevice, out d)) return d;
            d = TouchpadDevice.Create(hDevice);   // may be null (unparseable); cache the failure too
            devices[hDevice] = d;
            return d;
        }

        // ------------------------------------------------------------------ raw input

        private void HandleRawInput(IntPtr hRawInput)
        {
            try
            {
                uint size = 0;
                if (InputNative.GetRawInputData(hRawInput, InputNative.RID_INPUT, IntPtr.Zero, ref size, (uint)rawHeaderSize) != 0) return;
                if (size == 0) return;
                if (rawBufferSize < (int)size)
                {
                    if (rawBuffer != IntPtr.Zero) Marshal.FreeHGlobal(rawBuffer);
                    rawBufferSize = Math.Max((int)size, 1024);
                    rawBuffer = Marshal.AllocHGlobal(rawBufferSize);
                }
                uint got = InputNative.GetRawInputData(hRawInput, InputNative.RID_INPUT, rawBuffer, ref size, (uint)rawHeaderSize);
                if (got == uint.MaxValue || got < (uint)rawHeaderSize + 8) return;

                int type = Marshal.ReadInt32(rawBuffer, 0);
                if (type != InputNative.RIM_TYPEHID) return;
                IntPtr hDevice = Marshal.ReadIntPtr(rawBuffer, 8);
                int sizeHid = Marshal.ReadInt32(rawBuffer, rawHeaderSize);
                int count = Marshal.ReadInt32(rawBuffer, rawHeaderSize + 4);
                if (sizeHid <= 0 || count <= 0) return;
                long dataStart = rawHeaderSize + 8;
                if (dataStart + (long)sizeHid * count > got) return;

                TouchpadDevice dev = GetDevice(hDevice);
                if (dev == null) return;

                for (int i = 0; i < count; i++)
                {
                    IntPtr report = new IntPtr(rawBuffer.ToInt64() + dataStart + (long)i * sizeHid);
                    if (dev.ParseReport(report, (uint)sizeHid, usageList)) DeliverFrame(dev);
                }
            }
            catch (Exception) { }
        }

        private void DeliverFrame(TouchpadDevice dev)
        {
            if (!settings.Enabled) return;
            try
            {
                engine.ProcessFrame(dev.Frame, dev.ButtonDown, Clock.Now);
            }
            catch (Exception) { }
            AfterFrame();
        }

        private void AfterFrame()
        {
            bool tracking = engine.IsTracking;
            bool frozen = engine.CursorFrozen;
            if (tracking && !wasTracking)
            {
                InputNative.POINT p;
                if (InputNative.GetCursorPos(out p))
                {
                    savedCursor = p;
                    haveSavedCursor = true;
                }
            }
            if (frozen && !wasFrozen && haveSavedCursor)
            {
                IntPtr h = hwnd;
                if (h != IntPtr.Zero) InputNative.PostMessage(h, WM_APP_RESTORE_CURSOR, IntPtr.Zero, IntPtr.Zero);
            }
            wasTracking = tracking;
            wasFrozen = frozen;
        }

        private void ResetEngine()
        {
            try { engine.Reset(); } catch (Exception) { }
            foreach (TouchpadDevice d in devices.Values) if (d != null) d.ResetFrame();
            wasTracking = false;
            wasFrozen = false;
        }

        /// <summary>Processes WM_INPUT messages already queued so the engine has seen the latest lift.</summary>
        private void DrainRawInput()
        {
            IntPtr h = hwnd;
            if (h == IntPtr.Zero) return;
            InputNative.MSG msg;
            int guard = 0;
            while (guard++ < 256 && InputNative.PeekMessage(out msg, h, WM_INPUT, WM_INPUT, InputNative.PM_REMOVE))
            {
                HandleRawInput(msg.lParam);
                InputNative.DefWindowProc(msg.hwnd, msg.message, msg.wParam, msg.lParam);
            }
        }

        // ------------------------------------------------------------------ mouse hook

        private void UpdateHook()
        {
            bool want = !disposed && settings.Enabled && touchpadCount > 0
                && (settings.FreezeCursor || settings.SuppressTapClicks);
            if (want && hook == IntPtr.Zero)
            {
                hook = InputNative.SetWindowsHookEx(InputNative.WH_MOUSE_LL, hookDelegate, InputNative.GetModuleHandle(null), 0);
            }
            else if (!want && hook != IntPtr.Zero)
            {
                RemoveHook();
            }
        }

        private void RemoveHook()
        {
            if (hook != IntPtr.Zero)
            {
                InputNative.UnhookWindowsHookEx(hook);
                hook = IntPtr.Zero;
            }
            leftSuppressed = false;
            rightSuppressed = false;
        }

        private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (nCode >= 0 && lParam != IntPtr.Zero)
                {
                    int flags = Marshal.ReadInt32(lParam, 12);   // MSLLHOOKSTRUCT.flags
                    if ((flags & InputNative.LLMHF_INJECTED) == 0)
                    {
                        int msg = wParam.ToInt32();
                        switch (msg)
                        {
                            case WM_MOUSEMOVE:
                                if (settings.FreezeCursor && engine.CursorFrozen) return new IntPtr(1);
                                break;
                            case WM_LBUTTONDOWN:
                            case WM_RBUTTONDOWN:
                                if (settings.SuppressTapClicks)
                                {
                                    DrainRawInput();
                                    if (engine.ShouldSuppressClick(Clock.Now))
                                    {
                                        if (msg == WM_LBUTTONDOWN) leftSuppressed = true; else rightSuppressed = true;
                                        return new IntPtr(1);
                                    }
                                }
                                if (msg == WM_LBUTTONDOWN) leftSuppressed = false; else rightSuppressed = false;
                                break;
                            case WM_LBUTTONUP:
                                if (leftSuppressed) { leftSuppressed = false; return new IntPtr(1); }
                                break;
                            case WM_RBUTTONUP:
                                if (rightSuppressed) { rightSuppressed = false; return new IntPtr(1); }
                                break;
                        }
                    }
                }
            }
            catch (Exception) { }
            return InputNative.CallNextHookEx(hook, nCode, wParam, lParam);
        }
    }

    /// <summary>Per-device HID parsing state for one precision touchpad top-level collection.</summary>
    internal sealed class TouchpadDevice
    {
        private const int HidP_Input = 0;
        private const int HIDP_STATUS_SUCCESS = 0x00110000;
        private const ushort PageGenericDesktop = 0x01;
        private const ushort PageDigitizer = 0x0D;
        private const ushort PageButton = 0x09;
        private const ushort UsageX = 0x30;
        private const ushort UsageY = 0x31;
        private const ushort UsageTip = 0x42;
        private const ushort UsageConfidence = 0x47;
        private const ushort UsageContactId = 0x51;
        private const ushort UsageContactCount = 0x54;

        private IntPtr preparsed;
        private readonly List<TouchpadFinger> fingers = new List<TouchpadFinger>();
        private bool hasContactCount;
        private ushort contactCountLink;
        private bool hasButton;
        private ushort buttonLink;

        // frame assembly
        private int expected;
        public readonly List<TouchContact> Frame = new List<TouchContact>(10);
        public bool ButtonDown;

        public static TouchpadDevice Create(IntPtr hDevice)
        {
            IntPtr pp = IntPtr.Zero;
            try
            {
                uint size = 0;
                if (InputNative.GetRawInputDeviceInfo(hDevice, InputNative.RIDI_PREPARSEDDATA, IntPtr.Zero, ref size) != 0 || size == 0)
                    return null;
                pp = Marshal.AllocHGlobal((int)size);
                uint r = InputNative.GetRawInputDeviceInfo(hDevice, InputNative.RIDI_PREPARSEDDATA, pp, ref size);
                if (r == uint.MaxValue || r == 0) { Marshal.FreeHGlobal(pp); return null; }
                TouchpadDevice d = new TouchpadDevice();
                d.preparsed = pp;
                if (!d.Init()) { d.Free(); return null; }
                return d;
            }
            catch (Exception)
            {
                if (pp != IntPtr.Zero) Marshal.FreeHGlobal(pp);
                return null;
            }
        }

        public void Free()
        {
            if (preparsed != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(preparsed);
                preparsed = IntPtr.Zero;
            }
        }

        public void ResetFrame()
        {
            expected = 0;
            Frame.Clear();
        }

        private static bool Covers(byte[] caps, int off, ushort usage)
        {
            bool isRange = caps[off + 12] != 0;
            ushort u0 = BitConverter.ToUInt16(caps, off + 56);
            if (!isRange) return u0 == usage;
            ushort u1 = BitConverter.ToUInt16(caps, off + 58);
            return usage >= u0 && usage <= u1;
        }

        private bool Init()
        {
            // HIDP_CAPS (64 bytes)
            byte[] caps = new byte[64];
            if (InputNative.HidP_GetCaps(preparsed, caps) != HIDP_STATUS_SUCCESS) return false;
            ushort numButtonCaps = BitConverter.ToUInt16(caps, 46);
            ushort numValueCaps = BitConverter.ToUInt16(caps, 48);
            if (numValueCaps == 0) return false;

            // HIDP_VALUE_CAPS (72 bytes each)
            byte[] vcaps = new byte[72 * numValueCaps];
            ushort vlen = numValueCaps;
            if (InputNative.HidP_GetValueCaps(HidP_Input, vcaps, ref vlen, preparsed) != HIDP_STATUS_SUCCESS) return false;

            byte[] bcaps = new byte[72 * Math.Max(1, (int)numButtonCaps)];
            ushort blen = numButtonCaps;
            if (numButtonCaps > 0 &&
                InputNative.HidP_GetButtonCaps(HidP_Input, bcaps, ref blen, preparsed) != HIDP_STATUS_SUCCESS)
                blen = 0;

            Dictionary<ushort, TouchpadFinger> byLink = new Dictionary<ushort, TouchpadFinger>();
            // pass 1: X values define finger collections
            for (int i = 0; i < vlen; i++)
            {
                int off = i * 72;
                ushort page = BitConverter.ToUInt16(vcaps, off);
                ushort link = BitConverter.ToUInt16(vcaps, off + 6);
                if (page == PageGenericDesktop && Covers(vcaps, off, UsageX) && !byLink.ContainsKey(link))
                {
                    TouchpadFinger f = new TouchpadFinger();
                    f.Link = link;
                    ReadRange(vcaps, off, out f.XMin, out f.XMax);
                    byLink[link] = f;
                }
            }
            // pass 2: Y, contact id, contact count
            for (int i = 0; i < vlen; i++)
            {
                int off = i * 72;
                ushort page = BitConverter.ToUInt16(vcaps, off);
                ushort link = BitConverter.ToUInt16(vcaps, off + 6);
                TouchpadFinger f;
                byLink.TryGetValue(link, out f);
                if (page == PageGenericDesktop && Covers(vcaps, off, UsageY) && f != null && !f.HasY)
                {
                    f.HasY = true;
                    ReadRange(vcaps, off, out f.YMin, out f.YMax);
                }
                else if (page == PageDigitizer && Covers(vcaps, off, UsageContactId) && f != null)
                {
                    f.HasContactId = true;
                }
                else if (page == PageDigitizer && Covers(vcaps, off, UsageContactCount) && !hasContactCount)
                {
                    hasContactCount = true;
                    contactCountLink = link;
                }
            }
            // buttons: tip / confidence per finger, physical button anywhere
            for (int i = 0; i < blen; i++)
            {
                int off = i * 72;
                ushort page = BitConverter.ToUInt16(bcaps, off);
                ushort link = BitConverter.ToUInt16(bcaps, off + 6);
                TouchpadFinger f;
                byLink.TryGetValue(link, out f);
                if (page == PageDigitizer && f != null)
                {
                    if (Covers(bcaps, off, UsageTip)) f.HasTip = true;
                    if (Covers(bcaps, off, UsageConfidence)) f.HasConfidence = true;
                }
                else if (page == PageButton && Covers(bcaps, off, 1) && !hasButton)
                {
                    hasButton = true;
                    buttonLink = link;
                }
            }

            foreach (TouchpadFinger f in byLink.Values)
                if (f.HasY) fingers.Add(f);
            fingers.Sort(delegate(TouchpadFinger a, TouchpadFinger b) { return a.Link.CompareTo(b.Link); });
            return fingers.Count > 0;
        }

        private static void ReadRange(byte[] caps, int off, out long min, out long max)
        {
            min = BitConverter.ToInt32(caps, off + 40);
            max = BitConverter.ToInt32(caps, off + 44);
            if (max <= min)
            {
                // Some devices declare a bogus range (e.g. sign issues); fall back to the field width.
                int bits = BitConverter.ToUInt16(caps, off + 18);
                min = 0;
                max = bits > 0 && bits < 32 ? (1L << bits) - 1 : 0xFFFF;
            }
        }

        private static float Normalize(uint v, long min, long max)
        {
            float n = (float)(((double)v - min) / (double)(max - min));
            if (n < 0f) n = 0f;
            if (n > 1f) n = 1f;
            return n;
        }

        /// <summary>Parses one input report. Returns true when Frame holds a complete frame to deliver.</summary>
        public bool ParseReport(IntPtr report, uint length, ushort[] usageList)
        {
            if (preparsed == IntPtr.Zero) return false;
            uint value;
            int contactCount = -1;
            if (hasContactCount)
            {
                if (InputNative.HidP_GetUsageValue(HidP_Input, PageDigitizer, contactCountLink, UsageContactCount,
                        out value, preparsed, report, length) != HIDP_STATUS_SUCCESS)
                    return false;   // probably a different report id
                contactCount = (int)value;
            }

            if (hasButton)
            {
                uint n = (uint)usageList.Length;
                if (InputNative.HidP_GetUsages(HidP_Input, PageButton, buttonLink, usageList, ref n,
                        preparsed, report, length) == HIDP_STATUS_SUCCESS)
                {
                    bool down = false;
                    for (int i = 0; i < n && i < usageList.Length; i++) if (usageList[i] == 1) down = true;
                    ButtonDown = down;
                }
            }

            if (hasContactCount)
            {
                if (contactCount > 0)
                {
                    Frame.Clear();
                    expected = contactCount;
                }
                if (expected <= 0) return false;
            }
            else
            {
                Frame.Clear();
            }

            for (int i = 0; i < fingers.Count; i++)
            {
                if (hasContactCount && Frame.Count >= expected) break;
                TouchContact c;
                if (!ReadFinger(fingers[i], i, report, length, usageList, out c))
                {
                    if (hasContactCount) { ResetFrame(); return false; }
                    continue;
                }
                Frame.Add(c);
            }

            if (!hasContactCount) return true;
            if (Frame.Count >= expected)
            {
                expected = 0;
                return true;
            }
            return false;
        }

        private bool ReadFinger(TouchpadFinger f, int index, IntPtr report, uint length, ushort[] usageList, out TouchContact c)
        {
            c = new TouchContact();
            uint x, y;
            if (InputNative.HidP_GetUsageValue(HidP_Input, PageGenericDesktop, f.Link, UsageX, out x, preparsed, report, length) != HIDP_STATUS_SUCCESS)
                return false;
            if (InputNative.HidP_GetUsageValue(HidP_Input, PageGenericDesktop, f.Link, UsageY, out y, preparsed, report, length) != HIDP_STATUS_SUCCESS)
                return false;
            c.X = Normalize(x, f.XMin, f.XMax);
            c.Y = 1f - Normalize(y, f.YMin, f.YMax);

            c.Id = index;
            if (f.HasContactId)
            {
                uint id;
                if (InputNative.HidP_GetUsageValue(HidP_Input, PageDigitizer, f.Link, UsageContactId, out id, preparsed, report, length) == HIDP_STATUS_SUCCESS)
                    c.Id = (int)id;
            }

            bool tip = !f.HasTip;   // no tip usage: assume touching
            bool confident = true;
            if (f.HasTip || f.HasConfidence)
            {
                uint n = (uint)usageList.Length;
                if (InputNative.HidP_GetUsages(HidP_Input, PageDigitizer, f.Link, usageList, ref n, preparsed, report, length) == HIDP_STATUS_SUCCESS)
                {
                    bool t = false, conf = false;
                    for (int i = 0; i < n && i < usageList.Length; i++)
                    {
                        if (usageList[i] == UsageTip) t = true;
                        else if (usageList[i] == UsageConfidence) conf = true;
                    }
                    if (f.HasTip) tip = t;
                    if (f.HasConfidence) confident = conf;
                }
                else if (f.HasTip)
                {
                    return false;
                }
            }
            c.Tip = tip;
            c.Confident = confident;
            return true;
        }
    }

    internal sealed class TouchpadFinger
    {
        public ushort Link;
        public long XMin, XMax, YMin, YMax;
        public bool HasY, HasContactId, HasTip, HasConfidence;
    }

    internal static class InputNative
    {
        public const uint WS_EX_TOOLWINDOW = 0x00000080;
        public const uint WS_POPUP = 0x80000000;
        public const uint PM_REMOVE = 0x0001;
        public const int WH_MOUSE_LL = 14;
        public const int LLMHF_INJECTED = 0x00000001;

        public const uint RIDEV_REMOVE = 0x00000001;
        public const uint RIDEV_INPUTSINK = 0x00000100;
        public const uint RIDEV_DEVNOTIFY = 0x00002000;
        public const uint RID_INPUT = 0x10000003;
        public const uint RIDI_PREPARSEDDATA = 0x20000005;
        public const uint RIDI_DEVICEINFO = 0x2000000b;
        public const int RIM_TYPEHID = 2;

        public delegate IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
        public delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct WNDCLASSEX
        {
            public uint cbSize;
            public uint style;
            public WndProc lpfnWndProc;
            public int cbClsExtra;
            public int cbWndExtra;
            public IntPtr hInstance;
            public IntPtr hIcon;
            public IntPtr hCursor;
            public IntPtr hbrBackground;
            public string lpszMenuName;
            public string lpszClassName;
            public IntPtr hIconSm;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X; public int Y; }

        [StructLayout(LayoutKind.Sequential)]
        public struct MSG
        {
            public IntPtr hwnd;
            public uint message;
            public IntPtr wParam;
            public IntPtr lParam;
            public uint time;
            public POINT pt;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct RAWINPUTDEVICE
        {
            public ushort usUsagePage;
            public ushort usUsage;
            public uint dwFlags;
            public IntPtr hwndTarget;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct RAWINPUTDEVICELIST
        {
            public IntPtr hDevice;
            public int dwType;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern ushort RegisterClassEx(ref WNDCLASSEX wc);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool UnregisterClass(string className, IntPtr hInstance);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr CreateWindowEx(uint exStyle, string className, string windowName, uint style,
            int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr hInstance, IntPtr param);

        [DllImport("user32.dll")]
        public static extern bool DestroyWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern IntPtr DefWindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern int GetMessage(out MSG msg, IntPtr hWnd, uint min, uint max);

        [DllImport("user32.dll")]
        public static extern bool PeekMessage(out MSG msg, IntPtr hWnd, uint min, uint max, uint remove);

        [DllImport("user32.dll")]
        public static extern bool TranslateMessage(ref MSG msg);

        [DllImport("user32.dll")]
        public static extern IntPtr DispatchMessage(ref MSG msg);

        [DllImport("user32.dll")]
        public static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern void PostQuitMessage(int exitCode);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr GetModuleHandle(string moduleName);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool RegisterRawInputDevices([In] RAWINPUTDEVICE[] devices, uint count, uint size);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint GetRawInputData(IntPtr hRawInput, uint command, IntPtr data, ref uint size, uint headerSize);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint GetRawInputDeviceList([In, Out] RAWINPUTDEVICELIST[] list, ref uint count, uint size);

        [DllImport("user32.dll", EntryPoint = "GetRawInputDeviceInfoW", SetLastError = true)]
        public static extern uint GetRawInputDeviceInfo(IntPtr hDevice, uint command, IntPtr data, ref uint size);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc proc, IntPtr hMod, uint threadId);

        [DllImport("user32.dll")]
        public static extern bool UnhookWindowsHookEx(IntPtr hook);

        [DllImport("user32.dll")]
        public static extern IntPtr CallNextHookEx(IntPtr hook, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool GetCursorPos(out POINT p);

        [DllImport("user32.dll")]
        public static extern bool SetCursorPos(int x, int y);

        [DllImport("hid.dll")]
        public static extern int HidP_GetCaps(IntPtr preparsed, [Out] byte[] caps);

        [DllImport("hid.dll")]
        public static extern int HidP_GetValueCaps(int reportType, [Out] byte[] caps, ref ushort length, IntPtr preparsed);

        [DllImport("hid.dll")]
        public static extern int HidP_GetButtonCaps(int reportType, [Out] byte[] caps, ref ushort length, IntPtr preparsed);

        [DllImport("hid.dll")]
        public static extern int HidP_GetUsageValue(int reportType, ushort usagePage, ushort linkCollection, ushort usage,
            out uint value, IntPtr preparsed, IntPtr report, uint reportLength);

        [DllImport("hid.dll")]
        public static extern int HidP_GetUsages(int reportType, ushort usagePage, ushort linkCollection,
            [Out] ushort[] usageList, ref uint usageLength, IntPtr preparsed, IntPtr report, uint reportLength);
    }
}
