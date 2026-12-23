// Edge Control for Windows - Core Audio master volume/mute via hand-written COM interop. C# 5.
// All members must be used from ONE COM-initialised (MTA) thread; SystemActions owns that thread.
using System;
using System.Runtime.InteropServices;

namespace EdgeControl
{
    // ---- COM interfaces (vtable order verified against mmdeviceapi.h / endpointvolume.h) ----

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, [MarshalAs(UnmanagedType.IUnknown)] out object devices); // slot 3
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);                                    // slot 4
        // GetDevice, RegisterEndpointNotificationCallback, UnregisterEndpointNotificationCallback are not needed.
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface); // slot 3
        [PreserveSig] int OpenPropertyStore(int stgmAccess, out IPropertyStore properties);                                                  // slot 4
        // GetId, GetState not needed.
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);                                   // slot 3
        [PreserveSig] int GetAt(uint index, out AudioNative.PROPERTYKEY key);         // slot 4
        [PreserveSig] int GetValue(ref AudioNative.PROPERTYKEY key, out AudioNative.PROPVARIANT value); // slot 5
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioEndpointVolume
    {
        [PreserveSig] int _RegisterControlChangeNotify(IntPtr notify);                // slot 3
        [PreserveSig] int _UnregisterControlChangeNotify(IntPtr notify);              // slot 4
        [PreserveSig] int _GetChannelCount(out uint count);                           // slot 5
        [PreserveSig] int _SetMasterVolumeLevel(float levelDb, ref Guid context);     // slot 6
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid context);  // slot 7
        [PreserveSig] int _GetMasterVolumeLevel(out float levelDb);                   // slot 8
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);                // slot 9
        [PreserveSig] int _SetChannelVolumeLevel(uint channel, float levelDb, ref Guid context);        // slot 10
        [PreserveSig] int _SetChannelVolumeLevelScalar(uint channel, float level, ref Guid context);    // slot 11
        [PreserveSig] int _GetChannelVolumeLevel(uint channel, out float levelDb);    // slot 12
        [PreserveSig] int _GetChannelVolumeLevelScalar(uint channel, out float level);// slot 13
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);          // slot 14
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);     // slot 15
    }

    internal static class AudioNative
    {
        public static readonly Guid CLSID_MMDeviceEnumerator = new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E");
        public static readonly Guid IID_IAudioEndpointVolume = new Guid("5CDF2C82-841E-4546-9722-0CF74078229A");
        public static readonly Guid FriendlyNameFmtId = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0");

        public const int eRender = 0;
        public const int eMultimedia = 1;
        public const int CLSCTX_ALL = 23;
        public const ushort VT_LPWSTR = 31;

        [StructLayout(LayoutKind.Sequential)]
        public struct PROPERTYKEY
        {
            public Guid fmtid;
            public uint pid;
        }

        // 16 bytes on x86, 24 on x64 - same as the native PROPVARIANT.
        [StructLayout(LayoutKind.Sequential)]
        public struct PROPVARIANT
        {
            public ushort vt;
            public ushort r1, r2, r3;
            public IntPtr p;
            public IntPtr p2;
        }

        [DllImport("ole32.dll")]
        public static extern int PropVariantClear(ref PROPVARIANT pv);
    }

    /// <summary>
    /// Default-render-endpoint volume. Caches the endpoint for up to 2 s (the default device may change).
    /// Never throws; every method returns false when no audio device / the call fails.
    /// </summary>
    internal sealed class AudioEndpoint : IDisposable
    {
        private const double CacheSeconds = 2.0;
        private const double RetrySeconds = 1.0;

        private IMMDeviceEnumerator enumerator;
        private IAudioEndpointVolume volume;
        private string name;
        private double acquiredAt = -100;
        private double failedAt = -100;
        private Guid context = Guid.Empty;

        public string DeviceName { get { return name; } }

        private static void Release(object o)
        {
            if (o == null) return;
            try { while (Marshal.ReleaseComObject(o) > 0) { } } catch (Exception) { }
        }

        private void DropEndpoint()
        {
            Release(volume);
            volume = null;
        }

        private bool Acquire()
        {
            double now = Clock.Now;
            if (volume != null && now - acquiredAt < CacheSeconds) return true;
            if (volume == null && now - failedAt < RetrySeconds) return false;
            DropEndpoint();
            IMMDevice dev = null;
            try
            {
                if (enumerator == null)
                {
                    Type t = Type.GetTypeFromCLSID(AudioNative.CLSID_MMDeviceEnumerator);
                    enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(t);
                }
                int hr = enumerator.GetDefaultAudioEndpoint(AudioNative.eRender, AudioNative.eMultimedia, out dev);
                if (hr != 0 || dev == null) throw new COMException("no default endpoint", hr);

                Guid iid = AudioNative.IID_IAudioEndpointVolume;
                object o;
                hr = dev.Activate(ref iid, AudioNative.CLSCTX_ALL, IntPtr.Zero, out o);
                if (hr != 0 || o == null) throw new COMException("activate failed", hr);
                volume = (IAudioEndpointVolume)o;
                name = ReadFriendlyName(dev);
                acquiredAt = now;
                return true;
            }
            catch (Exception)
            {
                DropEndpoint();
                // The enumerator itself may be stale (audio service restart); recreate on the next attempt.
                Release(enumerator);
                enumerator = null;
                failedAt = now;
                return false;
            }
            finally { Release(dev); }
        }

        private static string ReadFriendlyName(IMMDevice dev)
        {
            IPropertyStore store = null;
            try
            {
                if (dev.OpenPropertyStore(0 /* STGM_READ */, out store) != 0 || store == null) return null;
                AudioNative.PROPERTYKEY key = new AudioNative.PROPERTYKEY();
                key.fmtid = AudioNative.FriendlyNameFmtId;
                key.pid = 14;
                AudioNative.PROPVARIANT pv;
                if (store.GetValue(ref key, out pv) != 0) return null;
                string s = null;
                if (pv.vt == AudioNative.VT_LPWSTR && pv.p != IntPtr.Zero) s = Marshal.PtrToStringUni(pv.p);
                AudioNative.PropVariantClear(ref pv);
                return string.IsNullOrEmpty(s) ? null : s;
            }
            catch (Exception) { return null; }
            finally { Release(store); }
        }

        /// <summary>Reads level (0..1), mute and the device's friendly name.</summary>
        public bool GetState(out float level, out bool muted, out string deviceName)
        {
            level = 0; muted = false; deviceName = null;
            if (!Acquire()) return false;
            try
            {
                float l;
                bool m;
                if (volume.GetMasterVolumeLevelScalar(out l) != 0) throw new COMException("get volume");
                if (volume.GetMute(out m) != 0) throw new COMException("get mute");
                level = l < 0 ? 0 : (l > 1 ? 1 : l);
                muted = m;
                deviceName = name;
                return true;
            }
            catch (Exception) { Invalidate(); return false; }
        }

        public bool SetVolume(float level)
        {
            if (!Acquire()) return false;
            try
            {
                if (level < 0) level = 0;
                if (level > 1) level = 1;
                if (volume.SetMasterVolumeLevelScalar(level, ref context) != 0) throw new COMException("set volume");
                return true;
            }
            catch (Exception) { Invalidate(); return false; }
        }

        public bool SetMute(bool mute)
        {
            if (!Acquire()) return false;
            try
            {
                if (volume.SetMute(mute, ref context) != 0) throw new COMException("set mute");
                return true;
            }
            catch (Exception) { Invalidate(); return false; }
        }

        private void Invalidate()
        {
            DropEndpoint();
            acquiredAt = -100;
            failedAt = Clock.Now;
        }

        /// <summary>Volume stepping on a 1/16 (or 1/32) grid; returns the new level.</summary>
        public static float StepLevel(float level, bool up, bool fine)
        {
            double step = fine ? 1.0 / 32.0 : 1.0 / 16.0;
            double units = level / step;
            // Snap to the step grid, but treat a level within a quarter step of a grid line as ON that line.
            // Devices report back slightly-off values (56.25% -> 56%, 0.5625 -> 0.5619); with a tiny tolerance
            // the next step up landed on the same grid line again and the level got stuck after one step.
            double target = up ? Math.Floor(units + 0.25) + 1 : Math.Ceiling(units - 0.25) - 1;
            double v = target * step;
            if (v < 0) v = 0;
            if (v > 1) v = 1;
            return (float)v;
        }

        public void Dispose()
        {
            DropEndpoint();
            Release(enumerator);
            enumerator = null;
        }
    }
}
