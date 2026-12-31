using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace Korovai {
    internal sealed class ScreenMovie {
        const int FPS=20;
        internal readonly MovieClock Clock=new MovieClock();
        internal volatile bool Stopping,Ready;
        internal string Encoder;
        internal Rectangle Area;
        internal bool Mic,Sound,Pointer;
        internal bool CapturesAudio {get{return Mic || Sound;}}
        internal string Destination;
        internal static string FindEncoder() {
            var dirs=new[]{AppDomain.CurrentDomain.BaseDirectory}.Concat((Environment.GetEnvironmentVariable("PATH")??"").Split(';'));
            foreach(var entry in dirs) {
                string dir=entry.Trim().Trim('"');
                if(dir.Length<3 || dir[1]!=':' || dir[2]!='\\' || dir.IndexOfAny(Path.GetInvalidPathChars())>=0)continue;
                string file=Path.Combine(dir,"ffmpeg.exe");
                if(File.Exists(file))return file;
            }
            return null;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct CursorInfo {internal int size,flags;internal IntPtr handle;internal Point position;}
        [StructLayout(LayoutKind.Sequential)]
        struct IconInfo {internal int icon,x,y;internal IntPtr mask,color;}
        [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CursorInfo info);
        [DllImport("user32.dll")] static extern bool GetIconInfo(IntPtr icon,out IconInfo info);
        [DllImport("user32.dll")] static extern bool DrawIconEx(IntPtr dc,int x,int y,IntPtr h,int w,int height,int step,IntPtr brush,int flags);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        long clickUntil;
        Point click;
        bool pressed;
        void DesktopFrame(Graphics g) {
            g.CopyFromScreen(Area.Location,Point.Empty,Area.Size);
            if(!Pointer)return;
            var c=new CursorInfo{size=Marshal.SizeOf(typeof(CursorInfo))};
            if(!GetCursorInfo(ref c) || (c.flags&1)==0)return;
            var p=new Point(c.position.X-Area.Left,c.position.Y-Area.Top);
            bool down=GetAsyncKeyState(1)<0 || GetAsyncKeyState(2)<0;
            if(down && !pressed){click=p;clickUntil=Clock.Ticks+3200000;}
            pressed=down;
            if(Clock.Ticks<clickUntil)using(var ring=new Pen(Selection.Red,3))g.DrawEllipse(ring,click.X-18,click.Y-18,36,36);
            IconInfo icon;
            if(GetIconInfo(c.handle,out icon)) {
                if(icon.color!=IntPtr.Zero)DeleteObject(icon.color);
                if(icon.mask!=IntPtr.Zero)DeleteObject(icon.mask);
                IntPtr dc=g.GetHdc();
                try {DrawIconEx(dc,p.X-icon.x,p.Y-icon.y,c.handle,0,0,0,IntPtr.Zero,3);}
                finally {g.ReleaseHdc(dc);}
            }
        }
        Process Launch(string arguments,bool pipe) {
            var start=new ProcessStartInfo(Encoder,"-hide_banner -loglevel error -nostdin -n "+arguments) {
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=pipe,
                RedirectStandardError=true
            };
            var process=Process.Start(start);
            process.ErrorDataReceived+=(s,e)=>{};
            process.BeginErrorReadLine();
            return process;
        }
        static void Complete(Process p) {
            p.WaitForExit();
            if(p.ExitCode!=0)throw new IOException("FFmpeg не смог записать MP4. Проверьте свободное место и поддержку H.264.");
        }
        static string Quote(string path){return "\""+path+"\"";}
        internal void Mux(string video,string[] tracks,string output) {
            string mix=tracks.Length==2?
                " -filter_complex \"[1:a][2:a]amix=inputs=2:duration=longest:normalize=0,alimiter=limit=0.97:latency=1[m]\" -map 0:v -map \"[m]\"":
                " -map 0:v -map 1:a";
            using(var p=Launch("-i "+Quote(video)+string.Join("",tracks)+mix+
                " -c:v copy -c:a aac -b:a 160k -ac 2 -movflags +faststart "+Quote(output),false))Complete(p);
        }
        internal static Rectangle Even(Rectangle rect) {
            return new Rectangle(rect.X,rect.Y,rect.Width&~1,rect.Height&~1);
        }
        // Tests supply a synthetic frame painter. The user-facing path is entered
        // only after a region and sound sources have been explicitly confirmed.
        internal void Run(Action<Graphics> painter=null) {
            Area=Even(Area);
            if(Area.Width<16 || Area.Height<16)throw new InvalidOperationException("Слишком маленькая область.");
            int stride=checked(Area.Width*4);
            var pixels=new byte[checked(stride*Area.Height)];
            string temp=Path.Combine(Path.GetDirectoryName(Destination),".kvoice-"+Guid.NewGuid().ToString("N"));
            string video=temp+".mp4", mixed=temp+"-sound.mp4";
            var audio=new List<AudioTrack>();
            var pin=GCHandle.Alloc(pixels,GCHandleType.Pinned);
            long frames=0;
            bool encoded=false;
            Exception interrupted=null;
            try {
                foreach(bool loop in new[]{false,true}) {
                    if(loop?!Sound:!Mic)continue;
                    var track=new AudioTrack();audio.Add(track);
                    try {track.Open(loop,temp+(loop?".system":".mic"));}
                    catch(COMException){throw new InvalidOperationException(loop?"Не удалось подключить звук компьютера.":"Проверьте доступ к микрофону Windows.");}
                }
                string args="-f rawvideo -pix_fmt bgra -video_size "+Area.Width+"x"+Area.Height+
                    " -framerate "+FPS+" -i pipe:0 -an -c:v libx264 -preset ultrafast -crf 20 -pix_fmt yuv420p -g 40 -movflags +frag_keyframe+empty_moov+default_base_moof "+Quote(video);
                using(var frame=new Bitmap(Area.Width,Area.Height,stride,PixelFormat.Format32bppRgb,pin.AddrOfPinnedObject()))
                using(var g=Graphics.FromImage(frame))
                using(var encoder=Launch(args,true)) {
                    try {
                        var input=encoder.StandardInput.BaseStream;
                        Clock.Start();
                        try {
                            while(!Stopping) {
                                foreach(var track in audio)track.Drain(Clock);
                                if(Clock.Paused || Clock.Ticks*FPS<frames*10000000L){Thread.Sleep(6);continue;}
                                if(painter==null)DesktopFrame(g);else painter(g);
                                g.Flush();
                                input.Write(pixels,0,pixels.Length);
                                frames++;Ready=true;
                                if(Clock.Ticks-frames*10000000L/FPS>50000000L)
                                    throw new InvalidOperationException("Кодировщик не успевает за экраном. Выберите область поменьше.");
                            }
                            foreach(var track in audio)track.Finish(frames*10000000L/FPS);
                        } catch(Exception e) {
                            if(frames==0)throw;
                            interrupted=e;
                            foreach(var track in audio)track.Dispose();
                            audio.Clear();
                        }
                        Stopping=true;
                        encoder.StandardInput.Close();
                        Complete(encoder);
                        encoded=frames>0;
                    } finally {
                        if(!encoder.HasExited){try{encoder.Kill();encoder.WaitForExit();}catch(InvalidOperationException){}}
                    }
                }
                if(frames==0)throw new InvalidOperationException("Запись не началась.");
                if(audio.Count>0)Mux(video,audio.Select(t=>t.Arguments).ToArray(),mixed);
                File.Move(audio.Count>0?mixed:video,Destination);
                if(interrupted!=null)throw new IOException("Начало видео сохранено без звука в "+Destination+". "+interrupted.Message,interrupted);
            } catch(Exception error) {
                // Do not throw away a finished video if the separate sound pass fails.
                if(encoded && audio.Count>0 && File.Exists(video) && !File.Exists(Destination)) {
                    File.Move(video,Destination);
                    throw new IOException("Видео сохранено без звука в "+Destination,error);
                }
                throw;
            } finally {
                Ready=false;
                pin.Free();
                foreach(var track in audio)track.Dispose();
                foreach(string file in new[]{temp+".system",temp+".mic",video,mixed}) {
                    try {File.Delete(file);}catch(IOException){}catch(UnauthorizedAccessException){}
                }
            }
        }
    }
}
