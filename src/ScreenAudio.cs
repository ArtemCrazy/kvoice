using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace Korovai {
    // This clock and WASAPI packet timestamps use the same performance counter.
    internal sealed class MovieClock {
        readonly object gate=new object();
        long first,held,removed;
        internal static long Now {get{return (long)(Stopwatch.GetTimestamp()*(10000000.0/Stopwatch.Frequency));}}
        internal void Start(){lock(gate)first=Now;}
        internal bool Paused {get{lock(gate)return held!=0;}}
        internal void Pause() {
            lock(gate) {
                if(held==0)held=Now;
                else {removed+=Now-held;held=0;}
            }
        }
        internal long At(long stamp) {lock(gate)return (held==0?stamp:held)-first-removed;}
        internal long Ticks {get{return Math.Max(0,At(Now));}}
    }

    internal sealed class AudioTrack : IDisposable {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class Devices {}
        [ComImport,Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDevices {
            void EnumAudioEndpoints(int flow,int state,out IntPtr devices);
            void GetDefaultAudioEndpoint(int flow,int role,out IDevice device);
        }
        [ComImport,Guid("D666063F-1587-4E43-81F1-B948E807363F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDevice {
            void Activate(ref Guid id,int context,IntPtr options,[MarshalAs(UnmanagedType.IUnknown)]out object client);
        }
        [ComImport,Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IClient {
            void Initialize(int shared,int flags,long buffer,long period,IntPtr format,IntPtr session);
            void GetBufferSize(out uint n);
            void GetStreamLatency(out long ticks);
            void GetCurrentPadding(out uint n);
            void IsFormatSupported(int mode,IntPtr format,out IntPtr other);
            void GetMixFormat(out IntPtr format);
            void GetDevicePeriod(out long normal,out long minimum);
            void Start();
            void Stop();
            void Reset();
            void SetEventHandle(IntPtr signal);
            void GetService(ref Guid id,[MarshalAs(UnmanagedType.IUnknown)]out object service);
        }
        [ComImport,Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IInput {
            void GetBuffer(out IntPtr data,out uint count,out uint flags,out ulong pos,out long timestamp);
            void ReleaseBuffer(uint count);
            void GetNextPacketSize(out uint count);
        }
        IClient client;
        IInput input;
        FileStream stream;
        int rate,align,channels;
        string format,path;
        bool running;
        byte[] packet=new byte[16384];
        internal string Arguments {
            get{return " -f "+format+" -ar "+rate+" -ac "+channels+" -i \""+path+"\"";}
        }
        internal void Open(bool loopback,string file) {
            path=file;
            var devices=(IDevices)new Devices();
            IDevice device=null;IntPtr fmt=IntPtr.Zero;
            try {
                devices.GetDefaultAudioEndpoint(loopback?0:1,1,out device);
                object obj;var id=typeof(IClient).GUID;
                device.Activate(ref id,23,IntPtr.Zero,out obj);client=(IClient)obj;
                client.GetMixFormat(out fmt);
                int tag=(ushort)Marshal.ReadInt16(fmt);
                if(tag==65534)tag=Marshal.ReadInt32(fmt,24);
                channels=Marshal.ReadInt16(fmt,2);rate=Marshal.ReadInt32(fmt,4);align=Marshal.ReadInt16(fmt,12);
                int bits=Marshal.ReadInt16(fmt,14);
                if(tag==3 && bits==32)format="f32le";
                else if(tag==1 && (bits==16 || bits==24 || bits==32))format="s"+bits+"le";
                else throw new InvalidOperationException("Формат звукового устройства не поддерживается.");
                client.Initialize(0,loopback?0x20000:0,10000000,0,fmt,IntPtr.Zero);
                id=typeof(IInput).GUID;
                client.GetService(ref id,out obj);input=(IInput)obj;
                stream=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536);
            } finally {
                if(fmt!=IntPtr.Zero)Marshal.FreeCoTaskMem(fmt);
                if(device!=null)Marshal.ReleaseComObject(device);
                Marshal.ReleaseComObject(devices);
            }
        }
        internal void Drain(MovieClock clock) {
            if(clock.Paused) {
                if(running){client.Stop();running=false;client.Reset();}
                return;
            }
            if(!running){client.Start();running=true;}
            for(int i=0;i<128;i++) {
                uint n,flags;input.GetNextPacketSize(out n);
                if(n==0)break;
                IntPtr data;ulong pos;long stamp;
                input.GetBuffer(out data,out n,out flags,out pos,out stamp);
                try {
                    if(clock.Paused)continue;
                    int bytes=checked((int)n*align);
                    if(packet.Length<bytes)packet=new byte[bytes];
                    if((flags&2)!=0)Array.Clear(packet,0,bytes);
                    else Marshal.Copy(data,packet,0,bytes);
                    long now=MovieClock.Now;
                    if((flags&4)!=0 || stamp>now || stamp<now-20000000)stamp=now-n*10000000L/rate;
                    long frame=clock.At(stamp)*rate/10000000L;
                    // Seek over silent loopback gaps. Ignore sub-millisecond driver jitter.
                    long gap=frame-stream.Position/align;
                    if(gap>rate/1000)stream.Position=frame*align;
                    int skip=gap< -rate/1000?(int)Math.Min(n,-gap)*align:0;
                    if(skip<bytes)stream.Write(packet,skip,bytes-skip);
                } finally {input.ReleaseBuffer(n);}
            }
        }
        internal void Finish(long length) {
            if(running){client.Stop();running=false;}
            stream.SetLength(Math.Max(1,length*rate/10000000L)*align);
            stream.Dispose();stream=null;
        }
        public void Dispose() {
            if(stream!=null)stream.Dispose();
            if(input!=null)Marshal.ReleaseComObject(input);
            if(client!=null)Marshal.ReleaseComObject(client);
        }
    }
}
