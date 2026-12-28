using System;
using System.Runtime.InteropServices;

namespace Korovai {
    internal interface IPlayback : IDisposable {
        bool Muted {get;set;}
    }

    // Keep the original output endpoint even if Windows changes the default mid-recording.
    internal sealed class PlaybackMute : IDisposable {
        IPlayback owned;
        internal void Begin() {
            if(owned!=null)return;
            try {Begin(Endpoint.Open());}catch(COMException){}catch(InvalidCastException){}
        }
        internal void Begin(IPlayback device) {
            try {
                if(device!=null && !device.Muted) {
                    device.Muted=true;
                    owned=device;
                }
            } finally {if(device!=null && device!=owned)device.Dispose();}
        }
        public void Dispose() {
            var endpoint=owned;
            owned=null;
            if(endpoint==null)return;
            try {
                if(endpoint.Muted)endpoint.Muted=false;
            } catch(COMException) { /* Output disconnected. Never unmute another device. */ }
            finally {endpoint.Dispose();}
        }
    }

    internal sealed class Endpoint : IPlayback {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        class Enumerator {}
        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDevices {
            void EnumAudioEndpoints(int flow,int mask,out IntPtr list);
            void GetDefaultAudioEndpoint(int flow,int role,out IDevice device);
        }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDevice {
            void Activate(ref Guid iid,int context,IntPtr options,[MarshalAs(UnmanagedType.IUnknown)] out object instance);
        }
        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IVolume {
            void RegisterControlChangeNotify(IntPtr callback);
            void UnregisterControlChangeNotify(IntPtr callback);
            void GetChannelCount(out uint count);
            void SetMasterVolumeLevel(float value,IntPtr context);
            void SetMasterVolumeLevelScalar(float value,IntPtr context);
            void GetMasterVolumeLevel(out float value);
            void GetMasterVolumeLevelScalar(out float value);
            void SetChannelVolumeLevel(uint channel,float value,IntPtr context);
            void SetChannelVolumeLevelScalar(uint channel,float value,IntPtr context);
            void GetChannelVolumeLevel(uint channel,out float value);
            void GetChannelVolumeLevelScalar(uint channel,out float value);
            void SetMute([MarshalAs(UnmanagedType.Bool)] bool muted,IntPtr context);
            void GetMute([MarshalAs(UnmanagedType.Bool)] out bool muted);
        }
        IVolume volume;
        internal static Endpoint Open() {
            var devices=(IDevices)new Enumerator();
            IDevice device=null;
            try {
                devices.GetDefaultAudioEndpoint(0,1,out device); // eRender, eMultimedia
                var iid=typeof(IVolume).GUID;
                object instance;
                device.Activate(ref iid,23,IntPtr.Zero,out instance);
                return new Endpoint {volume=(IVolume)instance};
            } finally {
                if(device!=null)Marshal.ReleaseComObject(device);
                Marshal.ReleaseComObject(devices);
            }
        }
        public bool Muted {
            get {bool value;volume.GetMute(out value);return value;}
            set {volume.SetMute(value,IntPtr.Zero);}
        }
        public void Dispose() {
            if(volume!=null){Marshal.ReleaseComObject(volume);volume=null;}
        }
    }
}
