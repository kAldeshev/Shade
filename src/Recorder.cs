using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace Shade
{
    /// <summary>
    /// Minimal Media Foundation interop. Only the vtable slots we call are named;
    /// the rest are placeholders so the slot order stays right.
    /// </summary>
    static class MF
    {
        [ComImport, Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IMFAttributes
        {
            void _0(); void _1(); void _2(); void _3(); void _4(); void _5(); void _6(); void _7(); void _8(); void _9();
            void _10(); void _11(); void _12(); void _13(); void _14(); void _15(); void _16(); void _17();
            void SetUINT32([In, MarshalAs(UnmanagedType.LPStruct)] Guid key, int v);
            void SetUINT64([In, MarshalAs(UnmanagedType.LPStruct)] Guid key, long v);
            void _20();
            void SetGUID([In, MarshalAs(UnmanagedType.LPStruct)] Guid key, [In, MarshalAs(UnmanagedType.LPStruct)] Guid v);
        }

        [ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IMFMediaType
        {
            void _0(); void _1(); void _2(); void _3(); void _4(); void _5(); void _6(); void _7(); void _8(); void _9();
            void _10(); void _11(); void _12(); void _13(); void _14(); void _15(); void _16(); void _17();
            void SetUINT32([In, MarshalAs(UnmanagedType.LPStruct)] Guid key, int v);
            void SetUINT64([In, MarshalAs(UnmanagedType.LPStruct)] Guid key, long v);
            void _20();
            void SetGUID([In, MarshalAs(UnmanagedType.LPStruct)] Guid key, [In, MarshalAs(UnmanagedType.LPStruct)] Guid v);
        }

        [ComImport, Guid("045FA593-8799-42b8-BC8D-8968C6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IMFMediaBuffer
        {
            void Lock(out IntPtr p, out int max, out int cur);
            void Unlock();
            void GetCurrentLength(out int n);
            void SetCurrentLength(int n);
            void GetMaxLength(out int n);
        }

        [ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IMFSample
        {
            void _0(); void _1(); void _2(); void _3(); void _4(); void _5(); void _6(); void _7(); void _8(); void _9();
            void _10(); void _11(); void _12(); void _13(); void _14(); void _15(); void _16(); void _17(); void _18(); void _19();
            void _20(); void _21(); void _22(); void _23(); void _24(); void _25(); void _26(); void _27(); void _28(); void _29();
            void GetSampleFlags(out int f);
            void SetSampleFlags(int f);
            void GetSampleTime(out long t);
            void SetSampleTime(long t);
            void GetSampleDuration(out long d);
            void SetSampleDuration(long d);
            void GetBufferCount(out int n);
            void GetBufferByIndex(int i, out IMFMediaBuffer b);
            void ConvertToContiguousBuffer(out IMFMediaBuffer b);
            void AddBuffer(IMFMediaBuffer b);
        }

        [ComImport, Guid("3137f1cd-fe5e-4805-a5d8-fb477448cb3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IMFSinkWriter
        {
            void AddStream(IMFMediaType t, out int index);
            void SetInputMediaType(int index, IMFMediaType t, IMFAttributes encoding);
            void BeginWriting();
            void WriteSample(int index, IMFSample s);
            void SendStreamTick(int index, long time);
            void PlaceMarker(int index, IntPtr ctx);
            void NotifyEndOfSegment(int index);
            void Flush(int index);
            void DoFinalize();
        }

        [DllImport("mfplat.dll")] public static extern int MFStartup(int version, int flags);
        [DllImport("mfplat.dll")] public static extern int MFShutdown();
        [DllImport("mfplat.dll")] public static extern int MFCreateMediaType(out IMFMediaType t);
        [DllImport("mfplat.dll")] public static extern int MFCreateAttributes(out IMFAttributes a, int size);
        [DllImport("mfplat.dll")] public static extern int MFCreateSample(out IMFSample s);
        [DllImport("mfplat.dll")] public static extern int MFCreateMemoryBuffer(int size, out IMFMediaBuffer b);
        [DllImport("mfreadwrite.dll")]
        public static extern int MFCreateSinkWriterFromURL([MarshalAs(UnmanagedType.LPWStr)] string url, IntPtr byteStream, IMFAttributes attr, out IMFSinkWriter w);

        public static readonly Guid MT_MAJOR_TYPE = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
        public static readonly Guid MT_SUBTYPE = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
        public static readonly Guid MT_AVG_BITRATE = new Guid("20332624-fb0d-4d9e-bd0d-cbf6786c102e");
        public static readonly Guid MT_INTERLACE_MODE = new Guid("e2724bb8-e676-4806-b4b2-a8d6efb44ccd");
        public static readonly Guid MT_FRAME_SIZE = new Guid("1652c33d-d6b2-4012-b834-72030849a37d");
        public static readonly Guid MT_FRAME_RATE = new Guid("c459a2e8-3d2c-4e44-b132-fee5156c7bb0");
        public static readonly Guid MT_PIXEL_ASPECT_RATIO = new Guid("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6");
        public static readonly Guid MT_DEFAULT_STRIDE = new Guid("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
        public static readonly Guid MT_MPEG2_PROFILE = new Guid("ad76a80b-2d5c-4e0b-b375-64e520137036");
        public static readonly Guid MT_AUDIO_BITS_PER_SAMPLE = new Guid("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");
        public static readonly Guid MT_AUDIO_SAMPLES_PER_SECOND = new Guid("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
        public static readonly Guid MT_AUDIO_NUM_CHANNELS = new Guid("37e48bf5-645e-4c5b-89de-ada9e29b696a");
        public static readonly Guid MT_AUDIO_AVG_BYTES_PER_SECOND = new Guid("1aab75c8-cfef-451c-ab95-ac034b8e1731");
        public static readonly Guid MT_AUDIO_BLOCK_ALIGNMENT = new Guid("322de230-9eeb-43bd-ab7a-ff412251541d");
        public static readonly Guid READWRITE_ENABLE_HARDWARE_TRANSFORMS = new Guid("a634a91c-822b-41b9-a494-4de4643612b0");

        public static readonly Guid Video = new Guid("73646976-0000-0010-8000-00AA00389B71");
        public static readonly Guid Audio = new Guid("73647561-0000-0010-8000-00AA00389B71");
        public static readonly Guid H264 = new Guid("34363248-0000-0010-8000-00AA00389B71");
        public static readonly Guid RGB32 = new Guid("00000016-0000-0010-8000-00AA00389B71");
        public static readonly Guid AAC = new Guid("00001610-0000-0010-8000-00AA00389B71");
        public static readonly Guid PCM = new Guid("00000001-0000-0010-8000-00AA00389B71");

        public static void Check(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }
        public static void Release(object o) { try { if (o != null) Marshal.ReleaseComObject(o); } catch { } }
    }

    /// <summary>WASAPI shared-mode capture (microphone, or loopback of the speakers).</summary>
    sealed class AudioCap : IDisposable
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumeratorCo { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            void EnumAudioEndpoints(int flow, int mask, out IntPtr devices);
            void GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            void Activate([In, MarshalAs(UnmanagedType.LPStruct)] Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        }

        [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioClient
        {
            void Initialize(int share, int flags, long bufferDuration, long periodicity, IntPtr format, IntPtr session);
            void GetBufferSize(out int frames);
            void GetStreamLatency(out long latency);
            void GetCurrentPadding(out int frames);
            [PreserveSig] int IsFormatSupported(int share, IntPtr format, out IntPtr closest);
            void GetMixFormat(out IntPtr format);
            void GetDevicePeriod(out long def, out long min);
            void Start();
            void Stop();
            void Reset();
            void SetEventHandle(IntPtr h);
            void GetService([In, MarshalAs(UnmanagedType.LPStruct)] Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        }

        [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioCaptureClient
        {
            [PreserveSig] int GetBuffer(out IntPtr data, out int frames, out int flags, out long devPos, out long qpc);
            [PreserveSig] int ReleaseBuffer(int frames);
            [PreserveSig] int GetNextPacketSize(out int frames);
        }

        static readonly Guid IID_IAudioClient = new Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");
        static readonly Guid IID_IAudioCaptureClient = new Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317");
        static readonly Guid FloatSub = new Guid("00000003-0000-0010-8000-00aa00389b71");

        IMMDeviceEnumerator _en;
        IMMDevice _dev;
        IAudioClient _client;
        IAudioCaptureClient _cap;
        public readonly bool Loopback;
        public int Channels, Rate, Bits;
        public bool Float;
        bool _started;

        AudioCap(bool loopback) { Loopback = loopback; }

        /// <summary>Opens the default speakers (loopback) or microphone. Returns null if unavailable.</summary>
        public static AudioCap Open(bool loopback)
        {
            var a = new AudioCap(loopback);
            try
            {
                a._en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCo();
                a._en.GetDefaultAudioEndpoint(loopback ? 0 : 1, loopback ? 0 : 1, out a._dev); // eRender/eConsole or eCapture/eMultimedia
                a._dev.Activate(IID_IAudioClient, 23, IntPtr.Zero, out object o);
                a._client = (IAudioClient)o;
                a._client.GetMixFormat(out IntPtr f);
                try
                {
                    int tag = Marshal.ReadInt16(f, 0) & 0xFFFF;
                    a.Channels = Marshal.ReadInt16(f, 2);
                    a.Rate = Marshal.ReadInt32(f, 4);
                    a.Bits = Marshal.ReadInt16(f, 14);
                    a.Float = tag == 3;
                    if (tag == 0xFFFE)
                    {
                        var sub = (Guid)Marshal.PtrToStructure(f + 24, typeof(Guid));
                        a.Float = sub == FloatSub;
                    }
                    a._client.Initialize(0, loopback ? 0x00020000 : 0, 10000000, 0, f, IntPtr.Zero);
                }
                finally { Marshal.FreeCoTaskMem(f); }
                a._client.GetService(IID_IAudioCaptureClient, out object c);
                a._cap = (IAudioCaptureClient)c;
                if (a.Channels < 1 || a.Rate < 8000 || (a.Bits != 16 && a.Bits != 24 && a.Bits != 32)) throw new NotSupportedException();
                return a;
            }
            catch { a.Dispose(); return null; }
        }

        public void Start() { _client.Start(); _started = true; }

        /// <summary>Drains everything the device has buffered into the converter.</summary>
        /// <returns>False once the device is gone (unplugged, switched off, the audio service stopped).</returns>
        public unsafe bool Read(Resampler r)
        {
            while (true)
            {
                int hr = _cap.GetNextPacketSize(out int n);
                if (hr < 0) return !Gone(hr);
                if (n <= 0) return true;
                hr = _cap.GetBuffer(out IntPtr data, out int frames, out int flags, out _, out _);
                if (hr < 0) return !Gone(hr);
                bool silent = (flags & 2) != 0;
                int ch = Channels;
                byte* p = (byte*)data;
                int step = ch * Bits / 8;
                for (int i = 0; i < frames; i++)
                {
                    float l, rr;
                    if (silent) l = rr = 0;
                    else
                    {
                        byte* fp = p + i * step;
                        l = Sample(fp);
                        rr = ch > 1 ? Sample(fp + Bits / 8) : l;
                    }
                    r.Push(l, rr);
                }
                _cap.ReleaseBuffer(frames);
            }
        }

        // AUDCLNT_E_DEVICE_INVALIDATED, _SERVICE_NOT_RUNNING, _RESOURCES_INVALIDATED; other errors pass by themselves
        static bool Gone(int hr) => hr == unchecked((int)0x88890004) || hr == unchecked((int)0x88890010) || hr == unchecked((int)0x88890026);

        unsafe float Sample(byte* p)
        {
            if (Float && Bits == 32) return *(float*)p;
            switch (Bits)
            {
                case 16: return *(short*)p / 32768f;
                case 24: return ((p[0] << 8) | (p[1] << 16) | (p[2] << 24)) / 2147483648f;
                default: return *(int*)p / 2147483648f;
            }
        }

        public void Dispose()
        {
            try { if (_started) _client.Stop(); } catch { }
            MF.Release(_cap); MF.Release(_client); MF.Release(_dev); MF.Release(_en);
            _cap = null; _client = null; _dev = null; _en = null;
        }
    }

    /// <summary>Any rate / channel count → 48 kHz stereo 16-bit, by linear interpolation.</summary>
    sealed class Resampler
    {
        public const int Out = 48000;
        readonly double _step;
        double _t;
        float _pl, _pr;
        bool _primed;
        public short[] Data = new short[48000 * 2];
        public int Frames;

        public Resampler(int rate) { _step = rate / (double)Out; }

        public void Push(float l, float r)
        {
            if (!_primed) { _pl = l; _pr = r; _primed = true; return; }
            while (_t <= 1)
            {
                Emit(_pl + (l - _pl) * (float)_t, _pr + (r - _pr) * (float)_t);
                _t += _step;
            }
            _t -= 1;
            _pl = l; _pr = r;
        }

        void Emit(float l, float r)
        {
            if ((Frames + 1) * 2 > Data.Length) Array.Resize(ref Data, Data.Length * 2);
            Data[Frames * 2] = Clip(l);
            Data[Frames * 2 + 1] = Clip(r);
            Frames++;
        }

        static short Clip(float v)
        {
            int s = (int)(v * 32767f);
            return (short)(s > 32767 ? 32767 : s < -32768 ? -32768 : s);
        }
    }

    /// <summary>
    /// Records a screen rectangle to MP4: H.264 video plus up to two separate AAC
    /// tracks (system sound, microphone). Everything runs on background threads.
    /// </summary>
    sealed class Recorder
    {
        public readonly Rectangle Area;
        public readonly string Path;
        public readonly bool WantSys, WantMic;
        public bool HasSys { get; private set; }
        public bool HasMic { get; private set; }
        public Exception Error { get; private set; }
        public TimeSpan Duration { get; private set; }
        public Bitmap Thumb { get; private set; }
        public event Action<Recorder> Finished;   // raised on a worker thread
        /// <summary>The device failed during the recording; its track goes on with silence.</summary>
        public bool SysLost { get; private set; }
        public bool MicLost { get; private set; }
        public event Action<Recorder> AudioLost;  // raised on a worker thread
        public event Action<Recorder> Started;    // raised on a worker thread

        /// <summary>true — the speakers, false — the microphone; tests put a failing device here.</summary>
        public static Func<bool, AudioCap> OpenAudio = AudioCap.Open;

        const int Fps = 30, MinMs = 500;
        volatile bool _stop;
        readonly object _lock = new object();
        MF.IMFSinkWriter _w;
        readonly long[] _written = new long[4];
        Stopwatch _clock;
        Thread _thread;
        int _w2, _h2;

        public Recorder(Rectangle area, string path, bool sys, bool mic)
        {
            // H.264 wants even dimensions
            Area = new Rectangle(area.X, area.Y, Math.Max(16, area.Width & ~1), Math.Max(16, area.Height & ~1));
            Path = path; WantSys = sys; WantMic = mic;
        }

        public TimeSpan Elapsed => _clock?.Elapsed ?? TimeSpan.Zero;
        public bool Running => _thread != null && !_stop;

        public void Start()
        {
            _thread = new Thread(Run) { IsBackground = true, Name = "Shade.Recorder" };
            _thread.SetApartmentState(ApartmentState.MTA);
            _thread.Start();
        }

        public void Stop() => _stop = true;

        public void Wait(int ms) { try { _thread?.Join(ms); } catch { } }

        void Run()
        {
            AudioCap sys = null, mic = null;
            var audioThreads = new List<Thread>();
            bool mfUp = false, hiRes = false;
            IntPtr scr = IntPtr.Zero, mem = IntPtr.Zero, dib = IntPtr.Zero, old = IntPtr.Zero;
            try
            {
                MF.Check(MF.MFStartup(0x20070, 1));
                mfUp = true;
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path));

                if (WantSys) sys = OpenAudio(true);
                if (WantMic) mic = OpenAudio(false);
                HasSys = sys != null; HasMic = mic != null;

                MF.Check(MF.MFCreateAttributes(out var attr, 2));
                // Windows' software encoder on purpose: hardware ones may stall for 4-9 seconds on their first frames
                // (seen on Intel Iris Xe), and the start of every recording was lost. It also takes less CPU here.
                attr.SetUINT32(MF.READWRITE_ENABLE_HARDWARE_TRANSFORMS, 0);
                MF.Check(MF.MFCreateSinkWriterFromURL(Path, IntPtr.Zero, attr, out _w));
                MF.Release(attr);

                int w = Area.Width, h = Area.Height;
                _w2 = w; _h2 = h;
                long size = ((long)w << 32) | (uint)h, rate = ((long)Fps << 32) | 1u, par = (1L << 32) | 1u;
                int bitrate = (int)Math.Max(1500000, Math.Min(16000000, (long)w * h * Fps / 10));

                MF.Check(MF.MFCreateMediaType(out var vOut));
                vOut.SetGUID(MF.MT_MAJOR_TYPE, MF.Video);
                vOut.SetGUID(MF.MT_SUBTYPE, MF.H264);
                vOut.SetUINT32(MF.MT_AVG_BITRATE, bitrate);
                vOut.SetUINT32(MF.MT_INTERLACE_MODE, 2);
                vOut.SetUINT64(MF.MT_FRAME_SIZE, size);
                vOut.SetUINT64(MF.MT_FRAME_RATE, rate);
                vOut.SetUINT64(MF.MT_PIXEL_ASPECT_RATIO, par);
                vOut.SetUINT32(MF.MT_MPEG2_PROFILE, 77); // Main
                _w.AddStream(vOut, out int vs);
                MF.Release(vOut);

                MF.Check(MF.MFCreateMediaType(out var vIn));
                vIn.SetGUID(MF.MT_MAJOR_TYPE, MF.Video);
                vIn.SetGUID(MF.MT_SUBTYPE, MF.RGB32);
                vIn.SetUINT32(MF.MT_INTERLACE_MODE, 2);
                vIn.SetUINT64(MF.MT_FRAME_SIZE, size);
                vIn.SetUINT64(MF.MT_FRAME_RATE, rate);
                vIn.SetUINT64(MF.MT_PIXEL_ASPECT_RATIO, par);
                vIn.SetUINT32(MF.MT_DEFAULT_STRIDE, w * 4);
                _w.SetInputMediaType(vs, vIn, null);
                MF.Release(vIn);

                int ss = sys != null ? AddAudio() : -1;
                int ms = mic != null ? AddAudio() : -1;

                _w.BeginWriting();

                // capture surface
                scr = Native.GetDC(IntPtr.Zero);
                var bi = new Native.BITMAPINFOHEADER { biSize = 40, biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
                dib = Native.CreateDIBSection(scr, ref bi, 0, out IntPtr bits, IntPtr.Zero, 0);
                mem = Native.CreateCompatibleDC(scr);
                old = Native.SelectObject(mem, dib);
                int bytes = w * h * 4;

                Native.timeBeginPeriod(1); hiRes = true;
                _clock = Stopwatch.StartNew();
                if (sys != null) audioThreads.Add(StartAudio(sys, ss));
                if (mic != null) audioThreads.Add(StartAudio(mic, ms));
                Started?.Invoke(this);

                const long frameT = 10000000L / Fps;
                long frame = 0, lastT = -1;
                while (!_stop || _clock.ElapsedMilliseconds < MinMs) // Stop pressed while starting still gives a clip
                {
                    long t = (long)(_clock.Elapsed.TotalMilliseconds * 10000);
                    if (t <= lastT) t = lastT + 1;
                    Native.BitBlt(mem, 0, 0, w, h, scr, Area.X, Area.Y, 0x00CC0020);
                    DrawCursor(mem);
                    Native.GdiFlush();
                    if (Thumb == null) MakeThumb(bits, w, h);
                    WriteVideo(vs, bits, bytes, t, frameT);
                    lastT = t;

                    frame++;
                    long now = (long)(_clock.Elapsed.TotalMilliseconds * 10000);
                    if (now > frame * frameT + frameT) frame = now / frameT + 1; // fell behind: drop frames, keep real time
                    long wait = (frame * frameT - now) / 10000;
                    if (wait > 0) Thread.Sleep((int)wait);
                }

                Duration = _clock.Elapsed;
                foreach (var th in audioThreads) th.Join(3000);
                lock (_lock) _w.DoFinalize();
            }
            catch (Exception e) { Error = e; _stop = true; }
            finally
            {
                _stop = true;
                foreach (var th in audioThreads) try { th.Join(1000); } catch { }
                sys?.Dispose(); mic?.Dispose();
                MF.Release(_w); _w = null;
                if (mem != IntPtr.Zero) { Native.SelectObject(mem, old); Native.DeleteDC(mem); }
                if (dib != IntPtr.Zero) Native.DeleteObject(dib);
                if (scr != IntPtr.Zero) Native.ReleaseDC(IntPtr.Zero, scr);
                if (hiRes) Native.timeEndPeriod(1);
                if (mfUp) MF.MFShutdown();
                if (Error != null) try { File.Delete(Path); } catch { }
                Finished?.Invoke(this);
            }
        }

        int AddAudio()
        {
            MF.Check(MF.MFCreateMediaType(out var aOut));
            aOut.SetGUID(MF.MT_MAJOR_TYPE, MF.Audio);
            aOut.SetGUID(MF.MT_SUBTYPE, MF.AAC);
            aOut.SetUINT32(MF.MT_AUDIO_BITS_PER_SAMPLE, 16);
            aOut.SetUINT32(MF.MT_AUDIO_SAMPLES_PER_SECOND, Resampler.Out);
            aOut.SetUINT32(MF.MT_AUDIO_NUM_CHANNELS, 2);
            aOut.SetUINT32(MF.MT_AUDIO_AVG_BYTES_PER_SECOND, 20000); // 160 kbit/s
            _w.AddStream(aOut, out int idx);
            MF.Release(aOut);

            MF.Check(MF.MFCreateMediaType(out var aIn));
            aIn.SetGUID(MF.MT_MAJOR_TYPE, MF.Audio);
            aIn.SetGUID(MF.MT_SUBTYPE, MF.PCM);
            aIn.SetUINT32(MF.MT_AUDIO_BITS_PER_SAMPLE, 16);
            aIn.SetUINT32(MF.MT_AUDIO_SAMPLES_PER_SECOND, Resampler.Out);
            aIn.SetUINT32(MF.MT_AUDIO_NUM_CHANNELS, 2);
            aIn.SetUINT32(MF.MT_AUDIO_BLOCK_ALIGNMENT, 4);
            aIn.SetUINT32(MF.MT_AUDIO_AVG_BYTES_PER_SECOND, Resampler.Out * 4);
            _w.SetInputMediaType(idx, aIn, null);
            MF.Release(aIn);
            return idx;
        }

        Thread StartAudio(AudioCap cap, int stream)
        {
            var th = new Thread(() => AudioLoop(cap, stream)) { IsBackground = true, Name = "Shade.Audio" };
            th.SetApartmentState(ApartmentState.MTA);
            th.Start();
            return th;
        }

        void AudioLoop(AudioCap cap, int stream)
        {
            var r = new Resampler(cap.Rate);
            const int slack = Resampler.Out / 20; // 50 ms
            bool alive = true;
            int fails = 0;
            try { cap.Start(); } catch { alive = false; Lost(cap); }
            while (true)
            {
                bool last = _stop && _clock.ElapsedMilliseconds >= MinMs;
                if (!last) Thread.Sleep(10);
                r.Frames = 0;
                if (alive)
                {
                    try { alive = cap.Read(r); } catch { alive = false; }
                    if (!alive) Lost(cap);
                }
                // A sound failure never costs the video. The track itself has to go on, with silence:
                // the MP4 writer holds the picture back while it waits for a track that stopped.
                try
                {
                    long expected = (long)(_clock.Elapsed.TotalSeconds * Resampler.Out);
                    // keep the track aligned with the video clock: fill gaps (start-up, loopback silence) with silence
                    if (_written[stream] + r.Frames < expected - slack) WriteSilence(stream, expected - r.Frames - _written[stream]);
                    if (r.Frames > 0) WriteAudio(stream, r.Data, r.Frames);
                    fails = 0;
                }
                catch
                {
                    // what wasn't written is filled with silence next time round
                    Lost(cap);
                    if (++fails >= 100)
                    {
                        try { lock (_lock) _w.NotifyEndOfSegment(stream); } catch { }
                        return;
                    }
                }
                if (last) break;
            }
        }

        void Lost(AudioCap cap)
        {
            if (cap.Loopback ? SysLost : MicLost) return;
            if (cap.Loopback) SysLost = true; else MicLost = true;
            AudioLost?.Invoke(this);
        }

        void WriteSilence(int stream, long frames)
        {
            var z = new short[Math.Min(frames, Resampler.Out) * 2];
            while (frames > 0)
            {
                int n = (int)Math.Min(frames, Resampler.Out);
                WriteAudio(stream, z, n);
                frames -= n;
            }
        }

        void WriteAudio(int stream, short[] data, int frames)
        {
            int bytes = frames * 4;
            MF.Check(MF.MFCreateMemoryBuffer(bytes, out var buf));
            MF.IMFSample s = null;
            try
            {
                buf.Lock(out IntPtr p, out _, out _);
                Marshal.Copy(data, 0, p, frames * 2);
                buf.Unlock();
                buf.SetCurrentLength(bytes);
                MF.Check(MF.MFCreateSample(out s));
                s.AddBuffer(buf);
                s.SetSampleTime(_written[stream] * 10000000L / Resampler.Out);
                s.SetSampleDuration(frames * 10000000L / Resampler.Out);
                lock (_lock) _w.WriteSample(stream, s);
                _written[stream] += frames;
            }
            finally { MF.Release(s); MF.Release(buf); }
        }

        void WriteVideo(int stream, IntPtr bits, int bytes, long time, long dur)
        {
            MF.Check(MF.MFCreateMemoryBuffer(bytes, out var buf));
            MF.IMFSample s = null;
            try
            {
                buf.Lock(out IntPtr p, out _, out _);
                Native.CopyMemory(p, bits, (UIntPtr)(uint)bytes);
                buf.Unlock();
                buf.SetCurrentLength(bytes);
                MF.Check(MF.MFCreateSample(out s));
                s.AddBuffer(buf);
                s.SetSampleTime(time);
                s.SetSampleDuration(dur);
                lock (_lock) _w.WriteSample(stream, s);
            }
            finally { MF.Release(s); MF.Release(buf); }
        }

        IntPtr _lastCursor;
        int _hx, _hy;

        void DrawCursor(IntPtr dc)
        {
            var ci = new Native.CURSORINFO { cbSize = Marshal.SizeOf(typeof(Native.CURSORINFO)) };
            if (!Native.GetCursorInfo(ref ci) || (ci.flags & 1) == 0 || ci.hCursor == IntPtr.Zero) return;
            if (ci.hCursor != _lastCursor)
            {
                _lastCursor = ci.hCursor;
                _hx = _hy = 0;
                if (Native.GetIconInfo(ci.hCursor, out var ii))
                {
                    _hx = ii.xHotspot; _hy = ii.yHotspot;
                    if (ii.hbmMask != IntPtr.Zero) Native.DeleteObject(ii.hbmMask);
                    if (ii.hbmColor != IntPtr.Zero) Native.DeleteObject(ii.hbmColor);
                }
            }
            int x = ci.ptScreenPos.X - _hx - Area.X, y = ci.ptScreenPos.Y - _hy - Area.Y;
            if (x > -64 && y > -64 && x < _w2 && y < _h2)
                Native.DrawIconEx(dc, x, y, ci.hCursor, 0, 0, 0, IntPtr.Zero, 3);
        }

        void MakeThumb(IntPtr bits, int w, int h)
        {
            try
            {
                using (var view = new Bitmap(w, h, w * 4, PixelFormat.Format32bppRgb, bits))
                    Thumb = Gfx.CoverCrop(view, ShotStore.TW, ShotStore.TH);
            }
            catch { }
        }
    }

    /// <summary>Finished recordings in Videos\Shade, newest first, with small cached thumbnails.</summary>
    sealed class VideoStore
    {
        public sealed class Item
        {
            public string Path; public DateTime Time; public double Seconds; public long Bytes;
            public Bitmap Thumb; public TextureBrush Brush;
        }

        public const int Show = 15;
        public readonly List<Item> Items = new List<Item>();

        public static string Dir => Environment.GetEnvironmentVariable("SHADE_DIR") != null
            ? System.IO.Path.Combine(Settings.Dir, "Videos")
            : System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Shade");
        static string ThumbDir => System.IO.Path.Combine(Settings.Dir, "VideoThumbs");

        public static string NewPath() => System.IO.Path.Combine(Dir, "Shade_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".mp4");

        /// <summary>The time in a name Shade gave ("Shade_yyyyMMdd_HHmmss"); false for a file the user renamed.</summary>
        static bool NameTime(string path, out DateTime t)
        {
            t = default;
            string n = System.IO.Path.GetFileNameWithoutExtension(path);
            return n.StartsWith("Shade_", StringComparison.Ordinal) && DateTime.TryParseExact(n.Substring(6), "yyyyMMdd_HHmmss",
                System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out t);
        }

        static DateTime TimeOf(string path)
        {
            if (NameTime(path, out var t)) return t;
            try { return File.GetCreationTime(path); } catch { return DateTime.Now; }
        }

        public void Load()
        {
            foreach (var it in Items) { it.Brush?.Dispose(); it.Thumb?.Dispose(); }
            Items.Clear();
            try
            {
                if (!Directory.Exists(Dir)) return;
                var files = new List<string>(Directory.GetFiles(Dir, "Shade_*.mp4"));
                files.Sort((a, b) => string.CompareOrdinal(b, a));
                for (int i = 0; i < files.Count && i < Show; i++) Items.Add(Make(files[i]));
            }
            catch { }
        }

        static Item Make(string path)
        {
            var it = new Item { Path = path, Time = TimeOf(path) };
            try { it.Bytes = new FileInfo(path).Length; } catch { }
            string name = System.IO.Path.GetFileNameWithoutExtension(path);
            try
            {
                string tp = System.IO.Path.Combine(ThumbDir, name + ".png");
                if (File.Exists(tp)) it.Thumb = Gfx.LoadPArgb(tp);
                string dp = System.IO.Path.Combine(ThumbDir, name + ".txt");
                if (File.Exists(dp)) double.TryParse(File.ReadAllText(dp), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out it.Seconds);
            }
            catch { }
            return it;
        }

        /// <summary>Stores the thumbnail and duration next to the cache, then lists the file first.</summary>
        public void Add(string path, Bitmap thumb, TimeSpan dur)
        {
            string name = System.IO.Path.GetFileNameWithoutExtension(path);
            try
            {
                Directory.CreateDirectory(ThumbDir);
                if (thumb != null) thumb.Save(System.IO.Path.Combine(ThumbDir, name + ".png"), ImageFormat.Png);
                File.WriteAllText(System.IO.Path.Combine(ThumbDir, name + ".txt"), dur.TotalSeconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
            }
            catch { }
            Load();
        }

        /// <summary>How an old recording is deleted; tests put their own here.</summary>
        public static Func<string, bool> Discard = Native.Recycle;

        /// <summary>Moves recordings older than that many days (0 = keep) to the Recycle Bin; renamed files are left alone.</summary>
        public bool Prune(int days)
        {
            if (days <= 0) return false;
            bool any = false;
            try
            {
                if (!Directory.Exists(Dir)) return false;
                var limit = DateTime.Now.AddDays(-days);
                foreach (var f in Directory.GetFiles(Dir, "Shade_*.mp4"))
                {
                    if (!NameTime(f, out var t) || t >= limit) continue;
                    try
                    {
                        if (!Discard(f)) continue;
                        any = true;
                        string name = System.IO.Path.GetFileNameWithoutExtension(f);
                        File.Delete(System.IO.Path.Combine(ThumbDir, name + ".png"));
                        File.Delete(System.IO.Path.Combine(ThumbDir, name + ".txt"));
                    }
                    catch { }
                }
            }
            catch { }
            if (any) Load();
            return any;
        }
    }
}
