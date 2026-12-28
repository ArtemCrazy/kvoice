using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace Korovai {
    internal sealed class Speech {
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
        static extern IntPtr LoadLibraryEx(string path, IntPtr file, uint flags);
        [DllImport("kernel32.dll", ExactSpelling=true)]
        static extern IntPtr GetProcAddress(IntPtr library, string name);
        delegate IntPtr Load(byte[] model, long size, byte[] vad, long count, byte[] error, long length);
        delegate IntPtr Open(IntPtr model, string lang, IntPtr clock, uint beam, int lowCpu, byte[] error, long length);
        delegate IntPtr Push(IntPtr session, float[] pcm, long count);
        delegate IntPtr Finish(IntPtr session);
        delegate void Free(IntPtr ptr);
        delegate void SetThreads(IntPtr model, uint n);
        readonly IntPtr library, model;
        readonly Open open;
        readonly Push push;
        readonly Finish finish;
        readonly Free release;
        readonly JavaScriptSerializer json = new JavaScriptSerializer();
        readonly List<string> words = new List<string>();
        IntPtr session;

        T Export<T>(string name) where T : class {
            var address = GetProcAddress(library, "tinyasr_" + name);
            if (address == IntPtr.Zero) throw new InvalidDataException(name);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(address, typeof(T));
        }

        static byte[] Read(string name) {
            using (var input = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            using (var output = new MemoryStream()) {
                if (name.EndsWith(".gz")) {
                    using (var gzip = new GZipStream(input, CompressionMode.Decompress)) gzip.CopyTo(output);
                } else input.CopyTo(output);
                return output.ToArray();
            }
        }

        static IntPtr LoadEngine(string directory) {
            var bytes = Read("engine");
            Directory.CreateDirectory(directory);
            using (var sha = SHA256.Create()) {
                string digest = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "");
                string path = Path.Combine(directory, "asr-" + digest + ".dll");
                if (!File.Exists(path)) {
                    string temp = path + "." + Guid.NewGuid().ToString("N");
                    try {
                        File.WriteAllBytes(temp, bytes);
                        File.Move(temp, path);
                    } finally { if (File.Exists(temp)) File.Delete(temp); }
                }
                using (var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read)) {
                    if (BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "") != digest)
                        throw new InvalidDataException("Повреждён файл модели. Удалите папку runtime и перезапустите программу.");
                    var handle = LoadLibraryEx(path, IntPtr.Zero, 0x800); // system32 dependencies only
                    if (handle == IntPtr.Zero) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                    return handle;
                }
            }
        }

        internal Speech(string directory) {
            library = LoadEngine(directory);
            open = Export<Open>("session_new");
            push = Export<Push>("session_push");
            finish = Export<Finish>("session_finish");
            release = Export<Free>("session_free");
            var asr = Read("asr.gz");
            var vad = Read("vad.gz");
            var error = new byte[512];
            model = Export<Load>("load")(asr, asr.LongLength, vad, vad.LongLength, error, error.Length);
            if (model == IntPtr.Zero) throw new InvalidDataException(Encoding.UTF8.GetString(error).TrimEnd('\0'));
            Export<SetThreads>("set_threads")(model, (uint)Math.Min(4, Math.Max(1,Environment.ProcessorCount / 2)));
        }

        internal void Begin(string language) {
            Cancel();
            var error = new byte[512];
            session = open(model, language, IntPtr.Zero, 1, 0, error, error.Length);
            if (session == IntPtr.Zero) throw new InvalidOperationException("Не удалось запустить распознавание.");
        }
        internal void Feed(float[] pcm, int count) { ReadEvents(push(session, pcm, count)); }
        internal string End() {
            try {
                ReadEvents(finish(session));
                return string.Join(" ", words).Trim();
            } finally { Cancel(); }
        }
        internal void Cancel() {
            if (session != IntPtr.Zero) release(session);
            session = IntPtr.Zero;
            words.Clear();
        }
        void ReadEvents(IntPtr ptr) {
            if (ptr == IntPtr.Zero) throw new InvalidDataException();
            int len = 0;
            while (Marshal.ReadByte(ptr, len) != 0) len++;
            if (len <= 2) return;
            var buffer = new byte[len];
            Marshal.Copy(ptr, buffer, 0, len);
            var events = json.DeserializeObject(Encoding.UTF8.GetString(buffer)) as object[];
            foreach (Dictionary<string,object> e in events) {
                var kind = (string)e["type"];
                if (kind == "replace") words.Clear();
                else if (kind != "commit") continue;
                foreach (Dictionary<string,object> word in (object[])e["words"])
                    words.Add((string)word["text"]);
            }
        }
    }

    // WinMM event mode: the audio driver never runs managed recognition code.
    internal sealed class Microphone {
        [StructLayout(LayoutKind.Sequential, Pack=2)]
        struct Format {
            internal ushort tag, channels;
            internal uint rate, bytesPerSecond;
            internal ushort align, bits, extra;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct Header {
            internal IntPtr data;
            internal uint size, used;
            internal UIntPtr user;
            internal uint flags, loops;
            internal IntPtr next, reserved;
        }
        const int Samples = 1024;
        static readonly int Size = Marshal.SizeOf(typeof(Header));
        const string Dll = "winmm.dll";
        [DllImport(Dll)] static extern int waveInOpen(out IntPtr h, uint id, ref Format format, IntPtr signal, IntPtr state, uint flags);
        [DllImport(Dll)] static extern int waveInPrepareHeader(IntPtr h, IntPtr p, int size);
        [DllImport(Dll)] static extern int waveInUnprepareHeader(IntPtr h, IntPtr p, int size);
        [DllImport(Dll)] static extern int waveInAddBuffer(IntPtr h, IntPtr p, int size);
        [DllImport(Dll)] static extern int waveInStart(IntPtr h);
        [DllImport(Dll)] static extern int waveInReset(IntPtr h);
        [DllImport(Dll)] static extern int waveInClose(IntPtr h);
        [DllImport(Dll)] static extern uint waveInGetNumDevs();
        [DllImport(Dll,CharSet=CharSet.Unicode)] static extern uint waveInGetDevCapsW(UIntPtr id,out Caps caps,uint size);
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct Caps {
            public ushort maker,product;
            public uint version;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string name;
            public uint formats;
            public ushort channels,reserved;
        }
        internal static Dictionary<string,uint> Devices() {
            var result=new Dictionary<string,uint>{{"Системный",uint.MaxValue}};
            uint count=waveInGetNumDevs();
            for(uint i=0;i<count;i++) {
                Caps caps;
                if(waveInGetDevCapsW((UIntPtr)i,out caps,(uint)Marshal.SizeOf(typeof(Caps)))!=0)continue;
                string name=caps.name;
                for(int n=2;result.ContainsKey(name);n++)name=caps.name+" ("+n+")";
                result.Add(name,i);
            }
            return result;
        }
        internal string Device;
        internal static bool SupportsRecordingFormat() {
            var fmt = InputFormat();
            IntPtr unused;
            return waveInOpen(out unused,uint.MaxValue,ref fmt,IntPtr.Zero,IntPtr.Zero,1)==0;
        }
        static Format InputFormat() {
            return new Format {tag=1, channels=1, rate=16000, bytesPerSecond=32000, align=2, bits=16};
        }
        // Seven bands at 16 kHz. Only the latest levels are shared with the UI.
        internal const int Bands=7;
        readonly double[] filters=new double[Bands-1], energy=new double[Bands];
        readonly int[] levels=new int[Bands];
        static readonly double[] alpha={.057,.111,.210,.376,.610,.848};
        internal double Level(int band) {return Volatile.Read(ref levels[band])/1000.0;}
        internal void Measure(float[] pcm,int count) {
            Array.Clear(energy,0,Bands);
            for(int i=0;i<count;i++) {
                double prior=0;
                for(int j=0;j<filters.Length;j++) {
                    filters[j]+=alpha[j]*(pcm[i]-filters[j]);
                    double delta=filters[j]-prior;
                    energy[j]+=delta*delta;
                    prior=filters[j];
                }
                double high=pcm[i]-prior;
                energy[Bands-1]+=high*high;
            }
            for(int j=0;j<Bands;j++) {
                double rms=Math.Sqrt(energy[j]/Math.Max(1,count));
                double value=Math.Log10(1+Math.Max(0,rms-.0006)*700)/1.55;
                Volatile.Write(ref levels[j],(int)(1000*Math.Min(1,value)));
            }
        }
        internal readonly ManualResetEvent Stop = new ManualResetEvent(false);
        static void Check(int result) {
            if (result != 0) throw new InvalidOperationException("Микрофон недоступен. Проверьте устройство и доступ к нему в параметрах Windows.");
        }
        internal void Record(Action<float[],int> feed) {
            var fmt = InputFormat();
            var buffers = new List<IntPtr>();
            var raw = new short[Samples];
            var pcm = new float[Samples];
            using (var signal = new AutoResetEvent(false)) {
                IntPtr h;
                uint device=uint.MaxValue;
                if(!string.IsNullOrEmpty(Device) && !Devices().TryGetValue(Device,out device))
                    throw new InvalidOperationException("Выбранный микрофон отключён. Выберите другой в настройках.");
                Check(waveInOpen(out h, device, ref fmt, signal.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, 0x50000));
                try {
                    for (int i=0;i<24;i++) {
                        var p = Marshal.AllocHGlobal(Size+Samples*2);
                        buffers.Add(p);
                        Marshal.StructureToPtr(new Header { data=IntPtr.Add(p,Size), size=Samples*2 },p,false);
                        Check(waveInPrepareHeader(h,p,Size));
                        Check(waveInAddBuffer(h,p,Size));
                    }
                    Check(waveInStart(h));
                    var handles = new WaitHandle[] {Stop, signal};
                    int index = 0;
                    for (;;) {
                        int reason = WaitHandle.WaitAny(handles, 5000);
                        if (reason == WaitHandle.WaitTimeout) throw new InvalidOperationException("Микрофон перестал отвечать.");
                        bool last = reason == 0;
                        if (last) Check(waveInReset(h));
                        for (int n=0;n<buffers.Count;n++) {
                            var p = buffers[index];
                            var info = (Header)Marshal.PtrToStructure(p, typeof(Header));
                            if ((info.flags & 1) == 0) break;
                            int count = (int)info.used/2;
                            if (count>0) {
                                Marshal.Copy(info.data, raw, 0, count);
                                for (int i=0;i<count;i++)pcm[i]=raw[i]/32768f;
                                Measure(pcm,count);
                                feed(pcm,count);
                            }
                            index=(index+1)%buffers.Count;
                            if (!last) Check(waveInAddBuffer(h,p,Size));
                        }
                        if (last) break;
                    }
                } finally {
                    waveInReset(h);
                    foreach (var p in buffers) {
                        waveInUnprepareHeader(h,p,Size);
                        Marshal.FreeHGlobal(p);
                    }
                    waveInClose(h);
                }
            }
        }
    }
}
