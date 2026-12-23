// Edge Control for Windows - the macOS app's synthesized tick sound (no files), never overlapping. C# 5.
using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace EdgeControl
{
    /// <summary>
    /// Play() only signals a dedicated worker (never blocks, never throws). The worker owns one persistent
    /// waveOut handle and calls waveOutReset before each waveOutWrite so a new tick cuts the previous one.
    /// If waveOut cannot be opened it falls back to PlaySound(SND_MEMORY|SND_ASYNC) (which also replaces any
    /// sound still playing); if that fails too, ticks are silently dropped.
    /// </summary>
    public static class TickSound
    {
        private const int Rate = 44100;


        private static readonly object gate = new object();
        private static Thread worker;
        private static AutoResetEvent signal;
        private static volatile bool stopping;

        /// <summary>Starts the worker (device open + synthesis) ahead of the first tick. Safe to call repeatedly.</summary>
        public static void Prewarm() { EnsureStarted(); }

        public static void Play()
        {
            try
            {
                AutoResetEvent s = signal;
                if (s == null) { EnsureStarted(); s = signal; }
                if (s != null) s.Set();
            }
            catch (Exception) { }
        }

        public static void Dispose()
        {
            Thread t; AutoResetEvent s;
            lock (gate)
            {
                t = worker; s = signal;
                worker = null; signal = null;
                stopping = true;
            }
            try
            {
                if (s != null) s.Set();
                if (t != null && t != Thread.CurrentThread) t.Join(1000);
            }
            catch (Exception) { }
        }

        private static void EnsureStarted()
        {
            try
            {
                lock (gate)
                {
                    if (worker != null) return;
                    stopping = false;
                    AutoResetEvent s = new AutoResetEvent(false);
                    Thread t = new Thread(delegate() { Run(s); });
                    t.IsBackground = true;
                    t.Name = "EdgeControl.Tick";
                    t.Priority = ThreadPriority.AboveNormal;
                    signal = s;
                    worker = t;
                    t.Start();
                }
            }
            catch (Exception) { }
        }

        private static void Run(AutoResetEvent s)
        {
            IntPtr[] pcm = null;      // unmanaged copies (raw samples)
            int[] pcmBytes = null;
            IntPtr[] wavs = null;     // unmanaged RIFF/WAVE files for the PlaySound fallback
            WaveOutPlayer wo = null;
            try
            {
                short[][] v = Synthesize();
                pcm = new IntPtr[v.Length];
                pcmBytes = new int[v.Length];
                for (int i = 0; i < v.Length; i++)
                {
                    pcmBytes[i] = v[i].Length * 2;
                    pcm[i] = Marshal.AllocHGlobal(pcmBytes[i]);
                    Marshal.Copy(v[i], 0, pcm[i], v[i].Length);
                }
                wo = WaveOutPlayer.TryCreate(pcm, pcmBytes);
                if (wo == null)
                {
                    wavs = new IntPtr[v.Length];
                    for (int i = 0; i < v.Length; i++)
                    {
                        byte[] file = BuildWav(v[i]);
                        wavs[i] = Marshal.AllocHGlobal(file.Length);
                        Marshal.Copy(file, 0, wavs[i], file.Length);
                    }
                }

                uint rng = 0x9E3779B9u ^ (uint)Environment.TickCount;
                int last = -1;
                while (true)
                {
                    s.WaitOne();
                    if (stopping) break;
                    // Pseudo-random order, never the same variant twice in a row.
                    rng ^= rng << 13; rng ^= rng >> 17; rng ^= rng << 5;
                    int idx = (int)(rng % (uint)v.Length);
                    if (idx == last) idx = (idx + 1) % v.Length;
                    last = idx;
                    try
                    {
                        if (wo != null) wo.Play(idx);
                        else if (wavs != null) TickNative.PlaySound(wavs[idx], IntPtr.Zero,
                            TickNative.SND_MEMORY | TickNative.SND_ASYNC | TickNative.SND_NODEFAULT);
                    }
                    catch (Exception) { }
                }
            }
            catch (Exception) { }
            finally
            {
                try { if (wo != null) wo.Dispose(); } catch (Exception) { }
                try { if (wo == null && wavs != null) TickNative.PlaySound(IntPtr.Zero, IntPtr.Zero, 0); } catch (Exception) { }
                if (pcm != null) foreach (IntPtr p in pcm) if (p != IntPtr.Zero) Marshal.FreeHGlobal(p);
                if (wavs != null) foreach (IntPtr p in wavs) if (p != IntPtr.Zero) Marshal.FreeHGlobal(p);
            }
        }

        // ------------------------------------------------------------------ waveOut

        private sealed class WaveOutPlayer : IDisposable
        {
            private IntPtr handle;
            private IntPtr[] headers;
            private readonly int hdrSize = Marshal.SizeOf(typeof(TickNative.WAVEHDR));
            private int prepared;

            public static WaveOutPlayer TryCreate(IntPtr[] data, int[] bytes)
            {
                WaveOutPlayer p = new WaveOutPlayer();
                try
                {
                    if (p.Open(data, bytes)) return p;
                }
                catch (Exception) { }
                p.Dispose();
                return null;
            }

            private bool Open(IntPtr[] data, int[] bytes)
            {
                TickNative.WAVEFORMATEX fmt = new TickNative.WAVEFORMATEX();
                fmt.wFormatTag = 1; fmt.nChannels = 1; fmt.nSamplesPerSec = Rate;
                fmt.wBitsPerSample = 16; fmt.nBlockAlign = 2; fmt.nAvgBytesPerSec = Rate * 2; fmt.cbSize = 0;
                if (TickNative.waveOutOpen(out handle, TickNative.WAVE_MAPPER, ref fmt, IntPtr.Zero, IntPtr.Zero, 0) != 0
                    || handle == IntPtr.Zero)
                {
                    handle = IntPtr.Zero;
                    return false;
                }
                headers = new IntPtr[data.Length];
                for (int i = 0; i < data.Length; i++)
                {
                    TickNative.WAVEHDR h = new TickNative.WAVEHDR();
                    h.lpData = data[i];
                    h.dwBufferLength = (uint)bytes[i];
                    headers[i] = Marshal.AllocHGlobal(hdrSize);
                    Marshal.StructureToPtr(h, headers[i], false);
                    if (TickNative.waveOutPrepareHeader(handle, headers[i], hdrSize) != 0) return false;
                    prepared++;
                }
                return true;
            }

            public void Play(int idx)
            {
                if (handle == IntPtr.Zero) return;
                TickNative.waveOutReset(handle);                       // cut whatever is still sounding
                TickNative.waveOutWrite(handle, headers[idx], hdrSize);
            }

            public void Dispose()
            {
                try
                {
                    if (handle != IntPtr.Zero) TickNative.waveOutReset(handle);
                    if (headers != null)
                    {
                        for (int i = 0; i < headers.Length; i++)
                        {
                            if (headers[i] == IntPtr.Zero) continue;
                            if (i < prepared && handle != IntPtr.Zero) TickNative.waveOutUnprepareHeader(handle, headers[i], hdrSize);
                            Marshal.FreeHGlobal(headers[i]);
                            headers[i] = IntPtr.Zero;
                        }
                    }
                    if (handle != IntPtr.Zero) TickNative.waveOutClose(handle);
                }
                catch (Exception) { }
                handle = IntPtr.Zero;
            }
        }

        // ------------------------------------------------------------------ synthesis

        /// <summary>
        /// The macOS app's tick, sample for sample (mac/Sources/System/SystemController.swift, generateTickWAV):
        /// a 6 ms (264 samples @ 44.1 kHz) percussive click, 1650 Hz * 0.65 + 3100 Hz * 0.35 with an
        /// exp(-950 t) envelope at amplitude 18000. The Mac plays it through NSSound at volume 0.24 (its
        /// default "strong" setting), so that gain is baked in here.
        /// </summary>
        internal static short[][] Synthesize()
        {
            const int sampleCount = 264;
            const double macVolume = 0.24;
            short[] pcm = new short[sampleCount];
            for (int i = 0; i < sampleCount; i++)
            {
                double t = (double)i / Rate;
                double env = Math.Exp(-t * 950.0);
                double wave = Math.Sin(2.0 * Math.PI * 1650.0 * t) * 0.65 + Math.Sin(2.0 * Math.PI * 3100.0 * t) * 0.35;
                double s = Math.Max(-1.0, Math.Min(1.0, wave * env)) * 18000.0 * macVolume;
                pcm[i] = (short)s;
            }
            return new short[][] { pcm };
        }

        internal static byte[] BuildWav(short[] pcm)
        {
            int dataLen = pcm.Length * 2;
            byte[] b = new byte[44 + dataLen];
            Action<int, string> tag = delegate(int off, string s) { for (int i = 0; i < 4; i++) b[off + i] = (byte)s[i]; };
            Action<int, int> i32 = delegate(int off, int v) { BitConverter.GetBytes(v).CopyTo(b, off); };
            Action<int, short> i16 = delegate(int off, short v) { BitConverter.GetBytes(v).CopyTo(b, off); };
            tag(0, "RIFF"); i32(4, 36 + dataLen); tag(8, "WAVE");
            tag(12, "fmt "); i32(16, 16); i16(20, 1); i16(22, 1); i32(24, Rate); i32(28, Rate * 2); i16(32, 2); i16(34, 16);
            tag(36, "data"); i32(40, dataLen);
            Buffer.BlockCopy(pcm, 0, b, 44, dataLen);
            return b;
        }
    }

    internal static class TickNative
    {
        public const uint WAVE_MAPPER = 0xFFFFFFFF;
        public const uint SND_ASYNC = 0x0001;
        public const uint SND_NODEFAULT = 0x0002;
        public const uint SND_MEMORY = 0x0004;

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        public struct WAVEFORMATEX
        {
            public ushort wFormatTag;
            public ushort nChannels;
            public int nSamplesPerSec;
            public int nAvgBytesPerSec;
            public ushort nBlockAlign;
            public ushort wBitsPerSample;
            public ushort cbSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct WAVEHDR
        {
            public IntPtr lpData;
            public uint dwBufferLength;
            public uint dwBytesRecorded;
            public IntPtr dwUser;
            public uint dwFlags;
            public uint dwLoops;
            public IntPtr lpNext;
            public IntPtr reserved;
        }

        [DllImport("winmm.dll")]
        public static extern int waveOutOpen(out IntPtr hwo, uint deviceId, ref WAVEFORMATEX fmt, IntPtr callback, IntPtr instance, uint flags);
        [DllImport("winmm.dll")]
        public static extern int waveOutPrepareHeader(IntPtr hwo, IntPtr hdr, int size);
        [DllImport("winmm.dll")]
        public static extern int waveOutUnprepareHeader(IntPtr hwo, IntPtr hdr, int size);
        [DllImport("winmm.dll")]
        public static extern int waveOutWrite(IntPtr hwo, IntPtr hdr, int size);
        [DllImport("winmm.dll")]
        public static extern int waveOutReset(IntPtr hwo);
        [DllImport("winmm.dll")]
        public static extern int waveOutClose(IntPtr hwo);
        [DllImport("winmm.dll")]
        public static extern bool PlaySound(IntPtr sound, IntPtr hmod, uint flags);
    }
}
